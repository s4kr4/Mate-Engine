using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ReplyBubbleWriter のツールのタグ（SetTags）。
    /// 本文とタグは別々に運ばれる。本文として view に書く文字列（Add・Set）は、タグの有無に関わらず届いた本文だけで、タグは view の SetTags で吹き出しに付ける。
    /// その返事（connection と turn の組）の吹き出しが表示中ならそこにタグを付け、本文があとから足されてもタグは付いたままで付け直さない。
    /// 吹き出しが無い（別の返事が最後・まだ何も無い・整理で消えた）なら本文が空の吹き出しを作ってタグを付け、同じ返事の本文があとから届いたらそこに書く。
    /// 考え中の点の吹き出しが表示中なら、それをタグの吹き出し（本文は空）にし、考え中が終わっても消さない。別の返事の吹き出しには前の返事のタグを付けない。
    /// タグが null か空なら何も変えず、同じ返事に 2 回届いたらあとのタグに置き換える。
    /// タグを付けた吹き出しが整理で消えたあとに同じ返事の本文が届いたら、新しい吹き出しにもタグを付ける。
    /// 吹き出しの本文は届いた本文だけから、タグは「その返事に最後に届いたタグ」だけから決まり、届いた順と回数に依存しない。
    /// 偽の view で Add / Set / SetTags / IsShown / Remove の呼び出しを記録して確かめる。
    /// </summary>
    public class ReplyBubbleWriterMarksTests
    {
        private const long Connection = 1;
        private const long Turn = 1;

        private sealed class FakeBubble
        {
            public FakeBubble(int number)
            {
                Number = number;
            }

            public int Number { get; }

            public override string ToString()
            {
                return "#" + Number;
            }
        }

        private enum CallKind
        {
            Add,
            Set,
            SetTags,
            IsShown,
            Remove,
        }

        private sealed class Call
        {
            public Call(CallKind kind, FakeBubble bubble, string text, IReadOnlyList<ToolTag> tags)
            {
                Kind = kind;
                Bubble = bubble;
                Text = text;
                Tags = tags;
            }

            public CallKind Kind { get; }

            /// <summary>Add では作って返した吹き出し（null を返したなら null）、ほかでは渡された吹き出し。</summary>
            public FakeBubble Bubble { get; }

            /// <summary>Add と Set に渡された文字列。ほかでは null。</summary>
            public string Text { get; }

            /// <summary>SetTags に渡されたタグの写し（渡されたのが null なら null）。ほかでは null。</summary>
            public IReadOnlyList<ToolTag> Tags { get; }

            public override string ToString()
            {
                var target = Bubble == null ? "null" : Bubble.ToString();
                switch (Kind)
                {
                    case CallKind.Add:
                    case CallKind.Set:
                        return Kind + "(" + target + ", " + Escape(Text) + ")";
                    case CallKind.SetTags:
                        return Kind + "(" + target + ", " + DescribeTags(Tags) + ")";
                    default:
                        return Kind + "(" + target + ")";
                }
            }
        }

        /// <summary>呼び出しを順に記録する view。古い順の整理で消えた吹き出しは Hide で表し、Add が null を返す回は ReturnNullFromNextAdd で指定する。</summary>
        private sealed class FakeView : IReplyBubbleView<FakeBubble>
        {
            private readonly HashSet<FakeBubble> _hidden = new HashSet<FakeBubble>();
            private int _nullAdds;

            public List<Call> Calls { get; } = new List<Call>();

            public List<FakeBubble> Bubbles { get; } = new List<FakeBubble>();

            public void Hide(FakeBubble bubble)
            {
                _hidden.Add(bubble);
            }

            public void ReturnNullFromNextAdd()
            {
                _nullAdds++;
            }

            public FakeBubble Add(string text)
            {
                FakeBubble bubble = null;
                if (_nullAdds > 0)
                {
                    _nullAdds--;
                }
                else
                {
                    bubble = new FakeBubble(Bubbles.Count + 1);
                    Bubbles.Add(bubble);
                }

                Calls.Add(new Call(CallKind.Add, bubble, text, null));
                return bubble;
            }

            public void Set(FakeBubble bubble, string text)
            {
                Calls.Add(new Call(CallKind.Set, bubble, text, null));
            }

            public void SetTags(FakeBubble bubble, IReadOnlyList<ToolTag> tags)
            {
                // 呼び出しのあとで並びが書き換えられても記録が変わらないよう、写しを持つ
                Calls.Add(new Call(CallKind.SetTags, bubble, null, tags == null ? null : tags.ToList()));
            }

            public bool IsShown(FakeBubble bubble)
            {
                Calls.Add(new Call(CallKind.IsShown, bubble, null, null));
                return bubble != null && !_hidden.Contains(bubble);
            }

            public void Remove(FakeBubble bubble)
            {
                Calls.Add(new Call(CallKind.Remove, bubble, null, null));
                _hidden.Add(bubble);
            }

            /// <summary>Add・Set・SetTags・Remove の呼び出しだけを順に返す。</summary>
            public List<Call> Writes()
            {
                return Calls.Where(call => call.Kind != CallKind.IsShown).ToList();
            }

            public List<Call> WritesSince(int count)
            {
                return Calls.Skip(count).Where(call => call.Kind != CallKind.IsShown).ToList();
            }

            /// <summary>bubble に最後に書いた本文（Add か Set）。書いていなければ null。</summary>
            public string Shown(FakeBubble bubble)
            {
                var last = Calls.LastOrDefault(call => (call.Kind == CallKind.Add || call.Kind == CallKind.Set) && call.Bubble == bubble && bubble != null);
                return last == null ? null : last.Text;
            }

            /// <summary>bubble に付けたタグの呼び出し（SetTags）を順に返す。</summary>
            public List<Call> TagCalls(FakeBubble bubble)
            {
                return Calls.Where(call => call.Kind == CallKind.SetTags && call.Bubble == bubble).ToList();
            }

            /// <summary>bubble に最後に付けたタグ。付けていなければ null。</summary>
            public IReadOnlyList<ToolTag> TagsOn(FakeBubble bubble)
            {
                var last = TagCalls(bubble).LastOrDefault();
                return last == null ? null : last.Tags;
            }

            public int Count(CallKind kind)
            {
                return Calls.Count(call => call.Kind == kind);
            }

            public string Describe()
            {
                return Calls.Count == 0 ? "（呼び出しなし）" : string.Join(" ", Calls.Where(call => call.Kind != CallKind.IsShown));
            }
        }

        private static string Escape(string text)
        {
            if (text == null)
            {
                return "null";
            }

            return "\"" + text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        }

        private static string DescribeTags(IReadOnlyList<ToolTag> tags)
        {
            if (tags == null)
            {
                return "null";
            }

            return "[" + string.Join(", ", tags.Select(tag => ReferenceEquals(tag, null) ? "null" : Escape(tag.Label) + (tag.Ok ? string.Empty : "!"))) + "]";
        }

        private static ReplyBubbleWriter<FakeBubble> NewWriter(out FakeView view)
        {
            view = new FakeView();
            return new ReplyBubbleWriter<FakeBubble>(view);
        }

        private static void AssertAdd(Call call, string text, string context)
        {
            Assert.That(call.Kind, Is.EqualTo(CallKind.Add), context + ": Add ではなく " + call + " が呼ばれた");
            Assert.That(call.Text, Is.EqualTo(text), context + ": Add に渡した文字列が " + Escape(text) + " ではない: " + Escape(call.Text));
        }

        private static void AssertSet(Call call, FakeBubble bubble, string text, string context)
        {
            Assert.That(call.Kind, Is.EqualTo(CallKind.Set), context + ": Set ではなく " + call + " が呼ばれた");
            Assert.That(call.Bubble, Is.SameAs(bubble), context + ": Set の相手が " + bubble + " ではない: " + call);
            Assert.That(call.Text, Is.EqualTo(text), context + ": Set に渡した文字列が " + Escape(text) + " ではない: " + Escape(call.Text));
        }

        private static void AssertSetTags(Call call, FakeBubble bubble, IReadOnlyList<ToolTag> tags, string context)
        {
            Assert.That(call.Kind, Is.EqualTo(CallKind.SetTags), context + ": SetTags ではなく " + call + " が呼ばれた");
            Assert.That(call.Bubble, Is.SameAs(bubble), context + ": SetTags の相手が " + bubble + " ではない: " + call);
            ExpectSameTags(call.Tags, tags, context + ": SetTags に渡したタグ");
        }

        private static void ExpectSameTags(IReadOnlyList<ToolTag> actual, IReadOnlyList<ToolTag> expected, string context)
        {
            var message = context + ": 実際 " + DescribeTags(actual) + "・期待 " + DescribeTags(expected);
            Assert.That(actual, Is.Not.Null, message);
            Assert.That(actual.Count, Is.EqualTo(expected.Count), message);
            for (var i = 0; i < expected.Count; i++)
            {
                Assert.That(actual[i].Label, Is.EqualTo(expected[i].Label), message + "（" + i + " 番目のラベル）");
                Assert.That(actual[i].Ok, Is.EqualTo(expected[i].Ok), message + "（" + i + " 番目の成否）");
            }
        }

        /// <summary>Add と Set に渡した本文のどれにも、タグのラベルが現れないことを確かめる。</summary>
        private static void AssertNoLabelInText(FakeView view, string context)
        {
            var labels = new[] { Tags, OtherTags }.SelectMany(list => list).Select(tag => tag.Label).ToList();
            foreach (var call in view.Calls.Where(call => call.Kind == CallKind.Add || call.Kind == CallKind.Set))
            {
                foreach (var label in labels)
                {
                    Assert.That(call.Text != null && call.Text.Contains(label), Is.False, context + ": 本文にタグのラベル " + Escape(label) + " を書いた: " + view.Describe());
                }
            }
        }

        private static readonly IReadOnlyList<ToolTag> Tags = new List<ToolTag> { new ToolTag("時刻", true) };

        private static readonly IReadOnlyList<ToolTag> OtherTags = new List<ToolTag>
        {
            new ToolTag("リマインド登録（失敗）", false),
            new ToolTag("Web 検索 ×2", true),
        };

        private const float Frame = 1f / 60f;

        /// <summary>考え中にして、足された点の吹き出しを返す。</summary>
        private static FakeBubble StartThinking(ReplyBubbleWriter<FakeBubble> writer, FakeView view)
        {
            var before = view.Bubbles.Count;
            writer.SetThinking(true);
            Assert.That(view.Bubbles.Count, Is.EqualTo(before + 1), "前提: 考え中の吹き出しが 1 つ足された: " + view.Describe());
            return view.Bubbles.Last();
        }

        /// <summary>seconds 秒を Frame ごとの Tick で進める。</summary>
        private static void Run(ReplyBubbleWriter<FakeBubble> writer, double seconds)
        {
            var frames = (int)Math.Round(seconds / Frame);
            for (var i = 0; i < frames; i++)
            {
                writer.Tick(Frame);
            }
        }

        // ---- 本文は届いた本文だけ ----

        /// <summary>タグを付けたあとも、本文として view に書く文字列は届いた本文だけで、タグのラベルや改行を足さない。</summary>
        [TestCase("一行目\n")]
        [TestCase("一行目\r\n二行目\r\n")]
        [TestCase("- 項目\n- 項目")]
        [TestCase("**太字**")]
        [TestCase("<b>タグ</b>")]
        [TestCase("途中の  空白と後ろの空白  ")]
        public void Text_IsOnlyReceivedText_WithOrWithoutTags(string text)
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, text);

            writer.SetTags(Connection, Turn, Tags);
            writer.Append(Connection, Turn, "続き");

            Assert.That(view.Shown(view.Bubbles[0]), Is.EqualTo(text + "続き"), view.Describe());
            AssertNoLabelInText(view, "本文 " + Escape(text));
        }

        // ---- 表示中の吹き出しにタグを付ける ----

        /// <summary>その返事の吹き出しが表示中なら、その吹き出しにタグを付け、吹き出しは足さない。</summary>
        [Test]
        public void SetTags_PutsTagsOnShownReplyBubble()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前半。");
            writer.Append(Connection, Turn, "後半。");
            var bubble = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, Tags);

            var writes = view.WritesSince(before);
            Assert.That(writes.Count(call => call.Kind == CallKind.Add || call.Kind == CallKind.Remove), Is.Zero, "吹き出しを足した・消した: " + view.Describe());
            Assert.That(writes.Count(call => call.Kind == CallKind.SetTags), Is.EqualTo(1), view.Describe());
            AssertSetTags(writes.Single(call => call.Kind == CallKind.SetTags), bubble, Tags, "タグ");
            Assert.That(view.Shown(bubble), Is.EqualTo("前半。後半。"), view.Describe());
        }

        /// <summary>タグのあとに同じ返事の本文が届いたら、本文だけを書き足し、タグは付いたままで付け直さない。</summary>
        [Test]
        public void Append_KeepsTagsWithoutSettingThemAgain_WhenSameReplyTextArrivesAfterTags()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "一。");
            writer.SetTags(Connection, Turn, Tags);
            var bubble = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "二。");
            writer.Append(Connection, Turn, "三。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], bubble, "一。二。", "タグのあとの 1 文目");
            AssertSet(writes[1], bubble, "一。二。三。", "タグのあとの 2 文目");
            Assert.That(view.Count(CallKind.Add), Is.EqualTo(1), "吹き出しが増えた: " + view.Describe());
        }

        // ---- その返事の吹き出しが無いとき ----

        /// <summary>まだ何も表示していないときは、本文が空の吹き出しを作ってタグを付ける。</summary>
        [Test]
        public void SetTags_AddsEmptyBubbleWithTags_WhenNothingIsShownYet()
        {
            var writer = NewWriter(out var view);

            writer.SetTags(Connection, Turn, Tags);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], string.Empty, "タグの吹き出し");
            AssertSetTags(writes[1], writes[0].Bubble, Tags, "タグの吹き出しのタグ");
        }

        /// <summary>タグの吹き出しに同じ返事の本文があとから届いたら、その吹き出しに本文だけを書き（吹き出しは増やさない）、タグは付け直さない。</summary>
        [Test]
        public void Append_WritesTextIntoTagsBubble_WhenSameReplyTextArrivesLater()
        {
            var writer = NewWriter(out var view);
            writer.SetTags(Connection, Turn, Tags);
            var bubble = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "本文。");
            writer.Append(Connection, Turn, "続き。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], bubble, "本文。", "タグのあとに届いた本文");
            AssertSet(writes[1], bubble, "本文。続き。", "その続き");
        }

        /// <summary>最後の吹き出しが別の返事（turn か connection が違う）なら、その吹き出しには触れず、本文が空の吹き出しを作ってタグを付ける。</summary>
        [TestCase(1L, 2L)]
        [TestCase(2L, 1L)]
        public void SetTags_AddsEmptyBubbleWithTags_WhenLastBubbleIsAnotherReply(long connection, long turn)
        {
            var writer = NewWriter(out var view);
            writer.Append(1, 1, "前の返事。");
            var previous = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.SetTags(connection, turn, Tags);

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], string.Empty, "別の返事のタグの吹き出し");
            Assert.That(writes[0].Bubble, Is.Not.SameAs(previous), view.Describe());
            AssertSetTags(writes[1], writes[0].Bubble, Tags, "別の返事のタグ");
            Assert.That(view.TagCalls(previous), Is.Empty, "前の返事の吹き出しにタグを付けた: " + view.Describe());
        }

        /// <summary>その返事の吹き出しが古い順の整理で消えていたら、消えた吹き出しには触れず、本文が空の吹き出しを作ってタグを付け、その後の本文はそこに書く。</summary>
        [Test]
        public void SetTags_AddsEmptyBubbleWithTags_WhenReplyBubbleIsNoLongerShown()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前半。");
            var trimmed = view.Bubbles[0];
            view.Hide(trimmed);
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, Tags);
            writer.Append(Connection, Turn, "後半。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertAdd(writes[0], string.Empty, "整理で消えたあとのタグの吹き出し");
            Assert.That(writes[0].Bubble, Is.Not.SameAs(trimmed), view.Describe());
            AssertSetTags(writes[1], writes[0].Bubble, Tags, "整理で消えたあとのタグ");
            Assert.That(writes[2].Kind, Is.EqualTo(CallKind.Set), view.Describe());
            Assert.That(writes[2].Bubble, Is.SameAs(writes[0].Bubble), "タグの吹き出しのほかに書いた: " + view.Describe());
            Assert.That(writes[2].Text, Does.EndWith("後半。"), view.Describe());
            AssertNoLabelInText(view, "整理で消えたあと");
        }

        /// <summary>タグの吹き出しを Add が作れなかったら（null）、null を view に渡さず、その返事の本文が届いたら本文の吹き出しを作ってタグを付ける。</summary>
        [Test]
        public void SetTags_NeverPassesNullBubbleToView_WhenAddReturnedNull()
        {
            var writer = NewWriter(out var view);
            view.ReturnNullFromNextAdd();

            writer.SetTags(Connection, Turn, Tags);
            writer.Append(Connection, Turn, "本文。");

            Assert.That(view.Calls.Where(call => call.Kind != CallKind.Add && call.Bubble == null), Is.Empty, "null の吹き出しを view に渡した: " + view.Describe());
            var adds = view.Writes().Where(call => call.Kind == CallKind.Add).ToList();
            Assert.That(adds.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(adds[1], "本文。", "作れなかったあとの本文");
            ExpectSameTags(view.TagsOn(adds[1].Bubble), Tags, "作れなかったあとの本文の吹き出しのタグ: " + view.Describe());
        }

        // ---- 整理で消えたあとの本文 ----

        /// <summary>タグを付けた吹き出しが古い順の整理で消えたあとに同じ返事の本文が届いたら、新しい吹き出しに本文を書き、そこにもタグを付ける。</summary>
        [Test]
        public void Append_PutsTagsOnNewBubble_WhenTaggedBubbleWasTrimmed()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前半。");
            writer.SetTags(Connection, Turn, Tags);
            var trimmed = view.Bubbles[0];
            view.Hide(trimmed);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "後半。");

            var writes = view.WritesSince(before);
            var add = writes.FirstOrDefault(call => call.Kind == CallKind.Add);
            Assert.That(add, Is.Not.Null, "新しい吹き出しを作っていない: " + view.Describe());
            AssertAdd(add, "後半。", "整理で消えたあとの本文");
            Assert.That(writes.Where(call => call.Bubble == trimmed), Is.Empty, "消えた吹き出しに書いた: " + view.Describe());
            ExpectSameTags(view.TagsOn(add.Bubble), Tags, "新しい吹き出しのタグ: " + view.Describe());
            Assert.That(view.TagCalls(add.Bubble).Count, Is.EqualTo(1), "新しい吹き出しにタグを 2 回以上付けた: " + view.Describe());
        }

        /// <summary>タグの吹き出し（本文は空）が整理で消えたあとに同じ返事の本文が届いたら、新しい吹き出しに本文を書き、そこにもタグを付ける。</summary>
        [Test]
        public void Append_PutsTagsOnNewBubble_WhenTagsOnlyBubbleWasTrimmed()
        {
            var writer = NewWriter(out var view);
            writer.SetTags(Connection, Turn, OtherTags);
            var trimmed = view.Bubbles[0];
            view.Hide(trimmed);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "本文。");

            var writes = view.WritesSince(before);
            var add = writes.FirstOrDefault(call => call.Kind == CallKind.Add);
            Assert.That(add, Is.Not.Null, "新しい吹き出しを作っていない: " + view.Describe());
            AssertAdd(add, "本文。", "整理で消えたあとの本文");
            ExpectSameTags(view.TagsOn(add.Bubble), OtherTags, "新しい吹き出しのタグ: " + view.Describe());
        }

        // ---- 考え中の吹き出し ----

        /// <summary>考え中の点の吹き出しが表示中なら、それを本文が空のタグの吹き出しにする（吹き出しは足さない）。</summary>
        [Test]
        public void SetTags_TurnsShownThinkingBubbleIntoEmptyTagsBubble()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            Run(writer, 0.5);
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, Tags);

            var writes = view.WritesSince(before);
            Assert.That(writes.Count(call => call.Kind == CallKind.Add || call.Kind == CallKind.Remove), Is.Zero, "吹き出しを足した・消した: " + view.Describe());
            Assert.That(view.Shown(thinking), Is.EqualTo(string.Empty), "考え中の吹き出しの本文が空になっていない: " + view.Describe());
            Assert.That(view.TagCalls(thinking).Count, Is.EqualTo(1), view.Describe());
            ExpectSameTags(view.TagsOn(thinking), Tags, "考え中の吹き出しのタグ");
        }

        /// <summary>タグの吹き出しになった考え中の吹き出しは、時間が進んでも点を書かれず、考え中が終わっても消えない。</summary>
        [Test]
        public void ThinkingBubble_KeepsTags_AfterThinkingEnds()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            writer.SetTags(Connection, Turn, Tags);
            var before = view.Calls.Count;

            Run(writer, 2.0);
            writer.SetThinking(false);
            Run(writer, 1.0);

            Assert.That(view.WritesSince(before), Is.Empty, "タグの吹き出しに書いた・消した: " + view.Describe());
            Assert.That(view.Shown(thinking), Is.EqualTo(string.Empty), view.Describe());
            ExpectSameTags(view.TagsOn(thinking), Tags, "考え中が終わったあとのタグ");
        }

        /// <summary>タグの吹き出しになった考え中の吹き出しに同じ返事の本文が届いたら、そこに本文だけを書き、タグは付け直さない。</summary>
        [Test]
        public void Append_WritesTextIntoThinkingBubbleThatBecameTagsBubble()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            writer.SetTags(Connection, Turn, Tags);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "本文。");
            writer.SetThinking(false);
            writer.Append(Connection, Turn, "続き。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], thinking, "本文。", "タグのあとの本文");
            AssertSet(writes[1], thinking, "本文。続き。", "考え中が終わったあとの続き");
        }

        /// <summary>考え中の吹き出しが返事の本文になったあとにタグが届いたら、その吹き出しにタグを付け、本文は変えない。</summary>
        [Test]
        public void SetTags_PutsTagsOnThinkingBubble_AfterItBecameReply()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            writer.Append(Connection, Turn, "本文。");
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, Tags);
            writer.SetThinking(false);

            var writes = view.WritesSince(before);
            Assert.That(writes.Count(call => call.Kind == CallKind.Add || call.Kind == CallKind.Remove), Is.Zero, view.Describe());
            Assert.That(view.TagCalls(thinking).Count, Is.EqualTo(1), view.Describe());
            ExpectSameTags(view.TagsOn(thinking), Tags, "考え中の吹き出しだった返事のタグ");
            Assert.That(view.Shown(thinking), Is.EqualTo("本文。"), view.Describe());
        }

        /// <summary>考え中の吹き出しが古い順の整理で消えていたら、そこには触れず、本文が空の吹き出しを作ってタグを付ける。</summary>
        [Test]
        public void SetTags_AddsEmptyBubbleWithTags_WhenThinkingBubbleIsNoLongerShown()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            view.Hide(thinking);
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, Tags);

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], string.Empty, "整理で消えた考え中のあとのタグの吹き出し");
            AssertSetTags(writes[1], writes[0].Bubble, Tags, "整理で消えた考え中のあとのタグ");
            Assert.That(view.TagCalls(thinking), Is.Empty, view.Describe());
        }

        // ---- 別の返事には付けない ----

        /// <summary>別の返事が始まった吹き出しには、前の返事のタグが付かない。</summary>
        [Test]
        public void Append_DoesNotCarryTags_ToAnotherReply()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, 1, "一つ目。");
            writer.SetTags(Connection, 1, Tags);
            var before = view.Calls.Count;

            writer.Append(Connection, 2, "二つ目。");
            writer.Append(Connection, 2, "続き。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], "二つ目。", "別の返事の最初の文");
            AssertSet(writes[1], writes[0].Bubble, "二つ目。続き。", "別の返事の続き");
        }

        /// <summary>タグの吹き出しのあとに別の返事の本文が届いたら、タグの吹き出しには触れず、新しい吹き出しに本文だけを書く。</summary>
        [Test]
        public void Append_AddsNewBubbleWithoutTags_WhenAnotherReplyFollowsTagsBubble()
        {
            var writer = NewWriter(out var view);
            writer.SetTags(Connection, 1, Tags);
            var tagsBubble = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.Append(Connection, 2, "次の返事。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], "次の返事。", "別の返事");
            Assert.That(view.Shown(tagsBubble), Is.EqualTo(string.Empty), view.Describe());
        }

        /// <summary>タグのあとに考え中になり、次の返事が考え中の吹き出しに書かれても、前の返事のタグは付かない。</summary>
        [Test]
        public void Append_DoesNotCarryTags_ToNextReplyInThinkingBubble()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, 1, "一つ目。");
            writer.SetTags(Connection, 1, Tags);
            var thinking = StartThinking(writer, view);
            var before = view.Calls.Count;

            writer.Append(Connection, 2, "二つ目。");
            writer.Append(Connection, 2, "続き。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], thinking, "二つ目。", "考え中の吹き出しになった次の返事");
            AssertSet(writes[1], thinking, "二つ目。続き。", "その続き");
            Assert.That(view.TagCalls(thinking), Is.Empty, "次の返事の吹き出しにタグを付けた: " + view.Describe());
            Assert.That(view.Shown(view.Bubbles[0]), Is.EqualTo("一つ目。"), "前の返事の吹き出しが変わった: " + view.Describe());
        }

        // ---- null と空 ----

        /// <summary>タグが null か空なら、どの状態でも view を呼ばず何も変えない。その後の本文の吹き出しにはタグを付けない。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void SetTags_ChangesNothing_WhenTagsAreNullOrEmpty(bool isNull)
        {
            var tags = isNull ? null : new List<ToolTag>();
            var writer = NewWriter(out var view);

            writer.SetTags(Connection, 1, tags);
            Assert.That(view.Calls, Is.Empty, "何も無いとき: " + view.Describe());

            writer.Append(Connection, 1, "本文。");
            var before = view.Calls.Count;
            writer.SetTags(Connection, 1, tags);
            Assert.That(view.WritesSince(before), Is.Empty, "本文の吹き出しがあるとき: " + view.Describe());

            var thinking = StartThinking(writer, view);
            before = view.Calls.Count;
            writer.SetTags(Connection, 2, tags);
            Assert.That(view.WritesSince(before), Is.Empty, "考え中のとき: " + view.Describe());

            writer.SetThinking(false);
            Assert.That(view.Calls.Where(call => call.Kind == CallKind.Remove).Select(call => call.Bubble), Is.EqualTo(new[] { thinking }), "タグの吹き出しにならなかった考え中の吹き出しが消えていない: " + view.Describe());

            writer.Append(Connection, 2, "次の返事。");
            Assert.That(view.Count(CallKind.SetTags), Is.Zero, "タグを付けた: " + view.Describe());
        }

        /// <summary>タグを付けたあとに null か空のタグが届いても、前のタグは外れない（view を呼ばない）。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void SetTags_KeepsPreviousTags_WhenNullOrEmptyArrivesLater(bool isNull)
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前半。");
            writer.SetTags(Connection, Turn, Tags);
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, isNull ? null : new List<ToolTag>());
            Assert.That(view.WritesSince(before), Is.Empty, view.Describe());

            writer.Append(Connection, Turn, "後半。");
            Assert.That(view.Shown(view.Bubbles[0]), Is.EqualTo("前半。後半。"), view.Describe());
            ExpectSameTags(view.TagsOn(view.Bubbles[0]), Tags, "前のタグ");
        }

        // ---- 置き換え ----

        /// <summary>同じ返事に 2 回タグが届いたら、同じ吹き出しのタグがあとのタグに置き換わり（積み上げない）、その後の本文では付け直さない。</summary>
        [Test]
        public void SetTags_ReplacesTags_WhenCalledAgainForSameReply()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "本文。");
            writer.SetTags(Connection, Turn, Tags);
            var bubble = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.SetTags(Connection, Turn, OtherTags);
            writer.Append(Connection, Turn, "続き。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSetTags(writes[0], bubble, OtherTags, "2 回目のタグ");
            AssertSet(writes[1], bubble, "本文。続き。", "その後の本文");
        }

        /// <summary>タグの吹き出しに同じ返事のタグがもう一度届いたら、吹き出しを足さずにあとのタグに置き換える。</summary>
        [Test]
        public void SetTags_ReplacesTagsInTagsBubble_WhenCalledAgain()
        {
            var writer = NewWriter(out var view);

            writer.SetTags(Connection, Turn, Tags);
            writer.SetTags(Connection, Turn, OtherTags);

            Assert.That(view.Count(CallKind.Add), Is.EqualTo(1), view.Describe());
            var bubble = view.Bubbles[0];
            var tagCalls = view.TagCalls(bubble);
            Assert.That(tagCalls.Count, Is.EqualTo(2), view.Describe());
            ExpectSameTags(tagCalls[0].Tags, Tags, "1 回目のタグ");
            ExpectSameTags(tagCalls[1].Tags, OtherTags, "2 回目のタグ");
        }

        // ---- 届いた順と回数に依存しない ----

        /// <summary>
        /// 同じ返事の本文とタグがどんな順に届いても（考え中の吹き出しから始まっても）、吹き出しは 1 つで、
        /// 最後に書いた本文は「届いた本文をすべてつないだもの」、最後に付けたタグは「最後に届いたタグ」になり、タグはタグが届いた回数だけ付ける。
        /// </summary>
        [Test]
        public void Bubble_DependsOnlyOnReplyTextAndLastTags_ForAnyArrivalOrder()
        {
            var random = new Random(20261211);
            for (var round = 0; round < 300; round++)
            {
                var writer = NewWriter(out var view);
                var startsThinking = round % 2 == 1;
                if (startsThinking)
                {
                    writer.SetThinking(true);
                }

                var texts = Enumerable.Range(1, 1 + random.Next(4)).Select(i => "文" + i + (random.Next(3) == 0 ? "\n" : "。")).ToList();
                var tagLists = Enumerable.Range(1, 1 + random.Next(2)).Select(i => i == 1 ? Tags : OtherTags).ToList();
                var steps = texts.Select(text => (IsTags: false, Text: text, Tags: (IReadOnlyList<ToolTag>)null)).ToList();
                var position = 0;
                foreach (var tags in tagLists)
                {
                    position = random.Next(position, steps.Count + 1);
                    steps.Insert(position, (IsTags: true, Text: (string)null, Tags: tags));
                    position++;
                }

                foreach (var step in steps)
                {
                    if (step.IsTags)
                    {
                        writer.SetTags(Connection, Turn, step.Tags);
                    }
                    else
                    {
                        writer.Append(Connection, Turn, step.Text);
                    }

                    Run(writer, 0.5);
                }

                writer.SetThinking(false);
                Run(writer, 0.5);

                var order = string.Join(" → ", steps.Select(step => step.IsTags ? "タグ " + DescribeTags(step.Tags) : "本文 " + Escape(step.Text)));
                Assert.That(view.Bubbles.Count, Is.EqualTo(1), order + ": " + view.Describe());
                Assert.That(view.Count(CallKind.Remove), Is.Zero, order + ": " + view.Describe());
                var bubble = view.Bubbles[0];
                Assert.That(view.Shown(bubble), Is.EqualTo(string.Concat(texts)), order + ": " + view.Describe());
                ExpectSameTags(view.TagsOn(bubble), tagLists.Last(), order + ": " + view.Describe());
                Assert.That(view.TagCalls(bubble).Count, Is.EqualTo(tagLists.Count), "タグを届いた回数のほかに付け直した: " + order + ": " + view.Describe());
            }
        }

        // ---- タグを受けない返事 ----

        /// <summary>タグを一度も受けない返事の吹き出しには、本文だけを書き、タグを付けない。</summary>
        [Test]
        public void Append_WritesOnlyReplyTextWithoutTags_WhenNoTagsArrived()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, 1, "前半。");
            writer.Append(Connection, 1, "後半。");
            writer.SetThinking(true);
            writer.Append(Connection, 2, "次の返事。");
            writer.SetThinking(false);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(4), view.Describe());
            AssertAdd(writes[0], "前半。", "1 つ目の返事の 1 文目");
            AssertSet(writes[1], writes[0].Bubble, "前半。後半。", "1 つ目の返事の 2 文目");
            AssertSet(writes[3], writes[2].Bubble, "次の返事。", "考え中の吹き出しになった 2 つ目の返事");
            Assert.That(view.Count(CallKind.SetTags), Is.Zero, "タグを受けていないのにタグを付けた: " + view.Describe());
        }
    }
}
