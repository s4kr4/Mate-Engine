using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// ThinkingState は、アバターが考え中かどうかを 1 か所で持つ。
    /// 考え中であるのは、最後に受けた thinking の on のあとに、off・say の再生開始・cancel・切断のどれも起きていないときだけ。
    /// 考え中かどうかが変わったときだけ、変わった後の値で Changed を知らせる。
    /// </summary>
    public class ThinkingStateTests
    {
        private enum Event
        {
            On,
            Off,
            SayStarted,
            Cancel,
            Disconnected,
        }

        private static readonly Event[] Ends = { Event.Off, Event.SayStarted, Event.Cancel, Event.Disconnected };

        /// <summary>Changed で知らされた値を順に記録する。</summary>
        private sealed class Recorder
        {
            public Recorder(ThinkingState state)
            {
                state.Changed += value => Values.Add(value);
            }

            public List<bool> Values { get; } = new List<bool>();
        }

        private static void Apply(ThinkingState state, Event e)
        {
            switch (e)
            {
                case Event.On:
                    state.OnThinking(true);
                    break;
                case Event.Off:
                    state.OnThinking(false);
                    break;
                case Event.SayStarted:
                    state.OnSayStarted();
                    break;
                case Event.Cancel:
                    state.OnCancel();
                    break;
                case Event.Disconnected:
                    state.OnDisconnected();
                    break;
            }
        }

        private static string Show(IEnumerable<Event> events)
        {
            return "[" + string.Join(", ", events) + "]";
        }

        // ---- 作った直後 ----

        /// <summary>作った直後は考え中ではない。</summary>
        [Test]
        public void New_IsNotThinking()
        {
            Assert.That(new ThinkingState().IsThinking, Is.False);
        }

        // ---- on で考え中になる ----

        /// <summary>on を受けると考え中になり、true を 1 回知らせる。</summary>
        [Test]
        public void OnThinkingTrue_StartsThinkingAndNotifiesTrueOnce()
        {
            var state = new ThinkingState();
            var recorder = new Recorder(state);

            state.OnThinking(true);

            Assert.That(state.IsThinking, Is.True);
            Assert.That(recorder.Values, Is.EqualTo(new[] { true }));
        }

        /// <summary>on が続いても考え中のままで、知らせは最初の 1 回だけ。</summary>
        [TestCase(2)]
        [TestCase(5)]
        public void OnThinkingTrue_NotifiesOnlyOnce_WhenRepeated(int times)
        {
            var state = new ThinkingState();
            var recorder = new Recorder(state);

            for (var i = 0; i < times; i++)
            {
                state.OnThinking(true);
            }

            Assert.That(state.IsThinking, Is.True);
            Assert.That(recorder.Values, Is.EqualTo(new[] { true }), "on を " + times + " 回");
        }

        // ---- off・say の再生開始・cancel・切断で考え中が終わる ----

        /// <summary>考え中に off・say の再生開始・cancel・切断のどれかが起きると考え中が終わり、false を 1 回知らせる。</summary>
        [Test]
        public void EachEnd_EndsThinkingAndNotifiesFalseOnce()
        {
            foreach (var end in Ends)
            {
                var state = new ThinkingState();
                state.OnThinking(true);
                var recorder = new Recorder(state);

                Apply(state, end);

                Assert.That(state.IsThinking, Is.False, end.ToString());
                Assert.That(recorder.Values, Is.EqualTo(new[] { false }), end.ToString());
            }
        }

        /// <summary>考え中でないときの off・say の再生開始・cancel・切断は、何も変えず何も知らせない（off だけが来た場合を含む）。</summary>
        [Test]
        public void EachEnd_DoesNothing_WhenNotThinking()
        {
            foreach (var end in Ends)
            {
                var state = new ThinkingState();
                var recorder = new Recorder(state);

                Apply(state, end);
                Apply(state, end);

                Assert.That(state.IsThinking, Is.False, end.ToString());
                Assert.That(recorder.Values, Is.Empty, end.ToString());
            }
        }

        /// <summary>考え中が終わった後の on で、また考え中になる。</summary>
        [Test]
        public void OnThinkingTrue_StartsThinkingAgain_AfterEachEnd()
        {
            foreach (var end in Ends)
            {
                var state = new ThinkingState();
                var recorder = new Recorder(state);

                state.OnThinking(true);
                Apply(state, end);
                state.OnThinking(true);

                Assert.That(state.IsThinking, Is.True, end.ToString());
                Assert.That(recorder.Values, Is.EqualTo(new[] { true, false, true }), end.ToString());
            }
        }

        /// <summary>on のあと何も来なければ、考え中のまま。</summary>
        [Test]
        public void IsThinking_StaysTrue_WhenNothingFollowsOn()
        {
            var state = new ThinkingState();
            var recorder = new Recorder(state);

            state.OnThinking(true);

            for (var i = 0; i < 10; i++)
            {
                Assert.That(state.IsThinking, Is.True, "読んだ回数 " + (i + 1));
            }

            Assert.That(recorder.Values, Is.EqualTo(new[] { true }));
        }

        /// <summary>購読者がいなくても、どの順で呼んでも例外を出さない。</summary>
        [Test]
        public void Events_DoNotThrow_WithoutSubscribers()
        {
            var state = new ThinkingState();

            Assert.DoesNotThrow(() =>
            {
                foreach (var e in new[] { Event.Off, Event.On, Event.On, Event.SayStarted, Event.Cancel, Event.On, Event.Disconnected, Event.Disconnected })
                {
                    Apply(state, e);
                }
            });
            Assert.That(state.IsThinking, Is.False);
        }

        // ---- 判定の不変条件 ----

        /// <summary>
        /// どんな順と連続でも、考え中であるのは最後の on のあとに終わりの知らせが 1 つも無いときだけで、
        /// 知らせは考え中かどうかが変わったときだけ、変わった後の値で届く。
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(20261130)]
        public void IsThinking_IsTrueOnlyWhenNoEndFollowedTheLastOn_ForRandomSequences(int seed)
        {
            var random = new Random(seed);
            var all = (Event[])Enum.GetValues(typeof(Event));

            for (var round = 0; round < 200; round++)
            {
                var state = new ThinkingState();
                var recorder = new Recorder(state);
                var events = new List<Event>();
                var expectedNotices = new List<bool>();
                var previous = false;

                var length = random.Next(1, 30);
                for (var i = 0; i < length; i++)
                {
                    var e = all[random.Next(all.Length)];
                    events.Add(e);
                    Apply(state, e);

                    var lastOn = events.LastIndexOf(Event.On);
                    var expected = lastOn >= 0 && events.Skip(lastOn + 1).All(x => x == Event.On);
                    Assert.That(state.IsThinking, Is.EqualTo(expected), "seed " + seed + " round " + round + ": " + Show(events));

                    if (expected != previous)
                    {
                        expectedNotices.Add(expected);
                        previous = expected;
                    }

                    Assert.That(recorder.Values, Is.EqualTo(expectedNotices), "seed " + seed + " round " + round + ": " + Show(events));
                }
            }
        }
    }
}
