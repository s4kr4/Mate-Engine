using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）が、画面外の吹き出しを消す設定（enableOffscreenTrim）でも、吹き出しの親にレイアウトグループがある
    /// 実機と同じ構成の場面では、表示中の吹き出しを消さないことを確かめる。
    /// 実機と同じ構成とは、吹き出しの親（chatContainer）に VerticalLayoutGroup（padding 0・spacing 64・左上揃え・子の幅と高さを制御して広げる）と
    /// ContentSizeFitter（縦だけ PreferredSize）があり、ChatBot が enableOffscreenTrim = true・fontSize 20・bubbleWidth 500・textPadding 24・
    /// bubbleSpacing 10・bottomPadding 10 で、chatContainer の親（表示領域）が吹き出し数個の収まる高さを持つこと。
    /// 考え中・タグ・本文・考え中の終わりを実機の順に届け、そのあいだ実機のフレームと同じ順（Update → LateUpdate → Canvas の更新）で数フレーム進めても、
    /// 表示領域に収まる吹き出しは消えない。表示領域を大きく越える数の吹き出しがあっても、一番新しい吹き出しは残り、残る吹き出しは届いた順に並ぶ。
    /// 吹き出しが残っていることは、ChatBot の吹き出しの一覧（chatBubbles）にあることで確かめる。
    /// EditMode では Unity のメッセージは呼ばれないので、Initialize・ハンドラー・Update・LateUpdate は反射で呼ぶ。
    /// 文字の矩形の大きさが変わったときに Unity が呼ぶ RectTransformResizeHandler の OnRectTransformDimensionsChange も、Canvas の更新のあとに
    /// 大きさの変わった吹き出しについて反射で呼ぶ。EditMode では Object.Destroy が使えずエラーを記録するので、そのエラーだけは許し、ほかのエラーは失敗にする。
    /// 一覧から外れた吹き出しの GameObject は、プレイ中に Object.Destroy が消すのと同じ時点（LateUpdate のあと、Canvas の更新の前）で消す。
    /// チャット画面は、実機と同じく Initialize のあとで開く。プレイ中に InputField が作る入力欄のカーソルの部品は EditMode では作られないので、場面に置く。
    /// </summary>
    public class ChatBotOffscreenTrimTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const string TagName = "ToolTag";

        private const string BubbleShaderPath = "Assets/MATE ENGINE - Shaders/FadeByScreenOrWorld.shader";

        private const string MainColor = "_MainColor";

        // 実機の ChatBot の設定
        private const int FontSize = 20;
        private const int BubbleWidth = 500;
        private const float TextPadding = 24f;
        private const float BubbleSpacing = 10f;
        private const float BottomPadding = 10f;

        // 実機の chatContainer の VerticalLayoutGroup の間隔
        private const float LayoutSpacing = 64f;

        // 表示領域（chatContainer の親）。吹き出し数個が十分収まる高さ
        private const float ViewportWidth = 436f;
        private const float ViewportHeight = 800f;
        private const float ContentExtraWidth = 16.75f;

        // 1 つの出来事のあとに進めるフレーム数
        private const int FramesPerStep = 4;

        // 表示領域を大きく越える数の返事
        private const int ManyReplies = 40;

        private const float Tolerance = 1e-2f;

        private const long Connection = 1;

        private const string Turn1Text = "テスト1。予定を確認したよ。";
        private const string Turn3Text = "テスト3。タグの無い返事。";

        // 6 件の呼び出しで、タグは 5 種類（予定を読む ×2 にまとまる）
        private static readonly (string Name, bool Ok)[] Turn1Calls =
        {
            ("google__calendar_list_events", true),
            ("current_time", true),
            ("google__calendar_list_events", true),
            ("reminder_list", true),
            ("memory_search", true),
            ("web__search", false),
        };

        private const int Turn1TagCount = 5;

        private static readonly (string Name, bool Ok)[] Turn2Calls =
        {
            ("current_time", true),
        };

        private const string DestroyInEditMode = "Destroy may not be called from edit mode";

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();
        private readonly List<string> _errors = new List<string>();
        private readonly List<string> _trace = new List<string>();

        /// <summary>タグと本文の届く順。</summary>
        public enum Arrival
        {
            /// <summary>考え中 → タグ → 考え中の終わり → 本文（本文は再生の開始時に届く）。</summary>
            ToolsFirst,

            /// <summary>考え中 → 本文 → タグ → 考え中の終わり。</summary>
            TextFirst,
        }

        [SetUp]
        public void ListenToLog()
        {
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void DestroyCreatedObjects()
        {
            Application.logMessageReceived -= OnLog;
            LogAssert.ignoreFailingMessages = false;

            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();

            for (var i = _assets.Count - 1; i >= 0; i--)
            {
                if (_assets[i] != null)
                {
                    Object.DestroyImmediate(_assets[i]);
                }
            }

            _assets.Clear();
            _errors.Clear();
            _trace.Clear();
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if ((type == LogType.Error || type == LogType.Exception || type == LogType.Assert) && !condition.Contains(DestroyInEditMode))
            {
                _errors.Add(type + ": " + condition);
            }
        }

        // ---- 表示領域に収まる吹き出し ----

        /// <summary>
        /// 実機と同じ構成で、タグの付いた返事（本文 + タグ 5 個）、タグだけの返事（タグ 1 個、本文なし）、本文だけの返事を、考え中を挟んで実機の順に届けて
        /// フレームを進めても、表示領域に収まる 3 つの吹き出しはどれも消えず、この順で残る。タグが本文より先に届いても、本文が先でも同じ。
        /// チャット画面が開いた状態で始めても、閉じた状態で始めて返事 1 が画面を開いても同じ。
        /// </summary>
        [TestCase(Arrival.ToolsFirst, true)]
        [TestCase(Arrival.ToolsFirst, false)]
        [TestCase(Arrival.TextFirst, true)]
        [TestCase(Arrival.TextFirst, false)]
        public void BubblesInsideView_AreKept_ThroughTaggedConversation(Arrival arrival, bool openAtStart)
        {
            var scene = Arrange(openAtStart);

            Reply1(scene, arrival);
            ExpectPanelOpen(scene);
            Reply2TagsOnly(scene);
            Reply3Text(scene);

            var bubbles = AllBubbles(scene);
            Assert.That(bubbles.Select(Describe), Is.EqualTo(new[]
            {
                Expected(Turn1Text, Turn1TagCount),
                Expected(string.Empty, Turn2Calls.Length),
                Expected(Turn3Text, 0),
            }), "残っている吹き出し（本文・タグの数）\n" + Trace());
            ExpectInsideView(scene, bubbles);
            ExpectNoErrors();
        }

        /// <summary>
        /// 実機と同じ構成で、考え中の吹き出しにタグと本文が届いた直後（その出来事のあと数フレーム進めたあと）にも、その返事の吹き出しがあり、本文とタグ 5 個の両方を持つ。
        /// タグが本文より先に届いても、本文が先でも、チャット画面が開いた状態で始めても、閉じた状態で始めて返事 1 が画面を開いても同じ。
        /// </summary>
        [TestCase(Arrival.ToolsFirst, true)]
        [TestCase(Arrival.ToolsFirst, false)]
        [TestCase(Arrival.TextFirst, true)]
        [TestCase(Arrival.TextFirst, false)]
        public void TaggedReply_IsShownWithTextAndTags_RightAfterItsTextArrives(Arrival arrival, bool openAtStart)
        {
            var scene = Arrange(openAtStart);

            Reply1(scene, arrival);
            ExpectPanelOpen(scene);

            var bubbles = AllBubbles(scene);
            Assert.That(bubbles.Select(Describe), Is.EqualTo(new[] { Expected(Turn1Text, Turn1TagCount) }), "返事 1 のあとの吹き出し（本文・タグの数）\n" + Trace());
            ExpectNoErrors();
        }

        /// <summary>
        /// 実機と同じ構成で、タグの無い本文だけの返事を、考え中を挟んで 3 つ届けてフレームを進めても、表示領域に収まる 3 つの吹き出しはどれも消えず、この順で残る。
        /// チャット画面が開いた状態で始めても、閉じた状態で始めて最初の返事が画面を開いても同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void BubblesInsideView_AreKept_ThroughUntaggedConversation(bool openAtStart)
        {
            var scene = Arrange(openAtStart);
            var texts = new[] { "テスト1。", "テスト2。", "テスト3。" };

            for (var turn = 0; turn < texts.Length; turn++)
            {
                SetThinking(scene, true);
                Frames(scene, "返事 " + (turn + 1) + " の考え中");
                SendText(scene, turn + 1, texts[turn]);
                Frames(scene, "返事 " + (turn + 1) + " の本文");
                SetThinking(scene, false);
                Frames(scene, "返事 " + (turn + 1) + " の考え中の終わり");
            }

            var bubbles = AllBubbles(scene);
            Assert.That(bubbles.Select(Describe), Is.EqualTo(texts.Select(text => Expected(text, 0))), "残っている吹き出し（本文・タグの数）\n" + Trace());
            ExpectInsideView(scene, bubbles);
            ExpectNoErrors();
        }

        // ---- 表示領域を越える吹き出し ----

        /// <summary>
        /// 実機と同じ構成で、チャット画面が開いた状態で、表示領域を大きく越える数（40）の本文だけの返事を 1 つずつ届けてフレームを進めても、
        /// どの返事のあとも一番新しい吹き出しは残っていて、残っている吹き出しは届いた順に並ぶ（古い吹き出しが消えるかどうかは問わない）。
        /// </summary>
        [Test]
        public void NewestBubbleIsKeptInOrder_WhenRepliesFarExceedView()
        {
            var scene = Arrange(true);
            var texts = Enumerable.Range(1, ManyReplies).Select(i => "返事 " + i + "。").ToList();

            foreach (var (text, turn) in texts.Select((text, i) => (text, i + 1)))
            {
                SendText(scene, turn, text);
                Frames(scene, text);
                var bubbles = AllBubbles(scene);
                Assert.That(bubbles, Is.Not.Empty, text + " のあと吹き出しが 1 つも無い\n" + Trace());
                Assert.That(GetText(bubbles.Last()), Is.EqualTo(text), text + " のあと一番新しい吹き出しが残っていない\n" + Trace());
            }

            var kept = AllBubbles(scene).Select(GetText).ToList();
            var order = kept.Select(text => texts.IndexOf(text)).ToList();
            Assert.That(order, Has.None.EqualTo(-1), "届けていない本文の吹き出しがある: " + string.Join(", ", kept));
            Assert.That(order, Is.Ordered.Ascending.And.Unique, "残っている吹き出しが届いた順に並んでいない: " + string.Join(", ", kept));
            ExpectNoErrors();
        }

        // ---- ハーネス ----

        private sealed class Scene
        {
            public GameObject Menu;
            public Component ChatBot;
            public RectTransform Frame;
            public RectTransform Content;
            public Transform Input;
        }

        private sealed class BubbleParts
        {
            public object Bubble;
            public RectTransform Text;
            public RectTransform Outer;
        }

        /// <summary>
        /// 実機と同じ構成の場面を作り、閉じたチャット画面で Initialize を呼ぶ。openAtStart なら画面を開いて数フレーム進める。
        /// 閉じたまま始めた場合は、返事が届いたときに ChatBot が画面を開く（MenuActions に画面を登録しておく）。
        /// AddBubble がコルーチンを始めないよう autoScrollOnNewMessage は false にする。
        /// </summary>
        private Scene Arrange(bool openAtStart)
        {
            var root = NewObject("Canvas (test)");
            root.AddComponent<RectTransform>();
            var rootCanvas = root.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scene = new Scene();
            scene.Menu = NewChild("ChatMenuPanel (test)", root.transform);
            scene.Menu.SetActive(false);
            var chat = NewChild("Chat (test)", scene.Menu.transform);

            scene.Frame = (RectTransform)NewChild("Viewport (test)", scene.Menu.transform).transform;
            scene.Frame.anchorMin = new Vector2(0.5f, 0.5f);
            scene.Frame.anchorMax = new Vector2(0.5f, 0.5f);
            scene.Frame.pivot = new Vector2(0f, 1f);
            scene.Frame.sizeDelta = new Vector2(ViewportWidth, ViewportHeight);
            scene.Frame.anchoredPosition = Vector2.zero;

            scene.Content = (RectTransform)NewChild("Content (test)", scene.Frame).transform;
            scene.Content.anchorMin = new Vector2(0f, 1f);
            scene.Content.anchorMax = new Vector2(1f, 1f);
            scene.Content.pivot = new Vector2(0f, 0f);
            scene.Content.anchoredPosition = Vector2.zero;
            scene.Content.sizeDelta = new Vector2(ContentExtraWidth, 0f);
            var group = scene.Content.gameObject.AddComponent<VerticalLayoutGroup>();
            group.padding = new RectOffset(0, 0, 0, 0);
            group.spacing = LayoutSpacing;
            group.childAlignment = TextAnchor.UpperLeft;
            group.childControlWidth = true;
            group.childControlHeight = true;
            group.childForceExpandWidth = true;
            group.childForceExpandHeight = true;
            group.childScaleWidth = false;
            group.childScaleHeight = false;
            group.reverseArrangement = false;
            var fitter = scene.Content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var input = NewChild("Input (test)", scene.Menu.transform);

            scene.ChatBot = chat.AddComponent(GameType("LLMUnitySamples.ChatBot"));
            SetField(scene.ChatBot, "chatContainer", scene.Content.transform);
            SetField(scene.ChatBot, "inputContainer", input.transform);
            SetField(scene.ChatBot, "autoScrollOnNewMessage", false);
            SetField(scene.ChatBot, "enableOffscreenTrim", true);
            SetField(scene.ChatBot, "fontSize", FontSize);
            SetField(scene.ChatBot, "bubbleWidth", BubbleWidth);
            SetField(scene.ChatBot, "textPadding", TextPadding);
            SetField(scene.ChatBot, "bubbleSpacing", BubbleSpacing);
            SetField(scene.ChatBot, "bottomPadding", BottomPadding);
            Assert.That((int)GetField(scene.ChatBot, "maxMessages"), Is.GreaterThan(ManyReplies), "ハーネス: maxMessages の既定が、表示領域を越える数の返事より少ない（履歴の上限で消える）");

            var sprite = NewSprite();
            SetField(scene.ChatBot, "roundedSprite16", sprite);
            SetField(scene.ChatBot, "roundedSprite32", sprite);
            SetField(scene.ChatBot, "roundedSprite64", sprite);

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(BubbleShaderPath);
            Assert.That(shader, Is.Not.Null, "ハーネス: " + BubbleShaderPath + " を読めない");
            SetField(scene.ChatBot, "playerMaterial", NewMaterial(shader, "PlayerBubble (test)", new Color(0.9f, 0.1f, 0.2f, 1f)));
            SetField(scene.ChatBot, "aiMaterial", NewMaterial(shader, "AiBubble (test)", new Color(0.1f, 0.8f, 0.3f, 1f)));

            Assert.That(rootCanvas.isRootCanvas, Is.True, "ハーネス: 場面のルートの Canvas がルートになっていない");
            InvokeOn(scene.ChatBot, "Initialize");
            Assert.That(AllBubbles(scene), Is.Empty, "ハーネス: Initialize のあとに吹き出しがある");

            scene.Input = input.transform;
            AddMenuActions(scene);
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");
            if (openAtStart)
            {
                scene.Menu.SetActive(true);
                Assert.That(((Behaviour)scene.ChatBot).isActiveAndEnabled, Is.True, "ハーネス: 開いたあとも ChatBot が isActiveAndEnabled ではない");
                Frames(scene, "画面を開いた");
                Assert.That(scene.Content.rect.width, Is.EqualTo(ViewportWidth + ContentExtraWidth).Within(Tolerance), "ハーネス: chatContainer の幅");
            }

            Assert.That(_errors, Is.Empty, "ハーネス: 場面を作るまでにエラーが出た:\n" + string.Join("\n", _errors));
            return scene;
        }

        /// <summary>チャット画面の menu を menuEntries に持つ MenuActions を作り、返事が届いたときに ChatBot がチャット画面を開けるようにする。</summary>
        private void AddMenuActions(Scene scene)
        {
            var entryType = GameType("MenuEntry");
            var actionsType = GameType("MenuActions");
            var actions = NewObject("MenuActions (test)").AddComponent(actionsType);
            var entries = actionsType.GetField("menuEntries").GetValue(actions) as IList;
            Assert.That(entries, Is.Not.Null, "ハーネス: MenuActions.menuEntries を読めない");
            var entry = Activator.CreateInstance(entryType);
            entryType.GetField("menu").SetValue(entry, scene.Menu);
            entries.Add(entry);
        }

        /// <summary>考え中の吹き出しを経た返事 1 のあと、チャット画面が開いていることを確かめる（閉じた画面で始めた場合は、返事が画面を開く）。</summary>
        private void ExpectPanelOpen(Scene scene)
        {
            Assert.That(scene.Menu.activeSelf, Is.True, "ハーネス: 返事が届いてもチャット画面が開いていない\n" + Trace());
        }

        /// <summary>
        /// 入力欄（InputField）のカーソルの部品（"{InputField の名前} Input Caret"）を、入力欄と同じ親の下に置く。
        /// プレイ中は InputField が作るが、EditMode では作られず、ChatBot.Update が入力欄にフォーカスを戻すところで見つからずに止まるため。
        /// </summary>
        private void AddInputCaret(Transform inputContainer)
        {
            var fields = inputContainer.GetComponentsInChildren<InputField>(true);
            Assert.That(fields.Length, Is.EqualTo(1), "ハーネス: 入力欄の InputField の数");
            var name = fields[0].name + " Input Caret";
            if (GameObject.Find(name) != null)
            {
                return;
            }

            NewChild(name, fields[0].transform.parent);
            Assert.That(GameObject.Find(name), Is.Not.Null, "ハーネス: 入力欄のカーソルの部品を GameObject.Find で見つけられない");
        }

        /// <summary>返事 1: 考え中のあと、タグ（6 件の呼び出し、5 種類）と本文を arrival の順に届け、考え中を終える。</summary>
        private void Reply1(Scene scene, Arrival arrival)
        {
            SetThinking(scene, true);
            Frames(scene, "返事 1 の考え中");
            Assert.That(AllBubbles(scene).Count, Is.EqualTo(1), "ハーネス: 考え中の吹き出しができていない\n" + Trace());
            if (arrival == Arrival.ToolsFirst)
            {
                SendTools(scene, 1, Turn1Calls);
                SetThinking(scene, false);
                Frames(scene, "返事 1 のタグと考え中の終わり");
                SendText(scene, 1, Turn1Text);
                Frames(scene, "返事 1 の本文");
            }
            else
            {
                SendText(scene, 1, Turn1Text);
                SendTools(scene, 1, Turn1Calls);
                SetThinking(scene, false);
                Frames(scene, "返事 1 の本文・タグ・考え中の終わり");
            }
        }

        /// <summary>返事 2: 考え中のあと、タグ（1 件）だけを届け、考え中を終える。</summary>
        private void Reply2TagsOnly(Scene scene)
        {
            SetThinking(scene, true);
            Frames(scene, "返事 2 の考え中");
            SendTools(scene, 2, Turn2Calls);
            SetThinking(scene, false);
            Frames(scene, "返事 2 のタグと考え中の終わり");
        }

        /// <summary>返事 3: タグの無い本文だけを届ける。</summary>
        private void Reply3Text(Scene scene)
        {
            SendText(scene, 3, Turn3Text);
            Frames(scene, "返事 3 の本文");
        }

        /// <summary>実機のフレームと同じ順で FramesPerStep フレーム進め、各フレームのあとの状態を記録する。</summary>
        private void Frames(Scene scene, string label)
        {
            for (var i = 0; i < FramesPerStep; i++)
            {
                Frame(scene);
                _trace.Add(label + " / フレーム " + (i + 1) + ": " + State(scene));
            }
        }

        /// <summary>
        /// 1 フレーム: Update → LateUpdate → Canvas の更新。Canvas の更新で文字の矩形の大きさが変わった吹き出しには、
        /// Unity が呼ぶのと同じく RectTransformResizeHandler の OnRectTransformDimensionsChange を呼ぶ。
        /// </summary>
        private void Frame(Scene scene)
        {
            // 閉じているチャット画面の ChatBot には、Unity は Update も LateUpdate も呼ばず、Canvas も更新しない
            if (!((Behaviour)scene.ChatBot).isActiveAndEnabled)
            {
                DestroyRemovedBubbles(scene);
                return;
            }

            AddInputCaret(scene.Input);
            // Update が画面外の吹き出しを Object.Destroy で消すと、EditMode ではエラーが記録される。そのエラーは OnLog で選り分ける
            LogAssert.ignoreFailingMessages = true;
            var before = AllBubbles(scene).ToDictionary(b => b.Text, b => b.Text.rect.size);
            InvokeOn(scene.ChatBot, "Update");
            InvokeOn(scene.ChatBot, "LateUpdate");
            DestroyRemovedBubbles(scene);
            Canvas.ForceUpdateCanvases();
            foreach (var bubble in AllBubbles(scene))
            {
                Vector2 size;
                if (before.TryGetValue(bubble.Text, out size) && size == bubble.Text.rect.size)
                {
                    continue;
                }

                foreach (var handler in bubble.Text.GetComponents<MonoBehaviour>().Where(c => c != null && c.GetType().Name == "RectTransformResizeHandler"))
                {
                    InvokeOn(handler, "OnRectTransformDimensionsChange");
                }
            }
        }

        /// <summary>
        /// chatContainer の子のうち、ChatBot の吹き出しの一覧に無いもの（Bubble.Destroy が Object.Destroy に渡したもの）を DestroyImmediate する。
        /// プレイ中は Object.Destroy がフレームの更新のあと、描画の前に消すが、EditMode では消さずにエラーを記録するだけなので、同じ時点で消す。
        /// 消さずに残すと、レイアウトグループが消えたはずの吹き出しの高さを chatContainer の高さに数えてしまう。
        /// </summary>
        private static void DestroyRemovedBubbles(Scene scene)
        {
            var shown = new HashSet<Transform>(AllBubbles(scene).Select(b => (Transform)b.Text));
            var removed = scene.Content.Cast<Transform>().Where(child => !shown.Contains(child)).ToList();
            foreach (var child in removed)
            {
                Object.DestroyImmediate(child.gameObject);
            }
        }

        private static string Expected(string text, int tags)
        {
            return "「" + text + "」タグ " + tags + " 個";
        }

        private static string Describe(BubbleParts bubble)
        {
            return Expected(GetText(bubble), FindTagObjects(bubble).Count);
        }

        /// <summary>
        /// 残っている吹き出しの背景が、どれも表示領域の高さに収まる（吹き出しの背景の上端と下端の差が表示領域の高さ以下）ことを確かめる。
        /// 表示領域に収まる吹き出しが消えないことを確かめるテストの前提。
        /// </summary>
        private static void ExpectInsideView(Scene scene, List<BubbleParts> bubbles)
        {
            Assert.That(bubbles, Is.Not.Empty, "ハーネス: 吹き出しが無い");
            var rects = bubbles.Select(b => RectIn(b.Outer, scene.Frame)).ToList();
            var span = rects.Max(r => r.yMax) - rects.Min(r => r.yMin);
            Assert.That(span, Is.LessThan(ViewportHeight), "ハーネス: 吹き出しの並び（高さ " + span + "）が表示領域（高さ " + ViewportHeight + "）に収まらない");
        }

        private void ExpectNoErrors()
        {
            TestContext.WriteLine(Trace());
            Assert.That(_errors, Is.Empty, "エラーが記録された:\n" + string.Join("\n", _errors));
        }

        /// <summary>場面の状態（chatContainer の高さ、吹き出しの本文・タグの数・高さ）を 1 行で。</summary>
        private static string State(Scene scene)
        {
            var bubbles = AllBubbles(scene);
            var field = scene.ChatBot.GetType().GetField("lastBubbleOutsideFOV", InstanceMembers);
            return "chatContainer の高さ " + scene.Content.rect.height
                + (field != null ? "・lastBubbleOutsideFOV " + field.GetValue(scene.ChatBot) : string.Empty)
                + "・吹き出し " + bubbles.Count + " 個 [" + string.Join(", ", bubbles.Select(b => Describe(b) + " GetSize.y " + ((Vector2)InvokeOn(b.Bubble, "GetSize")).y)) + "]";
        }

        private string Trace()
        {
            return "経過:\n  " + string.Join("\n  ", _trace);
        }

        private Sprite NewSprite()
        {
            var texture = new Texture2D(128, 128);
            _assets.Add(texture);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 128, 128), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(30, 30, 30, 30));
            sprite.name = "Background_UI (test)";
            _assets.Add(sprite);
            return sprite;
        }

        private Material NewMaterial(Shader shader, string name, Color mainColor)
        {
            var material = new Material(shader) { name = name };
            _assets.Add(material);
            Assert.That(material.HasProperty(MainColor), Is.True, "ハーネス: 背景マテリアルのシェーダーに " + MainColor + " が無い");
            material.SetColor(MainColor, mainColor);
            return material;
        }

        private GameObject NewChild(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        private static string HandlerName(Scene scene, params Type[] parameters)
        {
            // 継承した MonoBehaviour のプロパティの setter（set_enabled など）を除くため、ChatBot 自身が宣言したメソッドだけを見る
            var methods = scene.ChatBot.GetType().GetMethods(InstanceMembers | BindingFlags.DeclaredOnly)
                .Where(m => m.ReturnType == typeof(void) && !m.IsSpecialName)
                .Where(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))
                .ToList();
            Assert.That(methods.Count, Is.EqualTo(1), "ハーネス: ChatBot に引数 (" + string.Join(", ", parameters.Select(p => p.Name)) + ") のメソッドがちょうど 1 つ無い: " + string.Join(", ", methods.Select(m => m.Name)));
            return methods[0].Name;
        }

        private static void SendText(Scene scene, long turn, string text)
        {
            InvokeOn(scene.ChatBot, HandlerName(scene, typeof(long), typeof(long), typeof(string)), Connection, turn, text);
        }

        private static void SendTools(Scene scene, long turn, params (string Name, bool Ok)[] calls)
        {
            IReadOnlyList<ToolCall> list = calls.Select(call => new ToolCall(call.Name, call.Ok)).ToList();
            InvokeOn(scene.ChatBot, HandlerName(scene, typeof(long), typeof(long), typeof(IReadOnlyList<ToolCall>)), Connection, turn, list);
        }

        private static void SetThinking(Scene scene, bool thinking)
        {
            InvokeOn(scene.ChatBot, HandlerName(scene, typeof(bool)), thinking);
        }

        private static List<BubbleParts> AllBubbles(Scene scene)
        {
            var list = (IList)GetField(scene.ChatBot, "chatBubbles");
            Assert.That(list, Is.Not.Null, "ハーネス: chatBubbles が無い");
            return list.Cast<object>().Select(PartsOf).ToList();
        }

        private static BubbleParts PartsOf(object bubble)
        {
            var parts = new BubbleParts
            {
                Bubble = bubble,
                Text = (RectTransform)InvokeOn(bubble, "GetRectTransform"),
                Outer = (RectTransform)InvokeOn(bubble, "GetOuterRectTransform"),
            };
            Assert.That(parts.Text, Is.Not.Null, "ハーネス: 吹き出しの文字の RectTransform が無い");
            Assert.That(parts.Outer, Is.Not.Null, "ハーネス: 吹き出しの背景の RectTransform が無い");
            return parts;
        }

        private static string GetText(BubbleParts bubble)
        {
            return (string)InvokeOn(bubble.Bubble, "GetText");
        }

        private static List<Transform> FindTagObjects(BubbleParts bubble)
        {
            return bubble.Text.GetComponentsInChildren<Transform>(true).Where(t => t.name == TagName).ToList();
        }

        private static Rect RectIn(RectTransform target, Transform space)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var local = corners.Select(c => (Vector2)space.InverseTransformPoint(c)).ToList();
            return Rect.MinMaxRect(local.Min(p => p.x), local.Min(p => p.y), local.Max(p => p.x), local.Max(p => p.y));
        }

        private static object GetField(Component target, string name)
        {
            var field = target.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: " + target.GetType().Name + " に " + name + " が無い");
            return field.GetValue(target);
        }

        private static void SetField(Component target, string name, object value)
        {
            var field = target.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: " + target.GetType().Name + " に " + name + " が無い");
            field.SetValue(target, value);
        }

        /// <summary>target の、引数の数が arguments と同じインスタンスメソッド name を呼ぶ。中で出た例外は、そのまま出す。</summary>
        private static object InvokeOn(object target, string name, params object[] arguments)
        {
            var methods = target.GetType().GetMethods(InstanceMembers)
                .Where(m => m.Name == name && m.GetParameters().Length == arguments.Length)
                .ToList();
            Assert.That(methods.Count, Is.EqualTo(1), "ハーネス: " + target.GetType().Name + " に引数 " + arguments.Length + " 個の " + name + " がちょうど 1 つ無い");
            try
            {
                return methods[0].Invoke(target, arguments);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                // 呼んだ先の中で出た場所が分かるよう、元のスタックトレースのまま出す
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        private static Type GameType(string fullName)
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            var type = anchor.Assembly.GetType(fullName);
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }
    }
}
