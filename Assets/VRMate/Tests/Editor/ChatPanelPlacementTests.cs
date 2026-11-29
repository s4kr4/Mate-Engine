using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// チャット画面を開いたままアバターを動かせるようにする部品（ChatPanelPlacement、Assembly-CSharp）と、本家のファイルに足す条件を確かめる。
    /// ChatPanelPlacement.AllowsMoveAt(画面の点) は、移動の操作（ドラッグの開始・ホイールでの拡大縮小）をその点で始めてよいかを返す。
    /// チャット画面が見つからない・閉じているときは、どの点でも true（今までどおりどこでも移動できる）。
    /// 開いているときは、点がアバターの体の画面上の矩形の中（縁を含む）のときだけ true。体の矩形は、Model という名前の GameObject の BoxCollider の箱
    /// （local の center・size）を、アバター（AvatarLocator.FindAnimator() の Animator の Transform）の localScale で各軸に掛けて Model の原点を中心に伸び縮みさせ、
    /// Model の Transform でワールドへ移し、8 隅を Camera.main.WorldToScreenPoint で投影した外接矩形（Unity の画面座標、左下原点）。
    /// レンダラーの bounds は使わない（レンダラーが有っても無くても、無効でも結果は変わらない）。チャットがどう描かれていても、体の矩形の外なら false。
    /// 開いていて、点が NaN・無限大のとき、Model・その BoxCollider・アバター・Camera.main が無いとき、BoxCollider が無効なとき、隅がカメラの後ろに出るときは false。
    /// 移動用の UI（UniWindowMoveHandle）に足す ICanvasRaycastFilter の部品は、同じ点で AllowsMoveAt と同じ結果を返す。
    /// 本家の AvatarAnimatorController は、AllowsMoveAt が true の点でだけ左クリックでドラッグの姿勢を始め、
    /// AvatarScaleController は、AllowsMoveAt が true の点でだけホイールで拡大縮小する。どちらも MenuActions.IsMovementBlocked() で止まるのは今どおり。
    /// VRMateBootstrap は起動時に ChatPanelPlacement を足す。ChatPanelPlacement が MenuEntry に書き込むのは blockMovement の false だけで、
    /// 手の追従・反応・ちびモードを止める設定（blockHandTracking・blockReaction・blockChibiMode）は変えず、MenuEntry を作り直したり外したりしない。
    /// どちら側に出すかは ChatPanelSide.Choose に決めさせる。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取って反射で呼び、コードの形はソースファイルを読んで、コメントと文字列リテラルの中身を除いて調べる。
    /// 空白・改行・this. の違いは同じ形として扱う。
    /// 見つかっている状態は、シーンと同じ形の階層（MenuActions の menuEntries にある menu の子孫に ChatBot）と、
    /// BoxCollider を持つ Model の子に Animator を持つアバター（Model/VRMModel、大きさは VRMModel の localScale）、MainCamera タグの正射影のカメラを作り、
    /// EditMode では呼ばれない Unity のメッセージ（Awake・OnEnable・Start・Update）を反射で呼んで ChatPanelPlacement に探させて作る。
    /// 場面の既定は Mate Engine Main.unity と同じ配置（カメラ (0, 0.27, -3.27)・正射影 size 1.1、Model (0, -0.8, 0)・Y 軸 180 度、箱 size (0.5, 2, 1)・center (0, 0.7, 0)、
    /// Screen Space Camera のキャンバスと参照解像度 1536×1024 の CanvasScaler、ChatMenuPanel 550×600・scale 0.8・anchoredPosition (-368, -70)）で、
    /// 1536×1024 の画面は、カメラの targetTexture に当てた 1536×1024 の RenderTexture で表す。
    /// </summary>
    public partial class ChatPanelPlacementTests
    {
        private const string AnimatorRelativePath = "MATE ENGINE - Scripts/AvatarHandlers/AvatarAnimatorController.cs";

        // テストからの差し替え用。検査の検出力を AvatarAnimatorController.cs を書き換えずに確かめるため、別のソースファイルを指せる
        private const string AnimatorOverrideVariable = "VRMATE_TEST_AVATAR_ANIMATOR_SOURCE";

        private const string ScaleRelativePath = "MATE ENGINE - Scripts/Settings/AvatarScaleController.cs";

        // テストからの差し替え用。検査の検出力を AvatarScaleController.cs を書き換えずに確かめるため、別のソースファイルを指せる
        private const string ScaleOverrideVariable = "VRMATE_TEST_AVATAR_SCALE_SOURCE";

        private const string BootstrapRelativePath = "VRMate/Runtime/VRMateBootstrap.cs";

        // テストからの差し替え用。ChatBotReplyTextTests と同じ変数で、VRMateBootstrap.cs を書き換えずに別のソースファイルを指せる
        private const string BootstrapOverrideVariable = "VRMATE_TEST_BOOTSTRAP_SOURCE";

        private const string PlacementRelativePath = "VRMate/Runtime/ChatPanelPlacement.cs";

        // テストからの差し替え用。検査の検出力を ChatPanelPlacement.cs を書き換えずに確かめるため、別のソースファイルを指せる
        private const string PlacementOverrideVariable = "VRMATE_TEST_CHAT_PANEL_PLACEMENT_SOURCE";

        /// <summary>ChatPanelPlacement.AllowsMoveAt(Input.mousePosition) の呼び出し（空白を詰めた形）。名前付き引数と Vector2 へのキャストも受け付ける。</summary>
        private static readonly Regex AllowsMoveAtCall = new Regex(
            @"^(?:global::)?(?:VRMate\.)?ChatPanelPlacement\.AllowsMoveAt\((?:@?[A-Za-z_]\w*:)?(?:\((?:UnityEngine\.)?Vector2\))?(?:UnityEngine\.)?Input\.mousePosition\)$");

        private static readonly Regex MovementBlockedCall = new Regex(@"^(?:global::)?MenuActions\.IsMovementBlocked\(\)$");

        private static readonly Regex LeftButtonDownCall = new Regex(@"^(?:UnityEngine\.)?Input\.GetMouseButtonDown\(0\)$");

        private static readonly Regex StartDragging = new Regex(@"(?<![\w.@])@?SetDragging\((?:value:)?true\)");

        private static readonly Regex TargetSizeWrite = new Regex(@"(?<![\w.@])@?targetSize(?:=(?!=)|\+=|-=|\*=|/=)");

        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // 体の矩形の縁から内側・外側にずらす量（画面の画素）。体の矩形はこの何倍も大きいことをハーネスで確かめる
        private const float EdgeMargin = 2f;

        // 体の矩形のちょうど縁の上の点を確かめる場面で、縁から内側・外側にずらす量（画面の画素）
        private const float HalfPixel = 0.5f;

        // シーンと同じ配置で、チャットの点と体の矩形のあいだに少なくともあける画素。これより近いと、浮動小数の誤差や配置の誤差で内外が揺れうる
        private const float ChatGap = 10f;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();
        private readonly List<Component> _placements = new List<Component>();
        private readonly List<Camera> _disabledCameras = new List<Camera>();

        [TearDown]
        public void DestroyCreatedObjects()
        {
            // EditMode では OnDestroy が呼ばれないことがあるので、static に残った参照を外してから壊す
            foreach (var placement in _placements)
            {
                if (placement != null)
                {
                    SendMessages(placement, "OnDisable", "OnDestroy");
                }
            }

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

            foreach (var camera in _disabledCameras)
            {
                if (camera != null)
                {
                    camera.enabled = true;
                }
            }

            _placements.Clear();
            _created.Clear();
            _assets.Clear();
            _disabledCameras.Clear();
        }

        // ---- アバターのドラッグ（AvatarAnimatorController） ----

        /// <summary>
        /// アバターの Update は、左クリック（Input.GetMouseButtonDown(0)）でドラッグの姿勢を始める if の条件に、
        /// その点で移動を始めてよいこと（ChatPanelPlacement.AllowsMoveAt(Input.mousePosition)、否定なし）を一番外側の AND の項として含め、
        /// ドラッグの姿勢（SetDragging(true)）はその if の中でだけ始める。
        /// </summary>
        [Test]
        public void AvatarAnimatorUpdate_StartsDraggingOnlyWhereMoveIsAllowed()
        {
            var update = Squash(FindVoidMethodBody(ClassBody(ReadCode(AnimatorOverrideVariable, AnimatorRelativePath, "AvatarAnimatorController"), "AvatarAnimatorController"), "Update"));

            var clicks = IfStatements(update).Where(statement => statement.Condition.Contains("GetMouseButtonDown(0)")).ToList();
            Assert.That(clicks, Is.Not.Empty, "Update に Input.GetMouseButtonDown(0) を条件に持つ if が無い:\n  " + update);
            var unguarded = clicks.Where(statement => !IsLeftClickWhereAllowed(statement.Condition)).Select(statement => "if(" + statement.Condition + ")").ToList();
            Assert.That(unguarded, Is.Empty, "左クリックの if の条件に ChatPanelPlacement.AllowsMoveAt(Input.mousePosition) が AND で入っていない:\n  " + string.Join("\n  ", unguarded));

            var guarded = clicks.Where(statement => IsLeftClickWhereAllowed(statement.Condition)).ToList();
            var starts = StartDragging.Matches(update).Cast<Match>().ToList();
            Assert.That(starts, Is.Not.Empty, "Update で SetDragging(true) を呼んでいない:\n  " + update);
            var outside = starts.Where(start => !guarded.Any(statement => statement.BodyStart <= start.Index && start.Index < statement.BodyEnd)).ToList();
            Assert.That(outside, Is.Empty, "移動を始めてよい点かを確かめる if の外で SetDragging(true) を呼んでいる:\n  " + update);
        }

        /// <summary>アバターの Update は、今どおり MenuActions.IsMovementBlocked() のときに、左クリックの判定より前で return する。</summary>
        [Test]
        public void AvatarAnimatorUpdate_StillReturnsWhileMovementIsBlocked()
        {
            var update = Squash(FindVoidMethodBody(ClassBody(ReadCode(AnimatorOverrideVariable, AnimatorRelativePath, "AvatarAnimatorController"), "AvatarAnimatorController"), "Update"));
            var firstClick = IfStatements(update).Where(statement => statement.Condition.Contains("GetMouseButtonDown(0)")).Select(statement => statement.Start).DefaultIfEmpty(-1).Min();
            Assert.That(firstClick, Is.GreaterThanOrEqualTo(0), "Update に Input.GetMouseButtonDown(0) を条件に持つ if が無い:\n  " + update);

            var blocked = TopLevelReturnIfs(update).Where(statement => statement.Start < firstClick && Disjuncts(statement.Condition).Any(operand => MovementBlockedCall.IsMatch(operand))).ToList();

            Assert.That(blocked, Is.Not.Empty, "左クリックの判定より前に、MenuActions.IsMovementBlocked() で return する if が無い:\n  " + update);
        }

        // ---- ホイールでの拡大縮小（AvatarScaleController） ----

        /// <summary>
        /// 拡大縮小の Update は、移動を始めてよい点でだけ、ホイールで目標の大きさ（targetSize）を変える。
        /// targetSize を書くすべての文について、その前に同じブロックの中で !ChatPanelPlacement.AllowsMoveAt(Input.mousePosition) なら return するか、
        /// その文を囲む if の条件に ChatPanelPlacement.AllowsMoveAt(Input.mousePosition)（否定なし）が AND で入っている。
        /// </summary>
        [Test]
        public void AvatarScaleUpdate_ChangesSizeByWheelOnlyWhereMoveIsAllowed()
        {
            var update = Squash(FindVoidMethodBody(ClassBody(ReadCode(ScaleOverrideVariable, ScaleRelativePath, "AvatarScaleController"), "AvatarScaleController"), "Update"));
            var writes = TargetSizeWrite.Matches(update).Cast<Match>().ToList();
            Assert.That(writes, Is.Not.Empty, "Update で targetSize を書いていない:\n  " + update);
            var statements = IfStatements(update);

            var unguarded = writes.Where(write => !IsWrittenOnlyWhereAllowed(update, statements, write.Index)).Select(write => Around(update, write.Index)).ToList();

            Assert.That(unguarded, Is.Empty, "移動を始めてよい点かを確かめずに targetSize を書く:\n  " + string.Join("\n  ", unguarded) + "\nUpdate:\n  " + update);
        }

        /// <summary>拡大縮小の Update は、今どおりホイールの量（Input.mouseScrollDelta）を読み、目標の大きさ（targetSize）を書く。</summary>
        [Test]
        public void AvatarScaleUpdate_StillChangesSizeByWheel()
        {
            var update = Squash(FindVoidMethodBody(ClassBody(ReadCode(ScaleOverrideVariable, ScaleRelativePath, "AvatarScaleController"), "AvatarScaleController"), "Update"));

            Assert.That(Regex.IsMatch(update, @"(?<![\w@])(?:UnityEngine\.)?Input\.mouseScrollDelta(?!\w)"), Is.True, "Update で Input.mouseScrollDelta を読んでいない:\n  " + update);
            Assert.That(TargetSizeWrite.IsMatch(update), Is.True, "Update で targetSize を書いていない:\n  " + update);
        }

        /// <summary>拡大縮小の Update は、今どおり MenuActions.IsMovementBlocked() のときに、目標の大きさを書くより前で return する。</summary>
        [Test]
        public void AvatarScaleUpdate_StillReturnsWhileMovementIsBlocked()
        {
            var update = Squash(FindVoidMethodBody(ClassBody(ReadCode(ScaleOverrideVariable, ScaleRelativePath, "AvatarScaleController"), "AvatarScaleController"), "Update"));
            var firstWrite = TargetSizeWrite.Matches(update).Cast<Match>().Select(write => write.Index).DefaultIfEmpty(-1).Min();
            Assert.That(firstWrite, Is.GreaterThanOrEqualTo(0), "Update で targetSize を書いていない:\n  " + update);

            var blocked = TopLevelReturnIfs(update).Where(statement => statement.Start < firstWrite && Disjuncts(statement.Condition).Any(operand => MovementBlockedCall.IsMatch(operand))).ToList();

            Assert.That(blocked, Is.Not.Empty, "targetSize を書くより前に、MenuActions.IsMovementBlocked() で return する if が無い:\n  " + update);
        }

        // ---- 起動時に足す（VRMateBootstrap） ----

        /// <summary>起動時の VRMateBootstrap は、CreateComponents で AddComponent&lt;ChatPanelPlacement&gt;() を 1 回だけ呼ぶ。</summary>
        [Test]
        public void Bootstrap_AddsOneChatPanelPlacementInCreateComponents()
        {
            var bootstrap = ClassBody(ReadCode(BootstrapOverrideVariable, BootstrapRelativePath, "VRMateBootstrap"), "VRMateBootstrap");
            var add = new Regex(@"(?<![\w@])AddComponent<(?:global::)?(?:VRMate\.)?ChatPanelPlacement>\(\)");

            var inCreate = add.Matches(Squash(FindVoidMethodBody(bootstrap, "CreateComponents"))).Count;
            var inClass = add.Matches(Squash(bootstrap.Text)).Count;

            Assert.That(inCreate, Is.EqualTo(1), "CreateComponents で AddComponent<ChatPanelPlacement>() を呼ぶ回数");
            Assert.That(inClass, Is.EqualTo(1), "VRMateBootstrap 全体で AddComponent<ChatPanelPlacement>() を呼ぶ回数");
        }

        // ---- 手の追従・反応・ちびモードは止めたまま（ChatPanelPlacement） ----

        /// <summary>
        /// ChatPanelPlacement が MenuEntry のフィールドに書き込むのは blockMovement だけで、書く値は false だけ。
        /// blockHandTracking・blockReaction・blockChibiMode には書き込まない（手の追従・反応・ちびモードは開いている間も止まる）。
        /// </summary>
        [Test]
        public void Placement_WritesOnlyBlockMovementFalseToMenuEntries()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));

            var others = new Regex(@"(?<![\w@])@?(?:blockHandTracking|blockReaction|blockChibiMode)(?:=(?!=)|\|=|&=|\^=)").Matches(code).Cast<Match>().Select(m => Around(code, m.Index)).ToList();
            var movement = new Regex(@"(?<![\w@])@?blockMovement(=(?!=)|\|=|&=|\^=)([^;,)}]*)").Matches(code).Cast<Match>().ToList();
            var notFalse = movement.Where(m => m.Groups[1].Value != "=" || m.Groups[2].Value != "false").Select(m => Around(code, m.Index)).ToList();

            Assert.That(others, Is.Empty, "blockHandTracking・blockReaction・blockChibiMode に書き込んでいる:\n  " + string.Join("\n  ", others));
            Assert.That(movement, Is.Not.Empty, "blockMovement に書き込んでいない");
            Assert.That(notFalse, Is.Empty, "blockMovement に false 以外を書き込んでいる:\n  " + string.Join("\n  ", notFalse));
        }

        /// <summary>ChatPanelPlacement は MenuEntry を作らず、MenuActions の menuEntries を差し替え・並べ替え・追加・削除しない（チャット画面の他の設定はそのまま残る）。</summary>
        [Test]
        public void Placement_DoesNotReplaceOrRemoveMenuEntries()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));

            var creations = new Regex(@"(?<![\w@.])new (?:global::)?MenuEntry(?!\w)").Matches(code).Cast<Match>().Select(m => Around(code, m.Index)).ToList();
            var changes = new Regex(@"(?<![\w@])@?menuEntries(?:=(?!=)|\[[^\]]*\]=(?!=)|\.(?:Add|AddRange|Insert|InsertRange|Remove|RemoveAt|RemoveAll|RemoveRange|Clear|Reverse|Sort)\()").Matches(code).Cast<Match>().Select(m => Around(code, m.Index)).ToList();

            Assert.That(creations, Is.Empty, "MenuEntry を作っている:\n  " + string.Join("\n  ", creations));
            Assert.That(changes, Is.Empty, "menuEntries を書き換えている:\n  " + string.Join("\n  ", changes));
        }

        // ---- 見える側に出す・移動用の UI に部品を足す（ChatPanelPlacement） ----

        /// <summary>ChatPanelPlacement は、チャット画面をどちら側に出すかを ChatPanelSide.Choose に決めさせる。</summary>
        [Test]
        public void Placement_ChoosesSideWithChatPanelSide()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));

            Assert.That(Regex.IsMatch(code, @"(?<![\w@.])(?:global::)?(?:VRMate\.)?ChatPanelSide\.Choose\("), Is.True, "ChatPanelSide.Choose を呼んでいない");
        }

        /// <summary>ChatPanelPlacement.cs は ICanvasRaycastFilter を実装するクラスを宣言し、そのクラスを UniWindowMoveHandle の GameObject に AddComponent する。</summary>
        [Test]
        public void Placement_AddsCanvasRaycastFilterToWindowMoveHandle()
        {
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));

            var filters = FilterClassNames(code);
            Assert.That(filters, Is.Not.Empty, "ICanvasRaycastFilter を実装するクラスが無い");
            var names = string.Join("|", filters.Select(Regex.Escape));
            var adds = new Regex(@"(?<![\w@])AddComponent(?:<(?:global::)?(?:VRMate\.)?(?:ChatPanelPlacement\.)?(?:" + names + @")>\(\)|\(typeof\((?:global::)?(?:VRMate\.)?(?:ChatPanelPlacement\.)?(?:" + names + @")\)\))");
            Assert.That(adds.IsMatch(code), Is.True, string.Join("・", filters) + " を AddComponent していない");
            Assert.That(Regex.IsMatch(code, @"(?<![\w@])(?:global::)?(?:Kirurobo\.)?UniWindowMoveHandle(?!\w)"), Is.True, "UniWindowMoveHandle を探していない");
        }

        /// <summary>
        /// ChatPanelPlacement は、チャットの部品の矩形を並べて「チャットの上」を除く判定を持たない
        /// （IsPointerOverChat という static メソッドが無く、ChatPanelPlacement.cs は ScrollRect を参照しない）。
        /// </summary>
        [Test]
        public void Placement_DoesNotJudgeByChatPartRectangles()
        {
            var placement = GameType("VRMate.ChatPanelPlacement");
            var code = Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"));

            var overChat = placement.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(method => method.Name == "IsPointerOverChat").ToList();
            var scrolls = new Regex(@"(?<![\w@])ScrollRect(?!\w)").Matches(code).Cast<Match>().Select(m => Around(code, m.Index)).ToList();

            Assert.That(overChat, Is.Empty, "ChatPanelPlacement に IsPointerOverChat がある");
            Assert.That(scrolls, Is.Empty, "ChatPanelPlacement.cs が ScrollRect を参照している:\n  " + string.Join("\n  ", scrolls));
        }

        // ---- 移動を始めてよい点（AllowsMoveAt・移動用の UI の部品）: チャット画面が見つからないとき ----

        /// <summary>ChatPanelPlacement は、画面座標（Vector2）を受けて bool を返す public static な AllowsMoveAt を持つ。</summary>
        [Test]
        public void AllowsMoveAt_IsPublicStaticTakingVector2ReturningBool()
        {
            var method = AllowsMoveAtMethod();

            Assert.That(method.ReturnType, Is.EqualTo(typeof(bool)), "AllowsMoveAt の戻り値が bool ではない");
        }

        /// <summary>
        /// ChatPanelPlacement もチャット画面も無いとき、AllowsMoveAt はどの点でも true を返し（NaN・無限大・画面の外の点を含む）、
        /// 移動用の UI の部品もどの点でもレイキャストを通す。
        /// </summary>
        [Test]
        public void NoPlacement_AllowsMoveEverywhere()
        {
            // Arrange
            RequireCleanScene();
            var filters = NewFilters();

            // Act・Assert
            ExpectAllowsMove(true, ScreenPoints(), filters, "ChatPanelPlacement もチャット画面も無い");
        }

        /// <summary>
        /// ChatPanelPlacement があってもチャット画面（ChatBot と MenuActions）が無いときは、アバターとカメラがあっても、
        /// 体の矩形の中でも外でも、NaN・無限大でも、AllowsMoveAt は true を返し、移動用の UI の部品はレイキャストを通す。
        /// </summary>
        [Test]
        public void ChatPanelNotFound_AllowsMoveEverywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Chat = ChatKind.None });

            // Act・Assert
            ExpectAllowsMove(true, scene.BodyInsidePoints().Concat(scene.BodyOutsidePoints()).Concat(scene.NotFinitePoints()), scene.Filters, "チャット画面が無い");
        }

        /// <summary>
        /// ChatBot があっても、それを子孫に持つ menu が MenuActions の menuEntries に無いとき（チャット画面が見つからない）は、
        /// 体の矩形の中でも外でも、チャットの描かれた所でも、NaN・無限大でも、AllowsMoveAt は true を返し、移動用の UI の部品はレイキャストを通す。
        /// </summary>
        [Test]
        public void ChatBotOutsideMenus_AllowsMoveEverywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Chat = ChatKind.NotInMenu });

            // Act・Assert
            ExpectAllowsMove(true, scene.AllFinitePoints().Concat(scene.NotFinitePoints()), scene.Filters, "ChatBot を持つ menu が menuEntries に無い");
        }

        // ---- 移動を始めてよい点: チャット画面が閉じているとき ----

        /// <summary>
        /// チャット画面が閉じたまま見つかったとき（起動直後）は、体の矩形の中でも外でも、チャットの描かれた所でも、NaN・無限大でも、
        /// AllowsMoveAt は true を返し、移動用の UI の部品はレイキャストを通す。
        /// </summary>
        [Test]
        public void PanelClosedWhenFound_AllowsMoveEverywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Open = false });

            // Act・Assert
            ExpectAllowsMove(true, scene.AllFinitePoints().Concat(scene.NotFinitePoints()), scene.Filters, "閉じたまま見つかった");

            // 閉じたまま見つかっていたこと（見つからないから true だったのではないこと）を、開くと遠くの点で false になることで確かめる
            scene.Panel.gameObject.SetActive(true);
            ExpectAllowsMove(false, FarPoints().Take(1), scene.Filters, "ハーネス: 閉じたまま見つけたチャット画面を開いた（見つかっていなければ true のまま）");
        }

        /// <summary>
        /// チャット画面が見つかっていて、開いた後に閉じたときは、体の矩形の中でも外でも、チャットの描かれた所でも、NaN・無限大でも、
        /// AllowsMoveAt は true を返し、移動用の UI の部品はレイキャストを通す。
        /// </summary>
        [Test]
        public void PanelClosedAfterOpen_AllowsMoveEverywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());
            ExpectAllowsMove(true, scene.BodyInsidePoints().Take(1), scene.Filters, "ハーネス: 開いている（体の矩形の中央）");
            ExpectAllowsMove(false, FarPoints().Take(1), scene.Filters, "ハーネス: 開いている（遠くの点）");

            // Act
            scene.Panel.gameObject.SetActive(false);

            // Assert
            ExpectAllowsMove(true, scene.AllFinitePoints().Concat(scene.NotFinitePoints()), scene.Filters, "開いた後に閉じた");
        }

        // ---- 移動を始めてよい点: チャット画面が開いているとき（体の箱） ----

        /// <summary>
        /// 開いている間、アバターの体の矩形（Model の BoxCollider の箱の 8 隅を投影した外接矩形）の中の点
        /// （中央・上下左右の縁のすぐ内側・左下の隅のすぐ内側・腕のレンダラーより上にある右上の隅のすぐ内側）では、
        /// AllowsMoveAt は true を返し、移動用の UI の部品はレイキャストを通す。
        /// </summary>
        [Test]
        public void OpenPanel_AllowsMoveInsideBodyBox()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());

            // Act・Assert
            ExpectAllowsMove(true, scene.BodyInsidePoints(), scene.Filters, "開いている");
        }

        /// <summary>
        /// 開いている間、アバターの体の矩形の外の点（上下左右の縁のすぐ外側・箱より左右に広がった腕のレンダラーの上・遠く離れた所）では、
        /// AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanel_DoesNotAllowMoveOutsideBodyBox()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());

            // Act・Assert
            ExpectAllowsMove(false, scene.BodyOutsidePoints(), scene.Filters, "開いている");
        }

        /// <summary>
        /// 開いている間、体の矩形のちょうど縁の上の点（上下左右の縁と四隅）と、縁から 0.5 画素内側の点では AllowsMoveAt は true を返し、
        /// 縁から 0.5 画素外側の点では false を返す（アバターの大きさ 1.0 と 1.5 で。箱の縁が画素の値ちょうどに投影される配置で確かめる）。
        /// </summary>
        [TestCase(1f)]
        [TestCase(1.5f)]
        public void OpenPanel_AllowsMoveOnBodyBoxEdgesInclusive(float avatarSize)
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Layout = Layout.ExactEdges(), AvatarSize = avatarSize });
            var expected = avatarSize == 1f ? Rect.MinMaxRect(384f, 256f, 640f, 768f) : Rect.MinMaxRect(320f, 256f, 704f, 1024f);
            Assert.That(scene.Body, Is.EqualTo(expected), "ハーネス: 体の箱の縁が画素の値ちょうどに投影されていない");
            var b = scene.Body;
            var c = b.center;
            var onEdges = new[]
            {
                new NamedPoint("左の縁の上", new Vector2(b.xMin, c.y)),
                new NamedPoint("右の縁の上", new Vector2(b.xMax, c.y)),
                new NamedPoint("下の縁の上", new Vector2(c.x, b.yMin)),
                new NamedPoint("上の縁の上", new Vector2(c.x, b.yMax)),
                new NamedPoint("左下の隅の上", new Vector2(b.xMin, b.yMin)),
                new NamedPoint("右下の隅の上", new Vector2(b.xMax, b.yMin)),
                new NamedPoint("左上の隅の上", new Vector2(b.xMin, b.yMax)),
                new NamedPoint("右上の隅の上", new Vector2(b.xMax, b.yMax)),
            };
            var justInside = new[]
            {
                new NamedPoint("左の縁の 0.5 画素内側", new Vector2(b.xMin + HalfPixel, c.y)),
                new NamedPoint("右の縁の 0.5 画素内側", new Vector2(b.xMax - HalfPixel, c.y)),
                new NamedPoint("下の縁の 0.5 画素内側", new Vector2(c.x, b.yMin + HalfPixel)),
                new NamedPoint("上の縁の 0.5 画素内側", new Vector2(c.x, b.yMax - HalfPixel)),
            };
            var justOutside = new[]
            {
                new NamedPoint("左の縁の 0.5 画素外側", new Vector2(b.xMin - HalfPixel, c.y)),
                new NamedPoint("右の縁の 0.5 画素外側", new Vector2(b.xMax + HalfPixel, c.y)),
                new NamedPoint("下の縁の 0.5 画素外側", new Vector2(c.x, b.yMin - HalfPixel)),
                new NamedPoint("上の縁の 0.5 画素外側", new Vector2(c.x, b.yMax + HalfPixel)),
                new NamedPoint("右上の隅の 0.5 画素外側", new Vector2(b.xMax + HalfPixel, b.yMax + HalfPixel)),
            };

            // Act・Assert
            ExpectAllowsMove(true, onEdges.Concat(justInside), scene.Filters, "開いている、アバターの大きさ " + avatarSize);
            ExpectAllowsMove(false, justOutside, scene.Filters, "開いている、アバターの大きさ " + avatarSize);
        }

        /// <summary>
        /// 開いている間、体の箱は Model の位置と向きでワールドへ移して測る。Model を (0.4, -0.8, 0) に置いて Y 軸で 180 度回し、箱の center の x を 0.2 にすると、
        /// 箱の中心はワールドの x 0.2 に来て、そこでは AllowsMoveAt は true を返し、Model を回さずに center を足した所（ワールドの x 0.6）では false を返す。
        /// </summary>
        [Test]
        public void OpenPanel_PlacesBodyBoxByModelTransform()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Layout = Layout.MovedModel() });
            var unrotated = scene.View.WorldToScreenPoint(new Vector3(0.6f, -0.1f, 0f));
            Assert.That(scene.Body.Contains(unrotated), Is.False, "ハーネス: Model を回さずに center を足した所 " + unrotated + " が体の矩形 " + scene.Body + " の中にある");

            // Act・Assert
            ExpectAllowsMove(true, new[] { new NamedPoint("ワールドの x 0.2 にある体の箱の中央", scene.Body.center) }, scene.Filters, "開いている");
            ExpectAllowsMove(false, new[] { new NamedPoint("Model を回さずに箱の center を足した所（ワールドの x 0.6）", new Vector2(unrotated.x, unrotated.y)) }, scene.Filters, "開いている");
        }

        // ---- 移動を始めてよい点: シーンと同じ配置のチャット画面 ----

        /// <summary>
        /// アバターの大きさ 1.0・シーンと同じ配置で開いている間、チャット画面のアバター側の端（チャット画面の右の縁と右上・右下の隅のすぐ内側、
        /// 入力欄の右の端のすぐ内側、スクロール領域の右の外にはみ出して描かれた吹き出しの背景と、その右の端のすぐ内側）では、
        /// AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。体の箱の中央では true を返す。
        /// </summary>
        [Test]
        public void SceneLayout_DoesNotAllowMoveOnChatEdgeTowardAvatar()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());

            // Act・Assert
            ExpectAllowsMove(false, scene.ChatEdgePoints(), scene.Filters, "シーンと同じ配置で開いている、アバターの大きさ 1.0");
            ExpectAllowsMove(true, scene.BodyInsidePoints().Take(1), scene.Filters, "シーンと同じ配置で開いている、アバターの大きさ 1.0");
        }

        /// <summary>
        /// シーンと同じ配置で開いている間、チャットが描かれたほかの所（チャット画面の中央・入力欄の中央・チャット画面の上にはみ出したスクロールの表示領域・
        /// チャット画面の左の外にはみ出して描かれた吹き出しの背景）では、AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanel_DoesNotAllowMoveWhereChatIsDrawn()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());

            // Act・Assert
            ExpectAllowsMove(false, scene.ChatPoints(), scene.Filters, "開いている");
        }

        // ---- 移動を始めてよい点: アバターの大きさ ----

        /// <summary>
        /// シーンと同じ配置で開いている間に、アバターの大きさ（アバターの localScale）を 1.0 から 1.5 にすると体の矩形が広がり、
        /// 1.0 では外だった点（1.0 の箱と 1.5 の箱の右の縁の間・チャット画面の右の縁のすぐ内側）で、AllowsMoveAt は false から true に変わる。
        /// </summary>
        [Test]
        public void AvatarScaledUp_BodyBoxGrows()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());
            var normal = scene.Body;
            var larger = scene.BodyAt(1.5f);
            var points = new[]
            {
                new NamedPoint("1.0 の箱と 1.5 の箱の右の縁の間", new Vector2((normal.xMax + larger.xMax) / 2f, normal.center.y)),
                scene.ChatEdgePoints().First(),
            };
            RequireBetween(points, normal, larger);
            ExpectAllowsMove(false, points, scene.Filters, "アバターの大きさ 1.0");

            // Act
            scene.SetAvatarSize(1.5f);

            // Assert
            ExpectAllowsMove(true, points, scene.Filters, "アバターの大きさを 1.5 にした");
        }

        /// <summary>
        /// シーンと同じ配置で開いている間に、アバターの大きさを 1.0 から 0.5 にすると体の矩形が狭まり、
        /// 1.0 では中だった点（0.5 の箱と 1.0 の箱の右の縁の間）で、AllowsMoveAt は true から false に変わる。0.5 の箱の中央では true のまま。
        /// </summary>
        [Test]
        public void AvatarScaledDown_BodyBoxShrinks()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());
            var normal = scene.Body;
            var smaller = scene.BodyAt(0.5f);
            var between = new[] { new NamedPoint("0.5 の箱と 1.0 の箱の右の縁の間", new Vector2((smaller.xMax + normal.xMax) / 2f, smaller.center.y)) };
            var smallerCenter = new[] { new NamedPoint("0.5 の箱の中央", smaller.center) };
            RequireBetween(between, smaller, normal);
            Assert.That(normal.Contains(smaller.center), Is.True, "ハーネス: 0.5 の箱の中央が 1.0 の箱の中にない");
            ExpectAllowsMove(true, between.Concat(smallerCenter), scene.Filters, "アバターの大きさ 1.0");

            // Act
            scene.SetAvatarSize(0.5f);

            // Assert
            ExpectAllowsMove(false, between, scene.Filters, "アバターの大きさを 0.5 にした");
            ExpectAllowsMove(true, smallerCenter, scene.Filters, "アバターの大きさを 0.5 にした");
        }

        // ---- 移動を始めてよい点: レンダラーに依らない ----

        /// <summary>
        /// 開いている間、アバターにレンダラーが 1 つも無くても、体の矩形（箱）の中の点では AllowsMoveAt は true を返し、
        /// 外の点では false を返す。移動用の UI の部品も同じ。
        /// </summary>
        [Test]
        public void OpenPanelWithoutRenderers_JudgesByBodyBox()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Renderers = RendererKind.None });

            // Act・Assert
            ExpectAllowsMove(true, scene.BodyInsidePoints(), scene.Filters, "開いていてアバターにレンダラーが無い");
            ExpectAllowsMove(false, scene.BodyOutsidePoints().Concat(scene.ChatEdgePoints()), scene.Filters, "開いていてアバターにレンダラーが無い");
        }

        /// <summary>
        /// 開いている間、アバターのレンダラーがすべて無効（enabled が false、または GameObject が非アクティブ）でも、体の矩形（箱）の中の点では
        /// AllowsMoveAt は true を返し、外の点（無効なレンダラーの上を含む）では false を返す。移動用の UI の部品も同じ。
        /// </summary>
        [Test]
        public void OpenPanelWithRenderersDisabled_JudgesByBodyBox()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Renderers = RendererKind.Disabled });

            // Act・Assert
            ExpectAllowsMove(true, scene.BodyInsidePoints(), scene.Filters, "開いていてアバターのレンダラーがすべて無効");
            ExpectAllowsMove(false, scene.BodyOutsidePoints().Concat(scene.ChatEdgePoints()), scene.Filters, "開いていてアバターのレンダラーがすべて無効");
        }

        // ---- 移動を始めてよい点: 開いていて測れないとき ----

        /// <summary>
        /// 開いている間、点の x・y の片方か両方が NaN・無限大のとき（もう片方が体の矩形の中を指していても）、
        /// AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanel_DoesNotAllowMoveAtNonFinitePoint()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec());

            // Act・Assert
            ExpectAllowsMove(false, scene.NotFinitePoints(), scene.Filters, "開いている");
        }

        /// <summary>
        /// 開いている間、アバター（Animator）が無いときは、Model と BoxCollider があっても、箱の中でも、チャットの描かれた所でもどこでも、
        /// AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanelWithoutAvatar_DoesNotAllowMoveAnywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Avatar = AvatarKind.NoAnimator });

            // Act・Assert
            ExpectAllowsMove(false, scene.AllFinitePoints().Concat(scene.ScreenPoints()), scene.Filters, "開いていてアバターが無い");
        }

        /// <summary>
        /// 開いている間、Model という名前の GameObject が無いときは、アバター（Animator）と有効なレンダラーがあっても、
        /// 箱があったはずの所でも、レンダラーの上でもどこでも、AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanelWithoutModel_DoesNotAllowMoveAnywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Avatar = AvatarKind.NoModel });

            // Act・Assert
            ExpectAllowsMove(false, scene.AllFinitePoints().Concat(scene.ScreenPoints()), scene.Filters, "開いていて Model が無い");
        }

        /// <summary>
        /// 開いている間、Model に BoxCollider が無いときは、アバターと有効なレンダラーがあっても、箱があったはずの所でも、
        /// レンダラーの上でもどこでも、AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanelWithoutBoxCollider_DoesNotAllowMoveAnywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Avatar = AvatarKind.NoBox });

            // Act・Assert
            ExpectAllowsMove(false, scene.AllFinitePoints().Concat(scene.ScreenPoints()), scene.Filters, "開いていて Model に BoxCollider が無い");
        }

        /// <summary>
        /// 開いている間、Model の BoxCollider が無効（enabled が false）なときは、アバターと有効なレンダラーがあっても、箱の中でも、
        /// レンダラーの上でもどこでも、AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanelWithBoxColliderDisabled_DoesNotAllowMoveAnywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Avatar = AvatarKind.BoxDisabled });

            // Act・Assert
            ExpectAllowsMove(false, scene.AllFinitePoints().Concat(scene.ScreenPoints()), scene.Filters, "開いていて Model の BoxCollider が無効");
        }

        /// <summary>
        /// 開いている間、MainCamera タグのカメラ（Camera.main）が無いときは、ほかのカメラに体が映っている所でもどこでも、
        /// AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanelWithoutMainCamera_DoesNotAllowMoveAnywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { MainCamera = false });

            // Act・Assert
            ExpectAllowsMove(false, scene.AllFinitePoints().Concat(scene.ScreenPoints()), scene.Filters, "開いていて Camera.main が無い");
        }

        /// <summary>
        /// 開いている間、体の箱の隅がカメラの後ろに出るときは、アバターの有効なレンダラーがカメラの前に映っている所でもどこでも、
        /// AllowsMoveAt は false を返し、移動用の UI の部品はレイキャストを通さない。
        /// </summary>
        [Test]
        public void OpenPanelWithBoxBehindCamera_DoesNotAllowMoveAnywhere()
        {
            // Arrange
            var scene = ArrangeScene(new SceneSpec { Layout = Layout.CameraInsideBox() });

            // Act・Assert
            ExpectAllowsMove(false, scene.ArmsPoints().Concat(scene.ScreenPoints()), scene.Filters, "開いていて体の箱の隅がカメラの後ろに出る");
        }

        // ---- ハーネス: 点 ----

        /// <summary>名前の付いた画面の点。名前は失敗メッセージに使う。</summary>
        private sealed class NamedPoint
        {
            public NamedPoint(string name, Vector2 screen)
            {
                Name = name;
                Screen = screen;
            }

            public string Name { get; }

            public Vector2 Screen { get; }
        }

        /// <summary>アバターにもチャットにも依らない点: 原点・画面の中央・画面の外・遠くの点と、NaN・無限大の点。</summary>
        private static IEnumerable<NamedPoint> ScreenPoints()
        {
            yield return new NamedPoint("原点", Vector2.zero);
            yield return new NamedPoint("画面の中央", new Vector2(Screen.width / 2f, Screen.height / 2f));
            yield return new NamedPoint("(320, 240)", new Vector2(320f, 240f));
            yield return new NamedPoint("画面の左下の外 (-100, -100)", new Vector2(-100f, -100f));
            yield return new NamedPoint("遠くの点 (100000, 100000)", new Vector2(100000f, 100000f));
            yield return new NamedPoint("NaN", new Vector2(float.NaN, float.NaN));
            yield return new NamedPoint("+∞", new Vector2(float.PositiveInfinity, float.PositiveInfinity));
            yield return new NamedPoint("-∞", new Vector2(float.NegativeInfinity, float.NegativeInfinity));
        }

        /// <summary>体にもチャットにも腕のレンダラーにも重ならない、遠く離れた点。</summary>
        private static IEnumerable<NamedPoint> FarPoints()
        {
            yield return new NamedPoint("遠くの点 (100000, 100000)", new Vector2(100000f, 100000f));
            yield return new NamedPoint("遠くの点 (-100000, -100000)", new Vector2(-100000f, -100000f));
        }

        /// <summary>
        /// 点ごとに、AllowsMoveAt が expected を返し、移動用の UI の部品（filters）の IsRaycastLocationValid も expected を返すことを確かめる。
        /// 合わない点をすべて集めてから失敗させる。
        /// </summary>
        private static void ExpectAllowsMove(bool expected, IEnumerable<NamedPoint> points, List<ICanvasRaycastFilter> filters, string situation)
        {
            var method = AllowsMoveAtMethod();
            Assert.That(filters, Is.Not.Empty, "ハーネス: 移動用の UI の部品が 1 つも無い");
            var wrong = new List<string>();
            var count = 0;
            foreach (var point in points)
            {
                count++;
                var allows = (bool)method.Invoke(null, new object[] { point.Screen });
                if (allows != expected)
                {
                    wrong.Add(point.Name + " " + Show(point.Screen) + ": AllowsMoveAt が " + allows);
                }

                foreach (var filter in filters)
                {
                    var valid = filter.IsRaycastLocationValid(point.Screen, null);
                    if (valid != expected)
                    {
                        wrong.Add(point.Name + " " + Show(point.Screen) + ": " + filter.GetType().Name + ".IsRaycastLocationValid が " + valid);
                    }
                }
            }

            Assert.That(count, Is.GreaterThan(0), "ハーネス: 確かめる点が 1 つも無い");
            Assert.That(wrong, Is.Empty, "期待は " + expected + "（" + situation + "）:\n  " + string.Join("\n  ", wrong));
        }

        /// <summary>点がすべて、inner の外（縁から EdgeMargin 以上離れて）にあり、outer の中（縁から EdgeMargin 以上内側）にあることを確かめる。</summary>
        private static void RequireBetween(IEnumerable<NamedPoint> points, Rect inner, Rect outer)
        {
            var grownInner = Grow(inner, EdgeMargin);
            var shrunkOuter = Grow(outer, -EdgeMargin);
            foreach (var point in points)
            {
                Assert.That(grownInner.Contains(point.Screen), Is.False, "ハーネス: " + point.Name + " " + Show(point.Screen) + " が小さい方の箱 " + inner + " の中か近くにある");
                Assert.That(shrunkOuter.Contains(point.Screen), Is.True, "ハーネス: " + point.Name + " " + Show(point.Screen) + " が大きい方の箱 " + outer + " の縁から離れた内側にない");
            }
        }

        private static Rect Grow(Rect rect, float amount)
        {
            return Rect.MinMaxRect(rect.xMin - amount, rect.yMin - amount, rect.xMax + amount, rect.yMax + amount);
        }

        private static string Show(Vector2 point)
        {
            return "(" + point.x.ToString("R") + ", " + point.y.ToString("R") + ")";
        }

        // ---- ハーネス: アバター・カメラ・チャット画面のある場面 ----

        private enum AvatarKind
        {
            /// <summary>BoxCollider を持つ Model の子に、Animator を持つアバター（VRMModel）がある。</summary>
            WithBody,

            /// <summary>Model と BoxCollider と、その子の VRMModel はあるが、Animator がどこにも無い。</summary>
            NoAnimator,

            /// <summary>Animator を持つアバター（VRMModel）はあるが、Model という名前の GameObject が無い（アバターは Model があったはずの所に一番上の階層で置く）。</summary>
            NoModel,

            /// <summary>Model に BoxCollider が無い。</summary>
            NoBox,

            /// <summary>Model の BoxCollider が無効（enabled が false）。</summary>
            BoxDisabled,
        }

        private enum RendererKind
        {
            /// <summary>アバターの子に、箱より左右に広い有効な MeshRenderer（腕を広げた体の bounds に当たる）がある。</summary>
            Arms,

            /// <summary>アバターにレンダラーが無い。</summary>
            None,

            /// <summary>Arms と同じ所に、enabled が false の MeshRenderer と、GameObject が非アクティブな MeshRenderer がある。</summary>
            Disabled,
        }

        private enum ChatKind
        {
            /// <summary>MenuActions の menuEntries にある menu の子孫に ChatBot がある（見つかる）。</summary>
            InMenu,

            /// <summary>ChatBot はあるが、それを子孫に持つ menu が menuEntries に無い（見つからない）。</summary>
            NotInMenu,

            /// <summary>ChatBot も MenuActions も無い。</summary>
            None,
        }

        /// <summary>カメラと Model の配置。</summary>
        private sealed class Layout
        {
            public string Name { get; private set; }

            public Vector3 CameraPosition { get; private set; }

            public float OrthographicSize { get; private set; }

            public int Width { get; private set; }

            public int Height { get; private set; }

            public Vector3 ModelPosition { get; private set; }

            public Quaternion ModelRotation { get; private set; }

            public Vector3 BoxCenter { get; private set; }

            public Vector3 BoxSize { get; private set; }

            /// <summary>アバターの大きさ 1.0 での体の矩形を、シーンの数値から手で求めたもの（無ければ確かめない）。</summary>
            public Rect? ExpectedBody { get; private set; }

            /// <summary>チャット画面がシーンと同じ所に描かれる配置か（カメラとキャンバスがシーンと同じ）。</summary>
            public bool SceneChat { get; private set; }

            /// <summary>体の箱の隅がカメラの後ろに出る配置か。</summary>
            public bool BoxBehindCamera { get; private set; }

            public Matrix4x4 ModelMatrix
            {
                get { return Matrix4x4.TRS(ModelPosition, ModelRotation, Vector3.one); }
            }

            /// <summary>
            /// Mate Engine Main.unity と同じ配置。カメラ (0, 0.27, -3.27)・回転なし・正射影 size 1.1・1536×1024、
            /// Model (0, -0.8, 0)・Y 軸 180 度（シーンの m_LocalRotation (0, -1, 0, 0)）・scale 1、箱 size (0.5, 2, 1)・center (0, 0.7, 0)。
            /// 1 m は 1024 / 2.2 ≒ 465.45 画素で、体の矩形は x 768 ± 116.36・y (−1.1 + 0.83) × 465.45 〜 (0.9 + 0.83) × 465.45。
            /// </summary>
            public static Layout Scene()
            {
                return new Layout
                {
                    Name = "シーンと同じ配置",
                    CameraPosition = new Vector3(0f, 0.27f, -3.27f),
                    OrthographicSize = 1.1f,
                    Width = 1536,
                    Height = 1024,
                    ModelPosition = new Vector3(0f, -0.8f, 0f),
                    ModelRotation = new Quaternion(0f, -1f, 0f, 0f),
                    BoxCenter = new Vector3(0f, 0.7f, 0f),
                    BoxSize = new Vector3(0.5f, 2f, 1f),
                    ExpectedBody = Rect.MinMaxRect(651.636f, -125.673f, 884.364f, 805.236f),
                    SceneChat = true,
                };
            }

            /// <summary>シーンと同じ配置で、Model を (0.4, -0.8, 0) に動かし、箱の center の x を 0.2 にしたもの。Y 軸 180 度で箱の中心はワールドの x 0.2 に来る。</summary>
            public static Layout MovedModel()
            {
                var layout = Scene();
                layout.Name = "Model を動かした配置";
                layout.ModelPosition = new Vector3(0.4f, -0.8f, 0f);
                layout.BoxCenter = new Vector3(0.2f, 0.7f, 0f);
                layout.ExpectedBody = Rect.MinMaxRect(744.727f, -125.673f, 977.455f, 805.236f);
                return layout;
            }

            /// <summary>シーンと同じ配置で、カメラを z -0.3 に置いたもの。箱（z -0.5〜0.5）の奥の隅はカメラの後ろ、腕のレンダラー（z -0.15〜0.15）はカメラの前に来る。</summary>
            public static Layout CameraInsideBox()
            {
                var layout = Scene();
                layout.Name = "体の箱の隅がカメラの後ろに出る配置";
                layout.CameraPosition = new Vector3(0f, 0.27f, -0.3f);
                layout.ExpectedBody = null;
                layout.SceneChat = false;
                layout.BoxBehindCamera = true;
                return layout;
            }

            /// <summary>
            /// 箱の縁が画素の値ちょうどに投影される配置。カメラ (0, 0, -4)・正射影 size 1・1024×1024（1 m = 512 画素、原点が画面の中央）、
            /// Model (0, -0.5, 0)・回転なし、箱 size (0.5, 1, 0.5)・center (0, 0.5, 0)。値がすべて 2 の累乗の分数なので、計算の順に依らず誤差が出ない。
            /// </summary>
            public static Layout ExactEdges()
            {
                return new Layout
                {
                    Name = "箱の縁が画素の値ちょうどに投影される配置",
                    CameraPosition = new Vector3(0f, 0f, -4f),
                    OrthographicSize = 1f,
                    Width = 1024,
                    Height = 1024,
                    ModelPosition = new Vector3(0f, -0.5f, 0f),
                    ModelRotation = Quaternion.identity,
                    BoxCenter = new Vector3(0f, 0.5f, 0f),
                    BoxSize = new Vector3(0.5f, 1f, 0.5f),
                };
            }
        }

        private sealed class SceneSpec
        {
            public Layout Layout { get; set; } = Layout.Scene();

            public AvatarKind Avatar { get; set; } = AvatarKind.WithBody;

            public RendererKind Renderers { get; set; } = RendererKind.Arms;

            /// <summary>アバターの大きさ（アバターの Transform の localScale = Vector3.one × この値）。</summary>
            public float AvatarSize { get; set; } = 1f;

            public ChatKind Chat { get; set; } = ChatKind.InMenu;

            /// <summary>false ならカメラのタグを Untagged にする（Camera.main が無い）。</summary>
            public bool MainCamera { get; set; } = true;

            public bool Open { get; set; } = true;

            /// <summary>チャット画面・アバターを作った後、ChatPanelPlacement を作る前に、場面に足すもの（無ければ何もしない）。</summary>
            public Action<ArrangedScene> BeforePlacement { get; set; }
        }

        /// <summary>チャットが描かれた所の点と、その点を含む部品・チャット画面とスクロール領域の中にあるはずか。</summary>
        private sealed class ChatSpot
        {
            public ChatSpot(NamedPoint point, RectTransform region, bool inPanel, bool inScroll, bool towardAvatar)
            {
                Point = point;
                Region = region;
                InPanel = inPanel;
                InScroll = inScroll;
                TowardAvatar = towardAvatar;
            }

            public NamedPoint Point { get; }

            public RectTransform Region { get; }

            public bool InPanel { get; }

            public bool InScroll { get; }

            /// <summary>チャット画面のアバター側の端の点か。</summary>
            public bool TowardAvatar { get; }
        }

        /// <summary>
        /// 作った場面。体の矩形は、作った形（Layout の数値とアバターの大きさ）から、箱の 8 隅を Model の位置と向きでワールドへ移して作ったカメラで投影したもの
        /// （Model・箱・アバターが無い・無効でも、あったはずの所）。
        /// </summary>
        private sealed class ArrangedScene
        {
            public Layout Layout { get; set; }

            public Camera View { get; set; }

            public GameObject Model { get; set; }

            public BoxCollider Box { get; set; }

            public Transform Avatar { get; set; }

            public Animator Animator { get; set; }

            public List<Renderer> EnabledRenderers { get; } = new List<Renderer>();

            public float AvatarSize { get; set; }

            public Canvas ChatCanvas { get; set; }

            public RectTransform Panel { get; set; }

            public RectTransform Bubbles { get; set; }

            public RectTransform PlayerBubble { get; set; }

            public RectTransform AiBubble { get; set; }

            public RectTransform InputField { get; set; }

            /// <summary>チャットのキャンバスのカメラ。</summary>
            public Camera CanvasCamera { get; set; }

            public List<ICanvasRaycastFilter> Filters { get; set; }

            /// <summary>場面に足した ChatPanelPlacement。</summary>
            public Component Placement { get; set; }

            /// <summary>今のアバターの大きさでの体の矩形。</summary>
            public Rect Body
            {
                get { return BodyAt(AvatarSize); }
            }

            /// <summary>アバターの大きさが size のときの体の矩形。</summary>
            public Rect BodyAt(float size)
            {
                return ProjectAll(View, BoxCorners(Layout, size));
            }

            /// <summary>今のアバターの大きさでの、腕を広げたレンダラー（RendererKind.Arms）の矩形（レンダラーが無い・無効でも、あったはずの所）。</summary>
            public Rect Arms
            {
                get { return ProjectAll(View, ArmsCorners(Layout, AvatarSize)); }
            }

            public void SetAvatarSize(float size)
            {
                Avatar.localScale = Vector3.one * size;
                AvatarSize = size;
            }

            public Vector2 ChatScreen(RectTransform rect, Vector2 local)
            {
                return RectTransformUtility.WorldToScreenPoint(CanvasCamera, rect.TransformPoint(local));
            }

            /// <summary>体の矩形の中の点。</summary>
            public IEnumerable<NamedPoint> BodyInsidePoints()
            {
                var b = Body;
                yield return new NamedPoint("体の矩形の中央", b.center);
                yield return new NamedPoint("体の矩形の左の縁のすぐ内側", new Vector2(b.xMin + EdgeMargin, b.center.y));
                yield return new NamedPoint("体の矩形の右の縁のすぐ内側", new Vector2(b.xMax - EdgeMargin, b.center.y));
                yield return new NamedPoint("体の矩形の下の縁のすぐ内側", new Vector2(b.center.x, b.yMin + EdgeMargin));
                yield return new NamedPoint("体の矩形の上の縁のすぐ内側", new Vector2(b.center.x, b.yMax - EdgeMargin));
                yield return new NamedPoint("体の矩形の左下の隅のすぐ内側", new Vector2(b.xMin + EdgeMargin, b.yMin + EdgeMargin));
                yield return new NamedPoint("体の矩形の右上の隅のすぐ内側（腕のレンダラーより上）", new Vector2(b.xMax - EdgeMargin, b.yMax - EdgeMargin));
            }

            /// <summary>体の矩形の外の点（チャットの描かれた所を除く）。</summary>
            public IEnumerable<NamedPoint> BodyOutsidePoints()
            {
                var b = Body;
                yield return new NamedPoint("体の矩形の右の縁のすぐ外側", new Vector2(b.xMax + EdgeMargin, b.center.y));
                yield return new NamedPoint("体の矩形の左の縁のすぐ外側", new Vector2(b.xMin - EdgeMargin, b.center.y));
                yield return new NamedPoint("体の矩形の下の縁のすぐ外側", new Vector2(b.center.x, b.yMin - EdgeMargin));
                yield return new NamedPoint("体の矩形の上の縁のすぐ外側", new Vector2(b.center.x, b.yMax + EdgeMargin));
                foreach (var point in ArmsOutsideBodyPoints())
                {
                    yield return point;
                }

                foreach (var point in FarPoints())
                {
                    yield return point;
                }
            }

            /// <summary>箱より左右に広がった腕のレンダラーの上で、体の矩形の外の点。</summary>
            public IEnumerable<NamedPoint> ArmsOutsideBodyPoints()
            {
                var b = Body;
                var arms = Arms;
                yield return new NamedPoint("右に広げた腕のレンダラーの上（体の箱の外）", new Vector2((b.xMax + arms.xMax) / 2f, arms.center.y));
                yield return new NamedPoint("左に広げた腕のレンダラーの上（体の箱の外）", new Vector2((b.xMin + arms.xMin) / 2f, arms.center.y));
            }

            /// <summary>腕のレンダラーの上の点（中央と、左右の端の近く）。</summary>
            public IEnumerable<NamedPoint> ArmsPoints()
            {
                var arms = Arms;
                yield return new NamedPoint("腕のレンダラーの中央", arms.center);
                yield return new NamedPoint("腕のレンダラーの右の端の近く", new Vector2(arms.xMax - arms.width / 8f, arms.center.y));
                yield return new NamedPoint("腕のレンダラーの左の端の近く", new Vector2(arms.xMin + arms.width / 8f, arms.center.y));
            }

            /// <summary>
            /// チャットが描かれた所の点。アバター側の端（チャット画面の右の縁と右の隅のすぐ内側・入力欄の右の端・吹き出しの背景の右側）と、
            /// ほかの所（チャット画面の中央・入力欄の中央・上にはみ出したスクロールの表示領域・左の外にはみ出した吹き出しの背景）。
            /// 位置は ChatBot の作り方に合わせる: 入力欄は bubbleSpacing 10 で左下に寄せた幅 500 の背景、自分の吹き出しの背景は
            /// スクロール領域の左から 10 の所から幅 500（スクロール領域の右の外へはみ出す）、AI の吹き出しの背景は右から 10 の所から幅 500（チャット画面の左の外へはみ出す）。
            /// </summary>
            public List<ChatSpot> ChatSpots()
            {
                Assert.That(Layout.SceneChat, Is.True, "ハーネス: " + Layout.Name + " ではチャットの点がシーンと同じ所に来ない");
                return new List<ChatSpot>
                {
                    new ChatSpot(new NamedPoint("チャット画面の右の縁のすぐ内側", ChatScreen(Panel, new Vector2(274f, 0f))), Panel, true, false, true),
                    new ChatSpot(new NamedPoint("チャット画面の右上の隅のすぐ内側", ChatScreen(Panel, new Vector2(274f, 299f))), Panel, true, false, true),
                    new ChatSpot(new NamedPoint("チャット画面の右下の隅のすぐ内側", ChatScreen(Panel, new Vector2(274f, -299f))), Panel, true, false, true),
                    new ChatSpot(new NamedPoint("入力欄の右の端のすぐ内側", ChatScreen(InputField, new Vector2(249f, 0f))), InputField, true, false, true),
                    new ChatSpot(new NamedPoint("スクロール領域の右の外にはみ出して描かれた吹き出しの背景", ChatScreen(PlayerBubble, new Vector2(221.5f, 0f))), PlayerBubble, true, false, true),
                    new ChatSpot(new NamedPoint("吹き出しの背景の右の端のすぐ内側", ChatScreen(PlayerBubble, new Vector2(249f, 0f))), PlayerBubble, true, false, true),
                    new ChatSpot(new NamedPoint("チャット画面の中央", ChatScreen(Panel, Vector2.zero)), Panel, true, true, false),
                    new ChatSpot(new NamedPoint("入力欄の中央", ChatScreen(InputField, Vector2.zero)), InputField, true, false, false),
                    new ChatSpot(new NamedPoint("チャット画面の上にはみ出したスクロールの表示領域", ChatScreen(Bubbles, BandLocal)), Bubbles, false, true, false),
                    new ChatSpot(new NamedPoint("チャット画面の左の外にはみ出して描かれた吹き出しの背景", ChatScreen(AiBubble, new Vector2(-238.25f, 0f))), AiBubble, false, false, false),
                };
            }

            /// <summary>チャット画面のアバター側の端の点（最初の点はチャット画面の右の縁のすぐ内側）。</summary>
            public IEnumerable<NamedPoint> ChatEdgePoints()
            {
                return ChatSpots().Where(spot => spot.TowardAvatar).Select(spot => spot.Point);
            }

            /// <summary>チャットが描かれた所で、アバター側の端ではない点。</summary>
            public IEnumerable<NamedPoint> ChatPoints()
            {
                return ChatSpots().Where(spot => !spot.TowardAvatar).Select(spot => spot.Point);
            }

            public IEnumerable<NamedPoint> AllFinitePoints()
            {
                return BodyInsidePoints().Concat(BodyOutsidePoints()).Concat(ChatEdgePoints()).Concat(ChatPoints());
            }

            /// <summary>x・y の片方か両方が NaN・無限大の点。もう片方は体の矩形の中央を指す。</summary>
            public IEnumerable<NamedPoint> NotFinitePoints()
            {
                var c = Body.center;
                yield return new NamedPoint("NaN", new Vector2(float.NaN, float.NaN));
                yield return new NamedPoint("+∞", new Vector2(float.PositiveInfinity, float.PositiveInfinity));
                yield return new NamedPoint("-∞", new Vector2(float.NegativeInfinity, float.NegativeInfinity));
                yield return new NamedPoint("x が体の中央で y が NaN", new Vector2(c.x, float.NaN));
                yield return new NamedPoint("x が NaN で y が体の中央", new Vector2(float.NaN, c.y));
                yield return new NamedPoint("x が体の中央で y が +∞", new Vector2(c.x, float.PositiveInfinity));
                yield return new NamedPoint("x が -∞ で y が体の中央", new Vector2(float.NegativeInfinity, c.y));
            }

            public IEnumerable<NamedPoint> ScreenPoints()
            {
                return ChatPanelPlacementTests.ScreenPoints();
            }
        }

        // チャット画面の上にはみ出したスクロールの表示領域の中ほど（Chat Bubbles のローカル座標。チャット画面のローカル座標では y 375 で、上の縁 300 より上）
        private static readonly Vector2 BandLocal = new Vector2(0f, 225f);

        // 腕を広げた体のレンダラー（アバターのローカル座標）。大きさ 1.0 でワールドの x −0.55〜0.55（箱の半幅 0.25 より広い）・y は Model の原点から 0〜1.6
        private static readonly Vector3 ArmsLocalCenter = new Vector3(0f, 0.8f, 0f);
        private static readonly Vector3 ArmsLocalSize = new Vector3(1.1f, 1.6f, 0.3f);

        /// <summary>
        /// カメラ（MainCamera タグ。spec.MainCamera が false なら Untagged）、BoxCollider を持つ Model の子に Animator を持つアバター、チャット画面、
        /// 移動用の UI の部品を作り、ChatPanelPlacement に探させる。チャット画面はシーンの ChatMenuPanel と同じ形（550×600・scale 0.8・anchoredPosition (-368, -70)）で、
        /// 子の Chat に ChatBot、Chat/Chat Bubbles（ScrollRect、(-15, 150)・453×600 でチャット画面の上に 150 はみ出す）、Chat の中に吹き出しの背景と入力欄（Image）を持つ。
        /// 作った後、場面が探し方どおりに見つかる形であることと、点が意図した所にあることを確かめる。
        /// </summary>
        private ArrangedScene ArrangeScene(SceneSpec spec)
        {
            RequireCleanScene();
            var layout = spec.Layout;
            var scene = new ArrangedScene { Layout = layout, AvatarSize = spec.AvatarSize };

            var texture = new RenderTexture(layout.Width, layout.Height, 24);
            _assets.Add(texture);
            var cameraObject = NewObject("Main Camera");
            cameraObject.transform.SetPositionAndRotation(layout.CameraPosition, Quaternion.identity);
            cameraObject.tag = spec.MainCamera ? "MainCamera" : "Untagged";
            var view = cameraObject.AddComponent<Camera>();
            view.orthographic = true;
            view.orthographicSize = layout.OrthographicSize;
            view.nearClipPlane = 0.01f;
            view.farClipPlane = 10f;
            view.targetTexture = texture;
            scene.View = view;
            if (view.pixelWidth != layout.Width || view.pixelHeight != layout.Height)
            {
                Assert.Ignore("カメラの targetTexture に " + layout.Width + "×" + layout.Height + " の RenderTexture を当てても、カメラの画面が " + view.pixelRect + " になり、画面の大きさを表せない");
            }

            ArrangeAvatar(scene, spec);

            if (spec.Chat != ChatKind.None)
            {
                ArrangeChat(scene, spec);
            }

            spec.BeforePlacement?.Invoke(scene);

            Canvas.ForceUpdateCanvases();

            var placement = NewObject("ChatPanelPlacement").AddComponent(GameType("VRMate.ChatPanelPlacement"));
            _placements.Add(placement);
            scene.Placement = placement;
            SendMessages(placement, "Awake", "OnEnable", "Start", "Update");

            scene.Filters = NewFilters();

            RequireArranged(scene, spec);
            return scene;
        }

        private void ArrangeAvatar(ArrangedScene scene, SceneSpec spec)
        {
            var layout = scene.Layout;
            GameObject avatar;
            if (spec.Avatar == AvatarKind.NoModel)
            {
                avatar = NewObject("VRMModel");
                avatar.transform.SetPositionAndRotation(layout.ModelPosition, layout.ModelRotation);
            }
            else
            {
                var model = NewObject("Model");
                model.transform.SetPositionAndRotation(layout.ModelPosition, layout.ModelRotation);
                if (spec.Avatar != AvatarKind.NoBox)
                {
                    var box = model.AddComponent<BoxCollider>();
                    box.center = layout.BoxCenter;
                    box.size = layout.BoxSize;
                    box.enabled = spec.Avatar != AvatarKind.BoxDisabled;
                    scene.Box = box;
                }

                scene.Model = model;
                avatar = new GameObject("VRMModel");
                avatar.transform.SetParent(model.transform, false);
            }

            avatar.transform.localScale = Vector3.one * spec.AvatarSize;
            scene.Avatar = avatar.transform;
            if (spec.Avatar != AvatarKind.NoAnimator)
            {
                scene.Animator = avatar.AddComponent<Animator>();
            }

            switch (spec.Renderers)
            {
                case RendererKind.Arms:
                    scene.EnabledRenderers.Add(NewLocalCube("Body", avatar.transform, ArmsLocalCenter, ArmsLocalSize));
                    break;
                case RendererKind.Disabled:
                    NewLocalCube("Body", avatar.transform, ArmsLocalCenter, ArmsLocalSize).enabled = false;
                    NewLocalCube("Hair", avatar.transform, ArmsLocalCenter, ArmsLocalSize).gameObject.SetActive(false);
                    break;
            }
        }

        private void ArrangeChat(ArrangedScene scene, SceneSpec spec)
        {
            var canvasObject = NewObject("ChatBot AI");
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = scene.View;
            canvas.planeDistance = 0.25f;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1536f, 1024f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scene.ChatCanvas = canvas;
            scene.CanvasCamera = scene.View;

            var panel = NewRect("ChatMenuPanel", canvasObject.transform, -368f, -70f, 550f, 600f);
            panel.localScale = new Vector3(0.8f, 0.8f, 1f);
            var chatRoot = NewRect("Chat", panel, 0f, 0f, 550f, 600f);
            chatRoot.gameObject.AddComponent(GameType("LLMUnitySamples.ChatBot"));

            var bubbles = NewRect("Chat Bubbles", chatRoot, -15f, 150f, 453f, 600f);
            var scroll = bubbles.gameObject.AddComponent<ScrollRect>();
            var viewport = NewRect("Viewport", bubbles, -8.5f, 0f, 436f, 600f);
            scroll.viewport = viewport;
            var content = NewRect("Content", viewport, 0f, 0f, 436f, 600f);
            scroll.content = content;

            // 吹き出しの背景は幅 500 で、スクロール領域（x −241.5〜211.5）より広い。自分の吹き出しは左から 10 の所（x −231.5〜268.5）、AI の吹き出しは右から 10 の所（x −298.75〜201.25）
            var player = NewRect("Player Bubble Background", chatRoot, 18.5f, 0f, 500f, 120f);
            player.gameObject.AddComponent<Image>();
            var ai = NewRect("AI Bubble Background", chatRoot, -48.75f, 120f, 500f, 120f);
            ai.gameObject.AddComponent<Image>();

            // 入力欄の背景はチャット画面の左下から 10 の所から幅 500（x −265〜235）
            var input = NewRect("InputBubble", chatRoot, -15f, -220f, 500f, 140f);
            input.gameObject.AddComponent<Image>();

            scene.Panel = panel;
            scene.Bubbles = bubbles;
            scene.PlayerBubble = player;
            scene.AiBubble = ai;
            scene.InputField = input;

            if (spec.Chat == ChatKind.InMenu)
            {
                var entryType = GameType("MenuEntry");
                var entry = Activator.CreateInstance(entryType);
                entryType.GetField("menu").SetValue(entry, panel.gameObject);
                var actionsType = GameType("MenuActions");
                var actions = NewObject("MenuActions").AddComponent(actionsType);
                var entries = actionsType.GetField("menuEntries").GetValue(actions) as IList;
                Assert.That(entries, Is.Not.Null, "ハーネス: MenuActions.menuEntries を読めない");
                entries.Add(entry);
            }

            if (!spec.Open)
            {
                panel.gameObject.SetActive(false);
            }
        }

        /// <summary>作った場面で、カメラ・アバターが探し方どおりに見つかる形であることと、点が意図した所にあることを確かめる。</summary>
        private static void RequireArranged(ArrangedScene scene, SceneSpec spec)
        {
            var layout = scene.Layout;
            var view = scene.View;
            if (spec.MainCamera)
            {
                Assert.That(Camera.main == view, Is.True, "ハーネス: Camera.main が作ったカメラではない");
            }
            else
            {
                Assert.That(Camera.main == null, Is.True, "ハーネス: MainCamera タグのカメラがある");
            }

            Assert.That(view.orthographic && view.pixelWidth == layout.Width && view.pixelHeight == layout.Height, Is.True,
                "ハーネス: カメラが正射影の " + layout.Width + "×" + layout.Height + " ではない: " + view.pixelRect);

            if (scene.Model != null)
            {
                Assert.That(GameObject.Find("Model") == scene.Model, Is.True, "ハーネス: GameObject.Find(\"Model\") が作った Model ではない");
                var probe = new Vector3(0.3f, 0.7f, -0.2f);
                Assert.That(Vector3.Distance(scene.Model.transform.TransformPoint(probe), layout.ModelMatrix.MultiplyPoint3x4(probe)) < 1e-5f, Is.True,
                    "ハーネス: Model の Transform が " + layout.Name + " の位置・向きと違う");
                Assert.That(Vector3.Distance(scene.Model.transform.lossyScale, Vector3.one) < 1e-5f, Is.True, "ハーネス: Model の scale が 1 ではない: " + scene.Model.transform.lossyScale);
            }
            else
            {
                Assert.That(GameObject.Find("Model") == null, Is.True, "ハーネス: Model という名前の GameObject がある");
            }

            if (scene.Box != null)
            {
                Assert.That(scene.Box.center == layout.BoxCenter && scene.Box.size == layout.BoxSize, Is.True, "ハーネス: 箱の center・size が " + layout.Name + " と違う");
                Assert.That(scene.Box.enabled, Is.EqualTo(spec.Avatar != AvatarKind.BoxDisabled), "ハーネス: 箱の enabled");
                Assert.That(scene.Model.GetComponents<Collider>().Length, Is.EqualTo(1), "ハーネス: Model の Collider が箱 1 つではない");
            }

            Assert.That(scene.Avatar.localScale, Is.EqualTo(Vector3.one * spec.AvatarSize), "ハーネス: アバターの localScale");
            var found = GameType("VRMate.AvatarLocator").GetMethod("FindAnimator", BindingFlags.Public | BindingFlags.Static).Invoke(null, null) as Animator;
            Assert.That(found == scene.Animator, Is.True, "ハーネス: AvatarLocator.FindAnimator() が作ったアバターの Animator ではない（" + (found == null ? "null" : found.name) + "）");

            // 腕のレンダラーの bounds が、作った形どおりに Unity で求まること
            var arms = WorldBounds(ArmsCorners(layout, spec.AvatarSize));
            foreach (var renderer in scene.EnabledRenderers)
            {
                var actual = renderer.bounds;
                Assert.That(renderer.enabled && renderer.gameObject.activeInHierarchy, Is.True, "ハーネス: " + renderer.name + " が有効でない");
                Assert.That(Vector3.Distance(actual.center, arms.center) < 0.01f && Vector3.Distance(actual.size, arms.size) < 0.01f, Is.True,
                    "ハーネス: " + renderer.name + " の bounds " + actual + " が作った形 " + arms + " と違う");
            }

            if (layout.BoxBehindCamera)
            {
                var behind = BoxCorners(layout, spec.AvatarSize).Count(corner => !(view.WorldToScreenPoint(corner).z > 0f));
                Assert.That(behind, Is.GreaterThan(0), "ハーネス: 体の箱の隅がカメラの後ろに出ていない");
                Assert.That(scene.EnabledRenderers, Is.Not.Empty, "ハーネス: カメラの前に映る有効なレンダラーが無い");
                Assert.That(ArmsCorners(layout, spec.AvatarSize).All(corner => view.WorldToScreenPoint(corner).z > 0f), Is.True, "ハーネス: 腕のレンダラーの隅がカメラの後ろにある");
                return;
            }

            var body = scene.Body;
            Assert.That(IsFinite(body.xMin) && IsFinite(body.yMin) && IsFinite(body.xMax) && IsFinite(body.yMax), Is.True, "ハーネス: 体の矩形が有限でない: " + body);
            Assert.That(body.width >= EdgeMargin * 20f && body.height >= EdgeMargin * 20f, Is.True, "ハーネス: 体の矩形が小さすぎて縁の内側と外側を見分けられない: " + body);
            if (layout.ExpectedBody.HasValue && spec.AvatarSize == 1f)
            {
                var expected = layout.ExpectedBody.Value;
                var close = Mathf.Abs(body.xMin - expected.xMin) < 0.5f && Mathf.Abs(body.xMax - expected.xMax) < 0.5f
                    && Mathf.Abs(body.yMin - expected.yMin) < 0.5f && Mathf.Abs(body.yMax - expected.yMax) < 0.5f;
                Assert.That(close, Is.True, "ハーネス: 体の矩形 " + body + " が " + layout.Name + " の数値から求めた " + expected + " と違う");
            }

            // 腕のレンダラー（あったはずの所）は箱より左右に広く、箱の右上の隅はその上にある（レンダラーで測ると、外の点が中に・中の点が外になる）
            var armsRect = scene.Arms;
            Assert.That(armsRect.xMin < body.xMin - EdgeMargin * 10f && armsRect.xMax > body.xMax + EdgeMargin * 10f, Is.True,
                "ハーネス: 腕のレンダラーの矩形 " + armsRect + " が体の矩形 " + body + " より左右に広くない");
            if (layout.ExpectedBody.HasValue)
            {
                var corner = new Vector2(body.xMax - EdgeMargin, body.yMax - EdgeMargin);
                Assert.That(armsRect.Contains(corner), Is.False, "ハーネス: 体の矩形の右上の隅が腕のレンダラーの矩形 " + armsRect + " の中にある");
            }

            foreach (var point in scene.ArmsOutsideBodyPoints())
            {
                Assert.That(armsRect.Contains(point.Screen) && !Grow(body, EdgeMargin).Contains(point.Screen), Is.True, "ハーネス: " + point.Name + " " + Show(point.Screen) + " が腕の上で箱の外にない");
            }

            if (layout.SceneChat && spec.Chat != ChatKind.None)
            {
                RequireSceneChat(scene, body);
            }
        }

        /// <summary>
        /// チャット画面がシーンと同じ所（1536×1024 で x 180〜620・y 202〜682）に描かれ、チャットの点が意図した部品の中にあって、
        /// 体の矩形から ChatGap 以上離れていることを確かめる。
        /// </summary>
        private static void RequireSceneChat(ArrangedScene scene, Rect body)
        {
            var canvasRect = ((RectTransform)scene.ChatCanvas.transform).rect;
            Assert.That(Mathf.Abs(scene.ChatCanvas.scaleFactor - 1f) < 1e-3f, Is.True, "ハーネス: チャットのキャンバスの scaleFactor が 1 ではない: " + scene.ChatCanvas.scaleFactor);
            Assert.That(Mathf.Abs(canvasRect.width - 1536f) < 0.5f && Mathf.Abs(canvasRect.height - 1024f) < 0.5f, Is.True, "ハーネス: チャットのキャンバスが 1536×1024 ではない: " + canvasRect);

            var panel = ScreenRect(scene, scene.Panel);
            var close = Mathf.Abs(panel.xMin - 180f) < 0.5f && Mathf.Abs(panel.xMax - 620f) < 0.5f && Mathf.Abs(panel.yMin - 202f) < 0.5f && Mathf.Abs(panel.yMax - 682f) < 0.5f;
            Assert.That(close, Is.True, "ハーネス: チャット画面の矩形 " + panel + " がシーンの (180, 202)〜(620, 682) と違う");

            var spots = scene.ChatSpots();
            Assert.That(spots.Count(spot => spot.TowardAvatar), Is.GreaterThan(0), "ハーネス: アバター側の端の点が無い");
            var nearBody = Grow(body, ChatGap);
            foreach (var spot in spots)
            {
                var point = spot.Point;
                Assert.That(IsFinite(point.Screen.x) && IsFinite(point.Screen.y), Is.True, "ハーネス: " + point.Name + " の画面座標が有限でない");
                Assert.That(RectTransformUtility.RectangleContainsScreenPoint(spot.Region, point.Screen, scene.CanvasCamera), Is.True, "ハーネス: " + point.Name + " " + Show(point.Screen) + " が " + spot.Region.name + " の中にない");
                Assert.That(RectTransformUtility.RectangleContainsScreenPoint(scene.Panel, point.Screen, scene.CanvasCamera), Is.EqualTo(spot.InPanel), "ハーネス: " + point.Name + " " + Show(point.Screen) + " がチャット画面の" + (spot.InPanel ? "外" : "中") + "にある");
                Assert.That(RectTransformUtility.RectangleContainsScreenPoint(scene.Bubbles, point.Screen, scene.CanvasCamera), Is.EqualTo(spot.InScroll), "ハーネス: " + point.Name + " " + Show(point.Screen) + " がスクロール領域の" + (spot.InScroll ? "外" : "中") + "にある");
                Assert.That(nearBody.Contains(point.Screen), Is.False, "ハーネス: " + point.Name + " " + Show(point.Screen) + " が体の矩形 " + body + " の " + ChatGap + " 画素以内にある");
            }

            // アバター側の端の点は、チャット画面の右の縁（x 620）の近くにある
            foreach (var spot in spots.Where(spot => spot.TowardAvatar))
            {
                Assert.That(spot.Point.Screen.x > 580f, Is.True, "ハーネス: " + spot.Point.Name + " " + Show(spot.Point.Screen) + " がチャット画面のアバター側の端の近くにない");
            }
        }

        /// <summary>RectTransform の 4 隅を画面へ投影した外接矩形。</summary>
        private static Rect ScreenRect(ArrangedScene scene, RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var points = corners.Select(corner => RectTransformUtility.WorldToScreenPoint(scene.CanvasCamera, corner)).ToList();
            return Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y), points.Max(p => p.x), points.Max(p => p.y));
        }

        /// <summary>アバターの大きさが size のときの体の箱の 8 隅（ワールド座標）: Model の原点を中心に center・size を size 倍し、Model の位置と向きで移したもの。</summary>
        private static IEnumerable<Vector3> BoxCorners(Layout layout, float size)
        {
            var center = layout.BoxCenter * size;
            var half = layout.BoxSize * size / 2f;
            return Corners(center, half).Select(corner => layout.ModelMatrix.MultiplyPoint3x4(corner));
        }

        /// <summary>アバターの大きさが size のときの腕のレンダラーの 8 隅（ワールド座標）。</summary>
        private static IEnumerable<Vector3> ArmsCorners(Layout layout, float size)
        {
            var avatar = layout.ModelMatrix * Matrix4x4.Scale(Vector3.one * size);
            return Corners(ArmsLocalCenter, ArmsLocalSize / 2f).Select(corner => avatar.MultiplyPoint3x4(corner));
        }

        private static IEnumerable<Vector3> Corners(Vector3 center, Vector3 half)
        {
            foreach (var sx in new[] { -1f, 1f })
            {
                foreach (var sy in new[] { -1f, 1f })
                {
                    foreach (var sz in new[] { -1f, 1f })
                    {
                        yield return new Vector3(center.x + sx * half.x, center.y + sy * half.y, center.z + sz * half.z);
                    }
                }
            }
        }

        private static Bounds WorldBounds(IEnumerable<Vector3> corners)
        {
            var list = corners.ToList();
            var bounds = new Bounds(list[0], Vector3.zero);
            foreach (var corner in list)
            {
                bounds.Encapsulate(corner);
            }

            return bounds;
        }

        /// <summary>ワールドの点を view で投影した外接矩形（Unity の画面座標）。</summary>
        private static Rect ProjectAll(Camera view, IEnumerable<Vector3> corners)
        {
            var left = float.PositiveInfinity;
            var right = float.NegativeInfinity;
            var bottom = float.PositiveInfinity;
            var top = float.NegativeInfinity;
            foreach (var corner in corners)
            {
                var point = view.WorldToScreenPoint(corner);
                Assert.That(point.z > 0f, Is.True, "ハーネス: 隅 " + corner + " がカメラの後ろにある");
                left = Mathf.Min(left, point.x);
                right = Mathf.Max(right, point.x);
                bottom = Mathf.Min(bottom, point.y);
                top = Mathf.Max(top, point.y);
            }

            return Rect.MinMaxRect(left, bottom, right, top);
        }

        /// <summary>
        /// parent の子に、ローカル座標の中心 localCenter・大きさ localSize の立方体（MeshRenderer）を作る。
        /// 体のメッシュの代わりなので、立方体に付いてくる BoxCollider は外す（Model の箱だけが Collider になる）。
        /// </summary>
        private static MeshRenderer NewLocalCube(string name, Transform parent, Vector3 localCenter, Vector3 localSize)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = localCenter;
            cube.transform.localRotation = Quaternion.identity;
            cube.transform.localScale = localSize;
            return cube.GetComponent<MeshRenderer>();
        }

        /// <summary>移動用の UI（WindowMoveHandle）を作り、ChatPanelPlacement.cs で宣言された ICanvasRaycastFilter の部品をすべて付ける。</summary>
        private List<ICanvasRaycastFilter> NewFilters()
        {
            var filters = new List<ICanvasRaycastFilter>();
            var handle = NewObject("WindowMoveHandle");
            foreach (var filterType in FilterTypes())
            {
                var filter = handle.AddComponent(filterType) as ICanvasRaycastFilter;
                Assert.That(filter, Is.Not.Null, filterType.FullName + " を付けられない");
                filters.Add(filter);
            }

            return filters;
        }

        /// <summary>
        /// チャット画面もアバターも見つからない場面（ChatBot・MenuActions・VRMLoader・Animator・Model という名前の GameObject が無い）であることを確かめ、
        /// そうでなければ SKIP にする。MainCamera タグの有効なカメラはテストの間だけ止め、Camera.main が無い状態にする。
        /// </summary>
        private void RequireCleanScene()
        {
            foreach (var fullName in new[] { "LLMUnitySamples.ChatBot", "MenuActions", "VRMLoader" })
            {
                var found = Object.FindObjectsByType(GameType(fullName), FindObjectsInactive.Include, FindObjectsSortMode.None);
                if (found.Length > 0)
                {
                    Assert.Ignore("開いているシーンに " + fullName + " があり、チャット画面・アバターが無い状態を作れない（" + found.Length + " 個）");
                }
            }

            var animators = Object.FindObjectsByType<Animator>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (animators.Length > 0)
            {
                Assert.Ignore("開いているシーンに Animator があり、アバターが無い状態を作れない（" + animators.Length + " 個）");
            }

            if (GameObject.Find("Model") != null)
            {
                Assert.Ignore("開いているシーンに Model という名前の GameObject があり、作ったアバターが見つかる形にできない");
            }

            // テストを実行するシーンにある MainCamera タグのカメラは、テストの間だけ止めて TearDown で戻す（シーンは保存しない）
            foreach (var camera in Camera.allCameras.Where(camera => camera != null && camera.CompareTag("MainCamera")).ToList())
            {
                camera.enabled = false;
                _disabledCameras.Add(camera);
            }

            if (Camera.main != null)
            {
                Assert.Ignore("開いているシーンの MainCamera タグのカメラ " + Camera.main.name + " を止められず、作ったカメラを Camera.main にできない");
            }
        }

        /// <summary>parent の中心を基準に、中心 (x, y)・大きさ width×height の RectTransform を子に作る（アンカーと pivot は中央）。</summary>
        private static RectTransform NewRect(string name, Transform parent, float x, float y, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>component に宣言された、引数なしの Unity のメッセージ（Awake など）を、宣言されているものだけ順に呼ぶ。</summary>
        private static void SendMessages(Component component, params string[] names)
        {
            foreach (var name in names)
            {
                var method = component.GetType().GetMethod(name, InstanceMembers, null, Type.EmptyTypes, null);
                if (method != null)
                {
                    method.Invoke(component, null);
                }
            }
        }

        /// <summary>Assembly-CSharp（VRMate.WalkPlayer がある assembly）。</summary>
        private static Assembly GameAssembly()
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            return anchor.Assembly;
        }

        private static Type GameType(string fullName)
        {
            var type = GameAssembly().GetType(fullName);
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }

        /// <summary>ChatPanelPlacement の public static AllowsMoveAt(Vector2)。</summary>
        private static MethodInfo AllowsMoveAtMethod()
        {
            var method = GameType("VRMate.ChatPanelPlacement").GetMethod("AllowsMoveAt", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vector2) }, null);
            Assert.That(method, Is.Not.Null, "ChatPanelPlacement に public static AllowsMoveAt(Vector2) が無い");
            return method;
        }

        /// <summary>ChatPanelPlacement.cs で宣言された ICanvasRaycastFilter のクラスのうち、Assembly-CSharp にある VRMate の Component。1 つも無ければテストを失敗させる。</summary>
        private static List<Type> FilterTypes()
        {
            var names = FilterClassNames(Squash(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement")));
            Assert.That(names, Is.Not.Empty, "ChatPanelPlacement.cs に ICanvasRaycastFilter を実装するクラスが無い");

            Type[] types;
            try
            {
                types = GameAssembly().GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types.Where(type => type != null).ToArray();
            }

            var found = types
                .Where(type => names.Contains(type.Name) && type.Namespace == "VRMate")
                .Where(type => typeof(ICanvasRaycastFilter).IsAssignableFrom(type) && typeof(Component).IsAssignableFrom(type) && !type.IsAbstract)
                .ToList();
            Assert.That(found, Is.Not.Empty, "Assembly-CSharp に、ICanvasRaycastFilter を実装する VRMate の Component " + string.Join("・", names) + " が無い");
            return found;
        }

        // ---- ハーネス: ソースの形 ----

        /// <summary>空白を詰めたコードから、ICanvasRaycastFilter を基底の並びに持つクラスの名前を集める。</summary>
        private static List<string> FilterClassNames(string code)
        {
            return new Regex(@"(?<![\w@.])class @?([A-Za-z_]\w*)(?:<[^{;]*?>)?:([^{;]*)\{").Matches(code).Cast<Match>()
                .Where(m => Regex.IsMatch(m.Groups[2].Value, @"(?:^|,)(?:global::)?(?:UnityEngine\.)?ICanvasRaycastFilter(?:,|$)"))
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// 左クリックの if の条件が「Input.GetMouseButtonDown(0) かつ その点で移動を始めてよい」になっているか。
        /// 条件の一番外側の AND の項に両方があり、一番外側に OR と条件演算子が無いときだけ true。
        /// </summary>
        private static bool IsLeftClickWhereAllowed(string condition)
        {
            var operands = Conjuncts(condition);
            return operands != null && operands.Any(operand => LeftButtonDownCall.IsMatch(operand)) && operands.Any(IsAllowed);
        }

        /// <summary>update の位置 index にある targetSize への書き込みが、その点で移動を始めてよいときにだけ行われる形か。</summary>
        private static bool IsWrittenOnlyWhereAllowed(string update, List<IfStatement> statements, int index)
        {
            // 同じブロックの中で、書き込みより前に「移動を始めてはいけない点なら return」がある
            var returnsBefore = statements.Any(statement =>
            {
                if (statement.BodyEnd > index || !IsReturnOnly(statement.Body) || !Disjuncts(statement.Condition).Any(IsNotAllowed))
                {
                    return false;
                }

                var block = InnermostBlock(update, statement.Start);
                return block.Key <= index && index < block.Value;
            });

            // 書き込みを囲む if の条件に「移動を始めてよい点」が AND で入っている
            var guardedByIf = statements.Any(statement =>
                statement.BodyStart <= index && index < statement.BodyEnd && (Conjuncts(statement.Condition) ?? new List<string>()).Any(IsAllowed));

            return returnsBefore || guardedByIf;
        }

        /// <summary>項が AllowsMoveAt(Input.mousePosition) そのもの（== true・!= false との比較を含む）か。</summary>
        private static bool IsAllowed(string operand)
        {
            var value = StripParentheses(operand);
            if (AllowsMoveAtCall.IsMatch(value))
            {
                return true;
            }

            foreach (var pattern in new[] { @"^(.*)==true$", @"^true==(.*)$", @"^(.*)!=false$", @"^false!=(.*)$" })
            {
                var match = Regex.Match(value, pattern);
                if (match.Success && AllowsMoveAtCall.IsMatch(StripParentheses(match.Groups[1].Value)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>項が AllowsMoveAt(Input.mousePosition) の否定（!・== false・!= true との比較を含む）か。</summary>
        private static bool IsNotAllowed(string operand)
        {
            var value = StripParentheses(operand);
            if (value.StartsWith("!", StringComparison.Ordinal) && !value.StartsWith("!=", StringComparison.Ordinal))
            {
                return AllowsMoveAtCall.IsMatch(StripParentheses(value.Substring(1)));
            }

            foreach (var pattern in new[] { @"^(.*)==false$", @"^false==(.*)$", @"^(.*)!=true$", @"^true!=(.*)$" })
            {
                var match = Regex.Match(value, pattern);
                if (match.Success && AllowsMoveAtCall.IsMatch(StripParentheses(match.Groups[1].Value)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsReturnOnly(string body)
        {
            return body == "return;" || body == "{return;}";
        }

        /// <summary>code の直下（{ } の外）にあって、本文で return する if。</summary>
        private static List<IfStatement> TopLevelReturnIfs(string code)
        {
            return IfStatements(code).Where(statement => InnermostBlock(code, statement.Start).Key < 0 && ReturnsInBody(statement.Body)).ToList();
        }

        private static bool ReturnsInBody(string body)
        {
            return Regex.IsMatch(body, @"(?<![\w@])return;");
        }

        /// <summary>空白を詰めたコードの if 文。本文は { } のブロックか、次の ; までの 1 文。</summary>
        private sealed class IfStatement
        {
            public IfStatement(int start, string condition, int bodyStart, int bodyEnd, string body)
            {
                Start = start;
                Condition = condition;
                BodyStart = bodyStart;
                BodyEnd = bodyEnd;
                Body = body;
            }

            public int Start { get; }

            public string Condition { get; }

            public int BodyStart { get; }

            public int BodyEnd { get; }

            public string Body { get; }
        }

        private static List<IfStatement> IfStatements(string code)
        {
            var statements = new List<IfStatement>();
            foreach (Match match in new Regex(@"(?<![\w@.#])if\(").Matches(code))
            {
                var open = match.Index + match.Length - 1;
                var close = Matching(code, open);
                var bodyStart = close + 1;
                Assert.That(bodyStart, Is.LessThan(code.Length), "if の本文が無い: " + code.Substring(match.Index));
                var bodyEnd = code[bodyStart] == '{' ? Matching(code, bodyStart) + 1 : StatementEnd(code, bodyStart) + 1;
                statements.Add(new IfStatement(match.Index, code.Substring(open + 1, close - open - 1), bodyStart, bodyEnd, code.Substring(bodyStart, bodyEnd - bodyStart)));
            }

            return statements;
        }

        /// <summary>start から始まる 1 文の終わりの ; の位置（括弧の中の ; は数えない）。</summary>
        private static int StatementEnd(string code, int start)
        {
            var depth = 0;
            for (var i = start; i < code.Length; i++)
            {
                var c = code[i];
                depth += c == '(' || c == '[' || c == '{' ? 1 : c == ')' || c == ']' || c == '}' ? -1 : 0;
                if (c == ';' && depth == 0)
                {
                    return i;
                }
            }

            Assert.Fail("文の終わりの ; が見つからない: " + code.Substring(start, Math.Min(80, code.Length - start)));
            return -1;
        }

        /// <summary>位置 index を囲む一番内側の { } の範囲（{ の位置, } の次の位置）。囲むものが無ければ (-1, code の長さ)。</summary>
        private static KeyValuePair<int, int> InnermostBlock(string code, int index)
        {
            var opens = new Stack<int>();
            for (var i = 0; i < index; i++)
            {
                if (code[i] == '{')
                {
                    opens.Push(i);
                }
                else if (code[i] == '}' && opens.Count > 0)
                {
                    opens.Pop();
                }
            }

            return opens.Count == 0 ? new KeyValuePair<int, int>(-1, code.Length) : new KeyValuePair<int, int>(opens.Peek(), Matching(code, opens.Peek()) + 1);
        }

        /// <summary>一番外側の括弧を外した式を、一番外側の AND で分けた項。一番外側に OR か条件演算子があれば null。</summary>
        private static List<string> Conjuncts(string expression)
        {
            var value = StripParentheses(expression);
            if (SplitTopLevel(value, "||").Count > 1 || HasTopLevelConditional(value))
            {
                return null;
            }

            return SplitTopLevel(value, "&&").Select(StripParentheses).ToList();
        }

        /// <summary>一番外側の括弧を外した式を、一番外側の OR で分けた項。</summary>
        private static List<string> Disjuncts(string expression)
        {
            var value = StripParentheses(expression);
            return HasTopLevelConditional(value) ? new List<string>() : SplitTopLevel(value, "||").Select(StripParentheses).ToList();
        }

        private static List<string> SplitTopLevel(string expression, string separator)
        {
            var parts = new List<string>();
            var depth = 0;
            var start = 0;
            for (var i = 0; i < expression.Length; i++)
            {
                var c = expression[i];
                depth += c == '(' || c == '[' || c == '{' ? 1 : c == ')' || c == ']' || c == '}' ? -1 : 0;
                if (depth == 0 && string.CompareOrdinal(expression, i, separator, 0, separator.Length) == 0)
                {
                    parts.Add(expression.Substring(start, i - start));
                    start = i + separator.Length;
                    i += separator.Length - 1;
                }
            }

            parts.Add(expression.Substring(start));
            return parts;
        }

        private static bool HasTopLevelConditional(string expression)
        {
            var depth = 0;
            for (var i = 0; i < expression.Length; i++)
            {
                var c = expression[i];
                depth += c == '(' || c == '[' || c == '{' ? 1 : c == ')' || c == ']' || c == '}' ? -1 : 0;
                if (depth == 0 && c == '?' && (i + 1 >= expression.Length || (expression[i + 1] != '.' && expression[i + 1] != '[')))
                {
                    return true;
                }
            }

            return false;
        }

        private static string StripParentheses(string expression)
        {
            var value = expression;
            while (value.Length >= 2 && value[0] == '(' && Matching(value, 0) == value.Length - 1)
            {
                value = value.Substring(1, value.Length - 2);
            }

            return value;
        }

        /// <summary>位置 index の前後を短く切り出す（失敗メッセージ用）。</summary>
        private static string Around(string code, int index)
        {
            var start = Math.Max(0, index - 60);
            return code.Substring(start, Math.Min(code.Length, index + 60) - start);
        }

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

        /// <summary>ソースの一部（クラスの本文）と、ソース全体の中での開始位置。</summary>
        private sealed class Span
        {
            public Span(string text, int start)
            {
                Text = text;
                Start = start;
            }

            public string Text { get; }

            public int Start { get; }
        }

        /// <summary>class name の本文（{ と } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static Span ClassBody(string code, string name)
        {
            var matches = new Regex(@"(?<![\w.])class\s+" + name + @"\b[^{;]*\{").Matches(code);
            Assert.That(matches.Count, Is.EqualTo(1), "class " + name + " の宣言がちょうど 1 つ見つからない");
            var open = matches[0].Index + matches[0].Length - 1;
            var close = Matching(code, open);
            return new Span(code.Substring(open + 1, close - open - 1), open + 1);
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
