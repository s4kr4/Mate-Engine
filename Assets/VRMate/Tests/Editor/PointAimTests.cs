using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 指す腕の重み・角度・時刻を 1 フレームずつ進める計算。
    /// 腕は重みが 0 のときにだけ、対象の側（sideOffset が正なら左、それ以外は右）で選び直す。
    /// 指せる（頭脳が求めている・その腕の表がある・値が有限・腕の長さが正・対象が腕の長さの半分以上離れている）なら
    /// 重みは 0.25 秒で 1 へ、指せなければ 0.3 秒で 0 へ動く。1 フレームに進める時間は 1/15 秒まで。
    /// 角度の目標は、その腕の角度を表の範囲の中の角度に直した値（360° だけ違う角度は同じ向きで、範囲の外の向きは
    /// 円周の上で近い方の端。PointAngleTable.Nearest）。指し始めるフレームでは目標にそのまま合わせ、
    /// 指している間は「残りの差 × Clamp01(経過時間 × 10)」だけ寄り、下ろしている間は変えない。
    /// 時刻は、選んだ腕の表で角度を引いた値で、表が無いフレームは前の値のまま。
    /// </summary>
    public class PointAimTests
    {
        private const double Tolerance = 1e-9;

        // 1/16 秒: 重みの入りがちょうど 1/4 ずつ進む経過時間（1/15 秒以下なので丸められない）
        private const double QuarterOfFadeIn = 0.0625;

        // 1/20 秒: 角度の寄せの係数がちょうど 0.5 になる経過時間
        private const double HalfEase = 0.05;

        private const double ArmLength = 4.0;
        private const double FarDistance = 10.0;

        // 左の腕: 20°/秒で 30° から 170° まで（0〜7 秒）
        private static readonly PointAngleTable LeftTable = Table(new[] { 0.0, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0 }, new[] { 30.0, 50.0, 70.0, 90.0, 110.0, 130.0, 150.0, 170.0 });

        // 右の腕: 間隔のそろわない表 (0, 20) (0.5, 40) (1.5, 100) (3, 160)
        private static readonly PointAngleTable RightTable = Table(new[] { 0.0, 0.5, 1.5, 3.0 }, new[] { 20.0, 40.0, 100.0, 160.0 });

        private static readonly double[] NotFinite = { double.NaN, double.PositiveInfinity, double.NegativeInfinity };

        private static PointAngleTable Table(double[] times, double[] angles)
        {
            PointAngleTable table;
            if (!PointAngleTable.TryCreate(times, angles, out table) || table == null)
            {
                throw new InvalidOperationException("テストの表を作れない");
            }

            return table;
        }

        /// <summary>左の対象への入力。指定しない値は、遠くにある左側の対象（左の腕で 90°）。</summary>
        private static PointInput Input(
            bool wanted = true,
            double sideOffset = 1.0,
            double leftAngle = 90.0,
            double leftDistance = FarDistance,
            double rightAngle = 90.0,
            double rightDistance = FarDistance,
            double armLength = ArmLength)
        {
            return new PointInput(wanted, sideOffset, leftAngle, leftDistance, rightAngle, rightDistance, armLength);
        }

        private static string Show(PointAim aim)
        {
            return "(Weight " + aim.Weight.ToString("R") + ", Side " + aim.Side + ", Angle " + aim.Angle.ToString("R") + ", Time " + aim.Time.ToString("R") + ")";
        }

        /// <summary>重みが 1 に着くまで指させた状態を返す。</summary>
        private static PointAim FullyPointing(PointInput input)
        {
            var aim = new PointAim();
            for (var frame = 0; frame < 100 && aim.Weight < 1.0; frame++)
            {
                aim.Step(input, LeftTable, RightTable, QuarterOfFadeIn);
            }

            Assert.That(aim.Weight, Is.EqualTo(1.0), "準備: 重みが 1 に着かない " + Show(aim));
            return aim;
        }

        /// <summary>下ろして、重みが 0 に着くまで進める。着かなければ失敗にする。</summary>
        private static void LowerUntilZero(PointAim aim, PointInput input)
        {
            for (var frame = 0; frame < 1000 && aim.Weight > 0.0; frame++)
            {
                aim.Step(input, LeftTable, RightTable, HalfEase);
            }

            Assert.That(aim.Weight, Is.EqualTo(0.0), "準備: 重みが 0 に着かない " + Show(aim));
        }

        // ---- 定数・はじめ ----

        [Test]
        public void Constants_MatchTheFadeTimesStepLimitSmoothnessAndNearFraction()
        {
            Assert.That(PointAim.FadeInSeconds, Is.EqualTo(0.25));
            Assert.That(PointAim.FadeOutSeconds, Is.EqualTo(0.3));
            Assert.That(PointAim.MaxStepSeconds, Is.EqualTo(1.0 / 15.0));
            Assert.That(PointAim.AngleSmoothness, Is.EqualTo(10.0));
            Assert.That(PointAim.NearFraction, Is.EqualTo(0.5));
        }

        [Test]
        public void NewAim_HasZeroWeightAndIsNotPointing()
        {
            var aim = new PointAim();

            Assert.That(aim.Weight, Is.EqualTo(0.0));
            Assert.That(aim.IsPointing, Is.False);
        }

        // ---- 重み ----

        [Test]
        public void Weight_RisesByDeltaOverFadeInAndReachesOneIn025Seconds_WhenAbleToPoint()
        {
            var aim = new PointAim();
            var expected = new[] { 0.25, 0.5, 0.75, 1.0, 1.0, 1.0 };

            for (var frame = 0; frame < expected.Length; frame++)
            {
                aim.Step(Input(), LeftTable, RightTable, QuarterOfFadeIn);

                Assert.That(aim.Weight, Is.EqualTo(expected[frame]).Within(Tolerance), "フレーム " + frame + " " + Show(aim));
                Assert.That(aim.Weight, Is.LessThanOrEqualTo(1.0), "フレーム " + frame);
                Assert.That(aim.IsPointing, Is.True, "フレーム " + frame);
            }

            Assert.That(aim.Weight, Is.EqualTo(1.0), "1 で止まる");
        }

        [Test]
        public void Weight_FallsByDeltaOverFadeOutAndReachesZeroIn03Seconds_WhenNoLongerWanted()
        {
            var aim = FullyPointing(Input());

            for (var frame = 1; frame <= 5; frame++)
            {
                aim.Step(Input(wanted: false), LeftTable, RightTable, HalfEase);

                Assert.That(aim.Weight, Is.EqualTo(1.0 - frame * HalfEase / 0.3).Within(Tolerance), "フレーム " + frame + " " + Show(aim));
                Assert.That(aim.IsPointing, Is.True, "フレーム " + frame);
            }

            aim.Step(Input(wanted: false), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Weight, Is.EqualTo(0.0).Within(Tolerance), "0.3 秒 " + Show(aim));

            aim.Step(Input(wanted: false), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Weight, Is.EqualTo(0.0), "0 で止まる " + Show(aim));
            Assert.That(aim.IsPointing, Is.False);
        }

        [TestCase(1.0)]
        [TestCase(0.2)]
        [TestCase(1e300)]
        [TestCase(double.MaxValue)]
        [TestCase(double.PositiveInfinity)]
        public void Step_AdvancesAtMostOneFifteenthOfASecond_WhenDeltaTimeIsLarge(double deltaTime)
        {
            var rising = new PointAim();
            rising.Step(Input(), LeftTable, RightTable, deltaTime);
            Assert.That(rising.Weight, Is.EqualTo((1.0 / 15.0) / 0.25).Within(Tolerance), "入り " + Show(rising));

            var falling = FullyPointing(Input());
            falling.Step(Input(wanted: false), LeftTable, RightTable, deltaTime);
            Assert.That(falling.Weight, Is.EqualTo(1.0 - (1.0 / 15.0) / 0.3).Within(Tolerance), "終わり " + Show(falling));
        }

        [Test]
        public void Step_AdvancesExactlyOneFifteenthOfASecond_WhenDeltaTimeIsTheLimit()
        {
            var aim = new PointAim();

            aim.Step(Input(), LeftTable, RightTable, PointAim.MaxStepSeconds);

            Assert.That(aim.Weight, Is.EqualTo((1.0 / 15.0) / 0.25).Within(Tolerance), Show(aim));
        }

        [TestCase(0.0)]
        [TestCase(-0.0)]
        [TestCase(-0.05)]
        [TestCase(-1e300)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(double.NaN)]
        public void Step_DoesNotMoveWeight_WhenDeltaTimeIsZeroNegativeOrNaN(double deltaTime)
        {
            var rising = new PointAim();
            rising.Step(Input(), LeftTable, RightTable, QuarterOfFadeIn);
            rising.Step(Input(), LeftTable, RightTable, deltaTime);
            Assert.That(rising.Weight, Is.EqualTo(0.25).Within(Tolerance), "入りの途中 " + Show(rising));

            var falling = FullyPointing(Input());
            falling.Step(Input(wanted: false), LeftTable, RightTable, deltaTime);
            Assert.That(falling.Weight, Is.EqualTo(1.0), "終わりの始め " + Show(falling));
        }

        // ---- 腕の選び方 ----

        [TestCase(1.0)]
        [TestCase(1e-300)]
        [TestCase(double.Epsilon)]
        [TestCase(1e300)]
        [TestCase(double.PositiveInfinity)]
        public void Step_ChoosesLeftArm_WhenTargetIsOnTheLeftOfTheCentreLine(double sideOffset)
        {
            var aim = new PointAim();

            aim.Step(Input(sideOffset: sideOffset, leftAngle: 70.0, rightAngle: 130.0), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Side, Is.EqualTo(PointSide.Left), Show(aim));
            Assert.That(aim.Angle, Is.EqualTo(70.0).Within(Tolerance), "左の腕の角度を使う " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(2.0).Within(Tolerance), "左の腕の表を使う " + Show(aim));
        }

        [TestCase(-1.0)]
        [TestCase(0.0)]
        [TestCase(-0.0)]
        [TestCase(-double.Epsilon)]
        [TestCase(-1e300)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(double.NaN)]
        public void Step_ChoosesRightArm_WhenTargetIsOnTheCentreLineOrRightOrSideIsNaN(double sideOffset)
        {
            var aim = new PointAim();

            aim.Step(Input(sideOffset: sideOffset, leftAngle: 70.0, rightAngle: 130.0), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), Show(aim));
            Assert.That(aim.Angle, Is.EqualTo(130.0).Within(Tolerance), "右の腕の角度を使う " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(2.25).Within(Tolerance), "右の腕の表を使う " + Show(aim));
        }

        [Test]
        public void Step_KeepsTheArm_WhenTargetCrossesTheCentreLineWhilePointing()
        {
            var aim = new PointAim();
            aim.Step(Input(sideOffset: 2.0, leftAngle: 90.0, rightAngle: 150.0), LeftTable, RightTable, QuarterOfFadeIn);
            Assert.That(aim.Side, Is.EqualTo(PointSide.Left), "準備");

            for (var frame = 0; frame < 20; frame++)
            {
                aim.Step(Input(sideOffset: -2.0, leftAngle: 90.0, rightAngle: 150.0), LeftTable, RightTable, QuarterOfFadeIn);

                Assert.That(aim.Side, Is.EqualTo(PointSide.Left), "フレーム " + frame + " " + Show(aim));
                Assert.That(aim.Angle, Is.EqualTo(90.0).Within(Tolerance), "左の腕の角度のまま フレーム " + frame + " " + Show(aim));
            }

            Assert.That(aim.Weight, Is.EqualTo(1.0), "左の腕で指し続ける " + Show(aim));
        }

        [Test]
        public void Step_KeepsTheArm_WhenTargetCrossesTheCentreLineWhileLowering()
        {
            var aim = FullyPointing(Input(sideOffset: -1.0));
            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), "準備");

            aim.Step(Input(wanted: false, sideOffset: 1.0), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Weight, Is.GreaterThan(0.0), "まだ下ろしている途中");
            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), "下ろしている途中は腕を変えない " + Show(aim));

            aim.Step(Input(sideOffset: 1.0), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), "下ろしきる前に指し直しても腕を変えない " + Show(aim));
        }

        [Test]
        public void Step_ChoosesTheArmAgain_WhenWeightHasReturnedToZero()
        {
            var aim = FullyPointing(Input(sideOffset: 1.0));
            LowerUntilZero(aim, Input(wanted: false, sideOffset: 1.0));

            aim.Step(Input(sideOffset: -1.0, leftAngle: 70.0, rightAngle: 130.0), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), Show(aim));
            Assert.That(aim.Angle, Is.EqualTo(130.0).Within(Tolerance), Show(aim));
            Assert.That(aim.Weight, Is.EqualTo(0.25).Within(Tolerance), Show(aim));
        }

        // ---- 指さないとき ----

        [Test]
        public void Step_DoesNotPoint_WhenNotWanted()
        {
            var aim = new PointAim();

            for (var frame = 0; frame < 10; frame++)
            {
                aim.Step(Input(wanted: false), LeftTable, RightTable, QuarterOfFadeIn);
            }

            Assert.That(aim.Weight, Is.EqualTo(0.0), Show(aim));
            Assert.That(aim.IsPointing, Is.False);
        }

        [Test]
        public void Step_DoesNotPoint_WhenChosenArmHasNoTableEvenIfTheOtherArmHasOne()
        {
            var left = new PointAim();
            left.Step(Input(sideOffset: 1.0), null, RightTable, QuarterOfFadeIn);
            Assert.That(left.Weight, Is.EqualTo(0.0), "左の表が無い " + Show(left));
            Assert.That(left.Side, Is.EqualTo(PointSide.Left), "右の腕に替えない");

            var right = new PointAim();
            right.Step(Input(sideOffset: -1.0), LeftTable, null, QuarterOfFadeIn);
            Assert.That(right.Weight, Is.EqualTo(0.0), "右の表が無い " + Show(right));
            Assert.That(right.Side, Is.EqualTo(PointSide.Right), "左の腕に替えない");

            var none = new PointAim();
            none.Step(Input(), null, null, QuarterOfFadeIn);
            Assert.That(none.Weight, Is.EqualTo(0.0), "どちらの表も無い " + Show(none));
        }

        [Test]
        public void Step_DoesNotPoint_WhenChosenArmsAngleOrDistanceIsNotFinite()
        {
            foreach (var value in NotFinite)
            {
                var angle = new PointAim();
                angle.Step(Input(leftAngle: value), LeftTable, RightTable, QuarterOfFadeIn);
                Assert.That(angle.Weight, Is.EqualTo(0.0), "左の角度 " + value + " " + Show(angle));

                var distance = new PointAim();
                distance.Step(Input(leftDistance: value), LeftTable, RightTable, QuarterOfFadeIn);
                Assert.That(distance.Weight, Is.EqualTo(0.0), "左の距離 " + value + " " + Show(distance));

                var rightAngle = new PointAim();
                rightAngle.Step(Input(sideOffset: -1.0, rightAngle: value), LeftTable, RightTable, QuarterOfFadeIn);
                Assert.That(rightAngle.Weight, Is.EqualTo(0.0), "右の角度 " + value + " " + Show(rightAngle));

                var rightDistance = new PointAim();
                rightDistance.Step(Input(sideOffset: -1.0, rightDistance: value), LeftTable, RightTable, QuarterOfFadeIn);
                Assert.That(rightDistance.Weight, Is.EqualTo(0.0), "右の距離 " + value + " " + Show(rightDistance));
            }
        }

        [Test]
        public void Step_Points_WhenOnlyTheOtherArmsValuesAreNotFinite()
        {
            foreach (var value in NotFinite)
            {
                var aim = new PointAim();

                aim.Step(Input(sideOffset: 1.0, rightAngle: value, rightDistance: value), LeftTable, RightTable, QuarterOfFadeIn);

                Assert.That(aim.Weight, Is.EqualTo(0.25).Within(Tolerance), "右の値 " + value + " " + Show(aim));
            }
        }

        [TestCase(0.0)]
        [TestCase(-0.0)]
        [TestCase(-4.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Step_DoesNotPoint_WhenArmLengthIsNotPositiveAndFinite(double armLength)
        {
            var aim = new PointAim();

            aim.Step(Input(armLength: armLength), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Weight, Is.EqualTo(0.0), Show(aim));
        }

        [Test]
        public void Step_PointsAtHalfTheArmLengthAndNotCloser()
        {
            var atHalf = new PointAim();
            atHalf.Step(Input(leftDistance: 2.0, armLength: 4.0), LeftTable, RightTable, QuarterOfFadeIn);
            Assert.That(atHalf.Weight, Is.EqualTo(0.25).Within(Tolerance), "腕の長さのちょうど半分 " + Show(atHalf));

            foreach (var distance in new[] { 1.999999, 1.0, 0.0, -0.0, -1.0 })
            {
                var near = new PointAim();
                near.Step(Input(leftDistance: distance, armLength: 4.0), LeftTable, RightTable, QuarterOfFadeIn);
                Assert.That(near.Weight, Is.EqualTo(0.0), "距離 " + distance + " " + Show(near));
            }
        }

        [Test]
        public void Step_UsesTheChosenArmsDistance_WhenOnlyTheOtherArmIsTooClose()
        {
            var aim = new PointAim();

            aim.Step(Input(sideOffset: 1.0, leftDistance: FarDistance, rightDistance: 0.5), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Weight, Is.EqualTo(0.25).Within(Tolerance), Show(aim));
        }

        [Test]
        public void Step_LowersTheArm_WhenPointingBecomesImpossible()
        {
            var cases = new List<KeyValuePair<string, Func<PointAim, PointInput>>>
            {
                new KeyValuePair<string, Func<PointAim, PointInput>>("求められなくなる", a => Input(wanted: false)),
                new KeyValuePair<string, Func<PointAim, PointInput>>("近すぎる", a => Input(leftDistance: 1.0)),
                new KeyValuePair<string, Func<PointAim, PointInput>>("角度が NaN", a => Input(leftAngle: double.NaN)),
                new KeyValuePair<string, Func<PointAim, PointInput>>("距離が +∞", a => Input(leftDistance: double.PositiveInfinity)),
                new KeyValuePair<string, Func<PointAim, PointInput>>("腕の長さが 0", a => Input(armLength: 0.0)),
            };

            foreach (var item in cases)
            {
                var aim = FullyPointing(Input());

                aim.Step(item.Value(aim), LeftTable, RightTable, HalfEase);

                Assert.That(aim.Weight, Is.EqualTo(1.0 - HalfEase / 0.3).Within(Tolerance), item.Key + " " + Show(aim));
            }

            var noTable = FullyPointing(Input());
            noTable.Step(Input(), null, RightTable, HalfEase);
            Assert.That(noTable.Weight, Is.EqualTo(1.0 - HalfEase / 0.3).Within(Tolerance), "表が無くなる " + Show(noTable));
        }

        // ---- 角度 ----

        [Test]
        public void Step_SetsAngleToTargetAtOnce_OnTheFrameItStartsPointing()
        {
            var aim = new PointAim();

            aim.Step(Input(leftAngle: 75.0), LeftTable, RightTable, 1.0 / 60.0);

            Assert.That(aim.Angle, Is.EqualTo(75.0).Within(Tolerance), Show(aim));
            Assert.That(aim.Time, Is.EqualTo(2.25).Within(Tolerance), Show(aim));
        }

        [Test]
        public void Step_MovesAngleByRemainingGapTimesDeltaTimesSmoothness_WhenTargetMovesWhilePointing()
        {
            var aim = new PointAim();
            aim.Step(Input(leftAngle: 90.0), LeftTable, RightTable, HalfEase);

            aim.Step(Input(leftAngle: 130.0), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Angle, Is.EqualTo(110.0).Within(Tolerance), "差 40 の半分 " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(4.0).Within(Tolerance), Show(aim));

            aim.Step(Input(leftAngle: 130.0), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Angle, Is.EqualTo(120.0).Within(Tolerance), "残りの差 20 の半分 " + Show(aim));

            aim.Step(Input(leftAngle: 130.0), LeftTable, RightTable, 1.0 / 60.0);
            Assert.That(aim.Angle, Is.EqualTo(120.0 + 10.0 / 6.0).Within(Tolerance), "係数 1/6 " + Show(aim));

            var before = aim.Angle;
            aim.Step(Input(leftAngle: 130.0), LeftTable, RightTable, 1.0);
            Assert.That(aim.Angle, Is.EqualTo(before + (130.0 - before) * (10.0 / 15.0)).Within(Tolerance), "経過時間は 1/15 秒に丸めてから係数にする " + Show(aim));
        }

        [Test]
        public void Step_NeverJumpsPastTheTarget_WhenTargetMovesEveryFrame()
        {
            var aim = new PointAim();
            aim.Step(Input(leftAngle: 40.0), LeftTable, RightTable, 1.0 / 60.0);
            var moved = 0;

            for (var frame = 0; frame < 300; frame++)
            {
                var target = 40.0 + 120.0 * Math.Abs(Math.Sin(frame * 0.05));
                var before = aim.Angle;

                aim.Step(Input(leftAngle: target), LeftTable, RightTable, 1.0 / 60.0);

                var because = "フレーム " + frame + " 目標 " + target.ToString("R") + " " + Show(aim);
                Assert.That(Math.Abs(aim.Angle - before), Is.LessThanOrEqualTo(Math.Abs(target - before) / 6.0 + Tolerance), because);
                if (target != before)
                {
                    Assert.That(Math.Sign(aim.Angle - before), Is.Not.EqualTo(-Math.Sign(target - before)), because + "（目標と逆へ動いた）");
                }

                if (aim.Angle != before)
                {
                    moved++;
                }
            }

            Assert.That(moved, Is.GreaterThan(250), "角度が動いたフレーム数");
        }

        [TestCase(0.0)]
        [TestCase(double.NaN)]
        [TestCase(-1.0)]
        public void Step_DoesNotMoveAngle_WhenDeltaTimeIsZeroNegativeOrNaNWhilePointing(double deltaTime)
        {
            var aim = new PointAim();
            aim.Step(Input(leftAngle: 90.0), LeftTable, RightTable, HalfEase);

            aim.Step(Input(leftAngle: 150.0), LeftTable, RightTable, deltaTime);

            Assert.That(aim.Angle, Is.EqualTo(90.0).Within(Tolerance), Show(aim));
        }

        [Test]
        public void Step_KeepsAngleAndTime_WhileLowering()
        {
            var aim = FullyPointing(Input(leftAngle: 110.0));
            Assert.That(aim.Angle, Is.EqualTo(110.0).Within(Tolerance), "準備");
            var lowering = new[]
            {
                Input(wanted: false, leftAngle: 30.0),
                Input(leftAngle: 170.0, leftDistance: 0.1),
                Input(leftAngle: 50.0, armLength: double.NaN),
                Input(wanted: false, leftAngle: double.NaN),
            };

            foreach (var input in lowering)
            {
                aim.Step(input, LeftTable, RightTable, HalfEase);

                Assert.That(aim.Weight, Is.GreaterThan(0.0).And.LessThan(1.0), Show(aim));
                Assert.That(aim.Angle, Is.EqualTo(110.0).Within(Tolerance), "下ろしながら腕が動いた " + Show(aim));
                Assert.That(aim.Time, Is.EqualTo(4.0).Within(Tolerance), "下ろしながら時刻が動いた " + Show(aim));
            }
        }

        [Test]
        public void Step_SetsAngleToNewTargetAtOnce_WhenPointingAgainAfterWeightReachedZero()
        {
            var aim = FullyPointing(Input(leftAngle: 50.0));
            LowerUntilZero(aim, Input(wanted: false, leftAngle: 50.0));

            aim.Step(Input(leftAngle: 150.0), LeftTable, RightTable, 1.0 / 60.0);

            Assert.That(aim.Angle, Is.EqualTo(150.0).Within(Tolerance), "前に指した角度から寄せない " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(6.0).Within(Tolerance), Show(aim));
        }

        [Test]
        public void Step_EasesFromCurrentAngle_WhenPointingAgainBeforeWeightReachedZero()
        {
            var aim = FullyPointing(Input(leftAngle: 50.0));
            aim.Step(Input(wanted: false), LeftTable, RightTable, HalfEase);
            Assert.That(aim.Weight, Is.GreaterThan(0.0), "準備: 下ろしている途中");

            aim.Step(Input(leftAngle: 150.0), LeftTable, RightTable, HalfEase);

            Assert.That(aim.Angle, Is.EqualTo(100.0).Within(Tolerance), "今の角度から半分寄る " + Show(aim));
        }

        // ---- 範囲の外の目標 ----

        // 左の表は [30, 170]: 外側の弧は 220°、その真ん中は 170 + 110 = 280°（= -80°。ちょうど真ん中は上の端）
        [TestCase(29.9, 30.0, 0.0)]
        [TestCase(0.0, 30.0, 0.0)]
        [TestCase(-1.0, 30.0, 0.0)]
        [TestCase(359.0, 30.0, 0.0)]
        [TestCase(-79.9, 30.0, 0.0)]
        [TestCase(-80.0, 170.0, 7.0)]
        [TestCase(-90.0, 170.0, 7.0)]
        [TestCase(-170.0, 170.0, 7.0)]
        [TestCase(170.1, 170.0, 7.0)]
        [TestCase(180.0, 170.0, 7.0)]
        [TestCase(-180.0, 170.0, 7.0)]
        public void Step_GoesToTheEndNearerAroundTheCircle_WhenTargetAngleIsOutsideTheTable(double target, double expectedAngle, double expectedTime)
        {
            var start = new PointAim();
            start.Step(Input(leftAngle: target), LeftTable, RightTable, QuarterOfFadeIn);
            Assert.That(start.Angle, Is.EqualTo(expectedAngle).Within(Tolerance), "指し始め " + Show(start));
            Assert.That(start.Time, Is.EqualTo(expectedTime).Within(Tolerance), "指し始め " + Show(start));

            var moving = new PointAim();
            moving.Step(Input(leftAngle: 100.0), LeftTable, RightTable, HalfEase);
            for (var frame = 0; frame < 200; frame++)
            {
                moving.Step(Input(leftAngle: target), LeftTable, RightTable, HalfEase);
                Assert.That(moving.Angle, Is.InRange(30.0, 170.0), "フレーム " + frame + " " + Show(moving));
            }

            Assert.That(moving.Angle, Is.EqualTo(expectedAngle).Within(1e-6), "寄った先 " + Show(moving));
            Assert.That(moving.Time, Is.EqualTo(expectedTime).Within(1e-6), "寄った先 " + Show(moving));
        }

        [TestCase(1e6 + 0.5)]
        [TestCase(-1e6 - 0.5)]
        [TestCase(1e300)]
        [TestCase(-1e300)]
        [TestCase(double.MaxValue)]
        [TestCase(double.MinValue)]
        public void Step_SetsAngleToTheTablesAngleForTheSameDirection_WhenTargetAngleIsLarge(double target)
        {
            var aim = new PointAim();

            aim.Step(Input(leftAngle: target), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Angle, Is.EqualTo(LeftTable.Nearest(target)), Show(aim));
            Assert.That(aim.Angle, Is.InRange(30.0, 170.0), Show(aim));
            Assert.That(aim.Time, Is.EqualTo(LeftTable.TimeFor(aim.Angle)), Show(aim));
        }

        // 範囲 [30, 160] の表（右の腕）: 肩の真上は 180°、肩より上で体の中心側は -180° に近い負の角度
        private static readonly PointAngleTable UpTo160 = Table(new[] { 0.0, 1.0, 2.5 }, new[] { 30.0, 95.0, 160.0 });

        private static PointInput RightInput(double rightAngle)
        {
            return Input(sideOffset: -1.0, leftAngle: 90.0, rightAngle: rightAngle);
        }

        [Test]
        public void Step_StartsAtTheUpperEnd_WhenTargetIsAboveTheShoulderTowardTheBodysCentre()
        {
            var aim = new PointAim();

            aim.Step(RightInput(-170.0), LeftTable, UpTo160, QuarterOfFadeIn);

            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), Show(aim));
            Assert.That(aim.Angle, Is.EqualTo(160.0).Within(Tolerance), "上の端 " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(2.5).Within(Tolerance), "表の最後の時刻 " + Show(aim));
        }

        [Test]
        public void Step_KeepsTheArmStill_WhenTargetCrossesStraightAboveTheShoulderWhilePointing()
        {
            var aim = new PointAim();
            aim.Step(RightInput(179.0), LeftTable, UpTo160, HalfEase);
            Assert.That(aim.Angle, Is.EqualTo(160.0).Within(Tolerance), "準備: 上の端 " + Show(aim));

            var targets = new[] { -179.0, 179.0, -179.0, 180.0, -180.0, 179.9, -179.9 };
            foreach (var target in targets)
            {
                aim.Step(RightInput(target), LeftTable, UpTo160, HalfEase);

                Assert.That(aim.Angle, Is.EqualTo(160.0).Within(Tolerance), "目標 " + target.ToString("R") + " " + Show(aim));
                Assert.That(aim.Time, Is.EqualTo(2.5).Within(Tolerance), "目標 " + target.ToString("R") + " " + Show(aim));
            }

            Assert.That(aim.Weight, Is.GreaterThan(0.0), "指し続けている " + Show(aim));
        }

        [Test]
        public void Step_MovesTowardTheUpperEnd_WhenTargetMovesPastStraightUpToTheBodysCentreSide()
        {
            var aim = new PointAim();
            aim.Step(RightInput(150.0), LeftTable, UpTo160, HalfEase);
            Assert.That(aim.Angle, Is.EqualTo(150.0).Within(Tolerance), "準備 " + Show(aim));

            aim.Step(RightInput(-170.0), LeftTable, UpTo160, HalfEase);
            Assert.That(aim.Angle, Is.EqualTo(155.0).Within(Tolerance), "差 10 の半分だけ上の端へ寄る " + Show(aim));

            for (var frame = 0; frame < 100; frame++)
            {
                var before = aim.Angle;
                aim.Step(RightInput(-170.0), LeftTable, UpTo160, HalfEase);
                Assert.That(aim.Angle, Is.GreaterThanOrEqualTo(before), "下の端へ向かった フレーム " + frame + " " + Show(aim));
            }

            Assert.That(aim.Angle, Is.EqualTo(160.0).Within(1e-6), "寄った先 " + Show(aim));
        }

        [Test]
        public void Step_ClampsToTheRightArmsTable_WhenRightArmIsChosen()
        {
            var aim = new PointAim();

            aim.Step(Input(sideOffset: -1.0, leftAngle: 90.0, rightAngle: 175.0), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Angle, Is.EqualTo(160.0).Within(Tolerance), "右の表の上の端 " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(3.0).Within(Tolerance), Show(aim));
        }

        // ---- 時刻 ----

        [Test]
        public void Step_KeepsPreviousTime_WhenChosenArmsTableIsMissing()
        {
            var aim = FullyPointing(Input(leftAngle: 70.0));
            Assert.That(aim.Time, Is.EqualTo(2.0).Within(Tolerance), "準備");

            aim.Step(Input(leftAngle: 150.0), null, RightTable, HalfEase);

            Assert.That(aim.Time, Is.EqualTo(2.0).Within(Tolerance), Show(aim));
            Assert.That(double.IsNaN(aim.Time), Is.False);
        }

        [Test]
        public void Step_LooksUpTimeInTheNewTable_WhenChosenArmsTableIsReplacedWhilePointing()
        {
            var aim = FullyPointing(Input(leftAngle: 70.0));
            var slower = Table(new[] { 0.0, 14.0 }, new[] { 30.0, 170.0 });

            aim.Step(Input(leftAngle: 70.0), slower, RightTable, HalfEase);

            Assert.That(aim.Angle, Is.EqualTo(70.0).Within(Tolerance), Show(aim));
            Assert.That(aim.Time, Is.EqualTo(4.0).Within(Tolerance), Show(aim));
        }

        // ---- Reset ----

        [Test]
        public void Reset_ReturnsWeightToZero()
        {
            var aim = FullyPointing(Input());

            aim.Reset();

            Assert.That(aim.Weight, Is.EqualTo(0.0));
            Assert.That(aim.IsPointing, Is.False);
        }

        [Test]
        public void Reset_StartsAgainByChoosingTheArmAndSettingAngleToTarget()
        {
            var aim = FullyPointing(Input(sideOffset: 1.0, leftAngle: 50.0));

            aim.Reset();
            aim.Step(Input(sideOffset: -1.0, leftAngle: 50.0, rightAngle: 100.0), LeftTable, RightTable, QuarterOfFadeIn);

            Assert.That(aim.Side, Is.EqualTo(PointSide.Right), Show(aim));
            Assert.That(aim.Angle, Is.EqualTo(100.0).Within(Tolerance), "角度を目標にそのまま合わせる " + Show(aim));
            Assert.That(aim.Time, Is.EqualTo(1.5).Within(Tolerance), Show(aim));
            Assert.That(aim.Weight, Is.EqualTo(0.25).Within(Tolerance), "重みは 0 から入る " + Show(aim));
        }

        // ---- どんな入力の列でも ----

        private static readonly double[] WildValues =
        {
            double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue,
            double.Epsilon, -double.Epsilon, 0.0, -0.0, 1e-300, 1e300, -1e300,
            -360.0, -90.0, 0.5, 1.0, 2.0, 26.6, 29.999, 30.0, 90.0, 170.0, 170.3, 180.0, 360.0,
        };

        private static readonly double[] WildDeltaTimes =
        {
            double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0, 0.0, -0.0, double.Epsilon,
            1.0 / 240.0, 1.0 / 60.0, 1.0 / 30.0, 1.0 / 15.0, 0.1, 1.0, 1e300,
        };

        private static double Pick(Random random, double[] values)
        {
            return values[random.Next(values.Length)];
        }

        [Test]
        public void Step_KeepsWeightWithinZeroAndOneAndTimeWithinTheChosenTable_ForRandomInputSequences()
        {
            var shortTable = Table(new[] { 0.25, 0.5 }, new[] { 100.0, 120.0 });
            var leftTables = new[] { LeftTable, LeftTable, LeftTable, null, shortTable };
            var rightTables = new[] { RightTable, RightTable, RightTable, null, shortTable };
            var steps = 0;
            var timeChecked = 0;
            var partial = 0;
            var full = 0;
            var leftPointing = 0;
            var rightPointing = 0;
            var resets = 0;

            for (var seed = 0; seed < 300; seed++)
            {
                var random = new Random(seed);
                var aim = new PointAim();
                var wanted = false;
                var sideOffset = 0.0;
                var leftAngle = 0.0;
                var leftDistance = 0.0;
                var rightAngle = 0.0;
                var rightDistance = 0.0;
                var armLength = 0.0;
                PointAngleTable left = null;
                PointAngleTable right = null;
                for (var frame = 0; frame < 200; frame++)
                {
                    if (random.Next(40) == 0)
                    {
                        aim.Reset();
                        resets++;
                        Assert.That(aim.Weight, Is.EqualTo(0.0), "seed " + seed + " Reset のあと");
                    }

                    // 入力は、たいていのフレームで前のフレームのまま（指す・下ろすが、途中で終わらずに続く場面を作る）
                    if (frame == 0 || random.Next(20) == 0)
                    {
                        var sane = random.Next(10) < 7;
                        wanted = random.Next(10) < 8;
                        sideOffset = sane ? random.NextDouble() * 10.0 - 5.0 : Pick(random, WildValues);
                        leftAngle = sane ? random.NextDouble() * 400.0 - 100.0 : Pick(random, WildValues);
                        leftDistance = sane ? random.NextDouble() * 12.0 : Pick(random, WildValues);
                        rightAngle = sane ? random.NextDouble() * 400.0 - 100.0 : Pick(random, WildValues);
                        rightDistance = sane ? random.NextDouble() * 12.0 : Pick(random, WildValues);
                        armLength = random.Next(10) < 8 ? ArmLength : Pick(random, WildValues);
                        left = leftTables[random.Next(leftTables.Length)];
                        right = rightTables[random.Next(rightTables.Length)];
                    }
                    else if (random.Next(4) == 0)
                    {
                        // 対象が少し動く
                        leftAngle += random.NextDouble() * 20.0 - 10.0;
                        rightAngle += random.NextDouble() * 20.0 - 10.0;
                    }

                    var input = new PointInput(wanted, sideOffset, leftAngle, leftDistance, rightAngle, rightDistance, armLength);

                    var deltaTime = random.Next(10) < 8 ? 1.0 / 60.0 : Pick(random, WildDeltaTimes);
                    var weightBefore = aim.Weight;
                    var angleBefore = aim.Angle;

                    aim.Step(input, left, right, deltaTime);
                    steps++;

                    var because = "seed " + seed + " フレーム " + frame + " " + Show(aim);
                    Assert.That(aim.Weight, Is.InRange(0.0, 1.0), because);
                    Assert.That(Math.Abs(aim.Weight - weightBefore), Is.LessThanOrEqualTo((1.0 / 15.0) / 0.25 + Tolerance), because + "（1 フレームで重みが跳ねた）");
                    Assert.That(aim.IsPointing, Is.EqualTo(aim.Weight > 0.0), because);
                    Assert.That(double.IsNaN(aim.Angle) || double.IsInfinity(aim.Angle), Is.False, because);
                    Assert.That(double.IsNaN(aim.Time) || double.IsInfinity(aim.Time), Is.False, because);
                    if (aim.Weight < weightBefore)
                    {
                        Assert.That(aim.Angle, Is.EqualTo(angleBefore), because + "（下ろしながら腕が動いた）");
                    }

                    var chosen = aim.Side == PointSide.Left ? left : right;
                    if (chosen != null)
                    {
                        var first = chosen.TimeFor(double.NegativeInfinity);
                        var last = chosen.TimeFor(double.PositiveInfinity);
                        Assert.That(aim.Time, Is.InRange(first, last), because + "（選んだ腕の表の範囲の外の時刻）");
                        timeChecked++;
                    }

                    if (aim.Weight > 0.0 && aim.Weight < 1.0)
                    {
                        partial++;
                    }

                    if (aim.Weight == 1.0)
                    {
                        full++;
                    }

                    if (aim.Weight > 0.0)
                    {
                        if (aim.Side == PointSide.Left)
                        {
                            leftPointing++;
                        }
                        else
                        {
                            rightPointing++;
                        }
                    }
                }
            }

            // 空振りを防ぐ: 入り・終わりの途中、重み 1、左右の腕、Reset が、どれも十分に起きたこと
            Assert.That(steps, Is.EqualTo(300 * 200));
            Assert.That(timeChecked, Is.GreaterThan(steps / 2), "時刻を表の範囲と比べた件数");
            Assert.That(partial, Is.GreaterThan(steps / 10), "重みが 0 と 1 の間だったフレーム数");
            Assert.That(full, Is.GreaterThan(steps / 50), "重みが 1 だったフレーム数");
            Assert.That(leftPointing, Is.GreaterThan(steps / 20), "左の腕で指したフレーム数");
            Assert.That(rightPointing, Is.GreaterThan(steps / 20), "右の腕で指したフレーム数");
            Assert.That(resets, Is.GreaterThan(500), "Reset の回数");
        }
    }
}
