using System.Collections.Generic;

namespace VRMate
{
    /// <summary>
    /// Seconds into a pointing clip for each arm angle (degrees on the screen, 0 straight down, 90 straight
    /// out to the arm's side, 180 straight up), read from the clip's own frames. Every time it returns lies
    /// within the first and last sampled time, so the pose shown is always one of the clip's measured poses.
    /// Immutable.
    /// </summary>
    public sealed class PointAngleTable
    {
        private readonly double[] _times;
        private readonly double[] _angles;

        private PointAngleTable(double[] times, double[] angles)
        {
            _times = times;
            _angles = angles;
        }

        public double MinAngle
        {
            get { return _angles[0]; }
        }

        public double MaxAngle
        {
            get { return _angles[_angles.Length - 1]; }
        }

        /// <summary>
        /// False (and a null table) unless both columns have the same length of at least 2, every value is
        /// finite, and both times and angles strictly increase. The columns are copied, so changing them later
        /// does not change the table.
        /// </summary>
        public static bool TryCreate(IReadOnlyList<double> times, IReadOnlyList<double> angles, out PointAngleTable table)
        {
            table = null;
            if (times == null || angles == null || times.Count != angles.Count || times.Count < 2)
            {
                return false;
            }

            var count = times.Count;
            var copiedTimes = new double[count];
            var copiedAngles = new double[count];
            for (var i = 0; i < count; i++)
            {
                var time = times[i];
                var angle = angles[i];
                if (!IsFinite(time) || !IsFinite(angle))
                {
                    return false;
                }

                // Written so that NaN fails too; an angle that repeats would give two times for one angle.
                if (i > 0 && !(time > copiedTimes[i - 1] && angle > copiedAngles[i - 1]))
                {
                    return false;
                }

                copiedTimes[i] = time;
                copiedAngles[i] = angle;
            }

            table = new PointAngleTable(copiedTimes, copiedAngles);
            return true;
        }

        /// <summary>
        /// Joins the two neighbouring points with a straight line. At or below MinAngle (NaN and -infinity
        /// included) the first time; at or above MaxAngle (+infinity included) the last time.
        /// </summary>
        public double TimeFor(double angle)
        {
            var last = _angles.Length - 1;
            if (!(angle > _angles[0]))
            {
                return _times[0];
            }

            if (angle >= _angles[last])
            {
                return _times[last];
            }

            // The last point whose angle is at or below the given one; angle lies within (angles[0], angles[last]).
            var low = 0;
            var high = last;
            while (high - low > 1)
            {
                var middle = low + (high - low) / 2;
                if (_angles[middle] <= angle)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            var fraction = (angle - _angles[low]) / (_angles[high] - _angles[low]);
            var result = _times[low] + (_times[high] - _times[low]) * fraction;

            // Rounding must not step past the neighbouring point: the result would leave the segment and
            // could go backwards as the angle grows. Written so that NaN (a gap too wide for a double) fails
            // to the lower point.
            if (!(result >= _times[low]))
            {
                return _times[low];
            }

            return result > _times[high] ? _times[high] : result;
        }

        /// <summary>
        /// The angle within [MinAngle, MaxAngle] for the same direction, angles 360° apart being one
        /// direction. A direction outside the range goes to the end nearer around the circle (MaxAngle when
        /// exactly midway); a range of a whole turn or more holds every direction. NaN and ±infinity give
        /// MinAngle. Angles from atan2 wrap at ±180°, so straight up must not fall to whichever end the sign
        /// happens to be nearer on a line.
        /// </summary>
        public double Nearest(double angle)
        {
            var min = MinAngle;
            var max = MaxAngle;
            if (!IsFinite(angle))
            {
                return min;
            }

            // NaN when angle - min overflows to infinity: there is no direction left to read.
            var offset = (angle - min) % 360.0;
            if (double.IsNaN(offset))
            {
                return min;
            }

            // % keeps the dividend's sign; the turn is added only to a strictly negative remainder, so -0 stays 0.
            if (offset < 0.0)
            {
                offset += 360.0;
            }

            // Infinity (a range too wide for a double) also compares as a whole turn or more.
            var span = max - min;
            if (offset <= span || !(span < 360.0))
            {
                return Clamp(min + offset, min, max);
            }

            var gap = 360.0 - span;
            return offset - span <= gap / 2.0 ? max : min;
        }

        // Rounding in min + offset (an offset of a tiny negative remainder plus 360, or large ends) may land
        // just past an end.
        private static double Clamp(double value, double min, double max)
        {
            return value < min ? min : value > max ? max : value;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
