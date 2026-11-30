using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 下半身の重みの係数（LowerBodyFade）と、タグのモーション（MotionFade と組み合わせた写し方）。
    /// 係数は、写す範囲が全身のとき 1 へ 0.25 秒、そうでないとき 0 へ 0.15 秒で動く。1 回の Advance で進める時間は 1/15 秒までで、
    /// 負・NaN・無限大は 0 として扱う。
    /// タグのモーションは MotionPlayer と同じ組み合わせで確かめる: 毎フレーム MotionFade を「写す範囲がなしでない」を canPlay にして進め、
    /// LowerBodyFade を写す範囲で進めて、上半身の重み = MotionFade.Weight、下半身の重み = MotionFade.Weight × 係数 で写す。
    /// 係数の初めの値は決めていないので、各テストは先に写す範囲を決めて落ち着かせてから確かめる。
    /// </summary>
    public class LowerBodyFadeTests
    {
        private const float Frame = 1f / 60f;
        private const float LeaveSeconds = 0.15f;
        private const float EnterSeconds = 0.25f;
        private const float MaxDelta = 1f / 15f;
        private const float Tolerance = 1e-4f;

        private static float Clamped(float delta)
        {
            if (!(delta > 0f) || float.IsInfinity(delta))
            {
                return 0f;
            }

            return Math.Min(delta, MaxDelta);
        }

        private static void Run(LowerBodyFade fade, BodyReach reach, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                fade.Advance(Frame, reach);
            }
        }

        /// <summary>写す範囲で 0.5 秒進めて落ち着かせた係数（全身なら 1、そうでなければ 0）。</summary>
        private static LowerBodyFade Settled(BodyReach reach)
        {
            var fade = new LowerBodyFade();
            Run(fade, reach, 30);
            Assert.That(fade.Weight, Is.EqualTo(reach == BodyReach.Full ? 1f : 0f), "前提: 係数が落ち着いた（" + reach + "）");
            return fade;
        }

        // ---- 係数の動き ----

        /// <summary>写す範囲が全身から外れる（上半身・なし）と、係数は 1 から 0.15 秒で 0 になる。</summary>
        [TestCase(BodyReach.Upper)]
        [TestCase(BodyReach.None)]
        public void Advance_LowersTheFactorToZeroOverPoint15Seconds_WhenReachIsNotFull(BodyReach reach)
        {
            var fade = Settled(BodyReach.Full);

            Run(fade, reach, 6);
            Assert.That(fade.Weight, Is.EqualTo(1f - 6f / 9f).Within(Tolerance), "0.1 秒で 1/3 まで");

            Run(fade, reach, 3);
            Assert.That(fade.Weight, Is.EqualTo(0f).Within(Tolerance), "0.15 秒で 0");

            Run(fade, reach, 1);
            Assert.That(fade.Weight, Is.EqualTo(0f), "0 で止まる");
        }

        /// <summary>写す範囲が全身になると、係数は 0 から 0.25 秒で 1 になる。</summary>
        [TestCase(BodyReach.Upper)]
        [TestCase(BodyReach.None)]
        public void Advance_RaisesTheFactorToOneOverPoint25Seconds_WhenReachBecomesFull(BodyReach from)
        {
            var fade = Settled(from);

            Run(fade, BodyReach.Full, 6);
            Assert.That(fade.Weight, Is.EqualTo(6f / 15f).Within(Tolerance), "0.1 秒で 0.4 まで");

            Run(fade, BodyReach.Full, 9);
            Assert.That(fade.Weight, Is.EqualTo(1f).Within(Tolerance), "0.25 秒で 1");

            Run(fade, BodyReach.Full, 1);
            Assert.That(fade.Weight, Is.EqualTo(1f), "1 で止まる");
        }

        /// <summary>1 回の Advance で進める時間は 1/15 秒までで、それより長い時間を渡しても 1/15 秒ぶんしか動かない。</summary>
        [TestCase(0.2f)]
        [TestCase(1f)]
        [TestCase(1000f)]
        public void Advance_MovesTheFactorByAtMostOneFifteenthOfASecond(float delta)
        {
            var leaving = Settled(BodyReach.Full);
            leaving.Advance(delta, BodyReach.Upper);
            Assert.That(leaving.Weight, Is.EqualTo(1f - MaxDelta / LeaveSeconds).Within(Tolerance), "外れるとき delta " + delta);

            var entering = Settled(BodyReach.Upper);
            entering.Advance(delta, BodyReach.Full);
            Assert.That(entering.Weight, Is.EqualTo(MaxDelta / EnterSeconds).Within(Tolerance), "戻るとき delta " + delta);
        }

        /// <summary>進める時間が 0・負・NaN・無限大のときは、0 秒として扱い、係数を動かさない。</summary>
        [TestCase(0f)]
        [TestCase(-0.1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Advance_DoesNotMoveTheFactor_WhenDeltaIsZeroNegativeNaNOrInfinite(float delta)
        {
            var leaving = Settled(BodyReach.Full);
            leaving.Advance(delta, BodyReach.Upper);
            Assert.That(leaving.Weight, Is.EqualTo(1f), "外れるとき delta " + delta);

            var entering = Settled(BodyReach.Upper);
            entering.Advance(delta, BodyReach.Full);
            Assert.That(entering.Weight, Is.EqualTo(0f), "戻るとき delta " + delta);
        }

        /// <summary>
        /// 写す範囲がどの順でどう変わっても（1 フレームごとの切り替えを含む）、係数は 0〜1 の有限の値で、
        /// 1 回に「進めた時間 ÷ 0.15 秒」を超えて変わらず、0 より大きいのは全身のときと全身から外れてから 0.15 秒以内だけである。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(20261130)]
        public void Advance_KeepsTheFactorBoundedAndAboveZeroOnlyNearFull_ForRandomReaches(int seed)
        {
            var random = new Random(seed);
            var fade = Settled(BodyReach.Full);
            var reach = BodyReach.Full;
            double sinceFull = 0;
            var flicker = 0;
            var sawPositiveAwayFromFull = false;

            for (var i = 0; i < 30000; i++)
            {
                if (flicker > 0 || random.NextDouble() < 0.01)
                {
                    reach = (BodyReach)random.Next(3);
                    flicker = Math.Max(0, flicker - 1);
                }

                if (random.NextDouble() < 0.002)
                {
                    flicker = 30;
                }

                var delta = RandomDelta(random);
                var before = fade.Weight;
                fade.Advance(delta, reach);
                var step = Clamped(delta);
                sinceFull = reach == BodyReach.Full ? 0 : sinceFull + step;

                var because = "seed " + seed + " i=" + i + " reach " + reach + " delta " + delta + " 前 " + before + " 後 " + fade.Weight;
                Assert.That(float.IsNaN(fade.Weight) || float.IsInfinity(fade.Weight), Is.False, because);
                Assert.That(fade.Weight, Is.InRange(0f, 1f), because);
                Assert.That(Math.Abs(fade.Weight - before), Is.LessThanOrEqualTo(step / LeaveSeconds + 1e-5f), because + "（変化が速すぎる）");
                if (fade.Weight > 0f && reach != BodyReach.Full)
                {
                    sawPositiveAwayFromFull = true;
                    Assert.That(sinceFull, Is.LessThanOrEqualTo(LeaveSeconds + Tolerance), because + "（全身から外れて 0.15 秒を過ぎても下半身が残る）");
                }
            }

            Assert.That(sawPositiveAwayFromFull, Is.True, "seed " + seed + ": 全身から外れた直後のフレームが 1 つも無い（乱数の組み立てを見直す）");
        }

        private static float RandomDelta(Random random)
        {
            var roll = random.NextDouble();
            if (roll < 0.80)
            {
                return Frame;
            }

            if (roll < 0.90)
            {
                return (float)(random.NextDouble() * 0.2);
            }

            var odd = new[] { 0f, -0.05f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0.5f };
            return odd[random.Next(odd.Length)];
        }

        // ---- タグのモーション ----

        /// <summary>MotionPlayer と同じ組み合わせ: MotionFade は「写す範囲がなしでない」で進め、係数は写す範囲で進める。</summary>
        private sealed class TagMotion
        {
            public readonly MotionFade Fade = new MotionFade();
            public readonly LowerBodyFade Lower = new LowerBodyFade();
            public BodyReach Reach = BodyReach.Full;

            public float UpperWeight
            {
                get { return Fade.Weight; }
            }

            public float LowerWeight
            {
                get { return Fade.Weight * Lower.Weight; }
            }

            public void Step(float delta)
            {
                Fade.Advance(delta, Reach != BodyReach.None);
                Lower.Advance(delta, Reach);
            }

            public void Run(int frames, Action<int> eachFrame = null)
            {
                for (var i = 0; i < frames; i++)
                {
                    Step(Frame);
                    if (eachFrame != null)
                    {
                        eachFrame(i);
                    }
                }
            }
        }

        /// <summary>写す範囲で 0.5 秒進めて、係数を落ち着かせたもの（モーションはまだ無い）。</summary>
        private static TagMotion SettledMotion(BodyReach reach)
        {
            var motion = new TagMotion { Reach = reach };
            motion.Run(30);
            Assert.That(motion.Lower.Weight, Is.EqualTo(reach == BodyReach.Full ? 1f : 0f), "前提: 係数が落ち着いた（" + reach + "）");
            return motion;
        }

        /// <summary>写す範囲が上半身の間に受けたタグのモーションは再生され、下半身の重みの係数は 0 になる。</summary>
        [Test]
        public void TagMotion_PlaysWithFactorZero_WhenReceivedWhileReachIsUpper()
        {
            var motion = SettledMotion(BodyReach.Upper);
            var standing = new MotionFade();
            motion.Fade.Play(1, 2f);
            standing.Play(1, 2f);

            motion.Run(60, i =>
            {
                standing.Advance(Frame, true);
                var because = "frame " + i + " weight " + motion.Fade.Weight;
                Assert.That(motion.Fade.IsActive, Is.True, because + "（再生が止まった）");
                Assert.That(motion.Fade.Weight, Is.EqualTo(standing.Weight).Within(1e-6f), because + "（立っているときと同じ重みで再生されるはず）");
                Assert.That(motion.Lower.Weight, Is.EqualTo(0f), because + "（係数）");
                Assert.That(motion.LowerWeight, Is.EqualTo(0f), because + "（下半身の重み）");
            });

            Assert.That(motion.UpperWeight, Is.EqualTo(1f).Within(Tolerance), "1 秒で上半身の重みは 1");
        }

        /// <summary>保持（hold_at）するタグのモーションを上半身の間に受けても、保持したまま再生が続き、係数は 0 のままになる。</summary>
        [Test]
        public void TagMotion_HoldsWithFactorZero_WhenAHeldMotionIsReceivedWhileReachIsUpper()
        {
            var motion = SettledMotion(BodyReach.Upper);
            motion.Fade.Play(1, 2f, 0.5f);

            motion.Run(300);

            Assert.That(motion.Fade.IsActive, Is.True, "保持が続く");
            Assert.That(motion.Fade.Time, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(motion.UpperWeight, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(motion.LowerWeight, Is.EqualTo(0f));
        }

        /// <summary>再生中に写す範囲が全身から上半身に変わっても再生は続き、下半身の重みの係数が 0.15 秒で 0 になる。</summary>
        [Test]
        public void TagMotion_KeepsPlayingAndLowersTheFactorOverPoint15Seconds_WhenReachChangesFromFullToUpper()
        {
            var motion = SettledMotion(BodyReach.Full);
            var standing = new MotionFade();
            motion.Fade.Play(1, 3f);
            standing.Play(1, 3f);
            motion.Run(30, i => standing.Advance(Frame, true));
            Assert.That(motion.LowerWeight, Is.EqualTo(1f).Within(Tolerance), "前提: 全身で再生中");

            motion.Reach = BodyReach.Upper;
            motion.Run(60, i =>
            {
                standing.Advance(Frame, true);
                var because = "上半身になって frame " + i;
                Assert.That(motion.Fade.IsActive, Is.True, because + "（再生が止まった）");
                Assert.That(motion.Fade.Weight, Is.EqualTo(standing.Weight).Within(1e-6f), because + "（上半身の重みが変わった）");
                Assert.That(motion.Fade.Time, Is.EqualTo(standing.Time).Within(1e-6f), because + "（時刻）");
                if (i == 5)
                {
                    Assert.That(motion.Lower.Weight, Is.EqualTo(1f / 3f).Within(Tolerance), because + "（0.1 秒で係数は 1/3）");
                }

                if (i >= 8)
                {
                    Assert.That(motion.Lower.Weight, Is.EqualTo(0f).Within(Tolerance), because + "（0.15 秒で係数は 0）");
                }
            });
        }

        /// <summary>再生中に写す範囲がなしになると、今までどおり 0.15 秒で止まる（全身からでも上半身からでも）。</summary>
        [TestCase(BodyReach.Full)]
        [TestCase(BodyReach.Upper)]
        public void TagMotion_StopsOverPoint15Seconds_WhenReachBecomesNone(BodyReach from)
        {
            var motion = SettledMotion(from);
            motion.Fade.Play(1, 3f);
            motion.Run(30);
            Assert.That(motion.UpperWeight, Is.EqualTo(1f).Within(Tolerance), "前提: 再生中");

            motion.Reach = BodyReach.None;
            motion.Run(6);
            Assert.That(motion.Fade.IsActive, Is.True, "0.1 秒ではまだ止まり終えていない");
            Assert.That(motion.UpperWeight, Is.EqualTo(1f / 3f).Within(Tolerance), "0.1 秒で 1/3 まで");
            Assert.That(motion.LowerWeight, Is.LessThanOrEqualTo(motion.UpperWeight));

            motion.Run(4);
            Assert.That(motion.Fade.IsActive, Is.False, "0.15 秒過ぎに止まる");
            Assert.That(motion.UpperWeight, Is.EqualTo(0f));
            Assert.That(motion.LowerWeight, Is.EqualTo(0f));
        }

        /// <summary>
        /// タグのモーションの受け取り・保持・止める・次が来ることと写す範囲の変化がどの順で来ても、
        /// 下半身の重みが 0 より大きいのは、写す範囲が全身のときと全身から外れてから 0.15 秒以内だけで、
        /// 写す範囲がなしでない間に受けたモーションは、なしにならない限り立っているときと同じ重みで再生される。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(20261130)]
        public void TagMotion_MovesTheLowerBodyOnlyNearFullAndPlaysLikeStanding_ForRandomOperations(int seed)
        {
            var random = new Random(seed);
            var motion = SettledMotion(BodyReach.Full);
            var standing = new MotionFade();
            double sinceFull = 0;

            // A step with reach None stops the subject but not the reference; they agree again once both have ended.
            var diverged = false;
            var compared = 0;
            var playedAwayFromFull = 0;
            long token = 1;

            for (var i = 0; i < 30000; i++)
            {
                if (!motion.Fade.IsActive && !standing.IsActive)
                {
                    diverged = false;
                }

                var roll = random.NextDouble();
                if (roll < 0.004)
                {
                    token++;
                    var length = 0.5f + (float)random.NextDouble() * 3f;
                    float? holdAt = random.NextDouble() < 0.3 ? (float?)(length * 0.5f) : null;
                    motion.Fade.Play(token, length, holdAt);
                    standing.Play(token, length, holdAt);
                }
                else if (roll < 0.006)
                {
                    motion.Fade.Stop();
                    standing.Stop();
                }

                // Every 500 frames, 20 frames in a row may each change the reach.
                if (random.NextDouble() < (i % 500 < 20 ? 1.0 : 0.01))
                {
                    motion.Reach = (BodyReach)random.Next(3);
                }

                if (motion.Reach == BodyReach.None)
                {
                    diverged = true;
                }

                var delta = RandomDelta(random);
                motion.Step(delta);
                standing.Advance(delta, true);
                var step = Clamped(delta);
                sinceFull = motion.Reach == BodyReach.Full ? 0 : sinceFull + step;

                var because = "seed " + seed + " i=" + i + " reach " + motion.Reach + " delta " + delta + " weight " + motion.UpperWeight + " factor " + motion.Lower.Weight;
                Assert.That(motion.LowerWeight, Is.InRange(0f, 1f), because);
                if (motion.LowerWeight > 0f && motion.Reach != BodyReach.Full)
                {
                    Assert.That(sinceFull, Is.LessThanOrEqualTo(LeaveSeconds + Tolerance), because + "（全身から外れて 0.15 秒を過ぎても下半身が動く）");
                }

                if (motion.Reach == BodyReach.Upper && motion.UpperWeight > 0f)
                {
                    playedAwayFromFull++;
                }

                if (!diverged)
                {
                    Assert.That(motion.Fade.IsActive, Is.EqualTo(standing.IsActive), because + "（立っているときと再生の有無が違う）");
                    Assert.That(motion.Fade.Weight, Is.EqualTo(standing.Weight).Within(1e-6f), because + "（立っているときと重みが違う）");
                    compared++;
                }
            }

            Assert.That(playedAwayFromFull, Is.GreaterThan(0), "seed " + seed + ": 上半身で再生したフレームが 1 つも無い（乱数の組み立てを見直す）");
            Assert.That(compared, Is.GreaterThan(1000), "seed " + seed + ": 立っているときと比べたフレームが少ない（乱数の組み立てを見直す）");
        }
    }
}
