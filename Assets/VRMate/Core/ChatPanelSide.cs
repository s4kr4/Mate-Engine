using System;

namespace VRMate
{
    /// <summary>The side of the avatar the chat panel is shown on.</summary>
    public enum ChatPanelSideKind
    {
        /// <summary>The side the scene places it on (the avatar's left).</summary>
        Default,

        /// <summary>The other side (the avatar's right).</summary>
        Opposite,
    }

    /// <summary>
    /// Decides which side of the avatar the chat panel goes on, from the left and right edges of the monitor and of
    /// the panel as it would be on either side. Works in whatever x coordinates the caller uses, as long as all six
    /// values share them.
    /// </summary>
    public static class ChatPanelSide
    {
        /// <summary>
        /// The default side when it fits on the monitor (edges included); otherwise the opposite side when that fits;
        /// otherwise the side with more of its width on the monitor, the default side on a tie. Widths are compared by
        /// the overlap with the monitor, not by how far a side reaches out, as the two sides may differ in width.
        /// A value that is not finite, or a monitor or side whose right is left of its left, cannot be measured, and
        /// the panel stays on the default side rather than move on a bad reading.
        /// </summary>
        public static ChatPanelSideKind Choose(
            float monitorLeft, float monitorRight,
            float defaultLeft, float defaultRight,
            float oppositeLeft, float oppositeRight)
        {
            if (!IsSpan(monitorLeft, monitorRight) || !IsSpan(defaultLeft, defaultRight) || !IsSpan(oppositeLeft, oppositeRight))
            {
                return ChatPanelSideKind.Default;
            }

            if (Fits(monitorLeft, monitorRight, defaultLeft, defaultRight))
            {
                return ChatPanelSideKind.Default;
            }

            if (Fits(monitorLeft, monitorRight, oppositeLeft, oppositeRight))
            {
                return ChatPanelSideKind.Opposite;
            }

            var defaultVisible = Visible(monitorLeft, monitorRight, defaultLeft, defaultRight);
            var oppositeVisible = Visible(monitorLeft, monitorRight, oppositeLeft, oppositeRight);
            return oppositeVisible > defaultVisible ? ChatPanelSideKind.Opposite : ChatPanelSideKind.Default;
        }

        private static bool IsSpan(float left, float right)
        {
            return IsFinite(left) && IsFinite(right) && left <= right;
        }

        private static bool Fits(float monitorLeft, float monitorRight, float left, float right)
        {
            return monitorLeft <= left && right <= monitorRight;
        }

        // In double, so that the difference of two large pixel coordinates keeps its fraction.
        private static double Visible(float monitorLeft, float monitorRight, float left, float right)
        {
            var overlap = (double)Math.Min(right, monitorRight) - Math.Max(left, monitorLeft);
            return overlap > 0.0 ? overlap : 0.0;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
