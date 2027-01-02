using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）の返事の吹き出しに付くツールのタグを、実機と同じ構成の場面で確かめる。
    /// 実機と同じ構成とは、吹き出しの親（chatContainer）に VerticalLayoutGroup（padding 0・spacing 64・左上揃え・子の幅と高さを制御して広げる）と
    /// ContentSizeFitter（縦だけ PreferredSize）があり、ChatBot の設定が fontSize 20・bubbleWidth 500・textPadding 24・bubbleSpacing 10・bottomPadding 10 で、
    /// 背景のスプライトが 9 分割の枠 30px・100 pixelsPerUnit のものであること。
    /// タグの背景は角丸の四角として描かれる。描かれる角の半径は、スプライトの枠の幅を Image の pixelsPerUnit × pixelsPerUnitMultiplier で割った値で、
    /// 枠の合計が部品の幅（高さ）を越える軸では Unity が部品の大きさに合わせて縮めた値である。
    /// タグ付きの吹き出しが並んでも、レイアウトの再構築と ChatBot の位置決めのあとで、背景の矩形は上下の吹き出しと交わらず、背景の間隔と
    /// 一番下の吹き出しの背景の下端は、同じ会話でタグが届かなかったときと同じで、タグは自分の吹き出しの背景の内側にある。
    /// 位置は画面の上で動かない枠（chatContainer の親）の座標で比べる。
    /// EditMode では Unity のメッセージは呼ばれないので、Initialize・ハンドラー・LateUpdate・UpdateBubblePositions は反射で呼び、
    /// 1 フレームを「LateUpdate → Canvas.ForceUpdateCanvases」で表す。asmdef から Assembly-CSharp は参照できないので、型とフィールドは名前で取る。
    /// </summary>
    public class ChatBotToolTagsLayoutTests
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

        // 実機の chatContainer の幅（452.75）になる、chatContainer の親の幅。chatContainer の sizeDelta.x は 16.75
        private const float ViewportWidth = 436f;
        private const float ViewportHeight = 800f;
        private const float ContentExtraWidth = 16.75f;

        // 実機の背景のスプライト（Background_UI.png）の 9 分割の枠と pixelsPerUnit
        private const float SpriteBorder = 30f;
        private const float SpritePixelsPerUnit = 100f;

        // 角の半径は、タグの高さのこの割合以下なら角丸の四角に見える
        private const float MaxCornerRatio = 1f / 3f;

        // タグの背景の角の半径の、タグの高さに対する割合
        private const float TagCornerRatio = 0.25f;

        // ChatBot の bubbleCornerRadius の既定
        private const float DefaultBubbleCornerRadius = 16f;

        private const float Tolerance = 1e-2f;

        private const long Connection = 1;

        private static readonly (string Name, bool Ok)[] Calls =
        {
            ("web__search", true),
            ("memory_search", false),
        };

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();

        /// <summary>タグの吹き出しのでき方。</summary>
        public enum TagBubble
        {
            /// <summary>本文の届いた返事にタグが届く。</summary>
            WithText,

            /// <summary>吹き出しの無い返事にタグが届き、本文が空の吹き出しができる。</summary>
            EmptyText,

            /// <summary>考え中の吹き出しが表示中にタグが届き、考え中の吹き出しが本文の空のタグの吹き出しになる。</summary>
            FromThinking,
        }

        [TearDown]
        public void DestroyCreatedObjects()
        {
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
        }

        [Test]
        public void TestMode_RemainsVisibleWhileTypingAndClearsOnDisconnect()
        {
            var link = NewObject("BrainLink (test)").AddComponent(GameType("VRMate.BrainLink"));
            InvokeOn(link, "Awake");
            try
            {
                var scene = Arrange();
                Initialize(scene);
                var input = scene.Menu.GetComponentInChildren<InputField>();
                input.SetTextWithoutNotify("書きかけ");

                Text VisibleTestModeLabel()
                {
                    InvokeOn(scene.ChatBot, "RefreshTestModeIndicator");
                    return scene.Menu.GetComponentsInChildren<Text>().SingleOrDefault(text =>
                        text.isActiveAndEnabled && text.text == "テスト中");
                }

                Assert.That(VisibleTestModeLabel(), Is.Null);
                var draft = input.textComponent.rectTransform;
                var originalWidth = draft.rect.width;
                InvokeOn(link, "Dispatch", new LinkEvent(LinkEventKind.Message, "{\"type\":\"test_mode\",\"state\":\"on\"}"));
                var label = VisibleTestModeLabel();
                Assert.That(label, Is.Not.Null);
                Assert.That(draft.rect.width, Is.EqualTo(originalWidth).Within(Tolerance));
                var border = RectIn((RectTransform)input.transform.Find("Border"), draft);
                var badge = RectIn(label.rectTransform, draft);
                Assert.That(badge.width, Is.GreaterThan(0f));
                Assert.That(badge.height, Is.GreaterThan(0f));
                Assert.That(badge.yMax, Is.LessThan(border.yMin));
                Assert.That(badge.xMax, Is.EqualTo(border.xMax).Within(Tolerance));
                InvokeOn(link, "Dispatch", new LinkEvent(LinkEventKind.Disconnected, null));
                Assert.That(VisibleTestModeLabel(), Is.Null);
                Assert.That(draft.rect.width, Is.EqualTo(originalWidth).Within(Tolerance));
                Assert.That(input.text, Is.EqualTo("書きかけ"));
            }
            finally
            {
                // EditMode では手で呼んだ Awake に対応するシングルトンの解除も行う。
                InvokeOn(link, "OnDestroy");
            }
        }

        // ---- タグの背景の形 ----

        /// <summary>
        /// タグの背景は角丸の四角として描かれる。描かれる角の半径は、どの角でも縦横とも 0 より大きく、タグの高さの 3 分の 1 以下である。
        /// 本文のある吹き出しのタグも、本文が空の吹き出しのタグも同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TagBackground_IsRoundedRectangle_WithCornerRadiusUpToThirdOfTagHeight(bool withText)
        {
            var scene = Arrange();
            Initialize(scene);
            if (withText)
            {
                SendText(scene, 1, "調べました。");
            }

            SendTools(scene, 1, Calls);
            Frame(scene);

            var tags = FindTagBackgrounds(LastBubble(scene));
            foreach (var tag in tags)
            {
                var height = tag.rectTransform.rect.height;
                Assert.That(height, Is.GreaterThan(0f), "タグの高さが 0");
                var corners = DrawnCornerRadii(tag);
                var name = "タグ（高さ " + height + "）の背景の角の半径 " + DescribeCorners(corners) + "・" + DescribeImage(tag);
                Assert.That(corners.Min(), Is.GreaterThan(Tolerance), name + " に 0 のものがある（角が丸くない）");
                Assert.That(corners.Max(), Is.LessThanOrEqualTo(height * MaxCornerRatio + Tolerance), name + " が高さの 3 分の 1（" + height * MaxCornerRatio + "）より大きい（角丸の四角に見えない）");
            }
        }

        /// <summary>
        /// ツールタグの背景の角の半径は、ChatBot の bubbleCornerRadius に関わらず（既定の 16・3・0）、どの角でも縦横ともタグの高さの 4 分の 1 である。
        /// </summary>
        [TestCase(null)]
        [TestCase(3f)]
        [TestCase(0f)]
        public void TagBackground_CornerRadius_IsQuarterOfTagHeight_RegardlessOfBubbleCornerRadius(float? bubbleCornerRadius)
        {
            var scene = Arrange();
            if (bubbleCornerRadius.HasValue)
            {
                SetBubbleCornerRadius(scene, bubbleCornerRadius.Value);
            }

            Initialize(scene);
            SendText(scene, 1, "調べました。");
            SendTools(scene, 1, Calls);
            Frame(scene);

            var tags = FindTagBackgrounds(LastBubble(scene));
            foreach (var tag in tags)
            {
                var height = tag.rectTransform.rect.height;
                Assert.That(height, Is.GreaterThan(0f), "タグの高さが 0");
                var expected = height * TagCornerRatio;
                var corners = DrawnCornerRadii(tag);
                var name = "bubbleCornerRadius " + (bubbleCornerRadius.HasValue ? bubbleCornerRadius.Value.ToString() : "既定") + " で、タグ（高さ " + height + "）の背景の角の半径 "
                    + DescribeCorners(corners) + "・期待 " + expected + "・" + DescribeImage(tag);
                Assert.That(corners.Min(), Is.EqualTo(expected).Within(Tolerance), name);
                Assert.That(corners.Max(), Is.EqualTo(expected).Within(Tolerance), name);
            }
        }

        /// <summary>
        /// 吹き出し自身の背景の角は、ChatBot の bubbleCornerRadius（既定の 16）の半径で描かれる。
        /// タグの無い吹き出しも、タグ付きの吹き出し（本文あり・本文が空）も同じ。
        /// </summary>
        [Test]
        public void BubbleBackground_CornerRadius_IsBubbleCornerRadius_WithOrWithoutTags()
        {
            var scene = Arrange();
            Initialize(scene);
            SendText(scene, 1, "タグの無い返事。");
            SendText(scene, 2, "調べました。");
            SendTools(scene, 2, Calls);
            SendTools(scene, 3, Calls);
            Frame(scene);

            var bubbles = AllBubbles(scene);
            Assert.That(bubbles.Count, Is.EqualTo(3), "ハーネス: 吹き出しの数");
            var sprite = (Sprite)GetField(scene.ChatBot, "sprite");
            Assert.That(sprite, Is.SameAs(scene.Sprite), "ハーネス: ChatBot のスプライトが場面のスプライトではない");
            foreach (var bubble in bubbles)
            {
                var background = bubble.Outer.GetComponent<Image>();
                Assert.That(background, Is.Not.Null, "ハーネス: 吹き出しの背景に Image が無い");
                var name = "「" + GetText(bubble) + "」の背景";
                Assert.That(background.overrideSprite, Is.SameAs(sprite), name + " のスプライトが ChatBot のスプライトではない");
                var expected = DefaultBubbleCornerRadius;
                var size = background.rectTransform.rect.size;
                Assert.That(Mathf.Min(size.x, size.y), Is.GreaterThanOrEqualTo(2 * expected), "ハーネス: " + name + " の大きさ " + size + " が角の半径 " + expected + " の 2 倍より小さく、Unity が角を縮める");
                var corners = DrawnCornerRadii(background);
                Assert.That(corners.Min(), Is.EqualTo(expected).Within(Tolerance), name + " の角の半径 " + DescribeCorners(corners) + "・" + DescribeImage(background));
                Assert.That(corners.Max(), Is.EqualTo(expected).Within(Tolerance), name + " の角の半径 " + DescribeCorners(corners) + "・" + DescribeImage(background));
            }
        }

        // ---- 実機の構成での並び方 ----

        /// <summary>
        /// 実機と同じ構成で、タグ付きの吹き出し（本文あり・本文が空・考え中の吹き出しから変わったもの）が、上に吹き出しがあり下に別の返事の吹き出しが増えても、
        /// レイアウトの再構築と位置決めのあと（最後が再構築でも位置決めでも）、どの 2 つの吹き出しの背景の矩形も交わらない。
        /// </summary>
        [TestCase(TagBubble.WithText, true)]
        [TestCase(TagBubble.WithText, false)]
        [TestCase(TagBubble.EmptyText, true)]
        [TestCase(TagBubble.EmptyText, false)]
        [TestCase(TagBubble.FromThinking, true)]
        [TestCase(TagBubble.FromThinking, false)]
        public void BubbleBackgrounds_DoNotOverlap_WithTagBubbleBetweenOthers(TagBubble kind, bool endWithRebuild)
        {
            var scene = Arrange();
            Initialize(scene);
            Conversation(scene, kind, true);
            Settle(scene, endWithRebuild);

            var bubbles = ExpectBubbles(scene, kind, true);
            ExpectNoOverlap(scene, bubbles, Context(kind, true, endWithRebuild));
        }

        /// <summary>
        /// 実機と同じ構成で、吹き出しどうしの背景の間隔（上の背景の下端から下の背景の上端まで）は、タグ付きの吹き出し（本文あり・本文が空・考え中の吹き出しから変わったもの）の上でも下でも、
        /// 同じ会話でタグが届かなかったときの間隔と同じである。タグ付きの吹き出しが一番下でも、その下に別の返事の吹き出しが増えても、最後が再構築でも位置決めでも同じ。
        /// </summary>
        [TestCase(TagBubble.WithText, true, true)]
        [TestCase(TagBubble.WithText, true, false)]
        [TestCase(TagBubble.WithText, false, true)]
        [TestCase(TagBubble.WithText, false, false)]
        [TestCase(TagBubble.EmptyText, true, true)]
        [TestCase(TagBubble.EmptyText, true, false)]
        [TestCase(TagBubble.EmptyText, false, true)]
        [TestCase(TagBubble.EmptyText, false, false)]
        [TestCase(TagBubble.FromThinking, true, true)]
        [TestCase(TagBubble.FromThinking, true, false)]
        [TestCase(TagBubble.FromThinking, false, true)]
        [TestCase(TagBubble.FromThinking, false, false)]
        public void BubbleBackgrounds_KeepUntaggedSpacing_WithTagBubble(TagBubble kind, bool replyBelow, bool endWithRebuild)
        {
            var reference = UntaggedReference(kind, replyBelow, endWithRebuild);
            var expected = Gaps(reference, AllBubbles(reference));

            var scene = Arrange();
            Initialize(scene);
            Conversation(scene, kind, replyBelow);
            Settle(scene, endWithRebuild);

            var bubbles = ExpectBubbles(scene, kind, replyBelow);
            var gaps = Gaps(scene, bubbles);
            for (var i = 0; i < gaps.Count; i++)
            {
                Assert.That(gaps[i], Is.EqualTo(expected[i]).Within(Tolerance),
                    Context(kind, replyBelow, endWithRebuild) + ": " + i + " 番目「" + GetText(bubbles[i]) + "」と " + (i + 1) + " 番目「" + GetText(bubbles[i + 1]) + "」の背景の間隔が、タグの無いときの間隔（"
                    + string.Join(", ", expected) + "）と違う\n" + Dump(scene) + "\nタグの無いとき:\n" + Dump(reference));
            }
        }

        /// <summary>
        /// 実機と同じ構成で、タグ付きの吹き出し（本文あり・本文が空・考え中の吹き出しから変わったもの）が一番下のとき、その背景の下端は、
        /// 同じ会話でタグが届かなかったとき（一番下がタグの無い吹き出しのとき）と同じ高さにあり、入力欄の側へはみ出さない。最後が再構築でも位置決めでも同じ。
        /// </summary>
        [TestCase(TagBubble.WithText, true)]
        [TestCase(TagBubble.WithText, false)]
        [TestCase(TagBubble.EmptyText, true)]
        [TestCase(TagBubble.EmptyText, false)]
        [TestCase(TagBubble.FromThinking, true)]
        [TestCase(TagBubble.FromThinking, false)]
        public void LowestBubbleBackground_StaysAtUntaggedBottom_WhenTagBubbleIsLast(TagBubble kind, bool endWithRebuild)
        {
            var reference = UntaggedReference(kind, false, endWithRebuild);
            var expected = BackgroundIn(AllBubbles(reference).Last(), reference).yMin;

            var scene = Arrange();
            Initialize(scene);
            Conversation(scene, kind, false);
            Settle(scene, endWithRebuild);

            var bubbles = ExpectBubbles(scene, kind, false);
            var lowest = BackgroundIn(bubbles.Last(), scene);
            Assert.That(lowest.yMin, Is.EqualTo(expected).Within(Tolerance),
                Context(kind, false, endWithRebuild) + ": 一番下のタグ付きの吹き出しの背景 " + Describe(lowest) + " の下端が、タグの無いときの下端（" + expected + "）と違う\n" + Dump(scene));
        }

        /// <summary>
        /// 実機と同じ構成で、タグ付きの吹き出し（本文あり・本文が空・考え中の吹き出しから変わったもの）のタグは、レイアウトの再構築と位置決めのあとも、
        /// その吹き出しの背景の矩形の内側にある。タグ付きの吹き出しが一番下でも、その下に別の返事の吹き出しが増えても、最後が再構築でも位置決めでも同じ。
        /// </summary>
        [TestCase(TagBubble.WithText, true, true)]
        [TestCase(TagBubble.WithText, true, false)]
        [TestCase(TagBubble.WithText, false, true)]
        [TestCase(TagBubble.WithText, false, false)]
        [TestCase(TagBubble.EmptyText, true, true)]
        [TestCase(TagBubble.EmptyText, true, false)]
        [TestCase(TagBubble.EmptyText, false, true)]
        [TestCase(TagBubble.EmptyText, false, false)]
        [TestCase(TagBubble.FromThinking, true, true)]
        [TestCase(TagBubble.FromThinking, true, false)]
        [TestCase(TagBubble.FromThinking, false, true)]
        [TestCase(TagBubble.FromThinking, false, false)]
        public void Tags_StayInsideOwnBubbleBackground_AfterLayout(TagBubble kind, bool replyBelow, bool endWithRebuild)
        {
            var scene = Arrange();
            Initialize(scene);
            Conversation(scene, kind, replyBelow);
            Settle(scene, endWithRebuild);

            var bubbles = ExpectBubbles(scene, kind, replyBelow);
            var tagged = bubbles[2];
            var background = BackgroundIn(tagged, scene);
            foreach (var tag in FindTagBackgrounds(tagged))
            {
                var rect = RectIn(tag.rectTransform, scene.Frame);
                Assert.That(Contains(background, rect), Is.True,
                    Context(kind, replyBelow, endWithRebuild) + ": タグ " + Describe(rect) + " が吹き出しの背景 " + Describe(background) + " の内側にない\n" + Dump(scene));
            }
        }

        /// <summary>
        /// 実機と同じ構成で、タグの無い吹き出しだけが並ぶとき（考え中の吹き出しに本文が届いたものを含む）、レイアウトの再構築と位置決めのあと（最後が再構築でも位置決めでも）、
        /// どの 2 つの吹き出しの背景の矩形も交わらない。
        /// </summary>
        [TestCase(TagBubble.WithText, true)]
        [TestCase(TagBubble.WithText, false)]
        [TestCase(TagBubble.FromThinking, true)]
        [TestCase(TagBubble.FromThinking, false)]
        public void UntaggedBubbles_DoNotOverlap(TagBubble kind, bool endWithRebuild)
        {
            var scene = UntaggedReference(kind, true, endWithRebuild);

            ExpectNoOverlap(scene, AllBubbles(scene), "タグの無い会話（" + kind + "）・最後が" + (endWithRebuild ? "再構築" : "位置決め"));
        }

        // ---- ハーネス ----

        /// <summary>作った場面。Frame は chatContainer の親（画面の上で動かない枠）、Content は chatContainer。</summary>
        private sealed class Scene
        {
            public GameObject Menu;
            public Component ChatBot;
            public Sprite Sprite;
            public RectTransform Frame;
            public RectTransform Content;
        }

        /// <summary>吹き出し（Bubble のインスタンス）と、その文字（GetRectTransform）・背景（GetOuterRectTransform）。</summary>
        private sealed class BubbleParts
        {
            public object Bubble;
            public RectTransform Text;
            public RectTransform Outer;
        }

        /// <summary>
        /// 実機と同じ構成の場面を作る。ルートの Canvas の下の開いたチャット画面（menu）に、ChatBot と、chatContainer の親（Frame）と、入力欄の親を置く。
        /// chatContainer は Frame の上端に左右いっぱいで付き（下端が Frame の上端、pivot (0, 0)）、VerticalLayoutGroup と ContentSizeFitter を持つ。
        /// AddBubble がコルーチンを始めないよう autoScrollOnNewMessage は false にする。
        /// </summary>
        private Scene Arrange()
        {
            var root = NewObject("Canvas (test)");
            root.AddComponent<RectTransform>();
            var rootCanvas = root.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scene = new Scene();
            scene.Menu = NewChild("ChatMenuPanel (test)", root.transform);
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
            SetField(scene.ChatBot, "fontSize", FontSize);
            SetField(scene.ChatBot, "bubbleWidth", BubbleWidth);
            SetField(scene.ChatBot, "textPadding", TextPadding);
            SetField(scene.ChatBot, "bubbleSpacing", BubbleSpacing);
            SetField(scene.ChatBot, "bottomPadding", BottomPadding);

            scene.Sprite = NewSprite();
            SetField(scene.ChatBot, "roundedSprite16", scene.Sprite);
            SetField(scene.ChatBot, "roundedSprite32", scene.Sprite);
            SetField(scene.ChatBot, "roundedSprite64", scene.Sprite);

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(BubbleShaderPath);
            Assert.That(shader, Is.Not.Null, "ハーネス: " + BubbleShaderPath + " を読めない");
            SetField(scene.ChatBot, "playerMaterial", NewMaterial(shader, "PlayerBubble (test)", new Color(0.9f, 0.1f, 0.2f, 1f)));
            SetField(scene.ChatBot, "aiMaterial", NewMaterial(shader, "AiBubble (test)", new Color(0.1f, 0.8f, 0.3f, 1f)));

            Assert.That(rootCanvas.isRootCanvas, Is.True, "ハーネス: 場面のルートの Canvas がルートになっていない");
            Assert.That(scene.Menu.activeInHierarchy, Is.True, "ハーネス: チャット画面が開いていない");
            Canvas.ForceUpdateCanvases();
            Assert.That(scene.Content.rect.width, Is.EqualTo(ViewportWidth + ContentExtraWidth).Within(Tolerance), "ハーネス: chatContainer の幅");
            return scene;
        }

        /// <summary>実機の背景のスプライトと同じ比率（9 分割の枠が四辺とも 30px、100 pixelsPerUnit）のスプライト。テクスチャは実行時に作る。</summary>
        private Sprite NewSprite()
        {
            var texture = new Texture2D(128, 128);
            _assets.Add(texture);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 128, 128), new Vector2(0.5f, 0.5f), SpritePixelsPerUnit, 0, SpriteMeshType.FullRect,
                new Vector4(SpriteBorder, SpriteBorder, SpriteBorder, SpriteBorder));
            sprite.name = "Background_UI (test)";
            _assets.Add(sprite);
            Assert.That(sprite.border, Is.EqualTo(new Vector4(SpriteBorder, SpriteBorder, SpriteBorder, SpriteBorder)), "ハーネス: スプライトの枠");
            Assert.That(sprite.pixelsPerUnit, Is.EqualTo(SpritePixelsPerUnit).Within(Tolerance), "ハーネス: スプライトの pixelsPerUnit");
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

        private static void Initialize(Scene scene)
        {
            InvokeOn(scene.ChatBot, "Initialize");
            Assert.That(AllBubbles(scene), Is.Empty, "ハーネス: Initialize のあとに吹き出しがある");
        }

        /// <summary>
        /// 会話を進める。上から、自分の発言の吹き出し、前の返事（返事 1）の吹き出し、kind のでき方の返事 2 の吹き出し、replyBelow なら返事 3 の吹き出し。
        /// withTags が false なら返事 2 にタグを届けない（本文あり・本文が空なら本文、考え中なら考え中の吹き出しに本文を届ける）。
        /// どの出来事のあとも 1 フレーム進める。
        /// </summary>
        private static void Conversation(Scene scene, TagBubble kind, bool replyBelow, bool withTags = true)
        {
            InvokeOn(scene.ChatBot, "AddBubble", "こんにちは。", true);
            Frame(scene);
            SendText(scene, 1, "前の返事です。");
            Frame(scene);

            switch (kind)
            {
                case TagBubble.WithText:
                    SendText(scene, 2, "調べました。");
                    Frame(scene);
                    if (withTags)
                    {
                        SendTools(scene, 2, Calls);
                        Frame(scene);
                    }

                    break;
                case TagBubble.EmptyText:
                    if (withTags)
                    {
                        SendTools(scene, 2, Calls);
                    }
                    else
                    {
                        SendText(scene, 2, "調べました。");
                    }

                    Frame(scene);
                    break;
                case TagBubble.FromThinking:
                    SetThinking(scene, true);
                    Frame(scene);
                    Assert.That(AllBubbles(scene).Count, Is.EqualTo(3), "ハーネス: 考え中の吹き出しができていない");
                    var thinking = AllBubbles(scene).Last().Bubble;
                    if (withTags)
                    {
                        SendTools(scene, 2, Calls);
                    }
                    else
                    {
                        SendText(scene, 2, "調べました。");
                    }

                    Frame(scene);
                    SetThinking(scene, false);
                    Frame(scene);
                    Assert.That(AllBubbles(scene).Last().Bubble, Is.SameAs(thinking), "ハーネス: 考え中の吹き出しが返事 2 の吹き出しになっていない");
                    break;
            }

            if (replyBelow)
            {
                SendText(scene, 3, "次の返事です。");
                Frame(scene);
            }
        }

        /// <summary>1 フレーム（LateUpdate のあと Canvas の更新）。</summary>
        private static void Frame(Scene scene)
        {
            InvokeOn(scene.ChatBot, "LateUpdate");
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>レイアウトの再構築（Canvas の更新と、chatContainer の即時の再構築）。</summary>
        private static void Rebuild(Scene scene)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scene.Content);
        }

        /// <summary>「レイアウトの再構築 → 位置決め」を 3 回繰り返し、endWithRebuild なら最後にもう一度再構築する。</summary>
        private static void Settle(Scene scene, bool endWithRebuild)
        {
            for (var i = 0; i < 3; i++)
            {
                Rebuild(scene);
                InvokeOn(scene.ChatBot, "UpdateBubblePositions");
            }

            if (endWithRebuild)
            {
                Rebuild(scene);
            }
        }

        private static string Context(TagBubble kind, bool replyBelow, bool endWithRebuild)
        {
            return kind + (replyBelow ? "・下に返事あり" : "・一番下") + "・最後が" + (endWithRebuild ? "再構築" : "位置決め");
        }

        /// <summary>会話の吹き出しが上から 4 つ（replyBelow でなければ 3 つ）で、タグが返事 2 の吹き出しにだけあり、本文が kind のとおりであることを確かめて返す。</summary>
        private static List<BubbleParts> ExpectBubbles(Scene scene, TagBubble kind, bool replyBelow)
        {
            var bubbles = AllBubbles(scene);
            Assert.That(bubbles.Count, Is.EqualTo(replyBelow ? 4 : 3), "ハーネス: 吹き出しの数\n" + Dump(scene));
            for (var i = 0; i < bubbles.Count; i++)
            {
                Assert.That(FindTagObjects(bubbles[i]).Count, Is.EqualTo(i == 2 ? Calls.Length : 0), "ハーネス: " + i + " 番目の吹き出しのタグの数\n" + Dump(scene));
            }

            Assert.That(GetText(bubbles[2]), Is.EqualTo(kind == TagBubble.WithText ? "調べました。" : string.Empty), "ハーネス: タグ付きの吹き出しの本文");
            return bubbles;
        }

        private static void ExpectNoOverlap(Scene scene, List<BubbleParts> bubbles, string context)
        {
            var rects = bubbles.Select(b => BackgroundIn(b, scene)).ToList();
            for (var i = 0; i < rects.Count; i++)
            {
                for (var j = i + 1; j < rects.Count; j++)
                {
                    var a = rects[i];
                    var b = rects[j];
                    var overlap = a.xMin < b.xMax - Tolerance && b.xMin < a.xMax - Tolerance && a.yMin < b.yMax - Tolerance && b.yMin < a.yMax - Tolerance;
                    Assert.That(overlap, Is.False, context + ": " + i + " 番目「" + GetText(bubbles[i]) + "」の背景 " + Describe(a) + " と " + j + " 番目「" + GetText(bubbles[j]) + "」の背景 " + Describe(b) + " が重なる\n" + Dump(scene));
                }
            }
        }

        /// <summary>
        /// kind と replyBelow が同じで、返事 2 にタグを届けない会話を、別の場面で進めて落ち着かせる。
        /// 吹き出しの数が同じで、タグが 1 つも無く、どの吹き出しにも本文があることを確かめて返す。
        /// </summary>
        private Scene UntaggedReference(TagBubble kind, bool replyBelow, bool endWithRebuild)
        {
            var reference = Arrange();
            Initialize(reference);
            Conversation(reference, kind, replyBelow, false);
            Settle(reference, endWithRebuild);
            var bubbles = AllBubbles(reference);
            Assert.That(bubbles.Count, Is.EqualTo(replyBelow ? 4 : 3), "ハーネス: タグの届かない会話の吹き出しの数\n" + Dump(reference));
            Assert.That(bubbles.Sum(b => FindTagObjects(b).Count), Is.Zero, "ハーネス: タグの届かない会話にタグがある");
            Assert.That(bubbles.All(b => GetText(b).Length > 0), Is.True, "ハーネス: タグの届かない会話に本文の空の吹き出しがある\n" + Dump(reference));
            return reference;
        }

        /// <summary>上から順に、隣り合う 2 つの吹き出しの背景の間隔（上の背景の下端 − 下の背景の上端）。</summary>
        private static List<float> Gaps(Scene scene, List<BubbleParts> bubbles)
        {
            var rects = bubbles.Select(b => BackgroundIn(b, scene)).ToList();
            var gaps = new List<float>();
            for (var i = 0; i + 1 < rects.Count; i++)
            {
                gaps.Add(rects[i].yMin - rects[i + 1].yMax);
            }

            Assert.That(gaps, Is.Not.Empty, "ハーネス: 間隔を測る吹き出しが 2 つ以上無い");
            return gaps;
        }

        /// <summary>吹き出しの背景の矩形を、Frame（画面の上で動かない枠）の座標で。</summary>
        private static Rect BackgroundIn(BubbleParts bubble, Scene scene)
        {
            return RectIn(bubble.Outer, scene.Frame);
        }

        /// <summary>
        /// Image が描く角の半径を、左下・右下・右上・左上の角の横と縦の 8 つで返す。
        /// スプライトの枠の幅を pixelsPerUnit × pixelsPerUnitMultiplier で割り、枠の合計が矩形の幅（高さ）を越える軸では、Unity と同じく矩形に合わせて縮める。
        /// </summary>
        private static float[] DrawnCornerRadii(Image image)
        {
            var sprite = image.overrideSprite;
            Assert.That(sprite, Is.Not.Null, "ハーネス: " + image.name + " にスプライトが無い");
            var unitsPerPixel = image.pixelsPerUnit * image.pixelsPerUnitMultiplier;
            Assert.That(unitsPerPixel, Is.GreaterThan(0f), "ハーネス: " + image.name + " の pixelsPerUnit × pixelsPerUnitMultiplier が 0");
            var border = sprite.border / unitsPerPixel;
            var size = image.rectTransform.rect.size;
            var horizontal = border.x + border.z;
            var vertical = border.y + border.w;
            var sx = horizontal > size.x && horizontal > 0f ? size.x / horizontal : 1f;
            var sy = vertical > size.y && vertical > 0f ? size.y / vertical : 1f;
            var left = border.x * sx;
            var right = border.z * sx;
            var bottom = border.y * sy;
            var top = border.w * sy;
            return new[] { left, bottom, right, bottom, right, top, left, top };
        }

        private static string DescribeCorners(float[] corners)
        {
            return "[" + string.Join(", ", corners.Select(c => c.ToString("0.###"))) + "]";
        }

        private static string DescribeImage(Image image)
        {
            var sprite = image.overrideSprite;
            return "type=" + image.type + " sprite=" + (sprite != null ? sprite.name + " border=" + sprite.border + " spritePPU=" + sprite.pixelsPerUnit : "null")
                + " pixelsPerUnit=" + image.pixelsPerUnit + " multiplier=" + image.pixelsPerUnitMultiplier
                + " referencePPU=" + (image.canvas != null ? image.canvas.referencePixelsPerUnit.ToString() : "null") + " rect=" + image.rectTransform.rect;
        }

        /// <summary>場面の吹き出しの状態（文字の RectTransform と、背景の Frame での矩形）を 1 行ずつ。</summary>
        private static string Dump(Scene scene)
        {
            var lines = new List<string>
            {
                "  chatContainer: rect " + Describe(RectIn(scene.Content, scene.Frame)) + " sizeDelta " + scene.Content.sizeDelta + " anchoredPosition " + scene.Content.anchoredPosition,
            };
            foreach (var bubble in AllBubbles(scene))
            {
                var text = bubble.Text;
                lines.Add("  「" + GetText(bubble) + "」 anchorMin " + text.anchorMin + " anchorMax " + text.anchorMax + " pivot " + text.pivot
                    + " anchoredPosition " + text.anchoredPosition + " sizeDelta " + text.sizeDelta
                    + " タグ " + FindTagObjects(bubble).Count + " 個"
                    + " GetSize " + InvokeOn(bubble.Bubble, "GetSize")
                    + " 背景 " + Describe(BackgroundIn(bubble, scene)) + " 文字 " + Describe(RectIn(text, scene.Frame)));
            }

            return string.Join("\n", lines);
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

        /// <summary>TextAppended のハンドラー（引数 (long, long, string)）で、返事 turn に本文を届ける。</summary>
        private static void SendText(Scene scene, long turn, string text)
        {
            InvokeOn(scene.ChatBot, HandlerName(scene, typeof(long), typeof(long), typeof(string)), Connection, turn, text);
        }

        /// <summary>ToolsReported のハンドラー（引数 (long, long, IReadOnlyList&lt;ToolCall&gt;)）で、返事 turn に呼び出しを届ける。</summary>
        private static void SendTools(Scene scene, long turn, params (string Name, bool Ok)[] calls)
        {
            IReadOnlyList<ToolCall> list = calls.Select(call => new ToolCall(call.Name, call.Ok)).ToList();
            InvokeOn(scene.ChatBot, HandlerName(scene, typeof(long), typeof(long), typeof(IReadOnlyList<ToolCall>)), Connection, turn, list);
        }

        /// <summary>ThinkingChanged のハンドラー（引数 (bool)）で、考え中かどうかを届ける。</summary>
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

        private static BubbleParts LastBubble(Scene scene)
        {
            var bubbles = AllBubbles(scene);
            Assert.That(bubbles, Is.Not.Empty, "吹き出しが 1 つも無い");
            return bubbles.Last();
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

        /// <summary>吹き出しの文字の GameObject の子孫（非アクティブを含む）で、名前が "ToolTag" のもの（階層の順）。</summary>
        private static List<Transform> FindTagObjects(BubbleParts bubble)
        {
            return bubble.Text.GetComponentsInChildren<Transform>(true).Where(t => t.name == TagName).ToList();
        }

        /// <summary>"ToolTag" の GameObject の背景の Image（階層の順）。1 つも無いか、Image の無いものがあれば失敗する。</summary>
        private static List<Image> FindTagBackgrounds(BubbleParts bubble)
        {
            var images = new List<Image>();
            foreach (var found in FindTagObjects(bubble))
            {
                var image = found.GetComponent<Image>();
                Assert.That(image, Is.Not.Null, TagName + " に背景の Image が無い");
                images.Add(image);
            }

            Assert.That(images, Is.Not.Empty, "吹き出しに " + TagName + " が 1 つも無い");
            return images;
        }

        /// <summary>target の 4 隅を space のローカル座標へ移した外接矩形。</summary>
        private static Rect RectIn(RectTransform target, Transform space)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var local = corners.Select(c => (Vector2)space.InverseTransformPoint(c)).ToList();
            return Rect.MinMaxRect(local.Min(p => p.x), local.Min(p => p.y), local.Max(p => p.x), local.Max(p => p.y));
        }

        private static bool Contains(Rect outer, Rect inner)
        {
            return inner.xMin >= outer.xMin - Tolerance && inner.xMax <= outer.xMax + Tolerance && inner.yMin >= outer.yMin - Tolerance && inner.yMax <= outer.yMax + Tolerance;
        }

        private static string Describe(Rect rect)
        {
            return "(" + rect.xMin + ", " + rect.yMin + ")-(" + rect.xMax + ", " + rect.yMax + ")";
        }

        private static object GetField(Component target, string name)
        {
            var field = target.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: " + target.GetType().Name + " に " + name + " が無い");
            return field.GetValue(target);
        }

        /// <summary>ChatBot の公開フィールド bubbleCornerRadius（float）を設定する。無い・公開でない・型が違うときは、その旨で失敗する。</summary>
        private static void SetBubbleCornerRadius(Scene scene, float radius)
        {
            var field = scene.ChatBot.GetType().GetField("bubbleCornerRadius", InstanceMembers);
            Assert.That(field, Is.Not.Null, "ChatBot に bubbleCornerRadius が無い");
            Assert.That(field.IsPublic, Is.True, "ChatBot の bubbleCornerRadius が公開フィールドではない");
            Assert.That(field.FieldType, Is.EqualTo(typeof(float)), "ChatBot の bubbleCornerRadius の型");
            field.SetValue(scene.ChatBot, radius);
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
            catch (TargetInvocationException e)
            {
                throw e.InnerException ?? e;
            }
        }

        /// <summary>Assembly-CSharp（VRMate.WalkPlayer がある assembly）の型。</summary>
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
