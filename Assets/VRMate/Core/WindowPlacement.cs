using System;
using System.Collections.Generic;

namespace VRMate
{
    /// <summary>A rectangle in the window system's coordinates: its top-left corner (X, Y) and its size.</summary>
    public readonly struct ScreenRect
    {
        public ScreenRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public float X { get; }

        public float Y { get; }

        public float Width { get; }

        public float Height { get; }
    }

    /// <summary>
    /// Decides where a saved window goes at startup. The window's center is (x + width/2, y + height/2),
    /// worked out in double. If it lies on a valid monitor (edges included), the saved position is kept
    /// bit for bit. Otherwise the window moves just enough for its center to land on the monitor nearest
    /// to it (Euclidean distance to the rectangle; the lower index on a tie). The whole window is not
    /// fitted into the monitor: a transparent window hanging off the screen is normal use, and fitting it
    /// would move the avatar from where its owner put it. Works in whatever coordinates the caller uses,
    /// as long as the position and the monitors share them.
    /// </summary>
    public static class WindowPlacement
    {
        /// <summary>
        /// Returns false, leaving the window where it is, when the position is not finite, the size is
        /// not positive and finite, or no monitor is valid. A monitor is valid when all four values are
        /// finite and both its width and height are positive. monitors may be null.
        /// </summary>
        public static bool TryRestore(
            float x, float y, float width, float height, IReadOnlyList<ScreenRect> monitors,
            out float restoredX, out float restoredY)
        {
            restoredX = x;
            restoredY = y;

            if (monitors == null || !IsFinite(x) || !IsFinite(y) || !IsPositiveFinite(width) || !IsPositiveFinite(height))
            {
                return false;
            }

            var halfWidth = width / 2.0;
            var halfHeight = height / 2.0;
            var centerX = x + halfWidth;
            var centerY = y + halfHeight;

            var hasNearest = false;
            var nearest = default(ScreenRect);
            var nearestDistance = 0.0;

            for (var i = 0; i < monitors.Count; i++)
            {
                var monitor = monitors[i];
                if (!IsValid(monitor))
                {
                    continue;
                }

                var dx = Outside(centerX, monitor.X, (double)monitor.X + monitor.Width);
                var dy = Outside(centerY, monitor.Y, (double)monitor.Y + monitor.Height);
                if (dx == 0.0 && dy == 0.0)
                {
                    return true;
                }

                // Squared distances compare the same as distances and stay exact for pixel coordinates,
                // so equal distances really tie and the lower index wins.
                var distance = dx * dx + dy * dy;
                if (!hasNearest || distance < nearestDistance)
                {
                    hasNearest = true;
                    nearest = monitor;
                    nearestDistance = distance;
                }
            }

            if (!hasNearest)
            {
                return false;
            }

            restoredX = MoveOnto(x, centerX, halfWidth, nearest.X, (double)nearest.X + nearest.Width);
            restoredY = MoveOnto(y, centerY, halfHeight, nearest.Y, (double)nearest.Y + nearest.Height);
            return true;
        }

        /// <summary>How far the center lies outside [min, max] on one axis; 0 when it is on it.</summary>
        private static double Outside(double center, double min, double max)
        {
            if (center < min)
            {
                return min - center;
            }

            return center > max ? center - max : 0.0;
        }

        /// <summary>
        /// The new position on one axis. An axis whose center already lies on the monitor keeps its value.
        /// Otherwise the position is derived from the clamped center (clamp - half) rather than by adding
        /// the shift to the position: for a position like 1e7 the float sum loses the shift's low bits and
        /// leaves the center off the monitor.
        /// </summary>
        private static float MoveOnto(float position, double center, double half, double min, double max)
        {
            if (center >= min && center <= max)
            {
                return position;
            }

            var target = center < min ? min : max;
            var moved = (float)(target - half);

            // Rounding to float may leave the center a hair past the edge; step one float inwards.
            if (moved + half < min)
            {
                moved = NextFloat(moved, true);
            }
            else if (moved + half > max)
            {
                moved = NextFloat(moved, false);
            }

            return moved;
        }

