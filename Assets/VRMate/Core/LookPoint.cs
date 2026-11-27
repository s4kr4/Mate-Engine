using System.Collections.Generic;

namespace VRMate
{
    /// <summary>
    /// A rectangle in desktop coordinates as the WinAPI gives them: origin at the top left of the primary
    /// monitor, y going down, negative on monitors to the left or above. Right and bottom are exclusive.
    /// </summary>
    public readonly struct DesktopRect
    {
        public DesktopRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Left { get; }

        public int Top { get; }

        public int Right { get; }

        public int Bottom { get; }
    }

    /// <summary>A top-level window as seen by the enumeration; only its rectangle is kept.</summary>
    public readonly struct WindowCandidate
    {
        public WindowCandidate(
            DesktopRect rect,
            bool isVisible,
            bool isMinimized,
            bool isCloaked,
            bool hasTitle,
            bool isTopLevel,
            bool isOwn,
            bool isShell,
            bool isTransparent,
            bool isMascot)
        {
            IsShell = isShell;
            IsTransparent = isTransparent;
            IsMascot = isMascot;
            Rect = rect;
            IsVisible = isVisible;
            IsMinimized = isMinimized;
            IsCloaked = isCloaked;
            HasTitle = hasTitle;
            IsTopLevel = isTopLevel;
            IsOwn = isOwn;
        }

        public DesktopRect Rect { get; }

        public bool IsVisible { get; }

        public bool IsMinimized { get; }

        /// <summary>Hidden by the DWM (another virtual desktop, a suspended app) while still "visible".</summary>
        public bool IsCloaked { get; }

        public bool HasTitle { get; }

        public bool IsTopLevel { get; }

        /// <summary>A window of the avatar's own process.</summary>
        public bool IsOwn { get; }

        /// <summary>Part of the desktop shell (the desktop itself, the taskbar and the like), not a window one opens.</summary>
        public bool IsShell { get; }

        /// <summary>Layered so that it is not really seen or clicked (an overlay that lets clicks through).</summary>
        public bool IsTransparent { get; }

        /// <summary>Another desktop mascot app's window, like the avatar's own.</summary>
        public bool IsMascot { get; }
    }

    /// <summary>A point in Unity's screen coordinates (origin at the bottom left of the avatar's view, y going up).</summary>
    public readonly struct ScreenPoint
    {
        public ScreenPoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }

