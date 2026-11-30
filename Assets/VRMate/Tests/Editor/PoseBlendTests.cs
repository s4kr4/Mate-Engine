using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    /// <summary>
    /// 筋肉の混ぜ（PoseBlend.Blend）。target（アバターの筋肉）を、source（クリップの筋肉）へ、
    /// 上半身の筋肉（upper[i] が true）は上半身の重みで、ほかの筋肉は下半身の重みで寄せる。target をその場で書き換える。
    /// 長さが違うときは target と source の短い方までを混ぜ、upper の表に無い番号の筋肉は上半身でない側として扱う。
    /// 重みが同じときの比べる相手は、VrmaClipLoader の全身の混ぜの筋肉部分（Mathf.Lerp(target, source, weight)）。
    /// </summary>
    public class PoseBlendTests
    {
        private const float Tolerance = 1e-6f;

        /// <summary>HumanTrait の筋肉の骨で作った、Runtime と同じ上半身の表（95 個）。</summary>
        private static bool[] HumanUpperTable()
        {
            var table = new bool[HumanTrait.MuscleCount];
            for (var i = 0; i < table.Length; i++)
            {
                table[i] = UpperBody.Contains(HumanTrait.BoneFromMuscle(i));
            }

            return table;
        }

        /// <summary>筋肉の値の範囲（おおむね -1〜1）の外も含む、決まった乱数の配列。</summary>
        private static float[] Muscles(int seed, int count)
        {
            var random = new System.Random(seed);
            var muscles = new float[count];
            for (var i = 0; i < count; i++)
            {
                muscles[i] = (float)(random.NextDouble() * 3.0 - 1.5);
            }

            return muscles;
        }

        /// <summary>toSource なら clip の値（重み 1 の混ぜの丸め誤差まで）に、そうでなければ元の値のまま（ビット単位で同じ）。</summary>
        private static void AssertBlended(float actual, bool toSource, float original, float source, string because)
        {
            if (toSource)
            {
                Assert.That(actual, Is.EqualTo(source).Within(Tolerance), because + "（クリップの値のはず）");
            }
            else
            {
                Assert.That(actual, Is.EqualTo(original), because + "（元の値のままのはず）");
            }
        }

        private static bool[] Alternating(int count)
        {
            return Enumerable.Range(0, count).Select(i => i % 3 == 1).ToArray();
        }

        // ---- 上半身だけ ----

        /// <summary>上半身の重みが 1・下半身の重みが 0 のとき、上半身の筋肉はクリップの値に、ほかの筋肉は元の値のままになる。</summary>
        [Test]
        public void Blend_SetsUpperMusclesToTheClipAndKeepsTheOthers_WhenUpperWeightIsOneAndLowerWeightIsZero()
        {
            var upper = HumanUpperTable();
            Assert.That(upper.Any(u => u) && upper.Any(u => !u), Is.True, "前提: 上半身とそれ以外の両方がある");
            var original = Muscles(1, upper.Length);
            var source = Muscles(2, upper.Length);
            var target = (float[])original.Clone();

            PoseBlend.Blend(target, source, upper, 1f, 0f);

            for (var i = 0; i < target.Length; i++)
            {
                var because = "筋肉 " + i + " " + HumanTrait.MuscleName[i] + (upper[i] ? "（上半身）" : "（上半身でない）");
                AssertBlended(target[i], upper[i], original[i], source[i], because);
            }
        }

        // ---- 重みが同じなら全身の混ぜと同じ ----

        /// <summary>上半身の重みと下半身の重みが同じとき、すべての筋肉が、今の全身の混ぜ（Mathf.Lerp）と同じ値になる。</summary>
        [TestCase(0f)]
        [TestCase(0.25f)]
        [TestCase(0.5f)]
        [TestCase(0.7311f)]
        [TestCase(1f)]
        public void Blend_MatchesTheWholeBodyBlend_WhenBothWeightsAreEqual(float weight)
        {
            foreach (var upper in new[] { HumanUpperTable(), Alternating(95), new bool[95], Enumerable.Repeat(true, 95).ToArray() })
            {
                var original = Muscles(3, upper.Length);
                var source = Muscles(4, upper.Length);
                var target = (float[])original.Clone();

                PoseBlend.Blend(target, source, upper, weight, weight);

                for (var i = 0; i < target.Length; i++)
                {
                    Assert.That(target[i], Is.EqualTo(Mathf.Lerp(original[i], source[i], weight)).Within(Tolerance), "weight " + weight + " 筋肉 " + i);
                }
            }
        }

        // ---- 2 つの重み ----

        /// <summary>上半身の筋肉は上半身の重みで、ほかの筋肉は下半身の重みで、クリップの値へ寄る。</summary>
        [TestCase(0.8f, 0.3f)]
        [TestCase(0.3f, 0.8f)]
        [TestCase(0f, 1f)]
        [TestCase(0.6f, 0f)]
        public void Blend_UsesUpperWeightForUpperMusclesAndLowerWeightForTheOthers(float upperWeight, float lowerWeight)
        {
            var upper = HumanUpperTable();
            var original = Muscles(5, upper.Length);
            var source = Muscles(6, upper.Length);
            var target = (float[])original.Clone();

            PoseBlend.Blend(target, source, upper, upperWeight, lowerWeight);

            for (var i = 0; i < target.Length; i++)
            {
                var weight = upper[i] ? upperWeight : lowerWeight;
                Assert.That(target[i], Is.EqualTo(Mathf.Lerp(original[i], source[i], weight)).Within(Tolerance), "筋肉 " + i + (upper[i] ? "（上半身）" : "（上半身でない）"));
            }
        }

        // ---- 長さの違い ----

        /// <summary>アバターの筋肉の方が長いとき、クリップの長さまでを混ぜ、その先は元の値のままにする。</summary>
        [Test]
        public void Blend_LeavesTheRestOfTarget_WhenSourceIsShorter()
        {
            var upper = Enumerable.Repeat(true, 10).ToArray();
            var original = Muscles(7, 10);
            var source = Muscles(8, 6);
            var target = (float[])original.Clone();

            PoseBlend.Blend(target, source, upper, 1f, 1f);

            Assert.That(target.Length, Is.EqualTo(10));
            for (var i = 0; i < 10; i++)
            {
                AssertBlended(target[i], i < 6, original[i], i < 6 ? source[i] : 0f,"筋肉 " + i);
            }
        }

        /// <summary>クリップの筋肉の方が長いとき、アバターの長さまでを混ぜ、アバターの配列の長さは変えない。</summary>
        [Test]
        public void Blend_BlendsUpToTargetLength_WhenSourceIsLonger()
        {
            var upper = Enumerable.Repeat(false, 12).ToArray();
            var original = Muscles(9, 6);
            var source = Muscles(10, 12);
            var target = (float[])original.Clone();

            Assert.DoesNotThrow(() => PoseBlend.Blend(target, source, upper, 0f, 1f));

            Assert.That(target.Length, Is.EqualTo(6));
            for (var i = 0; i < 6; i++)
            {
                Assert.That(target[i], Is.EqualTo(source[i]).Within(Tolerance), "筋肉 " + i);
            }
        }

        /// <summary>上半身の表より先の番号の筋肉は、上半身でない側（下半身の重み）で混ぜる。</summary>
        [Test]
        public void Blend_TreatsMusclesBeyondTheTableAsNotUpperBody()
        {
            var upper = Enumerable.Repeat(true, 4).ToArray();
            var original = Muscles(11, 8);
            var source = Muscles(12, 8);
            var target = (float[])original.Clone();

            Assert.DoesNotThrow(() => PoseBlend.Blend(target, source, upper, 1f, 0f));

            for (var i = 0; i < 8; i++)
            {
                AssertBlended(target[i], i < 4, original[i], source[i], "筋肉 " + i);
            }
        }

        /// <summary>空の配列では何もせず、例外を出さない。</summary>
        [Test]
        public void Blend_DoesNothing_WhenArraysAreEmpty()
        {
            var target = new float[0];
            var original = Muscles(13, 3);
            var withValues = (float[])original.Clone();

            Assert.DoesNotThrow(() => PoseBlend.Blend(target, Muscles(14, 3), new bool[3], 1f, 1f));
            Assert.DoesNotThrow(() => PoseBlend.Blend(withValues, new float[0], new bool[3], 1f, 1f));
            Assert.That(withValues, Is.EqualTo(original));
        }
    }
}
