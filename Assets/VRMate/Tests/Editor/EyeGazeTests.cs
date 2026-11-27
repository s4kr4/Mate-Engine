using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// VRM 1.0 の目に値で渡す左右（yaw）・上下（pitch）の角度（度）を、1 フレームずつなめらかに寄せる計算。
    /// 追う間は、追う点への角度を上限で切った目標へ、やめたら正面（0, 0）へ、
    /// 1 フレームに「残りの差 × Clamp01(経過時間 × なめらかさ)」だけ進む。
    /// 目標との差が左右・上下とも SnapDegrees 以下になったら目標ちょうどにする。
    /// </summary>
    public class EyeGazeTests
    {
        // 本家のインスペクターの既定値（eyeYawLimit・eyePitchLimit は 12、eyeSmoothness は 10）
        private const float Limit = 12f;
        private const float Smoothness = 10f;
        private const float Frame = 1f / 60f;

        // 1 フレームの係数が 1 になる経過時間・なめらかさ（1 回で目標に着く）
        private const float WholeStep = 1f;

        private const float Tolerance = 1e-4f;

        private static readonly float[] NotFinite = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };

        /// <summary>1 フレームで (yaw, pitch) に着かせた状態を返す。</summary>
        private static EyeGaze LookingAt(float yaw, float pitch)
        {
            var gaze = new EyeGaze();
            gaze.Step(true, yaw, pitch, 90f, 90f, WholeStep, WholeStep);
            Assert.That(gaze.Yaw, Is.EqualTo(yaw), "準備の yaw");
            Assert.That(gaze.Pitch, Is.EqualTo(pitch), "準備の pitch");
            return gaze;
        }

        private static string Show(EyeGaze gaze)
        {
            return "(" + gaze.Yaw.ToString("R") + ", " + gaze.Pitch.ToString("R") + ")";
        }

        private static void AssertAngles(EyeGaze gaze, float yaw, float pitch, string because = null)
        {
            Assert.That(gaze.Yaw, Is.EqualTo(yaw).Within(Tolerance), because + " yaw " + Show(gaze));
            Assert.That(gaze.Pitch, Is.EqualTo(pitch).Within(Tolerance), because + " pitch " + Show(gaze));
        }

        private static void AssertUnchanged(EyeGaze gaze, bool changed, float yaw, float pitch, string because = null)
        {
            Assert.That(changed, Is.False, because + "（変わったと返した）");
            Assert.That(gaze.Yaw, Is.EqualTo(yaw), because + " yaw " + Show(gaze));
            Assert.That(gaze.Pitch, Is.EqualTo(pitch), because + " pitch " + Show(gaze));
        }

        /// <summary>正面へ戻し、着くまでのフレーム数を返す。着かなければ失敗にする。</summary>
        private static int ReturnUntilFront(EyeGaze gaze, string because = null, int maxFrames = 10000)
        {
            for (var frame = 0; frame < maxFrames; frame++)
            {
                if (gaze.Yaw == 0f && gaze.Pitch == 0f)
                {
                    return frame;
                }

                gaze.Step(false, 0f, 0f, Limit, Limit, Smoothness, Frame);
            }

            Assert.Fail(because + "（正面に着かない: " + Show(gaze) + "）");
            return -1;
        }

        // ---- 定数・はじめ ----

        [Test]
        public void SnapDegrees_IsOneHundredthOfDegree()
        {
            Assert.That(EyeGaze.SnapDegrees, Is.EqualTo(0.01f));
        }

        [Test]
        public void New_LooksStraightAhead()
        {
            var gaze = new EyeGaze();

            Assert.That(gaze.Yaw, Is.EqualTo(0f));
            Assert.That(gaze.Pitch, Is.EqualTo(0f));
        }

        // ---- 追う ----

        [Test]
        public void Step_MovesCloserToTargetEveryFrameAndArrives_WhileTracking()
        {
            var gaze = new EyeGaze();
            float previousYawGap = 5f, previousPitchGap = 3f;
            var arrived = false;

            for (var frame = 0; frame < 1000 && !arrived; frame++)
            {
                var changed = gaze.Step(true, 5f, -3f, Limit, Limit, Smoothness, Frame);
                var yawGap = Math.Abs(5f - gaze.Yaw);
                var pitchGap = Math.Abs(-3f - gaze.Pitch);

                Assert.That(changed, Is.True, "frame " + frame + "（着く前に変わらないと返した）");
                Assert.That(yawGap, Is.LessThan(previousYawGap), "frame " + frame + " yaw " + Show(gaze));
                Assert.That(pitchGap, Is.LessThan(previousPitchGap), "frame " + frame + " pitch " + Show(gaze));
                Assert.That(gaze.Yaw, Is.InRange(0f, 5f), "frame " + frame + "（行き過ぎた）");
                Assert.That(gaze.Pitch, Is.InRange(-3f, 0f), "frame " + frame + "（行き過ぎた）");
                previousYawGap = yawGap;
                previousPitchGap = pitchGap;
                arrived = gaze.Yaw == 5f && gaze.Pitch == -3f;
            }

            Assert.That(arrived, Is.True, "目標に着かない " + Show(gaze));
        }

        [Test]
        public void Step_StaysAndReturnsFalse_AfterArrivingAtTarget()
        {
            var gaze = LookingAt(5f, -3f);

            for (var frame = 0; frame < 30; frame++)
            {
                var changed = gaze.Step(true, 5f, -3f, Limit, Limit, Smoothness, Frame);

                AssertUnchanged(gaze, changed, 5f, -3f, "frame " + frame);
            }
        }

        [Test]
        public void Step_ReturnsFalse_WhenTrackingStraightAheadFromStraightAhead()
        {
            var gaze = new EyeGaze();

            var changed = gaze.Step(true, 0f, 0f, Limit, Limit, Smoothness, Frame);

            AssertUnchanged(gaze, changed, 0f, 0f);
        }

        // ---- 上限 ----

        // 左右・上下それぞれ、正負の両側で上限を超える
        [TestCase(50f, 40f)]
        [TestCase(-50f, -40f)]
        [TestCase(50f, -40f)]
        [TestCase(-50f, 40f)]
        public void Step_TurnsOnlyAsFarAsLimit_WhenTargetIsBeyondIt(float targetYaw, float targetPitch)
        {
            var gaze = new EyeGaze();

            gaze.Step(true, targetYaw, targetPitch, 12f, 8f, WholeStep, WholeStep);

            Assert.That(gaze.Yaw, Is.EqualTo(Math.Sign(targetYaw) * 12f));
            Assert.That(gaze.Pitch, Is.EqualTo(Math.Sign(targetPitch) * 8f));
        }

        [Test]
        public void Step_ApproachesLimitNotTarget_WhileTrackingTargetBeyondLimit()
        {
            var gaze = new EyeGaze();

            // 係数 0.5: 上限 12・8 の半分へ。切る前の 50・-40 の半分ではない
            gaze.Step(true, 50f, -40f, 12f, 8f, Smoothness, 0.05f);

            AssertAngles(gaze, 6f, -4f);
        }

        [Test]
        public void Step_TurnsToTargetAsIs_WhenTargetIsWithinOrAtLimit()
        {
            var gaze = new EyeGaze();
            gaze.Step(true, 12f, -7.25f, 12f, 8f, WholeStep, WholeStep);

            Assert.That(gaze.Yaw, Is.EqualTo(12f));
            Assert.That(gaze.Pitch, Is.EqualTo(-7.25f));
        }

        [Test]
        public void Step_KeepsAxisStraightAhead_WhenItsLimitIsZero()
        {
            var gaze = new EyeGaze();

            gaze.Step(true, 30f, -30f, 0f, 10f, WholeStep, WholeStep);

            Assert.That(gaze.Yaw, Is.EqualTo(0f));
            Assert.That(gaze.Pitch, Is.EqualTo(-10f));
        }

        [Test]
        public void Step_DoesNotClip_WhenLimitIsPositiveInfinity()
        {
            var gaze = new EyeGaze();

            gaze.Step(true, 1000f, -720f, float.PositiveInfinity, float.PositiveInfinity, WholeStep, WholeStep);

            Assert.That(gaze.Yaw, Is.EqualTo(1000f));
            Assert.That(gaze.Pitch, Is.EqualTo(-720f));
        }

        // 負・NaN の上限（-0 と、0 にごく近い負の値を含む）
        [TestCase(-5f)]
        [TestCase(-0f)]
        [TestCase(-float.Epsilon)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(float.NaN)]
        public void Step_KeepsAxisStill_WhenItsLimitIsNegativeOrNaN(float badLimit)
        {
            var yawOnly = new EyeGaze();
            var yawChanged = yawOnly.Step(true, 10f, 6f, badLimit, Limit, WholeStep, WholeStep);

            Assert.That(yawOnly.Yaw, Is.EqualTo(0f), "左右の上限 " + badLimit);
            Assert.That(yawOnly.Pitch, Is.EqualTo(6f), "上下はほかの軸に関係なく動く");
            Assert.That(yawChanged, Is.True);

            var pitchOnly = new EyeGaze();
            pitchOnly.Step(true, 10f, 6f, Limit, badLimit, WholeStep, WholeStep);

            Assert.That(pitchOnly.Yaw, Is.EqualTo(10f), "左右はほかの軸に関係なく動く");
            Assert.That(pitchOnly.Pitch, Is.EqualTo(0f), "上下の上限 " + badLimit);
        }

        [Test]
        public void Step_ReturnsFalse_WhenBothLimitsAreNegativeOrNaNFromStraightAhead()
        {
            var gaze = new EyeGaze();

            var changed = gaze.Step(true, 10f, 6f, -1f, float.NaN, WholeStep, WholeStep);

            AssertUnchanged(gaze, changed, 0f, 0f);
        }

        [Test]
        public void Step_MovesAxisTowardStraightAhead_WhenItsLimitBecomesNegativeWhileTurned()
        {
            // 上限を 0 として扱うので、その軸の目標は 0
            var gaze = LookingAt(10f, 6f);

            gaze.Step(true, 10f, 6f, -1f, Limit, Smoothness, 0.05f);

            AssertAngles(gaze, 5f, 6f);
        }

        // ---- 1 フレームに進む量 ----

        // 経過時間 × なめらかさ = 0.3・0.5・0.75（割り切れない残りが出るもの）
        [TestCase(0.03f, 10f, 0.3f)]
        [TestCase(0.05f, 10f, 0.5f)]
        [TestCase(0.25f, 3f, 0.75f)]
        public void Step_MovesByRemainingGapTimesDeltaTimesSmoothness(float deltaTime, float smoothness, float factor)
        {
            var gaze = new EyeGaze();

            gaze.Step(true, 10f, -6f, Limit, Limit, smoothness, deltaTime);
            AssertAngles(gaze, 10f * factor, -6f * factor, "1 フレーム目");

            gaze.Step(true, 10f, -6f, Limit, Limit, smoothness, deltaTime);
            var remaining = (1f - factor) * (1f - factor);
            AssertAngles(gaze, 10f * (1f - remaining), -6f * (1f - remaining), "2 フレーム目は残りの差に同じ係数");
        }

        [Test]
        public void Step_MovesByRemainingGapFromCurrentAngles_WhenStartingTurned()
        {
            var gaze = LookingAt(-4f, 2f);

            gaze.Step(true, 6f, -8f, Limit, Limit, Smoothness, 0.03f);

            // 残りの差 (10, -10) の 0.3
            AssertAngles(gaze, -1f, -1f);
        }

        // 積がちょうど 1・1 を超える・float の範囲を超えて +∞ になる・なめらかさが +∞
        [TestCase(0.1f, 10f)]
        [TestCase(1f, 1f)]
        [TestCase(0.5f, 20f)]
        [TestCase(10f, 10f)]
        [TestCase(float.MaxValue, 20f)]
        [TestCase(Frame, float.PositiveInfinity)]
        [TestCase(float.PositiveInfinity, Smoothness)]
        public void Step_ArrivesInOneFrame_WhenDeltaTimeTimesSmoothnessIsOneOrMore(float deltaTime, float smoothness)
        {
            var gaze = LookingAt(-4f, 2f);

            var changed = gaze.Step(true, 9f, -11f, Limit, Limit, smoothness, deltaTime);

            Assert.That(changed, Is.True);
            Assert.That(gaze.Yaw, Is.EqualTo(9f), "deltaTime " + deltaTime + " smoothness " + smoothness);
            Assert.That(gaze.Pitch, Is.EqualTo(-11f), "deltaTime " + deltaTime + " smoothness " + smoothness);
        }

        // ---- 目標ちょうどにする ----

        [Test]
        public void Step_LandsExactlyOnTargetAndReturnsTrue_WhenGapAfterStepIsWithinSnapDegrees()
        {
            var gaze = new EyeGaze();

            // 係数 0.9995: 残りは (0.005, 0.0025)
            var changed = gaze.Step(true, 10f, 5f, Limit, Limit, 1f, 0.9995f);

            Assert.That(changed, Is.True);
            Assert.That(gaze.Yaw, Is.EqualTo(10f));
            Assert.That(gaze.Pitch, Is.EqualTo(5f));
        }

        [Test]
        public void Step_StopsShortOfTarget_WhenGapAfterStepIsMoreThanSnapDegrees()
        {
            var gaze = new EyeGaze();

            // 係数 0.9985: 残りは (0.015, 0.0075)。左右が 0.01 を超えるので、どちらもちょうどにしない
            gaze.Step(true, 10f, 5f, Limit, Limit, 1f, 0.9985f);

            Assert.That(gaze.Yaw, Is.Not.EqualTo(10f));
            Assert.That(gaze.Yaw, Is.EqualTo(9.985f).Within(1e-4f));
            Assert.That(gaze.Pitch, Is.Not.EqualTo(5f), "上下だけ先にちょうどにしない");
            Assert.That(gaze.Pitch, Is.EqualTo(4.9925f).Within(1e-4f));
        }

        [Test]
        public void Step_LandsExactlyOnStraightAhead_WhenGapAfterReturningStepIsWithinSnapDegrees()
        {
            var near = LookingAt(10f, -5f);
            near.Step(false, 0f, 0f, Limit, Limit, 1f, 0.9995f);

            Assert.That(near.Yaw, Is.EqualTo(0f), Show(near));
            Assert.That(near.Pitch, Is.EqualTo(0f), Show(near));

            var far = LookingAt(10f, -5f);
            far.Step(false, 0f, 0f, Limit, Limit, 1f, 0.9985f);

            Assert.That(far.Yaw, Is.EqualTo(0.015f).Within(1e-4f), Show(far));
            Assert.That(far.Pitch, Is.Not.EqualTo(0f), Show(far));
        }

        // ---- 正面へ戻る ----

        [Test]
        public void Step_MovesTowardStraightAheadEveryFrameAndThenStops_WhenNotTracking()
        {
            // 止まる直前が上限いっぱい（本家の上限の最大 90 度）
            var gaze = new EyeGaze();
            gaze.Step(true, 90f, -90f, 90f, 90f, WholeStep, WholeStep);
            float previousYaw = gaze.Yaw, previousPitch = gaze.Pitch;
            var frames = 0;

            while (!(gaze.Yaw == 0f && gaze.Pitch == 0f) && frames < 10000)
            {
                var changed = gaze.Step(false, 0f, 0f, 90f, 90f, Smoothness, Frame);
                frames++;

                Assert.That(changed, Is.True, "frame " + frames + "（着く前に変わらないと返した）");
                Assert.That(gaze.Yaw, Is.InRange(0f, previousYaw), "frame " + frames + "（遠ざかったか行き過ぎた）" + Show(gaze));
                Assert.That(gaze.Pitch, Is.InRange(previousPitch, 0f), "frame " + frames + "（遠ざかったか行き過ぎた）" + Show(gaze));
                Assert.That(gaze.Yaw, Is.LessThan(previousYaw), "frame " + frames + "（近づかない）");
                previousYaw = gaze.Yaw;
                previousPitch = gaze.Pitch;
            }

            Assert.That(gaze.Yaw, Is.EqualTo(0f), "正面に着かない " + Show(gaze));
            Assert.That(gaze.Pitch, Is.EqualTo(0f), "正面に着かない " + Show(gaze));
            // 90 × (5/6)^n が 0.01 以下になるのは n = 50
            Assert.That(frames, Is.InRange(48, 52));

            for (var frame = 0; frame < 30; frame++)
            {
                var changed = gaze.Step(false, 0f, 0f, 90f, 90f, Smoothness, Frame);

                AssertUnchanged(gaze, changed, 0f, 0f, "着いたあと frame " + frame);
            }
        }

        [Test]
        public void Step_MovesByRemainingGapTowardStraightAhead_WhenNotTracking()
        {
            var gaze = LookingAt(8f, -6f);

            gaze.Step(false, 0f, 0f, Limit, Limit, Smoothness, 0.05f);

            AssertAngles(gaze, 4f, -3f);
        }

        [Test]
        public void Step_IgnoresTargetsAndLimits_WhenNotTracking()
        {
            var targets = new[] { (50f, -50f), (float.NaN, float.PositiveInfinity), (float.NegativeInfinity, float.MaxValue), (0f, 0f) };
            var limits = new[] { (Limit, Limit), (0f, 0f), (-1f, float.NaN), (float.PositiveInfinity, float.PositiveInfinity) };

            foreach (var (targetYaw, targetPitch) in targets)
            {
                foreach (var (yawLimit, pitchLimit) in limits)
                {
                    var because = "target (" + targetYaw + ", " + targetPitch + ") limit (" + yawLimit + ", " + pitchLimit + ")";
                    var gaze = LookingAt(8f, -6f);

                    gaze.Step(false, targetYaw, targetPitch, yawLimit, pitchLimit, Smoothness, 0.05f);

                    AssertAngles(gaze, 4f, -3f, because);
                }
            }
        }

        [Test]
        public void Step_ReturnsFalse_WhenNotTrackingFromStraightAhead()
        {
            var gaze = new EyeGaze();

            var changed = gaze.Step(false, 30f, -30f, Limit, Limit, Smoothness, Frame);

            AssertUnchanged(gaze, changed, 0f, 0f);
        }

        // ---- 目標が変わる・切り替える ----

        [Test]
        public void Step_MovesFromCurrentAnglesTowardNewTarget_WhenTargetChangesWhileTracking()
        {
            var gaze = new EyeGaze();
            gaze.Step(true, 10f, 0f, Limit, Limit, Smoothness, 0.05f);
            AssertAngles(gaze, 5f, 0f, "前の目標の途中");

            gaze.Step(true, -10f, 4f, Limit, Limit, Smoothness, 0.05f);

            // いまの (5, 0) から (-10, 4) へ半分
            AssertAngles(gaze, -2.5f, 2f);
        }

        [Test]
        public void Step_DoesNotJump_WhenSwitchingBetweenTrackingAndNotTracking()
        {
            // 追う → やめる → また追う を、上限いっぱいの目標と途中の目標で繰り返す
            var pattern = new[]
            {
                (true, 40f, -40f, 20), (false, 0f, 0f, 7), (true, 40f, -40f, 3), (false, 0f, 0f, 1),
                (true, -5f, 9f, 12), (false, 0f, 0f, 80), (true, 6f, 6f, 1), (false, 0f, 0f, 2), (true, -40f, 40f, 60),
            };
            var factor = Smoothness * Frame;
            var gaze = new EyeGaze();
            var frame = 0;

            foreach (var (active, targetYaw, targetPitch, frames) in pattern)
            {
                for (var i = 0; i < frames; i++, frame++)
                {
                    float yaw = gaze.Yaw, pitch = gaze.Pitch;
                    var goalYaw = active ? Math.Max(-Limit, Math.Min(Limit, targetYaw)) : 0f;
                    var goalPitch = active ? Math.Max(-Limit, Math.Min(Limit, targetPitch)) : 0f;

                    gaze.Step(active, targetYaw, targetPitch, Limit, Limit, Smoothness, Frame);

                    var because = "frame " + frame + " active " + active + " " + yaw + "," + pitch + " → " + Show(gaze);
                    Assert.That(Math.Abs(gaze.Yaw - yaw), Is.LessThanOrEqualTo(Math.Abs(goalYaw - yaw) * factor + EyeGaze.SnapDegrees + Tolerance), because);
                    Assert.That(Math.Abs(gaze.Pitch - pitch), Is.LessThanOrEqualTo(Math.Abs(goalPitch - pitch) * factor + EyeGaze.SnapDegrees + Tolerance), because);
                }
            }

            // 最後は 60 フレーム追うので、上限いっぱいの (-12, 12) に着いている
            Assert.That(gaze.Yaw, Is.EqualTo(-Limit), Show(gaze));
            Assert.That(gaze.Pitch, Is.EqualTo(Limit), Show(gaze));
        }

        // ---- 壊れた入力 ----

        [Test]
        public void Step_TreatsAxisTargetAsStraightAhead_WhenItIsNaNOrInfinite()
        {
            foreach (var bad in NotFinite)
            {
                var yawBad = LookingAt(8f, -6f);
                yawBad.Step(true, bad, 10f, Limit, Limit, Smoothness, 0.05f);
                AssertAngles(yawBad, 4f, 2f, "左右の目標 " + bad);

                var pitchBad = LookingAt(8f, -6f);
                pitchBad.Step(true, 10f, bad, Limit, Limit, Smoothness, 0.05f);
                AssertAngles(pitchBad, 9f, -3f, "上下の目標 " + bad);
            }
        }

        [Test]
        public void Step_TreatsTargetAsStraightAhead_WhenItIsInfiniteEvenIfLimitIsInfinite()
        {
            foreach (var bad in NotFinite)
            {
                var gaze = LookingAt(8f, -6f);

                gaze.Step(true, bad, bad, float.PositiveInfinity, float.PositiveInfinity, WholeStep, WholeStep);

                Assert.That(gaze.Yaw, Is.EqualTo(0f), "目標 " + bad + " " + Show(gaze));
                Assert.That(gaze.Pitch, Is.EqualTo(0f), "目標 " + bad + " " + Show(gaze));
            }
        }

        [Test]
        public void Step_ReturnsFalse_WhenTargetIsNaNOrInfiniteFromStraightAhead()
        {
            foreach (var bad in NotFinite)
            {
                var gaze = new EyeGaze();

                var changed = gaze.Step(true, bad, bad, Limit, Limit, Smoothness, Frame);

                AssertUnchanged(gaze, changed, 0f, 0f, "目標 " + bad);
            }
        }

        // 積が 0・負・NaN（0 × +∞ を含む）
        [TestCase(0f, Smoothness)]
        [TestCase(Frame, 0f)]
        [TestCase(-Frame, Smoothness)]
        [TestCase(Frame, -1f)]
        [TestCase(float.NegativeInfinity, Smoothness)]
        [TestCase(Frame, float.NegativeInfinity)]
        [TestCase(float.NaN, Smoothness)]
        [TestCase(Frame, float.NaN)]
        [TestCase(0f, float.PositiveInfinity)]
        [TestCase(float.PositiveInfinity, 0f)]
        public void Step_KeepsAnglesAndReturnsFalse_WhenDeltaTimeTimesSmoothnessIsNotPositive(float deltaTime, float smoothness)
        {
            foreach (var active in new[] { true, false })
            {
                var gaze = LookingAt(8f, -6f);

                var changed = gaze.Step(active, -10f, 10f, Limit, Limit, smoothness, deltaTime);

                AssertUnchanged(gaze, changed, 8f, -6f, "active " + active);
            }
        }

        [Test]
        public void Step_KeepsAnglesFinite_WhenTargetsSwingBetweenFloatExtremesWithoutLimit()
        {
            // 上限を切らない（+∞・float の最大）とき、端から逆の端への差は float に収まらない
            foreach (var limit in new[] { float.PositiveInfinity, float.MaxValue })
            {
                var gaze = new EyeGaze();
                var targets = new[] { float.MaxValue, -float.MaxValue, float.MaxValue, -float.MaxValue, 0f };
                for (var i = 0; i < targets.Length; i++)
                {
                    foreach (var factor in new[] { 0.5f, 1f, 0.25f })
                    {
                        var target = targets[i];
                        gaze.Step(true, target, -target, limit, limit, factor, 1f);

                        var because = "limit " + limit + " target " + target + " factor " + factor + " " + Show(gaze);
                        Assert.That(float.IsNaN(gaze.Yaw) || float.IsInfinity(gaze.Yaw), Is.False, because);
                        Assert.That(float.IsNaN(gaze.Pitch) || float.IsInfinity(gaze.Pitch), Is.False, because);
                    }

                    // 係数 1 のフレームを通ったので、端の目標ちょうどに着いている
                    Assert.That(gaze.Yaw, Is.EqualTo(targets[i]), "limit " + limit + " " + Show(gaze));
                    Assert.That(gaze.Pitch, Is.EqualTo(-targets[i]), "limit " + limit + " " + Show(gaze));
                }

                ReturnUntilFront(gaze, "limit " + limit);
            }
        }

        // ---- 性質（ランダムな入力の列） ----

        private static readonly float[] AnyTargets =
        {
            0f, 5f, -7.5f, 12f, -12f, 45f, -200f, 1e-3f, float.Epsilon, -float.Epsilon,
            float.MaxValue, -float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity,
        };

        private static readonly float[] AnyLimits =
        {
            0f, -0f, 12f, 30f, 90f, 1e-3f, float.Epsilon, -5f, -float.Epsilon,
            float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity,
        };

        private static readonly float[] AnySmoothness =
        {
            1f, 10f, 20f, 0f, -1f, 1e-3f, float.Epsilon, float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity,
        };

        private static readonly float[] AnyDeltaTimes =
        {
            1f / 240f, Frame, 1f / 30f, 0.1f, 0f, -Frame, 10f, 1e-6f, float.Epsilon,
            float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity,
        };

        private static float Pick(Random random, float[] values)
        {
            return values[random.Next(values.Length)];
        }

        /// <summary>有効な上限: 負・NaN は 0、+∞ は切らない。</summary>
        private static double EffectiveLimit(float limit)
        {
            return limit >= 0f ? limit : 0.0;
        }

        private static void AssertWithin(float value, double bound, string because)
        {
            // 掛け算と足し算の丸めで最後の桁が上限をわずかに越えうるので、相対 1e-6 まで許す
            Assert.That(Math.Abs((double)value), Is.LessThanOrEqualTo(bound * (1.0 + 1e-6)), because);
        }

        [Test]
        public void Step_KeepsAnglesFiniteAndWithinBounds_ForRandomInputSequences()
        {
            var steps = 0;
            var moved = 0;
            for (var seed = 0; seed < 300; seed++)
            {
                var random = new Random(seed);
                var gaze = new EyeGaze();
                var log = new List<string>();

                for (var step = 0; step < 300; step++)
                {
                    var active = random.Next(4) != 0;
                    var targetYaw = Pick(random, AnyTargets);
                    var targetPitch = Pick(random, AnyTargets);
                    var yawLimit = Pick(random, AnyLimits);
                    var pitchLimit = Pick(random, AnyLimits);
                    var smoothness = Pick(random, AnySmoothness);
                    var deltaTime = Pick(random, AnyDeltaTimes);
                    float yaw = gaze.Yaw, pitch = gaze.Pitch;
                    log.Add((active ? "track" : "front") + "(" + targetYaw + "," + targetPitch + "|" + yawLimit + "," + pitchLimit + "|" + smoothness + "," + deltaTime + ")");
                    var changed = gaze.Step(active, targetYaw, targetPitch, yawLimit, pitchLimit, smoothness, deltaTime);
                    var because = "seed " + seed + " step " + step + " " + yaw.ToString("R") + "," + pitch.ToString("R") + " → " + Show(gaze)
                        + " log: " + string.Join(" ", log.Skip(Math.Max(0, log.Count - 8)));
                    steps++;
                    if (changed)
                    {
                        moved++;
                    }

                    Assert.That(float.IsNaN(gaze.Yaw) || float.IsInfinity(gaze.Yaw), Is.False, because + "（yaw が有限でない）");
                    Assert.That(float.IsNaN(gaze.Pitch) || float.IsInfinity(gaze.Pitch), Is.False, because + "（pitch が有限でない）");
                    Assert.That(changed, Is.EqualTo(gaze.Yaw != yaw || gaze.Pitch != pitch), because + "（戻り値が実際の変化と合わない）");

                    if (active)
                    {
                        AssertWithin(gaze.Yaw, Math.Max(EffectiveLimit(yawLimit), Math.Abs((double)yaw)), because + "（yaw が上限と前の値の大きい方を越えた）");
                        AssertWithin(gaze.Pitch, Math.Max(EffectiveLimit(pitchLimit), Math.Abs((double)pitch)), because + "（pitch が上限と前の値の大きい方を越えた）");
                    }
                    else
                    {
                        // 正面へ寄るだけで、遠ざかりも行き過ぎもしない
                        AssertWithin(gaze.Yaw, Math.Abs((double)yaw), because + "（正面から遠ざかった）");
                        AssertWithin(gaze.Pitch, Math.Abs((double)pitch), because + "（正面から遠ざかった）");
                        Assert.That((double)gaze.Yaw * yaw, Is.GreaterThanOrEqualTo(0.0), because + "（yaw が正面を越えた）");
                        Assert.That((double)gaze.Pitch * pitch, Is.GreaterThanOrEqualTo(0.0), because + "（pitch が正面を越えた）");
                    }
                }

                // どこからでも、やめれば有限のフレームで正面に着き、そのあとは変わらない
                ReturnUntilFront(gaze, "seed " + seed);
                var after = gaze.Step(false, 0f, 0f, Limit, Limit, Smoothness, Frame);
                AssertUnchanged(gaze, after, 0f, 0f, "seed " + seed + " 着いたあと");
            }

            Assert.That(steps, Is.EqualTo(300 * 300));
            // 入力の列が目を実際に動かしていること（動かない列だけでは性質を確かめたことにならない）
            Assert.That(moved, Is.GreaterThan(steps / 10), "動いたフレーム " + moved);
        }
    }
}
