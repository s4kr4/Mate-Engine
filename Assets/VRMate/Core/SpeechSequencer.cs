using System;
using System.Collections.Generic;

namespace VRMate
{
    public abstract class SpeechAction
    {
    }

    public sealed class PlayAudio : SpeechAction
    {
        public PlayAudio(long id, PcmAudio audio, VisemeTimeline timeline)
        {
            Id = id;
            Audio = audio;
            Timeline = timeline;
        }

        public long Id { get; }

        public PcmAudio Audio { get; }

        /// <summary>Null when the say had no usable visemes.</summary>
        public VisemeTimeline Timeline { get; }
    }

    public sealed class StopAudio : SpeechAction
    {
    }

    public sealed class AppendText : SpeechAction
    {
        public AppendText(long connection, long turn, string text)
        {
            Connection = connection;
            Turn = turn;
            Text = text;
        }

        /// <summary>Changes on every disconnect; a turn only identifies a reply within one connection.</summary>
        public long Connection { get; }

        public long Turn { get; }

        public string Text { get; }
    }

    public sealed class SendMessage : SpeechAction
    {
        public SendMessage(string json)
        {
            Json = json;
        }

        public string Json { get; }
    }

    public sealed class SetExpression : SpeechAction
    {
        public SetExpression(string name)
        {
            Name = name;
        }

        /// <summary>Accepted by CueNames.IsExpression; "neutral" gives the face back to upstream.</summary>
        public string Name { get; }
    }

    public sealed class PlayMotion : SpeechAction
    {
        public PlayMotion(string name, double? holdAt = null)
        {
            Name = name;
            HoldAt = holdAt;
        }

        /// <summary>Accepted by CueNames.IsMotion.</summary>
        public string Name { get; }

        public double? HoldAt { get; }
    }

    public sealed class StopMotion : SpeechAction
    {
    }

    public sealed class SetLook : SpeechAction
    {
        public SetLook(LookTargetKind target)
        {
            Target = target;
        }

        public LookTargetKind Target { get; }
    }

    public sealed class SetPoint : SpeechAction
    {
        public SetPoint(PointTargetKind target)
        {
            Target = target;
        }

        public PointTargetKind Target { get; }
    }

    public sealed class ShowToolMarks : SpeechAction
    {
        public ShowToolMarks(long connection, long turn, IReadOnlyList<ToolCall> calls)
        {
            Connection = connection;
            Turn = turn;
            Calls = calls;
        }

        /// <summary>The same number AppendText carries at this point: a turn only identifies a reply within one connection.</summary>
        public long Connection { get; }

        public long Turn { get; }

        /// <summary>The calls as received, in order.</summary>
        public IReadOnlyList<ToolCall> Calls { get; }
    }

