using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ReplyBubbleWriter が吹き出しに書く文字列の先頭の空白。
    /// 吹き出しに書く文字列（Add・Set）は、いつも「その吹き出しの返事の生のテキスト（最後に始め直してから受け取った text を受け取った順につないだもの）から、
    /// 先頭に続く空白文字（char.IsWhiteSpace が真になる文字）を除いたもの」になる。
    /// 除くのは返事の先頭だけで、途中の空行・末尾の改行や空白・同じ返事の 2 つ目以降の text の先頭にある改行（前の text との間の改行）は残す。
    /// 空白だけを受け取っている間は空文字列を書き、本文が届いた時点で本文の 1 文字目から書く。考え中の点の吹き出し・タグの吹き出しに書くときも同じ。
    /// ゼロ幅スペース（U+200B）と U+FEFF は空白文字ではない（char.IsWhiteSpace が偽）が、扱いを決めていないので確かめない。
    /// 偽の view で Add / Set / SetTags / IsShown / Remove の呼び出しを記録して確かめる。
    /// </summary>
    public class ReplyBubbleWriterLeadingWhitespaceTests
    {
        private const long Connection = 1;
        private const long Turn = 1;

        // 見分けにくい空白文字・ゼロ幅の文字は、ソースに直接書かず文字コードから作る
        private const char IdeographicSpace = (char)0x3000;
        private const char NoBreakSpace = (char)0x00A0;
        private const char ZeroWidthSpace = (char)0x200B;
        private const char ZeroWidthNoBreakSpace = (char)0xFEFF;
        private const char ZeroWidthNonJoiner = (char)0x200C;
        private const char WordJoiner = (char)0x2060;

        private static readonly string Ideo = IdeographicSpace.ToString();
        private static readonly string Nbsp = NoBreakSpace.ToString();

        private static readonly IReadOnlyList<ToolTag> Tags = new List<ToolTag> { new ToolTag("時刻", true) };

        // ---- 返事の最初の text が改行で始まる ----

        /// <summary>返事の最初の text が改行で始まるとき、吹き出しを足すときに渡す文字列は先頭の改行を除いたものになる。</summary>
        [TestCase("\nこんにちは", "こんにちは")]
        [TestCase("\r\n\n本文", "本文")]
        [TestCase("\n\n\n本文。", "本文。")]
        [TestCase("\r本文", "本文")]
        [TestCase("\n\r\n\r本文", "本文")]
        public void Append_AddsTextWithoutLeadingLineBreaks_WhenFirstTextStartsWithLineBreaks(string text, string expected)
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, text);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], expected, "改行で始まる最初の text " + Escape(text));
        }

        /// <summary>返事の最初の text が改行で始まるとき、続きを書き足した文字列からも先頭の改行を除く。</summary>
        [Test]
        public void Append_SetsTextWithoutLeadingLineBreaks_ForFollowingTexts()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, "\r\n\nこんにちは");
            writer.Append(Connection, Turn, "。元気？");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], "こんにちは", "1 文目");
            AssertSet(writes[1], writes[0].Bubble, "こんにちは。元気？", "2 文目");
        }

        // ---- 改行に限らず空白文字を除く ----

        /// <summary>char.IsWhiteSpace が真になる文字はどれも、返事の先頭に続いていれば除く（半角スペース・タブ・全角スペース U+3000 なども）。</summary>
        [Test]
        public void Append_RemovesLeadingChar_ForEveryCharThatIsWhiteSpace()
        {
            var whiteSpaces = WhiteSpaceChars();
            Assert.That(whiteSpaces.Count, Is.GreaterThanOrEqualTo(20), "前提: 空白文字を集められている: " + Escape(new string(whiteSpaces.ToArray())));
            Assert.That(whiteSpaces, Is.SupersetOf(new[] { '\n', '\r', ' ', '\t', IdeographicSpace, NoBreakSpace }), "前提: 代表の空白文字が集まっている");

            var failures = new List<string>();
            foreach (var whiteSpace in whiteSpaces)
            {
                var text = new string(whiteSpace, 3) + "本文";
                var writer = NewWriter(out var view);

                writer.Append(Connection, Turn, text);

                var writes = view.Writes();
                if (writes.Count != 1 || writes[0].Kind != CallKind.Add || writes[0].Text != "本文")
                {
                    failures.Add(Code(whiteSpace) + ": " + view.Describe());
                }
            }

            Assert.That(failures, Is.Empty, "先頭の空白文字を除いて \"本文\" を足さなかった（" + failures.Count + " / " + whiteSpaces.Count + " 文字）");
        }

        private static IEnumerable<TestCaseData> MixedLeadingWhiteSpaceTexts()
        {
            yield return new TestCaseData(" 本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenTextStartsWithSpace");
            yield return new TestCaseData("\t本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenTextStartsWithTab");
            yield return new TestCaseData(Ideo + "本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenTextStartsWithIdeographicSpace");
            yield return new TestCaseData(Ideo + Ideo + "本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenTextStartsWithTwoIdeographicSpaces");
            yield return new TestCaseData(Nbsp + "本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenTextStartsWithNoBreakSpace");
            yield return new TestCaseData(" \t" + Ideo + "\r\n本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenSpacesTabAndLineBreakAreMixed");
            yield return new TestCaseData("\r\n" + Ideo + Ideo + "\t \n本文").SetName("Append_RemovesMixedLeadingWhiteSpace_WhenLineBreaksSurroundSpaces");
        }

        /// <summary>種類の違う空白文字がまざって先頭に続いていても、すべて除く。</summary>
        [TestCaseSource(nameof(MixedLeadingWhiteSpaceTexts))]
        public void Append_RemovesMixedLeadingWhiteSpace(string text)
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, text);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], "本文", "空白文字で始まる最初の text " + Escape(text));
        }

        /// <summary>空白文字をすべて並べたものが先頭に続いていても、すべて除く。</summary>
        [Test]
        public void Append_RemovesLeadingWhiteSpace_WhenEveryWhiteSpaceCharLeadsTheText()
        {
            var whiteSpaces = WhiteSpaceChars();
            Assert.That(whiteSpaces.Count, Is.GreaterThanOrEqualTo(20), "前提: 空白文字を集められている");
            var text = new string(whiteSpaces.ToArray()) + "本文";
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, text);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], "本文", "空白文字をすべて並べた先頭");
        }

        /// <summary>先頭の文字が空白文字でなければ、何も除かない（記号・Markdown の印・全角の点・サロゲートの片割れなども残す）。</summary>
        [Test]
        public void Append_KeepsLeadingChar_ForEveryCharThatIsNotWhiteSpace()
        {
            var notWhiteSpaces = Enumerable.Range(0, 0x10000)
                .Select(code => (char)code)
                .Where(c => !char.IsWhiteSpace(c) && c != ZeroWidthSpace && c != ZeroWidthNoBreakSpace)
                .ToList();
            Assert.That(notWhiteSpaces.Count, Is.GreaterThan(60000), "前提: 空白文字でない文字を集められている");
            Assert.That(notWhiteSpaces, Is.SupersetOf(new[] { '*', '#', '-', '・', '「', '0', 'a', 'あ', ZeroWidthNonJoiner, WordJoiner }), "前提: 代表の空白文字でない文字が集まっている");

            var failures = new List<string>();
            foreach (var c in notWhiteSpaces)
            {
                var text = c + "本文";
                var writer = NewWriter(out var view);

                writer.Append(Connection, Turn, text);

                var writes = view.Writes();
                if (writes.Count != 1 || writes[0].Kind != CallKind.Add || writes[0].Text != text)
                {
                    failures.Add(Code(c) + ": " + view.Describe());
                }
            }

            Assert.That(failures.Take(20), Is.Empty, "空白文字でない先頭の文字を変えた（" + failures.Count + " / " + notWhiteSpaces.Count + " 文字。最初の 20 件）");
        }

        // ---- 空白だけの text のあとに本文が届く ----

        /// <summary>改行だけの text のあとに本文が続く分割受信（"\n" → "\n" → "こんにちは"）では、改行だけの間は空文字列を書き、本文が来た時点で "こんにちは" を書く。</summary>
        [Test]
        public void Append_WritesEmptyThenBody_WhenLineBreakOnlyTextsPrecedeBody()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, "\n");
            writer.Append(Connection, Turn, "\n");
            writer.Append(Connection, Turn, "こんにちは");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertAdd(writes[0], string.Empty, "1 つ目の改行");
            AssertSet(writes[1], writes[0].Bubble, string.Empty, "2 つ目の改行");
            AssertSet(writes[2], writes[0].Bubble, "こんにちは", "本文");
        }

        /// <summary>空白だけの text が何回続いても、その間は同じ吹き出しに空文字列を書き、本文が来た時点で本文から書き、続きはそこに書き足す。</summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(7)]
        [TestCase(40)]
        public void Append_WritesEmptyWhileOnlyWhiteSpaceArrived_ForAnyNumberOfWhiteSpaceTexts(int count)
        {
            var pieces = new[] { "\n", "\r\n", " ", "\t", Ideo, "\r", Nbsp, " " + Ideo + "\n" };
            var writer = NewWriter(out var view);

            for (var i = 0; i < count; i++)
            {
                writer.Append(Connection, Turn, pieces[i % pieces.Length]);
            }

            writer.Append(Connection, Turn, "本文。");
            writer.Append(Connection, Turn, "続き。");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(count + 2), view.Describe());
            AssertAdd(writes[0], string.Empty, "1 つ目の空白だけの text");
            var bubble = writes[0].Bubble;
            for (var i = 1; i < count; i++)
            {
                AssertSet(writes[i], bubble, string.Empty, (i + 1) + " つ目の空白だけの text");
            }

            AssertSet(writes[count], bubble, "本文。", "空白のあとの本文");
            AssertSet(writes[count + 1], bubble, "本文。続き。", "本文の続き");
        }

        /// <summary>先頭の空白が複数の text にまたがって届き、本文の前に空白が付いた text が来ても、本文の 1 文字目から書く。</summary>
        [Test]
        public void Append_RemovesLeadingWhiteSpaceSplitAcrossTexts()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, "\r");
            writer.Append(Connection, Turn, "\n ");
            writer.Append(Connection, Turn, Ideo + "本文");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertAdd(writes[0], string.Empty, "\\r だけの text");
            AssertSet(writes[1], writes[0].Bubble, string.Empty, "\\n と空白だけの text");
            AssertSet(writes[2], writes[0].Bubble, "本文", "全角空白のあとの本文");
        }

        // ---- 先頭のほかの改行・空白は残す ----

        private static IEnumerable<TestCaseData> TextsWithInnerAndTrailingWhiteSpace()
        {
            yield return new TestCaseData("\n一行目\n\n三行目\n", "一行目\n\n三行目\n").SetName("Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar_WhenBlankLineIsInTheMiddle");
            yield return new TestCaseData("\r\n一行目\r\n\r\n三行目\r\n", "一行目\r\n\r\n三行目\r\n").SetName("Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar_WhenLineBreaksAreCrLf");
            yield return new TestCaseData("\n本文\n\n", "本文\n\n").SetName("Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar_WhenTextEndsWithLineBreaks");
            yield return new TestCaseData(" " + Ideo + "本文  " + Ideo, "本文  " + Ideo).SetName("Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar_WhenTextEndsWithSpaces");
            yield return new TestCaseData("\t本 文\t", "本 文\t").SetName("Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar_WhenSpaceAndTabFollowBody");
            yield return new TestCaseData("一行目\n\n三行目\n", "一行目\n\n三行目\n").SetName("Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar_WhenTextDoesNotStartWithWhiteSpace");
        }

        /// <summary>先頭のほかの改行・空白（途中の空行、末尾の改行や空白）はそのまま残す（"\n一行目\n\n三行目\n" → "一行目\n\n三行目\n"）。</summary>
        [TestCaseSource(nameof(TextsWithInnerAndTrailingWhiteSpace))]
        public void Append_KeepsLineBreaksAndSpacesAfterFirstNonWhiteSpaceChar(string text, string expected)
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, text);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(1), view.Describe());
            AssertAdd(writes[0], expected, "最初の text " + Escape(text));
        }

        /// <summary>本文のあとに届いた空白だけの text は、末尾の改行・空白として書き足す。</summary>
        [Test]
        public void Append_KeepsWhiteSpaceOnlyTexts_AfterBody()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, "\n本文");
            writer.Append(Connection, Turn, "\n");
            writer.Append(Connection, Turn, "\r\n");
            writer.Append(Connection, Turn, " " + Ideo);

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(4), view.Describe());
            AssertAdd(writes[0], "本文", "本文");
            AssertSet(writes[1], writes[0].Bubble, "本文\n", "本文のあとの \\n");
            AssertSet(writes[2], writes[0].Bubble, "本文\n\r\n", "本文のあとの \\r\\n");
            AssertSet(writes[3], writes[0].Bubble, "本文\n\r\n " + Ideo, "本文のあとの空白");
        }

        // ---- 考え中の点の吹き出し ----

        private static IEnumerable<TestCaseData> TextsWrittenOnThinkingBubble()
        {
            yield return new TestCaseData("\nこんにちは", "こんにちは").SetName("Append_SetsTextWithoutLeadingWhiteSpace_OnThinkingBubble_WhenTextStartsWithLineFeed");
            yield return new TestCaseData("\r\n\n本文", "本文").SetName("Append_SetsTextWithoutLeadingWhiteSpace_OnThinkingBubble_WhenTextStartsWithCrLfAndLineFeed");
            yield return new TestCaseData(" \t" + Ideo + "本文", "本文").SetName("Append_SetsTextWithoutLeadingWhiteSpace_OnThinkingBubble_WhenTextStartsWithSpaces");
            yield return new TestCaseData("\n一行目\n\n三行目\n", "一行目\n\n三行目\n").SetName("Append_SetsTextWithoutLeadingWhiteSpace_OnThinkingBubble_WhenTextHasBlankLineInTheMiddle");
        }

        /// <summary>考え中の点の吹き出しに書き込むときも、先頭の空白を除いた文字列を Set する。</summary>
        [TestCaseSource(nameof(TextsWrittenOnThinkingBubble))]
        public void Append_SetsTextWithoutLeadingWhiteSpace_OnThinkingBubble(string text, string expected)
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, text);
            writer.Append(Connection, Turn, "続き");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], thinking, expected, "考え中の吹き出しへの最初の text " + Escape(text));
            AssertSet(writes[1], thinking, expected + "続き", "その続き");
        }

        /// <summary>考え中の点の吹き出しに改行だけの text が続いて届くと、その間は空文字列を Set し、本文が来た時点で本文を Set する。</summary>
        [Test]
        public void Append_SetsEmptyThenBody_OnThinkingBubble_WhenLineBreakOnlyTextsPrecedeBody()
        {
            var writer = NewWriter(out var view);
            var thinking = StartThinking(writer, view);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "\n");
            writer.Append(Connection, Turn, "\n");
            writer.Append(Connection, Turn, "こんにちは");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertSet(writes[0], thinking, string.Empty, "1 つ目の改行");
            AssertSet(writes[1], thinking, string.Empty, "2 つ目の改行");
            AssertSet(writes[2], thinking, "こんにちは", "本文");
        }

        /// <summary>前の返事の途中で考え中になり、考え中の吹き出しに書き始めた text が改行で始まるときは、その先頭の改行を除く（その吹き出しの返事はその text から始まる）。</summary>
        [Test]
        public void Append_RemovesLeadingLineBreak_WhenThinkingBubbleStartsInTheMiddleOfAReply()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前の返事の前半。");
            var thinking = StartThinking(writer, view);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "\n前の返事の後半。");
            writer.Append(Connection, Turn, "\n最後。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], thinking, "前の返事の後半。", "考え中になったあとの最初の text");
            AssertSet(writes[1], thinking, "前の返事の後半。\n最後。", "その続き");
        }

        // ---- 同じ返事の 2 つ目以降の text ----

        /// <summary>同じ返事の 2 つ目以降の text の先頭にある改行は、前の text との間の改行として残す（"一行目" → "\n二行目" → "一行目\n二行目"）。</summary>
        [Test]
        public void Append_KeepsLeadingLineBreakOfLaterText_InSameReply()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, "一行目");
            writer.Append(Connection, Turn, "\n二行目");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], "一行目", "1 つ目の text");
            AssertSet(writes[1], writes[0].Bubble, "一行目\n二行目", "改行で始まる 2 つ目の text");
        }

        /// <summary>最初の text の先頭の改行を除いたあとも、2 つ目以降の text の先頭の改行は残す。</summary>
        [Test]
        public void Append_KeepsLeadingLineBreakOfLaterText_AfterRemovingLeadingLineBreakOfFirstText()
        {
            var writer = NewWriter(out var view);

            writer.Append(Connection, Turn, "\n一行目");
            writer.Append(Connection, Turn, "\n二行目");
            writer.Append(Connection, Turn, "\r\n\r\n四行目");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertAdd(writes[0], "一行目", "1 つ目の text");
            AssertSet(writes[1], writes[0].Bubble, "一行目\n二行目", "2 つ目の text");
            AssertSet(writes[2], writes[0].Bubble, "一行目\n二行目\r\n\r\n四行目", "3 つ目の text");
        }

        /// <summary>char.IsWhiteSpace が真になる文字はどれも、同じ返事の 2 つ目以降の text の先頭にあれば残す。</summary>
        [Test]
        public void Append_KeepsLeadingWhiteSpaceOfLaterText_ForEveryCharThatIsWhiteSpace()
        {
            var whiteSpaces = WhiteSpaceChars();
            Assert.That(whiteSpaces.Count, Is.GreaterThanOrEqualTo(20), "前提: 空白文字を集められている");

            var failures = new List<string>();
            foreach (var whiteSpace in whiteSpaces)
            {
                var later = new string(whiteSpace, 2) + "続き";
                var writer = NewWriter(out var view);

                writer.Append(Connection, Turn, "本文");
                writer.Append(Connection, Turn, later);

                var writes = view.Writes();
                if (writes.Count != 2 || writes[1].Kind != CallKind.Set || writes[1].Text != "本文" + later)
                {
                    failures.Add(Code(whiteSpace) + ": " + view.Describe());
                }
            }

            Assert.That(failures, Is.Empty, "2 つ目の text の先頭の空白文字を残さなかった（" + failures.Count + " / " + whiteSpaces.Count + " 文字）");
        }

        /// <summary>別の返事（turn か connection が違う）の最初の text では、その返事の先頭の空白を除く。</summary>
        [TestCase(1L, 2L)]
        [TestCase(2L, 1L)]
        public void Append_RemovesLeadingWhiteSpace_AtStartOfEachReply(long connection, long turn)
        {
            var writer = NewWriter(out var view);

            writer.Append(1, 1, "\n一つ目。");
            writer.Append(connection, turn, "\n二つ目。");
            writer.Append(connection, turn, "\n続き。");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertAdd(writes[0], "一つ目。", "一つ目の返事");
            AssertAdd(writes[1], "二つ目。", "二つ目の返事の最初の text");
            AssertSet(writes[2], writes[1].Bubble, "二つ目。\n続き。", "二つ目の返事の続き");
        }

        /// <summary>吹き出しが古い順の整理で消えて同じ返事の text から始め直すときは、その text の先頭の空白を除く（新しい吹き出しの返事はその text から始まる）。</summary>
        [Test]
        public void Append_RemovesLeadingWhiteSpace_WhenItStartsOverAfterBubbleWasTrimmed()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "前半。");
            view.Hide(view.Bubbles[0]);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "\n後半。");
            writer.Append(Connection, Turn, "\n最後。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], "後半。", "整理で消えたあとの最初の text");
            AssertSet(writes[1], writes[0].Bubble, "後半。\n最後。", "新しい吹き出しの続き");
        }

        /// <summary>Add が吹き出しを作れず（null）同じ返事の text から作り直すときも、その text の先頭の空白を除く。</summary>
        [Test]
        public void Append_RemovesLeadingWhiteSpace_WhenItStartsOverAfterAddReturnedNull()
        {
            var writer = NewWriter(out var view);
            view.ReturnNullFromNextAdd();

            writer.Append(Connection, Turn, "\n前半。");
            writer.Append(Connection, Turn, "\n後半。");
            writer.Append(Connection, Turn, "\n最後。");

            var writes = view.Writes();
            Assert.That(writes.Count, Is.EqualTo(3), view.Describe());
            AssertAdd(writes[0], "前半。", "null を返された text");
            AssertAdd(writes[1], "後半。", "作り直した吹き出しの最初の text");
            AssertSet(writes[2], writes[1].Bubble, "後半。\n最後。", "作り直した吹き出しの続き");
        }

        // ---- タグの吹き出し ----

        /// <summary>タグの吹き出し（本文は空）にあとから届いた本文が改行で始まるときも、先頭の改行を除いて書き、2 つ目以降の text の改行は残す。</summary>
        [Test]
        public void Append_RemovesLeadingWhiteSpace_WhenTextArrivesIntoTagsBubble()
        {
            var writer = NewWriter(out var view);
            writer.SetTags(Connection, Turn, Tags);
            var bubble = view.Bubbles[0];
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "\n本文。");
            writer.Append(Connection, Turn, "\n続き。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertSet(writes[0], bubble, "本文。", "タグのあとの最初の text");
            AssertSet(writes[1], bubble, "本文。\n続き。", "その続き");
        }

        /// <summary>タグを付けた吹き出しが整理で消えたあとに改行で始まる text が届くと、新しい吹き出しに先頭の改行を除いて書き、タグも付ける。</summary>
        [Test]
        public void Append_RemovesLeadingWhiteSpace_WhenTaggedBubbleWasTrimmed()
        {
            var writer = NewWriter(out var view);
            writer.Append(Connection, Turn, "\n前半。");
            writer.SetTags(Connection, Turn, Tags);
            view.Hide(view.Bubbles[0]);
            var before = view.Calls.Count;

            writer.Append(Connection, Turn, "\n後半。");

            var writes = view.WritesSince(before);
            Assert.That(writes.Count, Is.EqualTo(2), view.Describe());
            AssertAdd(writes[0], "後半。", "整理で消えたあとの text");
            Assert.That(writes[1].Kind, Is.EqualTo(CallKind.SetTags), view.Describe());
            Assert.That(writes[1].Bubble, Is.SameAs(writes[0].Bubble), view.Describe());
        }

        // ---- 不変条件 ----

        /// <summary>
        /// 空白だけの text・空白で始まる text・途中や末尾に空白のある text がどう分かれて届いても（考え中の吹き出しから始まっても）、
        /// text を受け取るたびに吹き出しに書く文字列は「それまでに受け取った text をつないだものから、先頭に続く空白文字を除いたもの」になる。
        /// </summary>
        [Test]
        public void Append_AlwaysWritesReplyTextWithoutLeadingWhiteSpace_ForAnySplit()
        {
            var whiteSpaces = WhiteSpaceChars();
            Assert.That(whiteSpaces.Count, Is.GreaterThanOrEqualTo(20), "前提: 空白文字を集められている");
            var random = new Random(20261216);
            var bodies = new[] { "本", "文。", "**太字**", "- 項目", "a", "・" };

            for (var round = 0; round < 500; round++)
            {
                var writer = NewWriter(out var view);
                var startsThinking = round % 2 == 1;
                if (startsThinking)
                {
                    writer.SetThinking(true);
                }

                var raw = new StringBuilder();
                var texts = new List<string>();
                var count = 1 + random.Next(8);
                for (var i = 0; i < count; i++)
                {
                    var text = new StringBuilder();
                    var kind = random.Next(3);
                    if (kind != 2)
                    {
                        // 空白だけ（kind 0）か、空白で始まる本文（kind 1）
                        var spaces = 1 + random.Next(3);
                        for (var s = 0; s < spaces; s++)
                        {
                            text.Append(whiteSpaces[random.Next(whiteSpaces.Count)]);
                        }
                    }

                    if (kind != 0)
                    {
                        text.Append(bodies[random.Next(bodies.Length)]);
                        if (random.Next(2) == 0)
                        {
                            text.Append(whiteSpaces[random.Next(whiteSpaces.Count)]);
                        }
                    }

                    texts.Add(text.ToString());
                    raw.Append(text.ToString());
                    writer.Tick(0.5f);
                    var callsBefore = view.Calls.Count;

                    writer.Append(Connection, Turn, text.ToString());

                    var order = string.Join(" → ", texts.Select(Escape));
                    var writes = view.WritesSince(callsBefore);
                    Assert.That(writes.Count(call => call.Kind == CallKind.Add || call.Kind == CallKind.Set), Is.EqualTo(1), order + ": " + view.Describe());
                    Assert.That(view.Bubbles.Count, Is.EqualTo(1), "吹き出しが増えた: " + order + ": " + view.Describe());
                    var expected = WithoutLeadingWhiteSpace(raw.ToString());
                    Assert.That(view.Shown(view.Bubbles[0]), Is.EqualTo(expected), order + ": 期待 " + Escape(expected) + ": " + view.Describe());
                }
            }
        }

        // ---- ここから下は偽の view と補助 ----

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
            public Call(CallKind kind, FakeBubble bubble, string text)
            {
                Kind = kind;
                Bubble = bubble;
                Text = text;
            }

            public CallKind Kind { get; }

            /// <summary>Add では作って返した吹き出し（null を返したなら null）、ほかでは渡された吹き出し。</summary>
            public FakeBubble Bubble { get; }

            /// <summary>Add と Set に渡された文字列。ほかでは null。</summary>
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

            public void SetTags(FakeBubble bubble, IReadOnlyList<ToolTag> tags)
            {
                Calls.Add(new Call(CallKind.SetTags, bubble, null));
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

            /// <summary>IsShown のほかの呼び出しを順に返す。</summary>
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

            public string Describe()
            {
                return Calls.Count == 0 ? "（呼び出しなし）" : string.Join(" ", Calls.Where(call => call.Kind != CallKind.IsShown));
            }
        }

        /// <summary>char.IsWhiteSpace が真になる BMP の文字をすべて返す。</summary>
        private static List<char> WhiteSpaceChars()
        {
            return Enumerable.Range(0, 0x10000).Select(code => (char)code).Where(char.IsWhiteSpace).ToList();
        }

        /// <summary>仕様の定義どおり、先頭に続く char.IsWhiteSpace が真の文字を除いた文字列。</summary>
        private static string WithoutLeadingWhiteSpace(string raw)
        {
            var start = 0;
            while (start < raw.Length && char.IsWhiteSpace(raw[start]))
            {
                start++;
            }

            return raw.Substring(start);
        }

        private static string Code(char c)
        {
            return "U+" + ((int)c).ToString("X4");
        }

        /// <summary>メッセージ用。改行・タブは \n などで、そのほかの見分けにくい空白文字・制御文字は U+XXXX で表す。</summary>
        private static string Escape(string text)
        {
            if (text == null)
            {
                return "null";
            }

            var builder = new StringBuilder("\"");
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if ((char.IsWhiteSpace(c) && c != ' ') || char.IsControl(c))
                        {
                            builder.Append('[').Append(Code(c)).Append(']');
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            return builder.Append('"').ToString();
        }

        private static ReplyBubbleWriter<FakeBubble> NewWriter(out FakeView view)
        {
            view = new FakeView();
            return new ReplyBubbleWriter<FakeBubble>(view);
        }

        /// <summary>考え中にして、足された点の吹き出しを返す。</summary>
        private static FakeBubble StartThinking(ReplyBubbleWriter<FakeBubble> writer, FakeView view)
        {
            var before = view.Bubbles.Count;
            writer.SetThinking(true);
            Assert.That(view.Bubbles.Count, Is.EqualTo(before + 1), "前提: 考え中の吹き出しが 1 つ足された: " + view.Describe());
            return view.Bubbles.Last();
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
    }
}
