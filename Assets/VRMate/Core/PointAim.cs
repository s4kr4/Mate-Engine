using System;

namespace VRMate
{
    public enum PointSide
    {
        Left,
        Right,
    }

    /// <summary>
    /// One frame's view of the target, in screen terms. Angles are PointAngleTable's (degrees from straight
    /// down toward that arm's side, any turn: 360° apart is one direction); distances are from that arm's shoulder to the target, in the same unit
    /// as armLength. Any value may be NaN or infinite when the screen geometry could not be worked out.
    /// </summary>
    public readonly struct PointInput
    {
        public PointInput(bool wanted, double sideOffset, double leftAngle, double leftDistance, double rightAngle, double rightDistance, double armLength)
        {
            Wanted = wanted;
            SideOffset = sideOffset;
            LeftAngle = leftAngle;
            LeftDistance = leftDistance;
            RightAngle = rightAngle;
            RightDistance = rightDistance;
            ArmLength = armLength;
        }

        /// <summary>The brain asks to point and the avatar can show it now.</summary>
        public bool Wanted { get; }

        /// <summary>Positive when the target is on the avatar's left of its centre line.</summary>
        public double SideOffset { get; }

        public double LeftAngle { get; }

        public double LeftDistance { get; }

        public double RightAngle { get; }

        public double RightDistance { get; }

        public double ArmLength { get; }
    }

    /// <summary>
    /// Which arm points, how strongly, and at which time of that arm's clip, frame by frame. The arm is
    /// chosen only while the weight is 0, so it never switches in the middle of a gesture. The weight rises
    /// over FadeInSeconds while pointing is possible and falls over FadeOutSeconds otherwise. The angle is
    /// the table's angle for the target's direction (outside the range, the end nearer around the circle;
    /// PointAngleTable.Nearest): set at once on the frame pointing starts, eased like EyeGaze
    /// while pointing, and kept while lowering. Time always comes from a table, so it stays within the
    /// clip's sampled range.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class PointAim
    {
        public const double FadeInSeconds = 0.25;
        public const double FadeOutSeconds = 0.3;

        // The same cap as the other per-frame parts: a hitch must not jump the arm.
        public const double MaxStepSeconds = 1.0 / 15.0;
        public const double AngleSmoothness = 10.0;

        /// <summary>A target closer to the shoulder than this share of the arm length is not pointed at.</summary>
        public const double NearFraction = 0.5;

        /// <summary>0 to 1; 0 at first.</summary>
        public double Weight { get; private set; }

        /// <summary>Right at first.</summary>
        public PointSide Side { get; private set; } = PointSide.Right;

        /// <summary>0 at first.</summary>
        public double Angle { get; private set; }

        /// <summary>Seconds into the chosen arm's clip; 0 at first.</summary>
        public double Time { get; private set; }

        public bool IsPointing
        {
            get { return Weight > 0.0; }
        }

        /// <summary>
        /// Moves one frame. deltaTime is clamped to 0..MaxStepSeconds (NaN and negative count as 0). A null
        /// table means that arm has no usable clip; it never points, and the other arm is not used instead.
        /// </summary>
        public void Step(PointInput input, PointAngleTable left, PointAngleTable right, double deltaTime)
        {
            var delta = deltaTime > 0.0 ? Math.Min(deltaTime, MaxStepSeconds) : 0.0;

            if (Weight <= 0.0)
            {
                // Written so that NaN chooses the right arm.
                Side = input.SideOffset > 0.0 ? PointSide.Left : PointSide.Right;
            }

            var isLeft = Side == PointSide.Left;
            var table = isLeft ? left : right;
            var angle = isLeft ? input.LeftAngle : input.RightAngle;
            var distance = isLeft ? input.LeftDistance : input.RightDistance;

            if (CanPoint(input, table, angle, distance))
            {
                var goal = table.Nearest(angle);
                if (Weight <= 0.0)
                {
                    // Starting from the arm at rest: easing from the last gesture's angle would sweep the arm.
                    Angle = goal;
                }
                else
                {
                    Angle += (goal - Angle) * Math.Min(1.0, delta * AngleSmoothness);
                }

                Weight = Math.Min(1.0, Weight + delta / FadeInSeconds);
            }
            else
            {
                Weight = Math.Max(0.0, Weight - delta / FadeOutSeconds);
            }

            if (table != null)
            {
                Time = table.TimeFor(Angle);
            }
        }

        /// <summary>Drops the weight to 0 at once, so the next Step chooses the arm again.</summary>
        public void Reset()
        {
            Weight = 0.0;
        }

        private static bool CanPoint(PointInput input, PointAngleTable table, double angle, double distance)
        {
            if (!input.Wanted || table == null)
            {
                return false;
            }

            if (!IsFinite(angle) || !IsFinite(distance) || !IsFinite(input.ArmLength) || !(input.ArmLength > 0.0))
            {
                return false;
            }

            return distance >= NearFraction * input.ArmLength;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
