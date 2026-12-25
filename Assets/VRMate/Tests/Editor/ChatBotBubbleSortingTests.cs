using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）の吹き出しと入力欄で、開いているチャット画面では、いつ作られたかに関わらず文字の Canvas が背景の Canvas より手前に描かれることを確かめる。
    /// 吹き出し・入力欄は、文字の GameObject と、その子の背景（Image）の GameObject がそれぞれ Canvas を持ち、overrideSorting と sortingOrder で重なりを決める
    /// （吹き出しは文字 2・背景 1、入力欄はどちらも 2 で、階層順で文字が後に描かれる）。
    /// Unity は非アクティブな階層の中の Canvas に書いた overrideSorting を反映しないので、チャット画面が閉じている間に作ったものは、開いた後の最初の LateUpdate で揃える。
    /// EditMode では Unity のメッセージ（LateUpdate など）は呼ばれないので、「チャット画面の menu を SetActive(true) にし、ChatBot の LateUpdate を反射で 1 回呼ぶ」を開いた後の最初のフレームとして扱う。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取り、Initialize・AddBubble・LateUpdate は反射で呼ぶ。
    /// 場面はシーンと同じ形の階層（ルートの Canvas の下のチャット画面の menu に入力欄の置き場、その子孫に ChatBot と吹き出しの置き場）を作る。
    /// renderOrder は Canvas.ForceUpdateCanvases の後で読む。
    /// </summary>
    public class ChatBotBubbleSortingTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // 吹き出しの文字と背景の sortingOrder（Bubble が書く値）
        private const int BubbleTextOrder = 2;
        private const int BubbleBackgroundOrder = 1;

        // 入力欄の文字と背景の sortingOrder（InputBubble が書き直す値）
        private const int InputOrder = 2;

        private readonly List<GameObject> _created = new List<GameObject>();

        [Test]
        public void InputPreviewsHalfOfFourthLineAndScrollsWithoutChangingTheDraft()
        {
            var scene = Arrange();
            Initialize(scene);
            scene.Menu.SetActive(true);
            var field = scene.Menu.GetComponentInChildren<UnityEngine.UI.InputField>();
            const string draft = "one\ntwo\nthree\nfour\nfive\nsix";
            field.text = draft;
            field.MoveTextStart(false);
            field.ForceLabelUpdate();
            Assert.That(field.textComponent.text, Is.EqualTo("one\ntwo\nthree"));
            var refresh = field.GetType().GetMethod("RefreshPreview", InstanceMembers);
            refresh.Invoke(field, null);
            var mask = field.textComponent.GetComponentInChildren<UnityEngine.UI.RectMask2D>();
            var preview = mask.GetComponentInChildren<UnityEngine.UI.Text>();
            Assert.That(preview.text, Is.EqualTo("four"));
            Assert.That(mask.rectTransform.rect.height, Is.EqualTo(preview.rectTransform.rect.height / 2).Within(0.1f));
            Assert.That(field.textComponent.rectTransform.rect.height, Is.EqualTo(preview.rectTransform.rect.height * 3.5f).Within(1f));
            var scroll = field.GetType().GetMethod("ScrollLines", InstanceMembers);
            Assert.That(scroll, Is.Not.Null);
            scroll.Invoke(field, new object[] { 10 });
            Assert.That(field.textComponent.text, Does.EndWith("six"));
            Assert.That(field.textComponent.text, Does.Not.Contain("one"));
            refresh.Invoke(field, null);
            Assert.That(preview.text, Is.EqualTo("three"));
            Assert.That(mask.rectTransform.anchorMin.y, Is.EqualTo(1));
            Assert.That(field.textComponent.alignment, Is.EqualTo(TextAnchor.LowerLeft));
            Assert.That(field.caretPosition, Is.Zero);
            Assert.That(field.text, Is.EqualTo(draft));
            scroll.Invoke(field, new object[] { -10 });
            Assert.That(field.textComponent.text, Does.StartWith("one"));
            refresh.Invoke(field, null);
            Assert.That(preview.text, Is.EqualTo("four"));
            Assert.That(field.textComponent.alignment, Is.EqualTo(TextAnchor.UpperLeft));

            field.text = new string('W', 400) + "END";
            field.MoveTextStart(false);
            Assert.That(field.textComponent.text, Does.Not.Contain("END"));
            scroll.Invoke(field, new object[] { 100 });
            Assert.That(field.textComponent.text, Does.EndWith("END"));
            field.ForceLabelUpdate();
            Assert.That(field.textComponent.text, Does.Not.Contain("END"));
        }

        [Test]
        public void ChatTextReceivesPointerDrags()
        {
            var scene = Arrange();
            Initialize(scene);
            Open(scene);
            var field = scene.Menu.GetComponentInChildren<UnityEngine.UI.InputField>();
            Assert.That(field.GetComponent<UnityEngine.UI.Graphic>().raycastTarget, Is.True);
            Assert.That(field.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>(), Is.Not.Null);
            // Batch EditMode does not assign Graphic.depth. Check the graphic hit filter and event routing separately.
            field.text = "draft";
            var label = field.textComponent;
            Assert.That(label.Raycast(label.rectTransform.TransformPoint(label.rectTransform.rect.center), null), Is.True);
            Assert.That(UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IDragHandler>(label.gameObject), Is.EqualTo(field.gameObject));
            field.MoveTextStart(false);
            Canvas.ForceUpdateCanvases();
            var draftDrag = new UnityEngine.EventSystems.PointerEventData(null);
            var bounds = label.rectTransform.rect;
            draftDrag.position = label.rectTransform.TransformPoint(new Vector3(bounds.xMin + 120, bounds.yMax - 5));
            field.OnBeginDrag(draftDrag);
            field.OnDrag(draftDrag);
            field.OnEndDrag(draftDrag);
            Assert.That(field.selectionAnchorPosition, Is.Zero);
            Assert.That(field.selectionFocusPosition, Is.EqualTo(field.text.Length));
            foreach (bool player in new[] { true, false })
            {
                var bubble = Invoke(scene.ChatBot, "AddBubble", "abcdef", player);
                var rect = (RectTransform)bubble.GetType().GetMethod("GetRectTransform", InstanceMembers).Invoke(bubble, null);
                Canvas.ForceUpdateCanvases();
                Assert.That(rect.GetComponent<UnityEngine.UI.GraphicRaycaster>(), Is.Not.Null);
                var drag = rect.GetComponentInChildren<UnityEngine.EventSystems.IDragHandler>();
                Assert.That(drag, Is.Not.Null);
                var selection = (Component)drag;
                var pointer = new UnityEngine.EventSystems.PointerEventData(null);
                rect.position = new Vector3(Screen.width / 2f - rect.rect.xMin, Screen.height / 2f - rect.rect.yMax);
                pointer.position = rect.TransformPoint(new Vector3(rect.rect.xMin, rect.rect.yMax - 5));
                pointer.position += Vector2.right;
                Assert.That(rect.GetComponent<UnityEngine.UI.Text>().Raycast(pointer.position, null), Is.True);
                Assert.That(UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IDragHandler>(rect.gameObject), Is.EqualTo(selection.gameObject));
                ((UnityEngine.EventSystems.IPointerDownHandler)drag).OnPointerDown(pointer);
                pointer.position += Vector2.right * 200;
                drag.OnDrag(pointer);
                Assert.That(selection.GetType().GetProperty("SelectedText").GetValue(selection), Is.EqualTo("abcdef"));
                Canvas.ForceUpdateCanvases();
                var overlay = rect.Find("Selection");
                var first = rect.GetComponent<UnityEngine.UI.Text>().cachedTextGenerator.characters[0].cursorPos;
                Assert.That(Vector3.Distance(overlay.TransformPoint(first), rect.TransformPoint(first)), Is.LessThan(0.01f));
            }
        }

        [Test]
        public void HistoryReservesSpaceForLastBubbleFrame()
        {
            var scene = Arrange();
            var history = (Transform)scene.ChatBot.GetType().GetField("chatContainer", InstanceMembers).GetValue(scene.ChatBot);
            var group = history.gameObject.AddComponent<UnityEngine.UI.VerticalLayoutGroup>();
            SetField(scene.ChatBot, "textPadding", 24f);
            SetField(scene.ChatBot, "borderWidth", 2f);
            Initialize(scene);
            Assert.That(group.padding.bottom, Is.GreaterThanOrEqualTo(26));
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
        }

        // ---- 場面の前提 ----

        /// <summary>チャット画面を開いてから作った入力欄は、文字の Canvas と背景の Canvas がどちらも overrideSorting true・sortingOrder 2 で、文字の renderOrder が背景より大きい。</summary>
        [Test]
        public void InputBubble_MadeWhileOpen_DrawsTextAboveBackground()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);

            Initialize(scene);
            Canvas.ForceUpdateCanvases();

            var input = InputBubbleCanvases(scene);
            ExpectOrders(input, InputOrder, InputOrder, "開いてから作った入力欄");
            ExpectTextAboveBackground(input, "開いてから作った入力欄");
        }

        /// <summary>
        /// チャット画面が閉じたまま作った入力欄は、開いた直後（LateUpdate の前）は文字の Canvas の overrideSorting が false のままになる
        /// （Unity は非アクティブな階層の中の Canvas に書いた overrideSorting を反映しない）。
        /// </summary>
        [Test]
        public void InputBubble_MadeWhileClosed_IsNotSortedBeforeLateUpdate()
        {
            var scene = Arrange();

            Initialize(scene);
            scene.Menu.SetActive(true);
            Canvas.ForceUpdateCanvases();

            var input = InputBubbleCanvases(scene);
            Assert.That(input.Text.overrideSorting, Is.False, "閉じたまま作った入力欄の文字の Canvas が、開いた直後に overrideSorting true になっている（場面が非アクティブな階層を再現していない）");
        }

        // ---- 閉じている間に作ったもの ----

        /// <summary>チャット画面が閉じている間に Initialize で作った入力欄は、開いた後の最初の LateUpdate の後、文字の Canvas と背景の Canvas がどちらも overrideSorting true・sortingOrder 2 になり、文字の renderOrder が背景より大きい。</summary>
        [Test]
        public void InputBubble_MadeWhileClosed_DrawsTextAboveBackground_AfterFirstLateUpdate()
        {
            var scene = Arrange();
            Initialize(scene);

            Open(scene);

            var input = InputBubbleCanvases(scene);
            ExpectOrders(input, InputOrder, InputOrder, "閉じたまま作った入力欄");
            ExpectTextAboveBackground(input, "閉じたまま作った入力欄");
        }

        /// <summary>
        /// チャット画面が閉じている間に足した吹き出し（プレイヤー・AI の両方。数は 2 と maxMessages の 100）は、開いた後の最初の LateUpdate の後、
        /// どれも文字の Canvas が overrideSorting true・sortingOrder 2、背景の Canvas が overrideSorting true・sortingOrder 1 になり、文字の renderOrder が背景より大きい。
        /// </summary>
        [TestCase(2)]
        [TestCase(100)]
        public void Bubbles_AddedWhileClosed_DrawTextAboveBackground_AfterFirstLateUpdate(int count)
        {
            var scene = Arrange();
            Initialize(scene);
            Assert.That(MaxMessages(scene), Is.GreaterThanOrEqualTo(count), "ハーネス: maxMessages が吹き出しの数より少なく、古い吹き出しが消される");
            var bubbles = AddBubbles(scene, count);

            Open(scene);

            ExpectBubbles(bubbles, "閉じている間に足した");
        }

        /// <summary>閉じている間に作った入力欄と吹き出しは、開いて LateUpdate を通した後に閉じて開き直しても、次の LateUpdate の後に同じ overrideSorting・sortingOrder と、文字が背景より後の renderOrder を保つ。</summary>
        [Test]
        public void MadeWhileClosed_KeepOrders_AfterReopen()
        {
            var scene = Arrange();
            Initialize(scene);
            var bubbles = AddBubbles(scene, 2);
            Open(scene);

            for (var round = 1; round <= 3; round++)
            {
                scene.Menu.SetActive(false);
                Open(scene);

                var label = "開き直し " + round + " 回目";
                var input = InputBubbleCanvases(scene);
                ExpectOrders(input, InputOrder, InputOrder, label + "の入力欄");
                ExpectTextAboveBackground(input, label + "の入力欄");
                ExpectBubbles(bubbles, label + "の");
            }
        }

        /// <summary>一度開いて LateUpdate を通した後、もう一度閉じている間に足した吹き出し（プレイヤー・AI）も、開き直した後の最初の LateUpdate の後に、文字 2・背景 1 の overrideSorting true になり、文字が背景より後に描かれる。</summary>
        [Test]
        public void Bubbles_AddedWhileClosedAgain_DrawTextAboveBackground_AfterNextLateUpdate()
        {
            var scene = Arrange();
            Initialize(scene);
            var first = AddBubbles(scene, 2);
            Open(scene);

            scene.Menu.SetActive(false);
            var second = AddBubbles(scene, 2);
            Open(scene);

            ExpectBubbles(first, "最初に閉じている間に足した");
            ExpectBubbles(second, "閉じ直している間に足した");
        }

        // ---- 開いている間に作ったもの ----

        /// <summary>チャット画面が開いている間に作った入力欄と吹き出し（プレイヤー・AI）は、LateUpdate の前後で、文字と背景の Canvas の overrideSorting・sortingOrder が変わらない。</summary>
        [Test]
        public void MadeWhileOpen_KeepOrders_AcrossLateUpdate()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            var bubbles = AddBubbles(scene, 2);
            var all = new[] { InputBubbleCanvases(scene) }.Concat(bubbles).ToList();
            ExpectOrders(all[0], InputOrder, InputOrder, "ハーネス: 開いている間に作った入力欄");
            foreach (var bubble in bubbles)
            {
                ExpectOrders(bubble, BubbleTextOrder, BubbleBackgroundOrder, "ハーネス: 開いている間に足した " + bubble.Name);
            }

            var before = all.Select(Snapshot).ToList();

            LateUpdate(scene);

            var after = all.Select(Snapshot).ToList();
            Assert.That(after, Is.EqualTo(before), "LateUpdate の前後で overrideSorting・sortingOrder が変わった");
        }

        // ---- 入力欄のプレースホルダー ----

        /// <summary>入力欄のプレースホルダーは、チャット画面が閉じている間に作っても開いている間に作っても、LateUpdate の後に背景より後に描かれる（renderOrder が背景以上で、階層順が背景より後）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void InputPlaceholder_DrawsAfterBackground_AfterLateUpdate(bool madeWhileOpen)
        {
            var scene = Arrange();
            if (madeWhileOpen)
            {
                scene.Menu.SetActive(true);
            }

            Initialize(scene);

            Open(scene);

            var input = InputBubbleCanvases(scene);
            var placeholder = input.Text.transform.Find("Placeholder");
            Assert.That(placeholder, Is.Not.Null, "ハーネス: 入力欄の文字の子に Placeholder が無い");
            var placeholderCanvas = placeholder.GetComponent<Canvas>();
            Assert.That(placeholderCanvas, Is.Not.Null, "ハーネス: Placeholder に Canvas が無い");
            Assert.That(placeholder.parent, Is.SameAs(input.Background.transform.parent), "ハーネス: Placeholder と背景が同じ親の子ではない");

            Assert.That(placeholderCanvas.renderOrder, Is.GreaterThanOrEqualTo(input.Background.renderOrder), "Placeholder の renderOrder が背景より小さい");
            Assert.That(placeholder.GetSiblingIndex(), Is.GreaterThan(input.Background.transform.GetSiblingIndex()), "Placeholder の階層順が背景より前");
        }

        // ---- ハーネス ----

        /// <summary>作った場面。Menu はチャット画面（ChatMenuPanel）、ChatBot は Menu の子孫に置いた ChatBot。</summary>
        private sealed class Scene
        {
            public GameObject Menu;
            public Component ChatBot;
        }

        /// <summary>吹き出し・入力欄の文字の Canvas と背景の Canvas。</summary>
        private sealed class BubbleCanvases
        {
            public string Name;
            public Canvas Text;
            public Canvas Background;
        }

        /// <summary>
        /// ルートの Canvas（ScreenSpaceOverlay）の下に、閉じたチャット画面の menu を作る。menu の子に Chat（ChatBot）、Chat の子に Chat Bubbles（吹き出しの置き場）を置き、
        /// 入力欄の置き場は menu そのもの（シーンでは入力欄が ChatMenuPanel/InputBubble にある）にする。
        /// AddBubble がコルーチンを始めないよう autoScrollOnNewMessage は false にする（EditMode ではコルーチンが進まない）。
        /// </summary>
        private Scene Arrange()
        {
            var root = NewObject("Canvas (test)");
            root.AddComponent<RectTransform>();
            var rootCanvas = root.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scene = new Scene();
            scene.Menu = NewChild("ChatMenuPanel (test)", root.transform);
            scene.Menu.SetActive(false);

            var chat = NewChild("Chat (test)", scene.Menu.transform);
            var bubbleContainer = NewChild("Chat Bubbles (test)", chat.transform);

            var chatBotType = GameType("LLMUnitySamples.ChatBot");
            scene.ChatBot = chat.AddComponent(chatBotType);
            SetField(scene.ChatBot, "chatContainer", bubbleContainer.transform);
            SetField(scene.ChatBot, "inputContainer", scene.Menu.transform);
            SetField(scene.ChatBot, "autoScrollOnNewMessage", false);

            Assert.That(rootCanvas.isRootCanvas, Is.True, "ハーネス: 場面のルートの Canvas がルートになっていない");
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");
            return scene;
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

        /// <summary>ChatBot.Initialize() を呼ぶ。中で出た例外は、そのまま出す。</summary>
        private static void Initialize(Scene scene)
        {
            Invoke(scene.ChatBot, "Initialize");
            Assert.That(InputBubbleCanvases(scene), Is.Not.Null);
        }

        /// <summary>チャット画面を開き（menu を SetActive(true)）、開いた後の最初のフレームとして ChatBot の LateUpdate を 1 回呼ぶ。</summary>
        private static void Open(Scene scene)
        {
            scene.Menu.SetActive(true);
            Assert.That(((Behaviour)scene.ChatBot).isActiveAndEnabled, Is.True, "ハーネス: 開いた後も ChatBot が isActiveAndEnabled ではない");
            LateUpdate(scene);
        }

        /// <summary>ChatBot の LateUpdate を 1 回呼び、Canvas.ForceUpdateCanvases で renderOrder を更新する。</summary>
        private static void LateUpdate(Scene scene)
        {
            Invoke(scene.ChatBot, "LateUpdate");
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>プレイヤーと AI の吹き出しを交互に count 個足す（AddBubble を反射で呼ぶ）。</summary>
        private static List<BubbleCanvases> AddBubbles(Scene scene, int count)
        {
            var bubbles = new List<BubbleCanvases>();
            for (var i = 0; i < count; i++)
            {
                var isPlayer = i % 2 == 0;
                var bubble = Invoke(scene.ChatBot, "AddBubble", "message " + i, isPlayer);
                Assert.That(bubble, Is.Not.Null, "ハーネス: AddBubble が吹き出しを返さない");
                bubbles.Add(CanvasesOf(bubble, (isPlayer ? "プレイヤーの吹き出し " : "AI の吹き出し ") + i));
            }

            return bubbles;
        }

        private static int MaxMessages(Scene scene)
        {
            return (int)scene.ChatBot.GetType().GetField("maxMessages", InstanceMembers).GetValue(scene.ChatBot);
        }

        /// <summary>ChatBot の入力欄（inputBubble）の文字と背景の Canvas。</summary>
        private static BubbleCanvases InputBubbleCanvases(Scene scene)
        {
            var field = scene.ChatBot.GetType().GetField("inputBubble", InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: ChatBot に inputBubble が無い");
            var input = field.GetValue(scene.ChatBot);
            Assert.That(input, Is.Not.Null, "ハーネス: Initialize の後も inputBubble が無い");
            return CanvasesOf(input, "入力欄");
        }

        /// <summary>
        /// Bubble の文字の Canvas（GetRectTransform の GameObject）と背景の Canvas（GetOuterRectTransform の GameObject）。
        /// 背景が文字の子であることも確かめる。
        /// </summary>
        private static BubbleCanvases CanvasesOf(object bubble, string name)
        {
            var text = (RectTransform)InvokeOn(bubble, "GetRectTransform");
            var background = (RectTransform)InvokeOn(bubble, "GetOuterRectTransform");
            Assert.That(text, Is.Not.Null, "ハーネス: " + name + " の文字の RectTransform が無い");
            Assert.That(background, Is.Not.Null, "ハーネス: " + name + " の背景の RectTransform が無い");
            Assert.That(background.parent, Is.SameAs(text), "ハーネス: " + name + " の背景が文字の子ではない");

            var canvases = new BubbleCanvases
            {
                Name = name,
                Text = text.GetComponent<Canvas>(),
                Background = background.GetComponent<Canvas>(),
            };
            Assert.That(canvases.Text, Is.Not.Null, "ハーネス: " + name + " の文字に Canvas が無い");
            Assert.That(canvases.Background, Is.Not.Null, "ハーネス: " + name + " の背景に Canvas が無い");
            return canvases;
        }

        private static void ExpectOrders(BubbleCanvases canvases, int textOrder, int backgroundOrder, string label)
        {
            Assert.That(canvases.Text.overrideSorting, Is.True, label + "（" + canvases.Name + "）の文字の Canvas が overrideSorting true ではない");
            Assert.That(canvases.Text.sortingOrder, Is.EqualTo(textOrder), label + "（" + canvases.Name + "）の文字の Canvas の sortingOrder");
            Assert.That(canvases.Background.overrideSorting, Is.True, label + "（" + canvases.Name + "）の背景の Canvas が overrideSorting true ではない");
            Assert.That(canvases.Background.sortingOrder, Is.EqualTo(backgroundOrder), label + "（" + canvases.Name + "）の背景の Canvas の sortingOrder");
        }

        private static void ExpectTextAboveBackground(BubbleCanvases canvases, string label)
        {
            Assert.That(
                canvases.Text.renderOrder,
                Is.GreaterThan(canvases.Background.renderOrder),
                label + "（" + canvases.Name + "）の文字の renderOrder が背景より大きくない（文字 " + canvases.Text.renderOrder + "・背景 " + canvases.Background.renderOrder + "）");
        }

        private static void ExpectBubbles(List<BubbleCanvases> bubbles, string label)
        {
            Assert.That(bubbles, Is.Not.Empty, "ハーネス: 確かめる吹き出しが無い");
            foreach (var bubble in bubbles)
            {
                ExpectOrders(bubble, BubbleTextOrder, BubbleBackgroundOrder, label + "吹き出し");
                ExpectTextAboveBackground(bubble, label + "吹き出し");
            }
        }

        /// <summary>文字と背景の Canvas の overrideSorting・sortingOrder を 1 行の文字列にしたもの。</summary>
        private static string Snapshot(BubbleCanvases canvases)
        {
            return canvases.Name
                + ": 文字 override=" + canvases.Text.overrideSorting + " order=" + canvases.Text.sortingOrder
                + "・背景 override=" + canvases.Background.overrideSorting + " order=" + canvases.Background.sortingOrder;
        }

        private static void SetField(Component target, string name, object value)
        {
            var field = target.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ハーネス: " + target.GetType().Name + " に " + name + " が無い");
            field.SetValue(target, value);
        }

        /// <summary>target の、引数の数が arguments と同じインスタンスメソッド name を呼ぶ。中で出た例外は、そのまま出す。</summary>
        private static object Invoke(Component target, string name, params object[] arguments)
        {
            return InvokeOn(target, name, arguments);
        }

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

        /// <summary>Assembly-CSharp（VRMate.WalkPlayer がある assembly）。</summary>
        private static Assembly GameAssembly()
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            return anchor.Assembly;
        }

        private static Type GameType(string fullName)
        {
            var type = GameAssembly().GetType(fullName);
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }
    }
}