    /// <summary>
    /// Orders says: at most one plays at a time, the rest wait in arrival order up to maxPending.
    /// Every say that is not cancelled gets exactly one "played"; "started" comes after its text is
    /// shown and only for says that actually start. Cancel and disconnect drop everything silently.
    /// Disconnect also moves to a new connection number: a restarted brain counts turns again from
    /// the start, so a reply is identified by connection and turn together, never by turn alone.
    /// A say's expression, motion, point and look are shown when the say starts, right before its text (the
    /// look last); standalone ones at once. Cancel and disconnect undo only what was actually shown: the
    /// expression (unless neutral came after it), the motion (unless stopped since), the point (unless
    /// lowered since) and the look (unless it is the cursor again).
    /// Pointing and motions use the same arms, so they never overlap: every SetPoint that raises the arm
    /// comes right after a StopMotion, and a PlayMotion while pointing comes right after SetPoint(None).
    /// Motion stop lowers the arm too.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class SpeechSequencer
    {
        public const int DefaultMaxPending = 4;

        private readonly int _maxPending;
        private readonly Queue<SayMessage> _pending = new Queue<SayMessage>();
        private readonly List<SpeechAction> _actions = new List<SpeechAction>();
        private long? _playingId;
        private long _connection;
        private bool _expressionShown;
        private bool _motionShown;
        private bool _lookShown;
        private bool _pointShown;

        public SpeechSequencer(int maxPending = DefaultMaxPending)
        {
            _maxPending = Math.Max(0, maxPending);
        }

        public bool IsPlaying
        {
            get { return _playingId.HasValue; }
        }

        public void OnSay(SayMessage say)
        {
            if (say == null)
            {
                throw new ArgumentNullException(nameof(say));
            }

            if (_playingId.HasValue)
            {
                if (_pending.Count >= _maxPending)
                {
                    _actions.Add(new SendMessage(BrainProtocol.Played(say.Id, "avatar: too many says waiting")));
                    return;
                }

                _pending.Enqueue(say);
                return;
            }

            Begin(say);
            RunPending();
        }

        /// <summary>Ignored unless id is the say that is playing now.</summary>
        public void OnPlaybackFinished(long id)
        {
            if (_playingId != id)
            {
                return;
            }

            _playingId = null;
            _actions.Add(new SendMessage(BrainProtocol.Played(id)));
            RunPending();
        }

        /// <summary>Shown at once, without touching the says; names CueNames.IsExpression refuses are ignored.</summary>
        public void OnExpression(string name)
        {
            if (CueNames.IsExpression(name))
            {
                ShowExpression(name);
            }
        }

        /// <summary>Played at once, without touching the says; names CueNames.IsMotion refuses are ignored.</summary>
        public void OnMotion(string name, double? holdAt = null)
        {
            if (CueNames.IsMotion(name))
            {
                ShowMotion(name, holdAt);
            }
        }

        /// <summary>Releases a motion and lowers a pointing arm, without interrupting speech.</summary>
        public void OnMotionStop()
        {
            if (_motionShown)
            {
                _motionShown = false;
                _actions.Add(new StopMotion());
            }

            ShowPoint(PointTargetKind.None);
        }

        /// <summary>
        /// Shown at once, without touching the says. Raising the arm is shown every time, even when it points
        /// there already; None is shown only while pointing.
        /// </summary>
        public void OnPoint(PointTargetKind target)
        {
            ShowPoint(target);
        }

        /// <summary>Shown at once (every time, even when it looks there already), without touching the says.</summary>
        public void OnLook(LookTargetKind target)
        {
            ShowLook(target);
        }

        /// <summary>
        /// Shown at once, without touching the says: the marks are kept as tags below their reply's text, so they need
        /// not wait for the says still queued. Nothing is sent to the brain.
        /// </summary>
        public void OnTools(ToolsMessage tools)
        {
            if (tools == null)
            {
                throw new ArgumentNullException(nameof(tools));
            }

            _actions.Add(new ShowToolMarks(_connection, tools.Turn, tools.Calls));
        }

        public void OnCancel()
        {
            StopAll();
        }

        public void OnDisconnected()
        {
            StopAll();
            _connection++;
        }

        public IReadOnlyList<SpeechAction> DrainActions()
        {
            var drained = _actions.ToArray();
            _actions.Clear();
            return drained;
        }

        private void StopAll()
        {
            _pending.Clear();
            if (_playingId.HasValue)
            {
                _playingId = null;
                _actions.Add(new StopAudio());
            }

            if (_expressionShown)
            {
                ShowExpression(CueNames.Neutral);
            }

            if (_motionShown)
            {
                _motionShown = false;
                _actions.Add(new StopMotion());
            }

            ShowPoint(PointTargetKind.None);

            if (_lookShown)
            {
                ShowLook(LookTargetKind.Cursor);
            }
        }

        private void ShowCues(SayMessage say)
        {
            OnExpression(say.Expression);
            OnMotion(say.Motion, say.MotionHoldAt);
            if (say.Point.HasValue)
            {
                ShowPoint(say.Point.Value);
            }

            if (say.Look.HasValue)
            {
                ShowLook(say.Look.Value);
            }
        }

        private void ShowLook(LookTargetKind target)
        {
            _lookShown = target != LookTargetKind.Cursor;
            _actions.Add(new SetLook(target));
        }

        private void ShowExpression(string name)
        {
            _expressionShown = name != CueNames.Neutral;
            _actions.Add(new SetExpression(name));
        }

        private void ShowPoint(PointTargetKind target)
        {
            if (target == PointTargetKind.None)
            {
                if (_pointShown)
                {
                    _pointShown = false;
                    _actions.Add(new SetPoint(PointTargetKind.None));
                }

                return;
            }

            // Sent even when no motion is known to play: the avatar may still be loading one it was asked for,
            // which would otherwise start under the pointing arm. Stopping nothing is harmless.
            _motionShown = false;
            _actions.Add(new StopMotion());
            _pointShown = true;
            _actions.Add(new SetPoint(target));
        }

        private void ShowMotion(string name, double? holdAt)
        {
            ShowPoint(PointTargetKind.None);
            _motionShown = true;
            _actions.Add(new PlayMotion(name, holdAt));
        }

        private void RunPending()
        {
            while (!_playingId.HasValue && _pending.Count > 0)
            {
                Begin(_pending.Dequeue());
            }
        }

        private void Begin(SayMessage say)
        {
            if (!say.HasAudio)
            {
                ShowCues(say);
                _actions.Add(new AppendText(_connection, say.Turn, say.Text));
                _actions.Add(new SendMessage(BrainProtocol.Started(say.Id)));
                _actions.Add(new SendMessage(BrainProtocol.Played(say.Id)));
                return;
            }

            PcmAudio audio = null;
            string error;
            if (say.AudioBase64 == null)
            {
                error = "audio: not a string";
            }
            else
            {
                WavDecoder.TryDecodeBase64(say.AudioBase64, out audio, out error);
            }

            if (audio == null)
            {
                // The text (and its cues) is still shown so the speech bubble does not lose a sentence.
                ShowCues(say);
                _actions.Add(new AppendText(_connection, say.Turn, say.Text));
                _actions.Add(new SendMessage(BrainProtocol.Played(say.Id, string.IsNullOrEmpty(error) ? "audio: unplayable" : error)));
                return;
            }

            var timeline = say.Visemes != null ? new VisemeTimeline(say.Visemes) : null;
            _playingId = say.Id;
            _actions.Add(new PlayAudio(say.Id, audio, timeline));
            ShowCues(say);
            _actions.Add(new AppendText(_connection, say.Turn, say.Text));
            _actions.Add(new SendMessage(BrainProtocol.Started(say.Id)));
        }
    }
}
