using System;

namespace VRMate
{
    /// <summary>
    /// The eyes' yaw and pitch (degrees) handed to the VRM look-at, eased frame by frame. While tracking, the
    /// goal is the target clipped to the limits; otherwise it is straight ahead (0, 0). Each step moves by the
    /// remaining gap times Clamp01(deltaTime * smoothness), and lands exactly on the goal once both gaps are
    /// within SnapDegrees, so that the angles stop changing instead of creeping forever.
    /// Not thread-safe; call from one thread.
    /// </summary>
    public sealed class EyeGaze
    {
        public const float SnapDegrees = 0.01f;

        /// <summary>0 at first.</summary>
        public float Yaw { get; private set; }

        /// <summary>0 at first.</summary>
        public float Pitch { get; private set; }

        /// <summary>
        /// Moves one frame. Without active the targets and limits are not used. A negative or NaN limit counts
        /// as 0, +infinity does not clip; a NaN or infinite target counts as 0. A deltaTime * smoothness that is
        /// not positive (NaN included) does not move. Returns whether Yaw or Pitch changed.
        /// </summary>
        public bool Step(bool active, float targetYaw, float targetPitch, float yawLimit, float pitchLimit, float smoothness, float deltaTime)
        {
            var factor = deltaTime * smoothness;
            if (!(factor > 0f))
            {
                return false;
            }

            var goalYaw = active ? Goal(targetYaw, yawLimit) : 0f;
            var goalPitch = active ? Goal(targetPitch, pitchLimit) : 0f;
            float yaw, pitch;
            if (factor >= 1f)
            {
                yaw = goalYaw;
                pitch = goalPitch;
            }
            else
            {
                yaw = Ease(Yaw, goalYaw, factor);
                pitch = Ease(Pitch, goalPitch, factor);
            }

            // Both axes at once: snapping one alone would stop it while the other still moves.
            if (Math.Abs((double)goalYaw - yaw) <= SnapDegrees && Math.Abs((double)goalPitch - pitch) <= SnapDegrees)
            {
                yaw = goalYaw;
                pitch = goalPitch;
            }

            var changed = yaw != Yaw || pitch != Pitch;
            Yaw = yaw;
            Pitch = pitch;
            return changed;
        }

        private static float Goal(float target, float limit)
        {
            if (float.IsNaN(target) || float.IsInfinity(target))
            {
                return 0f;
            }

            // Written so that NaN fails to 0; Max(-l, Min(l, x)) would give NaN, and a negative limit would flip the range.
            var l = limit > 0f ? limit : 0f;
            if (target > l)
            {
                return l;
            }

            return target < -l ? -l : target;
        }

        private static float Ease(float current, float goal, float factor)
        {
            // In double: the gap between the two ends of the float range does not fit in a float.
            return (float)(current + ((double)goal - current) * factor);
        }
    }
}
