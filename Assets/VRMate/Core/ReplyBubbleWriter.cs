using System;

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
    }

    /// <summary>
    /// Writes replies into bubbles, one bubble per reply. The bubble's displayed text is rewritten (Markdown turned
    /// into tags), so each bubble is always given the reply's raw text as received, never its displayed text.
    /// A new bubble is started for another reply or when the current bubble is no longer shown.
    /// While thinking, a bubble of one to three dots shows; the next reply text is written into it instead of a new
    /// bubble, and it is removed if thinking ends before any text came. A bubble trimmed away is never touched again.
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

            if (_thinkingBubble != null)
            {
                var thinkingBubble = _thinkingBubble;
                _thinkingBubble = null;
                if (_view.IsShown(thinkingBubble))
                {
                    // The dots bubble holds no reply yet: this text starts it, whichever reply it belongs to.
                    _replyText.Append(new ReplyId(connection, turn), text, false);
                    _bubble = thinkingBubble;
                    _view.Set(_bubble, _replyText.Text);
                    return;
                }
            }

            bool bubbleAlive = _bubble != null && _view.IsShown(_bubble);
            if (_replyText.Append(new ReplyId(connection, turn), text, bubbleAlive))
            {
                _bubble = _view.Add(_replyText.Text);
            }
            else
            {
                _view.Set(_bubble, _replyText.Text);
            }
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
