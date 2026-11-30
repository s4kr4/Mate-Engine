using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    /// <summary>
    /// 上半身の骨の集合（UpperBody.Contains）。Core は Unity を参照しないので、HumanBodyBones の番号を整数で受ける。
    /// ここでは UnityEngine.HumanBodyBones の実際の値を全部（LastBone を除く）回し、名前から期待する分け方と比べる。
    /// 上半身は 背骨・胸・上胸・首・頭・両肩・両腕・両手・指、上半身でないのは 腰・脚・足先・目・あご。
    /// </summary>
    public class UpperBodyTests
    {
        private static readonly string[] UpperNames =
        {
            "Spine", "Chest", "UpperChest", "Neck", "Head",
            "LeftShoulder", "RightShoulder", "LeftUpperArm", "RightUpperArm", "LeftLowerArm", "RightLowerArm", "LeftHand", "RightHand",
        };

        private static readonly string[] FingerParts = { "Thumb", "Index", "Middle", "Ring", "Little" };

        private static readonly string[] LowerNames =
        {
            "Hips", "LeftUpperLeg", "RightUpperLeg", "LeftLowerLeg", "RightLowerLeg", "LeftFoot", "RightFoot", "LeftToes", "RightToes",
            "LeftEye", "RightEye", "Jaw",
        };

        private static IEnumerable<HumanBodyBones> AllBones()
        {
            return Enum.GetValues(typeof(HumanBodyBones)).Cast<HumanBodyBones>().Where(b => b != HumanBodyBones.LastBone);
        }

        private static bool IsFinger(string name)
        {
            return FingerParts.Any(name.Contains);
        }

        /// <summary>名前から期待する分け方。どちらにも当たらない骨は null（分け方の表の漏れ）。</summary>
        private static bool? ExpectedUpper(HumanBodyBones bone)
        {
            var name = bone.ToString();
            if (UpperNames.Contains(name) || IsFinger(name))
            {
                return true;
            }

            if (LowerNames.Contains(name))
            {
                return false;
            }

            return null;
        }

        /// <summary>このテストの分け方の表が、HumanBodyBones の 55 個（0〜54）をちょうど覆う。</summary>
        [Test]
        public void ExpectationTable_CoversEveryHumanBodyBone()
        {
            var bones = AllBones().ToList();
            Assert.That(bones.Count, Is.EqualTo(55), "HumanBodyBones の数");
            Assert.That(bones.Select(b => (int)b).OrderBy(i => i), Is.EqualTo(Enumerable.Range(0, 55)), "番号が 0〜54");

            var unclassified = bones.Where(b => ExpectedUpper(b) == null).ToList();
            Assert.That(unclassified, Is.Empty, "分け方の表に無い骨: " + string.Join(",", unclassified));
            Assert.That(bones.Count(b => ExpectedUpper(b) == true), Is.EqualTo(43), "上半身は 胴と頭 5・肩と腕と手 8・指 30");
        }

        /// <summary>背骨・胸・上胸・首・頭・肩・腕・手・指の骨は上半身で、腰・脚・足先・目・あごの骨は上半身でない。</summary>
        [Test]
        public void Contains_IsTrueForSpineChestNeckHeadShouldersArmsHandsAndFingers_AndFalseForHipsLegsFeetToesEyesAndJaw()
        {
            var wrong = new List<string>();
            foreach (var bone in AllBones())
            {
                var expected = ExpectedUpper(bone) == true;
                var actual = UpperBody.Contains((int)bone);
                if (actual != expected)
                {
                    wrong.Add(bone + "(" + (int)bone + ") は " + (expected ? "上半身" : "上半身でない") + " のはず");
                }
            }

            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        /// <summary>HumanBodyBones の範囲外の整数（負・LastBone 以上）は上半身でない。</summary>
        [TestCase(-1)]
        [TestCase(55)]
        [TestCase(56)]
        [TestCase(1000)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void Contains_IsFalse_ForNumbersOutsideHumanBodyBones(int bone)
        {
            Assert.That(UpperBody.Contains(bone), Is.False, "番号 " + bone);
        }

        /// <summary>
        /// 筋肉の骨（HumanTrait.BoneFromMuscle）で分けると、脚・足・足先・目・あごの筋肉は上半身でなく、
        /// ほかの筋肉（背骨・胸・首・頭・肩・腕・前腕・手・指）は上半身になる。
        /// </summary>
        [Test]
        public void Contains_SplitsHumanMusclesIntoUpperBodyAndTheRest_ByTheirBones()
        {
            var count = HumanTrait.MuscleCount;
            Assert.That(count, Is.EqualTo(95), "前提: 筋肉は 95 個");

            var lowerWords = new[] { "Leg", "Foot", "Toes", "Eye", "Jaw" };
            var wrong = new List<string>();
            var upperCount = 0;
            for (var i = 0; i < count; i++)
            {
                var name = HumanTrait.MuscleName[i];
                var expected = !lowerWords.Any(name.Contains);
                var actual = UpperBody.Contains(HumanTrait.BoneFromMuscle(i));
                if (actual)
                {
                    upperCount++;
                }

                if (actual != expected)
                {
                    wrong.Add(i + " " + name + " は " + (expected ? "上半身" : "上半身でない") + " のはず");
                }
            }

            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
            Assert.That(upperCount, Is.InRange(1, count - 1), "上半身と、それ以外の両方がある");
        }
    }
}
