using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// SpeechSequencer のツールの印（OnTools）。
    /// OnTools は、say の再生中や待ちがあっても待ちの列に入れず、すぐ ShowToolMarks を 1 つだけ出す。ShowToolMarks には
    /// 今の接続の番号（その時点の AppendText と同じ番号。切断のたびに変わる）と、届いた turn と calls（順番と値そのまま）が付く。
    /// 待ちの列・再生・started と played の送信は、OnTools が無かったときと変わらず、頭脳へは何も送らない。
    /// </summary>
    public class SpeechSequencerToolsTests
    {
        private static readonly string ValidAudio = WavBuilder.Pcm16Base64(new short[] { 0, 1000, -1000, 2000, -2000, 0 }, channels: 1, sampleRate: 24000);

        private const string DefaultCalls = "[{\"name\":\"current_time\",\"ok\":true},{\"name\":null,\"ok\":false},{\"name\":\"web__search\",\"ok\":true}]";

        private static SayMessage Say(long id, long turn, string text, bool audio)
        {
            var json = "{\"type\":\"say\",\"id\":" + id + ",\"turn\":" + turn + ",\"text\":" + TestJson.Quote(text)
                + (audio ? ",\"audio\":" + TestJson.Quote(ValidAudio) : string.Empty)
                + "}";
            var say = BrainProtocol.Parse(json) as SayMessage;
            Assert.That(say, Is.Not.Null, "テスト用の say を作れない: " + json);
            return say;
        }

        private static ToolsMessage Tools(string turnLiteral, string callsJson = DefaultCalls)
        {
            var json = "{\"type\":\"tools\",\"turn\":" + turnLiteral + ",\"calls\":" + callsJson + "}";
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<ToolsMessage>(), "テスト用の tools を作れない: " + json);
            return (ToolsMessage)message;
        }

        private static ToolsMessage Tools(long turn, string callsJson = DefaultCalls)
        {
            return Tools(turn.ToString(System.Globalization.CultureInfo.InvariantCulture), callsJson);
        }

        private static List<SpeechAction> Drain(SpeechSequencer sequencer)
        {
            var actions = sequencer.DrainActions();
            Assert.That(actions, Is.Not.Null);
            return actions.ToList();
        }

        private static string Describe(IEnumerable<SpeechAction> actions)
        {
            return "[" + string.Join(", ", actions.Select(Describe)) + "]";
        }

        private static string Describe(SpeechAction action)
        {
            var play = action as PlayAudio;
            if (play != null)
            {
                return "PlayAudio(" + play.Id + ")";
            }

            if (action is StopAudio)
            {
                return "StopAudio";
            }

            var append = action as AppendText;
            if (append != null)
            {
                return "AppendText(c" + append.Connection + ",t" + append.Turn + "," + append.Text + ")";
            }

            var send = action as SendMessage;
            if (send != null)
            {
                return "Send(" + send.Json + ")";
            }

            var marks = action as ShowToolMarks;
            if (marks != null)
            {
                return "ShowToolMarks(c" + marks.Connection + ",t" + marks.Turn + "," + DescribeCalls(marks.Calls) + ")";
            }

            return action == null ? "null" : action.GetType().Name;
        }

        private static string DescribeCalls(IReadOnlyList<ToolCall> calls)
        {
            return calls == null ? "null" : "[" + string.Join(" ", calls.Select(call => (call.Name ?? "null") + ":" + call.Ok)) + "]";
        }

        /// <summary>actions がちょうど 1 つの ShowToolMarks で、その turn と calls が tools と同じであることを確かめて返す。</summary>
        private static ShowToolMarks AssertOnlyShowToolMarks(List<SpeechAction> actions, ToolsMessage tools)
        {
            Assert.That(actions.Count, Is.EqualTo(1), Describe(actions));
            Assert.That(actions[0], Is.InstanceOf<ShowToolMarks>(), Describe(actions));
            var marks = (ShowToolMarks)actions[0];
            Assert.That(marks.Turn, Is.EqualTo(tools.Turn), Describe(actions));
            Assert.That(DescribeCalls(marks.Calls), Is.EqualTo(DescribeCalls(tools.Calls)), Describe(actions));
            return marks;
        }

        // ---- すぐ 1 つ出す ----

        /// <summary>何も再生していないとき、OnTools は ShowToolMarks を 1 つだけ出し、届いた turn と calls（順番と値）をそのまま付ける。</summary>
        [Test]
        public void OnTools_EmitsOneShowToolMarksWithTurnAndCalls_WhenIdle()
        {
            var sequencer = new SpeechSequencer();
            var tools = Tools(7);

            sequencer.OnTools(tools);
            var marks = AssertOnlyShowToolMarks(Drain(sequencer), tools);

            Assert.That(DescribeCalls(marks.Calls), Is.EqualTo("[current_time:True null:False web__search:True]"));
        }

        /// <summary>turn は 64 ビット整数の両端や 0 でもそのまま付く。</summary>
        [TestCase(long.MinValue)]
        [TestCase(-1L)]
        [TestCase(0L)]
        [TestCase(long.MaxValue)]
        public void OnTools_PassesTurnAsIs(long turn)
        {
            var sequencer = new SpeechSequencer();
            var tools = Tools(turn);

            sequencer.OnTools(tools);

            Assert.That(AssertOnlyShowToolMarks(Drain(sequencer), tools).Turn, Is.EqualTo(turn));
        }

        /// <summary>say の再生中で、ほかの say が待っていても、OnTools は待たずにすぐ ShowToolMarks を 1 つだけ出す（頭脳へは何も送らない）。</summary>
        [Test]
        public void OnTools_EmitsAtOnce_WhileSayIsPlayingAndOthersWait()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(1, 3, "一文目。", audio: true));
            sequencer.OnSay(Say(2, 3, "二文目。", audio: true));
            sequencer.OnSay(Say(3, 3, "三文目。", audio: false));
            Drain(sequencer);
            var tools = Tools(3);

            sequencer.OnTools(tools);

            AssertOnlyShowToolMarks(Drain(sequencer), tools);
            Assert.That(sequencer.IsPlaying, Is.True, "OnTools で再生が止まった");
        }

        /// <summary>OnTools は待ちの列・再生・started と played の送信を変えない（OnTools を挟んでも、挟まないときと ShowToolMarks のほかのアクションが同じ）。</summary>
        [Test]
        public void OnTools_DoesNotChangeQueuePlaybackOrReplies()
        {
            var withTools = new SpeechSequencer(maxPending: 2);
            var without = new SpeechSequencer(maxPending: 2);
            var all = new List<SpeechAction>();
            var baseline = new List<SpeechAction>();

            void Both(System.Action<SpeechSequencer> step)
            {
                step(withTools);
                step(without);
                all.AddRange(Drain(withTools));
                baseline.AddRange(Drain(without));
            }

            withTools.OnTools(Tools(1));
            all.AddRange(Drain(withTools));
            Both(s => s.OnSay(Say(1, 1, "一。", audio: true)));
            Both(s => s.OnSay(Say(2, 1, "二。", audio: true)));
            withTools.OnTools(Tools(1));
            all.AddRange(Drain(withTools));
            Both(s => s.OnSay(Say(3, 1, "三。", audio: false)));
            Both(s => s.OnSay(Say(4, 1, "あふれる。", audio: true)));
            withTools.OnTools(Tools(1));
            all.AddRange(Drain(withTools));
            Both(s => s.OnPlaybackFinished(1));
            withTools.OnTools(Tools(2));
            all.AddRange(Drain(withTools));
            Both(s => s.OnPlaybackFinished(2));
            Both(s => s.OnSay(Say(5, 2, "次の返事。", audio: false)));

            var others = all.Where(action => !(action is ShowToolMarks)).ToList();
            Assert.That(Describe(others), Is.EqualTo(Describe(baseline)));
            Assert.That(all.Count(action => action is ShowToolMarks), Is.EqualTo(4), Describe(all));
            Assert.That(withTools.IsPlaying, Is.EqualTo(without.IsPlaying));
        }

        /// <summary>OnTools を続けて呼ぶと、呼んだ回数だけ ShowToolMarks を出す（まとめない）。</summary>
        [Test]
        public void OnTools_EmitsEachTime_WhenCalledRepeatedly()
        {
            var sequencer = new SpeechSequencer();

            sequencer.OnTools(Tools(1));
            sequencer.OnTools(Tools(1, "[{\"name\":\"reminder_set\",\"ok\":false}]"));
            var actions = Drain(sequencer);

            Assert.That(actions.Count, Is.EqualTo(2), Describe(actions));
            Assert.That(actions.All(action => action is ShowToolMarks), Is.True, Describe(actions));
            Assert.That(DescribeCalls(((ShowToolMarks)actions[1]).Calls), Is.EqualTo("[reminder_set:False]"));
        }

        // ---- 接続の番号 ----

        /// <summary>ShowToolMarks の接続の番号は、同じ時点で say の AppendText に付く番号と同じ。</summary>
        [Test]
        public void OnTools_UsesSameConnectionAsAppendText()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(1, 4, "返事。", audio: false));
            var append = Drain(sequencer).OfType<AppendText>().Single();

            sequencer.OnTools(Tools(4));
            var marks = Drain(sequencer).OfType<ShowToolMarks>().Single();

            Assert.That(marks.Connection, Is.EqualTo(append.Connection));
        }

        /// <summary>切断のあとに届いた tools は、新しい接続の番号（切断前と違い、切断後の say の AppendText と同じ番号）になる。切断のたびに番号が変わる。</summary>
        [Test]
        public void OnTools_UsesNewConnection_AfterDisconnect()
        {
            var sequencer = new SpeechSequencer();
            var seen = new List<long>();

            for (var i = 0; i < 3; i++)
            {
                sequencer.OnTools(Tools(1));
                var marks = Drain(sequencer).OfType<ShowToolMarks>().Single();
                sequencer.OnSay(Say(i + 1, 1, "返事。", audio: false));
                var append = Drain(sequencer).OfType<AppendText>().Single();

                Assert.That(marks.Connection, Is.EqualTo(append.Connection), (i + 1) + " 回目の接続");
                seen.Add(marks.Connection);
                sequencer.OnDisconnected();
                Drain(sequencer);
            }

            Assert.That(seen.Distinct().Count(), Is.EqualTo(3), "切断の前後で接続の番号が変わっていない: " + string.Join(", ", seen));
        }

        /// <summary>再生中に切断し、その後に届いた tools でも、新しい接続の番号になる（切断前の say の番号ではない）。</summary>
        [Test]
        public void OnTools_UsesNewConnection_WhenDisconnectedDuringPlayback()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(1, 1, "再生中。", audio: true));
            var before = Drain(sequencer).OfType<AppendText>().Single().Connection;
            sequencer.OnDisconnected();
            Drain(sequencer);

            sequencer.OnTools(Tools(1));
            var marks = Drain(sequencer).OfType<ShowToolMarks>().Single();

            Assert.That(marks.Connection, Is.Not.EqualTo(before));
        }

        /// <summary>cancel は接続の番号を変えない（cancel のあとの tools も同じ接続の番号）。</summary>
        [Test]
        public void OnTools_KeepsConnection_AfterCancel()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnTools(Tools(1));
            var before = Drain(sequencer).OfType<ShowToolMarks>().Single().Connection;
            sequencer.OnSay(Say(1, 1, "再生中。", audio: true));
            sequencer.OnCancel();
            Drain(sequencer);

            sequencer.OnTools(Tools(1));
            var after = Drain(sequencer).OfType<ShowToolMarks>().Single().Connection;

            Assert.That(after, Is.EqualTo(before));
        }
    }
}
