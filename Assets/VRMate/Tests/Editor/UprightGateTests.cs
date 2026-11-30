using System;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 腰が起きているかどうかの判定（UprightGate）。毎フレーム、腰の傾き（腰の骨から背骨の骨への向きと真上との角度、度）を Update に渡す。
    /// 判定には幅があり、起きている判定のときは 45° を超えたら倒れている判定に、倒れている判定のときは 35° を下回ったら起きている判定に変わる。
    /// 35° 以上 45° 以下の間は前の判定を保つ。最初の測定だけは、その中ほどの 40° 未満なら起きている判定になる。
    /// NaN・無限大（正負とも）は測れない値として倒れている判定にし、それが次からの「前の判定」になる。
    /// 角度は 0〜180° で測られる値なので、負の有限の値は 35° を下回る側（起きている側）として扱い、180° を超える有限の値は 45° を超える側として扱う。
    /// </summary>
    public class UprightGateTests
    {
        /// <summary>a の次に大きい float。境界ちょうどのすぐ外側を作る。</summary>
        private static float NextUp(float a)
        {
            return BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(a) + 1);
        }

        /// <summary>a の次に小さい float（a は正の値）。</summary>
        private static float NextDown(float a)
        {
            return BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(a) - 1);
        }

        /// <summary>最初の測定で起きている判定にしたもの。</summary>
        private static UprightGate Upright()
        {
            var gate = new UprightGate();
            gate.Update(0f);
            Assert.That(gate.IsUpright, Is.True, "前提: 起きている判定");
            return gate;
        }

        /// <summary>最初の測定で倒れている判定にしたもの。</summary>
        private static UprightGate Lying()
        {
            var gate = new UprightGate();
            gate.Update(90f);
            Assert.That(gate.IsUpright, Is.False, "前提: 倒れている判定");
            return gate;
        }

        // ---- しきい値 ----

        /// <summary>倒れる側のしきい値は 45°、起きる側のしきい値は 35° である。</summary>
        [Test]
        public void Thresholds_Are45DegreesToFallAnd35DegreesToRise()
        {
            Assert.That(UprightGate.FallDegrees, Is.EqualTo(45f));
            Assert.That(UprightGate.RiseDegrees, Is.EqualTo(35f));
        }

        // ---- 最初の測定 ----

        /// <summary>まだ一度も測っていないときは、起きている判定ではない。</summary>
        [Test]
        public void IsUpright_IsFalse_BeforeTheFirstMeasurement()
        {
            Assert.That(new UprightGate().IsUpright, Is.False);
        }

        /// <summary>最初の測定では、腰の傾きが 40° 未満なら起きている判定になる。</summary>
        [TestCase(0f)]
        [TestCase(20f)]
        [TestCase(35f)]
        [TestCase(39.9f)]
        [TestCase(-10f)]
        public void FirstUpdate_IsUpright_WhenTheTiltIsBelow40Degrees(float tilt)
        {
            var gate = new UprightGate();

            var result = gate.Update(tilt);

            Assert.That(result, Is.True, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.True, "IsUpright tilt " + tilt);
        }

        /// <summary>最初の測定では、40° のすぐ下でも起きている判定になる。</summary>
        [Test]
        public void FirstUpdate_IsUpright_WhenTheTiltIsJustBelow40Degrees()
        {
            var gate = new UprightGate();

            Assert.That(gate.Update(NextDown(40f)), Is.True);
            Assert.That(gate.IsUpright, Is.True);
        }

        /// <summary>最初の測定では、腰の傾きが 40° 以上なら倒れている判定になる。</summary>
        [TestCase(40f)]
        [TestCase(40.1f)]
        [TestCase(45f)]
        [TestCase(90f)]
        [TestCase(180f)]
        [TestCase(200f)]
        public void FirstUpdate_IsLying_WhenTheTiltIs40DegreesOrMore(float tilt)
        {
            var gate = new UprightGate();

            var result = gate.Update(tilt);

            Assert.That(result, Is.False, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.False, "IsUpright tilt " + tilt);
        }

        // ---- 起きている → 倒れている ----

        /// <summary>起きている判定のとき、腰の傾きが 45° を超えると、倒れている判定になる。</summary>
        [TestCase(45.5f)]
        [TestCase(60f)]
        [TestCase(90f)]
        [TestCase(180f)]
        [TestCase(270f)]
        public void Update_FallsToLying_WhenUprightAndTheTiltGoesAbove45Degrees(float tilt)
        {
            var gate = Upright();

            var result = gate.Update(tilt);

            Assert.That(result, Is.False, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.False, "IsUpright tilt " + tilt);
        }

        /// <summary>起きている判定のとき、腰の傾きが 45° のすぐ上になれば、倒れている判定になる。</summary>
        [Test]
        public void Update_FallsToLying_WhenUprightAndTheTiltIsJustAbove45Degrees()
        {
            var gate = Upright();

            Assert.That(gate.Update(NextUp(45f)), Is.False);
            Assert.That(gate.IsUpright, Is.False);
        }

        // ---- 倒れている → 起きている ----

        /// <summary>倒れている判定のとき、腰の傾きが 35° を下回ると、起きている判定になる。</summary>
        [TestCase(34.5f)]
        [TestCase(20f)]
        [TestCase(0f)]
        [TestCase(-5f)]
        [TestCase(-180f)]
        public void Update_RisesToUpright_WhenLyingAndTheTiltGoesBelow35Degrees(float tilt)
        {
            var gate = Lying();

            var result = gate.Update(tilt);

            Assert.That(result, Is.True, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.True, "IsUpright tilt " + tilt);
        }

        /// <summary>倒れている判定のとき、腰の傾きが 35° のすぐ下になれば、起きている判定になる。</summary>
        [Test]
        public void Update_RisesToUpright_WhenLyingAndTheTiltIsJustBelow35Degrees()
        {
            var gate = Lying();

            Assert.That(gate.Update(NextDown(35f)), Is.True);
            Assert.That(gate.IsUpright, Is.True);
        }

        // ---- 35° 以上 45° 以下 ----

        /// <summary>腰の傾きが 35° 以上 45° 以下の間は、起きている判定のまま変わらない。</summary>
        [Test]
        public void Update_StaysUpright_WhileTheTiltIsBetween35And45Degrees()
        {
            var gate = Upright();

            foreach (var tilt in new[] { 35f, 45f, 40f, 44.9f, 36f, 45f, NextUp(35f), NextDown(45f) })
            {
                Assert.That(gate.Update(tilt), Is.True, "戻り値 tilt " + tilt);
                Assert.That(gate.IsUpright, Is.True, "IsUpright tilt " + tilt);
            }
        }

        /// <summary>腰の傾きが 35° 以上 45° 以下の間は、倒れている判定のまま変わらない。</summary>
        [Test]
        public void Update_StaysLying_WhileTheTiltIsBetween35And45Degrees()
        {
            var gate = Lying();

            foreach (var tilt in new[] { 45f, 35f, 40f, 35.1f, 44f, 35f, NextUp(35f), NextDown(45f) })
            {
                Assert.That(gate.Update(tilt), Is.False, "戻り値 tilt " + tilt);
                Assert.That(gate.IsUpright, Is.False, "IsUpright tilt " + tilt);
            }
        }

        /// <summary>最初の測定で決まった判定も、35° 以上 45° 以下の間はそのまま保たれる（38° で始まれば起きている、42° で始まれば倒れている）。</summary>
        [TestCase(38f, 44f, true)]
        [TestCase(38f, 45f, true)]
        [TestCase(42f, 36f, false)]
        [TestCase(42f, 35f, false)]
        public void Update_KeepsTheFirstJudgement_WhileTheTiltStaysBetween35And45Degrees(float first, float next, bool expected)
        {
            var gate = new UprightGate();
            Assert.That(gate.Update(first), Is.EqualTo(expected), "前提: 最初の測定 " + first);

            Assert.That(gate.Update(next), Is.EqualTo(expected), first + "° のあと " + next + "°");
            Assert.That(gate.IsUpright, Is.EqualTo(expected));
        }

        // ---- 行き来する列 ----

        /// <summary>腰の傾きが 1 フレームごとに 35° の下と 45° の上を行き来すると、判定もフレームごとに入れ替わる。</summary>
        [Test]
        public void Update_FlipsEveryFrame_WhenTheTiltCrossesBothThresholdsEveryFrame()
        {
            var gate = Upright();

            for (var i = 0; i < 20; i++)
            {
                var tilt = i % 2 == 0 ? NextUp(45f) : NextDown(35f);
                var expected = i % 2 != 0;
                Assert.That(gate.Update(tilt), Is.EqualTo(expected), "frame " + i + " tilt " + tilt);
                Assert.That(gate.IsUpright, Is.EqualTo(expected), "frame " + i);
            }
        }

        /// <summary>腰の傾きが 35° と 45° の内側で前後にゆれても、判定はちらつかない。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Update_DoesNotFlicker_WhenTheTiltSwaysInside35To45Degrees(bool startUpright)
        {
            var gate = startUpright ? Upright() : Lying();

            for (var i = 0; i < 60; i++)
            {
                var tilt = i % 2 == 0 ? 36f : 44f;
                Assert.That(gate.Update(tilt), Is.EqualTo(startUpright), "frame " + i + " tilt " + tilt);
            }
        }

        /// <summary>腰の傾きが 35° の前後だけを行き来すると、倒れている判定から起きている判定に変わり、そのあとは起きている判定のままになる。</summary>
        [Test]
        public void Update_RisesOnceAndStays_WhenTheTiltSwaysAround35Degrees()
        {
            var gate = Lying();

            Assert.That(gate.Update(36f), Is.False, "36°");
            Assert.That(gate.Update(34f), Is.True, "34°");
            Assert.That(gate.Update(36f), Is.True, "36°");
            Assert.That(gate.Update(34f), Is.True, "34°");
            Assert.That(gate.Update(35f), Is.True, "35°");
        }

        /// <summary>腰の傾きが 45° の前後だけを行き来すると、起きている判定から倒れている判定に変わり、そのあとは倒れている判定のままになる。</summary>
        [Test]
        public void Update_FallsOnceAndStays_WhenTheTiltSwaysAround45Degrees()
        {
            var gate = Upright();

            Assert.That(gate.Update(44f), Is.True, "44°");
            Assert.That(gate.Update(46f), Is.False, "46°");
            Assert.That(gate.Update(44f), Is.False, "44°");
            Assert.That(gate.Update(46f), Is.False, "46°");
            Assert.That(gate.Update(45f), Is.False, "45°");
        }

        // ---- 測れない値 ----

        /// <summary>腰の傾きが NaN・無限大のときは、起きている判定からでも倒れている判定になる。</summary>
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Update_IsLying_WhenUprightAndTheTiltIsNaNOrInfinite(float tilt)
        {
            var gate = Upright();

            Assert.That(gate.Update(tilt), Is.False, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.False, "IsUpright tilt " + tilt);
        }

        /// <summary>腰の傾きが NaN・無限大のときは、倒れている判定のまま変わらない。</summary>
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Update_StaysLying_WhenLyingAndTheTiltIsNaNOrInfinite(float tilt)
        {
            var gate = Lying();

            Assert.That(gate.Update(tilt), Is.False, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.False, "IsUpright tilt " + tilt);
        }

        /// <summary>最初の測定で腰の傾きが NaN・無限大のときは、倒れている判定になる。</summary>
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void FirstUpdate_IsLying_WhenTheTiltIsNaNOrInfinite(float tilt)
        {
            var gate = new UprightGate();

            Assert.That(gate.Update(tilt), Is.False, "戻り値 tilt " + tilt);
            Assert.That(gate.IsUpright, Is.False, "IsUpright tilt " + tilt);
        }

        /// <summary>NaN・無限大で倒れている判定になったあとは、35° 以上 45° 以下の間は倒れている判定のままで、35° を下回ると起きている判定になる。</summary>
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Update_KeepsLyingAfterAnUnmeasurableTilt_UntilTheTiltGoesBelow35Degrees(float unmeasurable)
        {
            var gate = Upright();
            gate.Update(unmeasurable);

            Assert.That(gate.Update(38f), Is.False, "38°");
            Assert.That(gate.Update(35f), Is.False, "35°");
            Assert.That(gate.Update(34f), Is.True, "34°");
        }

        /// <summary>最初の測定が NaN・無限大でも、次に 35° 以上 45° 以下を受けたときは倒れている判定のままになる（最初の測定の 40° の決まりを二度使わない）。</summary>
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void Update_KeepsLying_WhenTheFirstTiltWasUnmeasurableAndTheNextIsBetween35And45Degrees(float unmeasurable)
        {
            var gate = new UprightGate();
            gate.Update(unmeasurable);

            Assert.That(gate.Update(36f), Is.False, "36°");
            Assert.That(gate.IsUpright, Is.False);
        }

        // ---- 任意の列 ----

        /// <summary>
        /// 腰の傾きがどんな列で来ても（35°・45° の付近・0〜200°・負・NaN・無限大を混ぜる）、
        /// 2 回目以降の判定は、35° を下回る値を受けたフレームでだけ起きている判定に変わり、45° を超える値か測れない値を受けたフレームでだけ倒れている判定に変わり、
        /// 35° 以上 45° 以下を受けたフレームでは変わらない。Update の戻り値はいつも IsUpright と同じである。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(20261130)]
        public void Update_ChangesOnlyAcrossTheThresholds_ForRandomTilts(int seed)
        {
            var random = new Random(seed);
            var gate = new UprightGate();
            var rises = 0;
            var falls = 0;
            var heldUpright = 0;
            var heldLying = 0;

            gate.Update(RandomTilt(random));

            for (var i = 0; i < 20000; i++)
            {
                var tilt = RandomTilt(random);
                var before = gate.IsUpright;

                var result = gate.Update(tilt);

                var because = "seed " + seed + " i=" + i + " tilt " + tilt + " 前 " + before + " 後 " + gate.IsUpright;
                Assert.That(result, Is.EqualTo(gate.IsUpright), because + "（戻り値と IsUpright が違う）");

                bool expected;
                if (float.IsNaN(tilt) || float.IsInfinity(tilt) || tilt > 45f)
                {
                    expected = false;
                }
                else if (tilt < 35f)
                {
                    expected = true;
                }
                else
                {
                    expected = before;
                }

                Assert.That(gate.IsUpright, Is.EqualTo(expected), because);

                if (!before && gate.IsUpright)
                {
                    rises++;
                }
                else if (before && !gate.IsUpright)
                {
                    falls++;
                }
                else if (tilt >= 35f && tilt <= 45f)
                {
                    if (before)
                    {
                        heldUpright++;
                    }
                    else
                    {
                        heldLying++;
                    }
                }
            }

            var summary = "seed " + seed + ": rises " + rises + " falls " + falls + " held upright " + heldUpright + " held lying " + heldLying + "（乱数の組み立てを見直す）";
            Assert.That(rises, Is.GreaterThan(100), summary);
            Assert.That(falls, Is.GreaterThan(100), summary);
            Assert.That(heldUpright, Is.GreaterThan(100), summary);
            Assert.That(heldLying, Is.GreaterThan(100), summary);
        }

        private static float RandomTilt(Random random)
        {
            var roll = random.NextDouble();
            if (roll < 0.30)
            {
                // Near the rise threshold.
                return 35f + (float)((random.NextDouble() - 0.5) * 4.0);
            }

            if (roll < 0.60)
            {
                // Near the fall threshold.
                return 45f + (float)((random.NextDouble() - 0.5) * 4.0);
            }

            if (roll < 0.80)
            {
                return (float)(random.NextDouble() * 200.0);
            }

            if (roll < 0.90)
            {
                var exact = new[] { 35f, 45f, 40f, NextDown(35f), NextUp(35f), NextDown(45f), NextUp(45f) };
                return exact[random.Next(exact.Length)];
            }

            var odd = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, -90f, 180f, 181f, 360f };
            return odd[random.Next(odd.Length)];
        }
    }
}
