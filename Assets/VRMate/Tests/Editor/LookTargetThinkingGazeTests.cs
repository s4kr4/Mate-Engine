using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// 考え中の目の向きを、LookTarget（Assembly-CSharp）が本家の AvatarMouseTracking の静的な入口 FixedGaze に書くことを、実物を動かして確かめる。
    /// LookTarget は毎フレームの LateUpdate で、SpeechPlayer.Instance があって考え中で、VRM 1.0 のアバターがあるときだけ
    /// FixedGaze に考え中の向き（左右 25°・上下 85°）を書き、それ以外は null を書く。無効化・破棄では TargetScreenPoint と一緒に外す。
    /// 頭脳の look（TargetScreenPoint）の扱いは変えない。FixedGaze を受けた追従の振る舞いは AvatarMouseTrackingTests で確かめる。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取り、LateUpdate・OnDisable・OnDestroy・Set・OnThinking は反射で呼ぶ。
    /// SpeechPlayer.Instance（private set）は反射で設定し、考え中は公開の OnThinking で作る。
    /// アバターは、シーンの「Model」の下に humanoid の骨格を置き、LookTarget 自身のアバター探し（AvatarWatch・AvatarLocator）に見つけさせる。
    /// VRM 1.0 のアバターは Vrm10Instance を付けたもの、VRM 1.0 でないアバターは付けないもの。
    /// 前のフレームの値が残っても見分けられるよう、各フレームの前に FixedGaze と TargetScreenPoint へ、どの期待値とも違う値を入れておく。
    /// 静的な値（FixedGaze・TargetScreenPoint・SpeechPlayer.Instance・LookTarget.Instance）は、各テストの前に覚え、後で元に戻す。
    /// </summary>
    public class LookTargetThinkingGazeTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type LookTargetType = Type.GetType("VRMate.LookTarget, Assembly-CSharp");
        private static readonly Type SpeechPlayerType = Type.GetType("VRMate.SpeechPlayer, Assembly-CSharp");
        private static readonly Type TrackingType = Type.GetType("AvatarMouseTracking, Assembly-CSharp");
        private static readonly Type AvatarStateType = Type.GetType("VRMate.AvatarState, Assembly-CSharp");

        // 考え中の目の向き（本人の右へ 25°、上へ 85°）
        private static readonly Vector2 ThinkingGaze = new Vector2(25f, 85f);

        // 各フレームの前に入れておく値。考え中の向き・null・頭の点のどれとも違うので、書かなかったフレームを見分けられる
        private static readonly Vector2 StaleGaze = new Vector2(1f, 2f);
        private static readonly Vector3 StalePoint = new Vector3(3f, 4f, 0f);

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

        private readonly List<Object> created = new List<Object>();
        private readonly List<Camera> disabledCameras = new List<Camera>();

        private bool saved;
        private Vector2? savedGaze;
        private Vector3? savedTarget;
        private object savedSpeech;
        private object savedLookTarget;

        /// <summary>SpeechPlayer の状況。Absent は SpeechPlayer.Instance が null。</summary>
        public enum Speech
        {
            Absent,
            Thinking,
            NotThinking,
        }

        /// <summary>シーンのアバター。NotVrm10 は Vrm10Instance の無い humanoid（VRM 0.x など）。</summary>
        public enum AvatarKind
        {
            Vrm10,
            NotVrm10,
            None,
        }

        [SetUp]
        public void SetUp()
        {
            Assert.That(LookTargetType, Is.Not.Null, "Assembly-CSharp に VRMate.LookTarget が無い");
            Assert.That(SpeechPlayerType, Is.Not.Null, "Assembly-CSharp に VRMate.SpeechPlayer が無い");
            Assert.That(TrackingType, Is.Not.Null, "Assembly-CSharp に AvatarMouseTracking が無い");
            Assert.That(AvatarStateType, Is.Not.Null, "Assembly-CSharp に VRMate.AvatarState が無い");

            savedGaze = GetGaze();
            savedTarget = GetTarget();
            savedSpeech = SpeechInstance.GetValue(null);
            savedLookTarget = LookTargetInstance.GetValue(null);
            saved = true;

            SetSpeechInstance(null);
        }

        [TearDown]
        public void TearDown()
        {
            // GameObject を先に消し、Avatar はその後に消す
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

            foreach (var camera in disabledCameras)
            {
                if (camera != null)
                {
                    camera.enabled = true;
                }
            }

            disabledCameras.Clear();

            if (saved)
            {
                GazeField.SetValue(null, savedGaze);
                TargetField.SetValue(null, savedTarget);
                SpeechInstance.GetSetMethod(true).Invoke(null, new[] { savedSpeech });
                LookTargetInstance.GetSetMethod(true).Invoke(null, new[] { savedLookTarget });
                saved = false;
            }
        }

        // ---- 考え中の向きを書く（LateUpdate） ----

        private static IEnumerable<TestCaseData> Situations()
        {
            foreach (var speech in new[] { Speech.Thinking, Speech.NotThinking, Speech.Absent })
            {
                foreach (var avatar in new[] { AvatarKind.Vrm10, AvatarKind.NotVrm10, AvatarKind.None })
                {
                    yield return new TestCaseData(speech, avatar)
                        .SetName("LateUpdate_WritesThinkingGazeOnlyWhileThinkingWithVrm10Avatar(" + Label(speech) + "・" + Label(avatar) + ")");
                }
            }
        }

        [TestCaseSource(nameof(Situations))]
        [Description("考え中で VRM 1.0 のアバターがあるときだけ FixedGaze に考え中の向き（左右 25 度・上下 85 度）を書き、それ以外では null を書く")]
        public void LateUpdate_WritesThinkingGazeOnlyWhileThinkingWithVrm10Avatar(Speech speech, AvatarKind avatar)
        {
            var head = PlaceAvatar(avatar);
            PlaceSpeechPlayer(speech);
            var lookTarget = NewLookTarget();

            var error = Frame(lookTarget);

            var situation = Label(speech) + "・" + Label(avatar);
            Assert.That(error, Is.Null, situation + " のフレームで LateUpdate が例外を出した: " + error);
            AssertHeadFound(lookTarget, avatar == AvatarKind.Vrm10 ? head : null, situation);
            if (speech == Speech.Thinking && avatar == AvatarKind.Vrm10)
            {
                Assert.That(GetGaze(), Is.EqualTo(ThinkingGaze), situation + " で FixedGaze が考え中の向きでない: " + Show(GetGaze()));
            }
            else
            {
                Assert.That(GetGaze(), Is.Null, situation + " で FixedGaze が null でない: " + Show(GetGaze()));
            }
        }

        private static IEnumerable<TestCaseData> AvatarsWithoutSpeechPlayer()
        {
            foreach (var avatar in new[] { AvatarKind.Vrm10, AvatarKind.NotVrm10, AvatarKind.None })
            {
                yield return new TestCaseData(avatar).SetName("LateUpdate_WritesNullWithoutThrowing_WhenSpeechPlayerIsAbsent(" + Label(avatar) + ")");
            }
        }

        [TestCaseSource(nameof(AvatarsWithoutSpeechPlayer))]
        [Description("SpeechPlayer が無いフレームでも、例外を出さずに FixedGaze へ null を書く")]
        public void LateUpdate_WritesNullWithoutThrowing_WhenSpeechPlayerIsAbsent(AvatarKind avatar)
        {
            var head = PlaceAvatar(avatar);
            var lookTarget = NewLookTarget();
            Assert.That(SpeechInstance.GetValue(null), Is.Null, "ハーネス: SpeechPlayer.Instance が null になっていない");

            var error = Frame(lookTarget);

            Assert.That(error, Is.Null, "SpeechPlayer が無いフレームで LateUpdate が例外を出した: " + error);
            AssertHeadFound(lookTarget, avatar == AvatarKind.Vrm10 ? head : null, "SpeechPlayer が無い・" + Label(avatar));
            Assert.That(GetGaze(), Is.Null, "SpeechPlayer が無いフレームで FixedGaze が null でない: " + Show(GetGaze()));
        }

        [Test]
        [Description("同じ LookTarget でも、FixedGaze は毎フレームそのときの考え中かどうか・SpeechPlayer・アバターから書き直し、前のフレームの値を残さない")]
        public void LateUpdate_RewritesFixedGazeEveryFrame()
        {
            var head = PlaceAvatar(AvatarKind.Vrm10);
            var speech = PlaceSpeechPlayer(Speech.Thinking);
            var lookTarget = NewLookTarget();

            var steps = new List<(string what, Action change, Vector2? expected)>
            {
                ("考え中", () => { }, ThinkingGaze),
                ("考え中が終わった", () => OnThinking(speech, false), null),
                ("また考え中になった", () => OnThinking(speech, true), ThinkingGaze),
                ("SpeechPlayer が無くなった", () => SetSpeechInstance(null), null),
                ("SpeechPlayer が戻った（考え中のまま）", () => SetSpeechInstance(speech), ThinkingGaze),
                ("アバターが破棄された（考え中のまま）", () => Object.DestroyImmediate(head.root.gameObject), null),
            };

            var frame = 0;
            foreach (var (what, change, expected) in steps)
            {
                frame++;
                change();
                var error = Frame(lookTarget);
                var label = "フレーム " + frame + "（" + what + "）";
                Assert.That(error, Is.Null, label + " で LateUpdate が例外を出した: " + error);
                if (frame == 1)
                {
                    AssertHeadFound(lookTarget, head, label);
                }

                if (expected.HasValue)
                {
                    Assert.That(GetGaze(), Is.EqualTo(expected.Value), label + " で FixedGaze が考え中の向きでない: " + Show(GetGaze()));
                }
                else
                {
                    Assert.That(GetGaze(), Is.Null, label + " で FixedGaze が null でない: " + Show(GetGaze()));
                }
            }
        }

        // ---- 頭脳の look と実行順（変えない） ----

        private static IEnumerable<TestCaseData> LooksWhileThinkingOrNot()
        {
            foreach (var target in new[] { LookTargetKind.Cursor, LookTargetKind.User })
            {
                foreach (var thinking in new[] { true, false })
                {
                    yield return new TestCaseData(target, thinking)
                        .SetName("LateUpdate_KeepsWritingLookToTargetScreenPoint(look が " + target + "・" + (thinking ? "考え中" : "考え中でない") + ")");
                }
            }
        }

        [TestCaseSource(nameof(LooksWhileThinkingOrNot))]
        [Description("考え中でもそうでなくても、TargetScreenPoint には頭脳の look どおりの値（Cursor なら null、User なら頭の画面上の点）を書く")]
        public void LateUpdate_KeepsWritingLookToTargetScreenPoint(LookTargetKind target, bool thinking)
        {
            var camera = PlaceMainCamera();
            var head = PlaceAvatar(AvatarKind.Vrm10);
            PlaceSpeechPlayer(thinking ? Speech.Thinking : Speech.NotThinking);
            var lookTarget = NewLookTarget();
            SetLook(lookTarget, target);

            var error = Frame(lookTarget);

            var situation = "look が " + target + "・" + (thinking ? "考え中" : "考え中でない");
            Assert.That(error, Is.Null, situation + " のフレームで LateUpdate が例外を出した: " + error);
            AssertHeadFound(lookTarget, head, situation);
            Assert.That(GetGaze(), Is.EqualTo(thinking ? ThinkingGaze : (Vector2?)null),
                "ハーネス: " + situation + " で FixedGaze が想定と違う: " + Show(GetGaze()));
            if (target == LookTargetKind.User)
            {
                var onScreen = camera.WorldToScreenPoint(head.position);
                Assert.That(onScreen.z, Is.GreaterThan(0f), "ハーネス: 頭がカメラの前にない");
                var expected = new Vector3(onScreen.x, onScreen.y, 0f);
                Assert.That(expected, Is.Not.EqualTo(StalePoint), "ハーネス: 頭の画面上の点が、前もって入れた値と同じ");
                Assert.That(GetTarget(), Is.EqualTo(expected), situation + " で TargetScreenPoint が頭の画面上の点でない: " + Show(GetTarget()));
            }
            else
            {
                Assert.That(GetTarget(), Is.Null, situation + " で TargetScreenPoint が null でない: " + Show(GetTarget()));
            }
        }

        [Test]
        [Description("LookTarget の LateUpdate は、同じフレームの AvatarMouseTracking の LateUpdate より先に走る")]
        public void LookTarget_RunsBeforeAvatarMouseTracking()
        {
            var lookTargetOrder = ExecutionOrder(LookTargetType);
            var trackingOrder = ExecutionOrder(TrackingType);
            Assert.That(lookTargetOrder, Is.LessThan(trackingOrder), "LookTarget の実行順 " + lookTargetOrder + " が、AvatarMouseTracking の " + trackingOrder + " より小さくない");
        }

        // ---- 無効化・破棄 ----

        [TestCase("OnDisable")]
        [TestCase("OnDestroy")]
        [Description("考え中に無効化・破棄されると、TargetScreenPoint と一緒に FixedGaze を外す（null を書く）")]
        public void DisableAndDestroy_ClearFixedGazeWithTargetScreenPoint(string name)
        {
            PlaceMainCamera();
            var head = PlaceAvatar(AvatarKind.Vrm10);
            PlaceSpeechPlayer(Speech.Thinking);
            var lookTarget = NewLookTarget();
            SetLook(lookTarget, LookTargetKind.User);
            var error = Frame(lookTarget);
            Assert.That(error, Is.Null, "ハーネス: 無効化・破棄の前のフレームで LateUpdate が例外を出した: " + error);
            AssertHeadFound(lookTarget, head, "無効化・破棄の前");
            Assert.That(GetGaze(), Is.EqualTo(ThinkingGaze), "ハーネス: 無効化・破棄の前に FixedGaze が考え中の向きになっていない: " + Show(GetGaze()));
            Assert.That(GetTarget().HasValue, Is.True, "ハーネス: 無効化・破棄の前に TargetScreenPoint に点が入っていない");
            Assert.That(GetTarget(), Is.Not.EqualTo(StalePoint), "ハーネス: 無効化・破棄の前の TargetScreenPoint が、前もって入れた値のまま");

            var method = LookTargetType.GetMethod(name, Members, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "LookTarget に " + name + " が無い");
            var thrown = Invoke(method, lookTarget);

            Assert.That(thrown, Is.Null, name + " が例外を出した: " + thrown);
            Assert.That(GetTarget(), Is.Null, name + " で TargetScreenPoint が null にならない: " + Show(GetTarget()));
            Assert.That(GetGaze(), Is.Null, name + " で FixedGaze が null にならない: " + Show(GetGaze()));
        }

        // ---- ハーネス ----

        private static FieldInfo GazeField
        {
            get
            {
                var field = TrackingType.GetField("FixedGaze", BindingFlags.Static | BindingFlags.Public);
                Assert.That(field, Is.Not.Null, "AvatarMouseTracking に public static な FixedGaze が無い");
                Assert.That(field.FieldType, Is.EqualTo(typeof(Vector2?)), "FixedGaze の型が Vector2? でない");
                return field;
            }
        }

        private static FieldInfo TargetField
        {
            get
            {
                var field = TrackingType.GetField("TargetScreenPoint", BindingFlags.Static | BindingFlags.Public);
                Assert.That(field, Is.Not.Null, "AvatarMouseTracking に public static な TargetScreenPoint が無い");
                Assert.That(field.FieldType, Is.EqualTo(typeof(Vector3?)), "TargetScreenPoint の型が Vector3? でない");
                return field;
            }
        }

        private static PropertyInfo SpeechInstance
        {
            get
            {
                var property = SpeechPlayerType.GetProperty("Instance", Statics);
                Assert.That(property, Is.Not.Null, "SpeechPlayer に static な Instance が無い");
                Assert.That(property.GetSetMethod(true), Is.Not.Null, "ハーネス: SpeechPlayer.Instance に set が無い");
                return property;
            }
        }

        private static PropertyInfo LookTargetInstance
        {
            get
            {
                var property = LookTargetType.GetProperty("Instance", Statics);
                Assert.That(property, Is.Not.Null, "LookTarget に static な Instance が無い");
                Assert.That(property.GetSetMethod(true), Is.Not.Null, "ハーネス: LookTarget.Instance に set が無い");
                return property;
            }
        }

        private static Vector2? GetGaze()
        {
            return (Vector2?)GazeField.GetValue(null);
        }

        private static Vector3? GetTarget()
        {
            return (Vector3?)TargetField.GetValue(null);
        }

        private static void SetSpeechInstance(Component speech)
        {
            SpeechInstance.GetSetMethod(true).Invoke(null, new object[] { speech });
            Assert.That(SpeechInstance.GetValue(null), Is.SameAs(speech), "ハーネス: SpeechPlayer.Instance を設定できない");
        }

        private static void OnThinking(Component speech, bool on)
        {
            var method = SpeechPlayerType.GetMethod("OnThinking", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool) }, null);
            Assert.That(method, Is.Not.Null, "SpeechPlayer に public な OnThinking(bool) が無い");
            method.Invoke(speech, new object[] { on });
            var isThinking = SpeechPlayerType.GetProperty("IsThinking", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(isThinking, Is.Not.Null, "SpeechPlayer に public な IsThinking が無い");
            Assert.That((bool)isThinking.GetValue(speech), Is.EqualTo(on), "ハーネス: OnThinking(" + on + ") の後の IsThinking");
        }

        private static void SetLook(Component lookTarget, LookTargetKind target)
        {
            var method = LookTargetType.GetMethod("Set", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(LookTargetKind) }, null);
            Assert.That(method, Is.Not.Null, "LookTarget に public な Set(LookTargetKind) が無い");
            method.Invoke(lookTarget, new object[] { target });
        }

        private static int ExecutionOrder(Type type)
        {
            var attribute = type.GetCustomAttribute<DefaultExecutionOrder>();
            return attribute == null ? 0 : attribute.order;
        }

        /// <summary>method を呼び、出た例外（反射の包みを外したもの）を返す。出なければ null。</summary>
        private static Exception Invoke(MethodInfo method, Component target)
        {
            try
            {
                method.Invoke(target, null);
                return null;
            }
            catch (TargetInvocationException e)
            {
                return e.InnerException ?? e;
            }
        }

        /// <summary>FixedGaze と TargetScreenPoint に前のフレームの値の代わりを入れてから、LookTarget の LateUpdate を 1 回呼ぶ。出た例外を返す。</summary>
        private static Exception Frame(Component lookTarget)
        {
            GazeField.SetValue(null, StaleGaze);
            TargetField.SetValue(null, StalePoint);
            Assert.That(GetGaze(), Is.EqualTo(StaleGaze), "ハーネス: FixedGaze に前もって値を入れられない");
            Assert.That(GetTarget(), Is.EqualTo(StalePoint), "ハーネス: TargetScreenPoint に前もって値を入れられない");

            var method = LookTargetType.GetMethod("LateUpdate", Members, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "LookTarget に LateUpdate が無い");
            return Invoke(method, lookTarget);
        }

        private Component NewLookTarget()
        {
            var host = new GameObject("LookTargetThinkingGaze");
            created.Add(host);
            var lookTarget = host.AddComponent(LookTargetType);
            Assert.That(lookTarget, Is.Not.Null, "ハーネス: LookTarget を付けられない");
            return lookTarget;
        }

        /// <summary>SpeechPlayer を作って SpeechPlayer.Instance にし、考え中かどうかを設定する。Absent なら作らず、Instance を null のままにする。</summary>
        private Component PlaceSpeechPlayer(Speech speech)
        {
            if (speech == Speech.Absent)
            {
                SetSpeechInstance(null);
                return null;
            }

            var host = new GameObject("SpeechPlayerForThinkingGaze");
            created.Add(host);
            var player = host.AddComponent(SpeechPlayerType);
            Assert.That(player, Is.Not.Null, "ハーネス: SpeechPlayer を付けられない");
            SetSpeechInstance(player);
            OnThinking(player, speech == Speech.Thinking);
            return player;
        }

        /// <summary>
        /// シーンの「Model」の下に humanoid の骨格を置き、頭を返す。Vrm10 なら Vrm10Instance を付ける。None なら何も置かず null を返す。
        /// EditMode で VRM 1.0 の humanoid と判定されない環境では、前提を満たせないので SKIP にする。
        /// </summary>
        private Transform PlaceAvatar(AvatarKind kind)
        {
            if (kind == AvatarKind.None)
            {
                Assert.That(GameObject.Find("Model"), Is.Null, "ハーネス: シーンに「Model」が残っている");
                return null;
            }

            var model = new GameObject("Model");
            created.Add(model);
            var root = new GameObject("ThinkingGazeAvatar");
            root.transform.SetParent(model.transform, false);
            var bones = new Dictionary<string, Transform>();
            var human = new List<HumanBone>();
            var skeleton = new List<SkeletonBone>
            {
                new SkeletonBone { name = root.name, position = Vector3.zero, rotation = Quaternion.identity, scale = Vector3.one },
            };
            foreach (var (bone, name, parent, local) in Skeleton)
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
            Assert.That(avatar.isValid && avatar.isHuman, Is.True, "ハーネス: Humanoid の Avatar を作れない");

            var animator = root.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.Rebind();
            var head = bones["Head"];
            Assert.That(animator.GetBoneTransform(HumanBodyBones.Head), Is.SameAs(head), "ハーネス: Animator の頭が骨格の Head でない");

            if (kind == AvatarKind.Vrm10)
            {
                Assert.That(root.AddComponent<UniVRM10.Vrm10Instance>(), Is.Not.Null, "ハーネス: Vrm10Instance を付けられない");
            }

            var isVrm10 = IsVrm10Humanoid(animator);
            if (kind == AvatarKind.Vrm10 && !isVrm10)
            {
                Assert.Ignore("EditMode で、Vrm10Instance を付けた humanoid が AvatarState.IsVrm10Humanoid で VRM 1.0 と判定されない（前提を満たせない）");
            }

            Assert.That(isVrm10, Is.EqualTo(kind == AvatarKind.Vrm10), "ハーネス: AvatarState.IsVrm10Humanoid の判定（" + Label(kind) + "）");
            return head;
        }

        private static bool IsVrm10Humanoid(Animator animator)
        {
            var method = AvatarStateType.GetMethod("IsVrm10Humanoid", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(Animator) }, null);
            Assert.That(method, Is.Not.Null, "ハーネス: AvatarState に IsVrm10Humanoid(Animator) が無い");
            return (bool)method.Invoke(null, new object[] { animator });
        }

        /// <summary>
        /// LateUpdate の後に、LookTarget が自分のアバター探しで見つけた頭（private の head）が、vrm10Head（VRM 1.0 のアバターを置いていなければ null）であることを確かめる。
        /// FixedGaze の期待値の前提（VRM 1.0 のアバターがあるかどうか）が、LookTarget の中でも成り立っていることの確認。
        /// </summary>
        private static void AssertHeadFound(Component lookTarget, Transform vrm10Head, string situation)
        {
            var field = LookTargetType.GetField("head", Members);
            Assert.That(field, Is.Not.Null, "ハーネス: LookTarget に head が無い");
            Assert.That(field.FieldType, Is.EqualTo(typeof(Transform)), "ハーネス: LookTarget.head の型が Transform でない");
            var found = (Transform)field.GetValue(lookTarget);
            if (vrm10Head != null)
            {
                Assert.That(found, Is.SameAs(vrm10Head), "ハーネス: " + situation + " で、LookTarget が置いた VRM 1.0 のアバターの頭を見つけていない");
            }
            else
            {
                Assert.That(found == null, Is.True, "ハーネス: " + situation + " で、LookTarget が頭を持っている（" + (found == null ? "null" : found.name) + "）");
            }
        }

        /// <summary>
        /// テスト用の MainCamera を、アバター（原点）の前 3 m からアバターの方を向けて置き、Camera.main にする。
        /// シーンに元からある MainCamera は、テストの間だけ止める（TearDown で戻す）。
        /// </summary>
        private Camera PlaceMainCamera()
        {
            foreach (var other in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (other.enabled && other.CompareTag("MainCamera"))
                {
                    other.enabled = false;
                    disabledCameras.Add(other);
                }
            }

            var cameraObject = new GameObject("ThinkingGazeCamera", typeof(Camera));
            created.Add(cameraObject);
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetPositionAndRotation(new Vector3(0f, 1.5f, 3f), Quaternion.Euler(0f, 180f, 0f));
            var camera = cameraObject.GetComponent<Camera>();
            Assert.That(Camera.main, Is.SameAs(camera), "ハーネス: Camera.main がテスト用のカメラでない");
            return camera;
        }

        private static string Label(Speech speech)
        {
            switch (speech)
            {
                case Speech.Thinking:
                    return "考え中";
                case Speech.NotThinking:
                    return "考え中でない";
                default:
                    return "SpeechPlayer が無い";
            }
        }

        private static string Label(AvatarKind avatar)
        {
            switch (avatar)
            {
                case AvatarKind.Vrm10:
                    return "VRM 1.0 のアバター";
                case AvatarKind.NotVrm10:
                    return "VRM 1.0 でないアバター";
                default:
                    return "アバターが無い";
            }
        }

        private static string Show(Vector2? value)
        {
            return value.HasValue ? "(" + value.Value.x.ToString("R") + ", " + value.Value.y.ToString("R") + ")" : "null";
        }

        private static string Show(Vector3? value)
        {
            return value.HasValue ? "(" + value.Value.x.ToString("R") + ", " + value.Value.y.ToString("R") + ", " + value.Value.z.ToString("R") + ")" : "null";
        }
    }
}
