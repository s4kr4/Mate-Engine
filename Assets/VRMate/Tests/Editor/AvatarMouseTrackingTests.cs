using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// 本家の AvatarMouseTracking（Assembly-CSharp）がボーンに足す回転を確かめる。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取り、Start / LateUpdate と設定は反射で扱う。
    /// マウスの位置は制御できないので、角度の上下限を同じ値にして目標を固定する。
    /// Animator 役の姿勢は毎フレームの LateUpdate の前にテストが書く（追従はその時点の回転に左から掛ける）。
    /// 追う先の点（静的な TargetScreenPoint）を設定するテストは、カーソルがどこにあっても結果が変わらないよう、
    /// 画面の外の遠い点を使う。TargetScreenPoint は静的なので、各テストの前後で外す。
    /// </summary>
    public class AvatarMouseTrackingTests
    {
        private const string StateName = "Tracking";
        private const float SpineBlend = 0.5f;
        private const float HeadBlend = 0.75f;
        private const float SpineTargetDegrees = 10f;
        private const float ToleranceDegrees = 0.01f;
        private const int Frames = 120;
        private const int ConvergingFrames = 10;
        private const float HeadTurnLimitDegrees = 45f;

        // 収束に要するフレーム数を Time.deltaTime の大きさに依存させないため、Slerp の割合が 1 フレームで 1 に届く値にする
        private const float Immediate = 1e6f;

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type TrackingType = Type.GetType("AvatarMouseTracking, Assembly-CSharp");
        private static readonly Type PermissionType = Type.GetType("TrackingPermission, Assembly-CSharp");

        private static readonly (HumanBodyBones bone, string name, string parent, Vector3 local)[] Skeleton =
        {
            (HumanBodyBones.Hips, "Hips", null, new Vector3(0f, 1f, 0f)),
            (HumanBodyBones.Spine, "Spine", "Hips", new Vector3(0f, 0.1f, 0f)),
            (HumanBodyBones.Chest, "Chest", "Spine", new Vector3(0f, 0.12f, 0f)),
            (HumanBodyBones.UpperChest, "UpperChest", "Chest", new Vector3(0f, 0.12f, 0f)),
            (HumanBodyBones.Neck, "Neck", "UpperChest", new Vector3(0f, 0.12f, 0f)),
            (HumanBodyBones.Head, "Head", "Neck", new Vector3(0f, 0.1f, 0f)),
            (HumanBodyBones.LeftShoulder, "LeftShoulder", "UpperChest", new Vector3(-0.04f, 0.1f, 0f)),
            (HumanBodyBones.LeftUpperArm, "LeftUpperArm", "LeftShoulder", new Vector3(-0.1f, 0f, 0f)),
            (HumanBodyBones.LeftLowerArm, "LeftLowerArm", "LeftUpperArm", new Vector3(-0.25f, 0f, 0f)),
            (HumanBodyBones.LeftHand, "LeftHand", "LeftLowerArm", new Vector3(-0.22f, 0f, 0f)),
            (HumanBodyBones.RightShoulder, "RightShoulder", "UpperChest", new Vector3(0.04f, 0.1f, 0f)),
            (HumanBodyBones.RightUpperArm, "RightUpperArm", "RightShoulder", new Vector3(0.1f, 0f, 0f)),
            (HumanBodyBones.RightLowerArm, "RightLowerArm", "RightUpperArm", new Vector3(0.25f, 0f, 0f)),
            (HumanBodyBones.RightHand, "RightHand", "RightLowerArm", new Vector3(0.22f, 0f, 0f)),
            (HumanBodyBones.LeftUpperLeg, "LeftUpperLeg", "Hips", new Vector3(-0.09f, -0.05f, 0f)),
            (HumanBodyBones.LeftLowerLeg, "LeftLowerLeg", "LeftUpperLeg", new Vector3(0f, -0.42f, 0f)),
            (HumanBodyBones.LeftFoot, "LeftFoot", "LeftLowerLeg", new Vector3(0f, -0.42f, 0f)),
            (HumanBodyBones.RightUpperLeg, "RightUpperLeg", "Hips", new Vector3(0.09f, -0.05f, 0f)),
            (HumanBodyBones.RightLowerLeg, "RightLowerLeg", "RightUpperLeg", new Vector3(0f, -0.42f, 0f)),
            (HumanBodyBones.RightFoot, "RightFoot", "RightLowerLeg", new Vector3(0f, -0.42f, 0f)),
        };

        private static readonly (HumanBodyBones bone, string name, string parent, Vector3 local)[] Eyes =
        {
            (HumanBodyBones.LeftEye, "LeftEye", "Head", new Vector3(-0.03f, 0.06f, 0.08f)),
            (HumanBodyBones.RightEye, "RightEye", "Head", new Vector3(0.03f, 0.06f, 0.08f)),
        };

        // 追う先に使う、画面の左右のずっと外の点（スクリーンの幅によらず、頭・目は角度の上限まで、背骨は端の値まで回る）
        private const float FarAway = 100000f;

        private readonly List<Object> created = new List<Object>();

        private struct Pose
        {
            public Quaternion Spine;
            public Quaternion Chest;
            public Quaternion UpperChest;
            public Quaternion Head;
        }

        private sealed class Rig
        {
            public Component Tracking;
            public Transform Spine;
            public Transform Chest;
            public Transform UpperChest;
            public Transform Head;
            public Transform LeftEye;
            public Transform RightEye;
        }

        [SetUp]
        public void SetUp()
        {
            ClearTargetIfPresent();
        }

        [TearDown]
        public void TearDown()
        {
            ClearTargetIfPresent();

            // GameObject（追従が作る driver を含む）を先に消し、Avatar と Controller はその後に消す
            foreach (var o in created)
            {
                if (o is GameObject && o != null)
                {
                    Object.DestroyImmediate(o);
                }
            }

            foreach (var o in created)
            {
                if (o != null)
                {
                    Object.DestroyImmediate(o);
                }
            }

            created.Clear();
        }

        // ---- 姿勢 ----

        private static Pose Uniform(Quaternion spine, Quaternion chest, Quaternion upperChest, Quaternion head)
        {
            return new Pose { Spine = spine, Chest = chest, UpperChest = upperChest, Head = head };
        }

        private static Quaternion Negated(Quaternion q)
        {
            return new Quaternion(-q.x, -q.y, -q.z, -q.w);
        }

        /// <summary>名前の付いた姿勢。"animating" はフレームごとに別の姿勢を返し、最後のフレーム（Frames - 1）は "measured" になる。</summary>
        private static Pose PoseNamed(string name, int frame)
        {
            switch (name)
            {
                case "identity":
                    return Uniform(Quaternion.identity, Quaternion.identity, Quaternion.identity, Quaternion.identity);
                case "measured":
                    // 実機の aruka で Start の時点に保存された値（Spine・Head）と、Chest・UpperChest の小角度
                    return Uniform(
                        Quaternion.Euler(0.46f, 0.22f, 8.54f),
                        Quaternion.Euler(1.2f, -0.8f, 2.3f),
                        Quaternion.Euler(-0.9f, 1.5f, 1.7f),
                        Quaternion.Euler(-8.17f, 10.53f, -5.31f));
                case "measuredNegated":
                {
                    // 同じ回転を表す -q
                    var m = PoseNamed("measured", frame);
                    return Uniform(Negated(m.Spine), Negated(m.Chest), Negated(m.UpperChest), Negated(m.Head));
                }
                case "quarterTurn":
                    return Uniform(
                        Quaternion.AngleAxis(90f, new Vector3(1f, 2f, 3f).normalized),
                        Quaternion.AngleAxis(95f, Vector3.up),
                        Quaternion.AngleAxis(-88f, Vector3.right),
                        Quaternion.AngleAxis(92f, Vector3.forward));
                case "nearHalfTurn":
                    return Uniform(
                        Quaternion.AngleAxis(179f, Vector3.forward),
                        Quaternion.AngleAxis(178f, Vector3.up),
                        Quaternion.AngleAxis(-179f, new Vector3(1f, 1f, 0f).normalized),
                        Quaternion.AngleAxis(179.5f, Vector3.right));
                case "animating":
                    switch (frame % 3)
                    {
                        case 0: return PoseNamed("identity", frame);
                        case 1: return PoseNamed("quarterTurn", frame);
                        default: return PoseNamed("measured", frame);
                    }
                default:
                    throw new ArgumentException("知らない姿勢: " + name);
            }
        }

        private static Pose WithIdentityHead(Pose pose)
        {
            return Uniform(pose.Spine, pose.Chest, pose.UpperChest, Quaternion.identity);
        }

        private static void Write(Rig rig, Pose pose)
        {
            rig.Spine.localRotation = pose.Spine;
            rig.Chest.localRotation = pose.Chest;
            rig.UpperChest.localRotation = pose.UpperChest;
            rig.Head.localRotation = pose.Head;
        }

        private static Pose Read(Rig rig)
        {
            return Uniform(rig.Spine.localRotation, rig.Chest.localRotation, rig.UpperChest.localRotation, rig.Head.localRotation);
        }

        /// <summary>
        /// 2 つの回転の間の角度（度）。q と -q は同じ回転として 0 を返す。
        /// Quaternion.Angle は約 0.16° 未満を 0 に丸めるので、double で計算する。
        /// </summary>
        private static double AngleDegrees(Quaternion a, Quaternion b)
        {
            var r = Quaternion.Inverse(a) * b;
            var v = Math.Sqrt((double)r.x * r.x + (double)r.y * r.y + (double)r.z * r.z);
            return 2.0 * Math.Atan2(v, Math.Abs((double)r.w)) * 180.0 / Math.PI;
        }

        // ---- 反射 ----

        private static void Set(Component c, string field, object value)
        {
            var f = c.GetType().GetField(field, Members);
            Assert.That(f, Is.Not.Null, "AvatarMouseTracking に " + field + " が無い");
            f.SetValue(c, value);
        }

        private static object Call(Component c, string method, params object[] args)
        {
            var m = c.GetType().GetMethod(method, Members);
            Assert.That(m, Is.Not.Null, "AvatarMouseTracking に " + method + " が無い");
            return m.Invoke(c, args);
        }

        private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public;

        private static PropertyInfo TargetProperty
        {
            get { return TrackingType == null ? null : TrackingType.GetProperty("TargetScreenPoint", StaticMembers); }
        }

        private static FieldInfo TargetField
        {
            get { return TrackingType == null ? null : TrackingType.GetField("TargetScreenPoint", StaticMembers); }
        }

        /// <summary>TargetScreenPoint はプロパティでもフィールドでもよい。型は Vector3?（null ならカーソル）。</summary>
        private static void SetTarget(Vector3? point)
        {
            Assert.That(TrackingType, Is.Not.Null, "Assembly-CSharp に AvatarMouseTracking が無い");
            var property = TargetProperty;
            var field = TargetField;
            Assert.That(property != null || field != null, Is.True, "AvatarMouseTracking に public static な TargetScreenPoint が無い");
            var type = property != null ? property.PropertyType : field.FieldType;
            Assert.That(type, Is.EqualTo(typeof(Vector3?)), "TargetScreenPoint の型が Vector3? でない");
            if (property != null)
            {
                property.SetValue(null, point);
            }
            else
            {
                field.SetValue(null, point);
            }
        }

        private static void ClearTargetIfPresent()
        {
            var property = TargetProperty;
            if (property != null && property.CanWrite && property.PropertyType == typeof(Vector3?))
            {
                property.SetValue(null, null);
            }

            var field = TargetField;
            if (field != null && field.FieldType == typeof(Vector3?))
            {
                field.SetValue(null, null);
            }
        }

        private static Vector3 TrackedPoint()
        {
            Assert.That(TrackingType, Is.Not.Null, "Assembly-CSharp に AvatarMouseTracking が無い");
            var method = TrackingType.GetMethod("TrackedScreenPoint", StaticMembers, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "AvatarMouseTracking に public static な TrackedScreenPoint() が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(Vector3)), "TrackedScreenPoint() の戻り値が Vector3 でない");
            return (Vector3)method.Invoke(null, null);
        }

        private static void SetPermission(object permission, string field, object value)
        {
            var f = PermissionType.GetField(field, Members);
            Assert.That(f, Is.Not.Null, "TrackingPermission に " + field + " が無い");
            f.SetValue(permission, value);
        }

        // ---- 骨格と追従 ----

        private Rig BuildRig(bool withEyes = false)
        {
            Assert.That(TrackingType, Is.Not.Null, "Assembly-CSharp に AvatarMouseTracking が無い");
            Assert.That(PermissionType, Is.Not.Null, "Assembly-CSharp に TrackingPermission が無い");

            var cameraObject = new GameObject("MouseTrackingCamera", typeof(Camera));
            created.Add(cameraObject);
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetPositionAndRotation(new Vector3(0f, 1.5f, 3f), Quaternion.Euler(0f, 180f, 0f));

            var root = new GameObject("MouseTrackingRig");
            created.Add(root);
            var bones = new Dictionary<string, Transform>();
            var human = new List<HumanBone>();
            var skeleton = new List<SkeletonBone>
            {
                new SkeletonBone { name = root.name, position = Vector3.zero, rotation = Quaternion.identity, scale = Vector3.one },
            };
            foreach (var (bone, name, parent, local) in withEyes ? Skeleton.Concat(Eyes) : Skeleton)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent == null ? root.transform : bones[parent], false);
                t.localPosition = local;
                bones[name] = t;
                skeleton.Add(new SkeletonBone { name = name, position = local, rotation = Quaternion.identity, scale = Vector3.one });
                human.Add(new HumanBone
                {
                    humanName = HumanTrait.BoneName[(int)bone],
                    boneName = name,
                    limit = new HumanLimit { useDefaultValues = true },
                });
            }

            var avatar = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription
            {
                human = human.ToArray(),
                skeleton = skeleton.ToArray(),
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false,
            });
            created.Add(avatar);
            Assert.That(avatar.isValid && avatar.isHuman, Is.True, "Humanoid の Avatar を作れない");

            var controller = new AnimatorController();
            created.Add(controller);
            controller.AddLayer("Base Layer");
            var machine = controller.layers[0].stateMachine;
            created.Add(machine);
            var state = machine.AddState(StateName);
            created.Add(state);
            machine.defaultState = state;

            var animator = root.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.runtimeAnimatorController = controller;
            animator.Rebind();
            animator.Update(0f);
            Assert.That(animator.isHuman, Is.True, "Animator が Humanoid でない");
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, Is.EqualTo(Animator.StringToHash(StateName)),
                "Animator が許可したステートにいない");

            var tracking = root.AddComponent(TrackingType);
            var permission = Activator.CreateInstance(PermissionType);
            SetPermission(permission, "stateOrParameterName", StateName);
            SetPermission(permission, "isParameter", false);
            SetPermission(permission, "allowHead", true);
            SetPermission(permission, "allowSpine", true);
            SetPermission(permission, "allowEye", withEyes);
            var permissions = (IList)TrackingType.GetField("trackingPermissions", Members).GetValue(tracking);
            permissions.Clear();
            permissions.Add(permission);

            return new Rig
            {
                Tracking = tracking,
                Spine = bones["Spine"],
                Chest = bones["Chest"],
                UpperChest = bones["UpperChest"],
                Head = bones["Head"],
                LeftEye = withEyes ? bones["LeftEye"] : null,
                RightEye = withEyes ? bones["RightEye"] : null,
            };
        }

        /// <summary>
        /// startPose で Start を呼び、毎フレーム framePose を書いてから LateUpdate を呼ぶ。
        /// 戻り値の written は最後のフレームに Animator 役が書いた姿勢。
        /// </summary>
        private (Rig rig, Pose written) Track(string startPose, string framePose, float spineTargetDegrees, float headLimitDegrees)
        {
            return Track(PoseNamed(startPose, 0), frame => PoseNamed(framePose, frame), spineTargetDegrees, headLimitDegrees, Immediate, Frames, null);
        }

        /// <summary>
        /// smoothness は head と spine の Slerp に掛かる値。afterFrame は各フレームの LateUpdate の直後に、
        /// フレーム番号・骨格・そのフレームに Animator 役が書いた姿勢を受け取る。
        /// </summary>
        private (Rig rig, Pose written) Track(Pose startPose, Func<int, Pose> framePose, float spineTargetDegrees, float headLimitDegrees,
            float smoothness, int frames, Action<int, Rig, Pose> afterFrame)
        {
            Assert.That(Time.deltaTime, Is.GreaterThan(0f), "Time.deltaTime が 0 では driver が初期値から動かず、追従の結果を確かめられない");

            var rig = BuildRig();
            Set(rig.Tracking, "enableMouseTracking", true);
            Set(rig.Tracking, "spineMinRotation", spineTargetDegrees);
            Set(rig.Tracking, "spineMaxRotation", spineTargetDegrees);
            Set(rig.Tracking, "headYawLimit", headLimitDegrees);
            Set(rig.Tracking, "headPitchLimit", headLimitDegrees);
            Set(rig.Tracking, "headSmoothness", smoothness);
            Set(rig.Tracking, "spineSmoothness", smoothness);
            Set(rig.Tracking, "spineFadeSpeed", Immediate);
            Set(rig.Tracking, "headBlend", HeadBlend);
            Set(rig.Tracking, "spineBlend", SpineBlend);

            Write(rig, startPose);
            Call(rig.Tracking, "Start");

            var written = default(Pose);
            for (var frame = 0; frame < frames; frame++)
            {
                Write(rig, framePose(frame));
                written = Read(rig);
                Call(rig.Tracking, "LateUpdate");
                afterFrame?.Invoke(frame, rig, written);
            }

            Assert.That((bool)Call(rig.Tracking, "IsAllowed", "Head"), Is.True, "頭の追従が許可されていない");
            Assert.That((bool)Call(rig.Tracking, "IsAllowed", "Spine"), Is.True, "背骨の追従が許可されていない");
            return (rig, written);
        }

        private static string Describe(string bone, double angle)
        {
            return bone + " " + angle.ToString("F4") + "°";
        }

        // ---- 目標が回転なしのとき ----

        [TestCase("identity", "identity")]
        [TestCase("identity", "measured")]
        [TestCase("identity", "animating")]
        [TestCase("measured", "measured")]
        [TestCase("measured", "identity")]
        [TestCase("measuredNegated", "measured")]
        [TestCase("quarterTurn", "quarterTurn")]
        [TestCase("nearHalfTurn", "measured")]
        [TestCase("measured", "animating")]
        public void LateUpdate_KeepsAnimatedPose_WhenTargetIsNoRotation(string startPose, string framePose)
        {
            var (rig, written) = Track(startPose, framePose, 0f, 0f);

            var spine = AngleDegrees(rig.Spine.localRotation, written.Spine);
            var chest = AngleDegrees(rig.Chest.localRotation, written.Chest);
            var upperChest = AngleDegrees(rig.UpperChest.localRotation, written.UpperChest);
            var head = AngleDegrees(rig.Head.localRotation, written.Head);

            var worst = Math.Max(Math.Max(spine, chest), Math.Max(upperChest, head));
            Assert.That(worst, Is.LessThanOrEqualTo(ToleranceDegrees),
                "Animator の姿勢からのずれ: " + Describe("Spine", spine) + ", " + Describe("Chest", chest) + ", "
                + Describe("UpperChest", upperChest) + ", " + Describe("Head", head));
        }

        // ---- 背骨の目標が固定の値のとき ----

        [TestCase("identity", "identity")]
        [TestCase("identity", "measured")]
        [TestCase("identity", "animating")]
        [TestCase("measured", "measured")]
        [TestCase("measured", "identity")]
        [TestCase("measuredNegated", "measured")]
        [TestCase("quarterTurn", "quarterTurn")]
        [TestCase("nearHalfTurn", "measured")]
        [TestCase("measured", "animating")]
        public void LateUpdate_AddsSpineTargetScaledPerBone_WhenSpineTargetIsFixed(string startPose, string framePose)
        {
            var (rig, written) = Track(startPose, framePose, SpineTargetDegrees, 0f);

            // 目標は Euler(0, -targetY, 0)。許可されている間 spineTrackingWeight は 1 に収束するので a = spineBlend
            var target = Quaternion.Euler(0f, -SpineTargetDegrees, 0f);
            var applied = 1f * SpineBlend;
            var expectedSpine = Quaternion.Slerp(Quaternion.identity, target, applied);
            var expectedChest = Quaternion.Slerp(Quaternion.identity, target, 0.8f * applied);
            var expectedUpperChest = Quaternion.Slerp(Quaternion.identity, target, 0.6f * applied);

            var addedSpine = rig.Spine.localRotation * Quaternion.Inverse(written.Spine);
            var addedChest = rig.Chest.localRotation * Quaternion.Inverse(written.Chest);
            var addedUpperChest = rig.UpperChest.localRotation * Quaternion.Inverse(written.UpperChest);

            Assert.That(AngleDegrees(Quaternion.identity, addedSpine), Is.GreaterThan(1.0), "背骨に何も足されていない");

            var spine = AngleDegrees(addedSpine, expectedSpine);
            var chest = AngleDegrees(addedChest, expectedChest);
            var upperChest = AngleDegrees(addedUpperChest, expectedUpperChest);
            var head = AngleDegrees(rig.Head.localRotation, written.Head);

            var worst = Math.Max(Math.Max(spine, chest), Math.Max(upperChest, head));
            Assert.That(worst, Is.LessThanOrEqualTo(ToleranceDegrees),
                "期待する追従からのずれ: " + Describe("Spine", spine) + ", " + Describe("Chest", chest) + ", "
                + Describe("UpperChest", upperChest) + ", " + Describe("Head", head)
                + "（足された角度 Spine " + AngleDegrees(Quaternion.identity, addedSpine).ToString("F4") + "°, 期待 "
                + AngleDegrees(Quaternion.identity, expectedSpine).ToString("F4") + "°）");
        }

        // ---- 頭の追従が働いていること ----

        [Test]
        public void LateUpdate_TurnsHead_WhenHeadLimitsAllowTurning()
        {
            var (rig, written) = Track("identity", "identity", 0f, 45f);

            var turned = AngleDegrees(rig.Head.localRotation, written.Head);

            Assert.That(turned, Is.GreaterThan(0.5), "頭が回っていない（DoHead が動いていない）: " + turned.ToString("F4") + "°");
        }

        // ---- 収束の途中 ----

        [TestCase("identity", "measured")]
        [TestCase("measured", "measured")]
        [TestCase("measured", "identity")]
        [TestCase("measuredNegated", "measured")]
        [TestCase("quarterTurn", "quarterTurn")]
        [TestCase("nearHalfTurn", "measured")]
        public void LateUpdate_KeepsAnimatedPoseOnEveryFrame_WhileConvergingToNoRotation(string startPose, string framePose)
        {
            // Slerp の割合が 1 フレームで 0.5 になる値。driver が目標に届く前のフレームも見る
            var halfPerFrame = 0.5f / Time.deltaTime;
            var names = new[] { "Spine", "Chest", "UpperChest", "Head" };
            var first = new double[4];
            var worst = new double[4];
            var worstFrame = new int[4];

            Track(PoseNamed(startPose, 0), frame => PoseNamed(framePose, frame), 0f, 0f, halfPerFrame, ConvergingFrames,
                (frame, rig, written) =>
                {
                    var angles = new[]
                    {
                        AngleDegrees(rig.Spine.localRotation, written.Spine),
                        AngleDegrees(rig.Chest.localRotation, written.Chest),
                        AngleDegrees(rig.UpperChest.localRotation, written.UpperChest),
                        AngleDegrees(rig.Head.localRotation, written.Head),
                    };
                    for (var i = 0; i < angles.Length; i++)
                    {
                        if (frame == 0)
                        {
                            first[i] = angles[i];
                        }

                        if (angles[i] > worst[i])
                        {
                            worst[i] = angles[i];
                            worstFrame[i] = frame;
                        }
                    }
                });

            var report = new List<string>();
            for (var i = 0; i < names.Length; i++)
            {
                report.Add(Describe(names[i], worst[i]) + "（frame " + worstFrame[i] + "、最初のフレーム " + first[i].ToString("F4") + "°）");
            }

            Assert.That(Math.Max(Math.Max(worst[0], worst[1]), Math.Max(worst[2], worst[3])), Is.LessThanOrEqualTo(ToleranceDegrees),
                "Animator の姿勢からの最大のずれ: " + string.Join(", ", report));
        }

        // ---- 頭の目標が回転を持つとき ----

        [TestCase("measured", "measured")]
        [TestCase("identity", "measured")]
        [TestCase("measuredNegated", "measured")]
        [TestCase("quarterTurn", "quarterTurn")]
        [TestCase("nearHalfTurn", "measured")]
        [TestCase("measured", "animating")]
        public void LateUpdate_AddsHeadRotationDecidedByTargetOnly_WhenHeadTurns(string startPose, string framePose)
        {
            // 基準は Start も頭のフレームの姿勢も単位回転にした骨格（頭以外のフレームの姿勢は同じなので、頭の目標も同じになる）
            var (reference, referenceWritten) = Track(PoseNamed("identity", 0), frame => WithIdentityHead(PoseNamed(framePose, frame)),
                0f, HeadTurnLimitDegrees, Immediate, Frames, null);
            var (rig, written) = Track(PoseNamed(startPose, 0), frame => PoseNamed(framePose, frame),
                0f, HeadTurnLimitDegrees, Immediate, Frames, null);

            var expected = reference.Head.localRotation * Quaternion.Inverse(referenceWritten.Head);
            var added = rig.Head.localRotation * Quaternion.Inverse(written.Head);
            var turned = AngleDegrees(Quaternion.identity, expected);

            Assert.That(turned, Is.GreaterThan(1.0), "頭が回っていない: " + turned.ToString("F4") + "°");
            var difference = AngleDegrees(added, expected);
            Assert.That(difference, Is.LessThanOrEqualTo(ToleranceDegrees),
                "頭に左から足された回転の基準との差 " + difference.ToString("F4") + "°（基準で回った角度 " + turned.ToString("F4")
                + "°、この骨格で回った角度 " + AngleDegrees(Quaternion.identity, added).ToString("F4") + "°）");
        }

        // ---- 追う先の点 ----

        private static Vector3 FarLeft
        {
            get { return new Vector3(-FarAway, 0f, 0f); }
        }

        private static Vector3 FarRight
        {
            get { return new Vector3(FarAway, 0f, 0f); }
        }

        /// <summary>
        /// 単位回転の姿勢で Start と各フレームの LateUpdate を呼ぶ。target はフレームごとの追う先（null ならカーソル）で、
        /// LateUpdate の直前に設定する。configure は Start の前に追従の設定を上書きする。
        /// </summary>
        private Rig TrackToward(Func<int, Vector3?> target, Action<Component> configure, bool withEyes = false)
        {
            Assert.That(Time.deltaTime, Is.GreaterThan(0f), "Time.deltaTime が 0 では driver が初期値から動かず、追従の結果を確かめられない");

            var rig = BuildRig(withEyes);
            Set(rig.Tracking, "enableMouseTracking", true);
            Set(rig.Tracking, "spineMinRotation", 0f);
            Set(rig.Tracking, "spineMaxRotation", 0f);
            Set(rig.Tracking, "headYawLimit", HeadTurnLimitDegrees);
            Set(rig.Tracking, "headPitchLimit", HeadTurnLimitDegrees);
            Set(rig.Tracking, "headSmoothness", Immediate);
            Set(rig.Tracking, "spineSmoothness", Immediate);
            Set(rig.Tracking, "spineFadeSpeed", Immediate);
            Set(rig.Tracking, "eyeSmoothness", Immediate);
            Set(rig.Tracking, "headBlend", HeadBlend);
            Set(rig.Tracking, "spineBlend", SpineBlend);
            Set(rig.Tracking, "eyeBlend", 1f);
            configure?.Invoke(rig.Tracking);

            var identity = PoseNamed("identity", 0);
            Write(rig, identity);
            Call(rig.Tracking, "Start");

            for (var frame = 0; frame < Frames; frame++)
            {
                // Animator 役として、目の骨も毎フレーム単位回転に書き戻す（目の追従は driver の回転を骨に写すので、結果は変わらない）
                Write(rig, identity);
                if (withEyes)
                {
                    rig.LeftEye.localRotation = Quaternion.identity;
                    rig.RightEye.localRotation = Quaternion.identity;
                }

                SetTarget(target(frame));
                Call(rig.Tracking, "LateUpdate");
            }

            // 許可は LateUpdate が読んだ Animator のステートで決まり、マウス追従がオフだと LateUpdate はステートを読まずに抜けうる。
            // 許可の設定（骨格とステート）が正しいことはオンの実行で確かめ、オフの実行は向きの比較だけで判定する
            var enabled = (bool)rig.Tracking.GetType().GetField("enableMouseTracking", Members).GetValue(rig.Tracking);
            if (enabled)
            {
                Assert.That((bool)Call(rig.Tracking, "IsAllowed", "Head"), Is.True, "頭の追従が許可されていない");
                Assert.That((bool)Call(rig.Tracking, "IsAllowed", "Spine"), Is.True, "背骨の追従が許可されていない");
                if (withEyes)
                {
                    Assert.That((bool)Call(rig.Tracking, "IsAllowed", "Eye"), Is.True, "目の追従が許可されていない");
                }
            }

            return rig;
        }

        [Test]
        public void TrackedScreenPoint_IsMousePosition_WhenTargetIsNotSet()
        {
            SetTarget(null);

            Assert.That(TrackedPoint(), Is.EqualTo(Input.mousePosition));
        }

        [Test]
        public void TrackedScreenPoint_IsTargetPoint_WhenTargetIsSet_AndMousePositionAgainWhenCleared()
        {
            var point = new Vector3(-1234.5f, 678.25f, 0f);

            SetTarget(point);
            Assert.That(TrackedPoint(), Is.EqualTo(point), "設定した点");

            SetTarget(null);
            Assert.That(TrackedPoint(), Is.EqualTo(Input.mousePosition), "外したあと");
        }

        [Test]
        public void LateUpdate_TurnsHeadTowardTargetPointInsteadOfCursor_WhenTargetIsSet()
        {
            // カーソルは同じ位置のままなので、頭がカーソルを読んでいれば左右で同じ向きになる
            var left = TrackToward(frame => FarLeft, null);
            var right = TrackToward(frame => FarRight, null);

            var apart = AngleDegrees(left.Head.localRotation, right.Head.localRotation);
            Assert.That(apart, Is.GreaterThan(HeadTurnLimitDegrees), "左右の遠い点に向けた頭の向きの差 " + apart.ToString("F4") + "°");
        }

        [Test]
        public void LateUpdate_TurnsSpineByTargetPointInsteadOfCursor_WhenTargetIsSet()
        {
            Action<Component> configure = tracking =>
            {
                Set(tracking, "spineMinRotation", -SpineTargetDegrees);
                Set(tracking, "spineMaxRotation", SpineTargetDegrees);
                Set(tracking, "headYawLimit", 0f);
                Set(tracking, "headPitchLimit", 0f);
            };

            // 背骨の目標は Euler(0, -Lerp(min, max, x / 画面の幅), 0)。画面の左の外は min、右の外は max になる
            var cases = new[]
            {
                (point: FarLeft, targetY: -SpineTargetDegrees, name: "左"),
                (point: FarRight, targetY: SpineTargetDegrees, name: "右"),
            };
            foreach (var (point, targetY, name) in cases)
            {
                var rig = TrackToward(frame => point, configure);

                var expected = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(0f, -targetY, 0f), SpineBlend);
                var difference = AngleDegrees(rig.Spine.localRotation, expected);
                Assert.That(difference, Is.LessThanOrEqualTo(ToleranceDegrees),
                    name + "の遠い点で、背骨の期待する追従からのずれ " + difference.ToString("F4") + "°（足された角度 "
                    + AngleDegrees(Quaternion.identity, rig.Spine.localRotation).ToString("F4") + "°）");
            }
        }

        [Test]
        public void LateUpdate_TurnsEyesTowardTargetPointInsteadOfCursor_WhenTargetIsSet()
        {
            Action<Component> configure = tracking =>
            {
                Set(tracking, "headYawLimit", 0f);
                Set(tracking, "headPitchLimit", 0f);
            };
            var yawLimit = (float)TrackingType.GetField("eyeYawLimit", Members).GetValue(BuildRig().Tracking);

            var left = TrackToward(frame => FarLeft, configure, withEyes: true);
            var right = TrackToward(frame => FarRight, configure, withEyes: true);

            var leftApart = AngleDegrees(left.LeftEye.localRotation, right.LeftEye.localRotation);
            var rightApart = AngleDegrees(left.RightEye.localRotation, right.RightEye.localRotation);
            Assert.That(yawLimit, Is.GreaterThan(1f), "目の左右の上限が小さすぎて確かめられない");
            Assert.That(Math.Min(leftApart, rightApart), Is.GreaterThan(yawLimit),
                "左右の遠い点に向けた目の向きの差: 左目 " + leftApart.ToString("F4") + "°, 右目 " + rightApart.ToString("F4") + "°（上限 " + yawLimit + "°）");
        }

        [Test]
        public void LateUpdate_TurnsHeadBackToCursor_WhenTargetIsCleared()
        {
            var cursor = TrackToward(frame => null, null);

            // カーソルの向きからより遠い側の点を使う（カーソルがどこにあっても、設定した点とは別の向きになる）
            var left = TrackToward(frame => FarLeft, null);
            var right = TrackToward(frame => FarRight, null);
            var leftApart = AngleDegrees(left.Head.localRotation, cursor.Head.localRotation);
            var rightApart = AngleDegrees(right.Head.localRotation, cursor.Head.localRotation);
            var point = leftApart >= rightApart ? FarLeft : FarRight;
            var apart = Math.Max(leftApart, rightApart);
            Assert.That(apart, Is.GreaterThan(1.0), "設定した点とカーソルで頭の向きが変わらず、戻ったことを確かめられない: " + apart.ToString("F4") + "°");

            var cleared = TrackToward(frame => frame < Frames / 2 ? point : (Vector3?)null, null);

            var difference = AngleDegrees(cleared.Head.localRotation, cursor.Head.localRotation);
            Assert.That(difference, Is.LessThanOrEqualTo(ToleranceDegrees),
                "外したあとの頭の、カーソルを追う向きとの差 " + difference.ToString("F4") + "°（設定していた間の差 " + apart.ToString("F4") + "°）");
        }

        /// <summary>
        /// カーソルだけを追った骨格・カーソルからより遠い側の点を追い続けた骨格・途中で設定を外した骨格を作り、
        /// bone で選んだ骨の回転を比べる。外した骨格はカーソルだけの骨格と同じ向きで、点を追い続けた骨格とは違う向きであること。
        /// </summary>
        private void AssertReturnsToCursorWhenCleared(string name, Func<Rig, Quaternion> bone, Action<Component> configure, bool withEyes)
        {
            var cursor = bone(TrackToward(frame => null, configure, withEyes));
            var left = bone(TrackToward(frame => FarLeft, configure, withEyes));
            var right = bone(TrackToward(frame => FarRight, configure, withEyes));
            var leftApart = AngleDegrees(left, cursor);
            var rightApart = AngleDegrees(right, cursor);
            var point = leftApart >= rightApart ? FarLeft : FarRight;
            var apart = Math.Max(leftApart, rightApart);
            Assert.That(apart, Is.GreaterThan(1.0), name + ": 設定した点とカーソルで向きが変わらず、戻ったことを確かめられない: " + apart.ToString("F4") + "°");

            var cleared = bone(TrackToward(frame => frame < Frames / 2 ? point : (Vector3?)null, configure, withEyes));

            var difference = AngleDegrees(cleared, cursor);
            Assert.That(difference, Is.LessThanOrEqualTo(ToleranceDegrees),
                name + ": 外したあとの、カーソルを追う向きとの差 " + difference.ToString("F4") + "°（設定していた間の差 " + apart.ToString("F4") + "°）");
        }

        [Test]
        public void LateUpdate_TurnsSpineBackToCursor_WhenTargetIsCleared()
        {
            Action<Component> configure = tracking =>
            {
                Set(tracking, "spineMinRotation", -SpineTargetDegrees);
                Set(tracking, "spineMaxRotation", SpineTargetDegrees);
                Set(tracking, "headYawLimit", 0f);
                Set(tracking, "headPitchLimit", 0f);
            };

            AssertReturnsToCursorWhenCleared("背骨", rig => rig.Spine.localRotation, configure, false);
        }

        [Test]
        public void LateUpdate_TurnsEyesBackToCursor_WhenTargetIsCleared()
        {
            Action<Component> configure = tracking =>
            {
                Set(tracking, "headYawLimit", 0f);
                Set(tracking, "headPitchLimit", 0f);
            };

            AssertReturnsToCursorWhenCleared("左目", rig => rig.LeftEye.localRotation, configure, true);
            AssertReturnsToCursorWhenCleared("右目", rig => rig.RightEye.localRotation, configure, true);
        }

        // ---- マウス追従の設定がオフのとき ----

        /// <summary>configure の後に、マウス追従の設定（enableMouseTracking）を enabled にする。</summary>
        private static Action<Component> WithTracking(bool enabled, Action<Component> configure)
        {
            return tracking =>
            {
                configure?.Invoke(tracking);
                Set(tracking, "enableMouseTracking", enabled);
            };
        }

        // 頭・背骨・目のどれもが、カーソルの位置によらず回る設定（背骨は画面の左端で -10°、右端で +10° を目標にする）
        private static void TurnEverything(Component tracking)
        {
            Set(tracking, "spineMinRotation", -SpineTargetDegrees);
            Set(tracking, "spineMaxRotation", SpineTargetDegrees);
        }

        private static (string name, double angle)[] TurnedFromIdentity(Rig rig)
        {
            return new[]
            {
                ("Spine", AngleDegrees(Quaternion.identity, rig.Spine.localRotation)),
                ("Chest", AngleDegrees(Quaternion.identity, rig.Chest.localRotation)),
                ("UpperChest", AngleDegrees(Quaternion.identity, rig.UpperChest.localRotation)),
                ("Head", AngleDegrees(Quaternion.identity, rig.Head.localRotation)),
                ("LeftEye", AngleDegrees(Quaternion.identity, rig.LeftEye.localRotation)),
                ("RightEye", AngleDegrees(Quaternion.identity, rig.RightEye.localRotation)),
            };
        }

        private static string Describe((string name, double angle)[] angles)
        {
            return string.Join(", ", angles.Select(a => Describe(a.name, a.angle)));
        }

        [Test]
        public void LateUpdate_TurnsHeadTowardTargetPoint_WhenMouseTrackingIsOffAndTargetIsSet()
        {
            var left = TrackToward(frame => FarLeft, WithTracking(false, null));
            var right = TrackToward(frame => FarRight, WithTracking(false, null));

            var apart = AngleDegrees(left.Head.localRotation, right.Head.localRotation);
            Assert.That(apart, Is.GreaterThan(HeadTurnLimitDegrees), "左右の遠い点に向けた頭の向きの差 " + apart.ToString("F4") + "°");
        }

        [Test]
        public void LateUpdate_TurnsSpineByTargetPoint_WhenMouseTrackingIsOffAndTargetIsSet()
        {
            Action<Component> configure = WithTracking(false, tracking =>
            {
                TurnEverything(tracking);
                Set(tracking, "headYawLimit", 0f);
                Set(tracking, "headPitchLimit", 0f);
            });

            var cases = new[]
            {
                (point: FarLeft, targetY: -SpineTargetDegrees, name: "左"),
                (point: FarRight, targetY: SpineTargetDegrees, name: "右"),
            };
            foreach (var (point, targetY, name) in cases)
            {
                var rig = TrackToward(frame => point, configure);

                var expected = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(0f, -targetY, 0f), SpineBlend);
                var difference = AngleDegrees(rig.Spine.localRotation, expected);
                Assert.That(difference, Is.LessThanOrEqualTo(ToleranceDegrees),
                    name + "の遠い点で、背骨の期待する追従からのずれ " + difference.ToString("F4") + "°（足された角度 "
                    + AngleDegrees(Quaternion.identity, rig.Spine.localRotation).ToString("F4") + "°）");
            }
        }

        [Test]
        public void LateUpdate_TurnsEyesTowardTargetPoint_WhenMouseTrackingIsOffAndTargetIsSet()
        {
            Action<Component> configure = WithTracking(false, tracking =>
            {
                Set(tracking, "headYawLimit", 0f);
                Set(tracking, "headPitchLimit", 0f);
            });
            var yawLimit = (float)TrackingType.GetField("eyeYawLimit", Members).GetValue(BuildRig().Tracking);

            var left = TrackToward(frame => FarLeft, configure, withEyes: true);
            var right = TrackToward(frame => FarRight, configure, withEyes: true);

            var leftApart = AngleDegrees(left.LeftEye.localRotation, right.LeftEye.localRotation);
            var rightApart = AngleDegrees(left.RightEye.localRotation, right.RightEye.localRotation);
            Assert.That(Math.Min(leftApart, rightApart), Is.GreaterThan(yawLimit),
                "左右の遠い点に向けた目の向きの差: 左目 " + leftApart.ToString("F4") + "°, 右目 " + rightApart.ToString("F4") + "°（上限 " + yawLimit + "°）");
        }

        [Test]
        public void LateUpdate_LeavesHeadSpineAndEyesUntouched_WhenMouseTrackingIsOffAndTargetIsNotSet()
        {
            // 同じ設定でマウス追従をオンにすれば、カーソルだけで 6 つの骨がすべて回ること（空振りでないことの前提）
            var on = TurnedFromIdentity(TrackToward(frame => null, WithTracking(true, TurnEverything), withEyes: true));
            Assert.That(on.Min(a => a.angle), Is.GreaterThan(0.5), "オンでも回らない骨があり、動かされないことを確かめられない: " + Describe(on));

            // 骨は毎フレーム LateUpdate の前に単位回転へ書き戻すので、LateUpdate の後も単位回転なら動かされていない
            var off = TurnedFromIdentity(TrackToward(frame => null, WithTracking(false, TurnEverything), withEyes: true));

            Assert.That(off.Max(a => a.angle), Is.LessThanOrEqualTo(ToleranceDegrees), "オフで動かされた骨: " + Describe(off));
        }

        [Test]
        public void LateUpdate_LeavesHeadSpineAndEyesUntouched_AfterTargetIsClearedWhileMouseTrackingIsOff()
        {
            var on = TurnedFromIdentity(TrackToward(frame => null, WithTracking(true, TurnEverything), withEyes: true));
            Assert.That(on.Min(a => a.angle), Is.GreaterThan(0.5), "オンでも回らない骨があり、動かされないことを確かめられない: " + Describe(on));

            var cleared = TurnedFromIdentity(TrackToward(frame => frame < Frames / 2 ? FarLeft : (Vector3?)null, WithTracking(false, TurnEverything), withEyes: true));

            Assert.That(cleared.Max(a => a.angle), Is.LessThanOrEqualTo(ToleranceDegrees), "追う点を外したあとにオフで動かされた骨: " + Describe(cleared));
        }

        // ---- 止まって再開するとき（同じ骨格で設定と追う点を段階ごとに変える） ----

        // 頭と背骨の Slerp が 1 フレームで残りの半分だけ寄り、背骨の重みが 1 フレームで 0.25 ずつ動く値。
        // 1 フレーム目の向きが、前の driver と重みの値で変わるようにする
        private static float HalfPerFrame
        {
            get { return 0.5f / Time.deltaTime; }
        }

        private static float QuarterPerFrame
        {
            get { return 0.25f / Time.deltaTime; }
        }

        /// <summary>
        /// なめらかさを持つ設定で骨格を作り、Start まで呼ぶ。背骨は画面の左端で -10°、右端で +10° を目標にする。
        /// 何フレーム回すかは Advance で段階ごとに決める。
        /// </summary>
        private Rig StartSmoothRig(bool mouseTracking)
        {
            Assert.That(Time.deltaTime, Is.GreaterThan(0f), "Time.deltaTime が 0 では driver が初期値から動かず、追従の結果を確かめられない");

            var rig = BuildRig();
            Set(rig.Tracking, "enableMouseTracking", mouseTracking);
            Set(rig.Tracking, "spineMinRotation", -SpineTargetDegrees);
            Set(rig.Tracking, "spineMaxRotation", SpineTargetDegrees);
            Set(rig.Tracking, "headYawLimit", HeadTurnLimitDegrees);
            Set(rig.Tracking, "headPitchLimit", HeadTurnLimitDegrees);
            Set(rig.Tracking, "headSmoothness", HalfPerFrame);
            Set(rig.Tracking, "spineSmoothness", HalfPerFrame);
            Set(rig.Tracking, "spineFadeSpeed", QuarterPerFrame);
            Set(rig.Tracking, "headBlend", HeadBlend);
            Set(rig.Tracking, "spineBlend", SpineBlend);

            Write(rig, PoseNamed("identity", 0));
            Call(rig.Tracking, "Start");
            return rig;
        }

        /// <summary>
        /// マウス追従の設定を mouseTracking にし、追う先を target（null ならカーソル）にして frames フレーム回す。
        /// 各フレームの LateUpdate の前に、Animator 役として骨を単位回転に書き戻す。戻り値は最後のフレームの姿勢。
        /// </summary>
        private static Pose Advance(Rig rig, bool mouseTracking, Vector3? target, int frames)
        {
            Set(rig.Tracking, "enableMouseTracking", mouseTracking);
            var identity = PoseNamed("identity", 0);
            for (var frame = 0; frame < frames; frame++)
            {
                Write(rig, identity);
                SetTarget(target);
                Call(rig.Tracking, "LateUpdate");
            }

            return Read(rig);
        }

        /// <summary>頭・背骨・胸・上胸のうち、2 つの姿勢の差がいちばん大きい骨の角度。</summary>
        private static (double worst, string report) Apart(Pose a, Pose b)
        {
            var spine = AngleDegrees(a.Spine, b.Spine);
            var chest = AngleDegrees(a.Chest, b.Chest);
            var upperChest = AngleDegrees(a.UpperChest, b.UpperChest);
            var head = AngleDegrees(a.Head, b.Head);
            var worst = Math.Max(Math.Max(spine, chest), Math.Max(upperChest, head));
            return (worst, Describe("Spine", spine) + ", " + Describe("Chest", chest) + ", " + Describe("UpperChest", upperChest) + ", " + Describe("Head", head));
        }

        /// <summary>新しい骨格を設定 mouseTracking で作り、追う先 target で 1 フレームだけ回した姿勢。</summary>
        private Pose FirstFrame(bool mouseTracking, Vector3? target)
        {
            return Advance(StartSmoothRig(mouseTracking), mouseTracking, target, 1);
        }

        private static void AssertSame(Pose actual, Pose expected, string because)
        {
            var (worst, report) = Apart(actual, expected);
            Assert.That(worst, Is.LessThanOrEqualTo(ToleranceDegrees), because + ": " + report);
        }

        private static void AssertTurnedFarFromIdentity(Pose pose, string because)
        {
            var head = AngleDegrees(Quaternion.identity, pose.Head);
            var spine = AngleDegrees(Quaternion.identity, pose.Spine);
            Assert.That(head, Is.GreaterThan(10.0), because + ": 頭が単位回転から十分離れておらず、持ち越しを見分けられない（" + head.ToString("F4") + "°）");
            Assert.That(spine, Is.GreaterThan(1.0), because + ": 背骨が単位回転から十分離れておらず、持ち越しを見分けられない（" + spine.ToString("F4") + "°）");
        }

        [Test]
        public void LateUpdate_DoesNotCarryOverPreviousTurn_OnFirstFrameOfTargetAfterMouseTrackingIsTurnedOff()
        {
            var rig = StartSmoothRig(true);
            var before = Advance(rig, true, FarLeft, Frames);
            AssertTurnedFarFromIdentity(before, "オンで左の遠い点を追わせたあと");
            Advance(rig, false, null, 2);

            var resumed = Advance(rig, false, FarRight, 1);

            AssertSame(resumed, FirstFrame(false, FarRight), "オフのまま右の遠い点で再開した 1 フレーム目と、新しい骨格の 1 フレーム目との差");
        }

        [Test]
        public void LateUpdate_ApproachesTargetSmoothlyAndReachesIt_AfterResumingWhileMouseTrackingIsOff()
        {
            var settled = Advance(StartSmoothRig(true), true, FarRight, Frames);

            var rig = StartSmoothRig(true);
            Advance(rig, true, FarLeft, Frames);
            Advance(rig, false, null, 2);

            // 再開のあと、フレームごとに点の向きとの差が縮み（毎フレーム初期の値に戻していれば縮まない）、最後には寄りきる
            var previous = double.MaxValue;
            for (var frame = 0; frame < Frames; frame++)
            {
                var (worst, report) = Apart(Advance(rig, false, FarRight, 1), settled);
                Assert.That(worst, Is.LessThanOrEqualTo(previous + ToleranceDegrees), "frame " + frame + " で点の向きから遠ざかった: " + report);
                if (frame == 3)
                {
                    Assert.That(worst, Is.LessThan(Apart(FirstFrame(false, FarRight), settled).worst), "4 フレーム目でも 1 フレーム目より寄っていない: " + report);
                }

                previous = worst;
            }

            AssertSame(Read(rig), settled, "十分なフレームのあと、オンで右の遠い点を追わせた向きとの差");
        }

        [Test]
        public void LateUpdate_DoesNotCarryOverPreviousTurn_WhenTargetIsSetAgainWhileMouseTrackingIsOff()
        {
            var rig = StartSmoothRig(false);
            var before = Advance(rig, false, FarLeft, Frames);
            AssertTurnedFarFromIdentity(before, "オフで左の遠い点を追わせたあと");
            Advance(rig, false, null, 2);

            var resumed = Advance(rig, false, FarRight, 1);

            AssertSame(resumed, FirstFrame(false, FarRight), "オフのまま点を外して右の遠い点を設定した 1 フレーム目と、新しい骨格の 1 フレーム目との差");
        }

        [Test]
        public void LateUpdate_CarriesOverPreviousTurn_WhenTargetIsSetOrClearedWhileMouseTrackingIsOn()
        {
            // オンでカーソルを追わせたあとに点を設定する
            var rig = StartSmoothRig(true);
            var cursor = Advance(rig, true, null, Frames);
            AssertTurnedFarFromIdentity(cursor, "オンでカーソルを追わせたあと");
            var point = FarthestFrom(cursor);
            var set = Advance(rig, true, point, 1);
            var (setApart, setReport) = Apart(set, FirstFrame(true, point));
            Assert.That(setApart, Is.GreaterThan(1.0), "点を設定した 1 フレーム目が、新しい骨格の 1 フレーム目と同じ（driver の続きから寄っていない）: " + setReport);

            // オンで点を追わせたあとに点を外す
            var other = StartSmoothRig(true);
            var held = Advance(other, true, point, Frames);
            AssertTurnedFarFromIdentity(held, "オンで点を追わせたあと");
            var cleared = Advance(other, true, null, 1);
            var (clearedApart, clearedReport) = Apart(cleared, FirstFrame(true, null));
            Assert.That(clearedApart, Is.GreaterThan(1.0), "点を外した 1 フレーム目が、新しい骨格の 1 フレーム目と同じ（driver の続きから寄っていない）: " + clearedReport);
        }

        [Test]
        public void LateUpdate_KeepsPreviousTurn_WhenMouseTrackingIsTurnedOffAndOnAgainWithoutTarget()
        {
            var rig = StartSmoothRig(true);
            var cursor = Advance(rig, true, null, Frames);
            AssertTurnedFarFromIdentity(cursor, "オンでカーソルを追わせたあと");
            Advance(rig, false, null, 2);

            var resumed = Advance(rig, true, null, 1);

            // driver と背骨の重みを戻さないので、止まる前の向きのまま続く。戻していれば、新しい骨格の 1 フレーム目と同じになる
            AssertSame(resumed, cursor, "オン→オフ→オンで再開した 1 フレーム目と、止まる前の向きとの差");
            var (fresh, report) = Apart(FirstFrame(true, null), cursor);
            Assert.That(fresh, Is.GreaterThan(1.0), "新しい骨格の 1 フレーム目が止まる前の向きと同じで、戻していないことを見分けられない: " + report);
        }

        [Test]
        public void LateUpdate_ContinuesWithoutJump_WhenMouseTrackingIsTurnedOnWhileFollowingTargetWithTrackingOff()
        {
            // 同じ履歴の 2 つの骨格: 4 フレーム目だけ、片方は設定をオンにし、もう片方はオフのまま
            var switched = StartSmoothRig(false);
            Advance(switched, false, FarRight, 3);
            var turnedOn = Advance(switched, true, FarRight, 1);

            var kept = StartSmoothRig(false);
            Advance(kept, false, FarRight, 3);
            var stayedOff = Advance(kept, false, FarRight, 1);

            var (fresh, report) = Apart(stayedOff, FirstFrame(false, FarRight));
            Assert.That(fresh, Is.GreaterThan(1.0), "4 フレーム目が新しい骨格の 1 フレーム目と同じで、続きであることを見分けられない: " + report);
            AssertSame(turnedOn, stayedOff, "設定をオンにした 1 フレーム目と、オフのまま続けた 1 フレーム目との差");
        }

        /// <summary>止まる前の向きから見て、左右の遠い点のうち頭の向きがより違う側。</summary>
        private Vector3 FarthestFrom(Pose pose)
        {
            var left = AngleDegrees(Advance(StartSmoothRig(true), true, FarLeft, Frames).Head, pose.Head);
            var right = AngleDegrees(Advance(StartSmoothRig(true), true, FarRight, Frames).Head, pose.Head);
            return left >= right ? FarLeft : FarRight;
        }
    }
}
