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
    /// ChatPanelPlacement がチャット画面を本家の SwingController の追従から外すことと、チャット画面に側を当てる処理（ApplySide）を確かめる。
    /// SwingController は LateUpdate で毎フレーム、follows の entry ごとに、menuObject の anchoredPosition を
    /// 「Camera.main で投影した頭の骨（targetBone）の位置を親のローカル座標にしたもの ＋ entry.baseOffset」へ smoothness で寄せて上書きし、menuObject が null の entry は飛ばす。
    /// ChatPanelPlacement はチャット画面を見つけたとき、すべての SwingController（コンポーネントが無効なもの・GameObject が非アクティブなものを含む）の follows のうち、
    /// menuObject がチャット画面の entry の menuObject を null にする。ほかの entry と、entry の menuObject のほかのフィールドは書かず、follows を作り直さない。
    /// チャット画面が見つからないときは、どの entry も変えない。
    /// これにより、見つけた後のチャット画面の anchoredPosition を書くのは ChatPanelPlacement の側の切り替えだけになる。
    /// ApplySide(ChatPanelSideKind) は、SwingController の有無によらず anchoredPosition.x を −|見つけたときの anchoredPosition.x|（左）・+|同じ値|（右）にし、y は変えない。
    /// 場面は ChatPanelPlacementTests のシーンと同じ配置に、Humanoid の骨格を持つアバター（Model/VRMModel、AvatarAnimatorReceiver 付き）と、
    /// シーンの ChatMenuPanel の entry と同じ値（smoothness 0.975・yThreshold 95・targetBone Head）の entry を持つ SwingController を足して作り、
    /// SwingController の Awake・LateUpdate と ApplySide は反射で呼ぶ。見つける時点は、SwingController が baseOffset を覚える前と、LateUpdate を 1 回呼んで覚えた後の両方を作る。
    /// 頭の骨は画面の中央から右へずらし、頭に追従する画面が見つけたときの位置から動くようにする。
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

        // 側を当てるたびに挟む LateUpdate の回数
        private const int FramesBetweenSides = 5;

        // 見つけた後に頭の骨を動かす量（ワールド）。x の 0.3 m はキャンバスのローカル座標で約 140
        private static readonly Vector3 HeadMove = new Vector3(0.3f, 0.05f, 0f);

        // SwingFollowEntry のフィールドのうち、ChatPanelPlacement が書かないもの（書いてよいのは menuObject だけ）
        private static readonly string[] SwingEntryUntouchedFields =
        {
            "label", "targetBone", "smoothness", "baseOffset", "hasBaseOffset", "currentPosition", "originalY", "blockYMovement", "yThreshold",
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

        // ---- チャット画面を見つけたとき: SwingController の追従から外す ----

        /// <summary>
        /// チャット画面を見つけたとき、有効な SwingController・コンポーネントが無効な SwingController・GameObject が非アクティブな SwingController のどれでも、
        /// follows のうち menuObject がチャット画面の entry（1 つの follows に 2 つあるものも）は、menuObject が null になる
        /// （follows が null・空の SwingController と null の要素が混ざっていても）。
        /// </summary>
        [Test]
        public void FindingPanel_ClearsChatEntriesOfEveryController()
        {
            // Arrange・Act
            var swing = ArrangeSwing(SwingKind.Mixed);

            // Assert
            Assert.That(swing.ChatEntries.Select(entry => entry.Where), Is.SupersetOf(new[] { "Swing の 3 つ目", "Swing の 5 つ目", "Swing（無効） の 1 つ目", "Swing（非アクティブ） の 2 つ目" }),
                "ハーネス: チャット画面の entry の置き場所");
            ExpectChatEntriesCleared(swing);
        }

        /// <summary>
        /// SwingController が baseOffset を覚える前に見つけたときも、覚えた後に見つけたときも、チャット画面の entry の menuObject は null になる
        /// （チャット画面の entry が 1 つ目の SwingController にあるとき・2 つ目にあるとき・1 つの follows に 2 つあるとき）。
        /// </summary>
        [TestCase(SwingKind.ChatEntry, false)]
        [TestCase(SwingKind.ChatEntry, true)]
        [TestCase(SwingKind.ChatEntryOnSecondController, false)]
        [TestCase(SwingKind.ChatEntryOnSecondController, true)]
        [TestCase(SwingKind.TwoChatEntries, false)]
        public void FindingPanel_ClearsChatEntryBeforeOrAfterLearning(SwingKind kind, bool learnedBeforeFound)
        {
            // Arrange・Act
            var swing = ArrangeSwing(kind, learnedBeforeFound);

            // Assert
            ExpectChatEntriesCleared(swing);
        }

        /// <summary>
        /// チャット画面を見つけても、SwingController の follows は同じリストのままで、entry の数・順・中身（null の要素を含む）は変わらない。
        /// menuObject がほかの GameObject の entry と menuObject がもともと null の entry はどのフィールドも変わらず、
        /// チャット画面の entry も menuObject のほかのフィールド（baseOffset・hasBaseOffset・smoothness・currentPosition・originalY・targetBone・yThreshold・blockYMovement・label）は変わらない。
        /// </summary>
        [TestCase(SwingKind.Mixed, false)]
        [TestCase(SwingKind.ChatEntry, false)]
        [TestCase(SwingKind.ChatEntry, true)]
        [TestCase(SwingKind.TwoChatEntries, false)]
        public void FindingPanel_KeepsFollowsAndOtherFields(SwingKind kind, bool learnedBeforeFound)
        {
            // Arrange・Act
            var swing = ArrangeSwing(kind, learnedBeforeFound);

            // Assert
            Assert.That(swing.OtherEntries, Is.Not.Empty, "ハーネス: チャット画面を追わない entry が無い");
            ExpectFollowsKept(swing);
            var wrong = new List<string>();
            foreach (var entry in swing.OtherEntries)
            {
                wrong.AddRange(ChangedFields(entry.BeforeFound, Snapshot(entry.Entry), entry.BeforeFound.Keys).Select(change => entry.Where + ": " + change));
            }

            foreach (var entry in swing.ChatEntries)
            {
                wrong.AddRange(ChangedFields(entry.BeforeFound, Snapshot(entry.Entry), SwingEntryUntouchedFields).Select(change => entry.Where + "（チャット画面の entry）: " + change));
            }

            Assert.That(wrong, Is.Empty, "見つけた後に変わった entry のフィールド:\n  " + string.Join("\n  ", wrong));
        }

        // ---- 見つけた後: 頭が動いてもチャット画面は動かない ----

        /// <summary>
        /// チャット画面を見つけた後は、頭の骨を動かして SwingController の LateUpdate を何回呼んでも、チャット画面の anchoredPosition は見つけたときの値のまま変わらず、
        /// ほかの画面は今までどおり、動かした頭の骨の位置 ＋ 覚えた baseOffset.x に落ち着く（baseOffset を覚える前に見つけたときも、覚えた後に見つけたときも）。
        /// </summary>
        [TestCase(SwingKind.ChatEntry, false)]
        [TestCase(SwingKind.ChatEntry, true)]
        [TestCase(SwingKind.ChatEntryOnSecondController, false)]
        [TestCase(SwingKind.ChatEntryOnSecondController, true)]
        [TestCase(SwingKind.TwoChatEntries, false)]
        public void AfterFound_PanelStaysWhileOtherPanelFollowsHead(SwingKind kind, bool learnedBeforeFound)
        {
            // Arrange
            var swing = ArrangeSwing(kind, learnedBeforeFound);
            var panel = swing.Scene.Panel;
            var found = swing.FoundAnchored;
            var moved = new List<string>();
            var frames = 0;
            Action<int> watch = _ =>
            {
                frames++;
                var now = panel.anchoredPosition;
                if ((now.x != found.x || now.y != found.y) && moved.Count < 5)
                {
                    moved.Add("見つけてから " + frames + " 回目の LateUpdate の後: " + Show(now));
                }
            };

            swing.Frames(1, watch);
            var other = swing.FollowingOtherEntry();
            Assert.That((bool)SwingEntryField(other.Entry, "hasBaseOffset"), Is.True, "ハーネス: ほかの画面の entry が baseOffset を覚えていない");
            var otherStart = swing.OtherPanel.anchoredPosition.x;

            // Act
            swing.Head.position += HeadMove;
            swing.Frames(SettleFrames, watch);

            // Assert
            Assert.That(moved, Is.Empty, "見つけたときの anchoredPosition " + Show(found) + " から、チャット画面が動いた:\n  " + string.Join("\n  ", moved));
            var expectedOther = swing.HeadLocal().x + BaseOffset(other.Entry).x;
            var otherNow = swing.OtherPanel.anchoredPosition.x;
            Assert.That(Mathf.Abs(otherNow - otherStart), Is.GreaterThan(10f),
                "頭の骨を動かしても、ほかの画面が動いていない（" + otherStart.ToString("R") + " → " + otherNow.ToString("R") + "）");
            Assert.That(Mathf.Abs(otherNow - expectedOther), Is.LessThan(SettleTolerance),
                "ほかの画面の落ち着いた anchoredPosition.x " + otherNow.ToString("R") + " が、頭の位置 ＋ baseOffset.x " + expectedOther.ToString("R") + " と違う");
        }

        // ---- 側を当てる（ApplySide） ----

        /// <summary>ChatPanelPlacement は、側（ChatPanelSideKind）を受けて何も返さない、インスタンスのメソッド ApplySide を持つ。</summary>
        [Test]
        public void ApplySide_IsInstanceMethodTakingSideKind()
        {
            var method = ApplySideMethod();

            Assert.That(method.ReturnType, Is.EqualTo(typeof(void)), "ApplySide の戻り値が void ではない");
        }

        /// <summary>
        /// SwingController にチャット画面の entry があった場面でも（baseOffset を覚える前に見つけたときも、覚えた後に見つけたときも）、
        /// 右・左・右・右・左と当てるたびに、anchoredPosition.x は左で −|見つけたときの x|、右で +|同じ値| になって y は見つけたときのまま、
        /// どの SwingFollowEntry のどのフィールドも変わらない。当てた後に SwingController の LateUpdate を呼んでも、anchoredPosition は当てた値のまま。
        /// </summary>
        [TestCase(SwingKind.ChatEntry, false)]
        [TestCase(SwingKind.ChatEntry, true)]
        [TestCase(SwingKind.ChatEntryOnSecondController, false)]
        [TestCase(SwingKind.ChatEntryOnSecondController, true)]
        [TestCase(SwingKind.TwoChatEntries, false)]
        public void ChatEntryScene_ApplySideWritesOnlyAnchoredSign(SwingKind kind, bool learnedBeforeFound)
        {
            // Arrange
            var swing = ArrangeSwing(kind, learnedBeforeFound);

            // Act・Assert
            ExpectSidesWithoutTouchingEntries(swing, FramesBetweenSides);
        }

        /// <summary>
        /// 無効・非アクティブな SwingController、follows が null・空の SwingController、null の要素が混ざる場面でも、
        /// 右・左・右・右・左と当てるたびに anchoredPosition.x は ±|見つけたときの x| になって y は変わらず、どの SwingFollowEntry のどのフィールドも変わらない。
        /// </summary>
        [Test]
        public void MixedControllers_ApplySideWritesOnlyAnchoredSign()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.Mixed);

            // Act・Assert
            ExpectSidesWithoutTouchingEntries(swing, 0);
        }

        /// <summary>
        /// follows が null の SwingController・follows が空の SwingController しか無いときも、例外を出さずにチャット画面を見つけ、
        /// 右・左・右を当てると anchoredPosition.x を見つけたときの x の絶対値・絶対値の負に書き、y は変えない。
        /// </summary>
        [TestCase(SwingKind.NullFollowsOnly)]
        [TestCase(SwingKind.EmptyFollowsOnly)]
        public void NullOrEmptyFollows_FindsPanelAndWritesAnchoredPositionSign(SwingKind kind)
        {
            // Arrange
            var swing = ArrangeSwing(kind);
            ExpectAllowsMove(false, FarPoints().Take(1), swing.Scene.Filters, "ハーネス: チャット画面を見つけていない（遠くの点で移動を許した）");

            // Act・Assert
            ExpectAnchoredSides(swing.Scene, swing.Scene.Panel.anchoredPosition.y, kind == SwingKind.NullFollowsOnly ? "follows が null" : "follows が空");
        }

        /// <summary>
        /// SwingController が無いときは、右を当てると anchoredPosition.x がシーンの anchoredPosition.x の絶対値に、左を当てると絶対値の負になり、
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
            Assert.That((bool)SwingEntryField(swing.FollowingOtherEntry().Entry, "hasBaseOffset"), Is.True, "ハーネス: ほかの画面の entry が baseOffset を覚えていない");
            var othersBefore = swing.OtherEntries.Select(entry => Snapshot(entry.Entry)).ToList();
            var otherPanelBefore = swing.OtherPanel.anchoredPosition;

            // Act・Assert
            ExpectAnchoredSides(swing.Scene, swing.Scene.Panel.anchoredPosition.y, "ほかの画面の entry しか無い");
            for (var i = 0; i < othersBefore.Count; i++)
            {
                ExpectSameFields(othersBefore[i], Snapshot(swing.OtherEntries[i].Entry), othersBefore[i].Keys, swing.OtherEntries[i].Where);
            }

            Assert.That(swing.OtherPanel.anchoredPosition, Is.EqualTo(otherPanelBefore), "ほかの画面の anchoredPosition が変わった");
        }

        // ---- チャット画面が見つからないとき ----

        /// <summary>
        /// チャット画面が見つからないとき（ChatBot が無い・ChatBot を持つ menu が menuEntries に無い・ChatBot を持つ menu に RectTransform が無い）は、
        /// チャット画面になるはずだった GameObject を menuObject に持つ entry を含めて、SwingController の follows のどの entry のどのフィールドも変わらず、follows も変わらない。
        /// </summary>
        [TestCase(PanelKind.NoChatBot)]
        [TestCase(PanelKind.NotInMenu)]
        [TestCase(PanelKind.NoRectTransform)]
        public void PanelNotFound_LeavesEveryEntry(PanelKind panelKind)
        {
            // Arrange・Act
            var swing = ArrangeSwing(SwingKind.ChatEntry, false, panelKind);

            // Assert
            ExpectAllowsMove(true, FarPoints().Take(1), swing.Scene.Filters, "ハーネス: チャット画面を見つけている（遠くの点で移動を許さない）");
            Assert.That(swing.ChatEntries, Is.Not.Empty, "ハーネス: チャット画面になるはずだった GameObject を menuObject に持つ entry が無い");
            ExpectFollowsKept(swing);
            var wrong = new List<string>();
            foreach (var entry in swing.ChatEntries.Concat(swing.OtherEntries))
            {
                wrong.AddRange(ChangedFields(entry.BeforeFound, Snapshot(entry.Entry), entry.BeforeFound.Keys).Select(change => entry.Where + ": " + change));
            }

            Assert.That(wrong, Is.Empty, "チャット画面が見つからないのに変わった entry のフィールド（" + panelKind + "）:\n  " + string.Join("\n  ", wrong));
        }

        // ---- SwingController の entry に書くもの（ChatPanelPlacement のソース） ----

        /// <summary>
        /// ChatPanelPlacement が SwingFollowEntry のフィールドに書き込むのは menuObject だけで、書く値は null だけ。
        /// label・targetBone・smoothness・baseOffset（その x・y を含む）・hasBaseOffset・currentPosition・originalY・blockYMovement・yThreshold には、
        /// 代入・複合代入・増減・ref/out 渡しをしない。
        /// </summary>
        [Test]
        public void Placement_WritesOnlyNullMenuObjectToSwingFollowEntries()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));
            var names = string.Join("|", SwingEntryUntouchedFields);
            const string assign = @"(?:=(?![=>])|\+=|-=|\*=|/=|%=|\|=|&=|\^=|\+\+|--)";

            // entry のフィールドはメンバーアクセス（entry.name、entry.name.x）で書く。ChatPanelPlacement 自身のフィールドやローカル変数が同じ名前でも数えない
            var writes = new Regex(@"\.@?(?:" + names + @")(?:\.@?\w+)*" + assign).Matches(code).Cast<Match>()
                .Concat(new Regex(@"(?:\+\+|--)(?:[\w@]+\.)+@?(?:" + names + @")(?:\.@?\w+)*(?!\w)").Matches(code).Cast<Match>())
                .Concat(new Regex(@"(?<![\w@])(?:ref|out) (?:[\w@]+\.)+@?(?:" + names + @"|menuObject)(?:\.@?\w+)*(?!\w)").Matches(code).Cast<Match>())
                .Select(m => m.Value + " … " + Around(code, m.Index)).ToList();
            var menuObject = new Regex(@"\.@?menuObject(=(?![=>])|\?\?=)([^;,)}]*)").Matches(code).Cast<Match>().ToList();
            var notNull = menuObject.Where(m => m.Groups[1].Value != "=" || m.Groups[2].Value != "null").Select(m => m.Value + " … " + Around(code, m.Index)).ToList();

            Assert.That(writes, Is.Empty, "SwingFollowEntry の menuObject 以外のフィールドに書き込んでいる:\n  " + string.Join("\n  ", writes));
            Assert.That(menuObject, Is.Not.Empty, "SwingFollowEntry の menuObject に書き込んでいない");
            Assert.That(notNull, Is.Empty, "SwingFollowEntry の menuObject に null 以外を書き込んでいる:\n  " + string.Join("\n  ", notNull));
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

        /// <summary>SwingController の置き方。entry は、ほかの画面の entry・menuObject の無い entry・チャット画面の entry・null の要素の組み合わせ。</summary>
        public enum SwingKind
        {
            /// <summary>1 つの SwingController の follows に、ほかの画面の entry・menuObject の無い entry・チャット画面の entry がこの順にある（シーンと同じ形）。</summary>
            ChatEntry,

            /// <summary>1 つの SwingController の follows に、ほかの画面の entry と menuObject の無い entry だけがある。</summary>
            OtherEntriesOnly,

            /// <summary>1 つ目の SwingController の follows にほかの画面の entry と menuObject の無い entry、2 つ目にチャット画面の entry がある。</summary>
            ChatEntryOnSecondController,

            /// <summary>
            /// 1 つの SwingController の follows に、ほかの画面の entry・チャット画面の entry・menuObject の無い entry・チャット画面の entry がこの順にある。
            /// 見つける前に覚えさせると 2 つの entry がそれぞれチャット画面を動かし、シーンの位置から外れるので、覚える前に見つける場面にだけ使う。
            /// </summary>
            TwoChatEntries,

            /// <summary>
            /// 有効な SwingController（ほかの画面・null・チャット画面・menuObject の無い entry・チャット画面）、コンポーネントが無効な SwingController（チャット画面・ほかの画面）、
            /// GameObject が非アクティブな SwingController（ほかの画面・チャット画面）、follows が null の SwingController、follows が空の SwingController がある。
            /// null の要素があるので、LateUpdate は呼ばない。
            /// </summary>
            Mixed,

            /// <summary>follows が null の SwingController だけがある。</summary>
            NullFollowsOnly,

            /// <summary>follows が空の SwingController だけがある。</summary>
            EmptyFollowsOnly,
        }

        /// <summary>チャット画面が見つかるか、見つからないならどうして見つからないか。</summary>
        public enum PanelKind
        {
            /// <summary>シーンと同じ形で見つかる。</summary>
            Found,

            /// <summary>ChatBot も MenuActions も無い（チャット画面になるはずだった ChatMenuPanel だけがある）。</summary>
            NoChatBot,

            /// <summary>ChatBot はあるが、それを子孫に持つ menu が menuEntries に無い。</summary>
            NotInMenu,

            /// <summary>ChatBot を子孫に持つ menu が menuEntries にあるが、menu が RectTransform を持たない。</summary>
            NoRectTransform,
        }

        /// <summary>SwingController の follows にある entry と、その置き場所・見つける直前のフィールドの値。</summary>
        private sealed class SwingEntryRef
        {
            public string Where { get; set; }

            public object Entry { get; set; }

            /// <summary>LateUpdate が呼ばれる SwingController（有効・アクティブ）の entry か。</summary>
            public bool Runs { get; set; }

            public Dictionary<string, object> BeforeFound { get; set; }
        }

        /// <summary>作った SwingController と、見つける直前の follows（リストそのものと要素の並び）。</summary>
        private sealed class SwingControllerState
        {
            public string Name { get; set; }

            public Component Controller { get; set; }

            /// <summary>Unity が LateUpdate を呼ぶ（有効・アクティブで follows が null でない）か。</summary>
            public bool Runs { get; set; }

            public IList Follows { get; set; }

            public List<object> Items { get; set; }
        }

        /// <summary>SwingController を足した場面。</summary>
        private sealed class SwingScene
        {
            public ArrangedScene Scene { get; set; }

            public List<SwingControllerState> Controllers { get; } = new List<SwingControllerState>();

            /// <summary>チャット画面（見つからない場面では、チャット画面になるはずだった GameObject）を menuObject に持っていた entry。</summary>
            public List<SwingEntryRef> ChatEntries { get; } = new List<SwingEntryRef>();

            /// <summary>チャット画面を追わない entry（ほかの画面の entry、menuObject の無い entry）。</summary>
            public List<SwingEntryRef> OtherEntries { get; } = new List<SwingEntryRef>();

            /// <summary>チャット画面（見つからない場面では、チャット画面になるはずだった GameObject）。</summary>
            public GameObject ChatTarget { get; set; }

            /// <summary>ほかの画面（チャットのキャンバスの子）。</summary>
            public RectTransform OtherPanel { get; set; }

            public Transform Head { get; set; }

            /// <summary>ChatPanelPlacement がチャット画面を見つけた直後の anchoredPosition（見つからない場面では使わない）。</summary>
            public Vector2 FoundAnchored { get; set; }

            /// <summary>LateUpdate が呼ばれる SwingController の LateUpdate を、作った順に count 回呼ぶ。afterFrame には何回目かを渡す。</summary>
            public void Frames(int count, Action<int> afterFrame = null)
            {
                var running = Controllers.Where(state => state.Runs).ToList();
                foreach (var state in running)
                {
                    Assert.That(SwingFollows(state.Controller).Cast<object>().Any(item => item == null), Is.False,"ハーネス: " + state.Name + " の follows に null の要素があり、LateUpdate を呼べない");
                }

                for (var i = 0; i < count; i++)
                {
                    foreach (var state in running)
                    {
                        SendMessages(state.Controller, "LateUpdate");
                    }

                    afterFrame?.Invoke(i + 1);
                }
            }

            /// <summary>LateUpdate が呼ばれる SwingController にある、ほかの画面の entry（最初のもの）。</summary>
            public SwingEntryRef FollowingOtherEntry()
            {
                var entry = OtherEntries.FirstOrDefault(other => other.Runs && SwingEntryField(other.Entry, "menuObject") as GameObject == OtherPanel.gameObject);
                Assert.That(entry, Is.Not.Null, "ハーネス: LateUpdate が呼ばれる SwingController に、ほかの画面の entry が無い");
                return entry;
            }

            /// <summary>すべての entry（null の要素を除く）の、今のフィールドの値。</summary>
            public List<Dictionary<string, object>> SnapshotAll()
            {
                return AllEntries().Select(entry => Snapshot(entry.Entry)).ToList();
            }

            public List<SwingEntryRef> AllEntries()
            {
                return ChatEntries.Concat(OtherEntries).ToList();
            }

            /// <summary>頭の骨の位置を、ほかの画面の親（チャットのキャンバス）のローカル座標にしたもの（SwingController と同じ求め方）。</summary>
            public Vector2 HeadLocal()
            {
                Vector2 local;
                var parent = (RectTransform)OtherPanel.parent;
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
        /// SwingController の Awake を呼んでから ChatPanelPlacement に探させる。learnedBeforeFound なら、探させる前に LateUpdate を 1 回呼んで baseOffset を覚えさせる。
        /// 探させる直前の follows と entry のフィールドの値を覚えておく。
        /// </summary>
        private SwingScene ArrangeSwing(SwingKind kind, bool learnedBeforeFound = false, PanelKind panelKind = PanelKind.Found)
        {
            RequireNoSwingController();
            var swing = new SwingScene();
            var chat = panelKind == PanelKind.Found ? ChatKind.InMenu : panelKind == PanelKind.NotInMenu ? ChatKind.NotInMenu : ChatKind.None;
            swing.Scene = ArrangeScene(new SceneSpec
            {
                Chat = chat,
                BeforePlacement = scene =>
                {
                    swing.Scene = scene;
                    swing.Head = AddHumanoid(scene);
                    var canvas = scene.ChatCanvas != null ? scene.ChatCanvas : NewCanvas(scene);
                    swing.OtherPanel = NewRect("SettingsMenuPanel", canvas.transform, 300f, 50f, 200f, 200f);
                    swing.ChatTarget = panelKind == PanelKind.Found || panelKind == PanelKind.NotInMenu ? scene.Panel.gameObject
                        : panelKind == PanelKind.NoChatBot ? NewRect("ChatMenuPanel", canvas.transform, ScenePanelX, -70f, 550f, 600f).gameObject
                        : NewMenuWithoutRect();

                    AddSwingControllers(swing, kind);
                    foreach (var state in swing.Controllers)
                    {
                        SendMessages(state.Controller, "Awake");
                    }

                    if (learnedBeforeFound)
                    {
                        Canvas.ForceUpdateCanvases();
                        swing.Frames(1);
                        var learning = swing.ChatEntries.Where(entry => entry.Runs).ToList();
                        Assert.That(learning, Is.Not.Empty, "ハーネス: LateUpdate が呼ばれる SwingController にチャット画面の entry が無い");
                        Assert.That(learning.All(entry => (bool)SwingEntryField(entry.Entry, "hasBaseOffset")), Is.True, "ハーネス: 見つける前に LateUpdate を呼んでも baseOffset を覚えない");
                    }

                    foreach (var state in swing.Controllers)
                    {
                        state.Follows = SwingFollows(state.Controller);
                        state.Items = state.Follows == null ? null : state.Follows.Cast<object>().ToList();
                    }

                    foreach (var entry in swing.AllEntries())
                    {
                        entry.BeforeFound = Snapshot(entry.Entry);
                    }
                },
            });

            if (panelKind == PanelKind.Found)
            {
                swing.FoundAnchored = swing.Scene.Panel.anchoredPosition;
            }

            RequireSwingArranged(swing, panelKind, learnedBeforeFound);
            return swing;
        }

        /// <summary>kind の形で SwingController を作り、entry を ChatEntries・OtherEntries に振り分ける。</summary>
        private void AddSwingControllers(SwingScene swing, SwingKind kind)
        {
            // O: ほかの画面の entry、E: menuObject の無い entry、C: チャット画面の entry、N: null の要素。entries が null なら follows を null にする
            var specs = new List<(string name, string entries, bool enabled, bool active)>();
            switch (kind)
            {
                case SwingKind.ChatEntry:
                    specs.Add(("Swing", "OEC", true, true));
                    break;
                case SwingKind.OtherEntriesOnly:
                    specs.Add(("Swing", "OE", true, true));
                    break;
                case SwingKind.ChatEntryOnSecondController:
                    specs.Add(("Swing", "OE", true, true));
                    specs.Add(("Swing 2", "C", true, true));
                    break;
                case SwingKind.TwoChatEntries:
                    specs.Add(("Swing", "OCEC", true, true));
                    break;
                case SwingKind.Mixed:
                    specs.Add(("Swing", "ONCEC", true, true));
                    specs.Add(("Swing（無効）", "CO", false, true));
                    specs.Add(("Swing（非アクティブ）", "OC", true, false));
                    specs.Add(("Swing（follows が null）", null, true, true));
                    specs.Add(("Swing（follows が空）", "", true, true));
                    break;
                case SwingKind.NullFollowsOnly:
                    specs.Add(("Swing", null, true, true));
                    break;
                case SwingKind.EmptyFollowsOnly:
                    specs.Add(("Swing", "", true, true));
                    break;
            }

            var ordinals = new[] { "1 つ目", "2 つ目", "3 つ目", "4 つ目", "5 つ目", "6 つ目" };
            foreach (var spec in specs)
            {
                var type = GameType("SwingController");
                var controller = NewObject(spec.name).AddComponent(type);
                var field = type.GetField("follows");
                var runs = spec.enabled && spec.active && spec.entries != null;
                if (spec.entries == null)
                {
                    field.SetValue(controller, null);
                }
                else
                {
                    var follows = field.GetValue(controller) as IList;
                    Assert.That(follows, Is.Not.Null, "ハーネス: SwingController.follows を読めない");
                    for (var i = 0; i < spec.entries.Length; i++)
                    {
                        var code = spec.entries[i];
                        var entry = code == 'N' ? null : NewSwingEntry(code == 'O' ? swing.OtherPanel.gameObject : code == 'C' ? swing.ChatTarget : null);
                        follows.Add(entry);
                        if (entry == null)
                        {
                            continue;
                        }

                        var reference = new SwingEntryRef { Where = spec.name + " の " + ordinals[i], Entry = entry, Runs = runs };
                        (code == 'C' ? swing.ChatEntries : swing.OtherEntries).Add(reference);
                    }
                }

                ((Behaviour)controller).enabled = spec.enabled;
                controller.gameObject.SetActive(spec.active);
                swing.Controllers.Add(new SwingControllerState { Name = spec.name, Controller = controller, Runs = runs });
            }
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

        /// <summary>チャットのキャンバスが無い場面で、ほかの画面を置くキャンバス（Screen Space Camera）を作る。</summary>
        private Canvas NewCanvas(ArrangedScene scene)
        {
            var canvas = NewObject("Settings Canvas").AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = scene.View;
            canvas.planeDistance = 0.25f;
            return canvas;
        }

        /// <summary>
        /// RectTransform を持たない menu（ChatMenuPanel）の子に ChatBot を置き、その menu を menuEntries に持つ MenuActions を作って、menu を返す。
        /// </summary>
        private GameObject NewMenuWithoutRect()
        {
            var menu = NewObject("ChatMenuPanel");
            var chatRoot = new GameObject("Chat");
            chatRoot.transform.SetParent(menu.transform, false);
            chatRoot.AddComponent(GameType("LLMUnitySamples.ChatBot"));

            var entryType = GameType("MenuEntry");
            var entry = Activator.CreateInstance(entryType);
            entryType.GetField("menu").SetValue(entry, menu);
            var actionsType = GameType("MenuActions");
            var actions = NewObject("MenuActions").AddComponent(actionsType);
            var entries = actionsType.GetField("menuEntries").GetValue(actions) as IList;
            Assert.That(entries, Is.Not.Null, "ハーネス: MenuActions.menuEntries を読めない");
            entries.Add(entry);

            Assert.That(menu.transform is RectTransform, Is.False, "ハーネス: menu が RectTransform を持つ");
            return menu;
        }

        /// <summary>
        /// シーンの ChatMenuPanel の entry と同じ値（label Chat・targetBone Head・smoothness 0.975・yThreshold 95）で、menuObject を追う entry を作る。
        /// </summary>
        private static object NewSwingEntry(GameObject menuObject)
        {
            var type = GameType("SwingFollowEntry");
            var entry = Activator.CreateInstance(type);
            SetSwingEntryField(entry, "label", "Chat");
            SetSwingEntryField(entry, "menuObject", menuObject);
            SetSwingEntryField(entry, "targetBone", HumanBodyBones.Head);
            SetSwingEntryField(entry, "smoothness", SceneSwingSmoothness);
            SetSwingEntryField(entry, "yThreshold", SceneSwingYThreshold);
            return entry;
        }

        private static IList SwingFollows(Component controller)
        {
            return controller.GetType().GetField("follows").GetValue(controller) as IList;
        }

        /// <summary>
        /// 作った場面で、SwingController がアバターの頭の骨を追える形であることと、頭の骨が画面の中央から外れていること、
        /// チャット画面が見つかる場面ではチャット画面がシーンの位置にあることを確かめる。
        /// </summary>
        private static void RequireSwingArranged(SwingScene swing, PanelKind panelKind, bool learnedBeforeFound)
        {
            var scene = swing.Scene;
            Assert.That(scene.Placement, Is.Not.Null, "ハーネス: ChatPanelPlacement が無い");
            Assert.That(swing.Controllers, Is.Not.Empty, "ハーネス: SwingController が無い");
            Assert.That(scene.Animator.GetBoneTransform(HumanBodyBones.Head) == swing.Head, Is.True, "ハーネス: Animator.GetBoneTransform(Head) が作った頭の骨ではない");
            Assert.That(scene.Model.transform.childCount > 0 && scene.Model.transform.GetChild(0) == scene.Avatar && scene.Avatar.gameObject.activeInHierarchy, Is.True,
                "ハーネス: Model の最初の子がアクティブなアバターではない");
            Assert.That(Mathf.Abs(swing.Head.position.x - HeadWorldX) < 1e-5f, Is.True, "ハーネス: 頭の骨のワールドの x が " + HeadWorldX + " ではない: " + swing.Head.position.x);
            Assert.That(swing.ChatTarget, Is.Not.Null, "ハーネス: チャット画面（になるはずだった GameObject）が無い");
            Assert.That(swing.AllEntries().All(entry => entry.BeforeFound != null), Is.True, "ハーネス: 見つける直前の entry のフィールドを覚えていない");

            if (panelKind != PanelKind.Found)
            {
                return;
            }

            var expectedHeadX = HeadWorldX * scene.Layout.Height / (2f * scene.Layout.OrthographicSize);
            var head = swing.HeadLocal();
            Assert.That(Mathf.Abs(head.x - expectedHeadX), Is.LessThan(0.5f), "ハーネス: 頭の骨のキャンバスのローカルの x " + head.x.ToString("R") + " が " + expectedHeadX.ToString("R") + " と違う");

            // 見つける前に覚えさせた場面でも、1 回の LateUpdate で x はほとんど動かない（y は yThreshold 95 で頭へ少し寄る）
            var tolerance = learnedBeforeFound ? 0.01f : 0f;
            Assert.That(Mathf.Abs(swing.FoundAnchored.x - ScenePanelX), Is.LessThanOrEqualTo(tolerance),
                "ハーネス: 見つけたときのチャット画面の anchoredPosition.x " + swing.FoundAnchored.x.ToString("R") + " がシーンの " + ScenePanelX + " と違う");
            if (learnedBeforeFound)
            {
                Assert.That(swing.ChatEntries.Where(entry => entry.Runs).All(entry => (bool)entry.BeforeFound["hasBaseOffset"]), Is.True, "ハーネス: 見つける直前にチャット画面の entry が baseOffset を覚えていない");
            }
            else
            {
                Assert.That(swing.AllEntries().All(entry => !(bool)entry.BeforeFound["hasBaseOffset"]), Is.True, "ハーネス: 見つける前に baseOffset を覚えた entry がある");
            }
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

        /// <summary>チャット画面の entry がすべて、menuObject が null になったことを確かめる。</summary>
        private static void ExpectChatEntriesCleared(SwingScene swing)
        {
            Assert.That(swing.ChatEntries, Is.Not.Empty, "ハーネス: チャット画面の entry が無い");
            var left = swing.ChatEntries.Where(entry => SwingEntryField(entry.Entry, "menuObject") as GameObject != null)
                .Select(entry => entry.Where + ": " + Show(SwingEntryField(entry.Entry, "menuObject"))).ToList();
            Assert.That(left, Is.Empty, "チャット画面を見つけた後も menuObject が null でないチャット画面の entry:\n  " + string.Join("\n  ", left));
        }

        /// <summary>SwingController の follows が見つける直前と同じリストで、要素の数・順・中身（参照）も同じであることを確かめる。</summary>
        private static void ExpectFollowsKept(SwingScene swing)
        {
            var wrong = new List<string>();
            foreach (var state in swing.Controllers)
            {
                var now = SwingFollows(state.Controller);
                if (!ReferenceEquals(now, state.Follows))
                {
                    wrong.Add(state.Name + ": follows が別のリストになった");
                    continue;
                }

                if (now == null)
                {
                    continue;
                }

                var items = now.Cast<object>().ToList();
                if (items.Count != state.Items.Count)
                {
                    wrong.Add(state.Name + ": entry の数 " + state.Items.Count + " → " + items.Count);
                    continue;
                }

                for (var i = 0; i < items.Count; i++)
                {
                    if (!ReferenceEquals(items[i], state.Items[i]))
                    {
                        wrong.Add(state.Name + ": " + (i + 1) + " つ目の要素が別のものになった");
                    }
                }
            }

            Assert.That(wrong, Is.Empty, "見つけた後に変わった follows:\n  " + string.Join("\n  ", wrong));
        }

        /// <summary>
        /// 右・左・右・右・左を当て、そのたびに anchoredPosition が (±|見つけたときの x|, 見つけたときの y) になり、どの entry のフィールドも変わらないことを確かめる。
        /// frames が 0 でなければ、当てるたびに LateUpdate を frames 回呼び、その後も anchoredPosition が当てた値のままであることを確かめる。
        /// </summary>
        private static void ExpectSidesWithoutTouchingEntries(SwingScene swing, int frames)
        {
            var panel = swing.Scene.Panel;
            var found = swing.FoundAnchored;
            var magnitude = Mathf.Abs(found.x);
            Assert.That(magnitude, Is.GreaterThan(100f), "ハーネス: 見つけたときの anchoredPosition.x が中央に近すぎて、左右を見分けられない");
            Assert.That(swing.AllEntries(), Is.Not.Empty, "ハーネス: entry が無い");
            var sides = new[] { ChatPanelSideKind.Opposite, ChatPanelSideKind.Default, ChatPanelSideKind.Opposite, ChatPanelSideKind.Opposite, ChatPanelSideKind.Default };

            var positions = new List<string>();
            var fields = new List<string>();
            for (var i = 0; i < sides.Length; i++)
            {
                var expected = new Vector2(sides[i] == ChatPanelSideKind.Default ? -magnitude : magnitude, found.y);
                var before = swing.SnapshotAll();

                ApplySide(swing.Scene, sides[i]);

                var label = (i + 1) + " 回目（" + sides[i] + "）";
                var applied = panel.anchoredPosition;
                if (applied.x != expected.x || applied.y != expected.y)
                {
                    positions.Add(label + "を当てた後: " + Show(applied) + "（期待 " + Show(expected) + "）");
                }

                var after = swing.SnapshotAll();
                var entries = swing.AllEntries();
                for (var e = 0; e < entries.Count; e++)
                {
                    fields.AddRange(ChangedFields(before[e], after[e], before[e].Keys).Select(change => label + "を当てて " + entries[e].Where + ": " + change));
                }

                if (frames > 0)
                {
                    swing.Frames(frames);
                    var later = panel.anchoredPosition;
                    if (later.x != applied.x || later.y != applied.y)
                    {
                        positions.Add(label + "を当てて LateUpdate を " + frames + " 回呼んだ後: " + Show(later) + "（当てた直後 " + Show(applied) + "）");
                    }
                }
            }

            Assert.That(positions, Is.Empty, "側を当てた後のチャット画面の anchoredPosition:\n  " + string.Join("\n  ", positions));
            Assert.That(fields, Is.Empty, "側を当てて変わった SwingFollowEntry のフィールド:\n  " + string.Join("\n  ", fields));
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

        /// <summary>names のフィールドのうち、before と after で値が違うもの（「名前: 前 → 後」）。</summary>
        private static List<string> ChangedFields(Dictionary<string, object> before, Dictionary<string, object> after, IEnumerable<string> names)
        {
            var checkedNames = names.ToList();
            Assert.That(checkedNames, Is.Not.Empty, "ハーネス: 確かめるフィールドが無い");
            return checkedNames.Where(name => !Equals(before[name], after[name]))
                .Select(name => name + ": " + Show(before[name]) + " → " + Show(after[name])).ToList();
        }

        /// <summary>names のフィールドが before と after で同じ値であることを確かめる。違うものをすべて集めてから失敗させる。</summary>
        private static void ExpectSameFields(Dictionary<string, object> before, Dictionary<string, object> after, IEnumerable<string> names, string what)
        {
            var wrong = ChangedFields(before, after, names);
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
            return value == null || (unityObject is object && unityObject == null) ? "null" : unityObject is object ? unityObject.name : value.ToString();
        }

        /// <summary>SwingFollowEntry のすべてのインスタンスのフィールドの値。</summary>
        private static Dictionary<string, object> Snapshot(object entry)
        {
            var fields = entry.GetType().GetFields(InstanceMembers);
            Assert.That(fields.Select(field => field.Name), Is.SupersetOf(SwingEntryUntouchedFields.Concat(new[] { "menuObject" })), "ハーネス: SwingFollowEntry のフィールドが想定と違う");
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
