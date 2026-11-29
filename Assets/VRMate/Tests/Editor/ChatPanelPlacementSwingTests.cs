using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// ChatPanelPlacement がチャット画面に側を当てる処理（ApplySide）と、本家の SwingController との関係を確かめる。
    /// SwingController は LateUpdate で毎フレーム、follows の entry ごとに、menuObject の anchoredPosition を
    /// 「Camera.main で投影した頭の骨（targetBone）の位置を親のローカル座標にしたもの ＋ entry.baseOffset」へ smoothness で寄せて上書きする
    /// （baseOffset は hasBaseOffset が false の最初の 1 回だけ、x を anchoredPosition.x − 頭の位置、y を 0 で覚える）。
    /// ChatPanelPlacement の ApplySide(ChatPanelSideKind) は、チャット画面を menuObject に持つ entry がどれかの SwingController の follows にあれば、
    /// anchoredPosition ではなくその entry の baseOffset.x を書く: 左（Default）は −|覚えた baseOffset.x|、右（Opposite）は +|覚えた baseOffset.x|。
    /// 覚えた値は、hasBaseOffset が true になった最初の baseOffset.x。hasBaseOffset が false の間は何も書かない。
    /// そういう entry が無ければ、今までどおり anchoredPosition.x を −|見つけたときの anchoredPosition.x|（左）・+|同じ値|（右）にする。
    /// SwingFollowEntry のフィールドのうち書くのは baseOffset と smoothness だけで、follows を作り直さない（smoothness を書く場面は ChatPanelPlacementSwingSpeedTests）。
    /// 場面は ChatPanelPlacementTests のシーンと同じ配置に、Humanoid の骨格を持つアバター（Model/VRMModel、AvatarAnimatorReceiver 付き）と、
    /// シーンの ChatMenuPanel の entry と同じ値（smoothness 0.975・yThreshold 95・targetBone Head）の entry を持つ SwingController を足して作り、
    /// SwingController の Awake・LateUpdate と ApplySide は反射で呼ぶ。頭の骨は画面の中央から右へずらし、覚える baseOffset.x と anchoredPosition.x が違う値になるようにする。
    /// </summary>
    public partial class ChatPanelPlacementTests
    {
        // シーン（Mate Engine Main.unity）の Swing にある ChatMenuPanel の entry と同じ値
        private const float SceneSwingSmoothness = 0.975f;
        private const float SceneSwingYThreshold = 95f;

        // 頭の骨のワールドの x。1 m は 1024 / 2.2 ≒ 465.45 画素なので、チャットのキャンバスのローカル座標では x ≒ 46.55
        private const float HeadWorldX = 0.1f;

        // シーンの ChatMenuPanel の anchoredPosition.x
        private const float ScenePanelX = -368f;

        // 落ち着くまで LateUpdate を呼ぶ回数。smoothness 0.975 では 1 回に残りの 2.5% ずつ寄るので、残りは 0.975^400 ≒ 4e-5 倍になる
        private const int SettleFrames = 400;

        // 落ち着いた位置の許す誤差（キャンバスのローカル座標）
        private const float SettleTolerance = 0.5f;

        // SwingFollowEntry のフィールドのうち、ChatPanelPlacement が書かないもの（書いてよいのは baseOffset と smoothness）
        private static readonly string[] SwingEntryUntouchedFields =
        {
            "label", "menuObject", "targetBone", "hasBaseOffset", "currentPosition", "originalY", "blockYMovement", "yThreshold",
        };

        private static readonly (HumanBodyBones bone, string name, string parent, Vector3 local)[] SwingSkeleton =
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

        // ---- 側を当てる（ApplySide） ----

        /// <summary>ChatPanelPlacement は、側（ChatPanelSideKind）を受けて何も返さない、インスタンスのメソッド ApplySide を持つ。</summary>
        [Test]
        public void ApplySide_IsInstanceMethodTakingSideKind()
        {
            var method = ApplySideMethod();

            Assert.That(method.ReturnType, Is.EqualTo(typeof(void)), "ApplySide の戻り値が void ではない");
        }

        // ---- 側を当てる: チャット画面を追う SwingController の entry があるとき ----

        /// <summary>
        /// チャット画面を追う SwingController の entry が baseOffset を覚えた後に右（Opposite）を当てると、entry の baseOffset.x は覚えた baseOffset.x の絶対値になり、
        /// baseOffset.y・baseOffset と smoothness 以外の entry のフィールド・ほかの entry・チャット画面の anchoredPosition は変わらない。
        /// </summary>
        [Test]
        public void SwingEntry_Opposite_SetsBaseOffsetToLearnedMagnitude()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var learned = swing.Learn();
            var entryBefore = Snapshot(swing.ChatEntry);
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();
            var anchoredBefore = swing.Scene.Panel.anchoredPosition;

            // Act
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);

            // Assert
            var offset = BaseOffset(swing.ChatEntry);
            Assert.That(offset.x, Is.EqualTo(Mathf.Abs(learned.x)), "右を当てた後の baseOffset.x（覚えた値 " + learned.x.ToString("R") + "）");
            Assert.That(offset.y, Is.EqualTo(learned.y), "baseOffset.y が変わった");
            ExpectSameFields(entryBefore, Snapshot(swing.ChatEntry), SwingEntryUntouchedFields, "チャット画面の entry");
            ExpectOthersUnchanged(swing, othersBefore);
            Assert.That(swing.Scene.Panel.anchoredPosition, Is.EqualTo(anchoredBefore), "チャット画面の anchoredPosition を書いた");
        }

        /// <summary>右を当てた後に左（Default）を当てると、entry の baseOffset.x は覚えた baseOffset.x の絶対値の負になり、チャット画面の anchoredPosition は変わらない。</summary>
        [Test]
        public void SwingEntry_DefaultAfterOpposite_SetsBaseOffsetToNegativeMagnitude()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var learned = swing.Learn();
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(Mathf.Abs(learned.x)), "右を当てた後の baseOffset.x");
            var anchoredBefore = swing.Scene.Panel.anchoredPosition;

            // Act
            ApplySide(swing.Scene, ChatPanelSideKind.Default);

            // Assert
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(-Mathf.Abs(learned.x)), "左を当てた後の baseOffset.x（覚えた値 " + learned.x.ToString("R") + "）");
            Assert.That(swing.Scene.Panel.anchoredPosition, Is.EqualTo(anchoredBefore), "チャット画面の anchoredPosition を書いた");
        }

        /// <summary>
        /// チャット画面が頭より右にある所で SwingController が baseOffset を覚えた（覚えた値が正の）ときも、左を当てると baseOffset.x は覚えた値の絶対値の負に、
        /// 右を当てると覚えた値の絶対値になる。
        /// </summary>
        [Test]
        public void SwingEntryLearnedOnRight_UsesLearnedMagnitude()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var panel = swing.Scene.Panel;
            panel.anchoredPosition = new Vector2(-ScenePanelX, panel.anchoredPosition.y);
            var learned = swing.Learn();
            Assert.That(learned.x, Is.GreaterThan(0f), "ハーネス: 頭より右で覚えた baseOffset.x が正ではない");

            // Act・Assert
            ApplySide(swing.Scene, ChatPanelSideKind.Default);
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(-Mathf.Abs(learned.x)), "左を当てた後の baseOffset.x（覚えた値 " + learned.x.ToString("R") + "）");

            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(Mathf.Abs(learned.x)), "右を当てた後の baseOffset.x（覚えた値 " + learned.x.ToString("R") + "）");
        }

        /// <summary>
        /// 左・右・左・右・右・左と何度切り替えても（間に SwingController の LateUpdate を挟んでも）、baseOffset.x は毎回、覚えた値の絶対値に当てた側の符号を付けた値になる。
        /// </summary>
        [Test]
        public void SwingEntry_SwitchingRepeatedly_KeepsLearnedMagnitude()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var magnitude = Mathf.Abs(swing.Learn().x);
            var sides = new[]
            {
                ChatPanelSideKind.Default, ChatPanelSideKind.Opposite, ChatPanelSideKind.Default,
                ChatPanelSideKind.Opposite, ChatPanelSideKind.Opposite, ChatPanelSideKind.Default,
            };

            // Act・Assert
            var wrong = new List<string>();
            for (var i = 0; i < sides.Length; i++)
            {
                ApplySide(swing.Scene, sides[i]);
                var expected = sides[i] == ChatPanelSideKind.Default ? -magnitude : magnitude;
                var actual = BaseOffset(swing.ChatEntry).x;
                if (actual != expected)
                {
                    wrong.Add((i + 1) + " 回目（" + sides[i] + "）: " + actual.ToString("R") + "（期待 " + expected.ToString("R") + "）");
                }

                swing.Frames(3);
            }

            Assert.That(wrong, Is.Empty, "切り替えた後の baseOffset.x:\n  " + string.Join("\n  ", wrong));
        }

        /// <summary>
        /// 右を当てた後、SwingController の LateUpdate を 1 回呼ぶとチャット画面は右へ動き始め、繰り返すと頭の骨の位置 ＋ 覚えた値の絶対値に落ち着いて、
        /// 画面上でチャット画面の全体が頭より右にある。続けて左を当てると、頭の位置 − 絶対値に落ち着き、全体が頭より左にある。
        /// </summary>
        [Test]
        public void SwingEntry_PanelSettlesOnChosenSideThroughLateUpdate()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var magnitude = Mathf.Abs(swing.Learn().x);
            var panel = swing.Scene.Panel;
            var before = panel.anchoredPosition.x;

            // Act: 右
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);
            swing.Frames(1);
            var afterOne = panel.anchoredPosition.x;
            swing.Frames(SettleFrames);

            // Assert: 右
            Assert.That(afterOne, Is.GreaterThan(before), "右を当てて LateUpdate を 1 回呼んだ後、チャット画面が右へ動いていない");
            var head = swing.HeadLocal();
            Assert.That(Mathf.Abs(panel.anchoredPosition.x - (head.x + magnitude)), Is.LessThan(SettleTolerance),
                "右を当てて落ち着いた anchoredPosition.x " + panel.anchoredPosition.x.ToString("R") + " が、頭の位置 " + head.x.ToString("R") + " ＋ " + magnitude.ToString("R") + " と違う");
            var right = ScreenRect(swing.Scene, panel);
            Assert.That(right.xMin, Is.GreaterThan(swing.HeadScreen().x), "右を当てて落ち着いたチャット画面 " + right + " の全体が頭より右にない");

            // Act: 左
            ApplySide(swing.Scene, ChatPanelSideKind.Default);
            swing.Frames(SettleFrames);

            // Assert: 左
            head = swing.HeadLocal();
            Assert.That(Mathf.Abs(panel.anchoredPosition.x - (head.x - magnitude)), Is.LessThan(SettleTolerance),
                "左を当てて落ち着いた anchoredPosition.x " + panel.anchoredPosition.x.ToString("R") + " が、頭の位置 " + head.x.ToString("R") + " − " + magnitude.ToString("R") + " と違う");
            var left = ScreenRect(swing.Scene, panel);
            Assert.That(left.xMax, Is.LessThan(swing.HeadScreen().x), "左を当てて落ち着いたチャット画面 " + left + " の全体が頭より左にない");
        }

        /// <summary>
        /// SwingController がまだ baseOffset を覚えていない（hasBaseOffset が false の）間は、右を当てても左を当てても、
        /// チャット画面の entry のどのフィールドも、ほかの entry も、チャット画面の anchoredPosition も変わらない。
        /// </summary>
        [Test]
        public void SwingEntryBeforeLearning_WritesNothing()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            Assert.That((bool)SwingEntryField(swing.ChatEntry, "hasBaseOffset"), Is.False, "ハーネス: LateUpdate の前に hasBaseOffset が true");
            var entryBefore = Snapshot(swing.ChatEntry);
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();
            var anchoredBefore = swing.Scene.Panel.anchoredPosition;

            foreach (var side in new[] { ChatPanelSideKind.Opposite, ChatPanelSideKind.Default })
            {
                // Act
                ApplySide(swing.Scene, side);

                // Assert
                ExpectSameFields(entryBefore, Snapshot(swing.ChatEntry), entryBefore.Keys, "覚える前に " + side + " を当てた後のチャット画面の entry");
                ExpectOthersUnchanged(swing, othersBefore);
                Assert.That(swing.Scene.Panel.anchoredPosition, Is.EqualTo(anchoredBefore), "覚える前に " + side + " を当てて、チャット画面の anchoredPosition を書いた");
            }
        }

        /// <summary>
        /// 覚える前に右を当てた後で SwingController が baseOffset を覚えると、覚える baseOffset.x は当てる前のチャット画面の位置から求めた値
        /// （anchoredPosition.x − 頭の位置）になり、その後に右を当てると baseOffset.x はその値の絶対値になる。
        /// </summary>
        [Test]
        public void SwingEntryLearnedAfterApplying_UsesValueLearnedLater()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var anchoredBefore = swing.Scene.Panel.anchoredPosition;
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);

            // Act
            var learned = swing.Learn();
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);

            // Assert
            var expectedLearned = anchoredBefore.x - swing.HeadLocal().x;
            Assert.That(Mathf.Abs(learned.x - expectedLearned), Is.LessThan(0.01f),
                "覚えた baseOffset.x " + learned.x.ToString("R") + " が、当てる前の位置から求めた " + expectedLearned.ToString("R") + " と違う");
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(Mathf.Abs(learned.x)), "覚えた後に右を当てた baseOffset.x（覚えた値 " + learned.x.ToString("R") + "）");
        }

        /// <summary>
        /// チャット画面の entry が 2 つ目の SwingController の follows にあるときも、右を当てるとその entry の baseOffset.x が覚えた値の絶対値になり、
        /// 1 つ目の SwingController の entry とチャット画面の anchoredPosition は変わらない。
        /// </summary>
        [Test]
        public void SwingEntryOnSecondController_IsUsed()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntryOnSecondController);
            var learned = swing.Learn();
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();
            var anchoredBefore = swing.Scene.Panel.anchoredPosition;

            // Act
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);

            // Assert
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(Mathf.Abs(learned.x)), "2 つ目の SwingController の entry の baseOffset.x（覚えた値 " + learned.x.ToString("R") + "）");
            ExpectOthersUnchanged(swing, othersBefore);
            Assert.That(swing.Scene.Panel.anchoredPosition, Is.EqualTo(anchoredBefore), "チャット画面の anchoredPosition を書いた");
        }

        // ---- 側を当てる: チャット画面を追う entry が無いとき ----

        /// <summary>
        /// チャット画面を追う SwingController が無いときは、右を当てると anchoredPosition.x がシーンの anchoredPosition.x の絶対値に、左を当てると絶対値の負になり、
        /// anchoredPosition.y は変わらない。
        /// </summary>
        [Test]
        public void NoSwingController_WritesAnchoredPositionSign()
        {
            // Arrange
            RequireNoSwingController();
            var scene = ArrangeScene(new SceneSpec());
            var y = scene.Panel.anchoredPosition.y;

            // Act・Assert
            ExpectAnchoredSides(scene, y, "SwingController が無い");
        }

        /// <summary>
        /// SwingController の follows に、ほかの画面の entry と menuObject の無い entry しか無いときは、右・左を当てると anchoredPosition.x を
        /// シーンの anchoredPosition.x の絶対値・絶対値の負に書き、それらの entry のフィールドとほかの画面の anchoredPosition は変わらない。
        /// </summary>
        [Test]
        public void OnlyOtherSwingEntries_WritesAnchoredPositionAndLeavesThem()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.OtherEntriesOnly);
            swing.Frames(1);
            Assert.That((bool)SwingEntryField(swing.OtherEntries[0], "hasBaseOffset"), Is.True, "ハーネス: ほかの画面の entry が baseOffset を覚えていない");
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();
            var otherPanelBefore = swing.OtherPanel.anchoredPosition;

            // Act・Assert
            ExpectAnchoredSides(swing.Scene, swing.Scene.Panel.anchoredPosition.y, "ほかの画面の entry しか無い");
            ExpectOthersUnchanged(swing, othersBefore);
            Assert.That(swing.OtherPanel.anchoredPosition, Is.EqualTo(otherPanelBefore), "ほかの画面の anchoredPosition が変わった");
        }

        // ---- SwingController の entry に書くもの（ChatPanelPlacement のソース） ----

        /// <summary>
        /// ChatPanelPlacement が SwingFollowEntry のフィールドに書き込むのは baseOffset（またはその x）と smoothness だけで、
        /// currentPosition・hasBaseOffset・originalY・menuObject・label・targetBone・blockYMovement・yThreshold には代入・複合代入・増減・ref/out 渡しをしない。
        /// </summary>
        [Test]
        public void Placement_WritesOnlyBaseOffsetAndSmoothnessToSwingFollowEntries()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));
            var names = string.Join("|", SwingEntryUntouchedFields);

            // entry のフィールドはメンバーアクセス（entry.name）で書く。ChatPanelPlacement 自身のフィールドやローカル変数が同じ名前でも数えない
            var writes = new Regex(@"\.@?(?:" + names + @")(?:=(?![=>])|\+=|-=|\*=|/=|%=|\|=|&=|\^=|\+\+|--)").Matches(code).Cast<Match>()
                .Concat(new Regex(@"(?:\+\+|--)(?:[\w@]+\.)+@?(?:" + names + @")(?!\w)").Matches(code).Cast<Match>())
                .Concat(new Regex(@"(?<![\w@])(?:ref|out) (?:[\w@]+\.)+@?(?:" + names + @")(?!\w)").Matches(code).Cast<Match>())
                .Select(m => m.Value + " … " + Around(code, m.Index)).ToList();
            var baseOffset = new Regex(@"(?<![\w@])@?baseOffset(?:\.x)?=(?![=>])").IsMatch(code);
            var smoothness = new Regex(@"\.@?smoothness=(?![=>])").IsMatch(code);

            Assert.That(writes, Is.Empty, "SwingFollowEntry の baseOffset・smoothness 以外のフィールドに書き込んでいる:\n  " + string.Join("\n  ", writes));
            Assert.That(baseOffset, Is.True, "SwingFollowEntry の baseOffset に書き込んでいない");
            Assert.That(smoothness, Is.True, "SwingFollowEntry の smoothness に書き込んでいない");
        }

        /// <summary>ChatPanelPlacement は SwingFollowEntry を作らず、SwingController の follows を差し替え・並べ替え・追加・削除しない。</summary>
        [Test]
        public void Placement_DoesNotRebuildSwingFollows()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));

            var creations = new Regex(@"(?<![\w@.])new (?:global::)?SwingFollowEntry(?!\w)").Matches(code).Cast<Match>()
                .Select(m => "SwingFollowEntry を作っている: " + m.Value + " … " + Around(code, m.Index));
            var changes = new Regex(@"(?<![\w@])@?follows(?:=(?![=>])|\[[^\]]*\]=(?![=>])|\.(?:Add|AddRange|Insert|InsertRange|Remove|RemoveAt|RemoveAll|RemoveRange|Clear|Reverse|Sort)\()").Matches(code).Cast<Match>()
                .Concat(new Regex(@"(?<![\w@])(?:ref|out) (?:[\w@]+\.)*@?follows(?!\w)").Matches(code).Cast<Match>())
                .Select(m => "follows を書き換えている: " + m.Value + " … " + Around(code, m.Index));
            var violations = creations.Concat(changes).ToList();

            Assert.That(violations, Is.Empty, "SwingController の follows を作り直している:\n  " + string.Join("\n  ", violations));
        }

        // ---- ハーネス: SwingController のある場面 ----

        private enum SwingKind
        {
            /// <summary>1 つの SwingController の follows に、ほかの画面の entry・menuObject の無い entry・チャット画面の entry がこの順にある。</summary>
            ChatEntry,

            /// <summary>1 つの SwingController の follows に、ほかの画面の entry と menuObject の無い entry だけがある。</summary>
            OtherEntriesOnly,

            /// <summary>1 つ目の SwingController の follows にほかの画面の entry と menuObject の無い entry、2 つ目にチャット画面の entry がある。</summary>
            ChatEntryOnSecondController,
        }

        /// <summary>SwingController を足した場面。</summary>
        private sealed class SwingScene
        {
            public ArrangedScene Scene { get; set; }

            public List<Component> Controllers { get; } = new List<Component>();

            /// <summary>チャット画面を menuObject に持つ entry（SwingKind.OtherEntriesOnly では null）。</summary>
            public object ChatEntry { get; set; }

            /// <summary>チャット画面を追わない entry（ほかの画面の entry、menuObject の無い entry の順）。</summary>
            public List<object> OtherEntries { get; } = new List<object>();

            /// <summary>ほかの画面（チャットのキャンバスの子）。</summary>
            public RectTransform OtherPanel { get; set; }

            public Transform Head { get; set; }

            /// <summary>すべての SwingController の LateUpdate を count 回呼ぶ。</summary>
            public void Frames(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    foreach (var controller in Controllers)
                    {
                        SendMessages(controller, "LateUpdate");
                    }
                }
            }

            /// <summary>LateUpdate を 1 回呼んでチャット画面の entry に baseOffset を覚えさせ、覚えた値を返す。覚えた値が anchoredPosition.x − 頭の位置であることを確かめる。</summary>
            public Vector2 Learn()
            {
                Assert.That(ChatEntry, Is.Not.Null, "ハーネス: チャット画面の entry が無い");
                Assert.That((bool)SwingEntryField(ChatEntry, "hasBaseOffset"), Is.False, "ハーネス: 覚える前に hasBaseOffset が true");
                var anchored = Scene.Panel.anchoredPosition;
                Frames(1);
                Assert.That((bool)SwingEntryField(ChatEntry, "hasBaseOffset"), Is.True, "ハーネス: LateUpdate を呼んでも SwingController が baseOffset を覚えない");
                var learned = BaseOffset(ChatEntry);
                var expected = anchored.x - HeadLocal().x;
                Assert.That(Mathf.Abs(learned.x - expected), Is.LessThan(0.01f), "ハーネス: 覚えた baseOffset.x " + learned.x.ToString("R") + " が anchoredPosition.x − 頭の位置 " + expected.ToString("R") + " と違う");
                Assert.That(Mathf.Abs(learned.x - anchored.x), Is.GreaterThan(10f), "ハーネス: 覚えた baseOffset.x が anchoredPosition.x と見分けられない（頭が画面の中央にある）");
                return learned;
            }

            /// <summary>頭の骨の位置を、チャットのキャンバスのローカル座標にしたもの（SwingController と同じ求め方）。</summary>
            public Vector2 HeadLocal()
            {
                Vector2 local;
                var parent = (RectTransform)Scene.Panel.parent;
                Assert.That(RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, HeadScreen(), Scene.View, out local), Is.True, "ハーネス: 頭の骨の位置をキャンバスのローカル座標にできない");
                return local;
            }

            public Vector2 HeadScreen()
            {
                return Scene.View.WorldToScreenPoint(Head.position);
            }
        }

        /// <summary>
        /// ChatPanelPlacementTests のシーンと同じ配置に、アバター（VRMModel）の Humanoid の骨格・AvatarAnimatorReceiver、ほかの画面、SwingController を足し、
        /// SwingController の Awake を呼んでから ChatPanelPlacement に探させる（シーンと同じく、SwingController が覚える前に ChatPanelPlacement が見つける）。
        /// チャット画面の entry の smoothness は chatSmoothness、ほかの entry はシーンと同じ 0.975。
        /// </summary>
        private SwingScene ArrangeSwing(SwingKind kind, float chatSmoothness = SceneSwingSmoothness)
        {
            RequireNoSwingController();
            var swing = new SwingScene();
            swing.Scene = ArrangeScene(new SceneSpec
            {
                BeforePlacement = scene =>
                {
                    swing.Scene = scene;
                    swing.Head = AddHumanoid(scene);
                    swing.OtherPanel = NewRect("SettingsMenuPanel", scene.ChatCanvas.transform, 300f, 50f, 200f, 200f);

                    var other = NewSwingEntry(swing.OtherPanel.gameObject);
                    var empty = NewSwingEntry(null);
                    swing.OtherEntries.Add(other);
                    swing.OtherEntries.Add(empty);
                    var chat = kind == SwingKind.OtherEntriesOnly ? null : NewSwingEntry(scene.Panel.gameObject, chatSmoothness);
                    swing.ChatEntry = chat;

                    if (kind == SwingKind.ChatEntryOnSecondController)
                    {
                        swing.Controllers.Add(NewSwingController("Swing", other, empty));
                        swing.Controllers.Add(NewSwingController("Swing 2", chat));
                    }
                    else if (kind == SwingKind.ChatEntry)
                    {
                        swing.Controllers.Add(NewSwingController("Swing", other, empty, chat));
                    }
                    else
                    {
                        swing.Controllers.Add(NewSwingController("Swing", other, empty));
                    }

                    foreach (var controller in swing.Controllers)
                    {
                        SendMessages(controller, "Awake");
                    }
                },
            });

            RequireSwingArranged(swing);
            return swing;
        }

        /// <summary>
        /// アバター（VRMModel）に Humanoid の骨格と Avatar を作り、AvatarAnimatorReceiver を付けて頭の骨を返す。頭の骨はワールドの x を HeadWorldX にずらす。
        /// </summary>
        private Transform AddHumanoid(ArrangedScene scene)
        {
            var root = scene.Avatar;
            var bones = new Dictionary<string, Transform>();
            var human = new List<HumanBone>();
            var skeleton = new List<SkeletonBone>
            {
                new SkeletonBone { name = root.name, position = root.localPosition, rotation = root.localRotation, scale = root.localScale },
            };
            foreach (var (bone, name, parent, local) in SwingSkeleton)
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

            var animator = scene.Animator;
            Assert.That(animator, Is.Not.Null, "ハーネス: アバターに Animator が無い");
            animator.avatar = avatar;
            animator.Rebind();
            Assert.That(animator.isHuman, Is.True, "ハーネス: Animator が Humanoid でない");

            var head = bones["Head"];
            head.position = new Vector3(HeadWorldX, head.position.y, head.position.z);

            var receiverType = GameType("AvatarAnimatorReceiver");
            var receiver = root.gameObject.AddComponent(receiverType);
            receiverType.GetField("avatarAnimator").SetValue(receiver, animator);
            return head;
        }

        /// <summary>
        /// シーンの ChatMenuPanel の entry と同じ値（label Chat・targetBone Head・smoothness 0.975・yThreshold 95）で、menuObject を追う entry を作る。
        /// smoothness だけは引数で変えられる。
        /// </summary>
        private static object NewSwingEntry(GameObject menuObject, float smoothness = SceneSwingSmoothness)
        {
            var type = GameType("SwingFollowEntry");
            var entry = Activator.CreateInstance(type);
            SetSwingEntryField(entry, "label", "Chat");
            SetSwingEntryField(entry, "menuObject", menuObject);
            SetSwingEntryField(entry, "targetBone", HumanBodyBones.Head);
            SetSwingEntryField(entry, "smoothness", smoothness);
            SetSwingEntryField(entry, "yThreshold", SceneSwingYThreshold);
            return entry;
        }

        private Component NewSwingController(string name, params object[] entries)
        {
            var type = GameType("SwingController");
            var controller = NewObject(name).AddComponent(type);
            var follows = type.GetField("follows").GetValue(controller) as IList;
            Assert.That(follows, Is.Not.Null, "ハーネス: SwingController.follows を読めない");
            foreach (var entry in entries)
            {
                follows.Add(entry);
            }

            return controller;
        }

        /// <summary>作った場面で、SwingController がアバターの頭の骨を追える形であることと、頭の骨が画面の中央から外れていることを確かめる。</summary>
        private static void RequireSwingArranged(SwingScene swing)
        {
            var scene = swing.Scene;
            Assert.That(scene.Placement, Is.Not.Null, "ハーネス: ChatPanelPlacement が無い");
            Assert.That(scene.Animator.GetBoneTransform(HumanBodyBones.Head) == swing.Head, Is.True, "ハーネス: Animator.GetBoneTransform(Head) が作った頭の骨ではない");
            Assert.That(scene.Model.transform.childCount > 0 && scene.Model.transform.GetChild(0) == scene.Avatar && scene.Avatar.gameObject.activeInHierarchy, Is.True,
                "ハーネス: Model の最初の子がアクティブなアバターではない");
            Assert.That(Mathf.Abs(swing.Head.position.x - HeadWorldX) < 1e-5f, Is.True, "ハーネス: 頭の骨のワールドの x が " + HeadWorldX + " ではない: " + swing.Head.position.x);

            var expectedHeadX = HeadWorldX * scene.Layout.Height / (2f * scene.Layout.OrthographicSize);
            var head = swing.HeadLocal();
            Assert.That(Mathf.Abs(head.x - expectedHeadX), Is.LessThan(0.5f), "ハーネス: 頭の骨のキャンバスのローカルの x " + head.x.ToString("R") + " が " + expectedHeadX.ToString("R") + " と違う");
            Assert.That(scene.Panel.anchoredPosition.x, Is.EqualTo(ScenePanelX), "ハーネス: チャット画面の anchoredPosition.x がシーンと違う");
            Assert.That(swing.Controllers, Is.Not.Empty, "ハーネス: SwingController が無い");
        }

        /// <summary>開いているシーンに SwingController があれば、どの SwingController が追うかを決められないので SKIP にする。</summary>
        private static void RequireNoSwingController()
        {
            var found = Object.FindObjectsByType(GameType("SwingController"), FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (found.Length > 0)
            {
                Assert.Ignore("開いているシーンに SwingController があり、チャット画面を追う entry の有無を決められない（" + found.Length + " 個）");
            }
        }

        /// <summary>右・左・右を当て、そのたびに anchoredPosition が (±|シーンの x|, y) になることを確かめる。</summary>
        private static void ExpectAnchoredSides(ArrangedScene scene, float y, string situation)
        {
            var magnitude = Mathf.Abs(ScenePanelX);
            var wrong = new List<string>();
            foreach (var side in new[] { ChatPanelSideKind.Opposite, ChatPanelSideKind.Default, ChatPanelSideKind.Opposite })
            {
                ApplySide(scene, side);
                var expected = new Vector2(side == ChatPanelSideKind.Default ? -magnitude : magnitude, y);
                if (scene.Panel.anchoredPosition != expected)
                {
                    wrong.Add(side + ": " + scene.Panel.anchoredPosition + "（期待 " + expected + "）");
                }
            }

            Assert.That(wrong, Is.Empty, "側を当てた後の anchoredPosition（" + situation + "）:\n  " + string.Join("\n  ", wrong));
        }

        private static void ExpectOthersUnchanged(SwingScene swing, List<Dictionary<string, object>> before)
        {
            Assert.That(before.Count, Is.EqualTo(swing.OtherEntries.Count), "ハーネス: ほかの entry の数");
            for (var i = 0; i < before.Count; i++)
            {
                ExpectSameFields(before[i], Snapshot(swing.OtherEntries[i]), before[i].Keys, "チャット画面を追わない entry " + (i + 1));
            }
        }

        /// <summary>names のフィールドが before と after で同じ値であることを確かめる。違うものをすべて集めてから失敗させる。</summary>
        private static void ExpectSameFields(Dictionary<string, object> before, Dictionary<string, object> after, IEnumerable<string> names, string what)
        {
            var checkedNames = names.ToList();
            Assert.That(checkedNames, Is.Not.Empty, "ハーネス: 確かめるフィールドが無い");
            var wrong = checkedNames.Where(name => !Equals(before[name], after[name]))
                .Select(name => name + ": " + Show(before[name]) + " → " + Show(after[name])).ToList();
            Assert.That(wrong, Is.Empty, what + " のフィールドが変わった:\n  " + string.Join("\n  ", wrong));
        }

        private static string Show(object value)
        {
            var vector = value as Vector2?;
            if (vector.HasValue)
            {
                return Show(vector.Value);
            }

            var unityObject = value as Object;
            return value == null || (unityObject is object && unityObject == null) ? "null" : value.ToString();
        }

        /// <summary>SwingFollowEntry のすべてのインスタンスのフィールドの値。</summary>
        private static Dictionary<string, object> Snapshot(object entry)
        {
            var fields = entry.GetType().GetFields(InstanceMembers);
            Assert.That(fields.Select(field => field.Name), Is.SupersetOf(SwingEntryUntouchedFields.Concat(new[] { "baseOffset", "smoothness" })), "ハーネス: SwingFollowEntry のフィールドが想定と違う");
            return fields.ToDictionary(field => field.Name, field => field.GetValue(entry));
        }

        private static Vector2 BaseOffset(object entry)
        {
            return (Vector2)SwingEntryField(entry, "baseOffset");
        }

        private static object SwingEntryField(object entry, string name)
        {
            var field = entry.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "SwingFollowEntry に " + name + " が無い");
            return field.GetValue(entry);
        }

        private static void SetSwingEntryField(object entry, string name, object value)
        {
            var field = entry.GetType().GetField(name, InstanceMembers);
            Assert.That(field, Is.Not.Null, "SwingFollowEntry に " + name + " が無い");
            field.SetValue(entry, value);
        }

        private static void ApplySide(ArrangedScene scene, ChatPanelSideKind side)
        {
            ApplySideMethod().Invoke(scene.Placement, new object[] { side });
        }

        /// <summary>ChatPanelPlacement のインスタンスのメソッド ApplySide(ChatPanelSideKind)（public でも private でもよい）。</summary>
        private static MethodInfo ApplySideMethod()
        {
            var method = GameType("VRMate.ChatPanelPlacement").GetMethod("ApplySide", InstanceMembers, null, new[] { typeof(ChatPanelSideKind) }, null);
            Assert.That(method, Is.Not.Null, "ChatPanelPlacement にインスタンスのメソッド ApplySide(ChatPanelSideKind) が無い");
            return method;
        }
    }
}
