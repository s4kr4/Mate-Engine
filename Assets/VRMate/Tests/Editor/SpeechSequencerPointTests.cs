using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// say の列に、指す先の動作（SetPoint）がどう並ぶか。
    /// say の指す先はその say を始めるとき（文を吹き出しに足す前）に、単独の point は受け取ったときに出る。
    /// 指すのとモーションは同じ腕を使うので互いに排他: 指し始める（SetPoint(Cursor か Window)）直前には StopMotion を出し、
    /// 指している間に PlayMotion を出すときはその直前に SetPoint(None) を出す。
    /// motion_stop・取り消し・切断・point none では、指していたときだけ SetPoint(None) を 1 回出す。
    /// 「指している」は、最後に出した SetPoint が None 以外であること。
    /// </summary>
    public class SpeechSequencerPointTests
    {
        private static readonly string ValidAudio = WavBuilder.Pcm16Base64(new short[] { 0, 1000, -1000, 2000, -2000, 0 }, channels: 1, sampleRate: 24000);
        private static readonly string NotWavAudio = Convert.ToBase64String(Encoding.UTF8.GetBytes("not a wav file, only text"));

        private static readonly PointTargetKind[] PointingTargets = { PointTargetKind.Cursor, PointTargetKind.Window };

        private enum SayKind
        {
            TextOnly,
            Audio,
            BrokenAudio,
            NonStringAudio,
        }

        private enum StopKind
        {
            MotionStop,
            Cancel,
            Disconnect,
            PointNone,
        }

        private static readonly SayKind[] AllSayKinds = { SayKind.TextOnly, SayKind.Audio, SayKind.BrokenAudio, SayKind.NonStringAudio };
        private static readonly StopKind[] AllStopKinds = { StopKind.MotionStop, StopKind.Cancel, StopKind.Disconnect, StopKind.PointNone };

        private static SayMessage Say(SayKind kind, long id, PointTargetKind? point = null, string motion = null, LookTargetKind? look = null, string expression = null)
        {
            var text = "say " + id;
            switch (kind)
            {
                case SayKind.TextOnly:
                    return new SayMessage(id, id, text, false, null, null, expression, motion, look: look, point: point);
                case SayKind.Audio:
                    return new SayMessage(id, id, text, true, ValidAudio, null, expression, motion, look: look, point: point);
                case SayKind.BrokenAudio:
                    return new SayMessage(id, id, text, true, NotWavAudio, null, expression, motion, look: look, point: point);
                default:
                    // audio が文字列でなかった say
                    return new SayMessage(id, id, text, true, null, null, expression, motion, look: look, point: point);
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
            var point = action as SetPoint;
            if (point != null)
            {
                return "SetPoint(" + point.Target + ")";
            }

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

        private static List<PointTargetKind> Points(IEnumerable<SpeechAction> actions)
        {
            return actions.OfType<SetPoint>().Select(a => a.Target).ToList();
        }

        private static void AssertActions(IReadOnlyList<SpeechAction> actions, params string[] expected)
        {
            Assert.That(actions.Select(Describe).ToArray(), Is.EqualTo(expected), Describe(actions));
        }

        private static void Stop(SpeechSequencer sequencer, StopKind kind)
        {
            switch (kind)
            {
                case StopKind.MotionStop:
                    sequencer.OnMotionStop();
                    break;
                case StopKind.Cancel:
                    sequencer.OnCancel();
                    break;
                case StopKind.Disconnect:
                    sequencer.OnDisconnected();
                    break;
                default:
                    sequencer.OnPoint(PointTargetKind.None);
                    break;
            }
        }

        /// <summary>単独の point で指している状態にして、動作を捨てる。</summary>
        private static SpeechSequencer Pointing(PointTargetKind target)
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnPoint(target);
            Assert.That(Points(Drain(sequencer)), Is.EqualTo(new[] { target }), "準備: 指し始める");
            return sequencer;
        }

        // ---- say の再生を始めるとき ----

        [Test]
        public void OnSay_EmitsStopMotionThenSetPointBeforeAppendText_ForEverySayKindAndTarget()
        {
            foreach (var kind in AllSayKinds)
            {
                foreach (var target in PointingTargets)
                {
                    var because = kind + " " + target;
                    var sequencer = new SpeechSequencer();

                    sequencer.OnSay(Say(kind, 1, target));

                    var actions = Drain(sequencer);
                    var appendIndex = actions.FindIndex(a => a is AppendText);
                    var pointIndex = actions.FindIndex(a => a is SetPoint);
                    Assert.That(Points(actions), Is.EqualTo(new[] { target }), because + " " + Describe(actions));
                    Assert.That(pointIndex, Is.GreaterThan(0).And.LessThan(appendIndex), because + " " + Describe(actions));
                    Assert.That(actions[pointIndex - 1], Is.InstanceOf<StopMotion>(), because + " " + Describe(actions));
                }
            }
        }

        [Test]
        public void OnSay_EmitsWholeTextOnlySayInOrder_WhenTextOnlySayHasPoint()
        {
            var sequencer = new SpeechSequencer();

            sequencer.OnSay(Say(SayKind.TextOnly, 1, PointTargetKind.Window));

            AssertActions(Drain(sequencer), "StopMotion", "SetPoint(Window)", "AppendText(say 1)", "started(1)", "played(1)");
        }

        [Test]
        public void OnSay_EmitsWholeAudioSayInOrder_WhenAudioSayHasPoint()
        {
            var sequencer = new SpeechSequencer();

            sequencer.OnSay(Say(SayKind.Audio, 2, PointTargetKind.Cursor));

            AssertActions(Drain(sequencer), "PlayAudio(2)", "StopMotion", "SetPoint(Cursor)", "AppendText(say 2)", "started(2)");
        }

        [Test]
        public void OnSay_EmitsPointLookAndExpressionBeforeAppendText_WhenSayHasAllThree()
        {
            foreach (var kind in AllSayKinds)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnSay(Say(kind, 1, PointTargetKind.Window, look: LookTargetKind.Window, expression: "happy"));

                var actions = Drain(sequencer);
                var appendIndex = actions.FindIndex(a => a is AppendText);
                var before = actions.Take(appendIndex).Select(Describe).ToList();
                Assert.That(before, Does.Contain("SetPoint(Window)"), kind + " " + Describe(actions));
                Assert.That(before, Does.Contain("SetLook(Window)"), kind + " " + Describe(actions));
                Assert.That(before, Does.Contain("SetExpression(happy)"), kind + " " + Describe(actions));
                var pointIndex = before.IndexOf("SetPoint(Window)");
                Assert.That(pointIndex > 0 && before[pointIndex - 1] == "StopMotion", Is.True, kind + " " + Describe(actions));
                Assert.That(Points(actions).Count, Is.EqualTo(1), kind + " " + Describe(actions));
            }
        }

        [Test]
        public void OnSay_EmitsNoSetPoint_WhenSayHasNoPoint()
        {
            foreach (var kind in AllSayKinds)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnSay(Say(kind, 1, null, "wave", LookTargetKind.Window, "happy"));

                var actions = Drain(sequencer);
                Assert.That(Points(actions), Is.Empty, kind + " " + Describe(actions));
            }
        }

        [Test]
        public void OnSay_EmitsQueuedSayPointOnlyWhenItStarts_WhenSayWaitsBehindPlayingSay()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            Drain(sequencer);

            sequencer.OnSay(Say(SayKind.Audio, 2, PointTargetKind.Window));
            sequencer.OnSay(Say(SayKind.TextOnly, 3, PointTargetKind.Cursor));

            Assert.That(Drain(sequencer), Is.Empty, "待っている say の指す先は、始まるまで出さない");

            sequencer.OnPlaybackFinished(1);
            AssertActions(Drain(sequencer), "played(1)", "PlayAudio(2)", "StopMotion", "SetPoint(Window)", "AppendText(say 2)", "started(2)");

            sequencer.OnPlaybackFinished(2);
            AssertActions(Drain(sequencer), "played(2)", "StopMotion", "SetPoint(Cursor)", "AppendText(say 3)", "started(3)", "played(3)");
        }

        [Test]
        public void OnSay_EmitsEachSayPointBeforeItsOwnText_WhenTextOnlySaysRunBackToBack()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.TextOnly, 2, PointTargetKind.Window));
            sequencer.OnSay(Say(SayKind.BrokenAudio, 3, PointTargetKind.Cursor));
            Drain(sequencer);

            sequencer.OnPlaybackFinished(1);

            AssertActions(
                Drain(sequencer),
                "played(1)",
                "StopMotion",
                "SetPoint(Window)",
                "AppendText(say 2)",
                "started(2)",
                "played(2)",
                "StopMotion",
                "SetPoint(Cursor)",
                "AppendText(say 3)",
                "played(3,error)");
        }

        // ---- 単独の point ----

        [Test]
        public void OnPoint_EmitsStopMotionThenSetPointImmediately_WhenIdle()
        {
            foreach (var target in PointingTargets)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnPoint(target);

                AssertActions(Drain(sequencer), "StopMotion", "SetPoint(" + target + ")");
            }
        }

        [Test]
        public void OnPoint_EmitsImmediatelyWithoutTouchingTheQueue_WhenSayIsPlayingAndOthersWait()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.TextOnly, 2));
            Drain(sequencer);

            sequencer.OnPoint(PointTargetKind.Window);

            AssertActions(Drain(sequencer), "StopMotion", "SetPoint(Window)");
            Assert.That(sequencer.IsPlaying, Is.True, "再生中の say を止めない");

            sequencer.OnPlaybackFinished(1);
            AssertActions(Drain(sequencer), "played(1)", "AppendText(say 2)", "started(2)", "played(2)");
        }

        [Test]
        public void OnPoint_EmitsStopMotionBeforeEachSetPoint_WhenTargetChangesWhilePointing()
        {
            var sequencer = Pointing(PointTargetKind.Window);

            sequencer.OnPoint(PointTargetKind.Cursor);
            sequencer.OnPoint(PointTargetKind.Cursor);

            AssertActions(Drain(sequencer), "StopMotion", "SetPoint(Cursor)", "StopMotion", "SetPoint(Cursor)");
        }

        // ---- 指し始めるときは、先にモーションを止める ----

        [Test]
        public void OnPoint_StopsMotionRightBeforeSetPoint_WhenMotionIsPlaying()
        {
            foreach (var target in PointingTargets)
            {
                var sequencer = new SpeechSequencer();
                sequencer.OnMotion("wave");
                Drain(sequencer);

                sequencer.OnPoint(target);

                AssertActions(Drain(sequencer), "StopMotion", "SetPoint(" + target + ")");
            }
        }

        [Test]
        public void OnSay_StopsMotionRightBeforeSetPoint_WhenEarlierSayLeftAMotionPlaying()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.TextOnly, 1, motion: "wave"));
            Drain(sequencer);

            sequencer.OnSay(Say(SayKind.TextOnly, 2, PointTargetKind.Window));

            AssertActions(Drain(sequencer), "StopMotion", "SetPoint(Window)", "AppendText(say 2)", "started(2)", "played(2)");
        }

        // ---- 指している間にモーションが来たら、指すのをやめる ----

        [Test]
        public void OnMotion_EmitsSetPointNoneRightBeforePlayMotion_WhenPointing()
        {
            foreach (var target in PointingTargets)
            {
                var sequencer = Pointing(target);

                sequencer.OnMotion("wave");

                AssertActions(Drain(sequencer), "SetPoint(None)", "PlayMotion(wave)");
            }
        }

        [Test]
        public void OnSay_EmitsSetPointNoneRightBeforePlayMotion_WhenSayWithMotionStartsWhilePointing()
        {
            foreach (var kind in AllSayKinds)
            {
                var sequencer = Pointing(PointTargetKind.Window);

                sequencer.OnSay(Say(kind, 1, motion: "wave"));

                var actions = Drain(sequencer);
                var motionIndex = actions.FindIndex(a => a is PlayMotion);
                var appendIndex = actions.FindIndex(a => a is AppendText);
                Assert.That(motionIndex, Is.GreaterThan(0).And.LessThan(appendIndex), kind + " " + Describe(actions));
                Assert.That(Describe(actions[motionIndex - 1]), Is.EqualTo("SetPoint(None)"), kind + " " + Describe(actions));
                Assert.That(Points(actions), Is.EqualTo(new[] { PointTargetKind.None }), kind + " " + Describe(actions));
            }
        }

        [Test]
        public void OnSay_EmitsSetPointNoneBeforeMotionOfQueuedSay_WhenPointingStartedWhileItWaited()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.TextOnly, 2, motion: "bow"));
            sequencer.OnPoint(PointTargetKind.Cursor);
            Drain(sequencer);

            sequencer.OnPlaybackFinished(1);

            AssertActions(Drain(sequencer), "played(1)", "SetPoint(None)", "PlayMotion(bow)", "AppendText(say 2)", "started(2)", "played(2)");
        }

        [Test]
        public void OnMotion_EmitsOnlyPlayMotion_WhenNotPointing()
        {
            var fresh = new SpeechSequencer();
            fresh.OnMotion("wave");
            AssertActions(Drain(fresh), "PlayMotion(wave)");

            var lowered = Pointing(PointTargetKind.Window);
            lowered.OnPoint(PointTargetKind.None);
            Drain(lowered);
            lowered.OnMotion("wave");
            AssertActions(Drain(lowered), "PlayMotion(wave)");

            var replaced = Pointing(PointTargetKind.Cursor);
            replaced.OnMotion("wave");
            Drain(replaced);
            replaced.OnMotion("bow");
            AssertActions(Drain(replaced), "PlayMotion(bow)");
        }

        [Test]
        public void OnSay_EmitsMotionAsBefore_WhenNotPointing()
        {
            foreach (var kind in AllSayKinds)
            {
                var sequencer = new SpeechSequencer();

                sequencer.OnSay(Say(kind, 1, motion: "wave", expression: "happy"));

                var actions = Drain(sequencer);
                var appendIndex = actions.FindIndex(a => a is AppendText);
                Assert.That(
                    actions.Take(appendIndex).Where(a => !(a is PlayAudio)).Select(Describe).ToArray(),
                    Is.EqualTo(new[] { "SetExpression(happy)", "PlayMotion(wave)" }),
                    kind + " " + Describe(actions));
                Assert.That(Points(actions), Is.Empty, kind + " " + Describe(actions));
            }
        }

        [Test]
        public void OnMotion_EmitsNothing_WhenNameIsNotAWellFormedMotionEvenWhilePointing()
        {
            var sequencer = Pointing(PointTargetKind.Window);

            sequencer.OnMotion("../x");

            Assert.That(Drain(sequencer), Is.Empty, "使えない名前のモーションは来なかったのと同じで、指すのもやめない");
        }

        // ---- motion_stop・取り消し・切断・point none で、指すのをやめる ----

        [Test]
        public void Stopping_EmitsSetPointNoneOnce_WhenStandalonePointWasPointing()
        {
            foreach (var stop in AllStopKinds)
            {
                foreach (var target in PointingTargets)
                {
                    var because = stop + " " + target;
                    var sequencer = Pointing(target);

                    Stop(sequencer, stop);

                    var actions = Drain(sequencer);
                    Assert.That(Points(actions), Is.EqualTo(new[] { PointTargetKind.None }), because + " " + Describe(actions));
                }
            }
        }

        [Test]
        public void Stopping_EmitsSetPointNoneOnce_WhenSayPointWasPointing()
        {
            foreach (var stop in AllStopKinds)
            {
                foreach (var kind in AllSayKinds)
                {
                    var because = stop + " " + kind;
                    var sequencer = new SpeechSequencer();
                    sequencer.OnSay(Say(kind, 1, PointTargetKind.Window));
                    Drain(sequencer);

                    Stop(sequencer, stop);

                    var actions = Drain(sequencer);
                    Assert.That(Points(actions), Is.EqualTo(new[] { PointTargetKind.None }), because + " " + Describe(actions));
                    var stopsAudio = kind == SayKind.Audio && (stop == StopKind.Cancel || stop == StopKind.Disconnect);
                    Assert.That(actions.Count(a => a is StopAudio), Is.EqualTo(stopsAudio ? 1 : 0), because + " " + Describe(actions));
                }
            }
        }

        [Test]
        public void OnPointNone_EmitsOnlySetPointNone_WhenPointing()
        {
            var sequencer = Pointing(PointTargetKind.Cursor);

            sequencer.OnPoint(PointTargetKind.None);

            AssertActions(Drain(sequencer), "SetPoint(None)");
        }

        [Test]
        public void OnMotionStop_KeepsSpeechPlaying_WhenItLowersThePointingArm()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1, PointTargetKind.Window));
            Drain(sequencer);

            sequencer.OnMotionStop();

            var actions = Drain(sequencer);
            Assert.That(Points(actions), Is.EqualTo(new[] { PointTargetKind.None }), Describe(actions));
            Assert.That(actions.Any(a => a is StopAudio), Is.False, Describe(actions));
            Assert.That(sequencer.IsPlaying, Is.True, "motion_stop は話すのを止めない");
        }

        [Test]
        public void OnCancel_EmitsSetPointNoneAndReturnsLook_WhenSayPointedAndLookedAtWindow()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnSay(Say(SayKind.Audio, 1, PointTargetKind.Window, look: LookTargetKind.Window));
            Drain(sequencer);

            sequencer.OnCancel();

            var actions = Drain(sequencer);
            Assert.That(Points(actions), Is.EqualTo(new[] { PointTargetKind.None }), Describe(actions));
            Assert.That(actions.OfType<SetLook>().Select(a => a.Target).ToArray(), Is.EqualTo(new[] { LookTargetKind.Cursor }), Describe(actions));
            Assert.That(actions.Count(a => a is StopAudio), Is.EqualTo(1), Describe(actions));
        }

        [Test]
        public void Stopping_EmitsNoSetPoint_WhenNeverPointing()
        {
            foreach (var stop in AllStopKinds)
            {
                var fresh = new SpeechSequencer();
                Stop(fresh, stop);
                Assert.That(Points(Drain(fresh)), Is.Empty, stop + ": 何も出していない");

                var motion = new SpeechSequencer();
                motion.OnMotion("wave");
                Drain(motion);
                Stop(motion, stop);
                Assert.That(Points(Drain(motion)), Is.Empty, stop + ": モーションだけ");

                var said = new SpeechSequencer();
                said.OnSay(Say(SayKind.Audio, 1, look: LookTargetKind.Window));
                Drain(said);
                Stop(said, stop);
                Assert.That(Points(Drain(said)), Is.Empty, stop + ": 指す先の無い say だけ");
            }
        }

        [Test]
        public void OnPointNone_EmitsNothing_WhenNotPointing()
        {
            var fresh = new SpeechSequencer();
            fresh.OnPoint(PointTargetKind.None);
            Assert.That(Drain(fresh), Is.Empty, "何も出していない");

            var motion = new SpeechSequencer();
            motion.OnMotion("wave");
            Drain(motion);
            motion.OnPoint(PointTargetKind.None);
            Assert.That(Drain(motion), Is.Empty, "モーションを止めもしない");
        }

        [Test]
        public void Stopping_EmitsNoSetPoint_WhenPointingWasAlreadyEnded()
        {
            foreach (var first in AllStopKinds)
            {
                foreach (var second in AllStopKinds)
                {
                    var because = first + " → " + second;
                    var sequencer = Pointing(PointTargetKind.Window);
                    Stop(sequencer, first);
                    Drain(sequencer);

                    Stop(sequencer, second);

                    Assert.That(Points(Drain(sequencer)), Is.Empty, because);
                }
            }
        }

        [Test]
        public void Stopping_EmitsNoSetPoint_WhenMotionAlreadyEndedPointing()
        {
            foreach (var stop in AllStopKinds)
            {
                var sequencer = Pointing(PointTargetKind.Cursor);
                sequencer.OnMotion("wave");
                Drain(sequencer);

                Stop(sequencer, stop);

                Assert.That(Points(Drain(sequencer)), Is.Empty, stop.ToString());
            }
        }

        [Test]
        public void OnCancel_EmitsSetPointNoneOnce_WhenSeveralPointsWereEmitted()
        {
            var sequencer = new SpeechSequencer();
            sequencer.OnPoint(PointTargetKind.Window);
            sequencer.OnSay(Say(SayKind.TextOnly, 1, PointTargetKind.Cursor));
            sequencer.OnPoint(PointTargetKind.Window);
            Drain(sequencer);

            sequencer.OnCancel();

            Assert.That(Points(Drain(sequencer)), Is.EqualTo(new[] { PointTargetKind.None }));
        }

        [Test]
        public void OnCancel_EmitsSetPointNone_WhenPointingStartedAgainAfterEarlierCancel()
        {
            var sequencer = Pointing(PointTargetKind.Window);
            sequencer.OnCancel();
            Drain(sequencer);

            sequencer.OnPoint(PointTargetKind.Cursor);
            Drain(sequencer);
            sequencer.OnCancel();

            Assert.That(Points(Drain(sequencer)), Is.EqualTo(new[] { PointTargetKind.None }));
        }

        // ---- 捨てた say の指す先 ----

        [Test]
        public void OnCancelAndOnDisconnected_NeverEmitPointOfDroppedSays_AndOnlyStopAudio_WhenOnlyWaitingSaysHadPoints()
        {
            foreach (var stop in new[] { StopKind.Cancel, StopKind.Disconnect })
            {
                var sequencer = new SpeechSequencer();
                sequencer.OnSay(Say(SayKind.Audio, 1));
                sequencer.OnSay(Say(SayKind.TextOnly, 2, PointTargetKind.Window));
                sequencer.OnSay(Say(SayKind.Audio, 3, PointTargetKind.Cursor));
                var queued = Drain(sequencer);
                Assert.That(Points(queued), Is.Empty, stop + ": 待っている say の指す先は出さない " + Describe(queued));

                Stop(sequencer, stop);

                AssertActions(Drain(sequencer), "StopAudio");

                sequencer.OnPlaybackFinished(1);
                sequencer.OnPlaybackFinished(3);
                Assert.That(Drain(sequencer), Is.Empty, stop.ToString());

                Stop(sequencer, stop);
                Assert.That(Drain(sequencer), Is.Empty, stop + ": 捨てた say の指す先は出していないので、下ろすものも無い");
            }
        }

        [Test]
        public void OnSay_NeverEmitsPoint_WhenSayIsRefusedBecauseTooManyAreWaiting()
        {
            var sequencer = new SpeechSequencer(maxPending: 1);
            sequencer.OnSay(Say(SayKind.Audio, 1));
            sequencer.OnSay(Say(SayKind.Audio, 2));
            Drain(sequencer);

            sequencer.OnSay(Say(SayKind.TextOnly, 3, PointTargetKind.Window));
            AssertActions(Drain(sequencer), "played(3,error)");

            sequencer.OnPlaybackFinished(1);
            sequencer.OnPlaybackFinished(2);
            var later = Drain(sequencer);
            Assert.That(Points(later), Is.Empty, Describe(later));

            sequencer.OnCancel();
            Assert.That(Drain(sequencer), Is.Empty, "断った say の指す先は出していないので、下ろすものも無い");
        }

        // ---- どんな操作の列でも ----

        private static readonly PointTargetKind?[] RandomSayPoints = { null, null, PointTargetKind.Cursor, PointTargetKind.Window };
        private static readonly PointTargetKind[] RandomPoints = { PointTargetKind.None, PointTargetKind.Cursor, PointTargetKind.Window };
        private static readonly string[] RandomMotions = { null, null, "wave", "bow" };
        private static readonly LookTargetKind?[] RandomLooks = { null, null, LookTargetKind.Window, LookTargetKind.Cursor };

        [Test]
        public void Sequencer_KeepsPointingAndMotionExclusive_ForRandomOperationSequences()
        {
            var totals = new int[4];
            for (var seed = 0; seed < 400; seed++)
            {
                RunRandomScenario(seed, totals);
            }

            // 空振りを防ぐ: 指し始め・モーションによる取りやめ・止める操作による取りやめが、どれも十分な回数起きたこと
            Assert.That(totals[0], Is.GreaterThan(1000), "指し始めた回数");
            Assert.That(totals[1], Is.GreaterThan(200), "モーションで指すのをやめた回数");
            Assert.That(totals[2], Is.GreaterThan(500), "止める操作で指すのをやめた回数");
            Assert.That(totals[3], Is.GreaterThan(500), "指していないときに止める操作をした回数");
        }

        private static void RunRandomScenario(int seed, int[] totals)
        {
            var random = new Random(seed);
            var sequencer = new SpeechSequencer(random.Next(0, 4));
            var log = new List<string>();
            var pointing = false;
            var playingIds = new List<long>();
            var nextId = 1L;

            for (var step = 0; step < 60; step++)
            {
                var operation = random.Next(0, 9);
                var wasPointing = pointing;
                string context;
                var isStop = false;
                switch (operation)
                {
                    case 0:
                    case 1:
                    {
                        var kind = AllSayKinds[random.Next(AllSayKinds.Length)];
                        var motion = RandomMotions[random.Next(RandomMotions.Length)];
                        var point = motion == null ? RandomSayPoints[random.Next(RandomSayPoints.Length)] : null;
                        var look = RandomLooks[random.Next(RandomLooks.Length)];
                        var id = nextId++;
                        context = "say(" + id + "," + kind + ",motion=" + (motion ?? "-") + ",point=" + (point.HasValue ? point.Value.ToString() : "-") + ")";
                        sequencer.OnSay(Say(kind, id, point, motion, look));
                        if (kind == SayKind.Audio)
                        {
                            playingIds.Add(id);
                        }

                        break;
                    }

                    case 2:
                    {
                        var target = RandomPoints[random.Next(RandomPoints.Length)];
                        context = "point(" + target + ")";
                        sequencer.OnPoint(target);
                        isStop = target == PointTargetKind.None;
                        break;
                    }

                    case 3:
                    {
                        var motion = RandomMotions[random.Next(2, RandomMotions.Length)];
                        context = "motion(" + motion + ")";
                        sequencer.OnMotion(motion);
                        break;
                    }

                    case 4:
                        context = "motion_stop";
                        sequencer.OnMotionStop();
                        isStop = true;
                        break;
                    case 5:
                        context = "cancel";
                        sequencer.OnCancel();
                        isStop = true;
                        break;
                    case 6:
                        context = "disconnect";
                        sequencer.OnDisconnected();
                        isStop = true;
                        break;
                    default:
                    {
                        var id = playingIds.Count > 0 ? playingIds[random.Next(playingIds.Count)] : 0L;
                        context = "finished(" + id + ")";
                        sequencer.OnPlaybackFinished(id);
                        break;
                    }
                }

                var actions = Drain(sequencer);
                var because = "seed " + seed + " after " + context + " " + Describe(actions) + " log: " + string.Join(" ", log);
                log.Add(context + "=>" + Describe(actions));

                var lowered = 0;
                for (var i = 0; i < actions.Count; i++)
                {
                    var setPoint = actions[i] as SetPoint;
                    if (setPoint != null)
                    {
                        if (setPoint.Target == PointTargetKind.None)
                        {
                            Assert.That(pointing, Is.True, because + "（指していないのに SetPoint(None) を出した）");
                            pointing = false;
                            lowered++;
                        }
                        else
                        {
                            Assert.That(i > 0 && actions[i - 1] is StopMotion, Is.True, because + "（指し始める直前に StopMotion が無い）");
                            pointing = true;
                            totals[0]++;
                        }

                        continue;
                    }

                    if (actions[i] is PlayMotion)
                    {
                        Assert.That(pointing, Is.False, because + "（指したままモーションを出した）");
                        if (i > 0 && Describe(actions[i - 1]) == "SetPoint(None)")
                        {
                            totals[1]++;
                        }
                    }
                }

                if (isStop)
                {
                    Assert.That(pointing, Is.False, because + "（止める操作のあとも指している）");
                    Assert.That(lowered, Is.EqualTo(wasPointing ? 1 : 0), because + "（SetPoint(None) の回数）");
                    if (wasPointing)
                    {
                        totals[2]++;
                    }
                    else
                    {
                        totals[3]++;
                    }
                }

                if (operation == 5 || operation == 6)
                {
                    playingIds.Clear();
                }
            }
        }
    }
}
