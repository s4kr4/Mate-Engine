using System;

namespace VRMate
{
    /// <summary>
    /// Closes an open chat panel when Esc is pressed. Upstream closes it only with the mouse (right or middle click on
    /// the avatar). An Esc pressed while the IME is composing cancels the composition, so it does not close the panel.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class ChatPanelCloseKey
    {
        private readonly IChatPanel _panel;

        public ChatPanelCloseKey(IChatPanel panel)
        {
            _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        }

        /// <summary>
        /// Call every frame with whether Esc went down this frame and the IME composition string. Returns whether Close
        /// was called: also true for a panel that cannot be found, which counts as open and which Close leaves as it is.
        /// IsOpen is read only on an Esc frame, since finding the panel is not meant for every frame.
        /// </summary>
        public bool OnFrame(bool escapeDown, string compositionString)
        {
            if (!escapeDown || !string.IsNullOrEmpty(compositionString))
            {
                return false;
            }

            if (!_panel.IsOpen)
            {
                return false;
            }

            _panel.Close();
            return true;
        }
    }
}
