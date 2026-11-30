using System;

namespace VRMate
{
    /// <summary>
    /// The factor on a clip's weight for the lower body (legs, feet and the body's position and rotation):
    /// 1 while the whole body may be posed, 0 otherwise, moving at the speeds IdleSequence uses for leaving
    /// and returning to idle, so that sitting down takes the legs at once and standing up gives them back
    /// smoothly. Starts at 0. Not thread-safe; call from one thread.
    /// </summary>
    public sealed class LowerBodyFade
    {
        public float Weight { get; private set; }

        /// <summary>Moves by delta seconds (negative or non-finite counts as 0; at most IdleSequence.MaxDeltaSeconds).</summary>
        public void Advance(float delta, BodyReach reach)
        {
            if (!(delta > 0f) || float.IsInfinity(delta))
            {
                return;
            }

            delta = Math.Min(delta, IdleSequence.MaxDeltaSeconds);
            Weight = reach == BodyReach.Full
                ? Math.Min(1f, Weight + delta / IdleSequence.EnterIdleSeconds)
                : Math.Max(0f, Weight - delta / IdleSequence.LeaveIdleSeconds);
        }
    }
}
