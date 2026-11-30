namespace VRMate
{
    /// <summary>
    /// Whether the hips stand up, from their tilt (the angle in degrees between the hips-to-spine
    /// direction and straight up). Upstream's WindowSit includes lying poses, on which an upright clip's
    /// upper body breaks the pose, so only an upright tilt lets the upper body show while sitting.
    /// The two thresholds leave a band in which the previous judgement holds, so that a sitting animation
    /// that sways the hips does not make the clips flicker on and off.
    /// </summary>
    public sealed class UprightGate
    {
        /// <summary>Upright turns to lying above this tilt.</summary>
        public const float FallDegrees = 45f;

        /// <summary>Lying turns to upright below this tilt.</summary>
        public const float RiseDegrees = 35f;

        // The first measurement has no previous judgement; the middle of the band splits it.
        private const float FirstDegrees = (FallDegrees + RiseDegrees) / 2f;

        private bool measured;

        /// <summary>False before the first Update: nothing shows until the hips have been measured.</summary>
        public bool IsUpright { get; private set; }

        /// <summary>
        /// Takes this frame's tilt and returns the new IsUpright. NaN and infinities cannot be measured and
        /// count as lying, the side that shows nothing. A negative finite tilt is below the rise threshold.
        /// </summary>
        public bool Update(float tiltDegrees)
        {
            var wasMeasured = measured;
            measured = true;

            // Negated so that NaN, which fails every comparison, lands on lying.
            if (float.IsInfinity(tiltDegrees) || !(tiltDegrees <= FallDegrees))
            {
                IsUpright = false;
            }
            else if (!wasMeasured)
            {
                IsUpright = tiltDegrees < FirstDegrees;
            }
            else if (tiltDegrees < RiseDegrees)
            {
                IsUpright = true;
            }

            // Otherwise the tilt is inside the band and the previous judgement holds.
            return IsUpright;
        }
    }
}
