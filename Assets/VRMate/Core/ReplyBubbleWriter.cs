using System;
using System.Collections.Generic;

namespace VRMate
{
    /// <summary>
    /// The bubbles a reply is written into. TBubble is whatever the view uses for one bubble.
    /// </summary>
    public interface IReplyBubbleView<TBubble> where TBubble : class
    {
        /// <summary>Shows a new bubble with text and returns it.</summary>
        TBubble Add(string text);

        /// <summary>Replaces the whole text of a bubble Add returned.</summary>
        void Set(TBubble bubble, string text);

        /// <summary>Whether a bubble Add returned is still shown (not trimmed away).</summary>
        bool IsShown(TBubble bubble);

        /// <summary>Takes away a shown bubble Add returned.</summary>
        void Remove(TBubble bubble);

        /// <summary>Shows tags under the text of a bubble Add returned, in place of any tags it showed before.</summary>
        void SetTags(TBubble bubble, IReadOnlyList<ToolTag> tags);
    }

    /// <summary>
    /// Writes replies into bubbles, one bubble per reply. The bubble's displayed text is rewritten (Markdown turned
    /// into tags), so each bubble is always given the reply's raw text, never its displayed text. The raw text is
    /// given as received except for its leading white space, which is left out: an LLM's output can start with line
    /// breaks, which would leave the bubble's first line empty.
    /// A new bubble is started for another reply or when the current bubble is no longer shown.
    /// While thinking, a bubble of one to three dots shows; the next reply text is written into it instead of a new
    /// bubble, and it is removed if thinking ends before any text came. A bubble trimmed away is never touched again.
    /// A reply's tool tags are shown apart from its text: the bubble's text is only the reply's text, and the bubble
    /// shows the last tags the reply was given, whichever of them came first.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class ReplyBubbleWriter<TBubble> where TBubble : class
    {
        /// <summary>How long each count of dots shows: one, two, three, then one again.</summary>
        public const float DotSeconds = 0.4f;

        private const int MaxDots = 3;
        private const string Dot = "・";

        private readonly IReplyBubbleView<TBubble> _view;
        private readonly ReplyText _replyText = new ReplyText();
        private TBubble _bubble;

        private bool _thinking;

        // The dots bubble while it is not yet a reply, not removed and not known to be trimmed away; null otherwise.
        private TBubble _thinkingBubble;
        private double _dotTime;
        private int _dots;

        // The last tags given and the reply they belong to; null when none were given.
        private IReadOnlyList<ToolTag> _tags;
        private ReplyId _tagsReply;

        public ReplyBubbleWriter(IReplyBubbleView<TBubble> view)
        {
            _view = view ?? throw new ArgumentNullException(nameof(view));
        }

        /// <summary>
        /// Starting adds the dots bubble (once, however often it is called while thinking); ending removes it unless
        /// a reply text was written into it.
        /// </summary>
        public void SetThinking(bool thinking)
        {
            if (thinking == _thinking)
            {
                return;
            }

            _thinking = thinking;
            if (thinking)
            {
                // The text after this belongs in the dots bubble, even the rest of a reply already being written.
                _replyText.Clear();
                _dotTime = 0d;
                _dots = 1;
                _thinkingBubble = _view.Add(Dots(_dots));
                return;
            }

            if (_thinkingBubble != null && _view.IsShown(_thinkingBubble))
            {
                _view.Remove(_thinkingBubble);
            }

            _thinkingBubble = null;
        }

        /// <summary>Moves the dots by delta seconds (negative or non-finite counts as 0).</summary>
        public void Tick(float delta)
        {
            if (_thinkingBubble == null || !(delta > 0f) || float.IsInfinity(delta))
            {
                return;
            }

            // Kept within one cycle so a long wait does not lose precision.
            _dotTime = (_dotTime + delta) % (MaxDots * (double)DotSeconds);
            var dots = Math.Min(MaxDots, 1 + (int)(_dotTime / DotSeconds));
            if (dots == _dots)
            {
                return;
            }

            _dots = dots;
            if (!_view.IsShown(_thinkingBubble))
            {
                _thinkingBubble = null;
                return;
            }

            _view.Set(_thinkingBubble, Dots(dots));
        }

        /// <summary>
        /// Appends text to the reply identified by connection and turn. Null or empty text changes nothing.
        /// </summary>
        public void Append(long connection, long turn, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            Write(new ReplyId(connection, turn), text);
        }

        /// <summary>
        /// Shows tags on the bubble of the reply identified by connection and turn, replacing tags it was given before.
        /// Without a shown bubble for that reply, the dots bubble (if shown) or a new bubble gets the tags and an empty
        /// text, and the reply's text that comes later is written into it. Null or empty tags change nothing.
        /// </summary>
        public void SetTags(long connection, long turn, IReadOnlyList<ToolTag> tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return;
            }

            var reply = new ReplyId(connection, turn);
            // A copy, so the tags put again on a later bubble are the ones given here.
            _tags = new List<ToolTag>(tags).AsReadOnly();
            _tagsReply = reply;
            if (!Write(reply, string.Empty) && _bubble != null)
            {
                _view.SetTags(_bubble, _tags);
            }
        }

        /// <summary>
        /// Appends text (possibly empty) to reply and shows the result: in the dots bubble if one is shown, else in the
        /// reply's bubble, else in a new bubble. A new bubble gets the reply's tags too, so tags outlive a bubble trimmed
        /// away. Returns true when it put the reply's tags on the bubble.
        /// </summary>
        private bool Write(ReplyId reply, string text)
        {
            if (_thinkingBubble != null)
            {
                var thinkingBubble = _thinkingBubble;
                _thinkingBubble = null;
                if (_view.IsShown(thinkingBubble))
                {
                    // The dots bubble holds no reply yet: this text starts it, whichever reply it belongs to.
                    _replyText.Append(reply, text, false);
                    _bubble = thinkingBubble;
                    _view.Set(_bubble, BubbleText());
                    return false;
                }
            }

            // _bubble is null when Add returned null; it is then never passed to the view.
            bool bubbleAlive = _bubble != null && _view.IsShown(_bubble);
            if (_replyText.Append(reply, text, bubbleAlive))
            {
                _bubble = _view.Add(BubbleText());
                if (_bubble == null || _tags == null || _tagsReply != reply)
                {
                    return false;
                }

                _view.SetTags(_bubble, _tags);
                return true;
            }

            // Nothing to write when only tags came for the shown bubble: its text is unchanged.
            if (text.Length > 0)
            {
                _view.Set(_bubble, BubbleText());
            }

            return false;
        }

        /// <summary>The reply's raw text without its leading white space (char.IsWhiteSpace), as the bubble shows it.</summary>
        private string BubbleText()
        {
            return _replyText.Text.TrimStart();
        }

        private static string Dots(int count)
        {
            switch (count)
            {
                case 1:
                    return Dot;
                case 2:
                    return Dot + Dot;
                default:
                    return Dot + Dot + Dot;
            }
        }
    }
}
