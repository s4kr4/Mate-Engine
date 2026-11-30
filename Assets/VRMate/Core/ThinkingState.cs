using System;

namespace VRMate
{
    /// <summary>
    /// Whether aruka is thinking: true only while no off, start of a say's playback, cancel or disconnect has come after
    /// the last thinking on. The brain decides when a reply is being made; this only keeps what it said, in one place.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class ThinkingState
    {
        public bool IsThinking { get; private set; }

        /// <summary>Raised only when IsThinking changes, with its new value.</summary>
        public event Action<bool> Changed;

        /// <summary>The brain's thinking message: on starts thinking, off ends it.</summary>
        public void OnThinking(bool on)
        {
            Set(on);
        }

        /// <summary>A say started playing (also one with text only): the reply has come, so thinking is over.</summary>
        public void OnSayStarted()
        {
            Set(false);
        }

        public void OnCancel()
        {
            Set(false);
        }

        /// <summary>The brain that said on is gone and will never say off.</summary>
        public void OnDisconnected()
        {
            Set(false);
        }

        private void Set(bool thinking)
        {
            if (IsThinking == thinking)
            {
                return;
            }

            IsThinking = thinking;
            Changed?.Invoke(thinking);
        }
    }
}
