using System;
using System.Runtime.InteropServices;

namespace VRMate
{
    /// <summary>The seat offset of upstream's window sitting (px below the window's top edge), read and written through this.</summary>
    public interface ISeatTarget
    {
        float SeatOffsetPx { get; set; }
    }

    /// <summary>Where the underside of the buttocks is, measured from the hips bone.</summary>
    public static class SeatPoint
    {
        /// <summary>
        /// The distance from the hips bone down to the underside of the buttocks, as a share of the upper
        /// leg bone's length, so that it follows the body's proportions and the avatar's size. Chosen by eye.
        /// </summary>
        public const float ButtRatio = 0.25f;

        /// <summary>The height of the seat point, in the same space as hipsY and upperLegLength.</summary>
        public static float Height(float hipsY, float upperLegLength)
        {
            return hipsY - upperLegLength * ButtRatio;
        }
    }

    /// <summary>
    /// Sets upstream's seat offset while the avatar sits so that the seat point comes to the window's top
    /// edge, whichever height upstream anchored the seat at and whichever sitting pose was picked. Upstream
    /// brings its own seat point to the top edge plus the offset; the gap (the seat point minus upstream's
    /// seat point, desktop px; positive is lower) is a distance within the body, the same wherever the
    /// window is, so the offset that puts the seat point on the edge is upstream's value minus the gap.
    /// It is computed from the gap alone, not by feeding back the distance to the edge: upstream glides the
    /// window there late and smoothly, and corrections fed back meanwhile pile up and make the avatar bob.
    /// The offset is written only when it is more than Deadband away from that value, so that the hips
    /// swaying under a pixel do not keep moving the window, and it is kept within MaxOffsetPx of upstream's
    /// value, so that a broken measurement cannot throw the window far off the screen. A gap that is not
    /// measured or not finite leaves the offset as it is. Nothing carries over from earlier calls but the
    /// target and its value.
    /// Upstream's value is the one the target held when it was received (told apart by reference, not
    /// Equals); it is written back unchanged, bit for bit, when sitting ends, when another target or null
    /// arrives, and on Release. A released target is never written again until it is received anew, which
    /// reads its value again. Nobody else is expected to write the offset meanwhile.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class SeatOffset
    {
        public const float Deadband = 1f;
        public const float MaxOffsetPx = 2000f;

        private ISeatTarget _target;
        private float _original;

        // Whether the target holds a value other than upstream's, so that it is written back only then.
        private bool _moved;

        /// <summary>target may be null: the previous target gets its value back and nothing is written.</summary>
        public void Apply(ISeatTarget target, bool sitting, bool hasGap, float gapPx)
        {
            if (!ReferenceEquals(target, _target))
            {
                Release();
                if (ReferenceEquals(target, null))
                {
                    return;
                }

                // Read before the first write: on a call that already sits, this is still upstream's value.
                _original = target.SeatOffsetPx;
                _target = target;
                _moved = false;
            }

            if (ReferenceEquals(_target, null))
            {
                return;
            }

            if (!sitting)
            {
                if (_moved)
                {
                    _moved = false;
                    _target.SeatOffsetPx = _original;
                }

                return;
            }

            if (!hasGap || float.IsNaN(gapPx) || float.IsInfinity(gapPx))
            {
                return;
            }

            var desired = WithinLimit((double)_original - gapPx);

            // Written as "not within" so that a current value of NaN is replaced rather than kept forever.
            if (Math.Abs((double)desired - _target.SeatOffsetPx) <= Deadband)
            {
                return;
            }

            _moved = true;
            _target.SeatOffsetPx = desired;
        }

        /// <summary>Writes upstream's value back to the current target and lets it go. Does nothing without one.</summary>
        public void Release()
        {
            var target = _target;
            if (ReferenceEquals(target, null))
            {
                return;
            }

            // Let go first: a throwing setter must not leave a target that later calls keep writing to.
            _target = null;
            _moved = false;
            target.SeatOffsetPx = _original;
        }

        // The limits are taken exactly, in double: in float, upstream's value plus MaxOffsetPx may round to a
        // value beyond the limit (37.3f + 2000f does). A float that rounds out is moved one step back inside.
        private float WithinLimit(double value)
        {
            var low = (double)_original - MaxOffsetPx;
            var high = (double)_original + MaxOffsetPx;
            var result = (float)Math.Max(low, Math.Min(high, value));
            if (result > high)
            {
                result = Adjacent(result, -1);
            }
            else if (result < low)
            {
                result = Adjacent(result, 1);
            }

            return result;
        }

        // The adjacent float in the given direction (+1 up, -1 down). Only called on a limit rounded out by
        // one step, which is finite and not 0, so the bits step by one according to the value's sign.
        private static float Adjacent(float value, int direction)
        {
            var bits = new FloatBits { Float = value };
            bits.Int += (value > 0f) == (direction > 0) ? 1 : -1;
            return bits.Float;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct FloatBits
        {
            [FieldOffset(0)]
            public float Float;

            [FieldOffset(0)]
            public int Int;
        }
    }
}
