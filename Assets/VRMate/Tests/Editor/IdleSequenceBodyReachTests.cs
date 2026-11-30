using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 自作の待機（IdleSequence）を写す範囲（BodyReach）で進めたときの、層ごとの上半身の重み（Weight）と下半身の重み（LowerWeight）。
    /// 通常のクリップ（Idle/）は全身のときだけ出る。話す間・考え中のクリップは、上半身が全身か上半身のときに、下半身が全身のときだけ出る。
    /// 写す範囲が全身から外れると下半身の重みは 0.15 秒で 0 へ、全身に戻ると 0.25 秒で戻る。なしになると上半身も 0.15 秒で 0 へ下がる。
    /// 層は Runtime が層 0、層 1 の順に「姿勢 = lerp(姿勢, クリップの姿勢, 重み)」で写すので、上半身・下半身それぞれについて、
    /// 重みから最終の姿勢に占める割合（寄与）を計算して確かめる。
    /// </summary>
    public class IdleSequenceBodyReachTests
    {
        private const float Frame = 1f / 60f;
        private const float Tolerance = 1e-3f;
        private const float LeaveSeconds = 0.15f;
        private const float EnterSeconds = 0.25f;

        // フレームの境目で 1〜2 フレームずれてよい量
        private const float Slack = 2.5f * Frame;

        // 寄与の 1 回の Advance での変化の上限（頭打ち後の delta に掛ける）。速さの和で、IdleSequenceThinkingTests と同じ
        private const float RateBound = 1f / IdleSequence.LeaveIdleSeconds + 1f / IdleSequence.CrossFadeSeconds + 1f / IdleSequence.TalkFadeSeconds;
        private const float ContinuityTolerance = 1e-4f;

        private const long A = 1;
        private const long B = 2;
        private const long C = 3;
        private const long T = 10;
        private const long U = 11;
        private const long H = 30;

        // 混ぜの開始点は A 3 秒・B 4 秒・C 5 秒
        private static IdleClip[] Normal3()
        {
            return new[] { new IdleClip(A, 4f), new IdleClip(B, 5f), new IdleClip(C, 6f) };
        }

        // 名前がどちらも null なので、話し始めには一覧で先の T を使う
        private static IdleClip[] Talk2()
        {
            return new[] { new IdleClip(T, 6f), new IdleClip(U, 2f) };
        }

        private static IdleClip[] Think1()
        {
            return new[] { new IdleClip(H, 6f, "think_1") };
        }

        private static IdleClip[] None()
        {
            return new IdleClip[0];
        }

        private static bool IsTalkToken(long token)
        {
            return token == T || token == U;
        }

        private static float Clamped(float delta)
        {
            if (!(delta > 0f) || float.IsInfinity(delta))
            {
                return 0f;
            }

            return Math.Min(delta, IdleSequence.MaxDeltaSeconds);
        }

        /// <summary>1 フレームの層と、上半身・下半身それぞれの層ごとの寄与。</summary>
        private sealed class Snapshot
        {
            public IdleLayer[] Layers;
            public float[] Upper;
            public float[] Lower;

            public static Snapshot Of(IdleSequence sequence)
            {
                var count = sequence.LayerCount;
                var layers = new IdleLayer[count];
                for (var i = 0; i < count; i++)
                {
                    layers[i] = sequence.GetLayer(i);
                }

                return new Snapshot
                {
                    Layers = layers,
                    Upper = Contributions(layers.Select(l => l.Weight).ToArray()),
                    Lower = Contributions(layers.Select(l => l.LowerWeight).ToArray()),
                };
            }

            private static float[] Contributions(float[] weights)
            {
                var contributions = new float[weights.Length];
                for (var i = 0; i < weights.Length; i++)
                {
                    for (var j = 0; j < i; j++)
                    {
                        contributions[j] *= 1f - weights[i];
                    }

                    contributions[i] = weights[i];
                }

                return contributions;
            }

            public int Count
            {
                get { return Layers.Length; }
            }

            public long[] Tokens
            {
                get { return Layers.Select(l => l.Token).ToArray(); }
            }

            public float UpperTotal
            {
                get { return Upper.Sum(); }
            }

            public float LowerTotal
            {
                get { return Lower.Sum(); }
            }

            public bool Has(long token)
            {
                return Layers.Any(l => l.Token == token);
            }

            public float UpperOf(long token)
            {
                return Sum(Upper, token);
            }

            public float LowerOf(long token)
            {
                return Sum(Lower, token);
            }

            public float UpperOf(Func<long, bool> tokens)
            {
                return Enumerable.Range(0, Layers.Length).Where(i => tokens(Layers[i].Token)).Sum(i => Upper[i]);
            }

            public bool AnyLowerAboveZero
            {
                get { return Layers.Any(l => l.LowerWeight > 0f); }
            }

            public bool AnyAboveZero
            {
                get { return Layers.Any(l => l.Weight > 0f || l.LowerWeight > 0f); }
            }

            private float Sum(float[] contributions, long token)
            {
                var sum = 0f;
                for (var i = 0; i < Layers.Length; i++)
                {
                    if (Layers[i].Token == token)
                    {
                        sum += contributions[i];
                    }
                }

                return sum;
            }

            public override string ToString()
            {
                var parts = new List<string>();
                for (var i = 0; i < Layers.Length; i++)
                {
                    parts.Add("{token " + Layers[i].Token + " time " + Layers[i].Time.ToString("0.####") + " upper " + Layers[i].Weight.ToString("0.####") + " lower " + Layers[i].LowerWeight.ToString("0.####") + "}");
                }

                return "[" + string.Join(", ", parts) + "] upper " + UpperTotal.ToString("0.####") + " lower " + LowerTotal.ToString("0.####");
            }
        }

        /// <summary>
        /// 毎フレーム SetTalking と SetThinking を渡してから Advance(delta, Reach) し、層の範囲・寄与の連続性・
        /// 判定の不変条件（下半身の重みが 0 より大きいのは、全身のときと全身から外れてから 0.15 秒以内だけ）を毎フレーム確かめる。
        /// Legacy なら Advance(delta, Reach == Full) を使う（Reach は Full か None だけにする）。
        /// </summary>
        private sealed class Driver
        {
            public readonly IdleSequence Sequence = new IdleSequence();
            public readonly Dictionary<long, float> Lengths = new Dictionary<long, float>();
            public double Elapsed;
            public bool Talking;
            public bool Thinking;
            public BodyReach Reach = BodyReach.Full;
            public bool Legacy;

            // Advanced time since the reach was last Full; infinite before it ever was (the lower weight starts at 0).
            public double SinceFull = double.PositiveInfinity;

            private Snapshot _previous;

            public Driver(IdleClip[] normal, IdleClip[] talk, IdleClip[] think)
            {
                _previous = Snapshot.Of(Sequence);
                foreach (var clip in (normal ?? None()).Concat(talk ?? None()).Concat(think ?? None()))
                {
                    if (clip.Length > 0f && !float.IsInfinity(clip.Length))
                    {
                        Lengths[clip.Token] = clip.Length;
                    }
                }

                Sequence.SetClips(normal, talk, think);
            }

            public Snapshot Now
            {
                get { return Snapshot.Of(Sequence); }
            }

            public void EndTalking()
            {
                Talking = false;
                Sequence.EndTalking();
            }

            public Snapshot Step(float delta)
            {
                Sequence.SetTalking(Talking);
                Sequence.SetThinking(Thinking);
                if (Legacy)
                {
                    Assert.That(Reach, Is.Not.EqualTo(BodyReach.Upper), "Legacy では Full か None だけ");
                    Sequence.Advance(delta, Reach == BodyReach.Full);
                }
                else
                {
                    Sequence.Advance(delta, Reach);
                }

                var step = Clamped(delta);
                Elapsed += step;
                SinceFull = Reach == BodyReach.Full ? 0 : SinceFull + step;
                var now = Snapshot.Of(Sequence);
                var because = "t=" + Elapsed.ToString("0.####") + " reach " + Reach + " delta " + delta + " " + now;
                AssertBounded(now, Lengths, because);
                AssertContinuous(_previous, now, step, because);
                AssertLowerOnlyNearFull(now, SinceFull, because);
                _previous = now;
                return now;
            }

            public List<Snapshot> Run(double seconds, float frame = Frame)
            {
                var frames = (int)Math.Round(seconds / frame);
                var snapshots = new List<Snapshot>();
                for (var i = 0; i < frames; i++)
                {
                    snapshots.Add(Step(frame));
                }

                return snapshots;
            }

            public Snapshot RunTo(double time, float frame = Frame)
            {
                var now = Now;
                while (Elapsed < time - 1e-6)
                {
                    now = Step(frame);
                }

                return now;
            }
        }

        private static void AssertBounded(Snapshot snapshot, Dictionary<long, float> lengths, string because)
        {
            Assert.That(snapshot.Count, Is.InRange(0, 2), because + "（LayerCount）");
            for (var i = 0; i < snapshot.Count; i++)
            {
                var layer = snapshot.Layers[i];
                Assert.That(float.IsNaN(layer.Weight) || float.IsInfinity(layer.Weight), Is.False, because + "（Weight が有限でない）");
                Assert.That(layer.Weight, Is.InRange(0f, 1f), because + "（Weight の範囲）");
                Assert.That(float.IsNaN(layer.LowerWeight) || float.IsInfinity(layer.LowerWeight), Is.False, because + "（LowerWeight が有限でない）");
                Assert.That(layer.LowerWeight, Is.InRange(0f, 1f), because + "（LowerWeight の範囲）");
                Assert.That(float.IsNaN(layer.Time) || float.IsInfinity(layer.Time), Is.False, because + "（Time が有限でない）");
                float length;
                Assert.That(lengths.TryGetValue(layer.Token, out length), Is.True, because + "（与えていない Token " + layer.Token + "）");
                Assert.That(layer.Time, Is.InRange(0f, length), because + "（Time がクリップの長さの外）");
            }
        }

        private static void AssertContinuous(Snapshot previous, Snapshot now, float clampedDelta, string because)
        {
            var limit = clampedDelta * RateBound + ContinuityTolerance;
            foreach (var token in previous.Tokens.Concat(now.Tokens).Distinct())
            {
                Assert.That(Math.Abs(now.UpperOf(token) - previous.UpperOf(token)), Is.LessThanOrEqualTo(limit), because + "（Token " + token + " の上半身の寄与が跳んだ。前 " + previous + "）");
                Assert.That(Math.Abs(now.LowerOf(token) - previous.LowerOf(token)), Is.LessThanOrEqualTo(limit), because + "（Token " + token + " の下半身の寄与が跳んだ。前 " + previous + "）");
            }
        }

        private static void AssertLowerOnlyNearFull(Snapshot now, double sinceFull, string because)
        {
            if (now.AnyLowerAboveZero)
            {
                Assert.That(sinceFull, Is.LessThanOrEqualTo(LeaveSeconds + 1e-4), because + "（全身から外れて " + sinceFull.ToString("0.####") + " 秒たっても下半身の重みがある）");
            }
        }

        private static void AssertTokens(Snapshot snapshot, long[] expected, string because)
        {
            Assert.That(snapshot.Tokens, Is.EqualTo(expected), because + " " + snapshot);
        }

        private static void AssertNothingShown(Snapshot snapshot, string because)
        {
            Assert.That(snapshot.AnyAboveZero, Is.False, because + "（重みのある層がある） " + snapshot);
        }

        /// <summary>全身で、待機の度合いと自作の待機の度合いがどちらも 1 になるまで進めた状態（A の Time は 1.2）。</summary>
        private static Driver Started(IdleClip[] normal, IdleClip[] talk, IdleClip[] think, bool legacy = false)
        {
            var driver = new Driver(normal, talk, think) { Legacy = legacy };
            driver.RunTo(1.2);
            var now = driver.Now;
            Assert.That(now.UpperTotal, Is.EqualTo(1f).Within(Tolerance), "前提: 自作の待機が全体に出ている " + now);
            return driver;
        }

        private static Driver Started()
        {
            return Started(Normal3(), Talk2(), Think1());
        }

        /// <summary>全身で考え始めて H だけになった状態（2.2 秒。H の Time は 1）。</summary>
        private static Driver StandingOnH()
        {
            var driver = Started();
            driver.Thinking = true;
            var now = driver.RunTo(2.2);
            AssertTokens(now, new[] { H }, "前提: H だけ");
            Assert.That(now.UpperOf(H), Is.EqualTo(1f).Within(Tolerance), "前提: H の上半身の寄与 " + now);
            Assert.That(now.LowerOf(H), Is.EqualTo(1f).Within(Tolerance), "前提: H の下半身の寄与 " + now);
            return driver;
        }

        /// <summary>1.2 秒に上半身へ変わり、0.4 秒たった状態（1.6 秒。通常のクリップは何も出ていない）。</summary>
        private static Driver Sitting()
        {
            var driver = Started();
            driver.Reach = BodyReach.Upper;
            var now = driver.RunTo(1.6);
            AssertNothingShown(now, "前提: 座って考え中でも話してもいない");
            return driver;
        }

        /// <summary>座ってから考え始めて H だけになった状態（2.4 秒）。</summary>
        private static Driver SittingOnH()
        {
            var driver = Sitting();
            driver.Thinking = true;
            var now = driver.RunTo(2.4);
            AssertTokens(now, new[] { H }, "前提: H だけ");
            Assert.That(now.UpperOf(H), Is.EqualTo(1f).Within(Tolerance), "前提: H の上半身の寄与 " + now);
            Assert.That(now.LowerTotal, Is.EqualTo(0f), "前提: 下半身は出ていない " + now);
            return driver;
        }

        // ---- 全身のときは今までどおり ----

        /// <summary>
        /// 写す範囲が全身の間は、どの層も上半身の重みと下半身の重みが同じで、全身・なしを Advance(delta, bool) の
        /// true・false で渡したときと、毎フレーム同じ層・時刻・重みになる
        /// （値が今までと変わらないことは、変えていない IdleSequenceTests・IdleSequenceThinkingTests が守る）。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(20261130)]
        public void Advance_GivesEqualUpperAndLowerWeightsAndTheSameLayersAsTheIdleFlag_WhileReachIsFullOrNone(int seed)
        {
            var random = new Random(seed);
            var reach = Started();
            var legacy = Started(Normal3(), Talk2(), Think1(), true);
            var comparedFull = 0;

            for (var i = 0; i < 20000; i++)
            {
                if (random.NextDouble() < 0.005)
                {
                    reach.Thinking = legacy.Thinking = !reach.Thinking;
                }

                if (random.NextDouble() < 0.003)
                {
                    reach.Talking = legacy.Talking = !reach.Talking;
                }

                if (random.NextDouble() < 0.0005)
                {
                    reach.EndTalking();
                    legacy.EndTalking();
                }

                if (random.NextDouble() < (i % 1000 < 20 ? 0.5 : 0.002))
                {
                    reach.Reach = legacy.Reach = reach.Reach == BodyReach.Full ? BodyReach.None : BodyReach.Full;
                }

                var delta = RandomDelta(random);
                var a = reach.Step(delta);
                var b = legacy.Step(delta);
                var because = "seed " + seed + " i=" + i + " reach " + reach.Reach + ": BodyReach " + a + " / bool " + b;

                Assert.That(a.Tokens, Is.EqualTo(b.Tokens), because);
                for (var l = 0; l < a.Count; l++)
                {
                    Assert.That(a.Layers[l].Time, Is.EqualTo(b.Layers[l].Time).Within(1e-6f), because + "（Time）");
                    Assert.That(a.Layers[l].Weight, Is.EqualTo(b.Layers[l].Weight).Within(1e-6f), because + "（Weight）");
                    Assert.That(a.Layers[l].LowerWeight, Is.EqualTo(a.Layers[l].Weight).Within(1e-6f), because + "（BodyReach の LowerWeight と Weight）");
                    Assert.That(b.Layers[l].LowerWeight, Is.EqualTo(b.Layers[l].Weight).Within(1e-6f), because + "（bool の LowerWeight と Weight）");
                }

                if (reach.Reach == BodyReach.Full && a.Count > 0)
                {
                    comparedFull++;
                }
            }

            Assert.That(comparedFull, Is.GreaterThan(1000), "seed " + seed + ": 全身で層のあるフレームが少ない（乱数の組み立てを見直す）");
        }

        // ---- 座っていて、考え中でも話してもいない ----

        /// <summary>写す範囲が上半身で、考え中でも話している間でもなければ、どの層の重みも 0 になる（通常の順が次のクリップへ混ぜる間も）。</summary>
        [Test]
        public void Advance_ShowsNothing_WhileReachIsUpperWithoutThinkingOrTalking()
        {
            var driver = Sitting();

            var snapshots = driver.Run(12f);

            foreach (var snapshot in snapshots)
            {
                AssertNothingShown(snapshot, "座っている間");
            }
        }

        /// <summary>はじめから写す範囲が上半身なら、考え中でも話してもいない間、自作の待機は何も出さない。</summary>
        [Test]
        public void Advance_ShowsNothing_WhenReachIsUpperFromTheStart()
        {
            var driver = new Driver(Normal3(), Talk2(), Think1()) { Reach = BodyReach.Upper };

            var snapshots = driver.Run(12f);

            foreach (var snapshot in snapshots)
            {
                AssertNothingShown(snapshot, "はじめから座っている");
            }
        }

        /// <summary>全身で通常のクリップが出ている間に上半身に変わると、通常のクリップは上半身も下半身も 0.15 秒で 0 になる。</summary>
        [Test]
        public void Advance_FadesTheNormalClipOutOverPoint15Seconds_WhenReachChangesFromFullToUpper()
        {
            var driver = Started();
            driver.Reach = BodyReach.Upper;

            var partway = driver.Run(0.1f).Last();
            Assert.That(partway.UpperOf(A), Is.EqualTo(1f / 3f).Within(1f / 9f + Tolerance), "0.1 秒で 1/3 まで " + partway);
            Assert.That(partway.LowerOf(A), Is.EqualTo(1f / 3f).Within(1f / 9f + Tolerance), "0.1 秒で 1/3 まで " + partway);

            var gone = driver.Run(0.07f).Last();
            AssertNothingShown(gone, "0.15 秒で 0");
        }

        // ---- 座っている間の考え中・話す間 ----

        /// <summary>写す範囲が上半身の間に考え中になると、考え中のクリップの上半身の重みが 0.5 秒で 1 になり、下半身の重みは 0 のままになる。</summary>
        [Test]
        public void Advance_RaisesTheThinkClipUpperWeightToOneOverHalfASecondWithLowerWeightZero_WhenThinkingStartsWhileReachIsUpper()
        {
            var driver = Sitting();
            driver.Thinking = true;

            var first = driver.Run(0.25f);
            var quarter = first.Last();
            Assert.That(quarter.UpperOf(H), Is.EqualTo(0.5f).Within(2f * Slack), "0.5 秒で移る " + quarter);
            Assert.That(quarter.Layers.Last().Token, Is.EqualTo(H), "H が後の層 " + quarter);
            Assert.That(quarter.Layers.Last().Time, Is.EqualTo(0.25f).Within(Slack), "H は Time 0 から " + quarter);

            var second = driver.Run(0.3f);
            var done = second.Last();
            AssertTokens(done, new[] { H }, "移り終えた");
            Assert.That(done.UpperOf(H), Is.EqualTo(1f).Within(Tolerance), done.ToString());

            foreach (var snapshot in first.Concat(second))
            {
                Assert.That(snapshot.AnyLowerAboveZero, Is.False, "下半身は 0 のまま " + snapshot);
            }
        }

        /// <summary>写す範囲が上半身の間に話し始めると、話す間のクリップの上半身の重みが（0.5 秒で）1 になり、下半身の重みは 0 のままになる。</summary>
        [Test]
        public void Advance_RaisesTheTalkClipUpperWeightToOneWithLowerWeightZero_WhenTalkingStartsWhileReachIsUpper()
        {
            var driver = Sitting();
            driver.Talking = true;

            var first = driver.Run(0.25f);
            Assert.That(first.Last().UpperOf(T), Is.EqualTo(0.5f).Within(2f * Slack), "0.5 秒で移る " + first.Last());

            var second = driver.Run(0.3f);
            var done = second.Last();
            AssertTokens(done, new[] { T }, "移り終えた");
            Assert.That(done.UpperOf(T), Is.EqualTo(1f).Within(Tolerance), done.ToString());

            foreach (var snapshot in first.Concat(second))
            {
                Assert.That(snapshot.AnyLowerAboveZero, Is.False, "下半身は 0 のまま " + snapshot);
            }
        }

        /// <summary>写す範囲が上半身の間に、話さずに考え中が終わると、考え中のクリップの上半身の重みは 1 秒で 0 になる。</summary>
        [Test]
        public void Advance_LowersTheThinkClipUpperWeightToZeroOverOneSecond_WhenThinkingEndsWithoutTalkingWhileReachIsUpper()
        {
            var driver = SittingOnH();
            driver.Thinking = false;

            var half = driver.Run(0.5f).Last();
            Assert.That(half.UpperOf(H), Is.EqualTo(0.5f).Within(Slack), "1 秒で下がる " + half);
            Assert.That(half.UpperTotal, Is.EqualTo(half.UpperOf(H)).Within(Tolerance), "通常のクリップは上半身にも出ない " + half);

            var done = driver.Run(0.55f).Last();
            AssertNothingShown(done, "1 秒で 0");
        }

        /// <summary>話している間に写す範囲が全身から上半身に変わっても、話す間のクリップの上半身の重みは変わらず、下半身の重みが 0.15 秒で 0 になる。</summary>
        [Test]
        public void Advance_KeepsTheTalkClipUpperWeightAndLowersItsLowerWeight_WhenReachChangesFromFullToUpperWhileTalking()
        {
            var driver = Started();
            driver.Talking = true;
            var talking = driver.RunTo(2.0);
            AssertTokens(talking, new[] { T }, "前提: T だけ");

            driver.Reach = BodyReach.Upper;
            var snapshots = driver.Run(0.2f);

            foreach (var snapshot in snapshots)
            {
                Assert.That(snapshot.UpperOf(T), Is.EqualTo(1f).Within(Tolerance), "上半身は変わらない " + snapshot);
            }

            Assert.That(snapshots.Last().LowerTotal, Is.EqualTo(0f), "0.15 秒で下半身は 0 " + snapshots.Last());
        }

        // ---- 考え中のクリップが出ている間の、写す範囲の変化 ----

        /// <summary>考え中のクリップが出ている間に写す範囲が全身から上半身に変わると、上半身の重みは変わらず、下半身の重みが 0.15 秒で 0 になる。</summary>
        [Test]
        public void Advance_KeepsUpperWeightAndLowersLowerWeightToZeroOverPoint15Seconds_WhenReachChangesFromFullToUpperWithTheThinkClip()
        {
            var driver = StandingOnH();
            driver.Reach = BodyReach.Upper;

            var first = driver.Run(0.05f);
            Assert.That(first.Last().LowerOf(H), Is.EqualTo(1f - 3f / 9f).Within(1f / 9f + Tolerance), "0.05 秒で 2/3 まで " + first.Last());

            var second = driver.Run(0.12f);
            Assert.That(second.Last().LowerTotal, Is.EqualTo(0f), "0.15 秒で 0 " + second.Last());

            foreach (var snapshot in first.Concat(second).Concat(driver.Run(1f)))
            {
                Assert.That(snapshot.UpperOf(H), Is.EqualTo(1f).Within(Tolerance), "上半身は変わらない " + snapshot);
            }
        }

        /// <summary>考え中のクリップが出ている間に写す範囲が上半身から全身に変わると、上半身の重みは変わらず、下半身の重みが 0.25 秒で上半身の重みと同じになる。</summary>
        [Test]
        public void Advance_KeepsUpperWeightAndRaisesLowerWeightToTheUpperWeightOverPoint25Seconds_WhenReachChangesFromUpperToFullWithTheThinkClip()
        {
            var driver = SittingOnH();
            driver.Reach = BodyReach.Full;

            var first = driver.Run(0.15f);
            Assert.That(first.Last().LowerOf(H), Is.EqualTo(9f / 15f).Within(1f / 15f + Tolerance), "0.15 秒で 0.6 まで " + first.Last());

            var second = driver.Run(0.12f);
            var done = second.Last();
            for (var l = 0; l < done.Count; l++)
            {
                Assert.That(done.Layers[l].LowerWeight, Is.EqualTo(done.Layers[l].Weight).Within(1e-5f), "0.25 秒で上半身と同じ " + done);
            }

            Assert.That(done.LowerOf(H), Is.EqualTo(1f).Within(Tolerance), done.ToString());

            foreach (var snapshot in first.Concat(second))
            {
                Assert.That(snapshot.UpperOf(H), Is.EqualTo(1f).Within(Tolerance), "上半身は変わらない " + snapshot);
            }
        }

        /// <summary>考え中のクリップが出ている間に、写す範囲が全身と上半身の間で 1 フレームごとに入れ替わっても、上半身の重みは変わらない。</summary>
        [Test]
        public void Advance_KeepsTheThinkClipUpperWeight_WhenReachAlternatesBetweenFullAndUpperEveryFrame()
        {
            var driver = StandingOnH();

            for (var i = 0; i < 120; i++)
            {
                driver.Reach = i % 2 == 0 ? BodyReach.Upper : BodyReach.Full;
                var now = driver.Step(Frame);
                Assert.That(now.UpperOf(H), Is.EqualTo(1f).Within(Tolerance), "frame " + i + " " + now);
            }
        }

        /// <summary>全身にならないまま、写す範囲が上半身となしの間で 1 フレームごとに入れ替わっても、どの層の下半身の重みも 0 のままになる。</summary>
        [Test]
        public void Advance_KeepsLowerWeightsZero_WhenReachAlternatesBetweenUpperAndNoneEveryFrame()
        {
            var driver = SittingOnH();

            for (var i = 0; i < 120; i++)
            {
                driver.Reach = i % 2 == 0 ? BodyReach.None : BodyReach.Upper;
                var now = driver.Step(Frame);
                Assert.That(now.AnyLowerAboveZero, Is.False, "frame " + i + " " + now);
            }
        }

        // ---- なし ----

        /// <summary>写す範囲がなしになると、どの層の上半身の重みも下半身の重みも 0.15 秒で 0 になる。</summary>
        [TestCase("standing-normal")]
        [TestCase("standing-think")]
        [TestCase("sitting-think")]
        public void Advance_LowersEveryWeightToZeroOverPoint15Seconds_WhenReachBecomesNone(string from)
        {
            Driver driver;
            float lowerBefore;
            switch (from)
            {
                case "standing-normal":
                    driver = Started();
                    lowerBefore = 1f;
                    break;
                case "standing-think":
                    driver = StandingOnH();
                    lowerBefore = 1f;
                    break;
                default:
                    driver = SittingOnH();
                    lowerBefore = 0f;
                    break;
            }

            driver.Reach = BodyReach.None;

            var partway = driver.Run(0.1f).Last();
            Assert.That(partway.UpperTotal, Is.EqualTo(1f / 3f).Within(1f / 9f + Tolerance), from + ": 上半身は 0.1 秒で 1/3 まで " + partway);
            Assert.That(partway.LowerTotal, Is.EqualTo(lowerBefore / 3f).Within(1f / 9f + Tolerance), from + ": 下半身は 0.1 秒で 1/3 まで " + partway);

            var gone = driver.Run(0.07f).Last();
            AssertNothingShown(gone, from + ": 0.15 秒で 0");
            foreach (var snapshot in driver.Run(3f))
            {
                AssertNothingShown(snapshot, from + ": なしの間");
            }
        }

        // ---- Idle/ が空 ----

        /// <summary>Idle/ が空なら、写す範囲が上半身でも、考え中・話す間のクリップは出ない（全身との行き来があっても）。</summary>
        [TestCase("thinking", false, false)]
        [TestCase("talking", false, false)]
        [TestCase("thinking", true, false)]
        [TestCase("talking", true, false)]
        [TestCase("thinking", false, true)]
        [TestCase("talking", false, true)]
        public void Advance_ShowsNoThinkOrTalkClip_WhenIdleFolderIsEmptyEvenIfReachIsUpper(string state, bool useNull, bool switchWithFull)
        {
            var driver = new Driver(useNull ? null : None(), Talk2(), Think1()) { Reach = BodyReach.Upper };
            driver.Thinking = state == "thinking";
            driver.Talking = state == "talking";

            for (var i = 0; i < 600; i++)
            {
                if (switchWithFull && i % 60 == 0)
                {
                    driver.Reach = driver.Reach == BodyReach.Upper ? BodyReach.Full : BodyReach.Upper;
                }

                var now = driver.Step(Frame);
                AssertNothingShown(now, state + " frame " + i);
            }
        }

        // ---- 重みの変化の上限 ----

        /// <summary>
        /// 考え中のクリップだけが出ていて写す範囲だけが変わる間は、そのクリップの上半身・下半身の寄与が、
        /// 1 フレームに「進めた時間 ÷ 0.15 秒」を超えて変わらない（写す範囲がどの順でどう変わっても）。
        /// クリップの混ぜが重なる間の上限は、Driver.Step が毎フレーム確かめる。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(20261130)]
        public void Advance_ChangesNoWeightFasterThanDeltaOverPoint15Seconds_WhenOnlyTheReachChanges(int seed)
        {
            var random = new Random(seed);
            var driver = StandingOnH();
            var previous = driver.Now;
            var moved = 0;

            for (var i = 0; i < 6000; i++)
            {
                if (random.NextDouble() < (i % 300 < 30 ? 1.0 : 0.02))
                {
                    driver.Reach = (BodyReach)random.Next(3);
                }

                var delta = RandomDelta(random);
                var now = driver.Step(delta);
                var limit = Clamped(delta) / LeaveSeconds + 1e-4f;
                var because = "seed " + seed + " i=" + i + " reach " + driver.Reach + " delta " + delta + " 前 " + previous + " 後 " + now;

                Assert.That(now.Tokens.All(t => t == H), Is.True, "前提: H だけ " + because);
                Assert.That(Math.Abs(now.UpperOf(H) - previous.UpperOf(H)), Is.LessThanOrEqualTo(limit), because + "（上半身）");
                Assert.That(Math.Abs(now.LowerOf(H) - previous.LowerOf(H)), Is.LessThanOrEqualTo(limit), because + "（下半身）");
                if (Math.Abs(now.LowerOf(H) - previous.LowerOf(H)) > 0f)
                {
                    moved++;
                }

                previous = now;
            }

            Assert.That(moved, Is.GreaterThan(100), "seed " + seed + ": 重みが動いたフレームが少ない（乱数の組み立てを見直す）");
        }

        // ---- 座っている間の時計 ----

        /// <summary>座っている間も、考え中・話す間・通常の順への移りと各クリップの時刻は、立っているときと同じに進む（上半身に出る層は、立っているときと同じクリップ・時刻）。</summary>
        [Test]
        public void Advance_MovesClipsAndTimesAsWhenStanding_WhileReachIsUpper()
        {
            var standing = Started();
            var sitting = Started();
            sitting.Reach = BodyReach.Upper;
            var random = new Random(7);
            var compared = 0;

            for (var i = 0; i < 20000; i++)
            {
                if (random.NextDouble() < 0.005)
                {
                    standing.Thinking = sitting.Thinking = !standing.Thinking;
                }

                if (random.NextDouble() < 0.003)
                {
                    standing.Talking = sitting.Talking = !standing.Talking;
                }

                var a = standing.Step(Frame);
                var b = sitting.Step(Frame);
                if (b.Count == 0 || !b.Layers.Any(l => l.Weight > 0f))
                {
                    continue;
                }

                var because = "i=" + i + " 立つ " + a + " / 座る " + b;
                foreach (var layer in b.Layers.Where(l => l.Weight > 0f))
                {
                    var same = a.Layers.Any(s => s.Token == layer.Token && Math.Abs(s.Time - layer.Time) <= 1e-5f);
                    Assert.That(same, Is.True, because + "（座って出ている Token " + layer.Token + " Time " + layer.Time + " が、立っているときの層に無い）");
                }

                compared++;
            }

            Assert.That(compared, Is.GreaterThan(1000), "座っていて上半身が出ているフレームが少ない（乱数の組み立てを見直す）");
        }

        // ---- 判定の不変条件 ----

        /// <summary>
        /// 写す範囲（1 フレームごとの切り替えを含む）・考え中・話す・cancel・進める時間がどんな順で来ても、
        /// フォルダ（Idle/・Think/・Talk/ の空とあり）のどの組でも、層は範囲内で寄与は跳ばず、
        /// 下半身の重みが 0 より大きいのは写す範囲が全身のときと全身から外れてから 0.15 秒以内だけである。
        /// 落ち着いた後は、上半身なら考え中・話す間のクリップだけが上半身に出て下半身は 0、全身なら上半身と下半身の重みが同じになる。
        /// </summary>
        [Test]
        public void Advance_MovesTheLowerBodyOnlyNearFullAndKeepsLayersBounded_ForRandomOperationsAndFolders(
            [Values(false, true)] bool hasNormal,
            [Values(false, true)] bool hasThink,
            [Values(false, true)] bool hasTalk,
            [Values(1, 20261130)] int seed)
        {
            var random = new Random(seed);
            var think = hasThink ? new[] { new IdleClip(100, 6f, "think_a"), new IdleClip(101, 4f, "think_b") } : None();
            var driver = new Driver(hasNormal ? Normal3() : None(), hasTalk ? Talk2() : None(), think);
            driver.RunTo(1.2);

            const double Settled = 3.0;
            double sinceThinking = Settled, sinceTalking = IdleSequence.TalkHoldSeconds + Settled, sinceReach = Settled;
            var flicker = 0;
            var checkedUpper = 0;
            var checkedFull = 0;

            for (var i = 0; i < 20000; i++)
            {
                if (random.NextDouble() < 0.005)
                {
                    driver.Thinking = !driver.Thinking;
                    sinceThinking = 0;
                }

                if (random.NextDouble() < 0.003)
                {
                    driver.Talking = !driver.Talking;
                    sinceTalking = 0;
                }

                if (random.NextDouble() < 0.001)
                {
                    driver.EndTalking();
                    sinceTalking = 0;
                }

                if (random.NextDouble() < 0.002)
                {
                    flicker = 30;
                }

                if (flicker > 0 || random.NextDouble() < 0.004)
                {
                    var next = (BodyReach)random.Next(3);
                    if (next != driver.Reach)
                    {
                        driver.Reach = next;
                        sinceReach = 0;
                    }

                    flicker = Math.Max(0, flicker - 1);
                }

                var delta = RandomDelta(random);
                var now = driver.Step(delta);
                var step = Clamped(delta);
                sinceThinking += step;
                sinceTalking += step;
                sinceReach += step;

                var because = "normal " + hasNormal + " think " + hasThink + " talk " + hasTalk + " seed " + seed + " t=" + driver.Elapsed.ToString("0.###")
                    + " reach " + driver.Reach + " thinking " + driver.Thinking + " talking " + driver.Talking + " " + now;

                if (!hasNormal)
                {
                    AssertNothingShown(now, "Idle/ が空: " + because);
                    continue;
                }

                if (driver.Reach == BodyReach.Upper && sinceReach >= 0.4)
                {
                    Assert.That(now.AnyLowerAboveZero, Is.False, "上半身で下半身が出ている: " + because);
                }

                if (driver.Reach == BodyReach.Full && sinceReach >= 0.4)
                {
                    for (var l = 0; l < now.Count; l++)
                    {
                        Assert.That(now.Layers[l].LowerWeight, Is.EqualTo(now.Layers[l].Weight).Within(1e-5f), "全身で上半身と下半身が違う: " + because);
                    }

                    checkedFull++;
                }

                var steady = driver.Reach == BodyReach.Upper && sinceReach >= Settled && sinceThinking >= Settled
                    && !driver.Talking && sinceTalking >= IdleSequence.TalkHoldSeconds + Settled;
                var steadyTalking = driver.Reach == BodyReach.Upper && sinceReach >= Settled && sinceThinking >= Settled
                    && driver.Talking && sinceTalking >= Settled;
                if (steadyTalking)
                {
                    var expected = hasTalk ? 1f : 0f;
                    Assert.That(now.UpperOf(IsTalkToken), Is.EqualTo(expected).Within(Tolerance), "座って話している: " + because);
                    Assert.That(now.UpperTotal, Is.EqualTo(expected).Within(Tolerance), "座って話している（ほかのクリップ）: " + because);
                    checkedUpper++;
                }
                else if (steady)
                {
                    var expected = driver.Thinking && hasThink ? 1f : 0f;
                    Assert.That(now.UpperOf(t => t >= 100 && t <= 101), Is.EqualTo(expected).Within(Tolerance), "座って考え中か何もしていない: " + because);
                    Assert.That(now.UpperTotal, Is.EqualTo(expected).Within(Tolerance), "座って考え中か何もしていない（ほかのクリップ）: " + because);
                    checkedUpper++;
                }
            }

            if (hasNormal)
            {
                Assert.That(checkedUpper, Is.GreaterThan(0), "座って落ち着いたフレームが 1 つも無い（乱数の組み立てを見直す）");
                Assert.That(checkedFull, Is.GreaterThan(0), "全身で落ち着いたフレームが 1 つも無い（乱数の組み立てを見直す）");
            }
        }

        private static float RandomDelta(Random random)
        {
            var roll = random.NextDouble();
            if (roll < 0.90)
            {
                return Frame;
            }

            if (roll < 0.96)
            {
                return (float)(random.NextDouble() * 0.2);
            }

            var odd = new[] { 0f, -0.05f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0.5f };
            return odd[random.Next(odd.Length)];
        }
    }
}
