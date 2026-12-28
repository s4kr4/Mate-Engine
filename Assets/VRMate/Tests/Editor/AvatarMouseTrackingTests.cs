using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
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
    /// 頭から見た目の向きを固定する入口（静的な FixedGaze。Vector2? で、x が左右・y が上下の度）も、各テストの前後で外す。
    /// VRM 1.0 の目の経路は、UniVRM の保持場所（Vrm10Instance.m_runtime と Vrm10Runtime.LookAt）に、
    /// 目の原点（LookAtOriginTransform）だけを持つ Vrm10RuntimeLookAt を入れて動かし、SetYawPitchManually で渡された角度（LookAtInput）を読む。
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

            // VRM 1.0 の目の経路で組んだときだけ入る
            public UniVRM10.Vrm10RuntimeLookAt LookAt;
            public Transform EyeOrigin;
        }

        // 偽の Vrm10Runtime を入れた Vrm10Instance（偽物は Dispose できないので、壊す前に外す）
        private readonly List<UniVRM10.Vrm10Instance> vrm10Instances = new List<UniVRM10.Vrm10Instance>();

        [SetUp]
        public void SetUp()
        {
            ClearTargetIfPresent();
            ClearGazeIfPresent();
        }

        [TearDown]
        public void TearDown()
        {
            ClearTargetIfPresent();
            ClearGazeIfPresent();

            foreach (var instance in vrm10Instances)
            {
                if (instance != null)
                {
                    typeof(UniVRM10.Vrm10Instance).GetField("m_runtime", Members)?.SetValue(instance, null);
                }
            }

            vrm10Instances.Clear();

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

        /// <summary>
        /// 考え中のモーション think_1_chin の頭（aruka の idle_motion.py の clip_think）を首と頭の積にしたもの。
        /// 手の側（本人の右）へ約 6° 傾け、右へ約 5°・上へ約 5° 向ける。骨組みの軸では、AngleAxis(-θ, forward) が頭の上を本人の右へ倒し、
        /// AngleAxis(θ, up) が顔を右へ、AngleAxis(-θ, right) が顔を上へ向ける。
        /// </summary>
        private static readonly Quaternion ThinkChinHead =
            Quaternion.AngleAxis(-2.4f, Vector3.forward) * Quaternion.AngleAxis(2f, Vector3.up) * Quaternion.AngleAxis(-2f, Vector3.right)
            * Quaternion.AngleAxis(-3.6f, Vector3.forward) * Quaternion.AngleAxis(3f, Vector3.up) * Quaternion.AngleAxis(-3f, Vector3.right);

        /// <summary>
        /// 名前の付いた姿勢。"animating" はフレームごとに別の姿勢を返し、最後のフレーム（Frames - 1）は "measured" になる。
        /// "thinkChin"・"tiltedFar"・"tiltedFarOther" は、頭が体と違う向きに傾いた姿勢。
        /// </summary>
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
                case "thinkChin":
                    return Uniform(Quaternion.identity, Quaternion.identity, Quaternion.identity, ThinkChinHead);
                case "tiltedFar":
                    // 背骨を少し曲げ、頭を本人の右へ 20° 傾けて、右へ 15°・上へ 10° 向ける
                    return Uniform(
                        Quaternion.Euler(4f, -10f, 5f),
                        Quaternion.Euler(-3f, 6f, 2f),
                        Quaternion.identity,
                        Quaternion.AngleAxis(-20f, Vector3.forward) * Quaternion.AngleAxis(15f, Vector3.up) * Quaternion.AngleAxis(-10f, Vector3.right));
                case "tiltedFarOther":
                    // 頭を本人の左へ 20° 傾けて、左へ 30°・下へ 10° 向ける
                    return Uniform(
                        Quaternion.identity,
                        Quaternion.identity,
                        Quaternion.identity,
                        Quaternion.AngleAxis(20f, Vector3.forward) * Quaternion.AngleAxis(-30f, Vector3.up) * Quaternion.AngleAxis(10f, Vector3.right));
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

        // ---- 目の向きを頭に対して固定するとき（FixedGaze） ----

        // 考え中に LookTarget が書く向き（本人の右へ 25°、上へ 85°）
        private static readonly Vector2 ThinkingGaze = new Vector2(25f, 85f);

        // 頭の骨から見た目の中心（Eyes の 2 つの目の中点）。VRM 1.0 の目の原点（LookAtOriginTransform）をここに置く
        private static readonly Vector3 EyeCenterInHead = new Vector3(0f, 0.06f, 0.08f);

        private const double DirectionToleranceDegrees = 0.05;

        // 1 フレームの変化が、寄る前と寄りきった後の差のこの割合を超えたら、跳ねたとみなす。
        // なめらかさは 1 フレームで残りの半分（背骨の重みは 0.25）だけ寄る値にするので、跳ねなければ 0.5 以下に収まる
        private const double JumpFraction = 0.6;

        // すぐ寄る設定（Immediate）で、寄りきったあとの様子を見るまでのフレーム数
        private const int SettleFrames = 10;

        [Test]
        [Description("FixedGaze は、外から読み書きできる public static な Vector2? の入口で、外すと null に戻る")]
        public void FixedGaze_IsPublicStaticNullableVector2_ThatCanBeSetAndCleared()
        {
            var gaze = new Vector2(-12.5f, 33.25f);

            SetGaze(gaze);
            Assert.That(GetGaze(), Is.EqualTo((Vector2?)gaze), "設定した向き");

            SetGaze(null);
            Assert.That(GetGaze(), Is.Null, "外したあと");
        }

        [TestCase("measured", "farLeft", true)]
        [TestCase("animating", "cursor", true)]
        [TestCase("quarterTurn", "farRight", true)]
        [TestCase("measured", "farRight", false)]
        [Description("FixedGaze がある間、頭の追従の向きは単位回転へ寄り、頭はアニメーションの姿勢になる")]
        public void LateUpdate_EasesHeadDriverToIdentityAndLeavesAnimatedHead_WhileFixedGazeIsSet(string framePose, string target, bool mouseTracking)
        {
            var configure = WithTracking(mouseTracking, null);

            // FixedGaze が無ければ、同じ姿勢と追う先で頭は回る（追従が止まったことを見分ける前提）
            var free = StartGazeRig(Quaternion.identity, false, configure);
            var freeWritten = default(Pose);
            for (var frame = 0; frame < Frames; frame++)
            {
                freeWritten = PoseNamed(framePose, frame);
                FrameWithoutGaze(free, freeWritten, TargetNamed(target));
            }

            var turned = AngleDegrees(free.Head.localRotation, freeWritten.Head);
            Assert.That(turned, Is.GreaterThan(1.0), "ハーネス: FixedGaze が無くても頭が回らず、追従が止まったことを見分けられない: " + turned.ToString("F4") + "°");

            var rig = StartGazeRig(Quaternion.identity, false, configure);
            var written = default(Pose);
            for (var frame = 0; frame < Frames; frame++)
            {
                written = PoseNamed(framePose, frame);
                Frame(rig, written, TargetNamed(target), ThinkingGaze);
            }

            var driver = Get(rig.Tracking, "headDriver") as Transform;
            Assert.That(driver, Is.Not.Null, "AvatarMouseTracking の headDriver が無い");
            var driverAngle = AngleDegrees(Quaternion.identity, driver.localRotation);
            var head = AngleDegrees(rig.Head.localRotation, written.Head);
            Assert.That(driverAngle, Is.LessThanOrEqualTo(ToleranceDegrees), "頭の追従の向き（headDriver）の、単位回転からのずれ " + driverAngle.ToString("F4") + "°");
            Assert.That(head, Is.LessThanOrEqualTo(ToleranceDegrees),
                "頭の、Animator の姿勢からのずれ " + head.ToString("F4") + "°（FixedGaze が無いときに回った角度 " + turned.ToString("F4") + "°）");
        }

        [TestCase("measured", "farLeft", true)]
        [TestCase("animating", "farRight", true)]
        [TestCase("identity", "cursor", true)]
        [TestCase("measured", "farLeft", false)]
        [Description("FixedGaze がある間、背骨の追従の重みは 0 へ寄る")]
        public void LateUpdate_FadesSpineTrackingWeightToZero_WhileFixedGazeIsSet(string framePose, string target, bool mouseTracking)
        {
            var configure = WithTracking(mouseTracking, TurnEverything);

            // FixedGaze が無ければ、同じ姿勢と追う先で背骨は回る
            var free = StartGazeRig(Quaternion.identity, false, configure);
            var freeWritten = default(Pose);
            for (var frame = 0; frame < Frames; frame++)
            {
                freeWritten = PoseNamed(framePose, frame);
                FrameWithoutGaze(free, freeWritten, TargetNamed(target));
            }

            var turned = AngleDegrees(free.Spine.localRotation, freeWritten.Spine);
            Assert.That(turned, Is.GreaterThan(1.0), "ハーネス: FixedGaze が無くても背骨が回らず、重みが 0 へ寄ったことを見分けられない: " + turned.ToString("F4") + "°");

            var rig = StartGazeRig(Quaternion.identity, false, configure);
            var written = default(Pose);
            for (var frame = 0; frame < Frames; frame++)
            {
                written = PoseNamed(framePose, frame);
                Frame(rig, written, TargetNamed(target), ThinkingGaze);
            }

            var weight = Get(rig.Tracking, "spineTrackingWeight");
            Assert.That(weight, Is.InstanceOf<float>(), "AvatarMouseTracking の spineTrackingWeight が float でない");
            Assert.That((float)weight, Is.EqualTo(0f).Within(1e-6f), "背骨の追従の重み");

            var spine = AngleDegrees(rig.Spine.localRotation, written.Spine);
            var chest = AngleDegrees(rig.Chest.localRotation, written.Chest);
            var upperChest = AngleDegrees(rig.UpperChest.localRotation, written.UpperChest);
            Assert.That(Math.Max(spine, Math.Max(chest, upperChest)), Is.LessThanOrEqualTo(ToleranceDegrees),
                "Animator の姿勢からのずれ: " + Describe("Spine", spine) + ", " + Describe("Chest", chest) + ", " + Describe("UpperChest", upperChest)
                + "（FixedGaze が無いときに背骨が回った角度 " + turned.ToString("F4") + "°）");
        }

        // 頭の姿勢（framePose）とアバターの向き（avatarName）を変えても、目は頭から見て FixedGaze の向きを向く。
        // "identity" は頭が体と同じ向きの姿勢、"thinkChin" は考え中のモーションの頭、"tiltedFar"・"tiltedFarOther" はそれより大きな傾きと回転
        [TestCase(45f, 70f, "front", "identity", "cursor")]
        [TestCase(20f, -45f, "tilted", "identity", "farRight")]
        [TestCase(25f, 85f, "front", "thinkChin", "farLeft")]
        [TestCase(45f, 70f, "turned", "thinkChin", "farLeft")]
        [TestCase(25f, 85f, "tilted", "tiltedFar", "farRight")]
        [TestCase(-30f, -20f, "turned", "tiltedFar", "cursor")]
        [TestCase(0f, 0f, "tilted", "tiltedFarOther", "farLeft")]
        [TestCase(-30f, -20f, "front", "measured", "cursor")]
        [TestCase(20f, -45f, "turned", "animating", "farRight")]
        [Description("FixedGaze がある間、目は頭から見て FixedGaze の向きを向き、体や頭の向き・傾き、カーソルや TargetScreenPoint の点に左右されない（目の骨で動かすアバター）")]
        public void LateUpdate_TurnsEyeBonesToFixedGazeSeenFromHead_WhileFixedGazeIsSet(float x, float y, string avatarName, string framePose, string target)
        {
            var avatar = AvatarRotationNamed(avatarName);
            var gaze = new Vector2(x, y);
            var expected = GazeInHead(gaze);

            // FixedGaze が無ければ、目は追う先の方を向き、頭から見た固定の向きとは別の向きになる
            var free = StartGazeRig(avatar, false, null);
            for (var frame = 0; frame < Frames; frame++)
            {
                FrameWithoutGaze(free, PoseNamed(framePose, frame), TargetNamed(target));
            }

            var freeApart = Math.Min(DirectionDegrees(EyeSeenFromHead(free, free.LeftEye), expected), DirectionDegrees(EyeSeenFromHead(free, free.RightEye), expected));
            Assert.That(freeApart, Is.GreaterThan(1.0), "ハーネス: FixedGaze が無くても目が固定の向きを向いており、追う先を見ていないことを見分けられない: " + freeApart.ToString("F4") + "°");

            var rig = StartGazeRig(avatar, false, null);
            for (var frame = 0; frame < Frames; frame++)
            {
                Frame(rig, PoseNamed(framePose, frame), TargetNamed(target), gaze);
            }

            AssertLooksAtGaze(rig, gaze, "FixedGaze (" + x + ", " + y + ")、アバター " + avatarName + "、頭の姿勢 " + framePose + " の間（追う先 " + target
                + "、追う先を見たときの差 " + freeApart.ToString("F4") + "°）");
        }

        // 目の上限は本家の既定値（左右・上下とも 12°）にする
        [TestCase(25f, 85f, "front", "identity")]
        [TestCase(8f, -30f, "turned", "identity")]
        [TestCase(25f, 85f, "turned", "thinkChin")]
        [TestCase(8f, -30f, "front", "thinkChin")]
        [TestCase(25f, 85f, "tilted", "tiltedFar")]
        [TestCase(0f, 0f, "tilted", "tiltedFarOther")]
        [Description("目の骨で動かすアバターでは、FixedGaze の左右・上下の角度を、それぞれ本家の目の上限で切った向きを、頭から見て向く")]
        public void LateUpdate_TurnsEyeBonesToFixedGazeClampedByEyeLimits_WhileFixedGazeIsSet(float x, float y, string avatarName, string framePose)
        {
            const float limit = 12f;
            var avatar = AvatarRotationNamed(avatarName);
            var gaze = new Vector2(x, y);
            var clamped = new Vector2(Mathf.Clamp(x, -limit, limit), Mathf.Clamp(y, -limit, limit));

            Action<Component> limits = tracking =>
            {
                Set(tracking, "eyeYawLimit", limit);
                Set(tracking, "eyePitchLimit", limit);
            };

            // FixedGaze が無ければ、目は左の遠い点の方を向き、切った向きとは別の向きになる
            var free = StartGazeRig(avatar, false, limits);
            for (var frame = 0; frame < Frames; frame++)
            {
                FrameWithoutGaze(free, PoseNamed(framePose, frame), FarLeft);
            }

            var expected = GazeInHead(clamped);
            var freeApart = Math.Min(DirectionDegrees(EyeSeenFromHead(free, free.LeftEye), expected), DirectionDegrees(EyeSeenFromHead(free, free.RightEye), expected));
            Assert.That(freeApart, Is.GreaterThan(1.0), "ハーネス: FixedGaze が無くても目が切った向きを向いており、追う先を見ていないことを見分けられない: " + freeApart.ToString("F4") + "°");

            var rig = StartGazeRig(avatar, false, limits);
            for (var frame = 0; frame < Frames; frame++)
            {
                Frame(rig, PoseNamed(framePose, frame), FarLeft, gaze);
            }

            AssertLooksAtGaze(rig, clamped, "FixedGaze (" + x + ", " + y + ") を上限 " + limit + "° で切った向き、アバター " + avatarName + "、頭の姿勢 " + framePose);
        }

        // VRM 1.0 の経路には本家の目の上限を掛けない（モデルの range map に任せる）。上限は本家の既定値（12°）にして、切られていないことも確かめる
        [TestCase(45f, 70f, "front", "identity", "farRight")]
        [TestCase(20f, -45f, "tilted", "identity", "farLeft")]
        [TestCase(45f, 70f, "turned", "thinkChin", "cursor")]
        [TestCase(25f, 85f, "front", "thinkChin", "farLeft")]
        [TestCase(-30f, -20f, "tilted", "tiltedFar", "farLeft")]
        [TestCase(0f, 0f, "turned", "tiltedFarOther", "farRight")]
        [TestCase(25f, 85f, "front", "measured", "farLeft")]
        [TestCase(-150f, 100f, "front", "identity", "cursor")]
        [Description("FixedGaze がある間、VRM 1.0 の目には FixedGaze の左右・上下の角度がそのまま渡り、体や頭の向き・傾き、カーソルや TargetScreenPoint の点に左右されない")]
        public void LateUpdate_HandsFixedGazeAsIsToVrm10Eyes_WhileFixedGazeIsSet(float x, float y, string avatarName, string framePose, string target)
        {
            var avatar = AvatarRotationNamed(avatarName);
            var gaze = new Vector2(x, y);
            Action<Component> defaultEyeLimits = tracking =>
            {
                Set(tracking, "eyeYawLimit", 12f);
                Set(tracking, "eyePitchLimit", 12f);
            };

            // FixedGaze が無ければ、目は追う先の方を向き、固定の角度とは別の角度になる
            var free = StartGazeRig(avatar, true, defaultEyeLimits);
            AssertVrm10EyesFollow(free);
            for (var frame = 0; frame < Frames; frame++)
            {
                FrameWithoutGaze(free, PoseNamed(framePose, frame), TargetNamed(target));
            }

            var freeInput = free.LookAt.LookAtInput.YawPitch;
            Assert.That(freeInput.HasValue, Is.True, "ハーネス: FixedGaze が無いときに、VRM 1.0 の目に角度が渡されていない");
            var freeEye = new Vector2(freeInput.Value.Yaw, freeInput.Value.Pitch);
            var freeApart = Distance(freeEye, gaze);
            Assert.That(freeApart, Is.GreaterThan(1.0),
                "ハーネス: FixedGaze が無くても VRM 1.0 の目が固定の角度を向いており、追う先を見ていないことを見分けられない: 目 ("
                + freeEye.x.ToString("F4") + ", " + freeEye.y.ToString("F4") + ")");

            var rig = StartGazeRig(avatar, true, defaultEyeLimits);
            AssertVrm10EyesFollow(rig);

            for (var frame = 0; frame < Frames; frame++)
            {
                Frame(rig, PoseNamed(framePose, frame), TargetNamed(target), gaze);
            }

            AssertLooksAtGaze(rig, gaze, "FixedGaze (" + x + ", " + y + ")、アバター " + avatarName + "、頭の姿勢 " + framePose + " の間（追う先 " + target
                + "、追う先を見たときの差 " + freeApart.ToString("F4") + "°）");
        }

        [TestCase("front", "cursor")]
        [TestCase("front", "farLeft")]
        [TestCase("turned", "farLeft")]
        [Description("考え中の向き (25, 85) で、頭が think_1_chin のように手の側（本人の右）へ傾いて右上を向いていても、VRM 1.0 の目に渡る左右の角度は本人の右（正）、上下の角度は上（正）になる")]
        public void LateUpdate_HandsYawToAvatarsRightAndPitchUpToVrm10Eyes_ForThinkingGazeWithThinkChinHead(string avatarName, string target)
        {
            var avatar = AvatarRotationNamed(avatarName);
            var rig = StartGazeRig(avatar, true, null);
            AssertVrm10EyesFollow(rig);

            for (var frame = 0; frame < Frames; frame++)
            {
                Frame(rig, PoseNamed("thinkChin", frame), TargetNamed(target), ThinkingGaze);
            }

            // 頭が、体から見て本人の右へ傾き、右上を向いていること（考え中のモーションの頭を再現できている前提）
            var headInBody = Quaternion.Inverse(avatar) * rig.Head.rotation;
            var headUp = headInBody * Vector3.up;
            var headFront = headInBody * Vector3.forward;
            Assert.That(headUp.x, Is.GreaterThan(0.05f), "ハーネス: 頭の上が本人の右へ傾いていない: " + headUp.ToString("F4"));
            Assert.That(headFront.x, Is.GreaterThan(0.05f), "ハーネス: 顔が本人の右を向いていない: " + headFront.ToString("F4"));
            Assert.That(headFront.y, Is.GreaterThan(0.05f), "ハーネス: 顔が上を向いていない: " + headFront.ToString("F4"));

            var input = rig.LookAt.LookAtInput.YawPitch;
            Assert.That(input.HasValue, Is.True, "VRM 1.0 の目に角度が渡されていない");
            Assert.That(input.Value.Yaw, Is.GreaterThan(0f), "VRM 1.0 の目に渡された左右の角度（正が本人の右）: " + input.Value.Yaw.ToString("F4"));
            Assert.That(input.Value.Pitch, Is.GreaterThan(0f), "VRM 1.0 の目に渡された上下の角度（正が上）: " + input.Value.Pitch.ToString("F4"));
        }

        [TestCase(false)]
        [TestCase(true)]
        [Description("FixedGaze は、マウス追従の設定がオフでも効く")]
        public void LateUpdate_UsesFixedGaze_WhenMouseTrackingIsOff(bool vrm10)
        {
            var avatar = AvatarRotationNamed("turned");
            if (vrm10)
            {
                AssertVrm10EyesFollow(StartGazeRig(avatar, true, WithTracking(false, null)));
            }

            var rig = StartGazeRig(avatar, vrm10, WithTracking(false, TurnEverything));
            var written = PoseNamed("measured", 0);
            for (var frame = 0; frame < SettleFrames; frame++)
            {
                Frame(rig, written, null, ThinkingGaze);
            }

            AssertLooksAtGaze(rig, ThinkingGaze, "マウス追従がオフで、追う点も無いとき");
            AssertSame(Read(rig), written, "マウス追従がオフで、追う点も無いときの、頭と背骨の Animator の姿勢からのずれ");
        }

        [TestCase(false)]
        [TestCase(true)]
        [Description("FixedGaze は、マウス追従の設定が途中で切り替わっても効き続ける")]
        public void LateUpdate_KeepsFixedGaze_WhileMouseTrackingIsSwitched(bool vrm10)
        {
            var avatar = AvatarRotationNamed("tilted");
            if (vrm10)
            {
                AssertVrm10EyesFollow(StartGazeRig(avatar, true, null));
            }

            var rig = StartGazeRig(avatar, vrm10, TurnEverything);
            var written = PoseNamed("identity", 0);
            for (var frame = 0; frame < Frames / 4; frame++)
            {
                // 3 フレームごとにオンとオフを入れ替える
                var on = frame / 3 % 2 == 0;
                Set(rig.Tracking, "enableMouseTracking", on);
                Frame(rig, written, null, ThinkingGaze);

                var because = "frame " + frame + "（マウス追従 " + (on ? "オン" : "オフ") + "）";
                AssertLooksAtGaze(rig, ThinkingGaze, because);
                AssertSame(Read(rig), written, because + " の、頭と背骨の Animator の姿勢からのずれ");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Description("目の追従が許可されていない状態では、FixedGaze があっても目は正面へ戻る")]
        public void LateUpdate_ReturnsEyesToFront_WhenEyeTrackingIsNotAllowedEvenWithFixedGaze(bool vrm10)
        {
            var avatar = AvatarRotationNamed("turned");
            if (vrm10)
            {
                AssertVrm10EyesFollow(StartGazeRig(avatar, true, null));
            }

            var rig = StartGazeRig(avatar, vrm10, null);
            var written = PoseNamed("identity", 0);
            for (var frame = 0; frame < SettleFrames; frame++)
            {
                Frame(rig, written, FarLeft, ThinkingGaze);
            }

            // 許可されている間は固定の向きを向いている（正面へ戻ったことを見分ける前提）
            AssertLooksAtGaze(rig, ThinkingGaze, "目の追従が許可されている間");

            SetAllowed(rig, "allowEye", false);
            for (var frame = 0; frame < SettleFrames; frame++)
            {
                Frame(rig, written, FarLeft, ThinkingGaze);
            }

            Assert.That((bool)Call(rig.Tracking, "IsAllowed", "Eye"), Is.False, "ハーネス: 目の追従の許可を外せていない");
            if (vrm10)
            {
                var eye = VrmEye(rig);
                Assert.That(Math.Max(Math.Abs(eye.x), Math.Abs(eye.y)), Is.LessThanOrEqualTo(DirectionToleranceDegrees),
                    "許可を外したあと、VRM 1.0 の目に渡された角度 (" + eye.x.ToString("F4") + ", " + eye.y.ToString("F4") + ")");
            }
            else
            {
                var left = AngleDegrees(Quaternion.identity, rig.LeftEye.localRotation);
                var right = AngleDegrees(Quaternion.identity, rig.RightEye.localRotation);
                Assert.That(Math.Max(left, right), Is.LessThanOrEqualTo(ToleranceDegrees),
                    "許可を外したあとの、目の骨の Animator の姿勢（正面）からのずれ: 左目 " + left.ToString("F4") + "°, 右目 " + right.ToString("F4") + "°");
            }
        }

        [TestCase("cursorOn")]
        [TestCase("farLeftOn")]
        [TestCase("farRightOff")]
        [Description("FixedGaze を設定すると、頭・背骨・目は本家のなめらかさで、追従を足さない姿勢と固定の向きへ寄り、1 フレームで跳ねない")]
        public void LateUpdate_ApproachesFixedGazeSmoothly_WhenFixedGazeIsSet(string next)
        {
            var transition = RunGazeTransition(next, Frames, false);
            var settled = transition.Gazing.Last();
            var range = Differences(transition.Follow, settled, false);
            AssertRangeVisible(range, "追う先を追う様子と FixedGaze へ寄りきった様子の間");

            AssertNoJump(transition.Follow, transition.Gazing, range, false, "FixedGaze を設定したあと");

            AssertSame(settled.Body, PoseNamed("identity", 0), "寄りきったあとの、頭と背骨の Animator の姿勢からのずれ");
            var expected = GazeInHead(ThinkingGaze);
            var left = DirectionDegrees(settled.LeftEye * Vector3.forward, expected);
            var right = DirectionDegrees(settled.RightEye * Vector3.forward, expected);
            Assert.That(Math.Max(left, right), Is.LessThanOrEqualTo(DirectionToleranceDegrees),
                "寄りきったあとの目の、FixedGaze の向きとの差: 左目 " + left.ToString("F4") + "°, 右目 " + right.ToString("F4") + "°");
        }

        [TestCase("cursorOn", 1)]
        [TestCase("cursorOn", 3)]
        [TestCase("cursorOn", Frames)]
        [TestCase("farLeftOn", 1)]
        [TestCase("farLeftOn", 3)]
        [TestCase("farLeftOn", Frames)]
        [TestCase("farRightOff", 1)]
        [TestCase("farRightOff", 3)]
        [TestCase("farRightOff", Frames)]
        [Description("FixedGaze が外れると、頭・背骨・目は、外れたあとの追う先へなめらかに戻り、1 フレームで跳ねない")]
        public void LateUpdate_ReturnsSmoothlyToNextTarget_WhenFixedGazeIsCleared(string next, int duration)
        {
            var settledGaze = RunGazeTransition(next, Frames, false).Gazing.Last();
            var transition = RunGazeTransition(next, duration, false);
            var range = Differences(transition.Follow, settledGaze, false);
            AssertRangeVisible(range, "追う先を追う様子と FixedGaze へ寄りきった様子の間");

            AssertNoJump(transition.Gazing.Last(), transition.Cleared, range, false, "FixedGaze を " + duration + " フレームで外したあと");

            var final = Differences(transition.Cleared.Last(), transition.Follow, false);
            Assert.That(final.Max(a => a.angle), Is.LessThanOrEqualTo(ToleranceDegrees),
                "外して " + Frames + " フレーム後の、追う先を追い続けた様子とのずれ: " + Describe(final));
        }

        [TestCase("cursorOn", 1)]
        [TestCase("cursorOn", Frames)]
        [TestCase("farLeftOn", 3)]
        [TestCase("farRightOff", Frames)]
        [TestCase("stopOff", 1)]
        [TestCase("stopOff", Frames)]
        [Description("FixedGaze が外れると、VRM 1.0 の目は、外れたあとの追う先（追う先が無ければ正面）へなめらかに戻り、1 フレームで跳ねない")]
        public void LateUpdate_ReturnsVrm10EyesSmoothlyToNextTarget_WhenFixedGazeIsCleared(string next, int duration)
        {
            AssertVrm10EyesFollow(StartGazeRig(Quaternion.identity, true, null));

            var settledGaze = RunGazeTransition(next, Frames, true).Gazing.Last().Vrm;
            var transition = RunGazeTransition(next, duration, true);
            var range = Distance(transition.Follow.Vrm, settledGaze);
            Assert.That(range, Is.GreaterThan(1.0), "ハーネス: 追う先を追う目と FixedGaze へ寄りきった目の角度の差が小さく、跳ねたかを見分けられない: " + range.ToString("F4") + "°");

            var previous = transition.Gazing.Last().Vrm;
            for (var i = 0; i < transition.Cleared.Count; i++)
            {
                var current = transition.Cleared[i].Vrm;
                var change = Distance(previous, current);
                Assert.That(change, Is.LessThanOrEqualTo(JumpFraction * range + ToleranceDegrees),
                    "FixedGaze を " + duration + " フレームで外したあとの frame " + i + " で、VRM 1.0 の目の角度が " + change.ToString("F4")
                    + "° 変わった（寄る前と寄りきった後の差 " + range.ToString("F4") + "°）");
                previous = current;
            }

            var final = Distance(transition.Cleared.Last().Vrm, transition.Follow.Vrm);
            Assert.That(final, Is.LessThanOrEqualTo(ToleranceDegrees),
                "外して " + Frames + " フレーム後の、VRM 1.0 の目の、追う先を追い続けた角度とのずれ " + final.ToString("F4") + "°");
        }

        [TestCase(false, 1)]
        [TestCase(false, Frames)]
        [TestCase(true, 1)]
        [TestCase(true, Frames)]
        [Description("マウス追従がオフで追う点も無いとき、FixedGaze を設定して外す間、頭と背骨は止める前の追従の向きを持ち込まず、Animator の姿勢のまま跳ねない")]
        public void LateUpdate_KeepsHeadAndSpineAnimatedWithoutJump_WhileFixedGazeIsSetAndClearedWithNothingToFollow(bool vrm10, int duration)
        {
            if (vrm10)
            {
                AssertVrm10EyesFollow(StartGazeRig(Quaternion.identity, true, null));
            }

            var rig = StartGazeRig(Quaternion.identity, vrm10, tracking =>
            {
                TurnEverything(tracking);
                Set(tracking, "headSmoothness", HalfPerFrame);
                Set(tracking, "spineSmoothness", HalfPerFrame);
                Set(tracking, "spineFadeSpeed", QuarterPerFrame);
                Set(tracking, "eyeSmoothness", HalfPerFrame);
            });
            var animated = PoseNamed("measured", 0);

            // マウス追従がオンの間に左の遠い点を追わせてから、オフにして止める。止めている間も、追従の向き（driver）は残る
            for (var frame = 0; frame < Frames; frame++)
            {
                FrameWithoutGaze(rig, animated, FarLeft);
            }

            var followed = Read(rig);
            var headTurned = AngleDegrees(followed.Head, animated.Head);
            var spineTurned = AngleDegrees(followed.Spine, animated.Spine);
            Assert.That(headTurned, Is.GreaterThan(10.0), "ハーネス: 止める前に頭が追従で回っておらず、追従の向きの持ち込みを見分けられない: " + headTurned.ToString("F4") + "°");
            Assert.That(spineTurned, Is.GreaterThan(1.0), "ハーネス: 止める前に背骨が追従で回っておらず、追従の向きの持ち込みを見分けられない: " + spineTurned.ToString("F4") + "°");

            Set(rig.Tracking, "enableMouseTracking", false);
            for (var frame = 0; frame < SettleFrames; frame++)
            {
                FrameWithoutGaze(rig, animated, null);
            }

            AssertSame(Read(rig), animated, "ハーネス: マウス追従をオフにして止めたあとの、頭と背骨の Animator の姿勢からのずれ");

            var frames = new List<(string phase, Look look)>();
            for (var frame = 0; frame < duration; frame++)
            {
                Frame(rig, animated, null, ThinkingGaze);
                frames.Add(("FixedGaze を設定した frame " + frame, Observe(rig)));
            }

            var eyesTurned = vrm10 ? Distance(VrmEye(rig), Vector2.zero) : AngleDegrees(Quaternion.identity, rig.LeftEye.localRotation);
            Assert.That(eyesTurned, Is.GreaterThan(1.0), "ハーネス: FixedGaze の間に目が動いておらず、FixedGaze が効いたことを見分けられない: " + eyesTurned.ToString("F4") + "°");

            for (var frame = 0; frame < Frames; frame++)
            {
                Frame(rig, animated, null, null);
                frames.Add(("FixedGaze を " + duration + " フレームで外したあとの frame " + frame, Observe(rig)));
            }

            foreach (var (phase, look) in frames)
            {
                var (worst, report) = Apart(look.Body, animated);
                Assert.That(worst, Is.LessThanOrEqualTo(ToleranceDegrees),
                    phase + " の、頭と背骨の Animator の姿勢からのずれ（止める前に追従で回っていた角度: 頭 " + headTurned.ToString("F4") + "°、背骨 " + spineTurned.ToString("F4") + "°）: " + report);
            }
        }

        [TestCase(float.NaN, 0f, "front", false)]
        [TestCase(0f, float.PositiveInfinity, "front", false)]
        [TestCase(float.NegativeInfinity, float.NaN, "front", false)]
        [TestCase(180f, -180f, "front", false)]
        [TestCase(0f, 90f, "tilted", false)]
        [TestCase(45f, -90f, "tilted", false)]
        [TestCase(float.NaN, 0f, "front", true)]
        [TestCase(0f, float.PositiveInfinity, "front", true)]
        [TestCase(float.NegativeInfinity, float.NaN, "front", true)]
        [TestCase(180f, -180f, "front", true)]
        [TestCase(0f, 90f, "tilted", true)]
        [TestCase(45f, -90f, "tilted", true)]
        [Description("FixedGaze に NaN・無限大・±180°・真上と真下（上下 ±90°）が入っても、骨と目に NaN を渡さず、頭と背骨は追従を足さない姿勢へ寄り、外したあとはこれまでどおり追う")]
        public void LateUpdate_HandsNoNaNToBonesOrEyes_WhenFixedGazeIsNotFiniteOrAtItsEnds(float x, float y, string avatarName, bool vrm10)
        {
            var avatar = AvatarRotationNamed(avatarName);
            if (vrm10)
            {
                AssertVrm10EyesFollow(StartGazeRig(avatar, true, null));
            }

            var written = PoseNamed("identity", 0);
            var reference = StartGazeRig(avatar, vrm10, TurnEverything);
            for (var frame = 0; frame < SettleFrames; frame++)
            {
                FrameWithoutGaze(reference, written, FarLeft);
            }

            var rig = StartGazeRig(avatar, vrm10, TurnEverything);
            var gaze = new Vector2(x, y);
            for (var frame = 0; frame < SettleFrames; frame++)
            {
                Frame(rig, written, FarLeft, gaze);
                AssertFinite(rig, "FixedGaze (" + x + ", " + y + ")、アバター " + avatarName + " の frame " + frame);
            }

            AssertSame(Read(rig), written, "FixedGaze (" + x + ", " + y + ") の間の、頭と背骨の Animator の姿勢からのずれ");

            for (var frame = 0; frame < SettleFrames; frame++)
            {
                Frame(rig, written, FarLeft, null);
                AssertFinite(rig, "FixedGaze (" + x + ", " + y + ") を外したあとの frame " + frame);
            }

            var final = Differences(Observe(rig), Observe(reference), vrm10);
            Assert.That(final.Max(a => a.angle), Is.LessThanOrEqualTo(ToleranceDegrees),
                "FixedGaze (" + x + ", " + y + ") を外したあとの、左の遠い点を追い続けた様子とのずれ: " + Describe(final));
        }

        // ---- FixedGaze のハーネス ----

        private static PropertyInfo GazeProperty
        {
            get { return TrackingType == null ? null : TrackingType.GetProperty("FixedGaze", StaticMembers); }
        }

        private static FieldInfo GazeField
        {
            get { return TrackingType == null ? null : TrackingType.GetField("FixedGaze", StaticMembers); }
        }

        /// <summary>FixedGaze はプロパティでもフィールドでもよい。型は Vector2?（null なら固定しない）。</summary>
        private static void SetGaze(Vector2? gaze)
        {
            Assert.That(TrackingType, Is.Not.Null, "Assembly-CSharp に AvatarMouseTracking が無い");
            var property = GazeProperty;
            var field = GazeField;
            Assert.That(property != null || field != null, Is.True, "AvatarMouseTracking に public static な FixedGaze が無い");
            var type = property != null ? property.PropertyType : field.FieldType;
            Assert.That(type, Is.EqualTo(typeof(Vector2?)), "FixedGaze の型が Vector2? でない");
            if (property != null)
            {
                Assert.That(property.GetSetMethod(), Is.Not.Null, "FixedGaze を外から書けない");
                property.SetValue(null, gaze);
            }
            else
            {
                Assert.That(field.IsInitOnly, Is.False, "FixedGaze が readonly");
                field.SetValue(null, gaze);
            }
        }

        private static Vector2? GetGaze()
        {
            var property = GazeProperty;
            var field = GazeField;
            Assert.That(property != null || field != null, Is.True, "AvatarMouseTracking に public static な FixedGaze が無い");
            if (property != null)
            {
                Assert.That(property.GetGetMethod(), Is.Not.Null, "FixedGaze を外から読めない");
                return (Vector2?)property.GetValue(null);
            }

            return (Vector2?)field.GetValue(null);
        }

        private static void ClearGazeIfPresent()
        {
            var property = GazeProperty;
            if (property != null && property.CanWrite && property.PropertyType == typeof(Vector2?))
            {
                property.SetValue(null, null);
            }

            var field = GazeField;
            if (field != null && !field.IsInitOnly && field.FieldType == typeof(Vector2?))
            {
                field.SetValue(null, null);
            }
        }

        private static object Get(Component c, string field)
        {
            var f = c.GetType().GetField(field, Members);
            Assert.That(f, Is.Not.Null, "AvatarMouseTracking に " + field + " が無い");
            return f.GetValue(c);
        }

        private static void SetAllowed(Rig rig, string field, bool value)
        {
            var permissions = (IList)TrackingType.GetField("trackingPermissions", Members).GetValue(rig.Tracking);
            Assert.That(permissions.Count, Is.EqualTo(1), "ハーネス: 許可の一覧が BuildRig の作った 1 つでない");
            SetPermission(permissions[0], field, value);
        }

        private static Vector3? TargetNamed(string name)
        {
            switch (name)
            {
                case "cursor":
                    return null;
                case "farLeft":
                    return FarLeft;
                case "farRight":
                    return FarRight;
                default:
                    throw new ArgumentException("知らない追う先: " + name);
            }
        }

        /// <summary>アバター（AvatarMouseTracking の GameObject）のワールドの向き。</summary>
        private static Quaternion AvatarRotationNamed(string name)
        {
            switch (name)
            {
                case "front":
                    return Quaternion.identity;
                case "turned":
                    return Quaternion.Euler(0f, 35f, 0f);
                case "tilted":
                    return Quaternion.Euler(12f, -40f, 6f);
                default:
                    throw new ArgumentException("知らないアバターの向き: " + name);
            }
        }

        /// <summary>
        /// FixedGaze の後に外したときの追う先とマウス追従の設定。cursor はカーソル、stop は追う点も無くマウス追従もオフ（止まる）。
        /// </summary>
        private static (Vector3? target, bool mouseTracking) NextNamed(string name)
        {
            switch (name)
            {
                case "cursorOn":
                    return (null, true);
                case "farLeftOn":
                    return (FarLeft, true);
                case "farRightOff":
                    return (FarRight, false);
                case "stopOff":
                    return (null, false);
                default:
                    throw new ArgumentException("知らない追う先: " + name);
            }
        }

        /// <summary>FixedGaze の目の向きを、目の骨の親（頭）から見た向き: Euler(-y, x, 0) を掛けた前。</summary>
        private static Vector3 GazeInHead(Vector2 gaze)
        {
            return Quaternion.Euler(-gaze.y, gaze.x, 0f) * Vector3.forward;
        }

        /// <summary>目の骨の向き（骨の初期の回転は単位回転なので、骨の前が目の向き）。</summary>
        private static Vector3 Forward(Transform eye)
        {
            return eye.rotation * Vector3.forward;
        }

        /// <summary>目の骨の向きを、目の骨の親（頭）から見た向き。</summary>
        private static Vector3 EyeSeenFromHead(Rig rig, Transform eye)
        {
            Assert.That(eye.parent, Is.SameAs(rig.Head), "ハーネス: 目の骨の親が頭でない");
            return rig.Head.InverseTransformDirection(Forward(eye));
        }

        /// <summary>2 つの向きの間の角度（度）。小さな角度も丸めないよう double で計算する。</summary>
        private static double DirectionDegrees(Vector3 a, Vector3 b)
        {
            double ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z;
            var cx = ay * bz - az * by;
            var cy = az * bx - ax * bz;
            var cz = ax * by - ay * bx;
            var cross = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            var dot = ax * bx + ay * by + az * bz;
            return Math.Atan2(cross, dot) * 180.0 / Math.PI;
        }

        private static double Distance(Vector2 a, Vector2 b)
        {
            double dx = (double)a.x - b.x, dy = (double)a.y - b.y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        private static bool IsFinite(Quaternion q)
        {
            return IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w);
        }

        private static FieldInfo BackingField(Type type, string property, Type fieldType)
        {
            var f = type.GetField("<" + property + ">k__BackingField", Members);
            Assert.That(f, Is.Not.Null, "ハーネス: " + type.Name + " に " + property + " の backing field が無い（UniVRM の保持場所が変わった）");
            Assert.That(f.FieldType, Is.EqualTo(fieldType), "ハーネス: " + type.Name + "." + property + " の backing field の型");
            return f;
        }

        /// <summary>
        /// rig の Animator の GameObject に Vrm10Instance を付け、目の原点 origin だけを持つ Vrm10RuntimeLookAt を UniVRM の保持場所に入れる。
        /// EditMode で Vrm10Instance が有効と見なされない環境では VRM 1.0 の経路が動かないので、SKIP にする。
        /// </summary>
        private UniVRM10.Vrm10RuntimeLookAt InstallVrm10(Rig rig, Transform origin)
        {
            var instance = rig.Tracking.gameObject.AddComponent<UniVRM10.Vrm10Instance>();
            Assert.That(instance, Is.Not.Null, "ハーネス: Vrm10Instance を付けられない");
            vrm10Instances.Add(instance);

            var runtimeField = typeof(UniVRM10.Vrm10Instance).GetField("m_runtime", Members);
            Assert.That(runtimeField, Is.Not.Null, "ハーネス: Vrm10Instance に m_runtime が無い（UniVRM の保持場所が変わった）");
            Assert.That(runtimeField.FieldType, Is.EqualTo(typeof(UniVRM10.Vrm10Runtime)), "ハーネス: Vrm10Instance.m_runtime の型");

            var lookAt = (UniVRM10.Vrm10RuntimeLookAt)FormatterServices.GetUninitializedObject(typeof(UniVRM10.Vrm10RuntimeLookAt));
            BackingField(typeof(UniVRM10.Vrm10RuntimeLookAt), "LookAtOriginTransform", typeof(Transform)).SetValue(lookAt, origin);
            var runtime = (UniVRM10.Vrm10Runtime)FormatterServices.GetUninitializedObject(typeof(UniVRM10.Vrm10Runtime));
            BackingField(typeof(UniVRM10.Vrm10Runtime), "LookAt", typeof(UniVRM10.Vrm10RuntimeLookAt)).SetValue(runtime, lookAt);
            runtimeField.SetValue(instance, runtime);

            Assert.That(instance.Runtime, Is.SameAs(runtime), "ハーネス: Vrm10Instance.Runtime が m_runtime に入れた Vrm10Runtime を返さない");
            Assert.That(instance.Runtime.LookAt, Is.SameAs(lookAt), "ハーネス: Vrm10Runtime.LookAt が入れた Vrm10RuntimeLookAt を返さない");
            Assert.That(lookAt.LookAtOriginTransform, Is.SameAs(origin), "ハーネス: LookAtOriginTransform が入れた原点を返さない");
            Assert.That(lookAt.LookAtInput.YawPitch.HasValue, Is.False, "ハーネス: 始めから目に角度が入っている");
            if (!instance.isActiveAndEnabled)
            {
                Assert.Ignore("EditMode で Vrm10Instance.isActiveAndEnabled が false になり、VRM 1.0 の目の経路が動かない（前提を満たせない）");
            }

            return lookAt;
        }

        /// <summary>
        /// 頭・背骨・目がすぐ（1 フレームで）寄る設定で、目の骨のある骨格を作り、アバターの向きを avatar にして Start まで呼ぶ。
        /// 目の左右・上下の上限は 90°（FixedGaze の向きが上限で切られないようにする）。configure は Start の前に設定を上書きする。
        /// vrm10 なら、頭の子の目の中心に、頭と同じ向きの目の原点（頭が体と同じ向きのとき、アバターと同じ向き）を置き、VRM 1.0 の目の経路で組む。
        /// </summary>
        private Rig StartGazeRig(Quaternion avatar, bool vrm10, Action<Component> configure)
        {
            Assert.That(Time.deltaTime, Is.GreaterThan(0f), "Time.deltaTime が 0 では driver が初期値から動かず、追従の結果を確かめられない");

            var rig = BuildRig(withEyes: true);
            rig.Tracking.transform.rotation = avatar;
            Set(rig.Tracking, "enableMouseTracking", true);
            Set(rig.Tracking, "spineMinRotation", 0f);
            Set(rig.Tracking, "spineMaxRotation", 0f);
            Set(rig.Tracking, "headYawLimit", HeadTurnLimitDegrees);
            Set(rig.Tracking, "headPitchLimit", HeadTurnLimitDegrees);
            Set(rig.Tracking, "headSmoothness", Immediate);
            Set(rig.Tracking, "spineSmoothness", Immediate);
            Set(rig.Tracking, "spineFadeSpeed", Immediate);
            Set(rig.Tracking, "eyeSmoothness", Immediate);
            Set(rig.Tracking, "eyeYawLimit", 90f);
            Set(rig.Tracking, "eyePitchLimit", 90f);
            Set(rig.Tracking, "headBlend", HeadBlend);
            Set(rig.Tracking, "spineBlend", SpineBlend);
            Set(rig.Tracking, "eyeBlend", 1f);
            configure?.Invoke(rig.Tracking);

            if (vrm10)
            {
                var origin = new GameObject("VrmLookAtOrigin").transform;
                origin.SetParent(rig.Head, false);
                origin.localPosition = EyeCenterInHead;
                origin.localRotation = Quaternion.identity;
                Assert.That(AngleDegrees(origin.rotation, avatar), Is.LessThanOrEqualTo(ToleranceDegrees), "ハーネス: 目の原点がアバターと同じ向きでない");
                rig.EyeOrigin = origin;
                rig.LookAt = InstallVrm10(rig, origin);
            }

            WriteAnimated(rig, PoseNamed("identity", 0));
            Call(rig.Tracking, "Start");
            return rig;
        }

        /// <summary>Animator 役として姿勢を書き、目の骨を単位回転（正面）に書き戻す。</summary>
        private static void WriteAnimated(Rig rig, Pose pose)
        {
            Write(rig, pose);
            rig.LeftEye.localRotation = Quaternion.identity;
            rig.RightEye.localRotation = Quaternion.identity;
        }

        /// <summary>Animator 役の姿勢を書き、追う先 target と FixedGaze の gaze を設定して LateUpdate を 1 回呼ぶ。</summary>
        private static void Frame(Rig rig, Pose pose, Vector3? target, Vector2? gaze)
        {
            WriteAnimated(rig, pose);
            SetTarget(target);
            SetGaze(gaze);
            Call(rig.Tracking, "LateUpdate");
        }

        /// <summary>FixedGaze に触れずに 1 フレーム回す（SetUp で外してある）。ハーネスの前提は FixedGaze が無くても確かめられるようにする。</summary>
        private static void FrameWithoutGaze(Rig rig, Pose pose, Vector3? target)
        {
            WriteAnimated(rig, pose);
            SetTarget(target);
            Call(rig.Tracking, "LateUpdate");
        }

        /// <summary>VRM 1.0 の目に最後に渡された角度（x が yaw、y が pitch）。一度も渡されていなければ正面（0, 0）。</summary>
        private static Vector2 VrmEye(Rig rig)
        {
            var input = rig.LookAt.LookAtInput.YawPitch;
            return input.HasValue ? new Vector2(input.Value.Yaw, input.Value.Pitch) : Vector2.zero;
        }

        /// <summary>ハーネス: FixedGaze に触れずに右の遠い点を追わせ、VRM 1.0 の目に角度が渡ること（偽の経路が今の追従で動くこと）を確かめる。</summary>
        private static void AssertVrm10EyesFollow(Rig rig)
        {
            for (var frame = 0; frame < 2; frame++)
            {
                FrameWithoutGaze(rig, PoseNamed("identity", 0), FarRight);
            }

            var input = rig.LookAt.LookAtInput.YawPitch;
            Assert.That(input.HasValue, Is.True, "ハーネス: 右の遠い点を追わせても、VRM 1.0 の目に角度が渡らない");
            Assert.That(Math.Abs(input.Value.Yaw), Is.GreaterThan(1f), "ハーネス: 右の遠い点を追わせても、VRM 1.0 の目が左右に動かない: yaw " + input.Value.Yaw.ToString("F4"));
        }

        /// <summary>
        /// 目が、頭から見て gaze の向きを向いていること。VRM 1.0 の経路は、目に渡された角度（look-at の原点、つまり頭から見た角度）が
        /// gaze の左右・上下の角度と等しいことを、目の骨の経路は、目の骨の親（頭）から見た骨の向きが Euler(-y, x, 0) の前と等しいことを比べる。
        /// </summary>
        private static void AssertLooksAtGaze(Rig rig, Vector2 gaze, string because)
        {
            if (rig.LookAt != null)
            {
                var input = rig.LookAt.LookAtInput.YawPitch;
                Assert.That(input.HasValue, Is.True, because + ": VRM 1.0 の目に角度が渡されていない");
                var yaw = Math.Abs((double)input.Value.Yaw - gaze.x);
                var pitch = Math.Abs((double)input.Value.Pitch - gaze.y);
                Assert.That(Math.Max(yaw, pitch), Is.LessThanOrEqualTo(DirectionToleranceDegrees),
                    because + ": VRM 1.0 の目に渡された角度 (" + input.Value.Yaw.ToString("F4") + ", " + input.Value.Pitch.ToString("F4")
                    + ")、期待 (" + gaze.x.ToString("F4") + ", " + gaze.y.ToString("F4") + ")");
                return;
            }

            var direction = GazeInHead(gaze);
            var left = DirectionDegrees(EyeSeenFromHead(rig, rig.LeftEye), direction);
            var right = DirectionDegrees(EyeSeenFromHead(rig, rig.RightEye), direction);
            Assert.That(Math.Max(left, right), Is.LessThanOrEqualTo(DirectionToleranceDegrees),
                because + ": 頭から見た目の向きの、FixedGaze の向きとの差: 左目 " + left.ToString("F4") + "°, 右目 " + right.ToString("F4") + "°");
        }

        private static void AssertFinite(Rig rig, string because)
        {
            var bones = new[]
            {
                ("Spine", rig.Spine), ("Chest", rig.Chest), ("UpperChest", rig.UpperChest), ("Head", rig.Head), ("LeftEye", rig.LeftEye), ("RightEye", rig.RightEye),
            };
            foreach (var (name, bone) in bones)
            {
                Assert.That(IsFinite(bone.localRotation), Is.True, because + ": " + name + " の回転が有限でない " + bone.localRotation.ToString("R"));
            }

            if (rig.LookAt != null)
            {
                var input = rig.LookAt.LookAtInput.YawPitch;
                if (input.HasValue)
                {
                    Assert.That(IsFinite(input.Value.Yaw) && IsFinite(input.Value.Pitch), Is.True,
                        because + ": VRM 1.0 の目に渡された角度が有限でない (" + input.Value.Yaw.ToString("R") + ", " + input.Value.Pitch.ToString("R") + ")");
                }
            }
        }

        /// <summary>1 フレームの様子。目の骨はローカルの回転、VRM 1.0 の目は渡された角度（一度も渡されていなければ正面）。</summary>
        private struct Look
        {
            public Pose Body;
            public Quaternion LeftEye;
            public Quaternion RightEye;
            public Vector2 Vrm;
        }

        private static Look Observe(Rig rig)
        {
            return new Look
            {
                Body = Read(rig),
                LeftEye = rig.LeftEye.localRotation,
                RightEye = rig.RightEye.localRotation,
                Vrm = rig.LookAt != null ? VrmEye(rig) : Vector2.zero,
            };
        }

        /// <summary>部位ごとの 2 つの様子の差（度）。目は、vrm10 なら VRM 1.0 の目の角度の差、そうでなければ目の骨の回転の差。</summary>
        private static (string name, double angle)[] Differences(Look a, Look b, bool vrm10)
        {
            var parts = new List<(string name, double angle)>
            {
                ("Spine", AngleDegrees(a.Body.Spine, b.Body.Spine)),
                ("Chest", AngleDegrees(a.Body.Chest, b.Body.Chest)),
                ("UpperChest", AngleDegrees(a.Body.UpperChest, b.Body.UpperChest)),
                ("Head", AngleDegrees(a.Body.Head, b.Body.Head)),
            };
            if (vrm10)
            {
                parts.Add(("VrmEye", Distance(a.Vrm, b.Vrm)));
            }
            else
            {
                parts.Add(("LeftEye", AngleDegrees(a.LeftEye, b.LeftEye)));
                parts.Add(("RightEye", AngleDegrees(a.RightEye, b.RightEye)));
            }

            return parts.ToArray();
        }

        /// <summary>寄る前と寄りきった後の差が、部位ごとに、跳ねたかを見分けられるだけあること（頭は 10° 超、ほかは 1° 超）。</summary>
        private static void AssertRangeVisible((string name, double angle)[] range, string because)
        {
            foreach (var (name, angle) in range)
            {
                var least = name == "Head" ? 10.0 : 1.0;
                Assert.That(angle, Is.GreaterThan(least), "ハーネス: " + because + "の " + name + " の差が小さく、跳ねたかを見分けられない: " + Describe(range));
            }
        }

        /// <summary>from から frames を順にたどり、どのフレームでも、部位ごとの変化が range（寄る前と寄りきった後の差）の JumpFraction 倍以下であること。</summary>
        private static void AssertNoJump(Look from, List<Look> frames, (string name, double angle)[] range, bool vrm10, string because)
        {
            Assert.That(frames, Is.Not.Empty, "ハーネス: " + because + "のフレームが 1 つも無い");
            var previous = from;
            for (var i = 0; i < frames.Count; i++)
            {
                var change = Differences(previous, frames[i], vrm10);
                for (var p = 0; p < change.Length; p++)
                {
                    Assert.That(change[p].angle, Is.LessThanOrEqualTo(JumpFraction * range[p].angle + ToleranceDegrees),
                        because + "の frame " + i + " で " + change[p].name + " が " + change[p].angle.ToString("F4") + "° 変わった（寄る前と寄りきった後の差 "
                        + range[p].angle.ToString("F4") + "°）。このフレームの変化: " + Describe(change));
                }

                previous = frames[i];
            }
        }

        private sealed class Transition
        {
            public Look Follow;
            public readonly List<Look> Gazing = new List<Look>();
            public readonly List<Look> Cleared = new List<Look>();
        }

        /// <summary>
        /// 頭と背骨と目が 1 フレームで残りの半分、背骨の重みが 0.25 ずつ寄る骨格で、next の追う先を Frames フレーム追わせ（Follow）、
        /// 追う先はそのままに FixedGaze を duration フレーム設定し（Gazing）、外して Frames フレーム回す（Cleared）。
        /// 骨は毎フレーム Animator 役として単位回転に書き戻す。背骨は画面の左端で -10°、右端で +10° を目標にする。
        /// </summary>
        private Transition RunGazeTransition(string next, int duration, bool vrm10)
        {
            var (target, mouseTracking) = NextNamed(next);
            var rig = StartGazeRig(Quaternion.identity, vrm10, tracking =>
            {
                Set(tracking, "enableMouseTracking", mouseTracking);
                Set(tracking, "spineMinRotation", -SpineTargetDegrees);
                Set(tracking, "spineMaxRotation", SpineTargetDegrees);
                Set(tracking, "headSmoothness", HalfPerFrame);
                Set(tracking, "spineSmoothness", HalfPerFrame);
                Set(tracking, "spineFadeSpeed", QuarterPerFrame);
                Set(tracking, "eyeSmoothness", HalfPerFrame);
            });

            var identity = PoseNamed("identity", 0);
            var transition = new Transition();
            for (var frame = 0; frame < Frames; frame++)
            {
                FrameWithoutGaze(rig, identity, target);
            }

            transition.Follow = Observe(rig);
            for (var frame = 0; frame < duration; frame++)
            {
                Frame(rig, identity, target, ThinkingGaze);
                transition.Gazing.Add(Observe(rig));
            }

            for (var frame = 0; frame < Frames; frame++)
            {
                Frame(rig, identity, target, null);
                transition.Cleared.Add(Observe(rig));
            }

            return transition;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LateUpdate_BlendsLookWithCursorOrRestAndRespectsExplicitTarget(bool mouse)
        {
            var rig = StartGazeRig(Quaternion.identity, true, c => Set(c, "enableMouseTracking", mouse));
            var pose = PoseNamed("identity", 0);
            var submit = Type.GetType("VRMate.MotionGaze, Assembly-CSharp", true)
                .GetMethod("Submit", BindingFlags.NonPublic | BindingFlags.Static);
            void Show(string name, float time) => submit.Invoke(null, new object[]
                { rig.Tracking.GetComponent<Animator>(), name, time, 1f });

            Frame(rig, pose, null, null);
            var original = VrmEye(rig);
            Show("Idle/idle_6_look", .84f);
            Frame(rig, pose, null, null);
            Assert.That(Distance(VrmEye(rig), new Vector2(-68f, 9f)), Is.LessThan(.01));
            Frame(rig, pose, FarRight, null);
            var explicitEye = VrmEye(rig);
            Show("wave_a", .7f);
            Frame(rig, pose, FarRight, null);
            Assert.That(Distance(VrmEye(rig), explicitEye), Is.LessThan(.01));
            Frame(rig, pose, null, null);
            Assert.That(Distance(VrmEye(rig), original), Is.LessThan(.01));

            Show("Think/think_2_lean", 2f);
            Frame(rig, pose, null, ThinkingGaze);
            Assert.That(Distance(VrmEye(rig), new Vector2(41f, 71f)), Is.LessThan(.01));
        }
    }
}
