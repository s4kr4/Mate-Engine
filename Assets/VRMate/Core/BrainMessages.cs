using System.Collections.Generic;

namespace VRMate
{
    public enum VisemeShape
    {
        Sil,
        Aa,
        Ih,
        Ou,
        Ee,
        Oh,
    }

    public struct VisemeKey
    {
        public VisemeKey(double time, VisemeShape shape)
        {
            Time = time;
            Shape = shape;
        }

        /// <summary>Seconds from the start of the WAV.</summary>
        public double Time { get; }

        public VisemeShape Shape { get; }
    }

    public abstract class BrainMessage
    {
    }

    public sealed class SayMessage : BrainMessage
    {
        private static readonly IReadOnlyList<string> NoProblems = new string[0];

        public SayMessage(
            long id,
            long turn,
            string text,
            bool hasAudio,
            string audioBase64,
            IReadOnlyList<VisemeKey> visemes,
            string expression = null,
            string motion = null,
            IReadOnlyList<string> problems = null,
            double? motionHoldAt = null,
            LookTargetKind? look = null,
            PointTargetKind? point = null)
        {
            Id = id;
            Turn = turn;
            Text = text;
            HasAudio = hasAudio;
            AudioBase64 = audioBase64;
            Visemes = visemes;
            Expression = expression;
            Motion = motion;
            MotionHoldAt = motionHoldAt;
            Look = look;
            Point = point;
            Problems = problems == null || problems.Count == 0 ? NoProblems : new List<string>(problems).AsReadOnly();
        }

        public long Id { get; }

        public long Turn { get; }

        public string Text { get; }

        /// <summary>True when the message carried a non-null "audio" field, even if it was not a string.</summary>
        public bool HasAudio { get; }

        /// <summary>The "audio" string, or null when absent or not a string.</summary>
        public string AudioBase64 { get; }

        /// <summary>Validated keys, or null when absent or unusable.</summary>
        public IReadOnlyList<VisemeKey> Visemes { get; }

        /// <summary>A name accepted by CueNames.IsExpression, or null when absent or unusable.</summary>
        public string Expression { get; }

        /// <summary>A name accepted by CueNames.IsMotion, or null when absent or unusable.</summary>
        public string Motion { get; }

        /// <summary>Seconds into the motion to hold, or null for one-shot playback.</summary>
        public double? MotionHoldAt { get; }

        /// <summary>Where to look from this say on, or null when absent or unusable.</summary>
        public LookTargetKind? Look { get; }

        /// <summary>
        /// What to point at from this say on (Cursor or Window), or null when absent, unusable or dropped
        /// because the say also has a motion.
        /// </summary>
        public PointTargetKind? Point { get; }

        /// <summary>
        /// Why an unusable expression, motion, look or point was dropped; the say itself still plays. Never null.
        /// Each reason is bounded in length, so it can be used as a warn-once key.
        /// </summary>
        public IReadOnlyList<string> Problems { get; }
    }

    public sealed class CancelMessage : BrainMessage
    {
    }

    public sealed class ExpressionMessage : BrainMessage
    {
        public ExpressionMessage(string name)
        {
            Name = name;
        }

        /// <summary>Accepted by CueNames.IsExpression; "neutral" gives the face back to upstream.</summary>
        public string Name { get; }
    }

    public sealed class MotionMessage : BrainMessage
    {
        public MotionMessage(string name, double? holdAt = null)
        {
            Name = name;
            HoldAt = holdAt;
        }

        /// <summary>Accepted by CueNames.IsMotion.</summary>
        public string Name { get; }

        public double? HoldAt { get; }
    }

    public sealed class MotionStopMessage : BrainMessage
    {
    }

    /// <summary>What the avatar's head, spine and eyes follow; the avatar turns the name into a screen point.</summary>
    public enum LookTargetKind
    {
        /// <summary>The mouse cursor: upstream's tracking as it is.</summary>
        Cursor,

