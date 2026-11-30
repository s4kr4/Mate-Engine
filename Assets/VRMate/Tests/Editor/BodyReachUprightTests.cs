using System.Collections.Generic;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 腰の傾きの判定を受ける写す範囲の決め方 BodyReachRule.Decide（6 つ目の引数 upright が「腰が起きている判定か」）。
    /// 上半身になる場面（WindowSit、遷移中なら行き先が WindowSit）では、倒れている判定なら なし にする。全身と なし は腰の傾きの判定によらない。
    /// 状態は Idle・WindowSit・それ以外 の 3 つ、遷移は なし・行き先 Idle・行き先 WindowSit・行き先それ以外 の 4 つで、
    /// その 12 通りを、起きている判定・倒れている判定の両方で確かめる。
    /// テストの中では状態を "Idle"・"WindowSit"・"Other" の文字列で書き、遷移なしを null で書く。
    /// </summary>
    public class BodyReachUprightTests
    {
        private static readonly string[] States = { "Idle", "WindowSit", "Other" };
        private static readonly string[] Transitions = { null, "Idle", "WindowSit", "Other" };

        /// <summary>腰が起きている判定のときに期待する写す範囲（元の完了条件 1〜4）。この表は実装の 5 引数の形とは別に書く。</summary>
        private static readonly Dictionary<string, BodyReach> UprightExpected = new Dictionary<string, BodyReach>
        {
            { "Idle → (遷移なし)", BodyReach.Full },
            { "Idle → Idle", BodyReach.Full },
            { "Idle → WindowSit", BodyReach.Upper },
            { "Idle → Other", BodyReach.None },
            { "WindowSit → (遷移なし)", BodyReach.Upper },
            { "WindowSit → Idle", BodyReach.Full },
            { "WindowSit → WindowSit", BodyReach.Upper },
            { "WindowSit → Other", BodyReach.None },
            { "Other → (遷移なし)", BodyReach.None },
            { "Other → Idle", BodyReach.None },
            { "Other → WindowSit", BodyReach.None },
            { "Other → Other", BodyReach.None },
        };

        /// <summary>腰が倒れている判定のときに期待する写す範囲。</summary>
        private static readonly Dictionary<string, BodyReach> LyingExpected = new Dictionary<string, BodyReach>
        {
            { "Idle → (遷移なし)", BodyReach.Full },
            { "Idle → Idle", BodyReach.Full },
            { "Idle → WindowSit", BodyReach.None },
            { "Idle → Other", BodyReach.None },
            { "WindowSit → (遷移なし)", BodyReach.None },
            { "WindowSit → Idle", BodyReach.Full },
            { "WindowSit → WindowSit", BodyReach.None },
            { "WindowSit → Other", BodyReach.None },
            { "Other → (遷移なし)", BodyReach.None },
            { "Other → Idle", BodyReach.None },
            { "Other → WindowSit", BodyReach.None },
            { "Other → Other", BodyReach.None },
        };

        private static string Label(string current, string next)
        {
            return current + " → " + (next ?? "(遷移なし)");
        }

        private static BodyReach Decide(string current, string next, bool upright)
        {
            var inTransition = next != null;
            return BodyReachRule.Decide(current == "Idle", current == "WindowSit", inTransition, next == "Idle", next == "WindowSit", upright);
        }

        /// <summary>遷移中でないときの行き先の値（Animator が返す値）を変えて、行き先を見ていないことを確かめる。</summary>
        private static BodyReach DecideWithoutTransition(string current, string nextValue, bool upright)
        {
            return BodyReachRule.Decide(current == "Idle", current == "WindowSit", false, nextValue == "Idle", nextValue == "WindowSit", upright);
        }

        // ---- 倒れている判定 ----

        /// <summary>Base レイヤーが WindowSit（遷移中なら行き先が WindowSit）で、倒れている判定なら、写す範囲はなしになる。</summary>
        [TestCase("WindowSit", null)]
        [TestCase("WindowSit", "WindowSit")]
        [TestCase("Idle", "WindowSit")]
        public void Decide_IsNone_WhenSittingAndLying(string current, string next)
        {
            Assert.That(Decide(current, next, false), Is.EqualTo(BodyReach.None), Label(current, next));
        }

        /// <summary>Base レイヤーが WindowSit で遷移中でなければ、倒れている判定のとき、行き先の値によらず写す範囲はなしになる。</summary>
        [TestCase(null)]
        [TestCase("Idle")]
        [TestCase("WindowSit")]
        [TestCase("Other")]
        public void Decide_IsNone_WhenWindowSitWithoutTransitionAndLying_WhateverTheDestinationValue(string nextValue)
        {
            Assert.That(DecideWithoutTransition("WindowSit", nextValue, false), Is.EqualTo(BodyReach.None), "行き先の値 " + (nextValue ?? "なし"));
        }

        // ---- 全身は腰の傾きを見ない ----

        /// <summary>Base レイヤーが Idle（遷移中なら行き先が Idle）なら、腰の傾きの判定によらず、写す範囲は全身になる。</summary>
        [TestCase("Idle", null, true)]
        [TestCase("Idle", null, false)]
        [TestCase("Idle", "Idle", true)]
        [TestCase("Idle", "Idle", false)]
        [TestCase("WindowSit", "Idle", true)]
        [TestCase("WindowSit", "Idle", false)]
        public void Decide_IsFull_WhenIdleWhateverTheTilt(string current, string next, bool upright)
        {
            Assert.That(Decide(current, next, upright), Is.EqualTo(BodyReach.Full), Label(current, next) + " upright " + upright);
        }

        /// <summary>Base レイヤーが Idle で遷移中でなければ、腰の傾きの判定と行き先の値によらず、写す範囲は全身になる。</summary>
        [TestCase(null)]
        [TestCase("Idle")]
        [TestCase("WindowSit")]
        [TestCase("Other")]
        public void Decide_IsFull_WhenIdleWithoutTransition_WhateverTheTiltAndTheDestinationValue(string nextValue)
        {
            Assert.That(DecideWithoutTransition("Idle", nextValue, true), Is.EqualTo(BodyReach.Full), "起きている 行き先の値 " + (nextValue ?? "なし"));
            Assert.That(DecideWithoutTransition("Idle", nextValue, false), Is.EqualTo(BodyReach.Full), "倒れている 行き先の値 " + (nextValue ?? "なし"));
        }

        // ---- 起きている判定は元の決め方と同じ ----

        /// <summary>起きている判定のときの写す範囲は、元の完了条件 1〜4 と同じになる（12 通りすべて）。</summary>
        [Test]
        public void Decide_MatchesTheOriginalRule_WhenUpright()
        {
            var checkedCount = 0;
            foreach (var current in States)
            {
                foreach (var next in Transitions)
                {
                    var label = Label(current, next);
                    Assert.That(Decide(current, next, true), Is.EqualTo(UprightExpected[label]), label);

                    var inTransition = next != null;
                    var original = BodyReachRule.Decide(current == "Idle", current == "WindowSit", inTransition, next == "Idle", next == "WindowSit");
                    Assert.That(Decide(current, next, true), Is.EqualTo(original), label + "（5 引数の形と違う）");
                    checkedCount++;
                }
            }

            Assert.That(checkedCount, Is.EqualTo(12));
        }

        // ---- 全組み合わせ ----

        /// <summary>
        /// 状態 3 通り × 遷移 4 通り × 腰の傾きの判定 2 通りのすべてで、倒れている判定は上半身だけをなしに変え、全身となしは判定によらず同じになる。
        /// </summary>
        [Test]
        public void Decide_TurnsOnlyUpperIntoNone_WhenLying_ForEveryCombination()
        {
            var checkedCount = 0;
            var sawUpperTurnedNone = 0;
            foreach (var current in States)
            {
                foreach (var next in Transitions)
                {
                    var label = Label(current, next);
                    var upright = Decide(current, next, true);
                    var lying = Decide(current, next, false);

                    Assert.That(upright, Is.EqualTo(UprightExpected[label]), label + " 起きている");
                    Assert.That(lying, Is.EqualTo(LyingExpected[label]), label + " 倒れている");
                    Assert.That(lying, Is.EqualTo(upright == BodyReach.Upper ? BodyReach.None : upright), label + "（上半身以外が判定で変わった）");

                    if (upright == BodyReach.Upper)
                    {
                        sawUpperTurnedNone++;
                    }

                    checkedCount += 2;
                }
            }

            Assert.That(checkedCount, Is.EqualTo(24));
            Assert.That(sawUpperTurnedNone, Is.EqualTo(3), "上半身になる場面は WindowSit・Idle → WindowSit・WindowSit → WindowSit の 3 つ");
        }
    }
}
