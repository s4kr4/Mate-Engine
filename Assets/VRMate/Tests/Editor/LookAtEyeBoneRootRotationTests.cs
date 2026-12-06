using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UniGLTF.Extensions.VRMC_vrm;
using UniVRM10;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// UniVRM（VRM 1.0）が、目の骨で動かすアバターの左右・上下の目に、左右（yaw）・上下（pitch）の角度を当てたときの向きを確かめる。
    /// 目の骨への当て方（LookAtEyeDirectionApplicableToBone）と Vrm10RuntimeLookAt のコンストラクタは internal なので、
    /// Vrm10RuntimeLookAt を反射で作り、その中で作られた当て方（EyeDirectionApplicable）の Apply / Restore を反射で呼ぶ。
    /// 骨格は「ルート（Vrm10Instance・Humanoid）→ Hips → Head → 左右の目」で、頭と目には単位回転でない休みの回転を入れる。
    /// 「モデルから見た」回転・向きは、目のワールドの回転・向きを、今のルートのワールドの回転で戻したもの。
    /// 目の視線は、作った時点にモデルの前（ルートの +Z）を向いていた、目のローカルの方向とする。
    /// yaw は正がモデルの右（+X）、pitch は正がモデルの上（+Y）。
    /// 目の角度の写し方（range map）は、入力 90° で、左右の外側 12°・内側 8°・下 9°・上 15° にする（4 つを見分けられるよう、すべて別の値）。
    /// </summary>
    public class LookAtEyeBoneRootRotationTests
    {
        private const float InputRangeDegrees = 90f;
        private const float OuterDegrees = 12f;
        private const float InnerDegrees = 8f;
        private const float DownDegrees = 9f;
        private const float UpDegrees = 15f;

        private const double ToleranceDegrees = 0.01;

        // 目が「動いた」と見なす下限。戻ることや差を確かめる前に、比べる前の状態が実際に動いていることを確かめるのに使う
        private const double MovedDegrees = 1.0;

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // 頭と目の休みの回転。目の骨のローカル・ワールドの回転が単位回転でない骨格（正規化されていないモデル）にする
        private static readonly Quaternion HeadRest = Quaternion.Euler(8f, -12f, 4f);
        private static readonly Quaternion LeftEyeRest = Quaternion.Euler(10f, -20f, 5f);
        private static readonly Quaternion RightEyeRest = Quaternion.Euler(-7f, 15f, -4f);

        // 作ったあとで頭を傾ける回転（頭のローカルで、休みの回転の後ろに掛ける）
        private static readonly Quaternion HeadTilt = Quaternion.Euler(-15f, 10f, 20f);

        private readonly List<Object> created = new List<Object>();

        private sealed class Rig
        {
            // ルートに回転を与える親。ルートに回転を直接入れた骨格では null
            public Transform Parent;
            public Transform Root;
            public Transform Head;
            public Transform LeftEye;
            public Transform RightEye;
            public object Applicable;
            public Quaternion RootAtCreation;
            public Quaternion LeftLocalAtCreation;
            public Quaternion RightLocalAtCreation;
            public Quaternion LeftWorldAtCreation;
            public Quaternion RightWorldAtCreation;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created)
            {
                if (o != null)
                {
                    Object.DestroyImmediate(o);
                }
            }

            created.Clear();
        }

        // ---- 作った時点のルートが単位回転 ----

        [TestCase(25f, 85f)]
        [TestCase(-30f, -20f)]
        [TestCase(0f, 40f)]
        [TestCase(-10f, 0f)]
        [TestCase(120f, -120f)]
        [TestCase(0f, 0f)]
        [Description("作った時点のルートが単位回転なら、目の骨の回転は今までと同じになる")]
        public void Apply_RotatesEyeBonesAsBefore_WhenRootIsIdentityAtCreation(float yaw, float pitch)
        {
            // Arrange
            var rig = Build(Quaternion.identity);

            // Act
            Apply(rig, yaw, pitch);

            // Assert
            // 単位回転のルートでは、目の骨のローカルの回転は
            // 「作った時点のローカル × 作った時点のワールドの逆 × Euler(写した pitch, 写した yaw, 0) × 作った時点のワールド」になる
            var (leftYaw, rightYaw) = MappedYaws(yaw);
            var bonePitch = -MappedPitchUp(pitch);
            var expectedLeft = rig.LeftLocalAtCreation * Quaternion.Inverse(rig.LeftWorldAtCreation)
                * Quaternion.Euler(bonePitch, leftYaw, 0f) * rig.LeftWorldAtCreation;
            var expectedRight = rig.RightLocalAtCreation * Quaternion.Inverse(rig.RightWorldAtCreation)
                * Quaternion.Euler(bonePitch, rightYaw, 0f) * rig.RightWorldAtCreation;

            AssertSameRotation(rig.LeftEye.localRotation, expectedLeft, "左目のローカルの回転 (" + yaw + ", " + pitch + ")");
            AssertSameRotation(rig.RightEye.localRotation, expectedRight, "右目のローカルの回転 (" + yaw + ", " + pitch + ")");
        }

        // ---- 作った時点のルートが Y 軸 180° ----

        [TestCase(0f, 40f)]
        [TestCase(25f, 0f)]
        [TestCase(25f, 85f)]
        [TestCase(-30f, -20f)]
        [Description("作った時点のルートがワールドの Y 軸で 180° 回っていても、上（pitch 正）を渡すと目はモデルから見て上を向き、右（yaw 正）を渡すとモデルから見て右を向く")]
        public void Apply_TurnsEyesUpAndRightSeenFromModel_WhenRootIsTurned180AroundYAtCreation(float yaw, float pitch)
        {
            // Arrange
            var rig = Build(Quaternion.Euler(0f, 180f, 0f));

            // Act
            Apply(rig, yaw, pitch);

            // Assert
            var (leftYaw, rightYaw) = MappedYaws(yaw);
            var pitchUp = MappedPitchUp(pitch);
            AssertGazeSeenFromModel(rig, rig.LeftEye, rig.LeftWorldAtCreation, yaw, pitch, leftYaw, pitchUp, "左目");
            AssertGazeSeenFromModel(rig, rig.RightEye, rig.RightWorldAtCreation, yaw, pitch, rightYaw, pitchUp, "右目");
        }

        // ---- 作った時点のルートがどの向きでも ----

        [TestCase("y90", 25f, 85f)]
        [TestCase("y90", -30f, -20f)]
        [TestCase("yMinus90", 25f, 85f)]
        [TestCase("y180", 25f, 85f)]
        [TestCase("y180", -30f, -20f)]
        [TestCase("y180Tilted", 25f, 85f)]
        [TestCase("y180Tilted", -30f, -20f)]
        [TestCase("y180Tilted", 25f, 0f)]
        [TestCase("arbitrary", 25f, 85f)]
        [TestCase("arbitrary", -30f, -20f)]
        [TestCase("arbitrary", 25f, 0f)]
        [Description("作った時点のルートがどの向きでも（Y 軸 90°・傾きを含む）、目の骨の回転はモデルのルートから見て、ルートが単位回転のときと同じになる")]
        public void Apply_RotatesEyeBonesSeenFromRootAsWithIdentityRoot_ForAnyRootRotationAtCreation(string rootName, float yaw, float pitch)
        {
            // Arrange
            var reference = Build(Quaternion.identity);
            var rig = Build(RootNamed(rootName));

            // Act
            Apply(reference, yaw, pitch);
            Apply(rig, yaw, pitch);

            // Assert
            AssertReferenceFollowsMappedAngles(reference, yaw, pitch);
            var because = "ルート " + rootName + "、(" + yaw + ", " + pitch + ")";
            AssertSameRotation(SeenFromRoot(rig, rig.LeftEye), SeenFromRoot(reference, reference.LeftEye), "モデルから見た左目の回転、" + because);
            AssertSameRotation(SeenFromRoot(rig, rig.RightEye), SeenFromRoot(reference, reference.RightEye), "モデルから見た右目の回転、" + because);
        }

        // ---- 作ったあとでルートや頭が動く ----

        [TestCase("identity", "y90")]
        [TestCase("y180", "identity")]
        [TestCase("y180", "arbitrary")]
        [TestCase("y180Tilted", "y90")]
        [Description("作ったあとでルートが回っても、目の骨はルートに付いて動き、今のルートから見た目の骨の回転は、ルートが単位回転で作って動かさないときと同じになる")]
        public void Apply_RotatesEyeBonesSeenFromCurrentRootAsWithIdentityRoot_WhenRootTurnsAfterCreation(string atCreation, string afterCreation)
        {
            // Arrange
            const float yaw = 25f;
            const float pitch = 85f;
            var reference = Build(Quaternion.identity);
            var rig = Build(RootNamed(atCreation));
            rig.Root.rotation = RootNamed(afterCreation);

            // Act
            Apply(reference, yaw, pitch);
            Apply(rig, yaw, pitch);

            // Assert
            AssertReferenceFollowsMappedAngles(reference, yaw, pitch);
            var because = "作った時点のルート " + atCreation + "、作ったあとのルート " + afterCreation;
            AssertSameRotation(SeenFromRoot(rig, rig.LeftEye), SeenFromRoot(reference, reference.LeftEye), "今のルートから見た左目の回転、" + because);
            AssertSameRotation(SeenFromRoot(rig, rig.RightEye), SeenFromRoot(reference, reference.RightEye), "今のルートから見た右目の回転、" + because);
        }

        [TestCase("identity")]
        [TestCase("y180")]
        [TestCase("y180Tilted")]
        [Description("作ったあとで頭が傾いても、目の骨は頭に付いて動き、頭から見た目の骨の回転は、ルートが単位回転で頭が傾かないときと同じになる")]
        public void Apply_RotatesEyeBonesSeenFromHeadAsWithIdentityRootAndUntiltedHead_WhenHeadTiltsAfterCreation(string rootName)
        {
            // Arrange
            const float yaw = 25f;
            const float pitch = 85f;
            var reference = Build(Quaternion.identity);
            var rig = Build(RootNamed(rootName));
            rig.Head.localRotation = HeadRest * HeadTilt;

            // Act
            Apply(reference, yaw, pitch);
            Apply(rig, yaw, pitch);

            // Assert
            AssertReferenceFollowsMappedAngles(reference, yaw, pitch);
            var because = "ルート " + rootName + "、作ったあとで頭を傾けたとき";
            AssertSameRotation(SeenFromHead(rig, rig.LeftEye), SeenFromHead(reference, reference.LeftEye), "頭から見た左目の回転、" + because);
            AssertSameRotation(SeenFromHead(rig, rig.RightEye), SeenFromHead(reference, reference.RightEye), "頭から見た右目の回転、" + because);
        }

        // ---- ルートが親から回転を受ける ----
        // アプリでは、読んだモデル（ルート）を Y 軸 180° の親（Model）の子に入れ、ルート自身のローカルの回転は単位回転にする

        [TestCase(0f, 40f)]
        [TestCase(25f, 0f)]
        [TestCase(25f, 85f)]
        [TestCase(-30f, -20f)]
        [Description("ルート自身のローカルの回転が単位回転で、親から Y 軸 180° の回転を受けていても、上（pitch 正）を渡すと目はモデルから見て上を向き、右（yaw 正）を渡すとモデルから見て右を向く")]
        public void Apply_TurnsEyesUpAndRightSeenFromModel_WhenParentTurnsRoot180AroundYAtCreation(float yaw, float pitch)
        {
            // Arrange
            var rig = Build(Quaternion.Euler(0f, 180f, 0f), rotationFromParent: true);

            // Act
            Apply(rig, yaw, pitch);

            // Assert
            var (leftYaw, rightYaw) = MappedYaws(yaw);
            var pitchUp = MappedPitchUp(pitch);
            AssertGazeSeenFromModel(rig, rig.LeftEye, rig.LeftWorldAtCreation, yaw, pitch, leftYaw, pitchUp, "左目");
            AssertGazeSeenFromModel(rig, rig.RightEye, rig.RightWorldAtCreation, yaw, pitch, rightYaw, pitchUp, "右目");
        }

        [TestCase("y90", 25f, 85f)]
        [TestCase("y180", 25f, 85f)]
        [TestCase("y180", -30f, -20f)]
        [TestCase("y180Tilted", 25f, 85f)]
        [TestCase("arbitrary", 25f, 85f)]
        [TestCase("arbitrary", -30f, -20f)]
        [Description("ルート自身のローカルの回転が単位回転で、作った時点に親からどの向きの回転を受けていても、目の骨の回転はモデルのルートから見て、ルートが単位回転のときと同じになる")]
        public void Apply_RotatesEyeBonesSeenFromRootAsWithIdentityRoot_ForAnyParentRotationAtCreation(string parentName, float yaw, float pitch)
        {
            // Arrange
            var reference = Build(Quaternion.identity);
            var rig = Build(RootNamed(parentName), rotationFromParent: true);

            // Act
            Apply(reference, yaw, pitch);
            Apply(rig, yaw, pitch);

            // Assert
            AssertReferenceFollowsMappedAngles(reference, yaw, pitch);
            var because = "親 " + parentName + "、(" + yaw + ", " + pitch + ")";
            AssertSameRotation(SeenFromRoot(rig, rig.LeftEye), SeenFromRoot(reference, reference.LeftEye), "モデルから見た左目の回転、" + because);
            AssertSameRotation(SeenFromRoot(rig, rig.RightEye), SeenFromRoot(reference, reference.RightEye), "モデルから見た右目の回転、" + because);
        }

        [TestCase("y180", "identity")]
        [TestCase("y180", "arbitrary")]
        [TestCase("arbitrary", "y90")]
        [Description("ルート自身のローカルの回転が単位回転で、作ったあとで親が回っても、目の骨はルートに付いて動き、今のルートから見た目の骨の回転は、ルートが単位回転で作って動かさないときと同じになる")]
        public void Apply_RotatesEyeBonesSeenFromCurrentRootAsWithIdentityRoot_WhenParentTurnsAfterCreation(string atCreation, string afterCreation)
        {
            // Arrange
            const float yaw = 25f;
            const float pitch = 85f;
            var reference = Build(Quaternion.identity);
            var rig = Build(RootNamed(atCreation), rotationFromParent: true);
            rig.Parent.rotation = RootNamed(afterCreation);
            AssertSameRotation(rig.Root.localRotation, Quaternion.identity, "ハーネス: 親を回したらルートのローカルの回転が単位回転でなくなった");
            AssertSameRotation(rig.Root.rotation, RootNamed(afterCreation), "ハーネス: 親を回してもルートのワールドの回転が付いてこない");

            // Act
            Apply(reference, yaw, pitch);
            Apply(rig, yaw, pitch);

            // Assert
            AssertReferenceFollowsMappedAngles(reference, yaw, pitch);
            var because = "作った時点の親 " + atCreation + "、作ったあとの親 " + afterCreation;
            AssertSameRotation(SeenFromRoot(rig, rig.LeftEye), SeenFromRoot(reference, reference.LeftEye), "今のルートから見た左目の回転、" + because);
            AssertSameRotation(SeenFromRoot(rig, rig.RightEye), SeenFromRoot(reference, reference.RightEye), "今のルートから見た右目の回転、" + because);
        }

        // ---- 角度 (0, 0) と Restore ----

        [TestCase("identity", "zero")]
        [TestCase("identity", "restore")]
        [TestCase("y90", "zero")]
        [TestCase("y90", "restore")]
        [TestCase("y180", "zero")]
        [TestCase("y180", "restore")]
        [TestCase("y180Tilted", "zero")]
        [TestCase("y180Tilted", "restore")]
        [TestCase("arbitrary", "zero")]
        [TestCase("arbitrary", "restore")]
        [Description("角度 (0, 0) を渡す（Restore を含む）と、目の骨は作った時点の回転に戻る")]
        public void ApplyZeroOrRestore_ReturnsEyeBonesToRotationAtCreation(string rootName, string how)
        {
            // Arrange
            var rig = Build(RootNamed(rootName));
            Apply(rig, 25f, 85f);
            var leftMoved = AngleDegrees(rig.LeftEye.localRotation, rig.LeftLocalAtCreation);
            var rightMoved = AngleDegrees(rig.RightEye.localRotation, rig.RightLocalAtCreation);
            Assert.That(leftMoved, Is.GreaterThan(MovedDegrees), "ハーネス: (25, 85) を渡しても左目が動かず、戻ったことを見分けられない: " + leftMoved.ToString("F4") + "°");
            Assert.That(rightMoved, Is.GreaterThan(MovedDegrees), "ハーネス: (25, 85) を渡しても右目が動かず、戻ったことを見分けられない: " + rightMoved.ToString("F4") + "°");

            // Act
            if (how == "zero")
            {
                Apply(rig, 0f, 0f);
            }
            else
            {
                Restore(rig);
            }

            // Assert
            var because = "ルート " + rootName + "、" + (how == "zero" ? "(0, 0) を渡したあと" : "Restore のあと");
            AssertSameRotation(rig.LeftEye.localRotation, rig.LeftLocalAtCreation, "左目のローカルの回転、" + because);
            AssertSameRotation(rig.RightEye.localRotation, rig.RightLocalAtCreation, "右目のローカルの回転、" + because);
            AssertSameRotation(rig.LeftEye.rotation, rig.LeftWorldAtCreation, "左目のワールドの回転、" + because);
            AssertSameRotation(rig.RightEye.rotation, rig.RightWorldAtCreation, "右目のワールドの回転、" + because);
        }

        // ---- 左右の目の内側・外側 ----

        [TestCase("identity", 25f)]
        [TestCase("identity", -25f)]
        [TestCase("identity", 120f)]
        [TestCase("identity", -120f)]
        [TestCase("y90", 25f)]
        [TestCase("y90", -25f)]
        [TestCase("y90", 120f)]
        [TestCase("y90", -120f)]
        [TestCase("y180", 25f)]
        [TestCase("y180", -25f)]
        [TestCase("y180", 120f)]
        [TestCase("y180", -120f)]
        [Description("左右の目で内側・外側の range map を使い分けること（yaw の正負で選ぶ。右へは左目が内側・右目が外側、左へは左目が外側・右目が内側）は変わらない")]
        public void Apply_UsesInnerAndOuterRangeMapsPerEyeBySignOfYaw(string rootName, float yaw)
        {
            // Arrange
            Assert.That(InnerDegrees, Is.Not.EqualTo(OuterDegrees), "ハーネス: 内側と外側の range map が同じ値で、使い分けを見分けられない");
            var rig = Build(RootNamed(rootName));

            // Act
            Apply(rig, yaw, 0f);

            // Assert
            var input = Mathf.Abs(yaw);
            var sign = Math.Sign(yaw);
            var expectedLeft = sign * Mapped(input, yaw > 0 ? InnerDegrees : OuterDegrees);
            var expectedRight = sign * Mapped(input, yaw > 0 ? OuterDegrees : InnerDegrees);
            var left = GazeSeenFromModel(rig, rig.LeftEye, rig.LeftWorldAtCreation);
            var right = GazeSeenFromModel(rig, rig.RightEye, rig.RightWorldAtCreation);
            var because = "ルート " + rootName + "、yaw " + yaw;
            Assert.That(YawOf(left), Is.EqualTo((double)expectedLeft).Within(ToleranceDegrees), "モデルから見た左目の左右の角度、" + because + " " + Show(left));
            Assert.That(YawOf(right), Is.EqualTo((double)expectedRight).Within(ToleranceDegrees), "モデルから見た右目の左右の角度、" + because + " " + Show(right));
        }

        // ---- ハーネス ----

        /// <summary>
        /// ルートの回転を root にした骨格を作り、目の骨で動かす設定の Vrm10RuntimeLookAt を作って、目の骨への当て方を取り出す。
        /// 作る前の目の骨のローカル・ワールドの回転と、ルートの回転を覚えておく。
        /// rotationFromParent なら、アプリと同じく回転 root を親（Model）に入れ、ルート（Avatar）はその子にしてローカルの回転を単位回転にする。
        /// </summary>
        private Rig Build(Quaternion root, bool rotationFromParent = false)
        {
            Transform parent = null;
            var avatar = new GameObject("Avatar");
            created.Add(avatar);
            if (rotationFromParent)
            {
                var model = new GameObject("Model");
                created.Add(model);
                model.transform.SetPositionAndRotation(new Vector3(0.4f, 0.2f, -1.5f), root);
                parent = model.transform;
                avatar.transform.SetParent(parent, false);
                avatar.transform.localPosition = Vector3.zero;
                avatar.transform.localRotation = Quaternion.identity;

                // ルートのローカルとワールドの回転が見分けられること。同じだと、どちらを読む実装でも同じ結果になる
                AssertSameRotation(avatar.transform.localRotation, Quaternion.identity, "ハーネス: ルートのローカルの回転が単位回転でない");
                AssertSameRotation(avatar.transform.rotation, root, "ハーネス: ルートのワールドの回転が親から受けた回転にならない");
                var localToWorld = AngleDegrees(avatar.transform.localRotation, avatar.transform.rotation);
                Assert.That(localToWorld, Is.GreaterThan(MovedDegrees), "ハーネス: ルートのローカルとワールドの回転が同じで、親から受けた回転を読んでいるか見分けられない: " + localToWorld.ToString("F4") + "°");
            }
            else
            {
                avatar.transform.SetPositionAndRotation(new Vector3(0.4f, 0.2f, -1.5f), root);
            }

            var constructor = LookAtConstructor();
            var humanoidType = constructor.GetParameters()[1].ParameterType;

            var instance = avatar.AddComponent<Vrm10Instance>();
            Assert.That(instance, Is.Not.Null, "ハーネス: Vrm10Instance を付けられない");
            var humanoid = avatar.GetComponent(humanoidType);
            Assert.That(humanoid, Is.Not.Null, "ハーネス: Vrm10Instance と一緒に UniHumanoid.Humanoid が付かない");

            var hips = Child(avatar.transform, "Hips", new Vector3(0f, 1f, 0f), Quaternion.identity);
            var head = Child(hips, "Head", new Vector3(0f, 0.55f, 0f), HeadRest);
            var leftEye = Child(head, "LeftEye", new Vector3(-0.03f, 0.06f, 0.08f), LeftEyeRest);
            var rightEye = Child(head, "RightEye", new Vector3(0.03f, 0.06f, 0.08f), RightEyeRest);
            var assignBones = humanoidType.GetMethod("AssignBones", Members, null, new[] { typeof(IEnumerable<(HumanBodyBones, Transform)>) }, null);
            Assert.That(assignBones, Is.Not.Null, "ハーネス: Humanoid に AssignBones(IEnumerable<(HumanBodyBones, Transform)>) が無い");
            assignBones.Invoke(humanoid, new object[]
            {
                new List<(HumanBodyBones, Transform)>
                {
                    (HumanBodyBones.Hips, hips),
                    (HumanBodyBones.Head, head),
                    (HumanBodyBones.LeftEye, leftEye),
                    (HumanBodyBones.RightEye, rightEye),
                },
            });
            var getBoneTransform = humanoidType.GetMethod("GetBoneTransform", Members, null, new[] { typeof(HumanBodyBones) }, null);
            Assert.That(getBoneTransform, Is.Not.Null, "ハーネス: Humanoid に GetBoneTransform(HumanBodyBones) が無い");
            Assert.That(getBoneTransform.Invoke(humanoid, new object[] { HumanBodyBones.Head }), Is.SameAs(head), "ハーネス: Humanoid の頭が割り当てられない");
            Assert.That(getBoneTransform.Invoke(humanoid, new object[] { HumanBodyBones.LeftEye }), Is.SameAs(leftEye), "ハーネス: Humanoid の左目が割り当てられない");
            Assert.That(getBoneTransform.Invoke(humanoid, new object[] { HumanBodyBones.RightEye }), Is.SameAs(rightEye), "ハーネス: Humanoid の右目が割り当てられない");

            var vrm = ScriptableObject.CreateInstance<VRM10Object>();
            created.Add(vrm);
            vrm.LookAt.LookAtType = LookAtType.bone;
            vrm.LookAt.HorizontalOuter = new CurveMapper(InputRangeDegrees, OuterDegrees);
            vrm.LookAt.HorizontalInner = new CurveMapper(InputRangeDegrees, InnerDegrees);
            vrm.LookAt.VerticalDown = new CurveMapper(InputRangeDegrees, DownDegrees);
            vrm.LookAt.VerticalUp = new CurveMapper(InputRangeDegrees, UpDegrees);
            instance.Vrm = vrm;

            var rig = new Rig
            {
                Parent = parent,
                Root = avatar.transform,
                Head = head,
                LeftEye = leftEye,
                RightEye = rightEye,
                RootAtCreation = avatar.transform.rotation,
                LeftLocalAtCreation = leftEye.localRotation,
                RightLocalAtCreation = rightEye.localRotation,
                LeftWorldAtCreation = leftEye.rotation,
                RightWorldAtCreation = rightEye.rotation,
            };

            var lookAt = (Vrm10RuntimeLookAt)constructor.Invoke(new object[] { instance, humanoid, null });
            var applicableProperty = typeof(Vrm10RuntimeLookAt).GetProperty("EyeDirectionApplicable", Members);
            Assert.That(applicableProperty, Is.Not.Null, "ハーネス: Vrm10RuntimeLookAt に EyeDirectionApplicable が無い（UniVRM の保持場所が変わった）");
            rig.Applicable = applicableProperty.GetValue(lookAt);
            Assert.That(rig.Applicable, Is.Not.Null, "ハーネス: EyeDirectionApplicable が null");
            Assert.That(rig.Applicable.GetType().Name, Is.EqualTo("LookAtEyeDirectionApplicableToBone"), "ハーネス: 目の骨で動かす当て方が選ばれていない");

            AssertSameRotation(leftEye.localRotation, rig.LeftLocalAtCreation, "ハーネス: 作っただけで左目が動いた");
            AssertSameRotation(rightEye.localRotation, rig.RightLocalAtCreation, "ハーネス: 作っただけで右目が動いた");
            return rig;
        }

        private static Transform Child(Transform parent, string name, Vector3 localPosition, Quaternion localRotation)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPosition;
            t.localRotation = localRotation;
            return t;
        }

        /// <summary>
        /// Vrm10RuntimeLookAt(Vrm10Instance, UniHumanoid.Humanoid, Vrm10RuntimeControlRig)。
        /// テストのアセンブリは UniHumanoid を参照していないので、Humanoid の型はこのコンストラクタの引数から取る。
        /// </summary>
        private static ConstructorInfo LookAtConstructor()
        {
            var constructors = typeof(Vrm10RuntimeLookAt).GetConstructors(Members)
                .Where(c =>
                {
                    var p = c.GetParameters();
                    return p.Length == 3
                        && p[0].ParameterType == typeof(Vrm10Instance)
                        && p[1].ParameterType.FullName == "UniHumanoid.Humanoid"
                        && p[2].ParameterType == typeof(Vrm10RuntimeControlRig);
                })
                .ToArray();
            Assert.That(constructors.Length, Is.EqualTo(1), "ハーネス: Vrm10RuntimeLookAt(Vrm10Instance, Humanoid, Vrm10RuntimeControlRig) のコンストラクタが見つからない");
            return constructors[0];
        }

        private static void Apply(Rig rig, float yaw, float pitch)
        {
            var apply = rig.Applicable.GetType().GetMethods(Members)
                .Where(m => m.Name == "Apply")
                .Where(m =>
                {
                    var p = m.GetParameters();
                    return p.Length == 2 && p[0].ParameterType == typeof(LookAtEyeDirection);
                })
                .ToArray();
            Assert.That(apply.Length, Is.EqualTo(1), "ハーネス: 目の骨への当て方に Apply(LookAtEyeDirection, 重み) が無い");
            apply[0].Invoke(rig.Applicable, new object[] { new LookAtEyeDirection(yaw, pitch), null });
        }

        private static void Restore(Rig rig)
        {
            var restore = rig.Applicable.GetType().GetMethod("Restore", Members, null, Type.EmptyTypes, null);
            Assert.That(restore, Is.Not.Null, "ハーネス: 目の骨への当て方に Restore() が無い");
            restore.Invoke(rig.Applicable, null);
        }

        /// <summary>ルートの回転の名前。y180Tilted は Y 軸 180° に、モデルの軸で前後・左右の傾きを足したもの。</summary>
        private static Quaternion RootNamed(string name)
        {
            switch (name)
            {
                case "identity": return Quaternion.identity;
                case "y90": return Quaternion.Euler(0f, 90f, 0f);
                case "yMinus90": return Quaternion.Euler(0f, -90f, 0f);
                case "y180": return Quaternion.Euler(0f, 180f, 0f);
                case "y180Tilted": return Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(10f, 0f, -8f);
                case "arbitrary": return Quaternion.Euler(-35f, 70f, 120f);
                default: throw new ArgumentException("ハーネス: 知らないルートの回転の名前 " + name);
            }
        }

        /// <summary>range map の写し方。入力は 0〜InputRangeDegrees に切り、出力の上限 output に比例させる。</summary>
        private static float Mapped(float input, float output)
        {
            return Mathf.Clamp01(input / InputRangeDegrees) * output;
        }

        /// <summary>左右の目に写した yaw（度、正が右）。右へは左目が内側・右目が外側、左へは左目が外側・右目が内側。</summary>
        private static (float left, float right) MappedYaws(float yaw)
        {
            if (yaw < 0f)
            {
                return (-Mapped(-yaw, OuterDegrees), -Mapped(-yaw, InnerDegrees));
            }

            return (Mapped(yaw, InnerDegrees), Mapped(yaw, OuterDegrees));
        }

        /// <summary>写した pitch（度、正が上）。上へは上の、下へは下の range map で写す。</summary>
        private static float MappedPitchUp(float pitch)
        {
            return pitch < 0f ? -Mapped(-pitch, DownDegrees) : Mapped(pitch, UpDegrees);
        }

        private static Quaternion SeenFromRoot(Rig rig, Transform eye)
        {
            return Quaternion.Inverse(rig.Root.rotation) * eye.rotation;
        }

        private static Quaternion SeenFromHead(Rig rig, Transform eye)
        {
            return Quaternion.Inverse(rig.Head.rotation) * eye.rotation;
        }

        /// <summary>作った時点にモデルの前を向いていた目のローカルの方向が、今、モデルから見てどちらを向いているか。</summary>
        private static Vector3 GazeSeenFromModel(Rig rig, Transform eye, Quaternion eyeWorldAtCreation)
        {
            var gazeInEye = Quaternion.Inverse(eyeWorldAtCreation) * (rig.RootAtCreation * Vector3.forward);
            return Quaternion.Inverse(rig.Root.rotation) * (eye.rotation * gazeInEye);
        }

        private static double YawOf(Vector3 v)
        {
            return Math.Atan2(v.x, v.z) * 180.0 / Math.PI;
        }

        private static double PitchUpOf(Vector3 v)
        {
            return Math.Atan2(v.y, Math.Sqrt((double)v.x * v.x + (double)v.z * v.z)) * 180.0 / Math.PI;
        }

        private static string Show(Vector3 v)
        {
            return "（モデルから見た視線の yaw " + YawOf(v).ToString("F4") + "°、pitch " + PitchUpOf(v).ToString("F4") + "°）";
        }

        /// <summary>2 つの回転の差の角度（度）。Quaternion.Angle は 0.1° 程度より小さい差を 0 に丸めるので使わない。</summary>
        private static double AngleDegrees(Quaternion a, Quaternion b)
        {
            var d = Quaternion.Inverse(a) * b;
            var v = Math.Sqrt((double)d.x * d.x + (double)d.y * d.y + (double)d.z * d.z);
            return 2.0 * Math.Atan2(v, Math.Abs((double)d.w)) * 180.0 / Math.PI;
        }

        private static void AssertSameRotation(Quaternion actual, Quaternion expected, string because)
        {
            var apart = AngleDegrees(actual, expected);
            Assert.That(apart, Is.LessThanOrEqualTo(ToleranceDegrees),
                because + ": 期待 " + expected.eulerAngles.ToString("F4") + "、実際 " + actual.eulerAngles.ToString("F4") + "、差 " + apart.ToString("F4") + "°");
        }

        /// <summary>
        /// モデルから見た目の視線が、上を渡せば上・下を渡せば下、右を渡せば右・左を渡せば左を向き、写した角度だけ回っていること。
        /// 向きの符号を先に確かめ、そのあと角度の大きさを確かめる。
        /// </summary>
        private static void AssertGazeSeenFromModel(Rig rig, Transform eye, Quaternion eyeWorldAtCreation, float yaw, float pitch, float expectedYaw, float expectedPitchUp, string eyeName)
        {
            var gaze = GazeSeenFromModel(rig, eye, eyeWorldAtCreation);
            var actualYaw = YawOf(gaze);
            var actualPitchUp = PitchUpOf(gaze);
            var because = eyeName + "、(" + yaw + ", " + pitch + ") を渡したとき " + Show(gaze);

            if (pitch > 0f)
            {
                Assert.That(actualPitchUp, Is.GreaterThan(0.0), "上を渡したのに、モデルから見て上を向かない: " + because);
            }
            else if (pitch < 0f)
            {
                Assert.That(actualPitchUp, Is.LessThan(0.0), "下を渡したのに、モデルから見て下を向かない: " + because);
            }

            if (yaw > 0f)
            {
                Assert.That(actualYaw, Is.GreaterThan(0.0), "右を渡したのに、モデルから見て右を向かない: " + because);
            }
            else if (yaw < 0f)
            {
                Assert.That(actualYaw, Is.LessThan(0.0), "左を渡したのに、モデルから見て左を向かない: " + because);
            }

            Assert.That(actualPitchUp, Is.EqualTo((double)expectedPitchUp).Within(ToleranceDegrees), "モデルから見た上下の角度: " + because);
            Assert.That(actualYaw, Is.EqualTo((double)expectedYaw).Within(ToleranceDegrees), "モデルから見た左右の角度: " + because);
        }

        /// <summary>
        /// 比べる相手（単位回転のルートで作った骨格）の目が、モデルから見て写した角度の向きを向いていること。
        /// 相手が写した角度を向いていなければ、「相手と同じ」を確かめても仕様を確かめたことにならない。
        /// </summary>
        private static void AssertReferenceFollowsMappedAngles(Rig reference, float yaw, float pitch)
        {
            var (leftYaw, rightYaw) = MappedYaws(yaw);
            var pitchUp = MappedPitchUp(pitch);
            var left = GazeSeenFromModel(reference, reference.LeftEye, reference.LeftWorldAtCreation);
            var right = GazeSeenFromModel(reference, reference.RightEye, reference.RightWorldAtCreation);
            Assert.That(YawOf(left), Is.EqualTo((double)leftYaw).Within(ToleranceDegrees), "ハーネス: 単位回転のルートの左目の左右の角度 " + Show(left));
            Assert.That(PitchUpOf(left), Is.EqualTo((double)pitchUp).Within(ToleranceDegrees), "ハーネス: 単位回転のルートの左目の上下の角度 " + Show(left));
            Assert.That(YawOf(right), Is.EqualTo((double)rightYaw).Within(ToleranceDegrees), "ハーネス: 単位回転のルートの右目の左右の角度 " + Show(right));
            Assert.That(PitchUpOf(right), Is.EqualTo((double)pitchUp).Within(ToleranceDegrees), "ハーネス: 単位回転のルートの右目の上下の角度 " + Show(right));
        }
    }
}
