using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// タグの並べ方（TagFlow.Layout）。幅の列・最大幅・行の高さ・横の間隔・行間から、各タグの位置（X は左端から、Y は上端からの距離）と全体の高さを返す。
    /// タグは左から順に横の間隔を空けて並び、次のタグが最大幅を越えるときは次の行の左端（X = 0）へ送られる。順番は変わらない。
    /// 行 k（0 から）の Y は k ×（行の高さ + 行間）。どのタグも横の範囲 0〜最大幅に収まり、1 つで最大幅を越えるタグは単独の行の左端に置かれる。
    /// 全体の高さは「行数 × 行の高さ + 行間 ×（行数 − 1）」で、タグが 0 個なら 0。
    /// 幅・最大幅が負・NaN・無限大のときは 0 として扱い、例外を出さない。
    /// </summary>
    public class TagFlowTests
    {
        private const float RowHeight = 18f;
        private const float GapX = 5f;
        private const float GapY = 3f;
        private const float Tolerance = 1e-3f;

        private static TagFlowResult Layout(float[] widths, float maxWidth, float rowHeight = RowHeight, float gapX = GapX, float gapY = GapY)
        {
            var result = TagFlow.Layout(widths, maxWidth, rowHeight, gapX, gapY);
            Assert.That(result, Is.Not.Null, "Layout が null を返した");
            Assert.That(result.Positions, Is.Not.Null, "Positions が null");
            Assert.That(result.Positions.Count, Is.EqualTo(widths.Length), "位置の数が幅の数と違う: " + Describe(result));
            return result;
        }

        private static string Describe(TagFlowResult result)
        {
            if (ReferenceEquals(result, null) || ReferenceEquals(result.Positions, null))
            {
                return "null";
            }

            return "[" + string.Join(", ", result.Positions.Select(p => "(" + Number(p.X) + ", " + Number(p.Y) + ")")) + "] 高さ " + Number(result.Height);
        }

        private static string Number(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static void ExpectPositions(TagFlowResult result, float[,] expected, float height, string context)
        {
            var message = context + ": " + Describe(result);
            Assert.That(result.Positions.Count, Is.EqualTo(expected.GetLength(0)), message + "（個数）");
            for (var i = 0; i < expected.GetLength(0); i++)
            {
                Assert.That(result.Positions[i].X, Is.EqualTo(expected[i, 0]).Within(Tolerance), message + "（" + i + " 番目の X）");
                Assert.That(result.Positions[i].Y, Is.EqualTo(expected[i, 1]).Within(Tolerance), message + "（" + i + " 番目の Y）");
            }

            Assert.That(result.Height, Is.EqualTo(height).Within(Tolerance), message + "（高さ）");
        }

        // ---- 左から順に並べる ----

        /// <summary>タグが 0 個なら、位置は 0 件で、全体の高さは 0 になる。</summary>
        [Test]
        public void Layout_ReturnsNoPositionsAndZeroHeight_WhenThereAreNoTags()
        {
            var result = Layout(new float[0], 100f);

            Assert.That(result.Positions, Is.Empty, Describe(result));
            Assert.That(result.Height, Is.EqualTo(0f), Describe(result));
        }

        /// <summary>タグが 1 個なら、左上（0, 0）に置かれ、全体の高さは行の高さになる。</summary>
        [Test]
        public void Layout_PutsSingleTagAtTopLeft_WithOneRowHeight()
        {
            ExpectPositions(Layout(new[] { 42.5f }, 100f), new float[,] { { 0f, 0f } }, RowHeight, "1 個");
        }

        /// <summary>収まる間は、タグは左から順に横の間隔を空けて同じ行に並ぶ。</summary>
        [Test]
        public void Layout_PlacesTagsLeftToRightWithGap_WhileTheyFit()
        {
            var result = Layout(new[] { 30.5f, 20.25f, 10f }, 200f);

            ExpectPositions(result, new float[,] { { 0f, 0f }, { 35.5f, 0f }, { 60.75f, 0f } }, RowHeight, "1 行");
        }

        /// <summary>次のタグが最大幅を越えるときは、次の行の左端へ送られ、行 k の Y は k ×（行の高さ + 行間）になる。</summary>
        [Test]
        public void Layout_WrapsToLeftOfNextRow_WhenNextTagWouldExceedMaxWidth()
        {
            // 1 行目: 0〜60、65〜115。40 は 120 + 40 > 120 で 2 行目へ。70 は 45 + 70 = 115 で 2 行目に収まる
            var result = Layout(new[] { 60f, 50f, 40f, 70f }, 120f);

            ExpectPositions(result, new float[,] { { 0f, 0f }, { 65f, 0f }, { 0f, 21f }, { 45f, 21f } }, 2 * RowHeight + GapY, "2 行");
        }

        /// <summary>右端がちょうど最大幅と等しいタグは同じ行に収まり、わずかに越えるときは次の行へ送られる。</summary>
        [Test]
        public void Layout_KeepsTagOnRow_WhenItEndsExactlyAtMaxWidth_AndWrapsWhenSlightlyOver()
        {
            ExpectPositions(Layout(new[] { 30f, 40f }, 75f), new float[,] { { 0f, 0f }, { 35f, 0f } }, RowHeight, "ちょうど 75");
            ExpectPositions(Layout(new[] { 30f, 40f }, 74.5f), new float[,] { { 0f, 0f }, { 0f, 21f } }, 2 * RowHeight + GapY, "0.5 越える");
            ExpectPositions(Layout(new[] { 75f }, 75f), new float[,] { { 0f, 0f } }, RowHeight, "1 つでちょうど最大幅");
        }

        // ---- 最大幅を越えるタグ ----

        /// <summary>1 つで最大幅を越えるタグは、単独の行の左端に置かれ、前後のタグはそれぞれ別の行になる。</summary>
        [Test]
        public void Layout_PutsTagWiderThanMaxWidthAloneAtLeftOfItsRow()
        {
            ExpectPositions(Layout(new[] { 150f }, 100f), new float[,] { { 0f, 0f } }, RowHeight, "それだけ");
            ExpectPositions(
                Layout(new[] { 20f, 150f, 20f, 30f }, 100f),
                new float[,] { { 0f, 0f }, { 0f, 21f }, { 0f, 42f }, { 25f, 42f } },
                3 * RowHeight + 2 * GapY,
                "前後にタグ");
            ExpectPositions(
                Layout(new[] { 150f, 130f }, 100f),
                new float[,] { { 0f, 0f }, { 0f, 21f } },
                2 * RowHeight + GapY,
                "2 つ続けて");
        }

        // ---- どんな幅の列でも成り立つこと ----

        /// <summary>
        /// どんな幅の列でも、タグは読む順（上の行から、同じ行では左から）に並び、行の先頭は X = 0、同じ行の次のタグは前のタグの右端 + 横の間隔に置かれ、
        /// 行を変えるのは次のタグが最大幅を越えるときだけである。最大幅以下のタグは横の範囲 0〜最大幅に収まる。
        /// </summary>
        [Test]
        public void Layout_KeepsOrderAndFitsWithinMaxWidth_ForAnyWidths()
        {
            var random = new Random(20261211);
            for (var round = 0; round < 500; round++)
            {
                var maxWidth = 40f + random.Next(400) + 0.25f * random.Next(4);
                var widths = Enumerable.Range(0, random.Next(1, 40))
                    .Select(_ => random.Next(10) == 0 ? maxWidth + random.Next(1, 100) : random.Next(10) == 0 ? 0f : 1f + random.Next((int)maxWidth) + 0.5f * random.Next(2))
                    .ToArray();
                var result = Layout(widths, maxWidth);
                var context = "最大幅 " + Number(maxWidth) + "・幅 [" + string.Join(", ", widths.Select(Number)) + "]: " + Describe(result);

                for (var i = 0; i < widths.Length; i++)
                {
                    var p = result.Positions[i];
                    Assert.That(float.IsNaN(p.X) || float.IsInfinity(p.X) || float.IsNaN(p.Y) || float.IsInfinity(p.Y), Is.False, context + "（" + i + " 番目が有限でない）");
                    Assert.That(p.X, Is.GreaterThanOrEqualTo(-Tolerance), context + "（" + i + " 番目が左にはみ出す）");
                    if (widths[i] <= maxWidth)
                    {
                        Assert.That(p.X + widths[i], Is.LessThanOrEqualTo(maxWidth + Tolerance), context + "（" + i + " 番目が右にはみ出す）");
                    }
                    else
                    {
                        Assert.That(p.X, Is.EqualTo(0f).Within(Tolerance), context + "（最大幅を越える " + i + " 番目が左端にない）");
                    }

                    if (i == 0)
                    {
                        Assert.That(p.X, Is.EqualTo(0f).Within(Tolerance), context + "（最初のタグが左端にない）");
                        Assert.That(p.Y, Is.EqualTo(0f).Within(Tolerance), context + "（最初のタグが上端にない）");
                        continue;
                    }

                    var previous = result.Positions[i - 1];
                    var nextOnRow = previous.X + widths[i - 1] + GapX;
                    var fits = nextOnRow + widths[i] <= maxWidth;
                    if (Math.Abs(p.Y - previous.Y) <= Tolerance)
                    {
                        Assert.That(p.X, Is.EqualTo(nextOnRow).Within(Tolerance), context + "（同じ行の " + i + " 番目が前のタグの右端 + 間隔にない）");
                        Assert.That(widths[i] > maxWidth || widths[i - 1] > maxWidth, Is.False, context + "（最大幅を越えるタグが単独の行にない: " + i + " 番目）");
                    }
                    else
                    {
                        Assert.That(p.Y, Is.EqualTo(previous.Y + RowHeight + GapY).Within(Tolerance), context + "（" + i + " 番目が前の行のすぐ下の行にない）");
                        Assert.That(p.X, Is.EqualTo(0f).Within(Tolerance), context + "（行の先頭の " + i + " 番目が左端にない）");
                        Assert.That(fits && widths[i] <= maxWidth && widths[i - 1] <= maxWidth, Is.False, context + "（収まる " + i + " 番目を次の行へ送った）");
                    }
                }
            }
        }

        /// <summary>どんな幅の列でも、全体の高さは「行数 × 行の高さ + 行間 ×（行数 − 1）」になる。</summary>
        [Test]
        public void Layout_HeightIsRowsTimesRowHeightPlusGaps_ForAnyWidths()
        {
            var random = new Random(1211);
            for (var round = 0; round < 300; round++)
            {
                var maxWidth = 50f + random.Next(300);
                var widths = Enumerable.Range(0, random.Next(0, 30)).Select(_ => (float)random.Next(1, 120)).ToArray();
                var rowHeight = 10f + random.Next(20) + 0.5f;
                var gapY = random.Next(6) + 0.25f;
                var result = Layout(widths, maxWidth, rowHeight, GapX, gapY);

                var rows = result.Positions.Select(p => (float)Math.Round(p.Y, 2)).Distinct().Count();
                var expected = rows == 0 ? 0f : rows * rowHeight + gapY * (rows - 1);
                Assert.That(result.Height, Is.EqualTo(expected).Within(Tolerance), "行数 " + rows + "・行の高さ " + Number(rowHeight) + "・行間 " + Number(gapY) + ": " + Describe(result));
            }
        }

        // ---- 幅 0 と、範囲外の数 ----

        /// <summary>幅 0 のタグがまざっても、例外を出さず、すべてのタグに位置が付き、最大幅に収まる。</summary>
        [Test]
        public void Layout_PlacesZeroWidthTags_WithinMaxWidth()
        {
            var widths = new[] { 0f, 30f, 0f, 0f, 60f, 0f };
            var result = Layout(widths, 100f);

            for (var i = 0; i < widths.Length; i++)
            {
                Assert.That(result.Positions[i].X, Is.InRange(0f - Tolerance, 100f - widths[i] + Tolerance), i + " 番目: " + Describe(result));
            }

            Assert.That(result.Height, Is.GreaterThanOrEqualTo(RowHeight - Tolerance), Describe(result));
        }

        /// <summary>幅が負・NaN・無限大のタグは、例外を出さず、幅 0 のタグと同じ位置・同じ全体の高さになる。</summary>
        [TestCase(-1f)]
        [TestCase(-1000f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Layout_TreatsInvalidWidthAsZero(float invalid)
        {
            foreach (var index in new[] { 0, 2, 4 })
            {
                var widths = new[] { 40f, 50f, 30f, 70f, 20f };
                var zero = (float[])widths.Clone();
                zero[index] = 0f;
                var broken = (float[])widths.Clone();
                broken[index] = invalid;

                var expected = Layout(zero, 120f);
                var actual = Layout(broken, 120f);

                ExpectSame(actual, expected, Number(invalid) + " を " + index + " 番目に置いたとき");
            }
        }

        /// <summary>最大幅が負・NaN・無限大なら、例外を出さず、最大幅 0 と同じ位置・同じ全体の高さになる。</summary>
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Layout_TreatsInvalidMaxWidthAsZero(float invalid)
        {
            var widths = new[] { 40f, 0f, 30f };

            var expected = Layout(widths, 0f);
            var actual = Layout(widths, invalid);

            ExpectSame(actual, expected, "最大幅 " + Number(invalid));
            Assert.That(float.IsNaN(actual.Height) || float.IsInfinity(actual.Height), Is.False, "高さが有限でない: " + Describe(actual));
        }

        private static void ExpectSame(TagFlowResult actual, TagFlowResult expected, string context)
        {
            var message = context + ": 実際 " + Describe(actual) + "・期待 " + Describe(expected);
            Assert.That(actual.Positions.Count, Is.EqualTo(expected.Positions.Count), message);
            for (var i = 0; i < expected.Positions.Count; i++)
            {
                Assert.That(actual.Positions[i].X, Is.EqualTo(expected.Positions[i].X).Within(Tolerance), message + "（" + i + " 番目の X）");
                Assert.That(actual.Positions[i].Y, Is.EqualTo(expected.Positions[i].Y).Within(Tolerance), message + "（" + i + " 番目の Y）");
            }

            Assert.That(actual.Height, Is.EqualTo(expected.Height).Within(Tolerance), message + "（高さ）");
        }
    }
}
