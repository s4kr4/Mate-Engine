using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace VRMate.Tests
{
    /// <summary>
    /// ChatPanelPlacement が左右を切り替えるときだけ、本家の SwingController の追従を速くすることを確かめる。
    /// ApplySide(ChatPanelSideKind) がチャット画面の entry の baseOffset.x の符号を実際に変えたとき、その entry の smoothness を 0.85 にし、そのときの Time.unscaledTime を覚える。
    /// 戻す処理はインスタンスのメソッド RestoreSwingSmoothness(float now) で、now が「変えた時刻 + 0.5」以上なら smoothness を元の値（entry を最初に見つけたときの値）に戻す。
    /// Update は確認の周期でこれを Time.unscaledTime で呼ぶ。速くしている間にもう一度切り替えると覚える時刻を新しくし、元の値は最初の値のまま。
    /// 側が変わらない ApplySide・何も書かない ApplySide では smoothness を変えず、チャット画面を追う entry が無いときはどの entry の smoothness も変えない。
    /// ChatPanelPlacement が破棄・無効になったら（OnDestroy・OnDisable）、速くしたままの smoothness を元の値に戻す。
    /// EditMode の [Test] の中では Time.unscaledTime が進まないので、ApplySide を呼ぶ直前の Time.unscaledTime を変えた時刻として、
    /// RestoreSwingSmoothness に時刻を渡して確かめる。Update を通る経路と、2 回目の切り替えの時刻は、プレイヤーループを回して Time.unscaledTime が進むのを待つ
    /// [UnityTest] で確かめ、進まない環境では SKIP にする。場面は ChatPanelPlacementSwingTests と同じ（SwingKind.ChatEntry では、チャット画面の entry は覚えた baseOffset.x が負で、左（Default）の側にある）。
    /// </summary>
    public partial class ChatPanelPlacementTests
    {
        // 切り替えるときの smoothness。60fps で約 0.25 秒で寄る
        private const float FastSwingSmoothness = 0.85f;

        // 速くしてから元に戻すまでの秒数（Time.unscaledTime）
        private const float FastSwingSeconds = 0.5f;

        // 0.5 秒未満の確認として渡す、変えた時刻からの秒数
        private const float JustBeforeFastSwingEnds = 0.49f;

        // [UnityTest] で Time.unscaledTime が進むのを待つ上限（実時間の秒）
        private const double UnscaledWaitTimeout = 5.0;

        // ---- 切り替えた直後の smoothness ----

        /// <summary>
        /// 覚えた側（左）から右へ切り替えた直後、チャット画面の entry の smoothness は元の値（0.975・0.9・0.5）によらず 0.85 になり、
        /// ほかの entry とチャット画面の entry の smoothness・baseOffset 以外のフィールドは変わらない。
        /// </summary>
        [TestCase(SceneSwingSmoothness)]
        [TestCase(0.9f)]
        [TestCase(0.5f)]
        public void SwitchingSide_SetsChatEntrySmoothnessToFast(float original)
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, original);
            swing.Learn();
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(original), "ハーネス: 切り替える前の smoothness");
            var entryBefore = Snapshot(swing.ChatEntry);
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();

            // Act
            SwitchSide(swing, ChatPanelSideKind.Opposite);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "右へ切り替えた直後の smoothness（元の値 " + original.ToString("R") + "）");
            ExpectSameFields(entryBefore, Snapshot(swing.ChatEntry), SwingEntryUntouchedFields, "チャット画面の entry");
            ExpectOthersUnchanged(swing, othersBefore);
        }

        /// <summary>右へ切り替えた後に左へ切り替えた直後も（元の値に戻った後の 2 回目の切り替えでも）、smoothness は 0.85 になる。</summary>
        [Test]
        public void SwitchingBackAfterRestoring_SetsSmoothnessToFastAgain()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            swing.Learn();
            var changed = SwitchSide(swing, ChatPanelSideKind.Opposite);
            CheckRestore(swing.Scene, changed + FastSwingSeconds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "右へ切り替えて 0.5 秒の確認の後の smoothness");

            // Act
            SwitchSide(swing, ChatPanelSideKind.Default);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "元の値に戻った後に左へ切り替えた直後の smoothness");
        }

        /// <summary>
        /// 右へ切り替えた後に SwingController の LateUpdate を 15 回（60fps で 0.25 秒）呼ぶと、チャット画面は右の落ち着く位置（頭の位置 ＋ 覚えた値の絶対値）までの残りが
        /// 切り替えた時の 1 割未満になる（smoothness 0.975 のままなら 7 割近く残る）。
        /// </summary>
        [Test]
        public void SwitchingSide_PanelReachesChosenSideWithinQuarterSecond()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry);
            var magnitude = Mathf.Abs(swing.Learn().x);
            var panel = swing.Scene.Panel;
            var start = panel.anchoredPosition.x;

            // Act
            SwitchSide(swing, ChatPanelSideKind.Opposite);
            var target = swing.HeadLocal().x + magnitude;
            Assert.That(Mathf.Abs(target - start), Is.GreaterThan(100f), "ハーネス: 切り替えた時のチャット画面が右の落ち着く位置に近すぎる");
            swing.Frames(15);

            // Assert
            var remaining = Mathf.Abs(target - panel.anchoredPosition.x) / Mathf.Abs(target - start);
            Assert.That(remaining, Is.LessThan(0.1f),
                "LateUpdate 15 回の後の anchoredPosition.x " + panel.anchoredPosition.x.ToString("R") + " から右の落ち着く位置 " + target.ToString("R") + " までの残り（切り替えた時 " + start.ToString("R") + " からの割合）");
        }

        // ---- 元の値に戻す時刻 ----

        /// <summary>
        /// 右へ切り替えてから 0.5 秒未満の確認（0 秒・0.49 秒）では smoothness は 0.85 のままで、0.5 秒の確認で entry を最初に見つけたときの値（0.975・0.9・0.5）に戻り、
        /// その後の確認（3 秒）でも元の値のまま。ほかの entry は変わらない。
        /// </summary>
        [TestCase(SceneSwingSmoothness)]
        [TestCase(0.9f)]
        [TestCase(0.5f)]
        public void FastSmoothness_KeptUnderHalfSecondAndRestoredAtHalfSecond(float original)
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, original);
            swing.Learn();
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();
            var changed = SwitchSide(swing, ChatPanelSideKind.Opposite);

            // Act・Assert
            CheckRestore(swing.Scene, changed);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "切り替えた時刻の確認の後の smoothness");

            CheckRestore(swing.Scene, changed + JustBeforeFastSwingEnds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "0.49 秒の確認の後の smoothness");

            CheckRestore(swing.Scene, changed + FastSwingSeconds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(original), "0.5 秒の確認の後の smoothness（元の値 " + original.ToString("R") + "）");

            CheckRestore(swing.Scene, changed + 3f);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(original), "3 秒の確認の後の smoothness（元の値 " + original.ToString("R") + "）");
            ExpectOthersUnchanged(swing, othersBefore);
        }

        /// <summary>右へ切り替えてから最初の確認が 3 秒後でも、smoothness は元の値（0.9）に戻る。</summary>
        [Test]
        public void FastSmoothness_RestoredByFirstCheckLongAfter()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            swing.Learn();
            var changed = SwitchSide(swing, ChatPanelSideKind.Opposite);

            // Act
            CheckRestore(swing.Scene, changed + 3f);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "3 秒後の最初の確認の後の smoothness");
        }

        /// <summary>Update は確認のたびに、Time.unscaledTime を渡して RestoreSwingSmoothness を呼ぶ。</summary>
        [Test]
        public void Update_ChecksRestoreWithUnscaledTime()
        {
            var update = Squash(FindVoidMethodBody(ClassBody(ReadCode(PlacementOverrideVariable, PlacementRelativePath, "ChatPanelPlacement"), "ChatPanelPlacement"), "Update"));

            var calls = new Regex(@"(?<![\w.@])@?RestoreSwingSmoothness\((?:@?now:)?(?:UnityEngine\.)?Time\.unscaledTime\)").Matches(update).Count;

            Assert.That(calls, Is.GreaterThan(0), "Update に RestoreSwingSmoothness(Time.unscaledTime) の呼び出しが無い:\n  " + update);
        }

        /// <summary>
        /// Time.unscaledTime が進む所で、右へ切り替えてから 0.2 秒以上 0.5 秒未満の Update の確認では smoothness は 0.85 のままで、0.5 秒より後の Update の確認で元の値（0.9）に戻る。
        /// Time.unscaledTime が進まない（実時間で 5 秒待っても 0.2 秒・0.6 秒まで進まない）環境と、1 フレームで 0.3 秒以上進む環境では SKIP。
        /// </summary>
        [UnityTest]
        public IEnumerator Update_RestoresSmoothnessOnFirstCheckPastHalfSecond()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            swing.Learn();
            var changed = SwitchSide(swing, ChatPanelSideKind.Opposite);

            // Act・Assert: 0.5 秒未満
            var watch = Stopwatch.StartNew();
            while (Time.unscaledTime < changed + 0.2f && watch.Elapsed.TotalSeconds < UnscaledWaitTimeout)
            {
                // EditMode では、プレイヤーループが回らないと Time.unscaledTime が進まない
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }

            RequireUnscaledReached(changed + 0.2f, watch);
            if (Time.unscaledTime >= changed + FastSwingSeconds)
            {
                Assert.Ignore("1 フレームで Time.unscaledTime が 0.3 秒以上進み、0.5 秒未満の確認を作れない（" + (Time.unscaledTime - changed).ToString("R") + " 秒）");
            }

            SendMessages(swing.Scene.Placement, "Update");
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "切り替えて " + (Time.unscaledTime - changed).ToString("R") + " 秒の Update の後の smoothness");

            // Act・Assert: 0.5 秒より後
            while (Time.unscaledTime < changed + 0.6f && watch.Elapsed.TotalSeconds < UnscaledWaitTimeout)
            {
                // EditMode では、プレイヤーループが回らないと Time.unscaledTime が進まない
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }

            RequireUnscaledReached(changed + 0.6f, watch);
            SendMessages(swing.Scene.Placement, "Update");
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "切り替えて " + (Time.unscaledTime - changed).ToString("R") + " 秒の Update の後の smoothness");
        }

        // ---- 側が変わらない・何も書かない ApplySide ----

        /// <summary>覚えた側（左）と同じ側を 2 回当てても、smoothness は元の値（0.975・0.9）のまま。</summary>
        [TestCase(SceneSwingSmoothness)]
        [TestCase(0.9f)]
        public void SameSide_DoesNotChangeSmoothness(float original)
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, original);
            var learned = swing.Learn();

            // Act
            SwitchSide(swing, ChatPanelSideKind.Default);
            SwitchSide(swing, ChatPanelSideKind.Default);

            // Assert
            Assert.That(BaseOffset(swing.ChatEntry).x, Is.EqualTo(learned.x), "ハーネス: 同じ側を当てて baseOffset.x が変わった");
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(original), "覚えた側と同じ側を当てた後の smoothness");
        }

        /// <summary>右へ切り替えて元の値（0.9）に戻った後で、もう一度右を当てても smoothness は元の値のまま。</summary>
        [Test]
        public void SameSideAfterRestoring_DoesNotChangeSmoothness()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            swing.Learn();
            var changed = SwitchSide(swing, ChatPanelSideKind.Opposite);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "右へ切り替えた直後の smoothness");
            CheckRestore(swing.Scene, changed + FastSwingSeconds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "0.5 秒の確認の後の smoothness");

            // Act
            SwitchSide(swing, ChatPanelSideKind.Opposite);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "元の値に戻った後に同じ側（右）を当てた後の smoothness");
        }

        /// <summary>SwingController がまだ baseOffset を覚えていない間に右・左を当てても（何も書かない ApplySide）、smoothness は元の値（0.9）のまま。</summary>
        [Test]
        public void BeforeLearning_DoesNotChangeSmoothness()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            Assert.That((bool)SwingEntryField(swing.ChatEntry, "hasBaseOffset"), Is.False, "ハーネス: LateUpdate の前に hasBaseOffset が true");

            // Act
            SwitchSide(swing, ChatPanelSideKind.Opposite);
            SwitchSide(swing, ChatPanelSideKind.Default);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "覚える前に右・左を当てた後の smoothness");
        }

        // ---- 速くしている間にもう一度切り替える ----

        /// <summary>
        /// 右へ切り替えて速くしている間に左へ切り替えても smoothness は 0.85 のままで、0.5 秒の確認で戻す値は最初に覚えた値（0.9・0.5）であって 0.85 ではない。
        /// </summary>
        [TestCase(0.9f)]
        [TestCase(0.5f)]
        public void SwitchingAgainWhileFast_RestoresFirstOriginal(float original)
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, original);
            swing.Learn();
            SwitchSide(swing, ChatPanelSideKind.Opposite);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "右へ切り替えた直後の smoothness");

            // Act
            var changed = SwitchSide(swing, ChatPanelSideKind.Default);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "速くしている間に左へ切り替えた直後の smoothness");
            CheckRestore(swing.Scene, changed + FastSwingSeconds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(original), "2 回目の切り替えから 0.5 秒の確認の後の smoothness（最初に覚えた値 " + original.ToString("R") + "）");
        }

        /// <summary>
        /// Time.unscaledTime が進む所で、右へ切り替えて速くしている間に 0.1 秒以上たってから左へ切り替えると、1 回目から 0.5 秒・2 回目から 0.49 秒の確認では 0.85 のままで、
        /// 2 回目から 0.5 秒の確認で最初に覚えた値（0.9）に戻る。Time.unscaledTime が進まない（5 秒待っても 0.1 秒進まない）環境では SKIP。
        /// </summary>
        [UnityTest]
        public IEnumerator SwitchingAgainWhileFast_RestoresHalfSecondAfterSecondSwitch()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            swing.Learn();
            var first = SwitchSide(swing, ChatPanelSideKind.Opposite);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "右へ切り替えた直後の smoothness");

            var watch = Stopwatch.StartNew();
            while (Time.unscaledTime < first + 0.1f && watch.Elapsed.TotalSeconds < UnscaledWaitTimeout)
            {
                // EditMode では、プレイヤーループが回らないと Time.unscaledTime が進まない
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }

            RequireUnscaledReached(first + 0.1f, watch);

            // Act
            var second = SwitchSide(swing, ChatPanelSideKind.Default);

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "速くしている間に左へ切り替えた直後の smoothness");

            CheckRestore(swing.Scene, first + FastSwingSeconds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness),
                "1 回目から 0.5 秒（2 回目から " + (first + FastSwingSeconds - second).ToString("R") + " 秒）の確認の後の smoothness");

            CheckRestore(swing.Scene, second + JustBeforeFastSwingEnds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "2 回目から 0.49 秒の確認の後の smoothness");

            CheckRestore(swing.Scene, second + FastSwingSeconds);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "2 回目から 0.5 秒の確認の後の smoothness（最初に覚えた値 0.9）");
        }

        // ---- 破棄・無効になったとき ----

        /// <summary>右へ切り替えて速くしている間に ChatPanelPlacement が破棄される（OnDestroy）と、smoothness は元の値（0.975・0.9）に戻り、ほかの entry は変わらない。</summary>
        [TestCase(SceneSwingSmoothness)]
        [TestCase(0.9f)]
        public void DestroyedWhileFast_RestoresOriginal(float original)
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, original);
            swing.Learn();
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();
            SwitchSide(swing, ChatPanelSideKind.Opposite);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "右へ切り替えた直後の smoothness");

            // Act
            InvokeMessage(swing.Scene.Placement, "OnDestroy");

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(original), "破棄された後の smoothness（元の値 " + original.ToString("R") + "）");
            ExpectOthersUnchanged(swing, othersBefore);
        }

        /// <summary>右へ切り替えて速くしている間に ChatPanelPlacement が無効になる（OnDisable）と、smoothness は元の値（0.9）に戻る。</summary>
        [Test]
        public void DisabledWhileFast_RestoresOriginal()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.ChatEntry, 0.9f);
            swing.Learn();
            SwitchSide(swing, ChatPanelSideKind.Opposite);
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(FastSwingSmoothness), "右へ切り替えた直後の smoothness");

            // Act
            InvokeMessage(swing.Scene.Placement, "OnDisable");

            // Assert
            Assert.That(Smoothness(swing.ChatEntry), Is.EqualTo(0.9f), "無効になった後の smoothness");
        }

        // ---- チャット画面を追う entry が無いとき ----

        /// <summary>
        /// チャット画面を追う entry が無いときは、右・左・右を当てて、0.5 秒・3 秒の確認をし、無効・破棄しても、どの SwingFollowEntry の smoothness（0.6・0.7）も変わらない。
        /// </summary>
        [Test]
        public void NoChatEntry_DoesNotChangeAnySmoothness()
        {
            // Arrange
            var swing = ArrangeSwing(SwingKind.OtherEntriesOnly);
            SetSwingEntryField(swing.OtherEntries[0], "smoothness", 0.6f);
            SetSwingEntryField(swing.OtherEntries[1], "smoothness", 0.7f);
            swing.Frames(1);
            Assert.That((bool)SwingEntryField(swing.OtherEntries[0], "hasBaseOffset"), Is.True, "ハーネス: ほかの画面の entry が baseOffset を覚えていない");
            var othersBefore = swing.OtherEntries.Select(Snapshot).ToList();

            // Act
            var changed = Time.unscaledTime;
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);
            ApplySide(swing.Scene, ChatPanelSideKind.Default);
            ApplySide(swing.Scene, ChatPanelSideKind.Opposite);
            Assert.That(swing.Scene.Panel.anchoredPosition.x, Is.EqualTo(-ScenePanelX), "ハーネス: entry が無いのに anchoredPosition.x を右に書いていない");
            CheckRestore(swing.Scene, changed + FastSwingSeconds);
            CheckRestore(swing.Scene, changed + 3f);
            InvokeMessage(swing.Scene.Placement, "OnDisable");
            InvokeMessage(swing.Scene.Placement, "OnDestroy");

            // Assert
            ExpectOthersUnchanged(swing, othersBefore);
        }

        // ---- ハーネス: 時刻と smoothness ----

        /// <summary>
        /// 側を当て、当てる直前の Time.unscaledTime（ChatPanelPlacement が覚える時刻）を返す。当てる間に Time.unscaledTime が進まないことと、
        /// baseOffset を覚えた後なら baseOffset.x が当てた側の符号になったことを確かめる。
        /// </summary>
        private static float SwitchSide(SwingScene swing, ChatPanelSideKind side)
        {
            var now = Time.unscaledTime;
            ApplySide(swing.Scene, side);
            Assert.That(Time.unscaledTime, Is.EqualTo(now), "ハーネス: 側を当てる間に Time.unscaledTime が進んだ");
            if ((bool)SwingEntryField(swing.ChatEntry, "hasBaseOffset"))
            {
                var x = BaseOffset(swing.ChatEntry).x;
                Assert.That(side == ChatPanelSideKind.Default ? x < 0f : x > 0f, Is.True, "ハーネス: " + side + " を当てた後の baseOffset.x " + x.ToString("R") + " の符号が側と違う");
            }

            return now;
        }

        /// <summary>Time.unscaledTime が until に届いていなければ、待った実時間とともに SKIP にする。</summary>
        private static void RequireUnscaledReached(float until, Stopwatch watch)
        {
            if (Time.unscaledTime < until)
            {
                Assert.Ignore("EditMode で Time.unscaledTime が進まない（実時間 " + watch.Elapsed.TotalSeconds.ToString("F1") + " 秒待って " + Time.unscaledTime.ToString("R") + "、待つ時刻 " + until.ToString("R") + "）");
            }
        }

        private static float Smoothness(object entry)
        {
            return (float)SwingEntryField(entry, "smoothness");
        }

        /// <summary>ChatPanelPlacement の RestoreSwingSmoothness(float now)（public でも private でもよい）を now で呼ぶ。</summary>
        private static void CheckRestore(ArrangedScene scene, float now)
        {
            var method = GameType("VRMate.ChatPanelPlacement").GetMethod("RestoreSwingSmoothness", InstanceMembers, null, new[] { typeof(float) }, null);
            Assert.That(method, Is.Not.Null, "ChatPanelPlacement にインスタンスのメソッド RestoreSwingSmoothness(float) が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(void)), "RestoreSwingSmoothness の戻り値が void ではない");
            method.Invoke(scene.Placement, new object[] { now });
        }

        /// <summary>component に宣言された、引数なしの Unity のメッセージ name を呼ぶ。宣言されていなければテストを失敗させる。</summary>
        private static void InvokeMessage(Component component, string name)
        {
            var method = component.GetType().GetMethod(name, InstanceMembers, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, component.GetType().Name + " に " + name + "() が無い");
            method.Invoke(component, null);
        }
    }
}
