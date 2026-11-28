using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 指す腕のクリップの（時刻, 角度）の表と、角度から時刻への表引き。
    /// 表は、時刻も角度も前より大きい、有限の値の、2 点以上の列からだけ作れる。
    /// 角度が範囲の内側ならはさむ 2 点の間を直線でつなぎ、範囲の外・NaN・±∞ なら範囲の端の時刻を返す。
    /// どの角度でも、返す時刻は表の最初の時刻以上・最後の時刻以下で、有限である（表示する姿勢は、測ったクリップの中の姿勢だけ）。
    /// 角度を表の範囲に直すとき（Nearest）は、360° だけ違う角度を同じ向きとみなす。範囲の中の向きはその角度に、
    /// 範囲の外の向きは円周の上で近い方の端に直す（ちょうど真ん中は上の端）。有限でない角度は下の端。
    /// 向きが同じ角度には同じ値を返し、返す値は必ず範囲の中にある。
    /// </summary>
    public class PointAngleTableTests
    {
        private const double Tolerance = 1e-9;

        // Runtime がクリップを取り出す間隔と、表の大きさの上限（60 秒分）
        private const double SampleInterval = 1.0 / 30.0;
        private const int MaxPoints = 1800;

        // 間隔のそろわない表: (0, 20) (0.5, 40) (1.5, 100) (3, 160)
        private static readonly double[] UnevenTimes = { 0.0, 0.5, 1.5, 3.0 };
        private static readonly double[] UnevenAngles = { 20.0, 40.0, 100.0, 160.0 };

        private static PointAngleTable Create(IReadOnlyList<double> times, IReadOnlyList<double> angles)
        {
            PointAngleTable table;
            var created = PointAngleTable.TryCreate(times, angles, out table);
            Assert.That(created, Is.True, "表を作れない: " + Show(times) + " / " + Show(angles));
            Assert.That(table, Is.Not.Null, "true なのに表が null");
            return table;
        }

        private static string Show(IReadOnlyList<double> values)
        {
            if (values == null)
            {
                return "null";
            }

            var shown = values.Take(8).Select(v => v.ToString("R"));
            return "[" + string.Join(", ", shown) + (values.Count > 8 ? ", ...(" + values.Count + ")" : string.Empty) + "]";
        }

        /// <summary>腕を振る速さがそろわないクリップの表（角度の増え方が時刻に比例しない）。</summary>
        private static void BuildLargeTable(int count, out double[] times, out double[] angles)
        {
            times = new double[count];
            angles = new double[count];
            for (var i = 0; i < count; i++)
            {
                var x = (double)i / (count - 1);
                times[i] = i * SampleInterval;
                angles[i] = 26.6 + 143.7 * (0.3 * x + 0.7 * x * x);
            }
        }

        private static IEnumerable<object[]> UnusableColumns()
        {
            var nan = double.NaN;
            var inf = double.PositiveInfinity;
            yield return new object[] { "時刻が null", null, new[] { 10.0, 20.0 } };
            yield return new object[] { "角度が null", new[] { 0.0, 1.0 }, null };
            yield return new object[] { "両方 null", null, null };
            yield return new object[] { "両方 空", new double[0], new double[0] };
            yield return new object[] { "1 点だけ", new[] { 0.0 }, new[] { 30.0 } };
            yield return new object[] { "長さが違う（角度が多い）", new[] { 0.0, 1.0 }, new[] { 10.0, 20.0, 30.0 } };
            yield return new object[] { "長さが違う（時刻が多い）", new[] { 0.0, 1.0, 2.0 }, new[] { 10.0, 20.0 } };
            yield return new object[] { "時刻に NaN", new[] { 0.0, nan, 2.0 }, new[] { 10.0, 20.0, 30.0 } };
            yield return new object[] { "角度に NaN", new[] { 0.0, 1.0, 2.0 }, new[] { 10.0, nan, 30.0 } };
            yield return new object[] { "最後の時刻が +∞", new[] { 0.0, 1.0, inf }, new[] { 10.0, 20.0, 30.0 } };
            yield return new object[] { "最初の時刻が −∞", new[] { -inf, 1.0, 2.0 }, new[] { 10.0, 20.0, 30.0 } };
            yield return new object[] { "最後の角度が +∞", new[] { 0.0, 1.0, 2.0 }, new[] { 10.0, 20.0, inf } };
            yield return new object[] { "最初の角度が −∞", new[] { 0.0, 1.0, 2.0 }, new[] { -inf, 20.0, 30.0 } };
            yield return new object[] { "最初の角度が NaN", new[] { 0.0, 1.0 }, new[] { nan, 20.0 } };
            yield return new object[] { "同じ時刻が続く", new[] { 0.0, 1.0, 1.0, 2.0 }, new[] { 10.0, 20.0, 25.0, 30.0 } };
            yield return new object[] { "同じ角度が続く", new[] { 0.0, 1.0, 2.0, 3.0 }, new[] { 10.0, 20.0, 20.0, 30.0 } };
            yield return new object[] { "2 点とも同じ角度", new[] { 0.0, 1.0 }, new[] { 90.0, 90.0 } };
            yield return new object[] { "時刻が途中で減る", new[] { 0.0, 2.0, 1.0, 3.0 }, new[] { 10.0, 20.0, 25.0, 30.0 } };
            yield return new object[] { "角度が途中で減る", new[] { 0.0, 1.0, 2.0, 3.0 }, new[] { 10.0, 30.0, 25.0, 40.0 } };
            yield return new object[] { "角度が最後だけ減る", new[] { 0.0, 1.0, 2.0, 3.0 }, new[] { 10.0, 20.0, 30.0, 29.999 } };
            yield return new object[] { "角度が減り続ける", new[] { 0.0, 1.0, 2.0 }, new[] { 170.0, 100.0, 30.0 } };
            yield return new object[] { "時刻が減り続ける", new[] { 2.0, 1.0, 0.0 }, new[] { 30.0, 100.0, 170.0 } };
        }

        // ---- 表を作る ----

        [Test]
        public void TryCreate_ReturnsTable_WhenTwoPointsIncreaseInBothTimeAndAngle()
        {
            var table = Create(new[] { 0.0, 7.0 }, new[] { 30.0, 170.0 });

            Assert.That(table.MinAngle, Is.EqualTo(30.0));
            Assert.That(table.MaxAngle, Is.EqualTo(170.0));
        }

        [Test]
        public void TryCreate_ReturnsTableWithFirstAndLastAngleAsRange_WhenColumnsIncrease()
        {
            var table = Create(UnevenTimes, UnevenAngles);

            Assert.That(table.MinAngle, Is.EqualTo(20.0));
            Assert.That(table.MaxAngle, Is.EqualTo(160.0));
        }

        [Test]
        public void TryCreate_ReturnsTable_WhenColumnsHaveMaximumSize()
        {
            double[] times, angles;
            BuildLargeTable(MaxPoints, out times, out angles);

            var table = Create(times, angles);

            Assert.That(table.MinAngle, Is.EqualTo(angles[0]));
            Assert.That(table.MaxAngle, Is.EqualTo(angles[MaxPoints - 1]));
        }

        [Test]
        public void TryCreate_ReturnsTable_WhenFirstTimeIsNotZero()
        {
            var table = Create(new[] { 1.5, 2.0, 4.0 }, new[] { 30.0, 60.0, 170.0 });

            Assert.That(table.TimeFor(30.0), Is.EqualTo(1.5).Within(Tolerance));
            Assert.That(table.TimeFor(10.0), Is.EqualTo(1.5).Within(Tolerance));
            Assert.That(table.TimeFor(200.0), Is.EqualTo(4.0).Within(Tolerance));
        }

        [TestCaseSource(nameof(UnusableColumns))]
        public void TryCreate_ReturnsFalseAndNoTable_WhenColumnsAreUnusable(string label, double[] times, double[] angles)
        {
            PointAngleTable table = null;
            var created = true;

            Assert.DoesNotThrow(() => created = PointAngleTable.TryCreate(times, angles, out table), label);

            Assert.That(created, Is.False, label);
            Assert.That(table, Is.Null, label);
        }

        [Test]
        public void TryCreate_ReturnsFalse_WhenOnlyTheLastPointOfMaximumSizeColumnsDecreases()
        {
            double[] times, angles;
            BuildLargeTable(MaxPoints, out times, out angles);
            angles[MaxPoints - 1] = angles[MaxPoints - 2];

            PointAngleTable table;
            Assert.That(PointAngleTable.TryCreate(times, angles, out table), Is.False, "最後の 2 点が同じ角度");
            Assert.That(table, Is.Null);
        }

        // ---- 角度 → 時刻（範囲の内側） ----

        [Test]
        public void TimeFor_ReturnsTimeOfThePoint_WhenAngleIsExactlyAPointsAngle()
        {
            var table = Create(UnevenTimes, UnevenAngles);

            for (var i = 0; i < UnevenAngles.Length; i++)
            {
                Assert.That(table.TimeFor(UnevenAngles[i]), Is.EqualTo(UnevenTimes[i]).Within(Tolerance), "点 " + i);
            }
        }

        [TestCase(25.0, 0.125)]
        [TestCase(30.0, 0.25)]
        [TestCase(70.0, 1.0)]
        [TestCase(41.0, 0.5 + 1.0 / 60.0)]
        [TestCase(130.0, 2.25)]
        [TestCase(159.0, 2.975)]
        public void TimeFor_JoinsTwoNeighbouringPointsWithAStraightLine_WhenAngleIsBetweenThem(double angle, double expected)
        {
            var table = Create(UnevenTimes, UnevenAngles);

            Assert.That(table.TimeFor(angle), Is.EqualTo(expected).Within(Tolerance));
        }

        [Test]
        public void TimeFor_ReturnsCorrectTimeAtEveryPointAndMidpoint_WhenTableHasMaximumSize()
        {
            double[] times, angles;
            BuildLargeTable(MaxPoints, out times, out angles);
            var table = Create(times, angles);
            var checkedCount = 0;

            for (var i = 0; i < MaxPoints; i++)
            {
                Assert.That(table.TimeFor(angles[i]), Is.EqualTo(times[i]).Within(Tolerance), "点 " + i);
                checkedCount++;
                if (i + 1 < MaxPoints)
                {
                    var middle = (angles[i] + angles[i + 1]) / 2.0;
                    Assert.That(table.TimeFor(middle), Is.EqualTo((times[i] + times[i + 1]) / 2.0).Within(Tolerance), "点 " + i + " と次の点の中ほど");
                    var quarter = angles[i] + (angles[i + 1] - angles[i]) / 4.0;
                    Assert.That(table.TimeFor(quarter), Is.EqualTo(times[i] + (times[i + 1] - times[i]) / 4.0).Within(Tolerance), "点 " + i + " から 1/4");
                    checkedCount += 2;
                }
            }

            Assert.That(checkedCount, Is.EqualTo(MaxPoints * 3 - 2));
            Assert.That(table.TimeFor(angles[0] - 1.0), Is.EqualTo(times[0]), "範囲の下");
            Assert.That(table.TimeFor(angles[MaxPoints - 1] + 1.0), Is.EqualTo(times[MaxPoints - 1]), "範囲の上");
        }

        [Test]
        public void TimeFor_StaysBetweenTheTwoPoints_WhenNeighbouringAnglesAreAlmostEqual()
        {
            var table = Create(new[] { 1.0, 2.0, 3.0 }, new[] { 10.0, 10.0 + 1e-12, 20.0 });

            var time = table.TimeFor(10.0 + 5e-13);

            Assert.That(time, Is.GreaterThanOrEqualTo(1.0).And.LessThanOrEqualTo(2.0));
        }

        [Test]
        public void TimeFor_ReturnsFiniteTimeWithinTheTwoPoints_WhenTheAngleGapIsTooWideForADouble()
        {
            // 角度の差 2e308 は double で +∞ になる（0.9e308 との差も +∞ で、割合が ∞/∞ になる）
            var table = Create(new[] { 0.0, 1.0 }, new[] { -1e308, 1e308 });

            var time = table.TimeFor(0.9e308);

            Assert.That(double.IsNaN(time) || double.IsInfinity(time), Is.False, "時刻 " + time.ToString("R"));
            Assert.That(time, Is.GreaterThanOrEqualTo(0.0).And.LessThanOrEqualTo(1.0), "時刻 " + time.ToString("R"));
        }

        [Test]
        public void TimeFor_DoesNotStepPastTheUpperNeighbour_WhenInterpolationRoundsAboveIt()
        {
            // 点 0 と点 1 の間の角度では、割合が丸めで 1 になり、-1 + (時刻の差) が丸めで点 1 の時刻より大きくなる。
            // 表の最後の時刻はずっと先にあるので、表の範囲に収めるだけではこの点を越えたことが見えない。
            var upperTime = 1.5 * Math.Pow(2.0, -53);
            var upperAngle = Math.Pow(2.0, -60);
            var table = Create(new[] { -1.0, upperTime, 1.0 }, new[] { -1.0, upperAngle, 1.0 });
            var probe = upperAngle - Math.Pow(2.0, -113);
            Assert.That(probe, Is.GreaterThan(-1.0).And.LessThan(upperAngle), "準備: 点 0 と点 1 の間の角度");

            var time = table.TimeFor(probe);

            Assert.That(time, Is.GreaterThanOrEqualTo(-1.0).And.LessThanOrEqualTo(upperTime), "時刻 " + time.ToString("R") + " / 点 1 の時刻 " + upperTime.ToString("R"));
            Assert.That(time, Is.LessThanOrEqualTo(table.TimeFor(upperAngle)), "角度が大きいほど時刻が前へ戻る");
        }

        // ---- 角度 → 時刻（範囲の外・有限でない値） ----

        [TestCase(20.0)]
        [TestCase(19.999999)]
        [TestCase(0.0)]
        [TestCase(-0.0)]
        [TestCase(-1000.0)]
        [TestCase(double.MinValue)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(double.NaN)]
        public void TimeFor_ReturnsFirstTime_WhenAngleIsAtOrBelowRangeOrNaN(double angle)
        {
            // 最初の時刻を 0 からずらし、「いつも 0 を返す」と区別できるようにする
            var table = Create(UnevenTimes.Select(t => t + 1.25).ToArray(), UnevenAngles);

            Assert.That(table.TimeFor(angle), Is.EqualTo(1.25));
        }

        [TestCase(160.0)]
        [TestCase(160.000001)]
        [TestCase(180.0)]
        [TestCase(360.0)]
        [TestCase(1e300)]
        [TestCase(double.MaxValue)]
        [TestCase(double.PositiveInfinity)]
        public void TimeFor_ReturnsLastTime_WhenAngleIsAtOrAboveRange(double angle)
        {
            var table = Create(UnevenTimes, UnevenAngles);

            Assert.That(table.TimeFor(angle), Is.EqualTo(3.0));
        }

        [Test]
        public void TimeFor_ReturnsFiniteTimeWithinTableAndNeverDecreasing_ForEveryAngleAcrossRandomTables()
        {
            var random = new Random(14);
            var specials = new[]
            {
                double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue,
                double.Epsilon, -double.Epsilon, 0.0, -0.0, 1e-300, -1e300, 1e300,
            };
            var checkedCount = 0;
            var insideCount = 0;

            for (var tableIndex = 0; tableIndex < 200; tableIndex++)
            {
                var count = random.Next(2, 60);
                var times = new double[count];
                var angles = new double[count];
                var time = random.NextDouble() * 5.0 - 1.0;
                var angle = random.NextDouble() * 200.0 - 20.0;
                for (var i = 0; i < count; i++)
                {
                    times[i] = time;
                    angles[i] = angle;
                    time += 1e-6 + random.NextDouble() * 0.5;
                    angle += 1e-6 + random.NextDouble() * (random.Next(4) == 0 ? 30.0 : 3.0);
                }

                var table = Create(times, angles);
                var first = times[0];
                var last = times[count - 1];
                var sweep = Enumerable.Range(0, 400).Select(k => angles[0] - 50.0 + (angles[count - 1] - angles[0] + 100.0) * k / 399.0).ToList();

                var previous = double.NegativeInfinity;
                foreach (var probe in sweep)
                {
                    var result = table.TimeFor(probe);
                    var because = "表 " + tableIndex + " 角度 " + probe.ToString("R") + " → " + result.ToString("R");
                    Assert.That(double.IsNaN(result) || double.IsInfinity(result), Is.False, because);
                    Assert.That(result, Is.GreaterThanOrEqualTo(first).And.LessThanOrEqualTo(last), because);
                    Assert.That(result, Is.GreaterThanOrEqualTo(previous), because + "（角度が大きいほど時刻が前へ戻る）");
                    previous = result;
                    checkedCount++;
                    if (result > first && result < last)
                    {
                        insideCount++;
                    }
                }

                foreach (var probe in specials.Concat(angles))
                {
                    var result = table.TimeFor(probe);
                    var because = "表 " + tableIndex + " 角度 " + probe.ToString("R") + " → " + result.ToString("R");
                    Assert.That(double.IsNaN(result) || double.IsInfinity(result), Is.False, because);
                    Assert.That(result, Is.GreaterThanOrEqualTo(first).And.LessThanOrEqualTo(last), because);
                    checkedCount++;
                }
            }

            // 空振りを防ぐ: 範囲の内側の角度が十分にあったこと
            Assert.That(checkedCount, Is.GreaterThan(80000));
            Assert.That(insideCount, Is.GreaterThan(checkedCount / 3), "範囲の内側に落ちた件数");
        }

        // ---- 角度 → 範囲の中の角度（円周の上で近い方の端） ----

        // 範囲 [30, 160]: 外側の弧は 230°、その真ん中は 160 + 115 = 275°（= -85°）
        private static PointAngleTable Range30To160()
        {
            return Create(new[] { 0.0, 1.0, 2.0 }, new[] { 30.0, 95.0, 160.0 });
        }

        [TestCase(30.0)]
        [TestCase(95.0)]
        [TestCase(160.0)]
        public void Nearest_ReturnsTheAngleItself_WhenAngleIsWithinTheRange(double angle)
        {
            var table = Range30To160();

            Assert.That(table.Nearest(angle), Is.EqualTo(angle).Within(Tolerance));
        }

        [TestCase(170.0)]
        [TestCase(180.0)]
        [TestCase(-180.0)]
        [TestCase(179.9)]
        [TestCase(-179.9)]
        [TestCase(200.0)]
        [TestCase(-150.0)]
        [TestCase(-95.0)]
        [TestCase(-94.9)]
        [TestCase(-90.0)]
        public void Nearest_ReturnsMaxAngle_WhenDirectionIsOutsideTheRangeAndNearerTheUpperEnd(double angle)
        {
            var table = Range30To160();

            Assert.That(table.Nearest(angle), Is.EqualTo(160.0));
        }

        [Test]
        public void Nearest_ReturnsMaxAngle_WhenDirectionIsExactlyMidwayBetweenTheEndsOutsideTheRange()
        {
            var table = Range30To160();

            Assert.That(table.Nearest(-85.0), Is.EqualTo(160.0), "-85°（= 275°）");
            Assert.That(table.Nearest(275.0), Is.EqualTo(160.0), "275°");
        }

        [TestCase(-84.9)]
        [TestCase(-50.0)]
        [TestCase(0.0)]
        [TestCase(29.9)]
        public void Nearest_ReturnsMinAngle_WhenDirectionIsOutsideTheRangeAndNearerTheLowerEnd(double angle)
        {
            var table = Range30To160();

            Assert.That(table.Nearest(angle), Is.EqualTo(30.0));
        }

        [Test]
        public void Nearest_ReturnsTheSameValueOnBothSidesOfTheWrapAt180Degrees()
        {
            var table = Range30To160();
            var pairs = new[] { new[] { 179.9, -179.9 }, new[] { 180.0, -180.0 } };

            foreach (var pair in pairs)
            {
                Assert.That(table.Nearest(pair[0]), Is.EqualTo(table.Nearest(pair[1])), pair[0].ToString("R") + " と " + pair[1].ToString("R"));
                Assert.That(table.Nearest(pair[0]), Is.EqualTo(160.0), pair[0].ToString("R"));
            }
        }

        [Test]
        public void Nearest_ReturnsTheSameValue_WhenAnglesDifferByWholeTurns()
        {
            var table = Range30To160();
            var angles = new[] { 30.0, 47.25, 95.0, 159.5, 160.0, 170.0, 200.0, 275.0, -84.9, -50.0, 0.0, 29.9, -179.9, 179.9 };
            var turns = new[] { -720.0, -360.0, 360.0, 720.0 };

            foreach (var angle in angles)
            {
                var expected = table.Nearest(angle);
                foreach (var turn in turns)
                {
                    Assert.That(table.Nearest(angle + turn), Is.EqualTo(expected).Within(Tolerance), angle.ToString("R") + " と " + (angle + turn).ToString("R"));
                }
            }
        }

        [Test]
        public void Nearest_ReturnsTheSameValueForPositiveAndNegativeZero()
        {
            var tables = new[]
            {
                Range30To160(),
                Create(new[] { 0.0, 1.0 }, new[] { -40.0, 100.0 }),
                Create(new[] { 0.0, 1.0 }, new[] { 0.0, 90.0 }),
                Create(new[] { 0.0, 1.0 }, new[] { -90.0, 0.0 }),
            };

            foreach (var table in tables)
            {
                var because = "範囲 [" + table.MinAngle + ", " + table.MaxAngle + "]";
                Assert.That(table.Nearest(-0.0), Is.EqualTo(table.Nearest(0.0)), because);
                Assert.That(table.Nearest(-0.0), Is.InRange(table.MinAngle, table.MaxAngle), because);
            }

            Assert.That(tables[1].Nearest(-0.0), Is.EqualTo(0.0), "範囲の中の 0");
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Nearest_ReturnsMinAngle_WhenAngleIsNotFinite(double angle)
        {
            var table = Range30To160();

            Assert.That(table.Nearest(angle), Is.EqualTo(30.0));
        }

        [Test]
        public void Nearest_TreatsEveryDirectionAsInside_WhenTheRangeSpansAWholeTurnOrMore()
        {
            var table = Create(new[] { 0.0, 1.0 }, new[] { -100.0, 300.0 });

            Assert.That(table.Nearest(-100.0), Is.EqualTo(-100.0).Within(Tolerance));
            Assert.That(table.Nearest(0.0), Is.EqualTo(0.0).Within(Tolerance));
            Assert.That(table.Nearest(250.0), Is.EqualTo(250.0).Within(Tolerance));
            Assert.That(table.Nearest(-200.0), Is.EqualTo(160.0).Within(Tolerance), "-200° は 160° と同じ向き");
            Assert.That(table.Nearest(400.0), Is.EqualTo(40.0).Within(Tolerance), "400° は 40° と同じ向き");
        }

        [Test]
        public void Nearest_ReturnsFiniteAngleWithinTheRangeAndTheSameForTheSameDirection_ForRandomTablesAndAngles()
        {
            var random = new Random(1414);
            var checkedCount = 0;
            var insideCount = 0;
            var upperCount = 0;
            var lowerCount = 0;
            var wrapChecked = 0;

            for (var tableIndex = 0; tableIndex < 300; tableIndex++)
            {
                double[] angles;
                var kind = tableIndex % 10;
                if (tableIndex == 0)
                {
                    // 範囲の幅が double で +∞ になる表
                    angles = new[] { -1e308, 1e308 };
                }
                else if (kind < 7)
                {
                    // 範囲の幅が 360° 未満（クリップから読む表はふつうこれ）
                    var count = random.Next(2, 30);
                    var start = random.NextDouble() * 720.0 - 360.0;
                    var span = 1e-3 + random.NextDouble() * 359.0;
                    angles = Increasing(random, count, start, span);
                }
                else if (kind < 9)
                {
                    // 範囲の幅が 360° 以上
                    var count = random.Next(2, 30);
                    var start = random.NextDouble() * 2000.0 - 1000.0;
                    var span = 360.0 + random.NextDouble() * 2000.0;
                    angles = Increasing(random, count, start, span);
                }
                else
                {
                    // 端が大きな値の表
                    var start = (random.NextDouble() * 2.0 - 1.0) * Math.Pow(10.0, random.Next(3, 300));
                    angles = new[] { start, start + Math.Abs(start) * (1e-15 + random.NextDouble()) + 1.0 };
                }

                var times = Enumerable.Range(0, angles.Length).Select(i => i * 0.5).ToArray();
                var table = Create(times, angles);
                var min = table.MinAngle;
                var max = table.MaxAngle;

                foreach (var angle in Probes(random, min, max))
                {
                    var result = table.Nearest(angle);
                    var because = "表 " + tableIndex + " [" + min.ToString("R") + ", " + max.ToString("R") + "] 角度 " + angle.ToString("R") + " → " + result.ToString("R");
                    Assert.That(double.IsNaN(result) || double.IsInfinity(result), Is.False, because);
                    Assert.That(result, Is.GreaterThanOrEqualTo(min).And.LessThanOrEqualTo(max), because);
                    checkedCount++;

                    if (result == max)
                    {
                        upperCount++;
                    }
                    else if (result == min)
                    {
                        lowerCount++;
                    }
                    else
                    {
                        insideCount++;
                    }
                }

                // 向きが同じ角度には同じ値。丸めの誤差が小さい（表の端が小さい）表で、全周の角度に 360° を足して比べる。
                // 外側の弧の真ん中のごく近くでは、丸めで端が入れ替わりうるが、乱数の角度がそこに落ちる見込みはない。
                if (Math.Abs(min) < 1e4 && Math.Abs(max) < 1e4)
                {
                    for (var i = 0; i < 40; i++)
                    {
                        var angle = random.NextDouble() * 1440.0 - 720.0;
                        var result = table.Nearest(angle);
                        var turned = table.Nearest(angle + 360.0);
                        Assert.That(turned, Is.EqualTo(result).Within(1e-6), "表 " + tableIndex + " [" + min.ToString("R") + ", " + max.ToString("R") + "] 角度 " + angle.ToString("R") + " → " + result.ToString("R") + " / 360° 足すと → " + turned.ToString("R"));
                        wrapChecked++;
                    }
                }
            }

            // 空振りを防ぐ: 不変条件とは別に、範囲の中・上の端・下の端のそれぞれに直した件数が十分にあったこと
            Assert.That(checkedCount, Is.GreaterThan(50000), "空振り: 範囲と比べた件数");
            Assert.That(wrapChecked, Is.GreaterThan(5000), "空振り: 360° 足して比べた件数");
            Assert.That(insideCount, Is.GreaterThan(1000), "空振り: 範囲の中に直した件数");
            Assert.That(upperCount, Is.GreaterThan(1000), "空振り: 上の端に直した件数");
            Assert.That(lowerCount, Is.GreaterThan(1000), "空振り: 下の端に直した件数");
        }

        /// <summary>start から start + span までの、増え続ける count 点（最初と最後はちょうど start と start + span）。</summary>
        private static double[] Increasing(Random random, int count, double start, double span)
        {
            var steps = Enumerable.Range(0, count - 1).Select(_ => 0.05 + random.NextDouble()).ToArray();
            var total = steps.Sum();
            var angles = new double[count];
            var sum = 0.0;
            angles[0] = start;
            for (var i = 1; i < count - 1; i++)
            {
                sum += steps[i - 1];
                angles[i] = start + span * (sum / total);
            }

            angles[count - 1] = start + span;
            return angles;
        }

        /// <summary>全周・大きな値・範囲の端とその 360° 先・外側の弧の真ん中の近くの角度。</summary>
        private static IEnumerable<double> Probes(Random random, double min, double max)
        {
            for (var i = 0; i < 120; i++)
            {
                yield return random.NextDouble() * 1440.0 - 720.0;
            }

            for (var i = 0; i < 20; i++)
            {
                var sign = random.Next(2) == 0 ? -1.0 : 1.0;
                yield return sign * random.NextDouble() * Math.Pow(10.0, random.Next(3, 309));
            }

            yield return double.MaxValue;
            yield return double.MinValue;
            yield return double.Epsilon;
            yield return -double.Epsilon;
            yield return 0.0;
            yield return -0.0;

            var middle = max + (360.0 - (max - min)) / 2.0;
            foreach (var edge in new[] { min, max, min + 360.0, max - 360.0, min - 360.0, max + 360.0, middle, middle - 360.0 })
            {
                yield return edge;
                yield return edge + 1e-9;
                yield return edge - 1e-9;
                yield return edge + random.NextDouble() * 2.0 - 1.0;
            }
        }
    }
}
