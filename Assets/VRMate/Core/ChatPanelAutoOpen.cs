using System;

namespace VRMate
{
    /// <summary>
    /// The chat panel as far as opening and closing it goes. It is never closed automatically: only the player closes
    /// it, by hand or with Esc through ChatPanelCloseKey.
    /// </summary>
    public interface IChatPanel
    {
        /// <summary>Whether the panel is shown now. Read on every notice, since the player may have closed it.</summary>
        bool IsOpen { get; }

        void Open();

        void Close();
    }

    /// <summary>
    /// Opens a closed chat panel when aruka is about to add text to a bubble (a reply text that is not empty, or a heard
    /// sentence) and when recording starts, so the text and "listening" are seen. An open panel is left as it is and is
    /// never closed here. Not thread-safe; call from one thread.
    /// </summary>
    public sealed class ChatPanelAutoOpen
    {
        private readonly IChatPanel _panel;

        public ChatPanelAutoOpen(IChatPanel panel)
        {
            _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        }

        /// <summary>
        /// Call before the reply text is added to its bubble. Null or empty text opens nothing, as ReplyBubbleWriter
        /// adds nothing for it; any other text opens, including whitespace only.
        /// </summary>
        public void OnReply(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            OpenIfClosed();
        }

        /// <summary>Opens on recording only; idle and recognizing follow a recording that already opened the panel.</summary>
        public void OnListen(ListenState state)
        {
            if (state != ListenState.Recording)
            {
                return;
            }

            OpenIfClosed();
        }

        /// <summary>Call before the heard sentence is added as a bubble. Every heard sentence becomes a bubble, so any text opens, null and empty included.</summary>
        public void OnHeard(string text)
        {
            OpenIfClosed();
        }

        private void OpenIfClosed()
        {
            if (_panel.IsOpen)
            {
                return;
            }

            _panel.Open();
        }
    }
}
