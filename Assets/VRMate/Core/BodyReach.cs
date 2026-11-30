namespace VRMate
{
    /// <summary>How much of the body the own clips may pose, from the avatar's Base layer state.</summary>
    public enum BodyReach
    {
        /// <summary>Upstream keeps the whole body (dragging, dancing, sleeping, lying on a window and so on).</summary>
        None,

        /// <summary>Sitting with the hips upright: the clips pose the upper body only; the legs and hips keep upstream's sitting pose.</summary>
        Upper,

        /// <summary>Idle: the clips pose the whole body.</summary>
        Full,
    }

    /// <summary>Decides BodyReach from what the Base layer reports; takes plain flags so that it needs no Unity type.</summary>
    public static class BodyReachRule
    {
        /// <summary>
        /// Idle is Full and WindowSit is Upper. In a transition both ends must be one of the two, and the
        /// destination decides, so the upper body keeps showing while the avatar sits down or stands up.
        /// The destination flags are ignored outside a transition.
        /// </summary>
        public static BodyReach Decide(bool currentIdle, bool currentSit, bool inTransition, bool nextIdle, bool nextSit)
        {
            if (!currentIdle && !currentSit)
            {
                return BodyReach.None;
            }

            if (!inTransition)
            {
                return currentIdle ? BodyReach.Full : BodyReach.Upper;
            }

            if (nextIdle)
            {
                return BodyReach.Full;
            }

            return nextSit ? BodyReach.Upper : BodyReach.None;
        }

        /// <summary>
        /// As the five-flag Decide, which means upright, but a sitting avatar whose hips do not stand up
        /// (UprightGate) gets None: upstream's WindowSit includes lying poses, and an upright clip's upper
        /// body on top of them points the face down and drops the arms. Full and None ignore the tilt.
        /// </summary>
        public static BodyReach Decide(bool currentIdle, bool currentSit, bool inTransition, bool nextIdle, bool nextSit, bool upright)
        {
            var reach = Decide(currentIdle, currentSit, inTransition, nextIdle, nextSit);
            return reach == BodyReach.Upper && !upright ? BodyReach.None : reach;
        }
    }
}
