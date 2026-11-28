using UnityEngine;
#if UNITY_STANDALONE_WIN
using System;
#endif

namespace VRMate
{
    /// <summary>
    /// Brings a seated VRM 1.0 avatar to the same depth on the window's top edge every time. Upstream fixes
    /// the seat at the root height that met the edge when the avatar snapped, anywhere within the band the
    /// snap fires in, and picks the sitting pose afterwards; the poses put the hips at quite different
    /// heights, so the avatar sank into the window by a different amount each time. While the avatar sits,
    /// this asks upstream how far the seat point (SeatPoint: below the hips by a share of the upper leg)
    /// lies below upstream's own seat point on the desktop, and SeatOffset sets upstream's seatOffsetPx from
    /// that gap so that the seat point lands on the edge; it is upstream's value again once the avatar
    /// stops sitting. Both points are converted by upstream in the same frame, so the gap does not depend on
    /// where the window is. VRM 0.x and upstream's default avatars are left alone.
    /// Not in the editor: the Game view is not the whole window, so the desktop position would be wrong.
    /// </summary>
    // After AvatarWindowHandler (order 0), in LateUpdate: measured on this frame's animated bones. Upstream
    // reads the offset written here in the next Update.
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public class WindowSitSeat : MonoBehaviour
    {
        // Upstream sets it when the avatar snaps onto a window and clears it when it unsnaps.
        private static readonly int WindowSitParam = Animator.StringToHash("isWindowSit");

        private static WindowSitSeat instance;

        private readonly SeatOffset offset = new SeatOffset();
        private readonly AvatarWatch avatar = new AvatarWatch();
        private Animator avatarAnimator;
        private HandlerTarget target;

        private Transform hips;
        private Transform leftUpperLeg;
        private Transform rightUpperLeg;
        private Transform leftLowerLeg;
        private Transform rightLowerLeg;

        // The controller whose parameters were last looked at: reading animator.parameters allocates,
        // so it is read again only when the controller changes (upstream swaps it, e.g. for dances).
        private RuntimeAnimatorController checkedController;
        private bool hasSitParam;
#if UNITY_STANDALONE_WIN
        private readonly WarnOnce warnings = new WarnOnce();
#endif

        private void Awake()
        {
            // A second copy would take the offset moved by the first as upstream's value and keep it.
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }

            instance = this;
        }

        private void LateUpdate()
        {
            if (avatar.Refresh())
            {
                SetAvatar(avatar.Animator);
            }

            var current = target != null && target.Handler != null ? target : null;
            if (current == null || !CanMeasureHere())
            {
                offset.Apply(null, false, false, 0f);
                return;
            }

            var sitting = IsSitting();
            var gap = 0f;
            var hasGap = sitting && TryMeasure(current.Handler, out gap);
            offset.Apply(current, sitting, hasGap, gap);
        }

        private void OnDisable()
        {
            offset.Release();
        }

        private void OnDestroy()
        {
            offset.Release();
            if (instance == this)
            {
                instance = null;
            }
        }

        private void SetAvatar(Animator found)
        {
            avatarAnimator = null;
            checkedController = null;
            hasSitParam = false;
            hips = null;
            leftUpperLeg = null;
            rightUpperLeg = null;
            leftLowerLeg = null;
            rightLowerLeg = null;

            // VRM 0.x and upstream's default avatars keep upstream's seat: their sitting may already match
            // what upstream was tuned for, and the seat point assumes a VRM 1.0 humanoid's hips.
            var handler = AvatarState.IsVrm10Humanoid(found) ? found.GetComponent<AvatarWindowHandler>() : null;
            if (handler == null)
            {
                target = null;
                return;
            }

            avatarAnimator = found;
            hips = found.GetBoneTransform(HumanBodyBones.Hips);
            leftUpperLeg = found.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rightUpperLeg = found.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            leftLowerLeg = found.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            rightLowerLeg = found.GetBoneTransform(HumanBodyBones.RightLowerLeg);

            // SeatOffset tells targets apart by reference: the same handler keeps the same wrapper, so its
            // first-seen value is not read again (it may have been moved while the avatar sits).
            if (target == null || !ReferenceEquals(target.Handler, handler))
            {
                target = new HandlerTarget(handler);
            }
        }

        private bool IsSitting()
        {
            var animator = avatarAnimator;
            if (animator == null || !animator.isActiveAndEnabled)
            {
                return false;
            }

            var controller = animator.runtimeAnimatorController;
            if (controller == null)
            {
                return false;
            }

            if (!ReferenceEquals(controller, checkedController))
            {
                checkedController = controller;
                hasSitParam = HasBool(animator, WindowSitParam);
            }

            // GetBool on a missing parameter logs a warning every frame.
            return hasSitParam && animator.GetBool(WindowSitParam);
        }

        // The seat point minus upstream's seat point, in desktop px (positive is lower); false when the bones
        // or upstream's points cannot be read this frame.
        private bool TryMeasure(AvatarWindowHandler handler, out float gapPx)
        {
            gapPx = 0f;
            if (hips == null || leftUpperLeg == null || rightUpperLeg == null || leftLowerLeg == null || rightLowerLeg == null)
            {
                return false;
            }

            var upperLegLength = (Vector3.Distance(leftUpperLeg.position, leftLowerLeg.position)
                + Vector3.Distance(rightUpperLeg.position, rightLowerLeg.position)) * 0.5f;
            var hipsPosition = hips.position;
            var seat = new Vector3(hipsPosition.x, SeatPoint.Height(hipsPosition.y, upperLegLength), hipsPosition.z);
            return TryReadGap(handler, seat, out gapPx);
        }

        private static bool HasBool(Animator animator, int hash)
        {
            foreach (var parameter in animator.parameters)
            {
                if (parameter.nameHash == hash && parameter.type == AnimatorControllerParameterType.Bool)
                {
                    return true;
                }
            }

            return false;
        }

#if UNITY_STANDALONE_WIN
        private static bool CanMeasureHere()
        {
            return !Application.isEditor;
        }

        private bool TryReadGap(AvatarWindowHandler handler, Vector3 seat, out float gapPx)
        {
            gapPx = 0f;
            try
            {
                return handler.TryGetSeatGapPx(seat, out gapPx);
            }
            catch (Exception e)
            {
                // Upstream reads the windows through WinAPI here. Caught so that a failing read does not log
                // every frame; the seat is left as it is meanwhile.
                if (warnings.ShouldWarn("seat gap read"))
                {
                    Debug.LogWarning("[VRMate] cannot read where the avatar sits; the window sitting height is not adjusted: " + e.GetType().Name + ": " + e.Message);
                }

                gapPx = 0f;
                return false;
            }
        }
#else
        // Outside Windows there are no desktop windows to sit on.
        private static bool CanMeasureHere()
        {
            return false;
        }

        private bool TryReadGap(AvatarWindowHandler handler, Vector3 seat, out float gapPx)
        {
            gapPx = 0f;
            return false;
        }
#endif

        private sealed class HandlerTarget : ISeatTarget
        {
            public HandlerTarget(AvatarWindowHandler handler)
            {
                Handler = handler;
            }

            public AvatarWindowHandler Handler { get; }

            public float SeatOffsetPx
            {
                get { return Handler.seatOffsetPx; }

                set
                {
                    // A destroyed handler is no longer read by anyone; nothing to restore there.
                    if (Handler != null)
                    {
                        Handler.seatOffsetPx = value;
                    }
                }
            }
        }
    }
}