        public double Y { get; }
    }

    /// <summary>What to give upstream's tracking this frame.</summary>
    public enum LookWrite
    {
        /// <summary>Nothing (null): upstream follows the cursor, or does nothing while its setting is off.</summary>
        None,

        /// <summary>The head's own screen point, which turns nothing: the body eases back to its pose.</summary>
        Head,

        /// <summary>The point of the look target.</summary>
        Point,
    }

    /// <summary>
    /// Turns a look target into the one screen point the avatar's head, spine and eyes follow, and picks
    /// the window to look at. Window and avatar rectangles come in desktop coordinates; the point goes out
    /// in Unity's screen coordinates, relative to the avatar's client area and scaled to Unity's pixels.
    /// </summary>
    public static class LookPoint
    {
        /// <summary>Only this many windows from the front are looked at, however many the desktop has.</summary>
        public const int MaxWindowCandidates = 256;

        /// <summary>
        /// How long the head point is given after the last point while mouse tracking is off. Upstream's head
        /// eases with a time constant of 0.1 s, so less than 0.01% of the turn is left when it stops.
        /// </summary>
        public const double ReleaseSeconds = 1.0;

        // Smaller windows are not picked, the same limits as upstream's AvatarWindowHandler for windows to sit on.
        public const int MinWindowWidth = 200;
        public const int MinWindowHeight = 60;

        /// <summary>
        /// The frontmost candidate (within the first MaxWindowCandidates) that is visible, not minimized,
        /// not cloaked, titled, top-level, neither the avatar's own nor the shell's, nor transparent, nor
        /// another mascot's, and at least MinWindowWidth by MinWindowHeight.
        /// </summary>
        public static bool TryPickWindow(IReadOnlyList<WindowCandidate> frontToBack, out DesktopRect window)
        {
            window = default(DesktopRect);
            if (frontToBack == null)
            {
                return false;
            }

            var count = frontToBack.Count < MaxWindowCandidates ? frontToBack.Count : MaxWindowCandidates;
            for (var i = 0; i < count; i++)
            {
                var candidate = frontToBack[i];
                if (IsFit(candidate))
                {
                    window = candidate.Rect;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The cursor for Cursor, the head for User, and the window's center for Window. Window falls back
        /// to the cursor when there is no window, the avatar's client area is not known or not positive, or
        /// the screen size is not a positive finite number.
        /// </summary>
        /// <param name="screenWidth">Unity's screen width (Screen.width), in Unity's pixels.</param>
        /// <param name="screenHeight">Unity's screen height (Screen.height), in Unity's pixels.</param>
        public static ScreenPoint Resolve(
            LookTargetKind target,
            ScreenPoint cursor,
            ScreenPoint head,
            DesktopRect? window,
            DesktopRect? avatarClient,
            double screenWidth,
            double screenHeight)
        {
            switch (target)
            {
                case LookTargetKind.User:
                    return head;
                case LookTargetKind.Window:
                    if (!window.HasValue || !avatarClient.HasValue || !IsPositiveFinite(screenWidth) || !IsPositiveFinite(screenHeight))
                    {
                        return cursor;
                    }

                    var w = window.Value;
                    var client = avatarClient.Value;
                    long clientWidth = (long)client.Right - client.Left;
                    long clientHeight = (long)client.Bottom - client.Top;
                    if (clientWidth <= 0 || clientHeight <= 0)
                    {
                        return cursor;
                    }

                    // In long, so that the sum of two ints near their ends does not overflow.
                    var centerX = ((long)w.Left + w.Right) / 2.0;
                    var centerY = ((long)w.Top + w.Bottom) / 2.0;

                    // Desktop y goes down from the top; Unity's goes up from the bottom of the client area.
                    // The client area is in the window's physical pixels, which need not be Unity's one to one
                    // (WalkPlayer converts the same way), so the offset is scaled to the screen size.
                    return new ScreenPoint(
                        (centerX - client.Left) * screenWidth / clientWidth,
                        (client.Bottom - centerY) * screenHeight / clientHeight);
                default:
                    return cursor;
            }
        }

        /// <summary>
        /// The point when there is one. Otherwise nothing while mouse tracking is on (upstream follows the
        /// cursor itself). While it is off, writing nothing at once would stop upstream's tracking with the
        /// turn it added still on, so the body would jump back in one frame; for less than ReleaseSeconds after
        /// the last point the head's own point is given instead, which upstream eases toward with its usual
        /// smoothing. secondsSincePoint is null when no point was written; negative or non-finite counts as over.
        /// </summary>
        public static LookWrite Decide(bool hasPoint, bool hasHead, bool trackingEnabled, double? secondsSincePoint)
        {
            if (hasPoint)
            {
                return LookWrite.Point;
            }

            if (trackingEnabled || !hasHead || !secondsSincePoint.HasValue)
            {
                return LookWrite.None;
            }

            // NaN fails both comparisons; +infinity fails the second.
            var seconds = secondsSincePoint.Value;
            return seconds >= 0 && seconds < ReleaseSeconds ? LookWrite.Head : LookWrite.None;
        }

        private static bool IsPositiveFinite(double value)
        {
            return value > 0 && !double.IsInfinity(value);
        }

        private static bool IsFit(WindowCandidate candidate)
        {
            if (!candidate.IsVisible || candidate.IsMinimized || candidate.IsCloaked || !candidate.HasTitle || !candidate.IsTopLevel || candidate.IsOwn
                || candidate.IsShell || candidate.IsTransparent || candidate.IsMascot)
            {
                return false;
            }

            // In long: the int difference of a reversed rectangle at the ends of the range wraps to a positive value.
            var rect = candidate.Rect;
            return (long)rect.Right - rect.Left >= MinWindowWidth && (long)rect.Bottom - rect.Top >= MinWindowHeight;
        }
    }
}
