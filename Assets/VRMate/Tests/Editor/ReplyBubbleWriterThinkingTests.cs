using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ReplyBubbleWriter の考え中の吹き出し。
    /// SetThinking(true) で考え中になると aruka の吹き出しを 1 つ足して「・」を出し、Tick で進めた時間の 0.4 秒ごとに
    /// 「・」→「・・」→「・・・」→「・」と替える（点は U+30FB）。負・NaN・無限大の delta では時間を進めない。
    /// 考え中の吹き出しが表示されている間に届いた次の返事の文（null・空でないもの）は、新しい吹き出しを足さず、その吹き出しに書く。
    /// そうして返事の吹き出しになった後は点を書かない。返事にならないまま SetThinking(false) で考え中が終わると、その吹き出しを消す。
    /// 古い順の整理で消えた（IsShown が false の）吹き出しには書かず、消す操作もしない。
    /// 偽の view で Add / Set / IsShown / Remove の呼び出しを記録して確かめる。
    /// </summary>
    public class ReplyBubbleWriterThinkingTests
    {
        private const long Connection = 1;
        private const long Turn = 1;

        private const string Dot1 = "\u30FB";
        private const string Dot2 = "\u30FB\u30FB";
        private const string Dot3 = "\u30FB\u30FB\u30FB";

        private const float Frame = 1f / 60f;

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
            IsShown,
            Remove,
        }

        private sealed class Call
        {
            public Call(CallKind kind, FakeBubble bubble, string text)
            {
                Kind = kind;
                Bubble = bubble;
                Text = text;
            }

            public CallKind Kind { get; }

            /// <summary>Add では作って返した吹き出し（null を返したなら null）、ほかでは渡された吹き出し。</summary>
            public FakeBubble Bubble { get; }

            /// <summary>Add と Set に渡された文字列。IsShown と Remove では null。</summary>
            public string Text { get; }

            public override string ToString()
            {
                var hasText = Kind == CallKind.Add || Kind == CallKind.Set;
                return Kind + "(" + (Bubble == null ? "null" : Bubble.ToString()) + (hasText ? ", " + Escape(Text) : string.Empty) + ")";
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

                Calls.Add(new Call(CallKind.Add, bubble, text));
                return bubble;
            }

            public void Set(FakeBubble bubble, string text)
            {
                Calls.Add(new Call(CallKind.Set, bubble, text));
            }

            // タグは ReplyBubbleWriterMarksTests で確かめる。ここではタグを渡さないので呼ばれない
            public void SetTags(FakeBubble bubble, IReadOnlyList<ToolTag> tags)
            {
            }

            public bool IsShown(FakeBubble bubble)
            {
                Calls.Add(new Call(CallKind.IsShown, bubble, null));
                return bubble != null && !_hidden.Contains(bubble);
            }

            public void Remove(FakeBubble bubble)
            {
                Calls.Add(new Call(CallKind.Remove, bubble, null));
                _hidden.Add(bubble);
            }

            /// <summary>Add・Set・Remove の呼び出しだけを順に返す。</summary>
            public List<Call> Writes()
            {
                return Calls.Where(call => call.Kind != CallKind.IsShown).ToList();
            }

            public List<Call> WritesSince(int count)
            {
                return Calls.Skip(count).Where(call => call.Kind != CallKind.IsShown).ToList();
            }

            /// <summary>bubble に最後に書いた文字列（Add か Set）。書いていなければ null。</summary>
            public string Shown(FakeBubble bubble)
            {
                var last = Calls.LastOrDefault(call => (call.Kind == CallKind.Add || call.Kind == CallKind.Set) && call.Bubble == bubble && bubble != null);
                return last == null ? null : last.Text;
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

        private static ReplyBubbleWriter<FakeBubble> NewWriter(out FakeView view)
        {
            view = new FakeView();
            return new ReplyBubbleWriter<FakeBubble>(view);
        }

        /// <summary>考え中にして、足された吹き出しを返す。</summary>
        private static FakeBubble StartThinking(ReplyBubbleWriter<FakeBubble> writer, FakeView view)
        {
            var before = view.Bubbles.Count;
            writer.SetThinking(true);
            Assert.That(view.Bubbles.Count, Is.EqualTo(before + 1), "前提: 考え中の吹き出しが 1 つ足された: " + view.Describe());
            return view.Bubbles.Last();
        }

        /// <summary>seconds 秒を Frame ごとの Tick で進める。</summary>
        private static void Run(ReplyBubbleWriter<FakeBubble> writer, double seconds, float frame = Frame)
        {
            var frames = (int)System.Math.Round(seconds / frame);
            for (var i = 0; i < frames; i++)
            {
                writer.Tick(frame);
            }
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

        // ---- 考え中になると吹き出しを 1 つ足す ----

        /// <summary>考え中になると、aruka の吹き出しを 1 つ足して「・」を出す。</summary>
        [Test]
        public void SetThinkingTrue_AddsOneBubbleWithOneDot()
        {
            var writer = NewWriter(out var view);

            writer.SetThinking(true);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], Dot1, "考え中の吹き出し");
        }

        /// <summary>考え中のまま SetThinking(true) が続いても、吹き出しは 2 つにならない。</summary>
        [TestCase(2)]
        [TestCase(5)]
        public void SetThinkingTrue_DoesNotAddAnotherBubble_WhenRepeated(int times)
        {
            var writer = NewWriter(out var view);

            for (var i = 0; i < times; i++)
            {
                writer.SetThinking(true);
                writer.Tick(0.1f);
            }

            Assert.That(view.Count(CallKind.Add), Is.EqualTo(1), "SetThinking(true) を " + times + " 回: " + view.Describe());
        }

        /// <summary>考え中でないときの SetThinking(false) と Tick は、view を呼ばない。</summary>
        [Test]
        public void SetThinkingFalseAndTick_DoNotCallView_WhenNotThinking()
        {
            var writer = NewWriter(out var view);

            writer.SetThinking(false);
            Run(writer, 2.0);
            writer.SetThinking(false);

            Assert.That(view.Calls, Is.Empty, view.Describe());
        }

        // ---- 点が 0.4 秒ごとに替わる ----

        /// <summary>考え中の吹き出しの点は、0.4 秒ごとに 1 → 2 → 3 → 1 個と替わる。</summary>
        [Test]
        public void Tick_CyclesDotsEveryZeroPointFourSeconds()
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);
            var expected = new[] { Dot1, Dot2, Dot3, Dot1, Dot2, Dot3, Dot1 };

            // 各区間の真ん中（0.2, 0.6, 1.0, ... 秒）で見る
            var elapsed = 0.0;
            for (var i = 0; i < expected.Length; i++)
            {
                var middle = 0.4 * i + 0.2;
                while (elapsed < middle - 1e-6)
                {
                    writer.Tick(Frame);
                    elapsed += Frame;
                }

                Assert.That(view.Shown(bubble), Is.EqualTo(expected[i]), "t=" + elapsed.ToString("0.###") + ": " + view.Describe());
            }
        }

        /// <summary>点の切り替えは 0.4 秒ちょうどの前後で起きる（0.39 秒では 1 個、0.41 秒では 2 個）。</summary>
        [Test]
        public void Tick_ChangesToTwoDotsBetweenPointThreeNineAndPointFourOneSeconds()
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);

            for (var i = 0; i < 7; i++)
            {
                writer.Tick(0.05f);
            }

            writer.Tick(0.04f);
            Assert.That(view.Shown(bubble), Is.EqualTo(Dot1), "0.39 秒: " + view.Describe());

            writer.Tick(0.02f);
            Assert.That(view.Shown(bubble), Is.EqualTo(Dot2), "0.41 秒: " + view.Describe());
        }

        /// <summary>考え中の吹き出しに書く文字列は、「・」「・・」「・・・」のどれかだけ。</summary>
        [Test]
        public void Tick_WritesOnlyOneToThreeDots()
        {
            var writer = NewWriter(out var view);
            StartThinking(writer, view);

            Run(writer, 10.0);

            var texts = view.Writes().Where(call => call.Kind == CallKind.Add || call.Kind == CallKind.Set).Select(call => call.Text).Distinct().ToList();
            Assert.That(texts, Is.SubsetOf(new[] { Dot1, Dot2, Dot3 }), view.Describe());
            Assert.That(view.Writes().Where(call => call.Kind == CallKind.Set).Select(call => call.Bubble).Distinct(), Is.EqualTo(new[] { view.Bubbles[0] }), "考え中の吹き出しのほかに書いた: " + view.Describe());
        }

        /// <summary>負・NaN・無限大の delta では点の時間が進まず、後の正しい delta の進み方も変わらない。</summary>
        [TestCase(-0.5f)]
        [TestCase(-1e-6f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Tick_DoesNotAdvanceDots_WhenDeltaIsNegativeOrNotFinite(float delta)
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);
            for (var i = 0; i < 6; i++)
            {
                writer.Tick(0.05f);
            }

            for (var i = 0; i < 20; i++)
            {
                writer.Tick(delta);
            }

            Assert.That(view.Shown(bubble), Is.EqualTo(Dot1), "0.3 秒のあと delta " + delta + " を 20 回: " + view.Describe());

            writer.Tick(0.05f);
            Assert.That(view.Shown(bubble), Is.EqualTo(Dot1), "0.35 秒: " + view.Describe());
            writer.Tick(0.06f);
            Assert.That(view.Shown(bubble), Is.EqualTo(Dot2), "0.41 秒: " + view.Describe());
        }

        /// <summary>考え直すと、点は 1 個から数え直す。</summary>
        [Test]
        public void SetThinkingTrue_StartsDotsFromOne_WhenThinkingStartsAgain()
        {
            var writer = NewWriter(out var view);
            StartThinking(writer, view);
            Run(writer, 1.0);
            writer.SetThinking(false);

            var second = StartThinking(writer, view);
            Assert.That(view.Shown(second), Is.EqualTo(Dot1), view.Describe());

            Run(writer, 0.2);
            Assert.That(view.Shown(second), Is.EqualTo(Dot1), "考え直して 0.2 秒: " + view.Describe());
            Run(writer, 0.4);
            Assert.That(view.Shown(second), Is.EqualTo(Dot2), "考え直して 0.6 秒: " + view.Describe());
        }

        // ---- 返事の最初の文は考え中の吹き出しに書く ----

        /// <summary>考え中の吹き出しがある間に返事の最初の文が届くと、吹き出しを足さずに、その吹き出しを返事の文にする。</summary>
        [Test]
        public void Append_SetsFirstTextOnThinkingBubbleWithoutAdding()
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);
            Run(writer, 0.5);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "こんにちは。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertSet(writes[0], bubble, "こんにちは。", "返事の最初の文");
            Assert.That(view.Bubbles.Count, Is.EqualTo(1), "吹き出しが増えた: " + view.Describe());
        }

        /// <summary>考え中の吹き出しが返事になった後の文は、同じ吹き出しに返事の全文を書く。</summary>
        [Test]
        public void Append_SetsWholeReplyOnFormerThinkingBubble_ForFollowingTexts()
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);

            writer.Append(Connection, Turn, "前半。");
            writer.Append(Connection, Turn, "後半。");
            writer.Append(Connection, Turn, "最後。");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(4), view.Describe());
            AssertSet(writes[1], bubble, "前半。", "1 文目");
            AssertSet(writes[2], bubble, "前半。後半。", "2 文目");
            AssertSet(writes[3], bubble, "前半。後半。最後。", "3 文目");
        }

        /// <summary>返事の文は、考え中の吹き出しに書くときも、先頭の空白文字を除くほかは中身を変えない（先頭の空白は ReplyBubbleWriterLeadingWhitespaceTests で確かめる）。</summary>
        [TestCase("**太字**と\r\n改行")]
        [TestCase("途中の  空白と後ろの空白  ")]
        [TestCase("\u30FB\u30FB\u30FB")]
        [TestCase("<b>タグ</b>")]
        public void Append_KeepsTextUnchanged_WhenWritingOnThinkingBubble(string text)
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);

            writer.Append(Connection, Turn, text);
            writer.Append(Connection, Turn, "続き");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertSet(writes[1], bubble, text, "1 文目");
            AssertSet(writes[2], bubble, text + "続き", "2 文目");
        }

        /// <summary>返事になった吹き出しには、時間が進んでも点を書かない。</summary>
        [Test]
        public void Tick_DoesNotWriteDots_AfterThinkingBubbleBecameReply()
        {
            var writer = NewWriter(out var view);
            StartThinking(writer, view);
            Run(writer, 0.3);
            writer.Append(Connection, Turn, "返事。");
            var before = view.Calls.Count;

            Run(writer, 3.0);

            Assert.That(view.WritesSince(before), Is.Empty, "返事の吹き出しに書いた: " + view.Describe());
        }

        /// <summary>返事になった後に考え中が終わっても、その吹き出しは消さない。</summary>
        [Test]
        public void SetThinkingFalse_DoesNotRemove_AfterThinkingBubbleBecameReply()
        {
            var writer = NewWriter(out var view);
            StartThinking(writer, view);
            writer.Append(Connection, Turn, "返事。");

            writer.SetThinking(false);
            Run(writer, 1.0);

            Assert.That(view.Count(CallKind.Remove), Is.Zero, view.Describe());
        }

        /// <summary>null・空の文は考え中の吹き出しを返事に変えず、点はそのまま替わり続け、その後の文でその吹き出しが返事になる。</summary>
        [TestCase(null)]
        [TestCase("")]
        public void Append_KeepsThinkingBubble_WhenTextIsNullOrEmpty(string text)
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, text);
            Assert.That(view.WritesSince(before), Is.Empty, Escape(text) + " で書いた: " + view.Describe());

            Run(writer, 0.6);
            Assert.That(view.Shown(bubble), Is.EqualTo(Dot2), Escape(text) + " の後も点が替わる: " + view.Describe());

            var beforeReply = view.Calls.Count;
            writer.Append(Connection, Turn, "返事。");
            var writes = view.WritesSince(beforeReply);
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertSet(writes[0], bubble, "返事。", Escape(text) + " の後の文");
        }

        /// <summary>前の返事の途中で考え中になると、その後に届いた文は前の返事の吹き出しではなく考え中の吹き出しに、その文から書き始める。</summary>
        [Test]
        public void Append_WritesOnThinkingBubbleFromThatText_WhenThinkingStartsInTheMiddleOfAReply()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前の返事の前半。");
            var previous = view.Bubbles[0];
            var thinking = StartThinking(writer, view);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "前の返事の後半。");
            writer.Append(Connection, Turn, "最後。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], thinking, "前の返事の後半。", "考え中になった後の文");
            AssertSet(writes[1], thinking, "前の返事の後半。最後。", "その続き");
            Assert.That(view.Calls.Skip(before).Any(call => call.Kind == CallKind.Set && call.Bubble == previous), Is.False, "前の返事の吹き出しに書いた: " + view.Describe());
        }

        /// <summary>考え中の吹き出しが返事になった後の別の返事は、これまでどおり新しい吹き出しに書く。</summary>
        [Test]
        public void Append_AddsNewBubbleForAnotherReply_AfterThinkingBubbleBecameReply()
        {
            var writer = NewWriter(out var view);
            StartThinking(writer, view);
            writer.Append(Connection, 1, "一つ目の返事。");
            writer.SetThinking(false);
            var before = view.Calls.Count;

            writer.Append(Connection, 2, "二つ目の返事。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], "二つ目の返事。", "別の返事");
        }

        // ---- 返事にならないまま考え中が終わると消す ----

        /// <summary>返事の文が届かないまま考え中が終わると、考え中の吹き出しを消す。</summary>
        [Test]
        public void SetThinkingFalse_RemovesThinkingBubble_WhenNoReplyTextArrived()
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);
            Run(writer, 1.0);
            var before = view.Calls.Count;

            writer.SetThinking(false);

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            Assert.That(writes[0].Kind, Is.EqualTo(CallKind.Remove), view.Describe());
            Assert.That(writes[0].Bubble, Is.SameAs(bubble), view.Describe());
        }

        /// <summary>null・空の文しか届かないまま考え中が終わっても、考え中の吹き出しを消す。</summary>
        [TestCase(null)]
        [TestCase("")]
        public void SetThinkingFalse_RemovesThinkingBubble_WhenOnlyNullOrEmptyTextArrived(string text)
        {
            var writer = NewWriter(out var view);
            var bubble = StartThinking(writer, view);
            writer.Append(Connection, Turn, text);

            writer.SetThinking(false);

            Assert.That(view.Calls.Where(call => call.Kind == CallKind.Remove).Select(call => call.Bubble), Is.EqualTo(new[] { bubble }), view.Describe());
        }

        /// <summary>考え中の吹き出しを消した後は、Tick も SetThinking(false) も view を呼ばない。</summary>
        [Test]
        public void TickAndSetThinkingFalse_DoNotCallView_AfterThinkingBubbleWasRemoved()
        {
            var writer = NewWriter(out var view);
            StartThinking(writer, view);
            writer.SetThinking(false);
            var before = view.Calls.Count;

            Run(writer, 2.0);
            writer.SetThinking(false);

            Assert.That(view.WritesSince(before), Is.Empty, view.Describe());
        }

        /// <summary>考え中の吹き出しを消した後の返事の文は、新しい吹き出しに書く。</summary>
        [Test]
        public void Append_AddsNewBubble_AfterThinkingBubbleWasRemoved()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            writer.SetThinking(false);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "遅れて届いた返事。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], "遅れて届いた返事。", "消した後の文");
            Assert.That(writes[0].Bubble, Is.Not.SameAs(thinking), view.Describe());
        }

        // ---- 古い順の整理で消えた考え中の吹き出し ----

        /// <summary>考え中の吹き出しが古い順の整理で消えていたら、返事の最初の文は新しい吹き出しになる。</summary>
        [Test]
        public void Append_AddsNewBubble_WhenThinkingBubbleIsNoLongerShown()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            view.Hide(thinking);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "前半。");
            writer.Append(Connection, Turn, "後半。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], "前半。", "整理で消えた後の最初の文");
            Assert.That(writes[0].Bubble, Is.Not.SameAs(thinking), view.Describe());
            AssertSet(writes[1], writes[0].Bubble, "前半。後半。", "新しい吹き出しの続き");
        }

        /// <summary>古い順の整理で消えた考え中の吹き出しには、点を書かず、考え中が終わっても消す操作をしない。</summary>
        [Test]
        public void TickAndSetThinkingFalse_DoNotTouchThinkingBubble_WhenItIsNoLongerShown()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            view.Hide(thinking);
            var before = view.Calls.Count;

            Run(writer, 2.0);
            writer.SetThinking(false);

            Assert.That(view.WritesSince(before), Is.Empty, "整理で消えた吹き出しに書いた・消した: " + view.Describe());
        }

        // ---- Add が null を返す ----

        /// <summary>考え中の吹き出しを Add が作れなかったら（null）、点を書かず、消す操作もせず、返事の最初の文は新しい吹き出しになる。</summary>
        [Test]
        public void NeverPassesNullBubbleToView_WhenAddReturnedNullForThinkingBubble()
        {
            var writer = NewWriter(out var view);
            view.ReturnNullFromNextAdd();

            writer.SetThinking(true);
            Run(writer, 1.0);
            writer.Append(Connection, Turn, "返事。");
            writer.SetThinking(false);

            Assert.That(view.Calls.Where(call => call.Kind != CallKind.Add && call.Bubble == null), Is.Empty, "null の吹き出しを view に渡した: " + view.Describe());
            var adds = view.Calls.Where(call => call.Kind == CallKind.Add).ToList();
            Assert.That(adds.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(adds[1], "返事。", "作れなかった後の返事の最初の文");
        }

        /// <summary>考え中の吹き出しを Add が作れなかったまま考え中が終わっても、何も消さない。</summary>
        [Test]
        public void SetThinkingFalse_RemovesNothing_WhenAddReturnedNullForThinkingBubble()
        {
            var writer = NewWriter(out var view);
            view.ReturnNullFromNextAdd();
            writer.SetThinking(true);

            writer.SetThinking(false);

            Assert.That(view.Count(CallKind.Remove), Is.Zero, view.Describe());
        }

        // ---- 順と連続 ----

        /// <summary>考え中・返事・終わりがまざった順でも、吹き出しは考え始めるたびに 1 つだけ足され、返事にならなかったものだけが消える。</summary>
        [Test]
        public void MixedSequence_AddsOneBubblePerThinkingAndRemovesOnlyThoseNotTurnedIntoReplies()
        {
            var writer = NewWriter(out var view);

            // 1 回目: 考え中のまま返事にならずに終わる
            writer.SetThinking(true);
            writer.SetThinking(true);
            Run(writer, 0.5);
            writer.SetThinking(false);

            // 2 回目: 返事になる
            writer.SetThinking(true);
            Run(writer, 0.9);
            writer.Append(Connection, 1, "返事 1。");
            writer.SetThinking(false);
            writer.Append(Connection, 1, "続き。");

            // 3 回目: null・空だけが届いて終わる
            writer.SetThinking(true);
            writer.Append(Connection, 2, null);
            writer.Append(Connection, 2, string.Empty);
            writer.SetThinking(false);

            // 4 回目: 整理で消えた後に返事が届く
            writer.SetThinking(true);
            view.Hide(view.Bubbles.Last());
            writer.Append(Connection, 3, "返事 3。");
            writer.SetThinking(false);

            Assert.That(view.Bubbles.Count, Is.EqualTo(5), "考え中 4 回 + 整理で消えた後の返事 1 つ: " + view.Describe());
            var removed = view.Calls.Where(call => call.Kind == CallKind.Remove).Select(call => call.Bubble).ToList();
            Assert.That(removed, Is.EqualTo(new[] { view.Bubbles[0], view.Bubbles[2] }), view.Describe());
            Assert.That(view.Shown(view.Bubbles[1]), Is.EqualTo("返事 1。続き。"), view.Describe());
            Assert.That(view.Shown(view.Bubbles[4]), Is.EqualTo("返事 3。"), view.Describe());
            Assert.That(view.Shown(view.Bubbles[3]), Is.EqualTo(Dot1), "整理で消えた吹き出しに書いた: " + view.Describe());
        }
    }
}
