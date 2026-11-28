using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 窓に座っている間、本家の seatOffsetPx を、VRMate の座面の点と本家の座面の点のずれ（gapPx。正は VRMate の点のほうが下）から直接求めて書く。
    /// 望む値は「本家の値 − gapPx」を本家の値 ± MaxOffsetPx に収めた値で、いまの値から Deadband より離れているときだけ書く。過去の呼び出しによらない。
    /// 測れないとき（hasGap が偽・gapPx が非有限）は動かさない。座り終え・相手の交代・null・Release では、
    /// 相手を最初に受け取ったときに読んだ本家の値をビット単位で書き戻す。相手は参照で見分ける。
    /// </summary>
    public class SeatOffsetTests
    {
        private const float Tolerance = 1e-3f;

        /// <summary>SeatOffsetPx の値を持ち、setter が呼ばれるたびに書き込みとして記録する。</summary>
        private sealed class FakeSeat : ISeatTarget
        {
            private readonly string _name;
            private readonly string _equalityKey;
            private float _value;

            /// <param name="equalityKey">null でなければ、同じ鍵を持つ別のインスタンスと Equals / GetHashCode で等しくなる。</param>
            public FakeSeat(string name, float value, string equalityKey = null)
            {
                _name = name;
                _value = value;
                _equalityKey = equalityKey;
            }

            public float SeatOffsetPx
            {
                get { return _value; }
                set
                {
                    WriteCount++;
                    _value = value;
                }
            }

            public float Value
            {
                get { return _value; }
            }

            public int WriteCount { get; private set; }

            /// <summary>シーンが値を決め直したことにする（書き込みとしては数えない）。</summary>
            public void SetByScene(float value)
            {
                _value = value;
            }

            public override bool Equals(object obj)
            {
                if (ReferenceEquals(this, obj))
                {
                    return true;
                }

                var other = obj as FakeSeat;
                return other != null && _equalityKey != null && _equalityKey == other._equalityKey;
            }

            public override int GetHashCode()
            {
                return _equalityKey == null ? base.GetHashCode() : _equalityKey.GetHashCode();
            }

            public override string ToString()
            {
                return _name;
            }
        }

        private sealed class Original
        {
            public Original(string label, float value)
            {
                Label = label;
                Value = value;
            }

            public string Label { get; private set; }

            public float Value { get; private set; }
        }

        private static int Bits(float value)
        {
            return BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        }

        private static float FromBits(int bits)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        private static readonly float NegativeZero = FromBits(unchecked((int)0x80000000));

        /// <summary>
        /// 本家の値としてありうる px。2 進で割り切れない値と -0 を含める。
        /// 37.3・-12.7 は「+ MaxOffsetPx」を float にすると上限の外へ、12.7・-37.3・0.1 は「− MaxOffsetPx」を float にすると下限の外へ丸まる。
        /// </summary>
        private static readonly Original[] Originals =
        {
            new Original("+0", 0f),
            new Original("-0", NegativeZero),
            new Original("37.3", 37.3f),
            new Original("-12.7", -12.7f),
            new Original("12.7", 12.7f),
            new Original("-37.3", -37.3f),
            new Original("0.1", 0.1f),
            new Original("250", 250f),
        };

        /// <summary>「本家の値 + MaxOffsetPx」を float にすると上限より上に丸まる本家の値。</summary>
        private static readonly float[] OriginalsRoundingOutAboveUpperLimit = { 37.3f, -12.7f };

        /// <summary>「本家の値 − MaxOffsetPx」を float にすると下限より下に丸まる本家の値。</summary>
        private static readonly float[] OriginalsRoundingOutBelowLowerLimit = { 12.7f, -37.3f, 0.1f };

        /// <summary>測れないずれとして扱う値。符号・ペイロードの違う NaN を含める。</summary>
        private static readonly Original[] NonFiniteGaps =
        {
            new Original("float.NaN", float.NaN),
            new Original("NaN 0x7FC00123", FromBits(0x7FC00123)),
            new Original("NaN 0xFFC00456", FromBits(unchecked((int)0xFFC00456))),
            new Original("+Inf", float.PositiveInfinity),
            new Original("-Inf", float.NegativeInfinity),
        };

        /// <summary>望む値がいまの値から不感帯より離れるずれ（符号はテスト側で両方与える）。</summary>
        private static readonly float[] GapsOutsideDeadband = { 1.5f, 3.37f, 40f, 80f, 225f, 1999.5f };

        /// <summary>望む値が本家の値 ± MaxOffsetPx の外に出るずれ（符号はテスト側で両方与える）。</summary>
        private static readonly float[] GapsBeyondMaxOffset = { 2000.5f, 5000f, 1e6f, float.MaxValue };

        /// <summary>望む値がいまの値から不感帯以内に収まるずれ（ちょうど ±Deadband を含む）。</summary>
        private static float[] GapsWithinDeadband()
        {
            return new[]
            {
                0f,
                NegativeZero,
                float.Epsilon,
                -float.Epsilon,
                SeatOffset.Deadband * 0.5f,
                -SeatOffset.Deadband * 0.5f,
                SeatOffset.Deadband,
                -SeatOffset.Deadband,
            };
        }

        /// <summary>仕様の式で、望む値を double で求める（本家の値 − gap を、本家の値 ± MaxOffsetPx に収める）。</summary>
        private static double Desired(double original, double gap)
        {
            return Math.Max(original - SeatOffset.MaxOffsetPx, Math.Min(original + SeatOffset.MaxOffsetPx, original - gap));
        }

        /// <summary>本家の値 ±Deadband がどちらも float でちょうど表せる（不感帯の境界がどちらの精度で比べても同じになる）。</summary>
        private static bool HasExactDeadbandBoundaries(float original)
        {
            return (double)(float)((double)original - SeatOffset.Deadband) == (double)original - SeatOffset.Deadband
                && (double)(float)((double)original + SeatOffset.Deadband) == (double)original + SeatOffset.Deadband;
        }

        /// <summary>隣の float（up が真なら大きい側）。0 と非有限は渡さない。</summary>
        private static float Adjacent(float value, bool up)
        {
            return FromBits(Bits(value) + ((value > 0f) == up ? 1 : -1));
        }

        /// <summary>
        /// 望む値が「本家の値 ∓ Deadband」の 1 つ外側の float になるずれ。sign が正なら正のずれ（望む値は本家の値より下）。
        /// HasExactDeadbandBoundaries を満たす本家の値にだけ使う。
        /// </summary>
        private static float GapJustOutsideDeadband(float original, int sign)
        {
            var boundary = (float)((double)original - sign * (double)SeatOffset.Deadband);
            var outside = Adjacent(boundary, sign < 0);
            var gap = (float)((double)original - outside);
            Assert.That((double)gap, Is.EqualTo((double)original - outside), "前提: 不感帯のすぐ外側のずれが float で表せる（本家の値 " + original + "）");
            return gap;
        }

        private static void AssertSameBits(float expected, FakeSeat seat, string because)
        {
            var actual = seat.Value;
            Assert.That(
                Bits(actual),
                Is.EqualTo(Bits(expected)),
                because + "（" + seat + " の値がビット単位で一致しない: 期待 0x" + Bits(expected).ToString("X8") + " = " + expected + " / 実際 0x" + Bits(actual).ToString("X8") + " = " + actual + "）");
        }

        private static void AssertNear(double expected, FakeSeat seat, string because)
        {
            Assert.That((double)seat.Value, Is.EqualTo(expected).Within(Tolerance), because + "（" + seat + "）");
        }

        private static void AssertWithinLimit(float original, FakeSeat seat, string because)
        {
            Assert.That(
                (double)seat.Value,
                Is.InRange((double)original - SeatOffset.MaxOffsetPx, (double)original + SeatOffset.MaxOffsetPx),
                because + "（" + seat + " = " + seat.Value.ToString("R") + " が本家の値 " + original.ToString("R") + " ± MaxOffsetPx を超えた）");
        }

        /// <summary>書いた値が望む値（本家の値 ± MaxOffsetPx の内側）であること。</summary>
        private static void AssertDesired(float original, float gap, FakeSeat seat, string because)
        {
            AssertWithinLimit(original, seat, because);
            AssertNear(Desired(original, gap), seat, because + "、望む値 = 本家の値 − ずれ");
        }

        // ---- 座面の点の高さ ----

        [Test]
        [Description("座面の点の高さは、腰の高さから太ももの骨の長さ × ButtRatio を引いた値になる")]
        public void Height_IsHipsMinusUpperLegTimesButtRatio()
        {
            var cases = new[]
            {
                new[] { 1.0f, 0.4f },
                new[] { 0f, 0f },
                new[] { 0.93f, 0.37f },
                new[] { -2.5f, 0.8f },
                new[] { 100f, 0f },
                new[] { 12.75f, 3.3f },
            };

            foreach (var c in cases)
            {
                var hipsY = c[0];
                var upperLegLength = c[1];
                var expected = (double)hipsY - (double)upperLegLength * SeatPoint.ButtRatio;

                var actual = SeatPoint.Height(hipsY, upperLegLength);

                Assert.That((double)actual, Is.EqualTo(expected).Within(1e-5), "hipsY " + hipsY + " upperLegLength " + upperLegLength);
            }
        }

        [Test]
        [Description("太ももの骨の長さが 0 のとき、座面の点の高さは腰の高さとビット単位で等しい")]
        public void Height_EqualsHips_WhenUpperLegLengthIsZero()
        {
            foreach (var hipsY in new[] { 0f, 1.25f, -0.37f, 512.5f })
            {
                var actual = SeatPoint.Height(hipsY, 0f);

                Assert.That(Bits(actual), Is.EqualTo(Bits(hipsY)), "hipsY " + hipsY + " 実際 " + actual);
            }
        }

        // ---- 不感帯の外側：望む値にする ----

        [Test]
        [Description("座っていて測れるとき、望む値（本家の値 − ずれ）がいまの値から不感帯より離れていれば、SeatOffsetPx は 1 回の呼び出しで望む値になる")]
        public void Apply_SetsDesiredValue_WhenDesiredIsOutsideDeadbandOfCurrent()
        {
            foreach (var original in Originals)
            {
                foreach (var magnitude in GapsOutsideDeadband)
                {
                    foreach (var gap in new[] { magnitude, -magnitude })
                    {
                        var because = "本家の値 " + original.Label + "、ずれ " + gap.ToString("R");
                        var seat = new FakeSeat("A", original.Value);
                        var offset = new SeatOffset();

                        offset.Apply(seat, true, true, gap);

                        AssertDesired(original.Value, gap, seat, because);
                        Assert.That(seat.WriteCount, Is.EqualTo(1), because + "、書いた回数");
                    }
                }
            }
        }

        [Test]
        [Description("座っていて正のずれ（VRMate の点が下）があるとき、SeatOffsetPx は減り、負のずれがあるときは増える")]
        public void Apply_DecreasesForPositiveGapAndIncreasesForNegativeGap()
        {
            foreach (var original in Originals)
            {
                foreach (var magnitude in GapsOutsideDeadband.Concat(GapsBeyondMaxOffset))
                {
                    var because = "本家の値 " + original.Label + "、|ずれ| " + magnitude.ToString("R");

                    var below = new FakeSeat("下にある", original.Value);
                    new SeatOffset().Apply(below, true, true, magnitude);
                    Assert.That(below.Value, Is.LessThan(original.Value), because + "、正のずれで減らない");

                    var above = new FakeSeat("上にある", original.Value);
                    new SeatOffset().Apply(above, true, true, -magnitude);
                    Assert.That(above.Value, Is.GreaterThan(original.Value), because + "、負のずれで増えない");
                }
            }
        }

        [Test]
        [Description("座ったままずれが大きく飛んでも、そのたびに 1 回の呼び出しで新しいずれの望む値になる")]
        public void Apply_SetsDesiredValueInOneCall_WhenGapJumps()
        {
            var gaps = new[] { 225f, -225f, 5000f, -5000f, 37.3f, -1999.5f, 3.3f, 150f };

            foreach (var original in Originals)
            {
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();

                for (var frame = 0; frame < gaps.Length; frame++)
                {
                    offset.Apply(seat, true, true, gaps[frame]);

                    AssertDesired(original.Value, gaps[frame], seat, "本家の値 " + original.Label + "、frame " + frame + " ずれ " + gaps[frame]);
                }
            }
        }

        // ---- 不感帯の内側：書かない ----

        [Test]
        [Description("望む値がいまの値から不感帯以内（ちょうど ±Deadband を含む）のとき、SeatOffsetPx には書かない")]
        public void Apply_DoesNotWrite_WhenDesiredIsWithinDeadbandOfCurrent()
        {
            var checkedOriginals = 0;
            foreach (var original in Originals.Where(o => HasExactDeadbandBoundaries(o.Value)))
            {
                checkedOriginals++;
                foreach (var gap in GapsWithinDeadband())
                {
                    var because = "本家の値 " + original.Label + "、ずれ " + gap.ToString("R");
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();

                    for (var frame = 0; frame < 3; frame++)
                    {
                        offset.Apply(seat, true, true, gap);
                        AssertSameBits(original.Value, seat, because + "、frame " + frame);
                    }

                    Assert.That(seat.WriteCount, Is.EqualTo(0), because + "、書いた回数");
                }
            }

            Assert.That(checkedOriginals, Is.GreaterThanOrEqualTo(6), "前提: 不感帯の境界がちょうど表せる本家の値で確かめている");
        }

        [Test]
        [Description("望む値がいまの値から不感帯のすぐ外側（±Deadband の 1 つ外の float）のときは、SeatOffsetPx を望む値にする")]
        public void Apply_SetsDesiredValue_WhenDesiredIsJustOutsideDeadbandOfCurrent()
        {
            var checkedOriginals = 0;
            foreach (var original in Originals.Where(o => HasExactDeadbandBoundaries(o.Value)))
            {
                checkedOriginals++;
                foreach (var sign in new[] { 1, -1 })
                {
                    var gap = GapJustOutsideDeadband(original.Value, sign);
                    var because = "本家の値 " + original.Label + "、ずれ " + gap.ToString("R");
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();

                    offset.Apply(seat, true, true, gap);

                    AssertSameBits((float)Desired(original.Value, gap), seat, because);
                    Assert.That(seat.WriteCount, Is.EqualTo(1), because + "、書いた回数");
                }
            }

            Assert.That(checkedOriginals, Is.GreaterThanOrEqualTo(6), "前提: 不感帯の境界がちょうど表せる本家の値で確かめている");
        }

        [Test]
        [Description("望む値にしたあとでずれが 1 px 未満ゆれても、SeatOffsetPx には書かない")]
        public void Apply_DoesNotWrite_WhenGapJittersWithinDeadbandAfterSetting()
        {
            var jitter = new[] { 100.5f, 99.5f, 100.9f, 99.1f, 100.25f, 100f, 99.75f };

            foreach (var original in Originals)
            {
                var because = "本家の値 " + original.Label;
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();
                offset.Apply(seat, true, true, 100f);
                var set = seat.Value;
                AssertDesired(original.Value, 100f, seat, because + "、前提: 望む値になっている");
                var writes = seat.WriteCount;

                foreach (var gap in jitter)
                {
                    offset.Apply(seat, true, true, gap);
                    AssertSameBits(set, seat, because + "、ずれ " + gap);
                }

                Assert.That(seat.WriteCount, Is.EqualTo(writes), because + "、ゆれの間に書いた");
            }
        }

        [Test]
        [Description("ずれがゆっくり変わるとき、望む値がいまの値から不感帯を超えたときだけ書き、そのとき望む値ちょうどになる")]
        public void Apply_WritesOnlyWhenDesiredLeavesDeadband_ForSlowlyChangingGap()
        {
            // 書くと決まる位置（100 → 101.2 → 102.4 → 103.6）と、その間の書かない位置。
            var gaps = new[] { 100f, 100.3f, 100.6f, 100.9f, 101.2f, 101.5f, 101.8f, 102.1f, 102.4f, 102.7f, 103.0f, 103.3f, 103.6f };
            var writesAt = new[] { 100f, 101.2f, 102.4f, 103.6f };

            foreach (var original in Originals)
            {
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();
                var lastWritten = 0f;

                for (var frame = 0; frame < gaps.Length; frame++)
                {
                    var because = "本家の値 " + original.Label + "、frame " + frame + " ずれ " + gaps[frame];
                    var writesBefore = seat.WriteCount;

                    offset.Apply(seat, true, true, gaps[frame]);

                    if (writesAt.Contains(gaps[frame]))
                    {
                        lastWritten = gaps[frame];
                        Assert.That(seat.WriteCount, Is.EqualTo(writesBefore + 1), because + "、不感帯を超えたのに書かない");
                    }
                    else
                    {
                        Assert.That(seat.WriteCount, Is.EqualTo(writesBefore), because + "、不感帯以内なのに書いた");
                    }

                    AssertDesired(original.Value, lastWritten, seat, because);
                }
            }
        }

        // ---- 過去の呼び出しによらない ----

        [Test]
        [Description("座ったまま同じずれを与え続けても、SeatOffsetPx は 1 回目の値から変わらない")]
        public void Apply_KeepsFirstValue_WhenSameGapRepeats()
        {
            foreach (var original in Originals)
            {
                foreach (var gap in new[] { 225f, -225f, 37.3f, -3.3f, 1999.5f, 5000f, -float.MaxValue })
                {
                    var because = "本家の値 " + original.Label + "、ずれ " + gap.ToString("R");
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();
                    offset.Apply(seat, true, true, gap);
                    var first = seat.Value;
                    AssertDesired(original.Value, gap, seat, because + "、1 回目");

                    for (var frame = 1; frame < 50; frame++)
                    {
                        offset.Apply(seat, true, true, gap);
                        AssertSameBits(first, seat, because + "、frame " + frame);
                    }

                    Assert.That(seat.WriteCount, Is.EqualTo(1), because + "、書いた回数");
                }
            }
        }

        [Test]
        [Description("それまでに与えたずれの並びが違っても、最後のずれが同じなら SeatOffsetPx はその望む値から不感帯以内にあり、最後に書いたなら望む値ちょうどで一致する")]
        public void Apply_DependsOnlyOnLastGap_RegardlessOfPrecedingGaps()
        {
            foreach (var original in Originals)
            {
                foreach (var last in new[] { 37.3f, -80f, 0f, 1999.5f })
                {
                    var histories = new List<KeyValuePair<string, float[]>>
                    {
                        new KeyValuePair<string, float[]>("いきなり", new float[0]),
                        new KeyValuePair<string, float[]>("225 から", new[] { 225f }),
                        new KeyValuePair<string, float[]>("-500, 3.3 から", new[] { -500f, 3.3f }),
                        new KeyValuePair<string, float[]>("上下の限界から", new[] { 5000f, -5000f }),
                        new KeyValuePair<string, float[]>("±MaxValue から", new[] { float.MaxValue, -float.MaxValue }),
                        new KeyValuePair<string, float[]>("ゆっくり近づく", new[] { last + 9f, last + 6f, last + 3f }),
                        new KeyValuePair<string, float[]>("NaN のあと", new[] { -40f, float.NaN }),
                        new KeyValuePair<string, float[]>("不感帯の内側の手前から", new[] { last + 0.6f }),
                        new KeyValuePair<string, float[]>("不感帯の内側を 2 つ", new[] { last - 0.9f, last - 0.2f }),
                    };

                    float? written = null;
                    foreach (var history in histories)
                    {
                        var because = "本家の値 " + original.Label + "、最後のずれ " + last + "、" + history.Key;
                        var seat = new FakeSeat("A", original.Value);
                        var offset = new SeatOffset();
                        foreach (var gap in history.Value)
                        {
                            offset.Apply(seat, true, true, gap);
                        }

                        var writesBefore = seat.WriteCount;
                        offset.Apply(seat, true, true, last);

                        AssertWithinLimit(original.Value, seat, because);
                        Assert.That(
                            Math.Abs((double)seat.Value - Desired(original.Value, last)),
                            Is.LessThanOrEqualTo(SeatOffset.Deadband + Tolerance),
                            because + "、望む値から不感帯以内にない（実際 " + seat.Value.ToString("R") + "）");

                        if (seat.WriteCount > writesBefore)
                        {
                            if (written.HasValue)
                            {
                                AssertSameBits(written.Value, seat, because + "、最後に書いた値が並びで変わった");
                            }

                            written = seat.Value;
                        }
                    }

                    Assert.That(written.HasValue, Is.True, "本家の値 " + original.Label + "、最後のずれ " + last + "、前提: 最後に書いた並びがある");
                }
            }
        }

        // ---- 座り終え：本家の値に戻す ----

        [Test]
        [Description("座り終えると、SeatOffsetPx は最初に読んだ本家の値にビット単位で戻る")]
        public void Apply_RestoresOriginalBits_WhenSittingEnds()
        {
            foreach (var original in Originals)
            {
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();
                offset.Apply(seat, true, true, 225f);
                offset.Apply(seat, true, true, -37.3f);
                offset.Apply(seat, true, true, 12.1f);
                Assert.That(Bits(seat.Value), Is.Not.EqualTo(Bits(original.Value)), "本家の値 " + original.Label + "、前提: 座っている間に動いている");

                offset.Apply(seat, false, true, 12.1f);

                AssertSameBits(original.Value, seat, "本家の値 " + original.Label + "、座り終えた");
            }
        }

        [Test]
        [Description("座り終えたときは、ずれの値や測れるかどうかに関係なく本家の値に戻る")]
        public void Apply_RestoresOriginalBits_WhenSittingEndsRegardlessOfMeasurement()
        {
            var endings = new List<KeyValuePair<string, KeyValuePair<bool, float>>>
            {
                new KeyValuePair<string, KeyValuePair<bool, float>>("測れる・ずれ 0", new KeyValuePair<bool, float>(true, 0f)),
                new KeyValuePair<string, KeyValuePair<bool, float>>("測れる・ずれ 225", new KeyValuePair<bool, float>(true, 225f)),
                new KeyValuePair<string, KeyValuePair<bool, float>>("測れる・ずれ 150（座っていたときと同じ）", new KeyValuePair<bool, float>(true, 150f)),
                new KeyValuePair<string, KeyValuePair<bool, float>>("測れない・ずれ -50", new KeyValuePair<bool, float>(false, -50f)),
                new KeyValuePair<string, KeyValuePair<bool, float>>("測れる・ずれ NaN", new KeyValuePair<bool, float>(true, float.NaN)),
                new KeyValuePair<string, KeyValuePair<bool, float>>("測れる・ずれ +Inf", new KeyValuePair<bool, float>(true, float.PositiveInfinity)),
            };

            foreach (var original in Originals)
            {
                foreach (var ending in endings)
                {
                    var because = "本家の値 " + original.Label + "、" + ending.Key;
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();
                    offset.Apply(seat, true, true, 150f);
                    Assert.That(Bits(seat.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: 座っている間に動いている");

                    offset.Apply(seat, false, ending.Value.Key, ending.Value.Value);

                    AssertSameBits(original.Value, seat, because);
                }
            }
        }

        [Test]
        [Description("一度も座っていない間は、SeatOffsetPx は本家の値のまま変わらない")]
        public void Apply_KeepsOriginalBits_WhileNeverSitting()
        {
            foreach (var original in Originals)
            {
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();

                foreach (var gap in new[] { 225f, -225f, 0f, 5000f, float.NaN })
                {
                    offset.Apply(seat, false, true, gap);
                    AssertSameBits(original.Value, seat, "本家の値 " + original.Label + "、ずれ " + gap);
                }
            }
        }

        [Test]
        [Description("最初の呼び出しで座っていても、覚える本家の値は書く前の値で、座り終えるとその値に戻る")]
        public void Apply_RemembersValueBeforeWriting_WhenFirstCallIsSitting()
        {
            foreach (var original in Originals)
            {
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();

                offset.Apply(seat, true, true, 225f);
                offset.Apply(seat, true, true, 225f);
                offset.Apply(seat, false, true, 0f);

                AssertSameBits(original.Value, seat, "本家の値 " + original.Label);
            }
        }

        [Test]
        [Description("座る→終える→座るをくり返しても、戻す値と上限の基準は最初に読んだ本家の値のまま変わらない")]
        public void Apply_KeepsFirstOriginal_AcrossRepeatedSittings()
        {
            foreach (var original in Originals)
            {
                var seat = new FakeSeat("A", original.Value);
                var offset = new SeatOffset();

                for (var round = 0; round < 3; round++)
                {
                    var because = "本家の値 " + original.Label + "、round " + round;
                    offset.Apply(seat, true, true, 225f);
                    offset.Apply(seat, true, true, 80f);
                    offset.Apply(seat, false, true, 80f);
                    AssertSameBits(original.Value, seat, because + "、座り終えた");
                }

                for (var frame = 0; frame < 200; frame++)
                {
                    offset.Apply(seat, true, true, 5000f);
                }

                AssertWithinLimit(original.Value, seat, "本家の値 " + original.Label + "、くり返したあと");
                AssertNear((double)original.Value - SeatOffset.MaxOffsetPx, seat, "本家の値 " + original.Label + "、くり返したあとの下限");
                offset.Apply(seat, false, true, 0f);
                AssertSameBits(original.Value, seat, "本家の値 " + original.Label + "、最後に座り終えた");
            }
        }

        // ---- 相手の交代・null・Release ----

        [Test]
        [Description("座ったまま相手が別の参照に替わると、前の相手は本家の値に戻り、以後書かれない")]
        public void Apply_RestoresPreviousTargetAndStopsWritingIt_WhenAnotherTargetArrivesWhileSitting()
        {
            foreach (var original in Originals)
            {
                var because = "A の本家の値 " + original.Label;
                var a = new FakeSeat("A", original.Value);
                var b = new FakeSeat("B", -55.5f);
                var offset = new SeatOffset();
                offset.Apply(a, true, true, 225f);
                Assert.That(Bits(a.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: A が動いている");

                offset.Apply(b, true, true, 225f);

                AssertSameBits(original.Value, a, because);

                var aWrites = a.WriteCount;
                offset.Apply(b, true, true, -30f);
                offset.Apply(b, true, false, 0f);
                offset.Apply(b, false, true, 0f);
                AssertSameBits(-55.5f, b, because + "、B が座り終えた");
                offset.Apply(b, true, true, 100f);

                Assert.That(a.WriteCount, Is.EqualTo(aWrites), because + "（手放した A に書き込んだ）");
                AssertSameBits(original.Value, a, because);
            }
        }

        [Test]
        [Description("座っていないときに相手が替わっても、前の相手は本家の値に戻り、以後書かれない")]
        public void Apply_RestoresPreviousTarget_WhenAnotherTargetArrivesNotSitting()
        {
            foreach (var original in Originals)
            {
                var because = "A の本家の値 " + original.Label;
                var a = new FakeSeat("A", original.Value);
                var b = new FakeSeat("B", 8.5f);
                var offset = new SeatOffset();
                offset.Apply(a, true, true, -225f);
                Assert.That(Bits(a.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: A が動いている");

                offset.Apply(b, false, true, 0f);

                AssertSameBits(original.Value, a, because);
                AssertSameBits(8.5f, b, because);

                var aWrites = a.WriteCount;
                offset.Apply(b, true, true, 50f);
                offset.Apply(b, false, true, 0f);

                Assert.That(a.WriteCount, Is.EqualTo(aWrites), because + "（手放した A に書き込んだ）");
                AssertSameBits(original.Value, a, because);
            }
        }

        [Test]
        [Description("前の相手に戻ると、その相手の値をあらためて読み、それぞれの相手が自分の本家の値に戻る")]
        public void Apply_KeepsEachTargetsOriginal_WhenSwitchingBackToEarlierTarget()
        {
            foreach (var original in Originals)
            {
                var because = "A の本家の値 " + original.Label;
                var a = new FakeSeat("A", original.Value);
                var b = new FakeSeat("B", 3.75f);
                var offset = new SeatOffset();

                for (var round = 0; round < 3; round++)
                {
                    var roundBecause = because + "、round " + round;
                    offset.Apply(a, true, true, 225f);
                    AssertSameBits(3.75f, b, roundBecause);

                    offset.Apply(b, true, true, -225f);
                    AssertSameBits(original.Value, a, roundBecause);

                    offset.Apply(a, true, true, 60f);
                    AssertSameBits(3.75f, b, roundBecause);

                    offset.Apply(a, false, true, 0f);
                    AssertSameBits(original.Value, a, roundBecause + "、A に戻ってから座り終えた");
                }
            }
        }

        [Test]
        [Description("Equals で等しい別インスタンスでも、相手は参照で見分け、それぞれ自分の本家の値に戻る")]
        public void Apply_TellsTargetsApartByReference_WhenTheyCompareEqual()
        {
            var a = new FakeSeat("A", 37.3f, "twin");
            var twin = new FakeSeat("A'", -12.7f, "twin");
            Assert.That(a.Equals(twin) && a.GetHashCode() == twin.GetHashCode(), Is.True, "前提: Equals で等しい別インスタンス");
            var offset = new SeatOffset();
            offset.Apply(a, true, true, 225f);

            offset.Apply(twin, true, true, 225f);

            AssertSameBits(37.3f, a, "Equals が等しくても別の相手");
            Assert.That(Bits(twin.Value), Is.Not.EqualTo(Bits(-12.7f)), "twin に書いていない");

            var aWrites = a.WriteCount;
            offset.Apply(twin, false, true, 0f);
            AssertSameBits(-12.7f, twin, "twin が座り終えた");
            Assert.That(a.WriteCount, Is.EqualTo(aWrites), "手放した A に書き込んだ");

            offset.Apply(a, true, true, 225f);
            offset.Apply(a, false, true, 0f);
            AssertSameBits(37.3f, a, "A に戻って座り終えた");
            AssertSameBits(-12.7f, twin, "A に戻った");
        }

        [Test]
        [Description("相手が替わる・受け取り直すと、望む値はそのときに読んだその相手の本家の値から求める")]
        public void Apply_ComputesDesiredFromValueReadOnReceiving_WhenTargetChangesOrIsReceivedAgain()
        {
            foreach (var original in Originals)
            {
                var because = "受け取ったときの値 " + original.Label;

                var a = new FakeSeat("A", 99.5f);
                var b = new FakeSeat("B", original.Value);
                var offset = new SeatOffset();
                offset.Apply(a, true, true, 225f);
                offset.Apply(b, true, true, 225f);
                AssertDesired(original.Value, 225f, b, because + "、別の相手に替わった");

                var twin = new FakeSeat("B'", original.Value, "twin");
                var twinOther = new FakeSeat("B''", 99.5f, "twin");
                offset.Apply(twinOther, true, true, -60f);
                offset.Apply(twin, true, true, -60f);
                AssertDesired(original.Value, -60f, twin, because + "、Equals で等しい別インスタンスに替わった");

                var c = new FakeSeat("C", 99.5f);
                offset.Apply(c, true, true, 225f);
                offset.Apply(null, true, true, 0f);
                c.SetByScene(original.Value);
                offset.Apply(c, true, true, 5000f);
                AssertDesired(original.Value, 5000f, c, because + "、null のあとで受け取り直した");

                var d = new FakeSeat("D", 99.5f);
                offset.Apply(d, true, true, 225f);
                offset.Release();
                d.SetByScene(original.Value);
                offset.Apply(d, true, true, -5000f);
                AssertDesired(original.Value, -5000f, d, because + "、Release のあとで受け取り直した");
            }
        }

        [Test]
        [Description("相手が null になると、前の相手は本家の値に戻り、null の間は誰にも書かない")]
        public void Apply_RestoresPreviousTargetAndWritesNothing_WhenTargetBecomesNull()
        {
            foreach (var original in Originals)
            {
                foreach (var sittingWithNull in new[] { true, false })
                {
                    var because = "A の本家の値 " + original.Label + "、Apply(null, " + sittingWithNull + ")";
                    var a = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();
                    offset.Apply(a, true, true, 225f);
                    Assert.That(Bits(a.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: A が動いている");

                    offset.Apply(null, sittingWithNull, true, 225f);

                    AssertSameBits(original.Value, a, because);

                    var aWrites = a.WriteCount;
                    offset.Apply(null, true, true, 225f);
                    offset.Apply(null, false, true, 0f);
                    offset.Apply(null, true, false, 0f);
                    offset.Release();

                    Assert.That(a.WriteCount, Is.EqualTo(aWrites), because + "（null の間に A に書き込んだ）");
                    AssertSameBits(original.Value, a, because);
                }
            }
        }

        [Test]
        [Description("最初から相手が null でも、例外を出さない")]
        public void Apply_DoesNotThrow_WhenFirstTargetIsNull()
        {
            var offset = new SeatOffset();

            Assert.DoesNotThrow(() => offset.Apply(null, true, true, 225f));
            Assert.DoesNotThrow(() => offset.Apply(null, false, false, float.NaN));
        }

        [Test]
        [Description("null のあとで同じ相手を受け取り直すと、そのときの値を読み直し、座り終えるとその値に戻る")]
        public void Apply_ReadsValueAgain_WhenTargetIsReceivedAgainAfterNull()
        {
            foreach (var original in Originals)
            {
                var because = "受け取り直したときの値 " + original.Label;
                var a = new FakeSeat("A", 99.5f);
                var offset = new SeatOffset();
                offset.Apply(a, true, true, 225f);
                offset.Apply(null, true, true, 0f);
                a.SetByScene(original.Value);

                offset.Apply(a, true, true, 225f);
                Assert.That(Bits(a.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: 受け取り直して座ると動く");
                offset.Apply(a, false, true, 0f);

                AssertSameBits(original.Value, a, because + "、座り終えた");
            }
        }

        [Test]
        [Description("座ったまま Release を呼ぶと、相手は本家の値に戻り、以後書かれない")]
        public void Release_RestoresCurrentTargetAndStopsWritingIt_WhileSitting()
        {
            foreach (var original in Originals)
            {
                var because = "本家の値 " + original.Label;
                var a = new FakeSeat("A", original.Value);
                var b = new FakeSeat("B", 8.5f);
                var offset = new SeatOffset();
                offset.Apply(a, true, true, 225f);
                offset.Apply(a, true, true, 225f);
                Assert.That(Bits(a.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: A が動いている");

                offset.Release();

                AssertSameBits(original.Value, a, because);

                var aWrites = a.WriteCount;
                offset.Release();
                offset.Apply(b, true, true, 100f);
                offset.Apply(b, false, true, 0f);
                offset.Release();

                Assert.That(a.WriteCount, Is.EqualTo(aWrites), because + "（Release で手放した A に書き込んだ）");
                AssertSameBits(original.Value, a, because);
                AssertSameBits(8.5f, b, because + "、B");
            }
        }

        [Test]
        [Description("相手がいないときの Release は何もせず、例外も出さない")]
        public void Release_DoesNothing_WithoutTarget()
        {
            var a = new FakeSeat("A", 37.3f);
            var offset = new SeatOffset();

            Assert.DoesNotThrow(() => offset.Release());
            Assert.DoesNotThrow(() => offset.Release());

            offset.Apply(a, true, true, 225f);
            offset.Apply(null, false, true, 0f);
            var aWrites = a.WriteCount;

            Assert.DoesNotThrow(() => offset.Release());

            Assert.That(a.WriteCount, Is.EqualTo(aWrites), "null で手放した A に Release が書き込んだ");
            AssertSameBits(37.3f, a, "null で手放した A");
        }

        [Test]
        [Description("Release のあとで同じ相手を受け取り直すと、そのときの値を本家の値として読み直す")]
        public void Apply_ReadsValueAgain_WhenTargetIsReceivedAgainAfterRelease()
        {
            foreach (var original in Originals)
            {
                var because = "受け取り直したときの値 " + original.Label;
                var a = new FakeSeat("A", 99.5f);
                var offset = new SeatOffset();
                offset.Apply(a, true, true, 225f);
                offset.Release();
                a.SetByScene(original.Value);

                offset.Apply(a, true, true, -225f);
                Assert.That(Bits(a.Value), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: 受け取り直して座ると動く");
                offset.Apply(a, false, true, 0f);

                AssertSameBits(original.Value, a, because + "、座り終えた");
            }
        }

        // ---- 測れないとき：動かさない ----

        [Test]
        [Description("座っていても hasGap が偽のときは、ずれの値に関係なく SeatOffsetPx を動かさず、本家の値にも戻さない")]
        public void Apply_KeepsCurrentValue_WhenGapIsNotMeasured()
        {
            foreach (var original in Originals)
            {
                foreach (var gap in new[] { 225f, -225f, 0f, 5000f, float.NaN })
                {
                    var because = "本家の値 " + original.Label + "、ずれ " + gap;
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();

                    offset.Apply(seat, true, false, gap);
                    AssertSameBits(original.Value, seat, because + "、最初から測れない");

                    offset.Apply(seat, true, true, 225f);
                    var moved = seat.Value;
                    Assert.That(Bits(moved), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: 一度動いている");
                    var writes = seat.WriteCount;

                    for (var frame = 0; frame < 3; frame++)
                    {
                        offset.Apply(seat, true, false, gap);
                        AssertSameBits(moved, seat, because + "、座っている途中で測れなくなった frame " + frame);
                    }

                    Assert.That(seat.WriteCount, Is.EqualTo(writes), because + "、測れない間に書いた");
                }
            }
        }

        [Test]
        [Description("座っていてずれが NaN・+∞・−∞ のときは、SeatOffsetPx を動かさず、本家の値にも戻さない")]
        public void Apply_KeepsCurrentValue_WhenGapIsNotFinite()
        {
            foreach (var original in Originals)
            {
                foreach (var gap in NonFiniteGaps)
                {
                    var because = "本家の値 " + original.Label + "、ずれ " + gap.Label;
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();

                    offset.Apply(seat, true, true, gap.Value);
                    AssertSameBits(original.Value, seat, because + "、最初から非有限");

                    offset.Apply(seat, true, true, -225f);
                    var moved = seat.Value;
                    Assert.That(Bits(moved), Is.Not.EqualTo(Bits(original.Value)), because + "、前提: 一度動いている");
                    var writes = seat.WriteCount;

                    for (var frame = 0; frame < 3; frame++)
                    {
                        offset.Apply(seat, true, true, gap.Value);
                        AssertSameBits(moved, seat, because + "、座っている途中 frame " + frame);
                    }

                    Assert.That(seat.WriteCount, Is.EqualTo(writes), because + "、非有限の間に書いた");

                    offset.Apply(seat, false, true, gap.Value);
                    AssertSameBits(original.Value, seat, because + "、座り終えた");
                }
            }
        }

        [Test]
        [Description("測れない状態のあとで測れるようになると、そのときのずれの望む値になる")]
        public void Apply_SetsDesiredValue_WhenMeasurementReturns()
        {
            foreach (var original in Originals)
            {
                foreach (var gap in NonFiniteGaps)
                {
                    var because = "本家の値 " + original.Label + "、間に挟んだずれ " + gap.Label;
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();
                    offset.Apply(seat, true, true, 225f);
                    offset.Apply(seat, true, false, 0f);
                    offset.Apply(seat, true, true, gap.Value);

                    offset.Apply(seat, true, true, -17.3f);

                    AssertDesired(original.Value, -17.3f, seat, because);
                }
            }
        }

        // ---- 書く値の上限 ----

        [Test]
        [Description("望む値が本家の値 ±MaxOffsetPx の外に出るずれでは、1 回の呼び出しでその限界の値になる")]
        public void Apply_SetsLimitValueInOneCall_WhenGapIsBeyondMaxOffset()
        {
            foreach (var original in Originals)
            {
                foreach (var magnitude in GapsBeyondMaxOffset)
                {
                    foreach (var gap in new[] { magnitude, -magnitude })
                    {
                        var because = "本家の値 " + original.Label + "、ずれ " + gap.ToString("R");
                        var seat = new FakeSeat("A", original.Value);
                        var offset = new SeatOffset();

                        offset.Apply(seat, true, true, gap);

                        AssertWithinLimit(original.Value, seat, because);
                        AssertNear((double)original.Value - Math.Sign(gap) * (double)SeatOffset.MaxOffsetPx, seat, because + "、限界の値");
                    }
                }
            }
        }

        [Test]
        [Description("本家の値 + MaxOffsetPx を float にすると上限の外へ丸まる本家の値でも、大きな負のずれで書く値は上限を超えない")]
        public void Apply_StaysAtOrBelowUpperLimit_WhenUpperLimitRoundsOutInFloat()
        {
            foreach (var original in OriginalsRoundingOutAboveUpperLimit)
            {
                var upper = (double)original + SeatOffset.MaxOffsetPx;
                Assert.That((double)(float)upper, Is.GreaterThan(upper), "前提: 本家の値 " + original.ToString("R") + " + MaxOffsetPx は float で上限の外へ丸まる");

                foreach (var gap in new[] { -2000.5f, -5000f, -1e6f, -float.MaxValue })
                {
                    var because = "本家の値 " + original.ToString("R") + "、ずれ " + gap.ToString("R");
                    var seat = new FakeSeat("A", original);
                    var offset = new SeatOffset();

                    offset.Apply(seat, true, true, gap);

                    Assert.That((double)seat.Value, Is.LessThanOrEqualTo(upper), because + "、上限を超えた（実際 " + seat.Value.ToString("R") + "）");
                    AssertNear(upper, seat, because + "、上限の値");

                    offset.Apply(seat, true, true, gap);
                    Assert.That((double)seat.Value, Is.LessThanOrEqualTo(upper), because + "、2 回目で上限を超えた");
                }
            }
        }

        [Test]
        [Description("本家の値 − MaxOffsetPx を float にすると下限の外へ丸まる本家の値でも、大きな正のずれで書く値は下限を下回らない")]
        public void Apply_StaysAtOrAboveLowerLimit_WhenLowerLimitRoundsOutInFloat()
        {
            foreach (var original in OriginalsRoundingOutBelowLowerLimit)
            {
                var lower = (double)original - SeatOffset.MaxOffsetPx;
                Assert.That((double)(float)lower, Is.LessThan(lower), "前提: 本家の値 " + original.ToString("R") + " − MaxOffsetPx は float で下限の外へ丸まる");

                foreach (var gap in new[] { 2000.5f, 5000f, 1e6f, float.MaxValue })
                {
                    var because = "本家の値 " + original.ToString("R") + "、ずれ " + gap.ToString("R");
                    var seat = new FakeSeat("A", original);
                    var offset = new SeatOffset();

                    offset.Apply(seat, true, true, gap);

                    Assert.That((double)seat.Value, Is.GreaterThanOrEqualTo(lower), because + "、下限を下回った（実際 " + seat.Value.ToString("R") + "）");
                    AssertNear(lower, seat, because + "、下限の値");

                    offset.Apply(seat, true, true, gap);
                    Assert.That((double)seat.Value, Is.GreaterThanOrEqualTo(lower), because + "、2 回目で下限を下回った");
                }
            }
        }

        [Test]
        [Description("同じ向きの大きなずれを与え続けても、書く値は本家の値 ±MaxOffsetPx を超えず、その限界で止まる")]
        public void Apply_NeverWritesBeyondMaxOffsetFromOriginal_WhenLargeGapPersists()
        {
            foreach (var original in Originals)
            {
                foreach (var gap in new[] { 5000f, -5000f, float.MaxValue, -float.MaxValue })
                {
                    var because = "本家の値 " + original.Label + "、ずれ " + gap.ToString("R");
                    var seat = new FakeSeat("A", original.Value);
                    var offset = new SeatOffset();

                    for (var frame = 0; frame < 200; frame++)
                    {
                        offset.Apply(seat, true, true, gap);
                        AssertWithinLimit(original.Value, seat, because + "、frame " + frame);
                    }

                    AssertNear((double)original.Value - Math.Sign(gap) * (double)SeatOffset.MaxOffsetPx, seat, because + "、限界で止まる");
                }
            }
        }

        // ---- 性質（ランダムな操作列） ----

        [Test]
        [Description("どんな操作の並びでも、座っていて測れた直後の値は望む値から不感帯以内、書く値は本家の値 ±MaxOffsetPx の内側、座っていない相手・手放した相手は本家の値のままで、関係のない相手には書かない")]
        public void SeatOffset_KeepsInvariants_ForRandomOperationSequences()
        {
            var gapPool = new[]
            {
                0f, NegativeZero, SeatOffset.Deadband, -SeatOffset.Deadband, SeatOffset.Deadband * 0.5f, -SeatOffset.Deadband * 0.5f,
                1.0000001f, -1.0000001f, 3.3f, -7.9f, 80f, -80f, 80.6f, 79.5f, 225f, -225f, 1999.5f, -1999.5f, 5000f, -5000f,
                1e6f, -1e6f, float.MaxValue, -float.MaxValue,
                float.NaN, FromBits(unchecked((int)0xFFC00456)), float.PositiveInfinity, float.NegativeInfinity,
            };

            for (var seed = 0; seed < 300; seed++)
            {
                var random = new Random(seed);
                var targets = new[]
                {
                    new FakeSeat("A", 37.3f),
                    new FakeSeat("B", 0f),
                    new FakeSeat("C", NegativeZero),
                    new FakeSeat("D", -12.7f, "twin"),
                    new FakeSeat("D'", 250f, "twin"),
                    new FakeSeat("E", 12.7f),
                    new FakeSeat("F", -37.3f),
                    new FakeSeat("G", 0.1f),
                };
                var originals = targets.Select(t => t.Value).ToArray();
                var offset = new SeatOffset();
                var log = new List<string>();
                FakeSeat current = null;
                var lastSitting = false;
                var checkedDesired = 0;

                for (var step = 0; step < 200; step++)
                {
                    var writesBefore = targets.Select(t => t.WriteCount).ToArray();
                    var previous = current;
                    var measured = false;
                    var lastGap = 0f;
                    if (random.Next(100) < 8)
                    {
                        log.Add("release");
                        offset.Release();
                        current = null;
                    }
                    else
                    {
                        var pick = random.Next(targets.Length + 4);
                        var target = pick < targets.Length ? targets[pick] : pick == targets.Length ? null : current;
                        var sitting = random.Next(3) != 0;
                        var hasGap = random.Next(5) != 0;
                        var gap = gapPool[random.Next(gapPool.Length)];
                        log.Add("apply(" + (target == null ? "null" : target.ToString()) + "," + sitting + "," + hasGap + "," + gap.ToString("R") + ")");
                        offset.Apply(target, sitting, hasGap, gap);
                        current = target;
                        lastSitting = sitting;
                        measured = target != null && sitting && hasGap && !float.IsNaN(gap) && !float.IsInfinity(gap);
                        lastGap = gap;
                    }

                    var because = "seed " + seed + " step " + step + " log: " + string.Join(" ", log.Skip(Math.Max(0, log.Count - 20)));
                    for (var i = 0; i < targets.Length; i++)
                    {
                        var target = targets[i];
                        AssertWithinLimit(originals[i], target, because);

                        if (!(ReferenceEquals(target, current) && lastSitting))
                        {
                            AssertSameBits(originals[i], target, because);
                        }

                        if (measured && ReferenceEquals(target, current))
                        {
                            checkedDesired++;
                            Assert.That(
                                Math.Abs((double)target.Value - Desired(originals[i], lastGap)),
                                Is.LessThanOrEqualTo(SeatOffset.Deadband + Tolerance),
                                because + "（" + target + " = " + target.Value.ToString("R") + " が望む値から不感帯以内にない）");
                        }

                        if (!ReferenceEquals(target, previous) && !ReferenceEquals(target, current))
                        {
                            Assert.That(target.WriteCount, Is.EqualTo(writesBefore[i]), because + "（関係のない " + target + " に書き込んだ）");
                        }
                    }
                }

                Assert.That(checkedDesired, Is.GreaterThan(0), "seed " + seed + "、前提: 座っていて測れた呼び出しがある");
            }
        }
    }
}
