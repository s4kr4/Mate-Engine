using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 写す範囲（BodyReach）の決め方 BodyReachRule.Decide。入力は Base レイヤーの状態から読んだ真偽値だけで、
    /// 「いまの状態が Idle か・WindowSit か・遷移中か・行き先が Idle か・WindowSit か」。
    /// 状態は Idle・WindowSit・それ以外（ドラッグ・ダンス・眠るなど）の 3 つ、遷移は なし・行き先 Idle・行き先 WindowSit・行き先それ以外 の 4 つで、
    /// その 12 通りをすべて確かめる。テストの中では状態を "Idle"・"WindowSit"・"Other" の文字列で書き、遷移なしを null で書く。
    /// </summary>
    public class BodyReachTests
    {
        private static BodyReach Decide(string current, string next)
        {
            var inTransition = next != null;
            return BodyReachRule.Decide(current == "Idle", current == "WindowSit", inTransition, next == "Idle", next == "WindowSit");
        }

        /// <summary>遷移中でないときの行き先の値（Animator が返す値）を変えて、行き先を見ていないことを確かめる。</summary>
        private static BodyReach DecideWithoutTransition(string current, string nextValue)
        {
            return BodyReachRule.Decide(current == "Idle", current == "WindowSit", false, nextValue == "Idle", nextValue == "WindowSit");
        }

        // ---- 遷移中でないとき ----

        /// <summary>Base レイヤーが Idle で遷移中でなければ、写す範囲は全身になる（遷移中でないときは行き先の値を見ない）。</summary>
        [TestCase(null)]
        [TestCase("Idle")]
        [TestCase("WindowSit")]
        [TestCase("Other")]
        public void Decide_IsFull_WhenIdleWithoutTransition(string nextValue)
        {
            Assert.That(DecideWithoutTransition("Idle", nextValue), Is.EqualTo(BodyReach.Full), "行き先の値 " + (nextValue ?? "なし"));
        }

        /// <summary>Base レイヤーが WindowSit で遷移中でなければ、写す範囲は上半身になる（遷移中でないときは行き先の値を見ない）。</summary>
        [TestCase(null)]
        [TestCase("Idle")]
        [TestCase("WindowSit")]
        [TestCase("Other")]
        public void Decide_IsUpper_WhenWindowSitWithoutTransition(string nextValue)
        {
            Assert.That(DecideWithoutTransition("WindowSit", nextValue), Is.EqualTo(BodyReach.Upper), "行き先の値 " + (nextValue ?? "なし"));
        }

        // ---- Idle と WindowSit の間の遷移 ----

        /// <summary>Idle と WindowSit の間の遷移中は、行き先が Idle なら全身、WindowSit なら上半身になる。</summary>
        [TestCase("Idle", "Idle", BodyReach.Full)]
        [TestCase("WindowSit", "Idle", BodyReach.Full)]
        [TestCase("Idle", "WindowSit", BodyReach.Upper)]
        [TestCase("WindowSit", "WindowSit", BodyReach.Upper)]
        public void Decide_FollowsTheDestination_WhenTransitioningBetweenIdleAndWindowSit(string current, string next, BodyReach expected)
        {
            Assert.That(Decide(current, next), Is.EqualTo(expected), current + " → " + next);
        }

        // ---- それ以外 ----

        /// <summary>いまの状態か遷移の行き先が Idle でも WindowSit でもなければ、写す範囲はなしになる。</summary>
        [TestCase("Other", null)]
        [TestCase("Other", "Idle")]
        [TestCase("Other", "WindowSit")]
        [TestCase("Other", "Other")]
        [TestCase("Idle", "Other")]
        [TestCase("WindowSit", "Other")]
        public void Decide_IsNone_WhenTheCurrentStateOrTheDestinationIsNeitherIdleNorWindowSit(string current, string next)
        {
            Assert.That(Decide(current, next), Is.EqualTo(BodyReach.None), current + " → " + (next ?? "遷移なし"));
        }
    }
}
