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
    /// サンプルの ChatBot（Assembly-CSharp）の返事の吹き出しに付く、ツールのタグの部品を実際の吹き出しで確かめる。
    /// タグはラベルごとに、"ToolTag" という名前の GameObject の背景の Image と、その子孫の Text（ラベル）の組で作られ、
    /// 吹き出しの文字の GameObject（GetRectTransform の GameObject。Bubble.Destroy が消すもの）の子孫に置かれる。それより下の親子関係は問わない。
    /// タグは本文の行より下に、左から順に間隔を空けて並び、入りきらなければ次の行の左端へ送られ、吹き出しの背景の矩形の内側に収まる。
    /// 本文の行の下端は、文字の矩形の上端から本文の Text.preferredHeight（本文が空なら 0）だけ下で測る。
    /// タグを付けると、吹き出しの高さ（Bubble.GetSize() の高さと、背景・枠線の矩形の高さ）は「タグの並びの高さ + 本文との間隔」だけ増える。
    /// 本文が空の吹き出しでは間隔を足さず、タグの上に空の行もできない。背景は文字の矩形を四辺とも textPadding だけ、枠線はさらに borderWidth だけ広げた矩形である。
    /// SetTags を呼び直すと前のタグの部品は消えて新しいタグだけになり、ラベルが null か空のタグは作らない。
    /// タグの背景の色は ChatBot の公開フィールド toolTagColor（成功）・toolTagFailedColor（失敗）、ラベルの色と大きさは toolTagFontColor・toolTagFontSize（本文より小さい）。
    /// 背景の色は、背景の Image のマテリアルが _MainColor を持てばその色（透明度は Image.color の透明度を掛ける）、持たなければ Image.color として読む。
    /// タグの背景はクリックを受けない。タグ付きの吹き出しが並んでも上下の吹き出しと重ならず、吹き出しを消すとタグの部品も一緒に消える。
    /// ToolsReported のハンドラーは、タグが 1 件以上のときだけ、閉じているチャット画面を開く。
    /// 幅の具体値はフォントに依存するので、値そのものではなく関係（内側に収まる・重ならない・順番・増えた高さが一致）で確かめる。
    /// EditMode では Unity のメッセージは呼ばれず Object.Destroy も使えないので、Initialize・ハンドラー・UpdateBubblePositions・LateUpdate は反射で呼び、
    /// 配置は Canvas.ForceUpdateCanvases で進め、吹き出しを消すことは文字の GameObject を DestroyImmediate することで表す。
    /// asmdef から Assembly-CSharp は参照できないので、型とフィールドは名前で取る。場面は ChatBotBubbleBorderTests と同じ形の階層を作る。
    /// </summary>
    public class ChatBotToolTagsTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const string TagName = "ToolTag";

        private const string BorderName = "Border";

        private const string BubbleShaderPath = "Assets/MATE ENGINE - Shaders/FadeByScreenOrWorld.shader";

        private const string MainColor = "_MainColor";

        // ChatBot の既定（10）と区別できる文字の余白
        private const float TextPadding = 7f;

        private const float Tolerance = 1e-2f;

        private const long Connection = 1;

        // 既定と区別できるタグの色と文字（透明度も 1 以外にする）
        private static readonly Color CustomTagColor = new Color(0.2f, 0.4f, 0.9f, 0.8f);
        private static readonly Color CustomFailedColor = new Color(0.8f, 0.1f, 0.15f, 0.9f);
        private static readonly Color CustomFontColor = new Color(0.95f, 0.9f, 0.3f, 0.85f);
        private const int CustomFontSize = 11;

        // 対応表にある名前のすべて
        private static readonly string[] NamesInTable =
        {
            "current_time",
            "google__calendar_list_events",
            "google__calendar_list_calendars",
            "google__calendar_create_event",
            "reminder_set",
            "reminder_list",
            "reminder_cancel",
            "reminder_reschedule",
            "memory_save",
            "memory_search",
            "conversation_search",
            "conversation_summary",
            "file_list",
            "file_read",
            "file_write",
            "skill_read",
            "show_document",
            "web__search",
        };

        // 成功・まとめ・失敗・表に無い名前がまざる呼び出しと、そのラベル
        private static readonly (string Name, bool Ok)[] MixedCalls =
        {
            ("web__search", true),
            ("memory_search", true),
            ("memory_search", true),
            ("web__search", false),
            ("<b>forged</b>\n", true),
        };

        private static readonly string[] MixedLabels = { "Web 検索", "記憶を検索 ×2", "Web 検索（失敗）", "ツール" };

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();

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

        // ---- 設定 ----

        /// <summary>
        /// ChatBot は公開フィールド toolTagColor・toolTagFailedColor・toolTagFontColor（Color）と toolTagFontSize（int）を持つ。
        /// 既定では、成功の背景は青みのある色、失敗の背景は赤みのある色で互いに違い、文字の大きさは本文（fontSize）より小さい。
        /// </summary>
        [Test]
        public void ChatBot_HasPublicToolTagFields_WithDefaults()
        {
            var scene = Arrange();

            var ok = (Color)PublicField(scene, "toolTagColor", typeof(Color)).GetValue(scene.ChatBot);
            var failed = (Color)PublicField(scene, "toolTagFailedColor", typeof(Color)).GetValue(scene.ChatBot);
            PublicField(scene, "toolTagFontColor", typeof(Color));
            var fontSize = (int)PublicField(scene, "toolTagFontSize", typeof(int)).GetValue(scene.ChatBot);
            var bodySize = (int)GetField(scene.ChatBot, "fontSize");

            Assert.That(ok.b, Is.GreaterThan(ok.r), "toolTagColor の既定が青みのある色ではない: " + ok);
            Assert.That(failed.r, Is.GreaterThan(failed.g).And.GreaterThan(failed.b), "toolTagFailedColor の既定が赤みのある色ではない: " + failed);
            Assert.That(ok, Is.Not.EqualTo(failed), "成功と失敗の背景の既定が同じ色");
            Assert.That(fontSize, Is.GreaterThan(0).And.LessThan(bodySize), "toolTagFontSize の既定が 0 より大きく本文の fontSize（" + bodySize + "）より小さくない");
        }

        // ---- タグの部品と置き場所 ----

        /// <summary>
        /// タグはラベルごとに、"ToolTag" の背景の Image と、その子孫の 1 つの Text（ラベル）の組で、呼んだ順のラベルで作られ、
        /// 本文の行より下、吹き出しの背景の矩形の内側に収まる。ラベルの文字は切れずにタグの矩形に収まる。
        /// 本文のある吹き出しにも、本文が空の吹き出しにも、パネルが開いていても閉じていても同じ。
        /// </summary>
        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void Tags_AreImageAndTextPairs_BelowTextInsideBackground(bool withText, bool madeWhileOpen)
        {
            var scene = Arrange();
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);
            if (withText)
            {
                SendText(scene, 1, "今日は晴れです。");
            }

            SendTools(scene, 1, MixedCalls);
            scene.Menu.SetActive(true);
            Canvas.ForceUpdateCanvases();

            var bubble = LastBubble(scene);
            var tags = FindTags(bubble);
            Assert.That(tags.Select(tag => tag.Label.text), Is.EqualTo(MixedLabels), "タグのラベル（階層の順）");
            ExpectTagsBelowTextInsideBackground(bubble, tags, withText ? "本文のある吹き出し" : "本文が空の吹き出し");
        }

        /// <summary>タグが多くて 1 行に入りきらないときは、呼んだ順のまま、左から間隔を空けて並び、入りきらないタグは次の行の左端へ送られ、どれも背景の矩形の内側に収まる。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ManyTags_WrapInCallOrder_InsideBackground(bool withText)
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            if (withText)
            {
                SendText(scene, 1, "調べました。");
            }

            var calls = NamesInTable.SelectMany(name => new[] { (name, true), (name, false) }).Concat(new[] { ((string)null, true), ((string)null, false) }).ToArray();
            SendTools(scene, 1, calls);
            Canvas.ForceUpdateCanvases();

            var bubble = LastBubble(scene);
            var tags = FindTags(bubble);
            Assert.That(tags.Count, Is.EqualTo(NamesInTable.Length * 2 + 2), "タグの数");
            Assert.That(tags.Select(tag => tag.Label.text).Last(), Is.EqualTo("ツール（失敗）"), "最後のタグのラベル");
            ExpectTagsBelowTextInsideBackground(bubble, tags, "タグの多い吹き出し");
            var rows = tags.Select(tag => Mathf.Round(RectIn(tag.Rect, bubble.Text).yMax * 10f)).Distinct().Count();
            Assert.That(rows, Is.GreaterThanOrEqualTo(2), "38 個のタグが 1 行に並んでいる（折り返していない）");
        }

        // ---- 吹き出しの広がり ----

        /// <summary>
        /// 本文のある吹き出しにタグを付けると、Bubble.GetSize() の高さと背景・枠線の矩形の高さは、タグを付ける前より
        /// 「タグの並びの高さ + 本文との間隔（0 より大きい）」だけ増え、幅は変わらない。
        /// </summary>
        [Test]
        public void TagsOnBubbleWithText_GrowBackgroundBorderAndSizeByTagsAndGap()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            ExpectLayoutRuns(scene);
            SendText(scene, 1, "今日は晴れです。");
            Canvas.ForceUpdateCanvases();
            var bubble = LastBubble(scene);
            var sizeBefore = (Vector2)InvokeOn(bubble.Bubble, "GetSize");
            var backgroundBefore = RectIn(bubble.Outer, bubble.Text);
            var borderBefore = RectIn(Border(bubble), bubble.Text);
            Assert.That(sizeBefore.y, Is.EqualTo(bubble.Text.sizeDelta.y + 2 * TextPadding).Within(Tolerance), "ハーネス: タグを付ける前の GetSize().y が文字の高さ + 余白ではない");
            Assert.That(backgroundBefore.height, Is.GreaterThan(2 * TextPadding), "ハーネス: タグを付ける前の背景の高さが余白だけ");

            SendTools(scene, 1, MixedCalls);
            Canvas.ForceUpdateCanvases();

            var growth = ExpectBubbleHoldsTags(scene, bubble, FindTags(bubble), true, "本文のある吹き出し");
            var sizeAfter = (Vector2)InvokeOn(bubble.Bubble, "GetSize");
            Assert.That(sizeAfter.y - sizeBefore.y, Is.EqualTo(growth).Within(Tolerance), "GetSize().y の増え方（前 " + sizeBefore.y + "・後 " + sizeAfter.y + "）");
            Assert.That(sizeAfter.x, Is.EqualTo(sizeBefore.x).Within(Tolerance), "GetSize().x が変わった");
            var backgroundAfter = RectIn(bubble.Outer, bubble.Text);
            Assert.That(backgroundAfter.height - backgroundBefore.height, Is.EqualTo(growth).Within(Tolerance), "背景の高さの増え方（前 " + Describe(backgroundBefore) + "・後 " + Describe(backgroundAfter) + "）");
            Assert.That(backgroundAfter.width, Is.EqualTo(backgroundBefore.width).Within(Tolerance), "背景の幅が変わった");
            var borderAfter = RectIn(Border(bubble), bubble.Text);
            Assert.That(borderAfter.height - borderBefore.height, Is.EqualTo(growth).Within(Tolerance), "枠線の高さの増え方（前 " + Describe(borderBefore) + "・後 " + Describe(borderAfter) + "）");
            Assert.That(borderAfter.width, Is.EqualTo(borderBefore.width).Within(Tolerance), "枠線の幅が変わった");
        }

        /// <summary>
        /// 本文が空の吹き出しにタグを付けると、本文との間隔を足さず、タグの上に空の行もできない。
        /// GetSize() の高さと背景の矩形の高さは「タグの並びの高さ + 2 × textPadding」、枠線の矩形の高さはさらに 2 × borderWidth を足したものになる。
        /// </summary>
        [Test]
        public void TagsOnEmptyBubble_AreAsTallAsTagsPlusPadding()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);

            SendTools(scene, 1, MixedCalls);
            Canvas.ForceUpdateCanvases();

            var bubble = LastBubble(scene);
            Assert.That(GetText(bubble), Is.Empty, "タグだけの吹き出しの本文が空ではない");
            var tags = FindTags(bubble);
            var growth = ExpectBubbleHoldsTags(scene, bubble, tags, false, "本文が空の吹き出し");
            var area = tags.Select(tag => RectIn(tag.Rect, bubble.Text)).Aggregate(Union);
            Assert.That(growth, Is.EqualTo(area.height).Within(Tolerance), "本文が空なのに、タグの並びの高さ（" + area.height + "）より多く広がった（" + growth + "）");
            var size = (Vector2)InvokeOn(bubble.Bubble, "GetSize");
            Assert.That(size.y, Is.EqualTo(area.height + 2 * TextPadding).Within(Tolerance), "GetSize().y がタグの並びの高さ（" + area.height + "）+ 2 × textPadding ではない（タグの上に空の行がある）");
            var background = RectIn(bubble.Outer, bubble.Text);
            Assert.That(background.height, Is.EqualTo(area.height + 2 * TextPadding).Within(Tolerance), "背景 " + Describe(background) + " の高さがタグの並びの高さ（" + area.height + "）+ 2 × textPadding ではない");
            var width = (float)GetField(scene.ChatBot, "borderWidth");
            var border = RectIn(Border(bubble), bubble.Text);
            Assert.That(border.height, Is.EqualTo(area.height + 2 * TextPadding + 2 * width).Within(Tolerance), "枠線 " + Describe(border) + " の高さ");
        }

        /// <summary>タグのあとに同じ返事の本文が届いて本文が伸びても、タグは本文の行より下・背景の内側にあって本文と重ならず、吹き出しの高さは「本文の高さ + 本文との間隔 + タグの並びの高さ + 2 × textPadding」である。</summary>
        [Test]
        public void Tags_StayBelowText_WhenTextGrowsAfterTags()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            SendText(scene, 1, "一行目。");
            SendTools(scene, 1, MixedCalls);
            Canvas.ForceUpdateCanvases();
            var bubble = LastBubble(scene);
            var heightBefore = bubble.Text.sizeDelta.y;

            SendText(scene, 1, "\n二行目。\n三行目。\n四行目。");
            Canvas.ForceUpdateCanvases();

            Assert.That(bubble.Text.sizeDelta.y, Is.GreaterThan(heightBefore + Tolerance), "ハーネス: 本文を足しても文字の矩形が伸びない");
            var tags = FindTags(bubble);
            Assert.That(tags.Select(tag => tag.Label.text), Is.EqualTo(MixedLabels), "本文が伸びたあとのタグ");
            ExpectTagsBelowTextInsideBackground(bubble, tags, "本文が伸びたあと");
            ExpectBubbleHoldsTags(scene, bubble, tags, true, "本文が伸びたあと");
        }

        // ---- 付け直し ----

        /// <summary>
        /// 同じ返事にタグがもう一度届くと（SetTags を呼び直すと）、前のタグの部品は残らず、新しいタグだけになり、
        /// 吹き出しの広がりも新しいタグの並びに合う。タグが減っても増えても、本文があってもなくても同じ。
        /// </summary>
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void SettingTagsAgain_ReplacesAllTagParts(bool withText, bool fewer)
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            if (withText)
            {
                SendText(scene, 1, "本文。");
            }

            var first = fewer ? MixedCalls : new[] { ("current_time", true) };
            var second = fewer ? new[] { ("current_time", true) } : MixedCalls;
            var secondLabels = fewer ? new[] { "時刻" } : MixedLabels;
            SendTools(scene, 1, first);
            Canvas.ForceUpdateCanvases();
            var bubble = LastBubble(scene);
            var oldParts = FindTags(bubble).SelectMany(tag => tag.Rect.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).ToList();
            Assert.That(oldParts, Is.Not.Empty, "ハーネス: 1 回目のタグの部品が無い");

            SendTools(scene, 1, second);
            Canvas.ForceUpdateCanvases();

            Assert.That(LastBubble(scene).Bubble, Is.SameAs(bubble.Bubble), "2 回目のタグで別の吹き出しができた");
            Assert.That(oldParts.Count(go => go != null), Is.Zero, "前のタグの部品が残っている: " + string.Join(", ", oldParts.Where(go => go != null).Select(go => go.name)));
            var tags = FindTags(bubble);
            Assert.That(tags.Select(tag => tag.Label.text), Is.EqualTo(secondLabels), "2 回目のあとのタグ");
            ExpectTagsBelowTextInsideBackground(bubble, tags, "2 回目のあと");
            ExpectBubbleHoldsTags(scene, bubble, tags, withText, "2 回目のあと");
        }

        /// <summary>ラベルが null か空のタグは部品を作らず、ほかのタグだけを作る。作るタグが 1 つも無ければ、吹き出しの大きさは変わらない。</summary>
        [Test]
        public void TagsWithNullOrEmptyLabel_AreNotCreated()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            SendText(scene, 1, "本文。");
            Canvas.ForceUpdateCanvases();
            var bubble = LastBubble(scene);
            var sizeBefore = (Vector2)InvokeOn(bubble.Bubble, "GetSize");

            WriterSetTags(scene, 1, (null, true), (string.Empty, false));
            Canvas.ForceUpdateCanvases();

            Assert.That(FindTagObjects(bubble), Is.Empty, "ラベルが null か空のタグの部品を作った");
            var sizeAfter = (Vector2)InvokeOn(bubble.Bubble, "GetSize");
            Assert.That(sizeAfter.y, Is.EqualTo(sizeBefore.y).Within(Tolerance), "作るタグが無いのに GetSize().y が変わった");

            WriterSetTags(scene, 1, (null, true), ("Web 検索", true), (string.Empty, false));
            Canvas.ForceUpdateCanvases();

            var tags = FindTags(bubble);
            Assert.That(tags.Select(tag => tag.Label.text), Is.EqualTo(new[] { "Web 検索" }), "ラベルのあるタグだけ");
            var growth = ExpectBubbleHoldsTags(scene, bubble, tags, true, "ラベルのあるタグだけ");
            var sizeWithTag = (Vector2)InvokeOn(bubble.Bubble, "GetSize");
            Assert.That(sizeWithTag.y - sizeBefore.y, Is.EqualTo(growth).Within(Tolerance), "ラベルのあるタグを付けたときの GetSize().y の増え方（前 " + sizeBefore.y + "・後 " + sizeWithTag.y + "）");
        }

        // ---- 色・文字・クリック ----

        /// <summary>
        /// 成功のタグの背景は toolTagColor、失敗のタグの背景は toolTagFailedColor（透明度を含む）になり、ラベルの色は toolTagFontColor、
        /// ラベルの文字の大きさは toolTagFontSize で本文の文字より小さい。
        /// </summary>
        [Test]
        public void Tags_UseChatBotColorsAndSmallerFont()
        {
            var scene = Arrange();
            PublicField(scene, "toolTagColor", typeof(Color)).SetValue(scene.ChatBot, CustomTagColor);
            PublicField(scene, "toolTagFailedColor", typeof(Color)).SetValue(scene.ChatBot, CustomFailedColor);
            PublicField(scene, "toolTagFontColor", typeof(Color)).SetValue(scene.ChatBot, CustomFontColor);
            PublicField(scene, "toolTagFontSize", typeof(int)).SetValue(scene.ChatBot, CustomFontSize);
            scene.Menu.SetActive(true);
            Initialize(scene);
            SendText(scene, 1, "本文。");

            SendTools(scene, 1, MixedCalls);

            var bubble = LastBubble(scene);
            var body = bubble.Text.GetComponent<Text>();
            Assert.That(body, Is.Not.Null, "ハーネス: 吹き出しの文字に Text が無い");
            var tags = FindTags(bubble);
            Assert.That(tags.Count, Is.EqualTo(MixedLabels.Length), "タグの数");
            for (var i = 0; i < tags.Count; i++)
            {
                var ok = !tags[i].Label.text.Contains("（失敗）");
                ExpectColor(EffectiveColor(tags[i].Background), ok ? CustomTagColor : CustomFailedColor, tags[i].Label.text + " の背景の色");
                ExpectColor(tags[i].Label.color, CustomFontColor, tags[i].Label.text + " のラベルの色");
                Assert.That(tags[i].Label.fontSize, Is.EqualTo(CustomFontSize), tags[i].Label.text + " のラベルの文字の大きさ");
                Assert.That(tags[i].Label.fontSize, Is.LessThan(body.fontSize), tags[i].Label.text + " のラベルが本文より小さくない");
            }
        }

        /// <summary>成功と失敗のタグは、既定の色でも背景の色が違う。</summary>
        [Test]
        public void SucceededAndFailedTags_HaveDifferentBackgroundColors_ByDefault()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);

            SendTools(scene, 1, ("web__search", true), ("web__search", false));

            var tags = FindTags(LastBubble(scene));
            Assert.That(tags.Select(tag => tag.Label.text), Is.EqualTo(new[] { "Web 検索", "Web 検索（失敗）" }), "タグ");
            var ok = EffectiveColor(tags[0].Background);
            var failed = EffectiveColor(tags[1].Background);
            Assert.That(ok, Is.Not.EqualTo(failed), "成功と失敗の背景が同じ色: " + ok);
            ExpectColor(ok, (Color)GetField(scene.ChatBot, "toolTagColor"), "成功の背景の色");
            ExpectColor(failed, (Color)GetField(scene.ChatBot, "toolTagFailedColor"), "失敗の背景の色");
        }

        /// <summary>タグの背景の Image はクリックを受けない（raycastTarget が false）。</summary>
        [Test]
        public void TagBackgrounds_DoNotReceiveClicks()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);

            SendTools(scene, 1, MixedCalls);

            var tags = FindTags(LastBubble(scene));
            Assert.That(tags, Is.Not.Empty, "タグが無い");
            foreach (var tag in tags)
            {
                Assert.That(tag.Background.raycastTarget, Is.False, tag.Label.text + " の背景の raycastTarget");
            }
        }

        /// <summary>
        /// タグの背景は吹き出しの背景より手前、自分のラベルより後ろに描かれ、タグを見分けられる。
        /// パネルが閉じている間に作ったタグも、パネルを開いて最初の LateUpdate のあとは同じ。
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TagBackgrounds_DrawAboveBubbleBackgroundAndBehindLabel(bool madeWhileOpen)
        {
            var scene = Arrange();
            scene.Menu.SetActive(madeWhileOpen);
            Initialize(scene);
            SendText(scene, 1, "本文。");
            SendTools(scene, 1, MixedCalls);

            scene.Menu.SetActive(true);
            InvokeOn(scene.ChatBot, "LateUpdate");
            Canvas.ForceUpdateCanvases();

            var bubble = LastBubble(scene);
            var background = bubble.Outer.GetComponent<Image>();
            Assert.That(background, Is.Not.Null, "ハーネス: 吹き出しの背景に Image が無い");
            var tags = FindTags(bubble);
            Assert.That(tags, Is.Not.Empty, "タグが無い");
            foreach (var tag in tags)
            {
                Assert.That(tag.Background.isActiveAndEnabled && tag.Label.isActiveAndEnabled, Is.True, tag.Label.text + " が有効になっていない");
                Assert.That(DrawsBefore(background, tag.Background), Is.True, tag.Label.text + " の背景が吹き出しの背景より後ろに描かれる（" + DrawDescription(background) + " / " + DrawDescription(tag.Background) + "）");
                Assert.That(DrawsBefore(tag.Background, tag.Label), Is.True, tag.Label.text + " のラベルがタグの背景より後ろに描かれる（" + DrawDescription(tag.Background) + " / " + DrawDescription(tag.Label) + "）");
            }
        }

        // ---- 並べ方と消し方 ----

        /// <summary>
        /// タグ付きの吹き出し（本文あり・本文が空・タグの多いもの）とタグの無い吹き出しが並んでも、UpdateBubblePositions のあと、
        /// どの 2 つの吹き出しの背景と枠線の矩形も交わらない。
        /// </summary>
        [Test]
        public void BubblesWithTags_DoNotOverlap_AfterUpdateBubblePositions()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            var many = NamesInTable.Select(name => (name, true)).ToArray();

            SendText(scene, 1, "一つ目の返事。");
            SendTools(scene, 1, MixedCalls);
            SendTools(scene, 2, many);
            SendText(scene, 3, "タグの無い返事。\n二行目。");
            SendText(scene, 4, "四つ目。");
            SendTools(scene, 4, ("current_time", true));
            SendTools(scene, 5, MixedCalls);
            SendText(scene, 6, "最後。");
            Canvas.ForceUpdateCanvases();
            InvokeOn(scene.ChatBot, "UpdateBubblePositions");
            Canvas.ForceUpdateCanvases();

            var bubbles = AllBubbles(scene);
            Assert.That(bubbles.Count, Is.EqualTo(6), "ハーネス: 吹き出しの数");
            Assert.That(bubbles.Count(b => FindTagObjects(b).Count > 0), Is.EqualTo(4), "タグの付いた吹き出しの数");
            var container = (Transform)GetField(scene.ChatBot, "chatContainer");
            var rects = bubbles.Select(b => (Name: GetText(b), Rect: Union(RectIn(b.Outer, container), RectIn(Border(b), container)))).ToList();
            for (var i = 0; i < rects.Count; i++)
            {
                for (var j = i + 1; j < rects.Count; j++)
                {
                    var a = rects[i].Rect;
                    var b = rects[j].Rect;
                    var overlap = a.xMin < b.xMax - Tolerance && b.xMin < a.xMax - Tolerance && a.yMin < b.yMax - Tolerance && b.yMin < a.yMax - Tolerance;
                    Assert.That(overlap, Is.False, i + " 番目「" + rects[i].Name + "」" + Describe(a) + " と " + j + " 番目「" + rects[j].Name + "」" + Describe(b) + " が重なる");
                }
            }

            foreach (var bubble in bubbles.Where(b => FindTagObjects(b).Count > 0))
            {
                ExpectTagsBelowTextInsideBackground(bubble, FindTags(bubble), "並べたあとの「" + GetText(bubble) + "」");
            }
        }

        /// <summary>吹き出しを消すと（Bubble.Destroy が消す文字の GameObject を消すと）、その吹き出しのタグの部品も一緒に消え、ほかの吹き出しのタグは残る。</summary>
        [Test]
        public void DestroyingBubble_RemovesItsTags()
        {
            var scene = Arrange();
            scene.Menu.SetActive(true);
            Initialize(scene);
            SendText(scene, 1, "一つ目。");
            SendTools(scene, 1, MixedCalls);
            var first = LastBubble(scene);
            SendTools(scene, 2, ("current_time", true));
            var second = LastBubble(scene);
            var firstParts = FindTags(first).SelectMany(tag => tag.Rect.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).ToList();
            var secondParts = FindTags(second).SelectMany(tag => tag.Rect.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).ToList();
            Assert.That(firstParts, Is.Not.Empty, "ハーネス: 消す吹き出しのタグの部品が無い");
            Assert.That(secondParts, Is.Not.Empty, "ハーネス: 残す吹き出しのタグの部品が無い");

            Object.DestroyImmediate(first.Text.gameObject);

            Assert.That(firstParts.Count(go => go != null), Is.Zero, "消した吹き出しのタグの部品が残っている");
            Assert.That(secondParts.Count(go => go == null), Is.Zero, "消していない吹き出しのタグの部品まで消えた");
        }

        // ---- ToolsReported のハンドラー ----

        /// <summary>タグが 1 件以上になる呼び出しが届くと、ToolsReported のハンドラーは閉じているチャット画面を開き、その返事の吹き出しにタグを付ける。</summary>
        [Test]
        public void ToolsHandler_OpensClosedPanelAndPutsTags_WhenThereAreTags()
        {
            var scene = Arrange();
            AddMenuActions(scene);
            Initialize(scene);
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");

            SendTools(scene, 1, ("web__search", true));

            Assert.That(scene.Menu.activeSelf, Is.True, "タグが届いてもチャット画面が開かない");
            var tags = FindTags(LastBubble(scene));
            Assert.That(tags.Select(tag => tag.Label.text), Is.EqualTo(new[] { "Web 検索" }), "タグ");
        }

        /// <summary>呼び出しが null か空でタグが 0 件なら、ToolsReported のハンドラーはチャット画面を開かず、吹き出しも作らない。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ToolsHandler_LeavesPanelClosedAndAddsNothing_WhenThereAreNoTags(bool isNull)
        {
            var scene = Arrange();
            AddMenuActions(scene);
            Initialize(scene);
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");

            InvokeOn(scene.ChatBot, ToolsHandler(scene), Connection, 1L, isNull ? null : new List<ToolCall>());

            Assert.That(scene.Menu.activeSelf, Is.False, "タグが無いのにチャット画面が開いた");
            Assert.That(AllBubbles(scene), Is.Empty, "タグが無いのに吹き出しを作った");

            SendText(scene, 1, "本文。");
            Assert.That(scene.Menu.activeSelf, Is.True, "ハーネス: 本文が届いてもチャット画面が開かない（開く経路が働いていない）");
        }

        // ---- ハーネス ----

        /// <summary>作った場面。Menu はチャット画面、ChatBot は Menu の子孫に置いた ChatBot。</summary>
        private sealed class Scene
        {
            public GameObject Menu;
            public Component ChatBot;
            public Sprite Sprite;
        }

        /// <summary>吹き出し（Bubble のインスタンス）と、その文字（GetRectTransform）・背景（GetOuterRectTransform）。</summary>
        private sealed class BubbleParts
        {
            public object Bubble;
            public RectTransform Text;
            public RectTransform Outer;
        }

        /// <summary>タグ 1 つ。Rect と Background は "ToolTag" の GameObject の RectTransform と Image、Label はその子孫の Text。</summary>
        private sealed class TagParts
        {
            public RectTransform Rect;
            public Image Background;
            public Text Label;
        }

        /// <summary>
        /// ChatBotBubbleBorderTests と同じ形の場面（ルートの Canvas の下の閉じたチャット画面の menu、その子の Chat（ChatBot）と Chat Bubbles）を作る。
        /// スプライトと、FadeByScreenOrWorld.shader の背景マテリアルを与え、textPadding は既定と区別できる 7 にする。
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
            scene.Menu.SetActive(false);

            var chat = NewChild("Chat (test)", scene.Menu.transform);
            var bubbleContainer = NewChild("Chat Bubbles (test)", chat.transform);

            scene.ChatBot = chat.AddComponent(GameType("LLMUnitySamples.ChatBot"));
            SetField(scene.ChatBot, "chatContainer", bubbleContainer.transform);
            SetField(scene.ChatBot, "inputContainer", scene.Menu.transform);
            SetField(scene.ChatBot, "autoScrollOnNewMessage", false);
            SetField(scene.ChatBot, "textPadding", TextPadding);

            scene.Sprite = NewSprite();
            SetField(scene.ChatBot, "roundedSprite16", scene.Sprite);
            Assert.That((int)GetField(scene.ChatBot, "cornerRadius"), Is.LessThanOrEqualTo(16), "ハーネス: cornerRadius の既定で roundedSprite16 が選ばれない");

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(BubbleShaderPath);
            Assert.That(shader, Is.Not.Null, "ハーネス: " + BubbleShaderPath + " を読めない");
            SetField(scene.ChatBot, "playerMaterial", NewMaterial(shader, "PlayerBubble (test)", new Color(0.9f, 0.1f, 0.2f, 1f)));
            SetField(scene.ChatBot, "aiMaterial", NewMaterial(shader, "AiBubble (test)", new Color(0.1f, 0.8f, 0.3f, 1f)));

            Assert.That(rootCanvas.isRootCanvas, Is.True, "ハーネス: 場面のルートの Canvas がルートになっていない");
            Assert.That(scene.Menu.activeSelf, Is.False, "ハーネス: チャット画面が閉じていない");
            return scene;
        }

        /// <summary>チャット画面の menu を menuEntries に持つ MenuActions を作り、ハンドラーがチャット画面を開けるようにする。</summary>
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

        private Sprite NewSprite()
        {
            var texture = new Texture2D(32, 32);
            _assets.Add(texture);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(8, 8, 8, 8));
            sprite.name = "Rounded (test)";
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

        /// <summary>ChatBot.Initialize() を呼ぶ。中で出た例外は、そのまま出す。</summary>
        private static void Initialize(Scene scene)
        {
            InvokeOn(scene.ChatBot, "Initialize");
        }

        /// <summary>
        /// 本文の文字の矩形が ContentSizeFitter で文字の高さに合わせて決まる（Canvas.ForceUpdateCanvases で配置が進む）ことを確かめる。
        /// 確かめるのに使った吹き出しは文字の GameObject ごと消し、一覧からも外す。
        /// </summary>
        private static void ExpectLayoutRuns(Scene scene)
        {
            var one = InvokeOn(scene.ChatBot, "AddBubble", "一行。", false);
            var three = InvokeOn(scene.ChatBot, "AddBubble", "一行。\n二行。\n三行。", false);
            Canvas.ForceUpdateCanvases();
            var oneHeight = ((RectTransform)InvokeOn(one, "GetRectTransform")).sizeDelta.y;
            var threeHeight = ((RectTransform)InvokeOn(three, "GetRectTransform")).sizeDelta.y;
            Assert.That(oneHeight, Is.GreaterThan(0f), "ハーネス: 1 行の吹き出しの文字の高さが 0（配置が進んでいない）");
            Assert.That(threeHeight, Is.GreaterThan(oneHeight + Tolerance), "ハーネス: 3 行の吹き出しの文字が 1 行より高くない（配置が進んでいない）");

            var list = (IList)GetField(scene.ChatBot, "chatBubbles");
            foreach (var bubble in new[] { one, three })
            {
                Object.DestroyImmediate(((RectTransform)InvokeOn(bubble, "GetRectTransform")).gameObject);
                list.Remove(bubble);
            }
        }

        /// <summary>ChatBot の、引数が (long, long, IReadOnlyList&lt;ToolCall&gt;) のインスタンスメソッド（ToolsReported のハンドラー）の名前。ちょうど 1 つでなければ失敗する。</summary>
        private static string ToolsHandler(Scene scene)
        {
            return HandlerName(scene, typeof(IReadOnlyList<ToolCall>));
        }

        private static string HandlerName(Scene scene, Type third)
        {
            var methods = scene.ChatBot.GetType().GetMethods(InstanceMembers)
                .Where(m => m.ReturnType == typeof(void))
                .Where(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(long), typeof(long), third }))
                .ToList();
            Assert.That(methods.Count, Is.EqualTo(1), "ハーネス: ChatBot に引数 (long, long, " + third.Name + ") のメソッドがちょうど 1 つ無い");
            return methods[0].Name;
        }

        /// <summary>TextAppended のハンドラー（引数 (long, long, string)）で、返事 turn に本文を届ける。</summary>
        private static void SendText(Scene scene, long turn, string text)
        {
            InvokeOn(scene.ChatBot, HandlerName(scene, typeof(string)), Connection, turn, text);
        }

        /// <summary>ToolsReported のハンドラーで、返事 turn に呼び出しを届ける。</summary>
        private static void SendTools(Scene scene, long turn, params (string Name, bool Ok)[] calls)
        {
            IReadOnlyList<ToolCall> list = calls.Select(call => new ToolCall(call.Name, call.Ok)).ToList();
            InvokeOn(scene.ChatBot, ToolsHandler(scene), Connection, turn, list);
        }

        /// <summary>ChatBot の ReplyBubbleWriter のフィールドの SetTags に、ラベルと成否から作った ToolTag の並びを直接渡す。</summary>
        private static void WriterSetTags(Scene scene, long turn, params (string Label, bool Ok)[] tags)
        {
            var toolTag = Type.GetType("VRMate.ToolTag, VRMate.Core");
            Assert.That(toolTag, Is.Not.Null, "VRMate.Core に VRMate.ToolTag が無い");
            var constructor = toolTag.GetConstructor(new[] { typeof(string), typeof(bool) });
            Assert.That(constructor, Is.Not.Null, "ToolTag に (string, bool) のコンストラクタが無い");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(toolTag));
            foreach (var tag in tags)
            {
                list.Add(constructor.Invoke(new object[] { tag.Label, tag.Ok }));
            }

            var writers = scene.ChatBot.GetType().GetFields(InstanceMembers)
                .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition().FullName == "VRMate.ReplyBubbleWriter`1")
                .ToList();
            Assert.That(writers.Count, Is.EqualTo(1), "ハーネス: ChatBot に ReplyBubbleWriter のフィールドがちょうど 1 つ無い");
            var writer = writers[0].GetValue(scene.ChatBot);
            Assert.That(writer, Is.Not.Null, "ハーネス: Initialize の後も ReplyBubbleWriter が無い");
            InvokeOn(writer, "SetTags", Connection, turn, list);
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

        /// <summary>"ToolTag" の GameObject を階層の順に集める。それぞれが RectTransform と Image を持ち、子孫にちょうど 1 つの Text を持たなければ失敗する。</summary>
        private static List<TagParts> FindTags(BubbleParts bubble)
        {
            var tags = new List<TagParts>();
            foreach (var found in FindTagObjects(bubble))
            {
                var rect = found as RectTransform;
                Assert.That(rect, Is.Not.Null, TagName + " に RectTransform が無い");
                var image = found.GetComponent<Image>();
                Assert.That(image, Is.Not.Null, TagName + " に背景の Image が無い");
                var labels = found.GetComponentsInChildren<Text>(true);
                Assert.That(labels.Length, Is.EqualTo(1), TagName + " の子孫の Text（ラベル）の数");
                tags.Add(new TagParts { Rect = rect, Background = image, Label = labels[0] });
            }

            Assert.That(tags, Is.Not.Empty, "吹き出しに " + TagName + " が 1 つも無い");
            return tags;
        }

        private static RectTransform Border(BubbleParts bubble)
        {
            var borders = bubble.Text.GetComponentsInChildren<Transform>(true).Where(t => t.name == BorderName).ToList();
            Assert.That(borders.Count, Is.EqualTo(1), "ハーネス: 吹き出しの枠線（" + BorderName + "）の数");
            return (RectTransform)borders[0];
        }

        /// <summary>
        /// 本文の行の高さ（本文が空なら 0、あれば本文の Text.preferredHeight。0 より大きいことも確かめる）と、
        /// 本文の行の下端（文字の矩形の上端から本文の行の高さだけ下）を、文字のローカル座標で返す。
        /// </summary>
        private static (float Height, float Bottom) BodyLines(BubbleParts bubble)
        {
            var body = bubble.Text.GetComponent<Text>();
            Assert.That(body, Is.Not.Null, "ハーネス: 吹き出しの文字に Text が無い");
            var height = string.IsNullOrEmpty(body.text) ? 0f : body.preferredHeight;
            if (!string.IsNullOrEmpty(body.text))
            {
                Assert.That(height, Is.GreaterThan(Tolerance), "ハーネス: 本文「" + body.text + "」の preferredHeight が 0");
            }

            return (height, RectIn(bubble.Text, bubble.Text).yMax - height);
        }

        /// <summary>
        /// タグが本文の行より下（本文と重ならない）で、吹き出しの背景の矩形の内側にあり、ラベルがタグの矩形に収まり、
        /// 呼んだ順（tags の順）に、同じ行では左から間隔を空けて、行を変えるときはすぐ下の行の左端（最初のタグと同じ左端）から並ぶことを、文字のローカル座標で確かめる。
        /// </summary>
        private static void ExpectTagsBelowTextInsideBackground(BubbleParts bubble, List<TagParts> tags, string context)
        {
            var text = RectIn(bubble.Text, bubble.Text);
            var bodyBottom = BodyLines(bubble).Bottom;
            var background = RectIn(bubble.Outer, bubble.Text);
            var rects = tags.Select(tag => RectIn(tag.Rect, bubble.Text)).ToList();
            for (var i = 0; i < tags.Count; i++)
            {
                var name = context + " の " + i + " 番目「" + tags[i].Label.text + "」" + Describe(rects[i]);
                Assert.That(rects[i].width, Is.GreaterThan(0f), name + " の幅が 0");
                Assert.That(rects[i].height, Is.GreaterThan(0f), name + " の高さが 0");
                Assert.That(rects[i].yMax, Is.LessThanOrEqualTo(bodyBottom + Tolerance), name + " が本文の行の下端（" + bodyBottom + "。文字の矩形 " + Describe(text) + "）より下にない");
                Assert.That(Contains(background, rects[i]), Is.True, name + " が背景の矩形 " + Describe(background) + " の内側にない");

                var label = RectIn(tags[i].Label.rectTransform, bubble.Text);
                Assert.That(Contains(rects[i], label), Is.True, name + " のラベルの矩形 " + Describe(label) + " がタグの内側にない");
                Assert.That(tags[i].Label.preferredWidth, Is.LessThanOrEqualTo(label.width + Tolerance), name + " のラベルの文字（幅 " + tags[i].Label.preferredWidth + "）がラベルの矩形に入りきらない");

                if (i == 0)
                {
                    continue;
                }

                var previous = rects[i - 1];
                if (Mathf.Abs(rects[i].yMax - previous.yMax) <= Tolerance)
                {
                    Assert.That(rects[i].xMin, Is.GreaterThan(previous.xMax + Tolerance), name + " が同じ行の前のタグ " + Describe(previous) + " の右に間隔を空けて並ばない");
                }
                else
                {
                    Assert.That(rects[i].yMax, Is.LessThan(previous.yMin - Tolerance), name + " が前のタグ " + Describe(previous) + " の下の行にない（行間を空けて）");
                    Assert.That(rects[i].xMin, Is.EqualTo(rects[0].xMin).Within(Tolerance), name + " が行の左端（" + rects[0].xMin + "）にない");
                }
            }
        }

        /// <summary>
        /// タグの分の高さを確かめ、それ（本文との間隔 + タグの並びの高さ）を返す。本文との間隔は、本文の行の下端からタグの並びの上端までで、
        /// 本文があれば 0 より大きく、本文が空なら 0（タグの上に空の行が無い）。GetSize().y は「本文の行の高さ + 間隔 + タグの並びの高さ + 2 × textPadding」。
        /// 背景の矩形は文字の矩形を四辺とも textPadding だけ広げたもので、高さが GetSize().y と等しく、枠線の矩形は背景の矩形を四辺 borderWidth だけ広げたもの。
        /// </summary>
        private static float ExpectBubbleHoldsTags(Scene scene, BubbleParts bubble, List<TagParts> tags, bool withText, string context)
        {
            Assert.That(tags, Is.Not.Empty, "ハーネス: " + context + " にタグが無い");
            var text = RectIn(bubble.Text, bubble.Text);
            var body = BodyLines(bubble);
            var size = (Vector2)InvokeOn(bubble.Bubble, "GetSize");
            var area = tags.Select(tag => RectIn(tag.Rect, bubble.Text)).Aggregate(Union);
            Assert.That(area.height, Is.GreaterThan(Tolerance), "ハーネス: " + context + " のタグの並びの高さが 0");
            var gap = body.Bottom - area.yMax;
            var message = context + ": 文字 " + Describe(text) + "・本文の行の高さ " + body.Height + "・タグの並び " + Describe(area) + "・GetSize " + size;

            if (withText)
            {
                Assert.That(body.Height, Is.GreaterThan(Tolerance), "ハーネス: " + message + "（本文があるのに本文の行の高さが 0）");
                Assert.That(gap, Is.GreaterThan(Tolerance), message + "（本文との間隔が 0 より大きくない）");
            }
            else
            {
                Assert.That(gap, Is.EqualTo(0f).Within(Tolerance), message + "（本文が空なのに、タグの上に間隔か空の行がある）");
            }

            var growth = gap + area.height;
            Assert.That(size.y, Is.EqualTo(body.Height + growth + 2 * TextPadding).Within(Tolerance), message + "（GetSize().y が本文の行の高さ + 間隔 + タグの並びの高さ + 2 × textPadding ではない）");

            var expected = Expand(text, TextPadding);
            var background = RectIn(bubble.Outer, bubble.Text);
            ExpectRect(background, expected, message + "（背景の矩形）");
            Assert.That(background.height, Is.EqualTo(size.y).Within(Tolerance), message + "（背景の高さが GetSize().y ではない）");
            var width = (float)GetField(scene.ChatBot, "borderWidth");
            ExpectRect(RectIn(Border(bubble), bubble.Text), Expand(expected, width), message + "（枠線の矩形）");
            return growth;
        }

        /// <summary>
        /// Image が描く背景の色。マテリアルが _MainColor を持てばその色（吹き出しのシェーダーは色を _MainColor から、透明度だけを頂点の色からも取る）、
        /// 持たなければ Image.color。
        /// </summary>
        private static Color EffectiveColor(Image image)
        {
            var material = image.material;
            if (material != null && material != image.defaultMaterial && material.HasProperty(MainColor))
            {
                var main = material.GetColor(MainColor);
                return new Color(main.r, main.g, main.b, main.a * image.color.a);
            }

            return image.color;
        }

        /// <summary>a が b より先に（後ろに）描かれるか。同じ Canvas なら前順の走査で先のもの、違えば renderOrder が小さいもの。</summary>
        private static bool DrawsBefore(Graphic a, Graphic b)
        {
            var canvasA = CanvasOf(a);
            var canvasB = CanvasOf(b);
            if (canvasA == canvasB)
            {
                var order = canvasA.GetComponentsInChildren<Transform>(true).ToList();
                return order.IndexOf(a.transform) < order.IndexOf(b.transform);
            }

            return canvasA.renderOrder < canvasB.renderOrder;
        }

        private static Canvas CanvasOf(Graphic graphic)
        {
            var canvas = graphic.GetComponentsInParent<Canvas>(false).FirstOrDefault(c => c.isActiveAndEnabled);
            Assert.That(canvas, Is.Not.Null, "ハーネス: " + graphic.name + " の上に有効な Canvas が無い");
            return canvas;
        }

        private static string DrawDescription(Graphic graphic)
        {
            var canvas = CanvasOf(graphic);
            return graphic.name + ": Canvas " + canvas.name + " override=" + canvas.overrideSorting + " sortingOrder=" + canvas.sortingOrder
                + " renderOrder=" + canvas.renderOrder + " 階層順=" + canvas.GetComponentsInChildren<Transform>(true).ToList().IndexOf(graphic.transform);
        }

        /// <summary>target の 4 隅を space のローカル座標へ移した外接矩形。</summary>
        private static Rect RectIn(RectTransform target, Transform space)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var local = corners.Select(c => (Vector2)space.InverseTransformPoint(c)).ToList();
            return Rect.MinMaxRect(local.Min(p => p.x), local.Min(p => p.y), local.Max(p => p.x), local.Max(p => p.y));
        }

        private static Rect Union(Rect a, Rect b)
        {
            return Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        }

        private static bool Contains(Rect outer, Rect inner)
        {
            return inner.xMin >= outer.xMin - Tolerance && inner.xMax <= outer.xMax + Tolerance && inner.yMin >= outer.yMin - Tolerance && inner.yMax <= outer.yMax + Tolerance;
        }

        private static Rect Expand(Rect rect, float amount)
        {
            return Rect.MinMaxRect(rect.xMin - amount, rect.yMin - amount, rect.xMax + amount, rect.yMax + amount);
        }

        private static void ExpectRect(Rect actual, Rect expected, string label)
        {
            var message = label + ": 実際 " + Describe(actual) + "・期待 " + Describe(expected);
            Assert.That(actual.xMin, Is.EqualTo(expected.xMin).Within(Tolerance), message + "（左）");
            Assert.That(actual.yMin, Is.EqualTo(expected.yMin).Within(Tolerance), message + "（下）");
            Assert.That(actual.xMax, Is.EqualTo(expected.xMax).Within(Tolerance), message + "（右）");
            Assert.That(actual.yMax, Is.EqualTo(expected.yMax).Within(Tolerance), message + "（上）");
        }

        private static string Describe(Rect rect)
        {
            return "(" + rect.xMin + ", " + rect.yMin + ")-(" + rect.xMax + ", " + rect.yMax + ")";
        }

        private static void ExpectColor(Color actual, Color expected, string label)
        {
            var message = label + ": 実際 " + actual + "・期待 " + expected;
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(1e-3f), message + "（r）");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(1e-3f), message + "（g）");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(1e-3f), message + "（b）");
            Assert.That(actual.a, Is.EqualTo(expected.a).Within(1e-3f), message + "（a）");
        }

        /// <summary>ChatBot の公開フィールド name（型 type）。無い・公開でない・型が違うときは、その旨で失敗する。</summary>
        private static FieldInfo PublicField(Scene scene, string name, Type type)
        {
            var field = scene.ChatBot.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "ChatBot に " + name + " が無い");
            Assert.That(field.IsPublic, Is.True, "ChatBot の " + name + " が公開フィールドではない");
            Assert.That(field.FieldType, Is.EqualTo(type), "ChatBot の " + name + " の型");
            return field;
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
