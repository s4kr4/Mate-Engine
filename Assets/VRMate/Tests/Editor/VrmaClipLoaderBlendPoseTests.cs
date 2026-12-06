using System;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    /// <summary>
    /// アバターに触れずに HumanPose どうしをメモリ上で混ぜる VrmaClipLoader.BlendPose（Assembly-CSharp）を確かめる。
    /// target を source へ、上半身の筋肉（UpperBody）は上半身の重みで、ほかの筋肉と体の位置・回転は下半身の重みで寄せる。
    /// 自作の待機は、1 フレームに読んだ姿勢へ層 0、層 1 の順にこれを掛けるので、2 層を順に混ぜた値も確かめる。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取り、BlendPose は反射で呼ぶ（ref の書き戻しは引数の配列から読む）。
    /// </summary>
    public class VrmaClipLoaderBlendPoseTests
    {
        private const float Tolerance = 1e-6f;

        // 2 層を順に混ぜた値は丸めが 2 回重なるので、1 回の混ぜより少し広く許す
        private const float LayerTolerance = 1e-5f;

        private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public;

        private static readonly Type LoaderType = Type.GetType("VRMate.VrmaClipLoader, Assembly-CSharp");

        // ---- 筋肉の重み ----

        /// <summary>上半身の筋肉は上半身の重みで、ほかの筋肉は下半身の重みで、source の値へ線形に寄せる。</summary>
        [TestCase(0.3f, 0.75f)]
        [TestCase(0.75f, 0.3f)]
        [TestCase(1f, 0.3f)]
        [TestCase(0.3f, 1f)]
        public void BlendPose_MovesUpperMusclesByUpperWeightAndTheOthersByLowerWeight(float upperWeight, float lowerWeight)
        {
            // Arrange
            var upper = HumanUpperTable();
            Assert.That(upper.Any(u => u) && upper.Any(u => !u), Is.True, "前提: 上半身とそれ以外の両方がある");
            var original = TargetPose();
            var target = Copy(original);
            var source = SourcePose();

            // Act
            BlendPose(ref target, ref source, upperWeight, lowerWeight);

            // Assert
            for (var i = 0; i < upper.Length; i++)
            {
                var weight = upper[i] ? upperWeight : lowerWeight;
                var expected = original.muscles[i] + (source.muscles[i] - original.muscles[i]) * weight;
                Assert.That(target.muscles[i], Is.EqualTo(expected).Within(Tolerance), MuscleLabel(i, upper));
            }
        }

        // ---- 下半身の重みが 0 ----

        /// <summary>下半身の重みが 0 のとき、体の位置・回転と下半身の筋肉をビット単位で変えず、上半身の筋肉だけを寄せる。</summary>
        [TestCase(0.75f, 0f)]
        [TestCase(0.3f, -0f, TestName = "{m}(0.3f,下半身は負のゼロ -0f)")]
        [TestCase(1f, 0f)]
        public void BlendPose_KeepsBodyAndLowerMusclesBitForBit_WhenLowerWeightIsZero(float upperWeight, float lowerWeight)
        {
            // Arrange
            var upper = HumanUpperTable();
            var original = TargetPose();
            var target = Copy(original);
            var source = SourcePose();

            // Act
            BlendPose(ref target, ref source, upperWeight, lowerWeight);

            // Assert
            AssertSameBits(target.bodyPosition, original.bodyPosition, "体の位置");
            AssertSameBits(target.bodyRotation, original.bodyRotation, "体の回転");
            for (var i = 0; i < upper.Length; i++)
            {
                if (upper[i])
                {
                    var expected = original.muscles[i] + (source.muscles[i] - original.muscles[i]) * upperWeight;
                    Assert.That(target.muscles[i], Is.EqualTo(expected).Within(Tolerance), MuscleLabel(i, upper));
                }
                else
                {
                    AssertSameBits(target.muscles[i], original.muscles[i], MuscleLabel(i, upper));
                }
            }
        }

        /// <summary>上半身の重みも下半身の重みも 0 のとき、筋肉・体の位置・回転のすべてをビット単位で変えない。</summary>
        [TestCase(0f, 0f)]
        [TestCase(-0f, -0f, TestName = "{m}(両方とも負のゼロ -0f)")]
        public void BlendPose_KeepsTheWholePoseBitForBit_WhenBothWeightsAreZero(float upperWeight, float lowerWeight)
        {
            // Arrange
            var original = TargetPose();
            var target = Copy(original);
            var source = SourcePose();

            // Act
            BlendPose(ref target, ref source, upperWeight, lowerWeight);

            // Assert
            AssertSamePose(target, original, "重みが両方 0 の混ぜ");
        }

        // ---- 体の位置・回転 ----

        /// <summary>下半身の重みが 0 より大きいとき、体の回転を Slerp、体の位置を Lerp で、下半身の重みだけ source へ寄せる（上半身の重みは使わない）。</summary>
        [TestCase(0.75f, 0.3f)]
        [TestCase(0f, 0.75f)]
        [TestCase(0.3f, 1f)]
        public void BlendPose_SlerpsRotationAndLerpsPositionByLowerWeight_WhenLowerWeightIsPositive(float upperWeight, float lowerWeight)
        {
            // Arrange
            var original = TargetPose();
            var target = Copy(original);
            var source = SourcePose();

            // Act
            BlendPose(ref target, ref source, upperWeight, lowerWeight);

            // Assert
            AssertClose(target.bodyPosition, Vector3.Lerp(original.bodyPosition, source.bodyPosition, lowerWeight), Tolerance, "体の位置");
            AssertClose(target.bodyRotation, Quaternion.Slerp(original.bodyRotation, source.bodyRotation, lowerWeight), Tolerance, "体の回転");
        }

        // ---- 重みの切り詰め ----

        /// <summary>重みが 0 未満か 1 を超えるとき、0〜1 に切り詰めた重み（負は 0、1 超は 1）で混ぜる。0 になった側はビット単位で変えない。</summary>
        [TestCase(-0.5f, 0.3f, 0f, 0.3f)]
        [TestCase(0.3f, -0.5f, 0.3f, 0f)]
        [TestCase(1.7f, 0.3f, 1f, 0.3f)]
        [TestCase(0.3f, 1.7f, 0.3f, 1f)]
        [TestCase(-2f, 2.5f, 0f, 1f)]
        [TestCase(2.5f, -2f, 1f, 0f)]
        public void BlendPose_UsesWeightsClampedToZeroToOne(float upperWeight, float lowerWeight, float clampedUpper, float clampedLower)
        {
            // Arrange
            var upper = HumanUpperTable();
            var original = TargetPose();
            var target = Copy(original);
            var source = SourcePose();

            // Act
            BlendPose(ref target, ref source, upperWeight, lowerWeight);

            // Assert
            for (var i = 0; i < upper.Length; i++)
            {
                var weight = upper[i] ? clampedUpper : clampedLower;
                if (weight > 0f)
                {
                    var expected = original.muscles[i] + (source.muscles[i] - original.muscles[i]) * weight;
                    Assert.That(target.muscles[i], Is.EqualTo(expected).Within(Tolerance), MuscleLabel(i, upper) + "（重み " + weight + " のはず）");
                }
                else
                {
                    AssertSameBits(target.muscles[i], original.muscles[i], MuscleLabel(i, upper) + "（重み 0 のはず）");
                }
            }

            if (clampedLower > 0f)
            {
                AssertClose(target.bodyPosition, Vector3.Lerp(original.bodyPosition, source.bodyPosition, clampedLower), Tolerance, "体の位置");
                AssertClose(target.bodyRotation, Quaternion.Slerp(original.bodyRotation, source.bodyRotation, clampedLower), Tolerance, "体の回転");
            }
            else
            {
                AssertSameBits(target.bodyPosition, original.bodyPosition, "体の位置");
                AssertSameBits(target.bodyRotation, original.bodyRotation, "体の回転");
            }
        }

        // ---- source ----

        /// <summary>混ぜても、source の筋肉（配列の中身）・体の位置・回転を変えない。</summary>
        [TestCase(0.3f, 0.75f)]
        [TestCase(1f, 1f)]
        [TestCase(1.7f, -0.5f)]
        public void BlendPose_DoesNotChangeSource(float upperWeight, float lowerWeight)
        {
            // Arrange
            var target = TargetPose();
            var source = SourcePose();
            var sourceMuscles = source.muscles;
            var sourceBefore = Copy(source);

            // Act
            BlendPose(ref target, ref source, upperWeight, lowerWeight);

            // Assert
            AssertSamePose(source, sourceBefore, "混ぜた後の source");
            for (var i = 0; i < sourceMuscles.Length; i++)
            {
                AssertSameBits(sourceMuscles[i], sourceBefore.muscles[i], "source に渡した筋肉の配列の " + i + " 番");
            }
        }

        // ---- 2 つの層を順に混ぜる ----

        /// <summary>
        /// クロスフェード中の IdleSequence の 2 つの層（層 0 が出ていくクリップ A、層 1 が入ってくるクリップ B）を、上流の姿勢へ順に混ぜると、
        /// 上流・A・B が IdleSequence の配分どおりの割合で入る。1 層目の重みが 1 で 2 層目が c なら、筋肉と体の位置は A + (B − A)·c になる。
        /// </summary>
        [TestCase(0f, TestName = "{m}(2 層目が見え始めた最初のフレーム)")]
        [TestCase(0.3f, TestName = "{m}(2 層目の重みが 0.3 に届いたフレーム)")]
        public void BlendPose_TwoIdleSequenceLayersInOrder_GiveEachClipItsShare(float incomingWeightAtLeast)
        {
            // Arrange
            var layers = CrossFadeLayers(incomingWeightAtLeast);
            Assert.That(layers[0].Weight, Is.EqualTo(1f), "前提: 立って落ち着いた待機では、出ていく層の重みは 1");
            Assert.That(layers[0].LowerWeight, Is.EqualTo(1f), "前提: 立って落ち着いた待機では、出ていく層の下半身の重みは 1");
            var upstream = TargetPose();
            var a = SourcePose();
            var b = OtherSourcePose();
            var target = Copy(upstream);

            // Act
            BlendPose(ref target, ref a, layers[0].Weight, layers[0].LowerWeight);
            BlendPose(ref target, ref b, layers[1].Weight, layers[1].LowerWeight);

            // Assert
            var c = layers[1].Weight;
            var upper = HumanUpperTable();
            for (var i = 0; i < upper.Length; i++)
            {
                var incoming = upper[i] ? layers[1].Weight : layers[1].LowerWeight;
                var expected = a.muscles[i] + (b.muscles[i] - a.muscles[i]) * incoming;
                Assert.That(target.muscles[i], Is.EqualTo(expected).Within(LayerTolerance), MuscleLabel(i, upper) + "（c = " + c.ToString("R") + "）");
            }

            AssertClose(target.bodyPosition, a.bodyPosition + (b.bodyPosition - a.bodyPosition) * layers[1].LowerWeight, LayerTolerance, "体の位置（c = " + c.ToString("R") + "）");
            AssertClose(target.bodyRotation, Quaternion.Slerp(a.bodyRotation, b.bodyRotation, layers[1].LowerWeight), LayerTolerance, "体の回転（c = " + c.ToString("R") + "）");
        }

        /// <summary>
        /// 1 層目を重み w0、2 層目を重み w1 で順に混ぜると、筋肉と体の位置は、上流・1 層目・2 層目をそれぞれ
        /// (1 − w0)(1 − w1)・w0(1 − w1)・w1 の割合で合わせた値になり、体の回転は Slerp を 2 回順に掛けた値になる。
        /// </summary>
        [TestCase(0.6f, 0.75f, 0.3f, 0.45f)]
        [TestCase(1f, 1f, 0.3f, 0.3f)]
        [TestCase(0.75f, 0f, 0.3f, 0f)]
        public void BlendPose_TwoLayersInOrder_MatchTheSharesOfUpstreamAndEachLayer(float firstUpper, float firstLower, float secondUpper, float secondLower)
        {
            // Arrange
            var upstream = TargetPose();
            var a = SourcePose();
            var b = OtherSourcePose();
            var target = Copy(upstream);

            // Act
            BlendPose(ref target, ref a, firstUpper, firstLower);
            BlendPose(ref target, ref b, secondUpper, secondLower);

            // Assert
            var upper = HumanUpperTable();
            for (var i = 0; i < upper.Length; i++)
            {
                var w0 = upper[i] ? firstUpper : firstLower;
                var w1 = upper[i] ? secondUpper : secondLower;
                var expected = Share(upstream.muscles[i], a.muscles[i], b.muscles[i], w0, w1);
                Assert.That(target.muscles[i], Is.EqualTo(expected).Within(LayerTolerance), MuscleLabel(i, upper));
            }

            var position = new Vector3(
                Share(upstream.bodyPosition.x, a.bodyPosition.x, b.bodyPosition.x, firstLower, secondLower),
                Share(upstream.bodyPosition.y, a.bodyPosition.y, b.bodyPosition.y, firstLower, secondLower),
                Share(upstream.bodyPosition.z, a.bodyPosition.z, b.bodyPosition.z, firstLower, secondLower));
            AssertClose(target.bodyPosition, position, LayerTolerance, "体の位置");
            if (firstLower > 0f || secondLower > 0f)
            {
                var rotation = Quaternion.Slerp(Quaternion.Slerp(upstream.bodyRotation, a.bodyRotation, firstLower), b.bodyRotation, secondLower);
                AssertClose(target.bodyRotation, rotation, LayerTolerance, "体の回転");
            }
            else
            {
                AssertSameBits(target.bodyRotation, upstream.bodyRotation, "体の回転");
            }
        }

        /// <summary>2 層目の重みが上半身・下半身とも 0 のとき、2 層を順に混ぜた結果は、1 層目だけを混ぜた結果とビット単位で一致する。</summary>
        [TestCase(1f, 1f)]
        [TestCase(0.75f, 0.3f)]
        [TestCase(0.3f, 0f)]
        public void BlendPose_SecondLayerAtZeroWeight_LeavesTheFirstLayersResultBitForBit(float firstUpper, float firstLower)
        {
            // Arrange
            var a = SourcePose();
            var b = OtherSourcePose();
            var firstOnly = TargetPose();
            BlendPose(ref firstOnly, ref a, firstUpper, firstLower);
            var target = TargetPose();

            // Act
            BlendPose(ref target, ref a, firstUpper, firstLower);
            BlendPose(ref target, ref b, 0f, 0f);

            // Assert
            AssertSamePose(target, firstOnly, "2 層目を重み 0 で混ぜた後");
        }

        // ---- ハーネス ----

        /// <summary>VrmaClipLoader.BlendPose を反射で呼び、ref で書き戻された target と source を受け取る。中で出た例外はそのまま投げ直す。</summary>
        private static void BlendPose(ref HumanPose target, ref HumanPose source, float upperWeight, float lowerWeight)
        {
            var method = BlendPoseMethod();
            var arguments = new object[] { target, source, upperWeight, lowerWeight };
            try
            {
                method.Invoke(null, arguments);
            }
            catch (TargetInvocationException e)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }

            target = (HumanPose)arguments[0];
            source = (HumanPose)arguments[1];
        }

        private static MethodInfo BlendPoseMethod()
        {
            Assert.That(LoaderType, Is.Not.Null, "Assembly-CSharp に VRMate.VrmaClipLoader が無い");
            var byRef = typeof(HumanPose).MakeByRefType();
            var method = LoaderType.GetMethod("BlendPose", StaticMembers, null, new[] { byRef, byRef, typeof(float), typeof(float) }, null);
            Assert.That(method, Is.Not.Null, "VrmaClipLoader に public static BlendPose(ref HumanPose, ref HumanPose, float, float) が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(void)), "BlendPose の戻り値が void ではない");
            return method;
        }

        /// <summary>
        /// 立ったまま落ち着いた待機で、クリップ A（4 秒）から B（5 秒）へのクロスフェード中の 2 つの層。
        /// 2 層目の重みが 0 より大きく、incomingWeightAtLeast 以上になった最初のフレームのもの（0 なら 2 層目が見え始めた最初のフレーム）。
        /// </summary>
        private static IdleLayer[] CrossFadeLayers(float incomingWeightAtLeast)
        {
            const float frame = 1f / 60f;
            var sequence = new IdleSequence();
            sequence.SetClips(new[] { new IdleClip(1, 4f), new IdleClip(2, 5f) }, new IdleClip[0]);
            for (var i = 0; i < 600; i++)
            {
                sequence.Advance(frame, true);
                if (sequence.LayerCount == 2 && sequence.GetLayer(1).Weight > 0f && sequence.GetLayer(1).Weight >= incomingWeightAtLeast)
                {
                    var layers = new[] { sequence.GetLayer(0), sequence.GetLayer(1) };
                    Assert.That(layers[0].Token, Is.EqualTo(1L), "ハーネス: 層 0 が出ていくクリップ A ではない");
                    Assert.That(layers[1].Token, Is.EqualTo(2L), "ハーネス: 層 1 が入ってくるクリップ B ではない");
                    Assert.That(layers[1].Weight, Is.GreaterThan(0f).And.LessThan(1f), "ハーネス: 2 層目の重みがクロスフェードの途中の値ではない");
                    return layers;
                }
            }

            Assert.Fail("ハーネス: 10 秒進めても、2 層目の重みが " + incomingWeightAtLeast + " 以上のクロスフェードにならない");
            return null;
        }

        /// <summary>上流・1 層目・2 層目を (1 − w0)(1 − w1)・w0(1 − w1)・w1 の割合で合わせた値。</summary>
        private static float Share(float upstream, float first, float second, float w0, float w1)
        {
            return upstream * (1f - w0) * (1f - w1) + first * w0 * (1f - w1) + second * w1;
        }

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
        private static float[] Muscles(int seed)
        {
            var random = new System.Random(seed);
            var muscles = new float[HumanTrait.MuscleCount];
            for (var i = 0; i < muscles.Length; i++)
            {
                muscles[i] = (float)(random.NextDouble() * 3.0 - 1.5);
            }

            return muscles;
        }

        /// <summary>
        /// アバター（上流）の姿勢。回転は w が負の表し方にしてある（q と −q は同じ回転）。
        /// 重み 0 の体を Slerp に通すと、正規化や符号の向きでビットが変わりうる値。
        /// </summary>
        private static HumanPose TargetPose()
        {
            var rotation = Quaternion.Euler(12.5f, 131f, -27.3f);
            if (rotation.w > 0f)
            {
                rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
            }

            return new HumanPose { bodyPosition = new Vector3(0.013f, 0.987f, -0.021f), bodyRotation = rotation, muscles = Muscles(101) };
        }

        /// <summary>クリップ A の姿勢。回転は TargetPose から 100 度ほど離す（Slerp と線形の混ぜで差が出る）。</summary>
        private static HumanPose SourcePose()
        {
            return new HumanPose { bodyPosition = new Vector3(-0.0731f, 0.9123f, 0.0457f), bodyRotation = Quaternion.Euler(-40f, -75f, 33f), muscles = Muscles(202) };
        }

        /// <summary>クリップ B の姿勢。</summary>
        private static HumanPose OtherSourcePose()
        {
            return new HumanPose { bodyPosition = new Vector3(0.1009f, 1.0337f, -0.0613f), bodyRotation = Quaternion.Euler(7f, 23f, -61f), muscles = Muscles(303) };
        }

        /// <summary>筋肉の配列も別に持つ写し。</summary>
        private static HumanPose Copy(HumanPose pose)
        {
            return new HumanPose { bodyPosition = pose.bodyPosition, bodyRotation = pose.bodyRotation, muscles = (float[])pose.muscles.Clone() };
        }

        private static string MuscleLabel(int i, bool[] upper)
        {
            return "筋肉 " + i + " " + HumanTrait.MuscleName[i] + (upper[i] ? "（上半身）" : "（上半身でない）");
        }

        private static void AssertSameBits(float actual, float expected, string because)
        {
            Assert.That(BitConverter.SingleToInt32Bits(actual), Is.EqualTo(BitConverter.SingleToInt32Bits(expected)),
                because + " がビット単位で同じではない: " + expected.ToString("R") + " → " + actual.ToString("R"));
        }

        private static void AssertSameBits(Vector3 actual, Vector3 expected, string because)
        {
            AssertSameBits(actual.x, expected.x, because + " の x");
            AssertSameBits(actual.y, expected.y, because + " の y");
            AssertSameBits(actual.z, expected.z, because + " の z");
        }

        private static void AssertSameBits(Quaternion actual, Quaternion expected, string because)
        {
            AssertSameBits(actual.x, expected.x, because + " の x");
            AssertSameBits(actual.y, expected.y, because + " の y");
            AssertSameBits(actual.z, expected.z, because + " の z");
            AssertSameBits(actual.w, expected.w, because + " の w");
        }

        private static void AssertSamePose(HumanPose actual, HumanPose expected, string because)
        {
            AssertSameBits(actual.bodyPosition, expected.bodyPosition, because + ": 体の位置");
            AssertSameBits(actual.bodyRotation, expected.bodyRotation, because + ": 体の回転");
            Assert.That(actual.muscles, Is.Not.Null, because + ": 筋肉の配列が null");
            Assert.That(actual.muscles.Length, Is.EqualTo(expected.muscles.Length), because + ": 筋肉の数");
            for (var i = 0; i < expected.muscles.Length; i++)
            {
                AssertSameBits(actual.muscles[i], expected.muscles[i], because + ": 筋肉 " + i);
            }
        }

        private static void AssertClose(Vector3 actual, Vector3 expected, float tolerance, string because)
        {
            Assert.That(Math.Abs(actual.x - expected.x) <= tolerance && Math.Abs(actual.y - expected.y) <= tolerance && Math.Abs(actual.z - expected.z) <= tolerance, Is.True,
                because + ": 期待 (" + expected.x.ToString("R") + ", " + expected.y.ToString("R") + ", " + expected.z.ToString("R") + ")、実際 ("
                + actual.x.ToString("R") + ", " + actual.y.ToString("R") + ", " + actual.z.ToString("R") + ")");
        }

        /// <summary>q と −q は同じ回転なので、符号をそろえてから成分ごとに比べる。</summary>
        private static void AssertClose(Quaternion actual, Quaternion expected, float tolerance, string because)
        {
            var aligned = Quaternion.Dot(actual, expected) < 0f ? new Quaternion(-actual.x, -actual.y, -actual.z, -actual.w) : actual;
            Assert.That(Math.Abs(aligned.x - expected.x) <= tolerance && Math.Abs(aligned.y - expected.y) <= tolerance
                && Math.Abs(aligned.z - expected.z) <= tolerance && Math.Abs(aligned.w - expected.w) <= tolerance, Is.True,
                because + ": 期待 " + expected.ToString("F6") + "、実際 " + actual.ToString("F6"));
        }
    }
}
