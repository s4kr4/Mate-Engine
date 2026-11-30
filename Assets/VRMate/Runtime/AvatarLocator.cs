using System;
using System.Linq;
using UniVRM10;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate
{
    /// <summary>
    /// Finds the avatar's Animator the same way for every VRMate component, so that they always act
    /// on the same model.
    /// </summary>
    public static class AvatarLocator
    {
        /// <summary>Searching the scene every frame is expensive; the avatar only changes on a model switch.</summary>
        public const float SearchInterval = 0.5f;

        // Same search order as ChatBot.FindAvatarSmart.
        public static Animator FindAnimator()
        {
            Animator found = null;
            var loader = Object.FindFirstObjectByType<VRMLoader>();
            if (loader != null)
            {
                var current = loader.GetCurrentModel();
                if (current != null)
                {
                    found = current.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a && a.gameObject.activeInHierarchy);
                }
            }

            if (found == null)
            {
                var modelParent = GameObject.Find("Model");
                if (modelParent != null)
                {
                    found = modelParent.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a && a.gameObject.activeInHierarchy);
                }
            }

            if (found == null)
            {
                var all = Object.FindObjectsByType<Animator>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                found = all.FirstOrDefault(a => a && a.isActiveAndEnabled);
            }

            return found;
        }
    }

    /// <summary>What the VRMate components that pose the body need to know about the avatar.</summary>
    public static class AvatarState
    {
        private const string IdleState = "Idle";
        private const string SitState = "WindowSit";

        /// <summary>A humanoid VRM 1.0 model; VRM 0.x is out of scope and keeps upstream's body.</summary>
        public static bool IsVrm10Humanoid(Animator found)
        {
            return found != null && found.avatar != null && found.avatar.isHuman && found.GetComponentInChildren<Vrm10Instance>() != null;
        }

        /// <summary>
        /// Base layer in Idle, and heading to Idle when in a transition. False with error set when the
        /// animator state cannot be read.
        /// </summary>
        public static bool IsIdle(Animator animator, out string error)
        {
            error = null;
            if (animator == null || !animator.isActiveAndEnabled)
            {
                return false;
            }

            try
            {
                if (animator.runtimeAnimatorController == null || animator.layerCount == 0)
                {
                    return false;
                }

                // Idle only: dragging, sitting, dancing and sleeping keep the body to upstream.
                if (!animator.GetCurrentAnimatorStateInfo(0).IsName(IdleState))
                {
                    return false;
                }

                return !animator.IsInTransition(0) || animator.GetNextAnimatorStateInfo(0).IsName(IdleState);
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        /// <summary>
        /// How much of the body the own clips may pose now, from the Base layer's state and transition
        /// (BodyReachRule). Upstream puts the Base layer in WindowSit for both window and taskbar sitting,
        /// and also for lying poses, so the upper body shows only while upright says the hips stand up.
        /// The tilt is measured only while the answer could be Upper; any other state forgets the
        /// judgement, so each time the avatar sits down the new pose's own tilt decides.
        /// None with error set when the animator state cannot be read.
        /// </summary>
        public static BodyReach Reach(Animator animator, UprightWatch upright, out string error)
        {
            error = null;
            if (animator == null || !animator.isActiveAndEnabled)
            {
                Forget(upright);
                return BodyReach.None;
            }

            try
            {
                if (animator.runtimeAnimatorController == null || animator.layerCount == 0)
                {
                    Forget(upright);
                    return BodyReach.None;
                }

                var current = animator.GetCurrentAnimatorStateInfo(0);
                var inTransition = animator.IsInTransition(0);
                var nextIdle = false;
                var nextSit = false;
                if (inTransition)
                {
                    var next = animator.GetNextAnimatorStateInfo(0);
                    nextIdle = next.IsName(IdleState);
                    nextSit = next.IsName(SitState);
                }

                var currentIdle = current.IsName(IdleState);
                var currentSit = current.IsName(SitState);
                var reach = BodyReachRule.Decide(currentIdle, currentSit, inTransition, nextIdle, nextSit);
                if (reach != BodyReach.Upper)
                {
                    Forget(upright);
                    return reach;
                }

                // Without a watch the hips cannot be measured: the side that shows nothing.
                var isUpright = upright != null && upright.Measure();
                return BodyReachRule.Decide(currentIdle, currentSit, inTransition, nextIdle, nextSit, isUpright);
            }
            catch (Exception e)
            {
                error = e.Message;
                Forget(upright);
                return BodyReach.None;
            }
        }

        private static void Forget(UprightWatch upright)
        {
            if (upright != null)
            {
                upright.Forget();
            }
        }
    }

    /// <summary>
    /// Measures one avatar's hip tilt each frame and passes it through an UprightGate. The two bones are
    /// looked up once, when the avatar is set, rather than on every frame.
    /// </summary>
    public sealed class UprightWatch
    {
        // Below this squared distance (1e-5 m) the two bones give no direction: Vector3.Angle would
        // answer 0, which is upright, so such a pose counts as unmeasurable instead.
        private const float MinSquaredDistance = 1e-10f;

        private readonly Transform hips;
        private readonly Transform spine;
        private UprightGate gate = new UprightGate();
        private bool measured;

        public UprightWatch(Animator animator)
        {
            if (animator != null && animator.avatar != null && animator.avatar.isHuman)
            {
                hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            }
        }

        /// <summary>Measures the pose the bones hold now and returns the gate's new judgement.</summary>
        public bool Measure()
        {
            measured = true;
            return gate.Update(Tilt());
        }

        /// <summary>Starts over: the next Measure is a first measurement again.</summary>
        public void Forget()
        {
            // Only when used: this runs every frame the avatar is not sitting.
            if (measured)
            {
                gate = new UprightGate();
                measured = false;
            }
        }

        /// <summary>Degrees between the hips-to-spine direction and straight up; NaN when it cannot be measured.</summary>
        private float Tilt()
        {
            // Unity's == also catches bones destroyed since the lookup.
            if (hips == null || spine == null)
            {
                return float.NaN;
            }

            var direction = spine.position - hips.position;
            var squared = direction.sqrMagnitude;
            // Negated so that NaN positions also count as unmeasurable.
            if (!(squared >= MinSquaredDistance) || float.IsInfinity(squared))
            {
                return float.NaN;
            }

            return Vector3.Angle(direction, Vector3.up);
        }
    }

    /// <summary>
    /// Keeps track of the avatar's Animator for one component: searches again at most every
    /// SearchInterval while the current one is missing or inactive.
    /// </summary>
    public sealed class AvatarWatch
    {
        private float nextSearchTime;

        public Animator Animator { get; private set; }

        /// <summary>True when Animator changed since the last call (to another avatar or to none).</summary>
        public bool Refresh()
        {
            if (Animator != null && Animator.gameObject.activeInHierarchy)
            {
                return false;
            }

            if (Time.unscaledTime < nextSearchTime)
            {
                // A destroyed avatar compares equal to null; report the loss once, without searching.
                if (!ReferenceEquals(Animator, null) && Animator == null)
                {
                    Animator = null;
                    return true;
                }

                return false;
            }

            nextSearchTime = Time.unscaledTime + AvatarLocator.SearchInterval;
            var found = AvatarLocator.FindAnimator();
            // Reference comparison: a destroyed avatar equals null under Unity's ==, but it is still a change.
            if (ReferenceEquals(found, Animator))
            {
                return false;
            }

            Animator = found;
            return true;
        }
    }
}