        private static float NextFloat(float value, bool up)
        {
            if (value == 0f)
            {
                return up ? float.Epsilon : -float.Epsilon;
            }

            var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
            // For a positive float the next one up has the next larger bit pattern; for a negative one, smaller.
            bits += (value > 0f) == up ? 1 : -1;
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        private static bool IsValid(ScreenRect monitor)
        {
            return IsFinite(monitor.X) && IsFinite(monitor.Y) && IsPositiveFinite(monitor.Width) && IsPositiveFinite(monitor.Height);
        }

        private static bool IsPositiveFinite(float value)
        {
            // NaN fails the comparison; -0 is not greater than 0.
            return value > 0f && !float.IsPositiveInfinity(value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    /// <summary>What the window restore asks the caller to do this frame.</summary>
    public enum RestoreStep
    {
        /// <summary>Nothing: the restore has already finished or given up.</summary>
        None,

        /// <summary>Write the target position.</summary>
        SetPosition,

        /// <summary>Write the target size.</summary>
        SetSize,

        /// <summary>The window has the target size (and position); the restore is over.</summary>
        Done,

        /// <summary>MaxRounds rounds did not make the window match; the restore is over.</summary>
        GiveUp,
    }

    /// <summary>
    /// Orders the writes that bring the window back at startup. The caller calls Next once a frame and
    /// carries out only the step it returns. A round writes the position and then the size, or only the
    /// size when there is no position to restore. The position goes first so that the window is already on
    /// the target monitor, at its scale, when the size is written: a window that moves onto a monitor with
    /// another scale has its size rewritten. Written values are not trusted to read back as written, so
    /// the call after the size write compares what was read then with the targets and either finishes or
    /// runs another round, giving up after MaxRounds. The observations passed on the first call and right
    /// after a position write are ignored, and so is the position when there is none to restore.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class RestoreSequence
    {
        public const int MaxRounds = 3;

        private readonly bool _hasPosition;

        // The step returned last; None until the first call.
        private RestoreStep _last = RestoreStep.None;

        public RestoreSequence(bool hasPosition)
        {
            _hasPosition = hasPosition;
        }

        /// <summary>How many times the size has been written so far.</summary>
        public int Rounds { get; private set; }

        /// <summary>sizeMatches and positionMatches tell whether the window read this frame matches the targets.</summary>
        public RestoreStep Next(bool sizeMatches, bool positionMatches)
        {
            switch (_last)
            {
                case RestoreStep.None:
                    return Return(StartRound());

                case RestoreStep.SetPosition:
                    return Return(RestoreStep.SetSize);

                case RestoreStep.SetSize:
                    if (sizeMatches && (!_hasPosition || positionMatches))
                    {
                        return Return(RestoreStep.Done);
                    }

                    return Return(Rounds < MaxRounds ? StartRound() : RestoreStep.GiveUp);

                default:
                    return RestoreStep.None;
            }
        }

        private RestoreStep StartRound()
        {
            return _hasPosition ? RestoreStep.SetPosition : RestoreStep.SetSize;
        }

        private RestoreStep Return(RestoreStep step)
        {
            if (step == RestoreStep.SetSize)
            {
                Rounds++;
            }

            _last = step;
            return step;
        }
    }

    /// <summary>
    /// Decides when to save the window's position. Begin marks the restored position as saved; before it,
    /// nothing is ever saved. Tick saves a position that differs from the saved one once it has been seen
    /// unchanged for SettleSeconds, timed from when it was first seen, and only while the window has the
    /// size of the saved size state (sizeMatches); a position seen at another size is not recorded. At quit
    /// the same check runs without waiting. A position that is saved becomes the saved one. Positions that
    /// are not finite are never saved. Positions compare with float ==.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class PlacementSaver
    {
        public const float SettleSeconds = 1f;

        private bool _begun;
        private float _savedX;
        private float _savedY;

        private bool _hasPending;
        private float _pendingX;
        private float _pendingY;
        private float _pendingSince;

        public void Begin(float x, float y)
        {
            _begun = true;
            _savedX = x;
            _savedY = y;
            _hasPending = false;
        }

        /// <summary>now is a clock in seconds that never goes back. Returns true when the position should be saved now.</summary>
        public bool Tick(float now, float x, float y, bool sizeMatches)
        {
            if (!_begun)
            {
                return false;
            }

            if (IsSaved(x, y))
            {
                _hasPending = false;
                return false;
            }

            if (!_hasPending || x != _pendingX || y != _pendingY)
            {
                _hasPending = true;
                _pendingX = x;
                _pendingY = y;
                _pendingSince = now;
                return false;
            }

            if (!sizeMatches || now - _pendingSince < SettleSeconds || !IsFinite(x) || !IsFinite(y))
            {
                return false;
            }

            MarkSaved(x, y);
            return true;
        }

        /// <summary>Returns true when the position should be saved before the application quits.</summary>
        public bool ShouldSaveOnQuit(float x, float y, bool sizeMatches)
        {
            if (!_begun || !sizeMatches || IsSaved(x, y) || !IsFinite(x) || !IsFinite(y))
            {
                return false;
            }

            MarkSaved(x, y);
            return true;
        }

        private bool IsSaved(float x, float y)
        {
            return x == _savedX && y == _savedY;
        }

        private void MarkSaved(float x, float y)
        {
            _savedX = x;
            _savedY = y;
            _hasPending = false;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }

    /// <summary>
    /// Decides when to write the size state's size back to a window whose size the scale change of a move
    /// onto another monitor rewrote. Observe is called once a frame with the scale of the monitor the window
    /// is on. A scale that differs from the one of the previous call (compared with float !=) is remembered
    /// as a change, From to To, replacing an earlier one, for PendingSeconds: the size may change some frames
    /// after the scale does. While a change is remembered, a size that does not match the size state (more
    /// than 1px off on either side) but is within Tolerance of the size state times To/From on both sides
    /// is to be rewritten; other sizes, such as a window stretched over a whole monitor, are left alone. At
    /// most MaxRewrites rewrites happen within RewriteWindowSeconds, so a window going back and forth over a
    /// monitor edge stops being written to. A call with a value that is not positive and finite returns
    /// false and changes nothing; the first valid call only takes the scale.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class ScaleChangeResize
    {
        public const float PendingSeconds = 2f;
        public const int MaxRewrites = 4;
        public const float RewriteWindowSeconds = 1f;

        // In px. The size Unity writes is rounded to whole pixels, and the size state times the ratio is not.
        public const float Tolerance = 2f;

        // The same tolerance as the size matching of WindowPlacementKeeper.
        private const float StateTolerance = 1f;

        // When the latest rewrites happened, oldest first; never more than MaxRewrites.
        private readonly Queue<float> _rewrites = new Queue<float>(MaxRewrites);

        private bool _hasScale;
        private float _scale;

        private bool _hasChange;
        private float _changedAt;

        /// <summary>The scale before the last change seen; 0 until one is seen.</summary>
        public float From { get; private set; }

        /// <summary>The scale after the last change seen; 0 until one is seen.</summary>
        public float To { get; private set; }

        /// <summary>The last call returned false only because MaxRewrites rewrites happened within RewriteWindowSeconds.</summary>
        public bool Capped { get; private set; }

        /// <summary>now is a clock in seconds that never goes back. Returns true when the size state's size should be written now.</summary>
        public bool Observe(float now, float scale, float width, float height, float stateWidth, float stateHeight)
        {
            Capped = false;
            if (!IsPositiveFinite(scale) || !IsPositiveFinite(width) || !IsPositiveFinite(height)
                || !IsPositiveFinite(stateWidth) || !IsPositiveFinite(stateHeight))
            {
                return false;
            }

            if (!_hasScale)
            {
                _hasScale = true;
                _scale = scale;
                return false;
            }

            if (scale != _scale)
            {
                From = _scale;
                To = scale;
                _scale = scale;
                _hasChange = true;
                _changedAt = now;
            }

            if (_hasChange && now - _changedAt > PendingSeconds)
            {
                _hasChange = false;
            }

            if (!_hasChange)
            {
                return false;
            }

            if (Math.Abs(width - stateWidth) <= StateTolerance && Math.Abs(height - stateHeight) <= StateTolerance)
            {
                return false;
            }

            // In double: the size state times the ratio, rounded to float, could fall a hair outside Tolerance.
            var scaledWidth = (double)stateWidth * To / From;
            var scaledHeight = (double)stateHeight * To / From;
            if (Math.Abs(width - scaledWidth) > Tolerance || Math.Abs(height - scaledHeight) > Tolerance)
            {
                return false;
            }

            while (_rewrites.Count > 0 && now - _rewrites.Peek() >= RewriteWindowSeconds)
            {
                _rewrites.Dequeue();
            }

            if (_rewrites.Count >= MaxRewrites)
            {
                Capped = true;
                return false;
            }

            _rewrites.Enqueue(now);
            return true;
        }

        private static bool IsPositiveFinite(float value)
        {
            // NaN fails the comparison; -0 is not greater than 0.
            return value > 0f && !float.IsPositiveInfinity(value);
        }
    }
}