        /// <summary>The frontmost visible window other than the avatar's own.</summary>
        Window,

        /// <summary>Straight ahead, at the person in front of the screen.</summary>
        User,
    }

    public sealed class LookMessage : BrainMessage
    {
        public LookMessage(LookTargetKind target)
        {
            Target = target;
        }

        public LookTargetKind Target { get; }
    }

    /// <summary>What the avatar points at with one arm; the avatar turns the name into a screen point.</summary>
    public enum PointTargetKind
    {
        /// <summary>Lowers the arm.</summary>
        None,

        /// <summary>The mouse cursor.</summary>
        Cursor,

        /// <summary>The window LookTarget picks: the frontmost visible one other than the avatar's own.</summary>
        Window,
    }

    public sealed class PointMessage : BrainMessage
    {
        public PointMessage(PointTargetKind target)
        {
            Target = target;
        }

        public PointTargetKind Target { get; }
    }

    /// <summary>Where the brain is in a push-to-talk turn.</summary>
    public enum ListenState
    {
        Idle,
        Recording,
        Recognizing,
    }

    public sealed class ListenMessage : BrainMessage
    {
        public ListenMessage(ListenState state)
        {
            State = state;
        }

        public ListenState State { get; }
    }

    public sealed class ThinkingMessage : BrainMessage
    {
        public ThinkingMessage(bool isOn)
        {
            IsOn = isOn;
        }

        /// <summary>True when the brain started making a reply ("on"), false when it finished ("off").</summary>
        public bool IsOn { get; }
    }

    public sealed class TestModeMessage : BrainMessage
    {
        public TestModeMessage(bool isOn)
        {
            IsOn = isOn;
        }

        public bool IsOn { get; }
    }

    public sealed class HeardMessage : BrainMessage
    {
        public HeardMessage(string text)
        {
            Text = text;
        }

        /// <summary>
        /// A sentence the brain recognized and queued, as the decoded JSON string (possibly empty): an unpaired
        /// surrogate escaped as \uXXXX is read as U+FFFD, a surrogate pair is kept. It arrives before any say
        /// of the reply to it.
        /// </summary>
        public string Text { get; }
    }

    /// <summary>One tool the brain called in a turn.</summary>
    public sealed class ToolCall
    {
        public ToolCall(string name, bool ok)
        {
            Name = name;
            Ok = ok;
        }

        /// <summary>
        /// The tool's name exactly as received (any string, never rewritten), or null when the brain was asked for a
        /// tool it does not list. It comes from the LLM's output, so it is never shown as it is.
        /// </summary>
        public string Name { get; }

        /// <summary>False when the tool returned a failure.</summary>
        public bool Ok { get; }
    }

    public sealed class ToolsMessage : BrainMessage
    {
        public ToolsMessage(long turn, IReadOnlyList<ToolCall> calls)
        {
            Turn = turn;
            Calls = new List<ToolCall>(calls).AsReadOnly();
        }

        /// <summary>The reply these calls were made for: the same turn as its says.</summary>
        public long Turn { get; }

        /// <summary>The calls in the order they were made; at least one. Never null.</summary>
        public IReadOnlyList<ToolCall> Calls { get; }
    }

    public sealed class IgnoredMessage : BrainMessage
    {
        public IgnoredMessage(string reason)
        {
            Reason = reason;
        }

        public string Reason { get; }
    }

    public sealed class InvalidMessage : BrainMessage
    {
        public InvalidMessage(long? id, string reason, bool isCue = false)
        {
            Id = id;
            Reason = reason;
            IsCue = isCue;
        }

        /// <summary>The say id when it could be read, so that the brain can still be answered.</summary>
        public long? Id { get; }

        public string Reason { get; }

        /// <summary>
        /// True for an expression, motion, look or point message. Its Reason is then bounded in length and names
        /// the value, so it can be used as a warn-once key.
        /// </summary>
        public bool IsCue { get; }
    }
}
