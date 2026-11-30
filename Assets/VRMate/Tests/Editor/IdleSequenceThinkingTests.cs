using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 自作の待機の考え中のクリップ（Think/）。SetClips の 3 つ目の一覧と SetThinking で動く。
    /// 考え中で話していない間は、考え中のクリップへ TalkFadeSeconds（0.5 秒）で移り、そのクリップを自分自身へ混ぜて繰り返す。
    /// 考え始めるたびに、名前が前回の考え始めの次のもの（IdleFiles.NameOrder。話す間用と同じ選び方で、覚える名前は話す間用と別）を使う。
    /// 話し始めたら話す間用のクリップへ移り（話す方が優先）、話さずに考え中が終わったら通常の順の次へ CrossFadeSeconds（1 秒）で戻る。
    /// 考え中のクリップが無ければ（空・長さが正で有限でないものだけ）、考え中でも通常の順はそのまま進む。
    /// 層は Runtime が層 0、層 1 の順に「姿勢 = lerp(姿勢, クリップの姿勢, Weight)」で写すので、Weight から最終の姿勢に占める割合（寄与）を計算して確かめる。
    /// </summary>
    public class IdleSequenceThinkingTests
    {
        private const float Frame = 1f / 60f;
        private const float Tolerance = 1e-3f;

        // フレームの境目で 1〜2 フレームずれてよい量
        private const float Slack = 2.5f * Frame;

        // 寄与の 1 回の Advance での変化の上限（頭打ち後の delta に掛ける）
        private const float RateBound = 1f / IdleSequence.LeaveIdleSeconds + 1f / IdleSequence.CrossFadeSeconds + 1f / IdleSequence.TalkFadeSeconds;
        private const float ContinuityTolerance = 1e-4f;

        private const long A = 1;
        private const long B = 2;
        private const long C = 3;
        private const long T = 10;
        private const long U = 11;
        private const long H = 30;
        private const long J = 31;
        private const long Rest = 40;

        // 混ぜの開始点は A 3 秒・B 4 秒・C 5 秒
        private static IdleClip[] Normal3()
        {
            return new[] { new IdleClip(A, 4f), new IdleClip(B, 5f), new IdleClip(C, 6f) };
        }

        // 話す間用は名前がどちらも null なので、一覧で先の T を使う。T の混ぜの開始点は 5 秒
        private static IdleClip[] Talk2()
        {
            return new[] { new IdleClip(T, 6f), new IdleClip(U, 2f) };
        }

        // 考え中用は H 1 本。H の混ぜの開始点は 5 秒
        private static IdleClip[] Think1()
        {
            return new[] { new IdleClip(H, 6f, "think_1") };
        }

        /// <summary>通常の一覧は 4 秒の Rest 1 本だけ。Rest は Time 3 秒で自分自身へ混ぜ、そのたびに最初に戻る。</summary>
        private static IdleClip[] RestOnly()
        {
            return new[] { new IdleClip(Rest, 4f) };
        }

        private static IdleClip[] None()
        {
            return new IdleClip[0];
        }

        /// <summary>長さ 6 秒の名前つきの一覧。Token は first から一覧の順に 1 ずつ振る。</summary>
        private static IdleClip[] Named(long first, params string[] names)
        {
            var clips = new IdleClip[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                clips[i] = new IdleClip(first + i, 6f, names[i]);
            }

            return clips;
        }

        private static bool IsNormalToken(long token)
        {
            return token == A || token == B || token == C || token == Rest;
        }

        private static float Clamped(float delta)
        {
            if (!(delta > 0f) || float.IsInfinity(delta))
            {
                return 0f;
            }

            return Math.Min(delta, IdleSequence.MaxDeltaSeconds);
        }

        /// <summary>1 フレームの層と、本家・層ごとの寄与。</summary>
        private sealed class Snapshot
        {
            public IdleLayer[] Layers;
            public float[] Contributions;
            public float Base;

            public static Snapshot Of(IdleSequence sequence)
            {
                var count = sequence.LayerCount;
                var snapshot = new Snapshot { Layers = new IdleLayer[count], Contributions = new float[count], Base = 1f };
                for (var i = 0; i < count; i++)
                {
                    var layer = sequence.GetLayer(i);
                    snapshot.Layers[i] = layer;
                    var weight = layer.Weight;
                    snapshot.Base *= 1f - weight;
                    for (var j = 0; j < i; j++)
                    {
                        snapshot.Contributions[j] *= 1f - weight;
                    }

                    snapshot.Contributions[i] = weight;
                }

                return snapshot;
            }

            public int Count
            {
                get { return Layers.Length; }
            }

            public long[] Tokens
            {
                get { return Layers.Select(l => l.Token).ToArray(); }
            }

            public float Own
            {
                get { return 1f - Base; }
            }

            public bool Has(long token)
            {
                return Layers.Any(l => l.Token == token);
            }

            public float Of(long token)
            {
                var sum = 0f;
                for (var i = 0; i < Layers.Length; i++)
                {
                    if (Layers[i].Token == token)
                    {
                        sum += Contributions[i];
                    }
                }

                return sum;
            }

            public override string ToString()
            {
                var parts = new List<string>();
                for (var i = 0; i < Layers.Length; i++)
                {
                    parts.Add("{token " + Layers[i].Token + " time " + Layers[i].Time.ToString("0.####") + " weight " + Layers[i].Weight.ToString("0.####") + " share " + Contributions[i].ToString("0.####") + "}");
                }

                return "[" + string.Join(", ", parts) + "] base " + Base.ToString("0.####");
            }
        }

        /// <summary>
        /// 毎フレーム SetTalking と SetThinking を渡してから Advance し、層の範囲と寄与の連続性を毎フレーム確かめる。
        /// </summary>
        private sealed class Driver
        {
            public readonly IdleSequence Sequence = new IdleSequence();
            public readonly Dictionary<long, float> Lengths = new Dictionary<long, float>();
            public double Elapsed;
            public bool Talking;
            public bool Thinking;
            public bool Idle = true;

            /// <summary>null でなければ、毎フレーム SetHold に渡す。</summary>
            public bool? Hold;

            private Snapshot _previous;

            public Driver(IdleClip[] normal, IdleClip[] talk, IdleClip[] think)
            {
                _previous = Snapshot.Of(Sequence);
                SetClips(normal, talk, think);
            }

            public Snapshot Now
            {
                get { return Snapshot.Of(Sequence); }
            }

            public void SetClips(IdleClip[] normal, IdleClip[] talk, IdleClip[] think)
            {
                foreach (var clip in (normal ?? None()).Concat(talk ?? None()).Concat(think ?? None()))
                {
                    if (clip.Length > 0f && !float.IsInfinity(clip.Length))
                    {
                        Lengths[clip.Token] = clip.Length;
                    }
                }

                Sequence.SetClips(normal, talk, think);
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
                if (Hold.HasValue)
                {
                    Sequence.SetHold(Hold.Value);
                }

                Sequence.Advance(delta, Idle);
                Elapsed += Clamped(delta);
                var now = Snapshot.Of(Sequence);
                var because = "t=" + Elapsed.ToString("0.####") + " " + now;
                AssertBounded(now, Lengths, because);
                AssertContinuous(_previous, now, Clamped(delta), because);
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
                Assert.That(float.IsNaN(layer.Time) || float.IsInfinity(layer.Time), Is.False, because + "（Time が有限でない）");
                float length;
                Assert.That(lengths.TryGetValue(layer.Token, out length), Is.True, because + "（与えていない Token " + layer.Token + "）");
                Assert.That(layer.Time, Is.InRange(0f, length), because + "（Time がクリップの長さの外）");
            }

            if (snapshot.Count > 0)
            {
                Assert.That(snapshot.Contributions.Sum(), Is.GreaterThan(0f), because + "（全体の重みが 0 なのに層がある）");
            }
        }

        private static void AssertContinuous(Snapshot previous, Snapshot now, float clampedDelta, string because)
        {
            var limit = clampedDelta * RateBound + ContinuityTolerance;
            Assert.That(Math.Abs(now.Base - previous.Base), Is.LessThanOrEqualTo(limit), because + "（本家の寄与が跳んだ。前 " + previous + "）");
            foreach (var token in previous.Tokens.Concat(now.Tokens).Distinct())
            {
                Assert.That(Math.Abs(now.Of(token) - previous.Of(token)), Is.LessThanOrEqualTo(limit), because + "（Token " + token + " の寄与が跳んだ。前 " + previous + "）");
            }
        }

        private static void AssertTokens(Snapshot snapshot, long[] expected, string because)
        {
            Assert.That(snapshot.Tokens, Is.EqualTo(expected), because + " " + snapshot);
        }

        /// <summary>待機の度合いと自作の待機の度合いがどちらも 1 になるまで進めた状態（A の Time は 1.2）。</summary>
        private static Driver Started(IdleClip[] normal, IdleClip[] talk, IdleClip[] think)
        {
            var driver = new Driver(normal, talk, think);
            driver.RunTo(1.2);
            var now = driver.Now;
            Assert.That(now.Own, Is.EqualTo(1f).Within(Tolerance), "前提: 自作の待機が全体に出ている " + now);
            return driver;
        }

        private static Driver Started()
        {
            return Started(Normal3(), Talk2(), Think1());
        }

        /// <summary>考え始めて H だけになった状態（H の Time は 1）。</summary>
        private static Driver ThinkingOnH()
        {
            var driver = Started();
            driver.Thinking = true;
            driver.RunTo(2.2);
            AssertTokens(driver.Now, new[] { H }, "前提: H だけ");
            return driver;
        }

        /// <summary>
        /// 通常のクリップだけが見えている状態から考え始め、1.2 秒進める。通常のクリップ以外で見えたクリップが 1 つだけで、それだけになったらその Token を返す。
        /// </summary>
        private static long ThinkClipAtStart(Driver driver)
        {
            var before = driver.Now;
            Assert.That(before.Tokens.All(IsNormalToken), Is.True, "前提: 通常のクリップだけ " + before);

            driver.Thinking = true;
            var snapshots = driver.Run(1.2f);

            var others = snapshots.SelectMany(s => s.Tokens).Where(t => !IsNormalToken(t)).Distinct().ToList();
            Assert.That(others.Count, Is.EqualTo(1), "考え始めてから移り終えるまでに見えた考え中のクリップが 1 つではない: " + string.Join(",", others));
            AssertTokens(snapshots.Last(), new[] { others[0] }, "考え中のクリップへ移り終えた");
            return others[0];
        }

        /// <summary>考え中を終え、通常のクリップだけに戻るまで（2.5 秒まで）進める。</summary>
        private static void StopThinking(Driver driver)
        {
            driver.Thinking = false;
            var back = driver.Step(Frame);
            for (var waited = Frame; waited < 2.5f && !(back.Count > 0 && back.Tokens.All(IsNormalToken)); waited += Frame)
            {
                back = driver.Step(Frame);
            }

            Assert.That(back.Count, Is.GreaterThan(0), "前提: 自作の待機が見えている " + back);
            Assert.That(back.Tokens.All(IsNormalToken), Is.True, "前提: 通常のクリップだけに戻った " + back);
        }

        private static List<long> ThinkStarts(Driver driver, int count)
        {
            var tokens = new List<long>();
            for (var i = 0; i < count; i++)
            {
                tokens.Add(ThinkClipAtStart(driver));
                StopThinking(driver);
            }

            return tokens;
        }

        // ---- 考え中のクリップへ移る ----

        /// <summary>SetThinking は、次の Advance までは層を変えない。</summary>
        [Test]
        public void SetThinking_DoesNotChangeLayers_UntilTheNextAdvance()
        {
            var driver = Started();
            var before = driver.Now;

            driver.Sequence.SetThinking(true);
            var after = driver.Now;

            Assert.That(after.Tokens, Is.EqualTo(before.Tokens));
            Assert.That(after.Layers[0].Weight, Is.EqualTo(before.Layers[0].Weight));
        }

        /// <summary>考え中で話していないと、考え中のクリップへ Time 0 から 0.5 秒で移る。</summary>
        [Test]
        public void Advance_MovesToThinkClipFromTimeZeroOverHalfASecond_WhenThinkingStarts()
        {
            var driver = Started();
            driver.Thinking = true;

            var quarter = driver.Run(0.25f).Last();
            AssertTokens(quarter, new[] { A, H }, "A から H へ");
            Assert.That(quarter.Layers[1].Time, Is.EqualTo(0.25f).Within(Slack), "H は Time 0 から " + quarter);
            Assert.That(quarter.Of(H), Is.EqualTo(0.5f).Within(2f * Slack), "0.5 秒で移る " + quarter);

            var done = driver.Run(0.3f).Last();
            AssertTokens(done, new[] { H }, "移り終えた");
            Assert.That(done.Layers[0].Time, Is.EqualTo(0.55f).Within(Slack));
        }

        /// <summary>考え中で話していない間は、考え中のクリップを自分自身へ 1 秒で混ぜて繰り返し、通常のクリップにも話す間用のクリップにも戻らない。</summary>
        [Test]
        public void Advance_LoopsThinkClipWithItselfAndShowsNoOtherClip_WhileThinkingWithoutTalking()
        {
            var driver = ThinkingOnH();

            var snapshots = driver.Run(20f);

            Assert.That(snapshots.Any(s => s.Has(A) || s.Has(B) || s.Has(C)), Is.False, "考え中は通常のクリップに戻らない");
            Assert.That(snapshots.Any(s => s.Has(T) || s.Has(U)), Is.False, "話していないので話す間用のクリップは出ない");
            Assert.That(snapshots.All(s => s.Count >= 1), Is.True);

            // H は 1.2 秒に始まり、H の Time 5 秒（6.2 秒）から自分自身へ 1 秒で混ぜる
            var loop = Started();
            loop.Thinking = true;
            var now = loop.RunTo(1.2 + 5.5);
            AssertTokens(now, new[] { H, H }, "H から H へ");
            Assert.That(now.Layers[0].Time, Is.EqualTo(5.5f).Within(Slack), now.ToString());
            Assert.That(now.Layers[1].Time, Is.EqualTo(0.5f).Within(Slack), now.ToString());
            Assert.That(now.Of(H), Is.EqualTo(1f).Within(Tolerance));
        }

        /// <summary>考え中に自作の待機の押さえ（歩きが求める）があっても、考え中のクリップへ移る。</summary>
        [Test]
        public void Advance_MovesToThinkClip_WhenThinkingStartsWhileHeld()
        {
            var driver = Started();
            driver.Hold = true;
            driver.Thinking = true;

            var now = driver.Run(0.6f).Last();

            AssertTokens(now, new[] { H }, "押さえの間も考え中のクリップへ");
        }

        // ---- 話し始め・考え終わり ----

        /// <summary>考え中に話し始めると、考え中のクリップから話す間用のクリップへ 0.5 秒で移る。</summary>
        [Test]
        public void Advance_MovesFromThinkClipToTalkClipOverHalfASecond_WhenTalkingStartsWhileThinking()
        {
            var driver = ThinkingOnH();
            driver.Talking = true;

            var quarter = driver.Run(0.25f).Last();
            AssertTokens(quarter, new[] { H, T }, "H から T へ");
            Assert.That(quarter.Of(T), Is.EqualTo(0.5f).Within(2f * Slack), "0.5 秒で移る " + quarter);

            var done = driver.Run(0.3f).Last();
            AssertTokens(done, new[] { T }, "移り終えた");
        }

        /// <summary>考え中でも、話している間は話す間用のクリップを繰り返し、考え中のクリップは出ない。</summary>
        [Test]
        public void Advance_KeepsTheTalkClip_WhileTalkingAndThinking()
        {
            var driver = Started();
            driver.Talking = true;
            driver.Thinking = true;

            var snapshots = driver.Run(20f);

            Assert.That(snapshots.Skip(60).Any(s => s.Has(H)), Is.False, "話す方が優先");
            Assert.That(snapshots.Skip(60).Any(s => s.Has(A) || s.Has(B) || s.Has(C)), Is.False, "話している間は通常のクリップに戻らない");
            AssertTokens(snapshots[59], new[] { T }, "話し始めて 1 秒で T だけ");
        }

        /// <summary>話さずに考え中が終わると、通常の順の次のクリップへ、待たずに 1 秒で戻る。</summary>
        [Test]
        public void Advance_ReturnsToTheNextNormalClipOverOneSecond_WhenThinkingEndsWithoutTalking()
        {
            var driver = ThinkingOnH();
            driver.Thinking = false;

            var half = driver.Run(0.5f).Last();
            AssertTokens(half, new[] { H, B }, "考え始める前の位置（A）の次の B へ");
            Assert.That(half.Of(B), Is.EqualTo(0.5f).Within(Slack), "1 秒で移る " + half);
            Assert.That(half.Layers[1].Time, Is.EqualTo(0.5f).Within(Slack), "B は Time 0 から " + half);

            var done = driver.Run(0.55f).Last();
            AssertTokens(done, new[] { B }, "移り終えた");
        }

        /// <summary>通常のクリップ同士の混ぜの途中で考え始めると、その混ぜを終えてから考え中のクリップへ移り、考え終わると混ぜた先の次のクリップへ戻る。</summary>
        [Test]
        public void Advance_ReturnsToTheClipAfterTheCrossFadeTarget_WhenThinkingStartedDuringACrossFade()
        {
            // A→B の混ぜは 3 秒に始まる
            var driver = Started();
            var crossFade = driver.RunTo(3.2);
            AssertTokens(crossFade, new[] { A, B }, "前提: A から B へ混ぜている");

            driver.Thinking = true;
            var thinking = driver.Run(1.5f).Last();
            AssertTokens(thinking, new[] { H }, "混ぜを終えてから H へ");

            driver.Thinking = false;
            var back = driver.Run(1.05f).Last();
            AssertTokens(back, new[] { C }, "混ぜた先（B）の次の C へ戻る");
        }

        /// <summary>話し終えたときにまだ考え中なら、話す間の保ちが切れた後、通常のクリップを挟まずに考え中のクリップへ移る。</summary>
        [Test]
        public void Advance_MovesFromTalkClipToThinkClipWithoutNormalClips_WhenTalkingEndsWhileStillThinking()
        {
            var driver = Started();
            driver.Talking = true;
            driver.Thinking = true;
            driver.RunTo(2.5);
            AssertTokens(driver.Now, new[] { T }, "前提: T だけ");

            driver.Talking = false;
            var snapshots = driver.Run(IdleSequence.TalkHoldSeconds + 1.2f);

            Assert.That(snapshots.Any(s => s.Has(A) || s.Has(B) || s.Has(C)), Is.False, "考え中は通常のクリップを出さない");
            AssertTokens(snapshots.Last(), new[] { H }, "保ちが切れた後に H へ");
        }

        // ---- Think/ が空なら通常の順がそのまま進む ----

        /// <summary>考え中のクリップが無ければ（空・null・長さが正で有限でないものだけ）、考え中でも、考え中でないときと毎フレーム同じ層になる。</summary>
        [TestCase("empty")]
        [TestCase("null")]
        [TestCase("invalid")]
        public void Advance_ShowsTheSameLayersAsNotThinking_WhenThereAreNoValidThinkClips(string kind)
        {
            IdleClip[] think;
            switch (kind)
            {
                case "empty":
                    think = None();
                    break;
                case "null":
                    think = null;
                    break;
                default:
                    think = new[] { new IdleClip(H, 0f), new IdleClip(J, -1f), new IdleClip(J + 1, float.NaN), new IdleClip(J + 2, float.PositiveInfinity) };
                    break;
            }

            var thinking = new Driver(Normal3(), Talk2(), think) { Thinking = true };
            var baseline = new Driver(Normal3(), Talk2(), None());

            for (var i = 0; i < 30 * 60; i++)
            {
                var a = thinking.Step(Frame);
                var b = baseline.Step(Frame);
                var because = "Think/ " + kind + " t=" + thinking.Elapsed.ToString("0.###") + ": 考え中 " + a + " / 考え中でない " + b;
                Assert.That(a.Tokens, Is.EqualTo(b.Tokens), because);
                for (var l = 0; l < a.Count; l++)
                {
                    Assert.That(a.Layers[l].Time, Is.EqualTo(b.Layers[l].Time).Within(1e-5f), because);
                    Assert.That(a.Layers[l].Weight, Is.EqualTo(b.Layers[l].Weight).Within(1e-5f), because);
                }
            }
        }

        /// <summary>考え中のクリップが無くても、考え中に話せば話す間用のクリップへ移る。</summary>
        [Test]
        public void Advance_MovesToTalkClip_WhenTalkingWhileThinkingWithoutThinkClips()
        {
            var driver = Started(Normal3(), Talk2(), None());
            driver.Thinking = true;
            driver.Talking = true;

            var now = driver.Run(0.6f).Last();

            AssertTokens(now, new[] { T }, "話す間用のクリップへ");
        }

        /// <summary>通常のクリップが無ければ、考え中のクリップがあっても自作の待機は何も出さない（本家の待機のまま）。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Advance_ShowsNothing_WhenNormalListIsEmptyEvenWithThinkClips(bool useNull)
        {
            var driver = new Driver(useNull ? null : None(), Talk2(), Think1()) { Thinking = true };

            var snapshots = driver.Run(10f);

            var shown = snapshots.FirstOrDefault(s => s.Count > 0);
            Assert.That(shown, Is.Null, "通常のクリップが無いのに層がある: " + shown);
        }

        // ---- 待機以外 ----

        /// <summary>考え中でも、待機でなくなると自作の待機ごと下がり、待機に戻ると考え中のクリップが出る。</summary>
        [Test]
        public void Advance_LeavesWithTheThinkClipAndShowsItAgain_WhenIdleChangesWhileThinking()
        {
            var driver = ThinkingOnH();
            driver.Idle = false;

            var away = driver.Run(IdleSequence.LeaveIdleSeconds + 0.05f).Last();
            Assert.That(away.Count, Is.Zero, "待機でない間は何も出さない " + away);

            driver.Run(2f);
            driver.Idle = true;
            var back = driver.Run(1f).Last();
            AssertTokens(back, new[] { H }, "待機に戻ると H");
            Assert.That(back.Own, Is.EqualTo(1f).Within(Tolerance), back.ToString());
        }

        // ---- 考え始めるたびに名前の順で次のクリップ ----

        /// <summary>はじめて考え始めるときは、一覧の順ではなく名前が最小の考え中のクリップを使う。</summary>
        [Test]
        public void Advance_StartsWithTheThinkClipWhoseNameIsSmallest_WhenThinkingStartsForTheFirstTime()
        {
            var think = Named(100, "think_c", "think_a", "think_b");
            var driver = Started(RestOnly(), None(), think);

            var token = ThinkClipAtStart(driver);

            Assert.That(token, Is.EqualTo(101L), "名前が最小の think_a");
        }

        /// <summary>考え始めるたびに、名前の順で前回の次のクリップを使い、最後の次は最小の名前へ戻る。</summary>
        [Test]
        public void Advance_MovesToTheThinkClipWithTheNextNameAndWrapsToTheSmallest_EachTimeThinkingStartsAgain()
        {
            // 一覧の順は b, c, a。名前の順は a(102), b(100), c(101)
            var think = Named(100, "think_b", "think_c", "think_a");
            var driver = Started(RestOnly(), None(), think);

            var starts = ThinkStarts(driver, 7);

            Assert.That(starts, Is.EqualTo(new[] { 102L, 100L, 101L, 102L, 100L, 101L, 102L }), string.Join(",", starts));
        }

        /// <summary>長さが正で有限でない考え中のクリップは選ばず、有効なものが 1 本なら毎回それを使う。</summary>
        [Test]
        public void Advance_UsesTheOnlyValidThinkClipEveryTime_WhenOthersHaveInvalidLengths()
        {
            var think = new[] { new IdleClip(100, 0f, "think_a"), new IdleClip(101, 6f, "think_b"), new IdleClip(102, float.NaN, "think_c") };
            var driver = Started(RestOnly(), None(), think);

            var starts = ThinkStarts(driver, 3);

            Assert.That(starts, Is.EqualTo(new[] { 101L, 101L, 101L }), string.Join(",", starts));
        }

        /// <summary>考え中のクリップの名前の順は、話す間用のクリップの名前の順と別に覚える（間に話し始めても、考え中は前回の考え始めの次）。</summary>
        [Test]
        public void Advance_RemembersThinkAndTalkNamesSeparately()
        {
            var think = Named(100, "a", "b", "c");
            var talk = Named(200, "talk_a", "talk_b");
            var driver = Started(RestOnly(), talk, think);
            var order = new List<long>();

            for (var round = 0; round < 3; round++)
            {
                order.Add(ThinkClipAtStart(driver));
                StopThinking(driver);

                driver.Talking = true;
                var talking = driver.Run(1.2f).Last();
                Assert.That(talking.Count, Is.EqualTo(1), "前提: 話す間用のクリップだけ " + talking);
                order.Add(talking.Tokens[0]);
                driver.EndTalking();
                var back = driver.Run(2.5f).Last();
                Assert.That(back.Tokens.All(IsNormalToken), Is.True, "前提: 通常のクリップに戻った " + back);
            }

            Assert.That(order, Is.EqualTo(new[] { 100L, 200L, 101L, 201L, 102L, 200L }), string.Join(",", order));
        }

        // ---- 使っているクリップと一覧の差し替え ----

        /// <summary>使っている一覧と、最初に戻るのを待っている一覧の考え中のクリップは、まだ使う（IsInUse が true）。</summary>
        [Test]
        public void IsInUse_IsTrue_ForThinkClipsOfTheActiveAndPendingLists()
        {
            var driver = Started();
            Assert.That(driver.Sequence.IsInUse(H), Is.True, "使っている一覧の H");

            driver.SetClips(Normal3(), Talk2(), new[] { new IdleClip(J, 6f, "think_2") });

            Assert.That(driver.Sequence.IsInUse(J), Is.True, "待っている一覧の J");
            Assert.That(driver.Sequence.IsInUse(H), Is.True, "最初に戻るまでは H もまだ使う");
        }

        /// <summary>長さが正で有限でない考え中のクリップは、使っていない（IsInUse が false）。</summary>
        [Test]
        public void IsInUse_IsFalse_ForThinkClipsDroppedForInvalidLength()
        {
            var driver = new Driver(Normal3(), Talk2(), new[] { new IdleClip(H, 0f), new IdleClip(J, float.NaN) });

            Assert.That(driver.Sequence.IsInUse(H), Is.False);
            Assert.That(driver.Sequence.IsInUse(J), Is.False);
        }

        /// <summary>通常のクリップを使っている間に渡した考え中の一覧は、通常の順が最初に戻るまで待ち、それまでの考え始めは前の一覧を使う。</summary>
        [Test]
        public void SetClips_WaitsUntilTheOrderReturnsToFirst_ForTheThinkList()
        {
            var driver = Started();
            driver.SetClips(Normal3(), Talk2(), new[] { new IdleClip(J, 6f, "think_2") });

            driver.Thinking = true;
            var before = driver.Run(1f).Last();
            AssertTokens(before, new[] { H }, "最初に戻るまでは前の一覧の H");

            // 考え終わって B（2.2 秒）、C（6.2 秒）、最初の A（11.2 秒）へ進み、そこで一覧が入れ替わる
            driver.Thinking = false;
            driver.RunTo(13.5);
            Assert.That(driver.Sequence.IsInUse(H), Is.False, "前提: 一覧が入れ替わった " + driver.Now);

            driver.Thinking = true;
            var after = driver.Run(1f).Last();
            AssertTokens(after, new[] { J }, "入れ替わった後は J");
        }

        // ---- 判定の不変条件 ----

        /// <summary>
        /// 話す・考える・待機の出入り・cancel がどんな順で来ても、層は範囲内で寄与は跳ばない。
        /// 考え中で話していない状態が十分に続けば考え中のクリップだけが、考え中でも話してもいない状態が十分に続けば通常のクリップだけが見える。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(20261130)]
        public void Advance_KeepsLayersBoundedAndShowsTheThinkClipOnlyWhileThinkingWithoutTalking_ForRandomOperations(int seed)
        {
            var random = new Random(seed);
            var think = Named(100, "think_a", "think_b");
            var driver = Started(Normal3(), Talk2(), think);

            // 状態が変わってからの時間。待機に戻った直後と話し終えた直後（保ち）は移り途中なので見ない
            const double Settled = 3.0;
            double sinceThinking = 0, sinceTalking = 0, sinceIdle = 0;
            var checkedThinking = 0;
            var checkedNormal = 0;

            for (var i = 0; i < 30000; i++)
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
                    driver.Idle = !driver.Idle;
                    sinceIdle = 0;
                }

                var delta = random.NextDouble() < 0.05 ? (float)(random.NextDouble() * 0.2) : Frame;
                var now = driver.Step(delta);
                var step = Clamped(delta);
                sinceThinking += step;
                sinceTalking += step;
                sinceIdle += step;

                var steady = driver.Idle && sinceIdle >= Settled && !driver.Talking && sinceTalking >= IdleSequence.TalkHoldSeconds + Settled && sinceThinking >= Settled;
                if (!steady)
                {
                    continue;
                }

                var because = "seed " + seed + " t=" + driver.Elapsed.ToString("0.###") + " thinking " + driver.Thinking + " " + now;
                Assert.That(now.Count, Is.GreaterThan(0), because);
                if (driver.Thinking)
                {
                    Assert.That(now.Tokens.All(t => t >= 100 && t < 102), Is.True, "考え中のクリップだけのはず: " + because);
                    checkedThinking++;
                }
                else
                {
                    Assert.That(now.Tokens.All(IsNormalToken), Is.True, "通常のクリップだけのはず: " + because);
                    checkedNormal++;
                }
            }

            Assert.That(checkedThinking, Is.GreaterThan(0), "seed " + seed + ": 考え中で落ち着いたフレームが 1 つも無い（乱数の組み立てを見直す）");
            Assert.That(checkedNormal, Is.GreaterThan(0), "seed " + seed + ": 考え中でなく落ち着いたフレームが 1 つも無い（乱数の組み立てを見直す）");
        }
    }
}
