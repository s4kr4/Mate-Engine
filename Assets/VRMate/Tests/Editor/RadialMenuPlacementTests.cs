using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// ラジアルメニュー（リング）を開いた位置に留める部品（RadialMenuPlacement、Assembly-CSharp）を確かめる。
    /// 本家の MenuActions は、リングが開いている間（radialMenuObject の localScale.x が 0.01 より大きい間）、キーが押されていないフレームごとに
    /// 画面上の位置を「頭の骨（targetBone）を mainCam で投影した点」へ 1 − followSmoothness の割合だけ寄せ、リングの RectTransform.position に書く。
    /// RadialMenuPlacement.PinWhereOpened() は、シーン内のすべての MenuActions（GameObject が非アクティブなもの・コンポーネントが無効なものを含む）の
    /// followSmoothness を 1 にし、見つけた MenuActions の数を返す。ほかのフィールドは変えない。MenuActions が 1 つも無いときは、
    /// "[VRMate] " で始まる警告を 1 回出して 0 を返す。VRMateBootstrap は起動時（CreateComponents）にこれを呼ぶ。
    /// 1 にした後は、開いている間に頭の骨が動いてもリングは開いた位置から動かない。
    /// asmdef から Assembly-CSharp は参照できないので、MenuActions・RadialMenuPlacement・Xamin.CircleSelector は名前で取り、フィールドとメソッドは反射で使う。
    /// リングの場面は、Mate Engine Main.unity と同じカメラ（(0, 0.27, -3.27)・正射影 size 1.1・1536×1024）と、Humanoid の骨格を持つアバターで作り、
    /// MenuActions の private のフィールド（radialMenu・radialRect・mainCam・currentAnimator・screenPosition）を反射で埋めて、private の HandleRadialMenu を反射で呼ぶ。
    /// VRMateBootstrap が呼んでいることは、ソースファイルを読んで、コメントと文字列リテラルの中身を除いて調べる。
    /// </summary>
    public class RadialMenuPlacementTests
    {
        // シーン（Mate Engine Main.unity）の MenuActions の followSmoothness
        private const float SceneFollowSmoothness = 0.975f;

        private const string BootstrapRelativePath = "VRMate/Runtime/VRMateBootstrap.cs";

        // テストからの差し替え用。ChatRadialButtonTests と同じ変数で、VRMateBootstrap.cs を書き換えずに別のソースファイルを指せる
        private const string BootstrapOverrideVariable = "VRMATE_TEST_BOOTSTRAP_SOURCE";

        // PinWhereOpened が変えないフィールド
        private static readonly string[] UntouchedFields =
        {
            "followBone", "targetBone", "radialBlockMovement", "radialDraggingBlocks", "radialMenuKey", "radialMenuObject", "menuEntries",
        };

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();
        private readonly List<SavedMenuActions> _saved = new List<SavedMenuActions>();
        private int _sceneCount;
        private int _undoGroup = -1;

        [SetUp]
        public void SetAsideSceneMenuActions()
        {
            // EditMode で開いているシーンには本家の MenuActions がある。PinWhereOpened はそれも書き換えるので、
            // テストの間は public のフィールドを写しておき、TearDown で元に戻す。数を数えるテストは、もとからある数を足して比べる
            foreach (var actions in SceneMenuActions())
            {
                _saved.Add(new SavedMenuActions(actions));
            }

            _sceneCount = _saved.Count;
        }

        [TearDown]
        public void RestoreSceneMenuActions()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            // カメラを壊した後で、カメラが描いていた RenderTexture を壊す
            foreach (var asset in _assets)
            {
                var texture = asset as RenderTexture;
                if (texture != null)
                {
                    texture.Release();
                }

                if (asset != null)
                {
                    Object.DestroyImmediate(asset);
                }
            }

            var restoreFailed = false;
            if (_undoGroup >= 0)
            {
                Undo.RevertAllDownToGroup(_undoGroup);
                _undoGroup = -1;
                restoreFailed = SceneMenuActions().Count != _sceneCount;
            }

            foreach (var saved in _saved)
            {
                saved.Restore();
            }

            _created.Clear();
            _assets.Clear();
            _saved.Clear();
            Assert.That(restoreFailed, Is.False, "ハーネス: 一時的に除いたシーンの MenuActions を元に戻せない（" + _sceneCount + " 個あった）");
        }

        // ---- すべての MenuActions の followSmoothness を 1 にする ----

        /// <summary>
        /// 呼ぶと、有効な MenuActions・GameObject が非アクティブな MenuActions・コンポーネントが無効な MenuActions・非アクティブな親の下の MenuActions、
        /// それにシーンにもとからある MenuActions のすべてで、followSmoothness が 1 になる（0.975・0.15・0.5・0 のどれからでも）。
        /// </summary>
        [Test]
        public void EveryMenuActions_GetsFollowSmoothnessOne()
        {
            // Arrange
            var active = NewMenuActions("MenuActions", SceneFollowSmoothness);
            var inactive = NewMenuActions("MenuActions (inactive)", 0.15f);
            inactive.gameObject.SetActive(false);
            var disabled = NewMenuActions("MenuActions (disabled)", 0.5f);
            ((Behaviour)disabled).enabled = false;
            var parent = NewObject("Menu (inactive)");
            parent.SetActive(false);
            var underInactiveParent = NewMenuActions("MenuActions (under inactive parent)", 0f, parent);
            Assert.That(inactive.gameObject.activeInHierarchy || underInactiveParent.gameObject.activeInHierarchy || ((Behaviour)disabled).enabled, Is.False,
                "ハーネス: 非アクティブ・無効の MenuActions を作れていない");
            Assert.That(underInactiveParent.gameObject.activeSelf, Is.True, "ハーネス: 親だけが非アクティブになっていない");

            // Act
            PinWhereOpened();

            // Assert
            var created = new[] { ("有効", active), ("GameObject が非アクティブ", inactive), ("コンポーネントが無効", disabled), ("非アクティブな親の下", underInactiveParent) };
            var wrong = created.Where(pair => Smoothness(pair.Item2) != 1f).Select(pair => pair.Item1 + ": " + Smoothness(pair.Item2).ToString("R"))
                .Concat(_saved.Where(saved => saved.Actions != null && Smoothness(saved.Actions) != 1f).Select(saved => "シーンの " + saved.Actions.name + ": " + Smoothness(saved.Actions).ToString("R")))
                .ToList();
            Assert.That(wrong, Is.Empty, "followSmoothness が 1 でない MenuActions:\n  " + string.Join("\n  ", wrong));
        }

        // ---- 戻り値 ----

        /// <summary>
        /// 戻り値は見つかった MenuActions の数で、シーンにもとからある数に、作った数（1 つ・3 つ。非アクティブ・無効のものを含む）を足したものになる。
        /// </summary>
        [TestCase(1)]
        [TestCase(3)]
        public void ReturnsNumberOfMenuActionsFound(int count)
        {
            // Arrange
            for (var i = 0; i < count; i++)
            {
                var actions = NewMenuActions("MenuActions " + (i + 1), SceneFollowSmoothness);
                if (i == 1)
                {
                    actions.gameObject.SetActive(false);
                }
                else if (i == 2)
                {
                    ((Behaviour)actions).enabled = false;
                }
            }

            Assert.That(SceneMenuActions().Count, Is.EqualTo(_sceneCount + count), "ハーネス: 作った MenuActions がシーンの MenuActions として数えられない");

            // Act
            var found = PinWhereOpened();

            // Assert
            Assert.That(found, Is.EqualTo(_sceneCount + count), "見つかった MenuActions の数（シーンにもとからある " + _sceneCount + " 個 ＋ 作った " + count + " 個）");
        }

        // ---- ほかのフィールドは変えない ----

        /// <summary>
        /// followBone・targetBone・radialBlockMovement・radialDraggingBlocks・radialMenuKey・radialMenuObject・menuEntries（リストそのもの・要素・要素の中身）は、
        /// 既定の値の MenuActions でも、どれも既定と違う値（followBone false・targetBone Neck・F5・radialMenuObject と menuEntries が空）の MenuActions でも、
        /// シーンにもとからある MenuActions でも変わらない。
        /// </summary>
        [Test]
        public void KeepsOtherSettings()
        {
            // Arrange
            var usual = NewMenuActions("MenuActions (usual)", SceneFollowSmoothness);
            SetField(usual, "followBone", true);
            SetField(usual, "targetBone", HumanBodyBones.Head);
            SetField(usual, "radialBlockMovement", true);
            SetField(usual, "radialDraggingBlocks", true);
            SetField(usual, "radialMenuKey", KeyCode.F1);
            SetField(usual, "radialMenuObject", NewObject("Radial Menu"));
            var entries = (IList)GetField(usual, "menuEntries");
            Assert.That(entries, Is.Not.Null, "ハーネス: MenuActions.menuEntries を読めない");
            entries.Add(NewMenuEntry(NewObject("Settings Menu"), true));
            entries.Add(NewMenuEntry(NewObject("Chat Menu"), false));

            var unusual = NewMenuActions("MenuActions (unusual)", 0.5f);
            SetField(unusual, "followBone", false);
            SetField(unusual, "targetBone", HumanBodyBones.Neck);
            SetField(unusual, "radialBlockMovement", false);
            SetField(unusual, "radialDraggingBlocks", false);
            SetField(unusual, "radialMenuKey", KeyCode.F5);
            SetField(unusual, "radialMenuObject", null);
            ((IList)GetField(unusual, "menuEntries")).Clear();

            var all = new[] { usual, unusual }.Concat(_saved.Select(saved => saved.Actions)).ToList();
            var before = all.Select(Snapshot).ToList();

            // Act
            PinWhereOpened();

            // Assert
            var wrong = new List<string>();
            for (var i = 0; i < all.Count; i++)
            {
                var after = Snapshot(all[i]);
                wrong.AddRange(UntouchedFields.Where(name => !Equals(before[i][name], after[name]))
                    .Select(name => all[i].name + " の " + name + ": " + before[i][name] + " → " + after[name]));
            }

            Assert.That(wrong, Is.Empty, "変わったフィールド:\n  " + string.Join("\n  ", wrong));
            Assert.That(Smoothness(usual), Is.EqualTo(1f), "ハーネス: 同じ場面の followSmoothness は 1 になる");
        }

        // ---- MenuActions が無いとき ----

        /// <summary>MenuActions が 1 つも無いとき、例外を出さず 0 を返し、"[VRMate] " で始まる警告を 1 回出す。</summary>
        [Test]
        public void NoMenuActions_WarnsOnceAndReturnsZero()
        {
            // Arrange
            RemoveSceneMenuActionsForThisTest();
            var warnings = new List<string>();
            Application.LogCallback collect = (message, stackTrace, type) =>
            {
                if (type == LogType.Warning && message.StartsWith("[VRMate] ", StringComparison.Ordinal))
                {
                    warnings.Add(message);
                }
            };
            var pin = PinMethod();
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[VRMate\] "));

            // Act
            var found = -1;
            Application.logMessageReceived += collect;
            try
            {
                Assert.DoesNotThrow(() => found = Invoke(pin));
            }
            finally
            {
                Application.logMessageReceived -= collect;
            }

            // Assert
            Assert.That(found, Is.EqualTo(0), "見つかった MenuActions の数");
            Assert.That(warnings.Count, Is.EqualTo(1), "[VRMate] で始まる警告の数:\n  " + string.Join("\n  ", warnings));
        }

        // ---- 冪等 ----

        /// <summary>
        /// 2 回呼んでも結果は同じ（2 回目も同じ数を返し、どの MenuActions のフィールドも 1 回目の後と同じで、
        /// 呼ぶ前から followSmoothness が 1 だったものも 1 のまま）。
        /// </summary>
        [Test]
        public void CallingTwice_GivesTheSameResult()
        {
            // Arrange
            var usual = NewMenuActions("MenuActions", SceneFollowSmoothness);
            var already = NewMenuActions("MenuActions (already 1)", 1f);
            var inactive = NewMenuActions("MenuActions (inactive)", 0.15f);
            inactive.gameObject.SetActive(false);
            var all = new[] { usual, already, inactive }.Concat(_saved.Select(saved => saved.Actions)).ToList();

            // Act
            var first = PinWhereOpened();
            var afterFirst = all.Select(Describe).ToList();
            var second = PinWhereOpened();
            var afterSecond = all.Select(Describe).ToList();

            // Assert
            Assert.That(first, Is.EqualTo(_sceneCount + 3), "1 回目に見つかった MenuActions の数");
            Assert.That(second, Is.EqualTo(first), "2 回目に見つかった MenuActions の数");
            Assert.That(afterSecond, Is.EqualTo(afterFirst), "2 回目の後のフィールド");
            Assert.That(new[] { usual, already, inactive }.Select(Smoothness), Is.EqualTo(new[] { 1f, 1f, 1f }), "followSmoothness");
        }

        // ---- 起動時に呼ぶ（VRMateBootstrap） ----

        /// <summary>起動時の VRMateBootstrap は、CreateComponents で RadialMenuPlacement.PinWhereOpened() を 1 回だけ呼ぶ。</summary>
        [Test]
        public void Bootstrap_CallsPinWhereOpenedOnceInCreateComponents()
        {
            var bootstrap = ClassBody(ReadCode(BootstrapOverrideVariable, BootstrapRelativePath, "VRMateBootstrap"), "VRMateBootstrap");
            var call = new Regex(@"(?<![\w@.])(?:global::)?(?:VRMate\.)?RadialMenuPlacement\.PinWhereOpened\(");

            var inCreate = call.Matches(Squash(FindVoidMethodBody(bootstrap, "CreateComponents"))).Count;
            var inClass = call.Matches(Squash(bootstrap.Text)).Count;

            Assert.That(inCreate, Is.EqualTo(1), "CreateComponents で RadialMenuPlacement.PinWhereOpened() を呼ぶ回数");
            Assert.That(inClass, Is.EqualTo(1), "VRMateBootstrap 全体で RadialMenuPlacement.PinWhereOpened() を呼ぶ回数");
        }

        // ---- 開いている間、頭が動いてもリングは動かない ----

        /// <summary>
        /// followSmoothness がシーンと同じ 0.975 のままなら、リングが開いている間に頭の骨を動かして MenuActions の更新を進めると、
        /// リングの RectTransform.position は開いた位置から動く（頭の骨を追う）。
        /// </summary>
        [Test]
        public void Unpinned_RingFollowsMovingHead()
        {
            // Arrange
            var ring = ArrangeRing(SceneFollowSmoothness);

            // Act
            var drift = ring.SwayHeadAndMeasureDrift();

            // Assert
            Assert.That(drift.Max, Is.GreaterThan(0.05f), "頭の骨を動かしても、リングが開いた位置 " + Show(ring.Opened) + " から動かない（最大のずれ " + drift.Max.ToString("R") + "）");
        }

        /// <summary>
        /// PinWhereOpened を呼んだ後は、リングが開いている間に頭の骨を右上・左下へ動かして MenuActions の更新を何フレーム進めても、
        /// リングの RectTransform.position は開いた位置のまま変わらない。
        /// </summary>
        [Test]
        public void Pinned_RingStaysWhereOpenedWhileHeadMoves()
        {
            // Arrange
            var ring = ArrangeRing(SceneFollowSmoothness);

            // Act
            PinWhereOpened();
            var drift = ring.SwayHeadAndMeasureDrift();

            // Assert
            Assert.That(drift.Moved, Is.Empty, "開いた位置 " + Show(ring.Opened) + " から、リングが動いた:\n  " + string.Join("\n  ", drift.Moved));
            Assert.That(Smoothness(ring.Actions), Is.EqualTo(1f), "ハーネス: リングの MenuActions の followSmoothness が 1 になっていない");
            Assert.That((bool)GetField(ring.Actions, "followBone"), Is.True, "ハーネス: リングの MenuActions の followBone が true でない");
        }

        // ---- ハーネス: リングの場面 ----

        // シーン（Mate Engine Main.unity）と同じカメラ
        private static readonly Vector3 CameraPosition = new Vector3(0f, 0.27f, -3.27f);
        private const float OrthographicSize = 1.1f;
        private const int ScreenWidth = 1536;
        private const int ScreenHeight = 1024;

        // リングを置く平面（カメラの前 0.27 m）
        private static readonly Vector3 RingPlanePosition = new Vector3(0f, 0.27f, -3f);

        // アバターの根元。頭の骨は y ≒ 0.26 で、画面の中央の近くに来る
        private static readonly Vector3 AvatarPosition = new Vector3(0.1f, -1.3f, 0f);

        // 頭の骨を動かす量（ワールド）。x の 0.3 m は約 140 画素
        private static readonly Vector3 HeadMove = new Vector3(0.3f, 0.05f, 0f);

        // 頭の骨を動かすたびに進めるフレーム数。0.975 では 30 フレームで残りの約 53% 寄る
        private const int FramesPerMove = 30;

        // 開いた位置から動いたとみなすずれ（ワールド）
        private const float PinnedTolerance = 1e-5f;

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

        /// <summary>開いた位置からのずれ。</summary>
        private sealed class Drift
        {
            public float Max { get; set; }

            public List<string> Moved { get; } = new List<string>();
        }

        /// <summary>リングが開いている場面。</summary>
        private sealed class RingScene
        {
            public Component Actions { get; set; }

            public RectTransform Ring { get; set; }

            public Transform Head { get; set; }

            public Vector3 Opened { get; set; }

            /// <summary>
            /// 頭の骨を HeadMove だけ動かして FramesPerMove フレーム、−2×HeadMove だけ動かして FramesPerMove フレーム、MenuActions の HandleRadialMenu を呼び、
            /// フレームごとにリングの position と開いた位置のずれを測る。
            /// </summary>
            public Drift SwayHeadAndMeasureDrift()
            {
                var handle = PrivateMethod("HandleRadialMenu");
                var drift = new Drift();
                var frames = 0;
                foreach (var move in new[] { HeadMove, -2f * HeadMove })
                {
                    Head.position += move;
                    for (var i = 0; i < FramesPerMove; i++)
                    {
                        CallPrivate(handle, Actions);
                        frames++;
                        var distance = Vector3.Distance(Ring.position, Opened);
                        drift.Max = Mathf.Max(drift.Max, distance);
                        if (distance > PinnedTolerance && drift.Moved.Count < 5)
                        {
                            drift.Moved.Add(frames + " フレーム目の後: " + Show(Ring.position) + "（ずれ " + distance.ToString("R") + "）");
                        }
                    }
                }

                return drift;
            }
        }

        /// <summary>
        /// シーンと同じカメラ・リングを置く平面・リング（Xamin.CircleSelector 付き、localScale 1 で開いている）・Humanoid のアバターを作り、
        /// followSmoothness の MenuActions に、private のフィールド（radialMenu・radialRect・mainCam・currentAnimator）を入れる。
        /// 開いた瞬間の処理と同じく、screenPosition を頭の骨の画面上の位置にし、リングをその位置へ置く。
        /// </summary>
        private RingScene ArrangeRing(float followSmoothness)
        {
            var texture = new RenderTexture(ScreenWidth, ScreenHeight, 24);
            _assets.Add(texture);
            var cameraObject = NewObject("Radial Test Camera");
            cameraObject.tag = "Untagged";
            cameraObject.transform.SetPositionAndRotation(CameraPosition, Quaternion.identity);
            var view = cameraObject.AddComponent<Camera>();
            view.orthographic = true;
            view.orthographicSize = OrthographicSize;
            view.nearClipPlane = 0.01f;
            view.farClipPlane = 10f;
            view.targetTexture = texture;
            if (view.pixelWidth != ScreenWidth || view.pixelHeight != ScreenHeight)
            {
                Assert.Ignore("カメラの targetTexture に " + ScreenWidth + "×" + ScreenHeight + " の RenderTexture を当てても、カメラの画面が " + view.pixelRect + " になる");
            }

            var plane = NewObject("Radial Canvas", typeof(RectTransform));
            plane.transform.SetPositionAndRotation(RingPlanePosition, Quaternion.identity);
            var ringObject = new GameObject("Radial Menu", typeof(RectTransform));
            ringObject.transform.SetParent(plane.transform, false);
            ringObject.transform.localScale = Vector3.one;
            var selector = ringObject.AddComponent(GameType("Xamin.CircleSelector"));
            Assert.That(selector, Is.Not.Null, "ハーネス: Xamin.CircleSelector を付けられない");

            var (animator, head) = NewHumanoid();

            var actions = NewMenuActions("MenuActions (ring)", followSmoothness);
            SetField(actions, "radialMenuObject", ringObject);
            SetField(actions, "followBone", true);
            SetField(actions, "targetBone", HumanBodyBones.Head);
            SetPrivate(actions, "radialMenu", selector);
            SetPrivate(actions, "radialRect", (RectTransform)ringObject.transform);
            SetPrivate(actions, "mainCam", view);
            SetPrivate(actions, "currentAnimator", animator);

            var screen = view.WorldToScreenPoint(head.position);
            SetPrivate(actions, "screenPosition", screen);
            Vector3 opened;
            Assert.That(RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)plane.transform, screen, view, out opened), Is.True,
                "ハーネス: 頭の骨の画面上の位置をリングの平面に戻せない");
            ringObject.transform.position = opened;

            var ring = new RingScene { Actions = actions, Ring = (RectTransform)ringObject.transform, Head = head, Opened = ringObject.transform.position };
            Assert.That((bool)CallPrivate(PrivateMethod("IsRadialOpen"), actions), Is.True, "ハーネス: リングが開いていない");
            Assert.That(animator.GetBoneTransform(HumanBodyBones.Head) == head, Is.True, "ハーネス: Animator.GetBoneTransform(Head) が作った頭の骨ではない");
            Assert.That(screen.x > 0f && screen.x < ScreenWidth && screen.y > 0f && screen.y < ScreenHeight && screen.z > 0f, Is.True,
                "ハーネス: 頭の骨が画面の中に映っていない: " + screen);
            Assert.That(Smoothness(actions), Is.EqualTo(followSmoothness), "ハーネス: followSmoothness を書けていない");
            return ring;
        }

        /// <summary>Humanoid の骨格と Avatar を持つアバター（Animator 付き）を作り、Animator と頭の骨を返す。</summary>
        private (Animator animator, Transform head) NewHumanoid()
        {
            var root = NewObject("Avatar").transform;
            root.position = AvatarPosition;
            var animator = root.gameObject.AddComponent<Animator>();
            var bones = new Dictionary<string, Transform>();
            var human = new List<HumanBone>();
            var skeleton = new List<SkeletonBone>
            {
                new SkeletonBone { name = root.name, position = root.localPosition, rotation = root.localRotation, scale = root.localScale },
            };
            foreach (var (bone, name, parent, local) in Skeleton)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent == null ? root : bones[parent], false);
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

            var avatar = AvatarBuilder.BuildHumanAvatar(root.gameObject, new HumanDescription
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
            _assets.Add(avatar);
            Assert.That(avatar.isValid && avatar.isHuman, Is.True, "ハーネス: Humanoid の Avatar を作れない");
            animator.avatar = avatar;
            animator.Rebind();
            Assert.That(animator.isHuman, Is.True, "ハーネス: Animator が Humanoid でない");
            return (animator, bones["Head"]);
        }

        // ---- ハーネス: MenuActions ----

        /// <summary>もとからある MenuActions の public のフィールド（menuEntries はリストの要素も）を写しておき、元に戻す。</summary>
        private sealed class SavedMenuActions
        {
            private readonly Dictionary<FieldInfo, object> _values;
            private readonly List<object> _entries;

            public SavedMenuActions(Component actions)
            {
                Actions = actions;
                _values = PublicFields().ToDictionary(field => field, field => field.GetValue(actions));
                var entries = GetField(actions, "menuEntries") as IList;
                _entries = entries == null ? null : entries.Cast<object>().ToList();
            }

            public Component Actions { get; }

            public void Restore()
            {
                if (Actions == null)
                {
                    return;
                }

                foreach (var pair in _values)
                {
                    pair.Key.SetValue(Actions, pair.Value);
                }

                var entries = GetField(Actions, "menuEntries") as IList;
                if (entries != null && _entries != null)
                {
                    entries.Clear();
                    foreach (var entry in _entries)
                    {
                        entries.Add(entry);
                    }
                }
            }
        }

        /// <summary>
        /// このテストの間だけ、シーンにもとからある MenuActions を Undo の記録付きで取り除く。TearDown で Undo をさかのぼって戻す。
        /// 取り除けなければ SKIP にする。
        /// </summary>
        private void RemoveSceneMenuActionsForThisTest()
        {
            Undo.IncrementCurrentGroup();
            _undoGroup = Undo.GetCurrentGroup();
            foreach (var actions in SceneMenuActions())
            {
                Undo.DestroyObjectImmediate(actions);
            }

            var left = SceneMenuActions().Count;
            if (left > 0)
            {
                Assert.Ignore("シーンにもとからある MenuActions を一時的に取り除けず、MenuActions が無い状態を作れない（" + left + " 個）");
            }
        }

        private static Type MenuActionsType()
        {
            return GameType("MenuActions");
        }

        /// <summary>Assembly-CSharp の型（名前空間を含む名前）。無ければテストを失敗させる。</summary>
        private static Type GameType(string fullName)
        {
            var type = Type.GetType(fullName + ", Assembly-CSharp");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }

        private static IEnumerable<FieldInfo> PublicFields()
        {
            return MenuActionsType().GetFields(BindingFlags.Instance | BindingFlags.Public);
        }

        private static FieldInfo Field(string name, BindingFlags visibility)
        {
            var field = MenuActionsType().GetField(name, BindingFlags.Instance | visibility);
            Assert.That(field, Is.Not.Null, "MenuActions に " + name + " が無い");
            return field;
        }

        private static object GetField(Component actions, string name)
        {
            return Field(name, BindingFlags.Public).GetValue(actions);
        }

        private static void SetField(Component actions, string name, object value)
        {
            Field(name, BindingFlags.Public).SetValue(actions, value);
            Assert.That(Equals(GetField(actions, name), value), Is.True, "ハーネス: " + name + " を書けていない");
        }

        private static void SetPrivate(Component actions, string name, object value)
        {
            var field = Field(name, BindingFlags.NonPublic);
            field.SetValue(actions, value);
            Assert.That(Equals(field.GetValue(actions), value), Is.True, "ハーネス: private の " + name + " を書けていない");
        }

        private static MethodInfo PrivateMethod(string name)
        {
            var method = MenuActionsType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "MenuActions に private の " + name + "() が無い");
            return method;
        }

        /// <summary>インスタンスのメソッドを呼ぶ。中で投げた例外は、反射の包みを外してそのまま投げ直す。</summary>
        private static object CallPrivate(MethodInfo method, Component target)
        {
            try
            {
                return method.Invoke(target, null);
            }
            catch (TargetInvocationException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        private static float Smoothness(Component actions)
        {
            return (float)GetField(actions, "followSmoothness");
        }

        /// <summary>読み込まれているシーンにある MenuActions（非アクティブ・無効を含む）。</summary>
        private static List<Component> SceneMenuActions()
        {
            return Object.FindObjectsByType(MenuActionsType(), FindObjectsInactive.Include, FindObjectsSortMode.None).Cast<Component>().ToList();
        }

        private GameObject NewObject(string name, params Type[] components)
        {
            var go = new GameObject(name, components);
            _created.Add(go);
            return go;
        }

        /// <summary>followSmoothness の MenuActions を作る。ほかのフィールドは MenuActions の既定のまま。</summary>
        private Component NewMenuActions(string name, float followSmoothness, GameObject parent = null)
        {
            var go = NewObject(name);
            if (parent != null)
            {
                go.transform.SetParent(parent.transform, false);
            }

            var actions = go.AddComponent(MenuActionsType());
            Assert.That(actions, Is.Not.Null, "ハーネス: MenuActions を付けられない");
            SetField(actions, "followSmoothness", followSmoothness);
            Assert.That(SceneMenuActions(), Has.Member(actions), "ハーネス: 作った MenuActions がシーンの MenuActions として見つからない");
            return actions;
        }

        /// <summary>menu と blockMovement を持つ MenuEntry を作る。</summary>
        private static object NewMenuEntry(GameObject menu, bool blockMovement)
        {
            var type = GameType("MenuEntry");
            var entry = Activator.CreateInstance(type);
            type.GetField("menu").SetValue(entry, menu);
            type.GetField("blockMovement").SetValue(entry, blockMovement);
            return entry;
        }

        /// <summary>
        /// UntouchedFields の値（比べる用）。radialMenuObject は参照、menuEntries はリストの参照と、要素ごとの参照・すべてのフィールドの値を 1 つの文字列にしたもの。
        /// </summary>
        private static Dictionary<string, object> Snapshot(Component actions)
        {
            var values = UntouchedFields.ToDictionary(name => name, name => GetField(actions, name));
            values["menuEntries"] = DescribeEntries(GetField(actions, "menuEntries") as IList);
            return values;
        }

        private static string DescribeEntries(IList entries)
        {
            if (entries == null)
            {
                return "null";
            }

            var items = entries.Cast<object>().Select(entry =>
            {
                if (entry == null)
                {
                    return "null";
                }

                var fields = entry.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public)
                    .Select(field => field.Name + "=" + Show(field.GetValue(entry)));
                return "#" + RuntimeHelpers.GetHashCode(entry) + "{" + string.Join(", ", fields) + "}";
            });
            return "list#" + RuntimeHelpers.GetHashCode(entries) + "[" + string.Join("; ", items) + "]";
        }

        /// <summary>followSmoothness と UntouchedFields を 1 つの文字列にしたもの（比べる用）。</summary>
        private static string Describe(Component actions)
        {
            var snapshot = Snapshot(actions);
            return actions.name + ": followSmoothness=" + Smoothness(actions).ToString("R") + " / "
                + string.Join(" / ", UntouchedFields.Select(name => name + "=" + Show(snapshot[name])));
        }

        private static string Show(object value)
        {
            var unityObject = value as Object;
            if (value is Vector3 vector)
            {
                return "(" + vector.x.ToString("R") + ", " + vector.y.ToString("R") + ", " + vector.z.ToString("R") + ")";
            }

            return value == null || (unityObject is object && unityObject == null) ? "null"
                : unityObject is object ? unityObject.name + "#" + RuntimeHelpers.GetHashCode(unityObject) : value.ToString();
        }

        // ---- ハーネス: RadialMenuPlacement ----

        /// <summary>VRMate.RadialMenuPlacement の public static int PinWhereOpened() を呼ぶ。</summary>
        private static int PinWhereOpened()
        {
            return Invoke(PinMethod());
        }

        /// <summary>method を呼ぶ。中で投げた例外は、反射の包みを外してそのまま投げ直す。</summary>
        private static int Invoke(MethodInfo method)
        {
            try
            {
                return (int)method.Invoke(null, null);
            }
            catch (TargetInvocationException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        /// <summary>VRMate.RadialMenuPlacement の public static int PinWhereOpened()。無ければテストを失敗させる。</summary>
        private static MethodInfo PinMethod()
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            var type = anchor.Assembly.GetType("VRMate.RadialMenuPlacement");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に VRMate.RadialMenuPlacement が無い");
            var method = type.GetMethod("PinWhereOpened", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "RadialMenuPlacement に public static PinWhereOpened() が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(int)), "PinWhereOpened の戻り値が int ではない");
            return method;
        }

        // ---- ハーネス: ソースの形 ----

        /// <summary>差し替え用の環境変数が指すファイルか、Assets からの相対パスのファイルを読み、コメントと文字列・文字リテラルの中身を除いたものを返す。</summary>
        private static string ReadCode(string overrideVariable, string relativePath, string className)
        {
            var overridePath = Environment.GetEnvironmentVariable(overrideVariable);
            var path = string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, relativePath) : overridePath;
            var fileName = Path.GetFileName(relativePath);
            Assert.That(File.Exists(path), Is.True, fileName + " が見つからない: " + path);

            var source = File.ReadAllText(path);
            Assert.That(source, Is.Not.Empty, fileName + " が空: " + path);

            var code = MaskCommentsAndLiterals(source);
            Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+" + className + @"\b"), Is.True, fileName + " に " + className + " クラスが無い: " + path);
            return code;
        }

        /// <summary>コメントを空白に、文字列・文字リテラルの中身を _ に置き換える。長さと改行の位置は変えない。</summary>
        private static string MaskCommentsAndLiterals(string source)
        {
            var result = new StringBuilder(source.Length);
            var i = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                    {
                        result.Append(source[i] == '\r' ? '\r' : ' ');
                        i++;
                    }

                    continue;
                }

                if (c == '/' && next == '*')
                {
                    var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? source.Length : end + 2;
                    for (; i < end; i++)
                    {
                        result.Append(source[i] == '\n' || source[i] == '\r' ? source[i] : ' ');
                    }

                    continue;
                }

                var verbatim = (c == '@' && next == '"') || (c == '@' && next == '$' && i + 2 < source.Length && source[i + 2] == '"');
                if (verbatim)
                {
                    while (source[i] != '"')
                    {
                        result.Append(source[i]);
                        i++;
                    }

                    result.Append('"');
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                        {
                            result.Append("__");
                            i += 2;
                            continue;
                        }

                        if (source[i] == '"')
                        {
                            result.Append('"');
                            i++;
                            break;
                        }

                        result.Append(source[i] == '\n' || source[i] == '\r' ? source[i] : '_');
                        i++;
                    }

                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    result.Append(c);
                    i++;
                    while (i < source.Length && source[i] != c && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            result.Append("__");
                            i += 2;
                            continue;
                        }

                        result.Append('_');
                        i++;
                    }

                    if (i < source.Length && source[i] == c)
                    {
                        result.Append(c);
                        i++;
                    }

                    continue;
                }

                result.Append(c);
                i++;
            }

            return result.ToString();
        }

        /// <summary>空白を詰め（識別子どうしの間は 1 つ残す）、this. を除く。</summary>
        private static string Squash(string code)
        {
            var squashed = Regex.Replace(code, @"\s+", " ").Trim();
            squashed = Regex.Replace(squashed, @" ?([^\w\s]) ?", "$1");
            return Regex.Replace(squashed, @"(?<![\w.])this\.", string.Empty);
        }

        /// <summary>code[open] の開き括弧に対応する閉じ括弧の位置。見つからなければテストを失敗させる。</summary>
        private static int Matching(string code, int open)
        {
            var opener = code[open];
            var closer = opener == '{' ? '}' : opener == '(' ? ')' : ']';
            var depth = 0;
            for (var i = open; i < code.Length; i++)
            {
                if (code[i] == opener)
                {
                    depth++;
                }
                else if (code[i] == closer)
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            Assert.Fail("対応する閉じ括弧が見つからない: " + code.Substring(open, Math.Min(80, code.Length - open)));
            return -1;
        }

        /// <summary>ソースの一部（クラスの本文）。</summary>
        private sealed class Span
        {
            public Span(string text)
            {
                Text = text;
            }

            public string Text { get; }
        }

        /// <summary>class name の本文（{ と } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static Span ClassBody(string code, string name)
        {
            var matches = new Regex(@"(?<![\w.])class\s+" + name + @"\b[^{;]*\{").Matches(code);
            Assert.That(matches.Count, Is.EqualTo(1), "class " + name + " の宣言がちょうど 1 つ見つからない");
            var open = matches[0].Index + matches[0].Length - 1;
            var close = Matching(code, open);
            return new Span(code.Substring(open + 1, close - open - 1));
        }

        /// <summary>scope の直下にある、戻り値が void で名前が name のメソッドの本文（{ } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static string FindVoidMethodBody(Span scope, string name)
        {
            var declarations = new Regex(@"(?<![\w.])void\s+@?" + name + @"\s*\([^()]*\)\s*\{").Matches(scope.Text).Cast<Match>()
                .Where(m => Depth(scope.Text, m.Index) == 0)
                .ToList();
            Assert.That(declarations.Count, Is.EqualTo(1), "void " + name + "() の宣言（{ } の本文）がちょうど 1 つ見つからない");

            var open = declarations[0].Index + declarations[0].Length - 1;
            var close = Matching(scope.Text, open);
            return scope.Text.Substring(open + 1, close - open - 1);
        }

        /// <summary>text の先頭から位置 index までの { } の深さ。</summary>
        private static int Depth(string text, int index)
        {
            var depth = 0;
            for (var i = 0; i < index; i++)
            {
                depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
            }

            return depth;
        }
    }
}
