using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// say の列に、見る先の動作（SetLook）がどう並ぶか。
    /// say の見る先はその say を始めるとき（文を吹き出しに足す前）に、単独の look は受け取ったときに出る。
    /// 取り消し・切断では、cursor 以外を出していたときだけ cursor に戻す。
    /// </summary>
    public class SpeechSequencerLookTests
    {
        private static readonly string ValidAudio = WavBuilder.Pcm16Base64(new short[] { 0, 1000, -1000, 2000, -2000, 0 }, channels: 1, sampleRate: 24000);
        private static readonly string NotWavAudio = Convert.ToBase64String(Encoding.UTF8.GetBytes("not a wav file, only text"));

        private static readonly LookTargetKind[] AllTargets = { LookTargetKind.Cursor, LookTargetKind.Window, LookTargetKind.User };
        private static readonly LookTargetKind[] NonCursorTargets = { LookTargetKind.Window, LookTargetKind.User };

        private enum SayKind
        {
            TextOnly,
            Audio,
            BrokenAudio,
            NonStringAudio,
        }

        private static readonly SayKind[] AllSayKinds = { SayKind.TextOnly, SayKind.Audio, SayKind.BrokenAudio, SayKind.NonStringAudio };

        private static SayMessage Say(SayKind kind, long id, LookTargetKind? look = null, string expression = null, string motion = null)
        {
            var text = "say " + id;
            switch (kind)
            {
                case SayKind.TextOnly:
                    return new SayMessage(id, 1, text, false, null, null, expression, motion, look: look);
                case SayKind.Audio:
                    return new SayMessage(id, 1, text, true, ValidAudio, null, expression, motion, look: look);
                case SayKind.BrokenAudio:
                    return new SayMessage(id, 1, text, true, NotWavAudio, null, expression, motion, look: look);
                default:
                    // audio が文字列でなかった say
                    return new SayMessage(id, 1, text, true, null, null, expression, motion, look: look);
            }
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
            var look = action as SetLook;
            if (look != null)
            {
                return "SetLook(" + look.Target + ")";
            }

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
                return "AppendText(" + append.Text + ")";
            }

            var send = action as SendMessage;
            if (send != null)
            {
                var json = TestJson.ReadObject(send.Json);
                return (string)json["type"] + "(" + (long)json["id"] + (json["error"] != null ? ",error" : string.Empty) + ")";
            }

            var expression = action as SetExpression;
            if (expression != null)
            {
                return "SetExpression(" + expression.Name + ")";
            }

            var motion = action as PlayMotion;
            if (motion != null)
            {
                return "PlayMotion(" + motion.Name + ")";
            }

            if (action is StopMotion)
            {
                return "StopMotion";
            }

            return action == null ? "null" : action.GetType().Name;
        }

        private static List<LookTargetKind> Looks(IEnumerable<SpeechAction> actions)
        {
            return actions.OfType<SetLook>().Select(a => a.Target).ToList();
        }

        private static void AssertActions(IReadOnlyList<SpeechAction> actions, params string[] expected)
        {
            Assert.That(actions.Select(Describe).ToArray(), Is.EqualTo(expected), Describe(actions));
        }

        private static void Stop(SpeechSequencer sequencer, bool disconnect)
        {
            if (disconnect)
            {
                sequencer.OnDisconnected();
            }
            else
            {
                sequencer.OnCancel();
            }
        }

        // ---- say の再生を始めるとき ----

        [Test]
        public void OnSay_EmitsSetLookRightBeforeAppendText_ForEverySayKindAndTarget()
        {
            foreach (var kind in AllSayKinds)
            {
                foreach (var target in AllTargets)
                {
                    var because = kind + " " + target;
                    var sequencer = new SpeechSequencer();

                    sequencer.OnSay(Say(kind, 1, target));

                    var actions = Drain(sequencer);
                    var appendIndex = actions.FindIndex(a => a is AppendText);
                    Assert.That(appendIndex, Is.GreaterThan(0), because + " " + Describe(actions));
                    Assert.That(Describe(actions[appendIndex - 1]), Is.EqualTo("SetLook(" + target + ")"), because + " " + Describe(actions));
                    Assert.That(Looks(actions), Is.EqualTo(new[] { target }), because + " " + Describe(actions));
                }
            }
        }

        [Test]
        public void OnSay_EmitsWholeTextOnlySayInOrder_WhenTextOnlySayHasLook()
        {
            var sequencer = new SpeechSequencer();

            sequencer.OnSay(Say(SayKind.TextOnly, 1, LookTargetKind.Window));

            AssertActions(Drain(sequencer), "SetLook(Window)", "AppendText(say 1)", "started(1)", "played(1)");
        }

        [Test]
        public void OnSay_EmitsWholeAudioSayInOrder_WhenAudioSayHasLook()
        {
            var sequencer = new SpeechSequencer();

            sequencer.OnSay(Say(SayKind.Audio, 2, LookTargetKind.User));

            AssertActions(Drain(sequencer), "PlayAudio(2)", "SetLook(User)", "AppendText(say 2)", "started(2)");
        }

        [Test]
        public void OnSay_EmitsLookExpressionAndMotionBeforeAppendText_WhenSayHasAllThree()
        {
            foreach (var kind in AllSayKinds)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnSay(Say(kind, 1, LookTargetKind.Window, "happy", "wave"));

                var actions = Drain(sequencer);
                var appendIndex = actions.FindIndex(a => a is AppendText);
                var before = actions.Take(appendIndex).Select(Describe).ToList();
                Assert.That(before, Does.Contain("SetLook(Window)"), kind + " " + Describe(actions));
                Assert.That(before, Does.Contain("SetExpression(happy)"), kind + " " + Describe(actions));
                Assert.That(before, Does.Contain("PlayMotion(wave)"), kind + " " + Describe(actions));
                Assert.That(Looks(actions).Count, Is.EqualTo(1), kind + " " + Describe(actions));
            }
        }

        [Test]
        public void OnSay_EmitsNoSetLook_WhenSayHasNoLook()
        {
            foreach (var kind in AllSayKinds)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnSay(Say(kind, 1, null, "happy", "wave"));

                var actions = Drain(sequencer);
                Assert.That(Looks(actions), Is.Empty, kind + " " + Describe(actions));
            }
        }

        [Test]
        public void OnSay_EmitsQueuedSayLookOnlyWhenItStarts_WhenSayWaitsBehindPlayingSay()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            Drain(sequencer);

            sequencer.OnSay(Say(SayKind.Audio, 2, LookTargetKind.Window));
            sequencer.OnSay(Say(SayKind.TextOnly, 3, LookTargetKind.User));

            Assert.That(Drain(sequencer), Is.Empty, "待っている say の見る先は、始まるまで出さない");

            sequencer.OnPlaybackFinished(1);
            AssertActions(Drain(sequencer), "played(1)", "PlayAudio(2)", "SetLook(Window)", "AppendText(say 2)", "started(2)");

            sequencer.OnPlaybackFinished(2);
            AssertActions(Drain(sequencer), "played(2)", "SetLook(User)", "AppendText(say 3)", "started(3)", "played(3)");
        }

        [Test]
        public void OnSay_EmitsEachSayLookBeforeItsOwnText_WhenTextOnlySaysRunBackToBack()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.TextOnly, 2, LookTargetKind.Window));
            sequencer.OnSay(Say(SayKind.BrokenAudio, 3, LookTargetKind.User));
            sequencer.OnSay(Say(SayKind.TextOnly, 4, LookTargetKind.Cursor));
            Drain(sequencer);

            sequencer.OnPlaybackFinished(1);

            AssertActions(
                Drain(sequencer),
                "played(1)",
                "SetLook(Window)",
                "AppendText(say 2)",
                "started(2)",
                "played(2)",
                "SetLook(User)",
                "AppendText(say 3)",
                "played(3,error)",
                "SetLook(Cursor)",
                "AppendText(say 4)",
                "started(4)",
                "played(4)");
        }

        [Test]
        public void OnSay_NeverEmitsLook_WhenSayIsRefusedBecauseTooManyAreWaiting()
        {
            var sequencer = new SpeechSequencer(maxPending: 1);
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.Audio, 2));
            Drain(sequencer);

            sequencer.OnSay(Say(SayKind.TextOnly, 3, LookTargetKind.Window));
            AssertActions(Drain(sequencer), "played(3,error)");

            sequencer.OnPlaybackFinished(1);
            sequencer.OnPlaybackFinished(2);
            var later = Drain(sequencer);
            Assert.That(Looks(later), Is.Empty, Describe(later));

            sequencer.OnCancel();
            Assert.That(Drain(sequencer), Is.Empty, "断った say の見る先は出していないので、戻すものも無い");
        }

        // ---- 単独の look ----

        [Test]
        public void OnLook_EmitsSetLookImmediately_WhenIdle()
        {
            foreach (var target in AllTargets)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnLook(target);

                AssertActions(Drain(sequencer), "SetLook(" + target + ")");
            }
        }

        [Test]
        public void OnLook_EmitsImmediatelyWithoutTouchingTheQueue_WhenSayIsPlayingAndOthersWait()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.TextOnly, 2));
            Drain(sequencer);

            sequencer.OnLook(LookTargetKind.Window);

            AssertActions(Drain(sequencer), "SetLook(Window)");
            Assert.That(sequencer.IsPlaying, Is.True, "再生中の say を止めない");

            sequencer.OnPlaybackFinished(1);
            AssertActions(Drain(sequencer), "played(1)", "AppendText(say 2)", "started(2)", "played(2)");
        }

        [Test]
        public void OnLook_EmitsEachTarget_WhenSeveralLooksArriveInARow()
        {
            var sequencer = new SpeechSequencer();

            sequencer.OnLook(LookTargetKind.Window);
            sequencer.OnLook(LookTargetKind.User);
            sequencer.OnLook(LookTargetKind.Cursor);

            AssertActions(Drain(sequencer), "SetLook(Window)", "SetLook(User)", "SetLook(Cursor)");
        }

        // ---- 取り消し・切断で戻す ----

        [Test]
        public void OnCancelAndOnDisconnected_ReturnLookToCursor_WhenStandaloneLookWasNotCursor()
        {
            foreach (var disconnect in new[] { false, true })
            {
                foreach (var target in NonCursorTargets)
                {
                    var because = (disconnect ? "disconnect " : "cancel ") + target;
                    var sequencer = new SpeechSequencer();
                    sequencer.OnLook(target);
                    Drain(sequencer);

                    Stop(sequencer, disconnect);

                    var actions = Drain(sequencer);
                    Assert.That(actions.Select(Describe).ToArray(), Is.EqualTo(new[] { "SetLook(Cursor)" }), because + " " + Describe(actions));
                }
            }
        }

        [Test]
        public void OnCancelAndOnDisconnected_ReturnLookToCursor_WhenSayLookWasNotCursor()
        {
            foreach (var disconnect in new[] { false, true })
            {
                foreach (var kind in AllSayKinds)
                {
                    foreach (var target in NonCursorTargets)
                    {
                        var because = (disconnect ? "disconnect " : "cancel ") + kind + " " + target;
                        var sequencer = new SpeechSequencer();
                        sequencer.OnSay(Say(kind, 1, target));
                        Drain(sequencer);

                        Stop(sequencer, disconnect);

                        var actions = Drain(sequencer);
                        Assert.That(Looks(actions), Is.EqualTo(new[] { LookTargetKind.Cursor }), because + " " + Describe(actions));
                        Assert.That(actions.Count(a => a is StopAudio), Is.EqualTo(kind == SayKind.Audio ? 1 : 0), because + " " + Describe(actions));
                    }
                }
            }
        }

        [Test]
        public void OnCancelAndOnDisconnected_EmitNothing_WhenLookWasNeverOtherThanCursor()
        {
            foreach (var disconnect in new[] { false, true })
            {
                var because = disconnect ? "disconnect" : "cancel";

                var fresh = new SpeechSequencer();
                Stop(fresh, disconnect);
                Assert.That(Drain(fresh), Is.Empty, because + ": 何も出していない");

                var standalone = new SpeechSequencer();
                standalone.OnLook(LookTargetKind.Cursor);
                Drain(standalone);
                Stop(standalone, disconnect);
                Assert.That(Drain(standalone), Is.Empty, because + ": 単独の look cursor だけ");

                var said = new SpeechSequencer();
                said.OnSay(Say(SayKind.TextOnly, 1, LookTargetKind.Cursor));
                Drain(said);
                Stop(said, disconnect);
                Assert.That(Drain(said), Is.Empty, because + ": say の look cursor だけ");
            }
        }

        [Test]
        public void OnCancel_ReturnsLookToCursorOnlyOnce_WhenCalledTwice()
        {
            foreach (var disconnect in new[] { false, true })
            {
                var sequencer = new SpeechSequencer();
                sequencer.OnLook(LookTargetKind.Window);
                Drain(sequencer);

                Stop(sequencer, disconnect);
                Drain(sequencer);
                Stop(sequencer, disconnect);

                Assert.That(Drain(sequencer), Is.Empty, disconnect ? "disconnect" : "cancel");
            }
        }

        [Test]
        public void OnCancel_ReturnsLookToCursorOnce_WhenSeveralNonCursorLooksWereEmitted()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnLook(LookTargetKind.Window);
            sequencer.OnSay(Say(SayKind.TextOnly, 1, LookTargetKind.User));
            sequencer.OnLook(LookTargetKind.Window);
            Drain(sequencer);

            sequencer.OnCancel();

            AssertActions(Drain(sequencer), "SetLook(Cursor)");
        }

        [Test]
        public void OnCancel_ReturnsLookToCursor_WhenLookWasNotCursorAgainAfterEarlierCancel()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnLook(LookTargetKind.User);
            sequencer.OnCancel();
            Drain(sequencer);

            sequencer.OnLook(LookTargetKind.Window);
            Drain(sequencer);
            sequencer.OnCancel();

            AssertActions(Drain(sequencer), "SetLook(Cursor)");
        }

        [Test]
        public void OnCancelAndOnDisconnected_NeverEmitLookOfDroppedSays_AndOnlyStopAudio_WhenOnlyWaitingSaysHadLooks()
        {
            foreach (var disconnect in new[] { false, true })
            {
                var because = disconnect ? "disconnect" : "cancel";
                var sequencer = new SpeechSequencer();
                sequencer.OnSay(Say(SayKind.Audio, 1));
                sequencer.OnSay(Say(SayKind.TextOnly, 2, LookTargetKind.Window));
                sequencer.OnSay(Say(SayKind.Audio, 3, LookTargetKind.User));
                Drain(sequencer);

                Stop(sequencer, disconnect);

                AssertActions(Drain(sequencer), "StopAudio");

                sequencer.OnPlaybackFinished(1);
                sequencer.OnPlaybackFinished(3);
                Assert.That(Drain(sequencer), Is.Empty, because);

                Stop(sequencer, disconnect);
                Assert.That(Drain(sequencer), Is.Empty, because + ": 捨てた say の見る先は出していないので、戻すものも無い");
            }
        }

        [Test]
        public void OnSay_EmitsLookNormally_AfterCancelReturnedLookToCursor()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnLook(LookTargetKind.Window);
            sequencer.OnCancel();
            Drain(sequencer);

            sequencer.OnSay(Say(SayKind.TextOnly, 5, LookTargetKind.User));

            AssertActions(Drain(sequencer), "SetLook(User)", "AppendText(say 5)", "started(5)", "played(5)");
        }
    }
}
