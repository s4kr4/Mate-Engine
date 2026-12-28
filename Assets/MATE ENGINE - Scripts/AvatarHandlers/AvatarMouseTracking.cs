using System;
using System.Collections.Generic;
using UnityEngine;
using UniVRM10;

[Serializable]
public class TrackingPermission
{
    public string stateOrParameterName;
    public bool isParameter;
    public bool allowHead = true, allowSpine = true, allowEye = true;
}

[RequireComponent(typeof(Animator))]
public class AvatarMouseTracking : MonoBehaviour
{
    [Header("Mouse Tracking Settings")]
    public bool enableMouseTracking = true;
    public List<TrackingPermission> trackingPermissions = new();

    [Range(0f, 90f)] public float headYawLimit = 45f, headPitchLimit = 30f;
    [Range(1f, 20f)] public float headSmoothness = 10f;
    [Range(-90f, 90f)] public float spineMinRotation = -15f, spineMaxRotation = 15f;
    [Range(1f, 50f)] public float spineSmoothness = 25f;
    [Range(1f, 10f)] public float spineFadeSpeed = 5f;
    [Range(0f, 90f)] public float eyeYawLimit = 12f, eyePitchLimit = 12f;
    [Range(1f, 20f)] public float eyeSmoothness = 10f;
    [Range(0f, 1f)] public float headBlend = 1f, spineBlend = 1f, eyeBlend = 1f;

    // Lets another component (VRMate's LookTarget) choose what the head, spine and eyes follow, as a screen
    // point like Input.mousePosition; null follows the cursor. Doing it from outside would mean copying the whole
    // tracking, so the smoothing, limits and permissions here stay the only ones. While a point is set the
    // tracking runs even with enableMouseTracking off.
    public static Vector3? TargetScreenPoint;

    public static Vector3 TrackedScreenPoint() => TargetScreenPoint ?? Input.mousePosition;

    // Lets another component (VRMate's LookTarget, while thinking) turn only the eyes to fixed angles seen from the head:
    // x is yaw (positive to the avatar's right), y is pitch (positive up), in degrees. A VRM 1.0 look-at takes them as
    // they are; eye bones turn to Euler(-pitch, yaw, 0) under their parent, the head, each angle cut at
    // eyeYawLimit/eyePitchLimit as when following a point. Following one point cannot do it,
    // as the head turns until the eyes face it straight on. Angles against the body cannot either: near straight up,
    // a small tilt of the animated head comes out many times over as a sideways angle seen from the head, and can move
    // the eyes to the other side. While set, the head and spine ease back to the animated pose, and it wins over
    // TargetScreenPoint; like a point, it runs the tracking even with enableMouseTracking off.
    public static Vector2? FixedGaze;

    Animator animator;
    Camera mainCam;

    Transform headBone, spineBone, chestBone, upperChestBone;
    Transform leftEyeBone, rightEyeBone, headDriver, spineDriver;
    Transform leftEyeDriver, rightEyeDriver, eyeCenter, vrmLookAtTarget;

    Quaternion headInitRot, spineInitRot;
    float spineTrackingWeight;
    bool wasTracking;

    Vrm10Instance vrm10;
    readonly VRMate.EyeGaze eyeGaze = new VRMate.EyeGaze();
    Vector4 motionGaze;
    int currStateHash, nextStateHash;

    void Start()
    {
        animator = GetComponent<Animator>();
        mainCam = Camera.main;
        if (!animator || !animator.isHuman) { enableMouseTracking = false; Debug.LogError("Animator not found or not humanoid!"); return; }
        vrm10 = GetComponentInChildren<Vrm10Instance>();
        InitHead(); InitSpine(); InitEye();
    }

    void InitHead()
    {
        headBone = animator.GetBoneTransform(HumanBodyBones.Head);
        if (!headBone) return;
        headDriver = new GameObject("HeadDriver").transform;
        headDriver.SetParent(headBone.parent, false);
        headDriver.localPosition = headBone.localPosition;
        // The driver converges to an absolute target, so measure the offset from identity;
        // using the Start pose would add its inverse to the animated pose every frame.
        headDriver.localRotation = Quaternion.identity;
        headInitRot = Quaternion.identity;
    }

    void InitSpine()
    {
        spineBone = animator.GetBoneTransform(HumanBodyBones.Spine);
        chestBone = animator.GetBoneTransform(HumanBodyBones.Chest);
        upperChestBone = animator.GetBoneTransform(HumanBodyBones.UpperChest);
        if (!spineBone) return;
        spineDriver = new GameObject("SpineDriver").transform;
        spineDriver.SetParent(spineBone.parent, false);
        spineDriver.localPosition = spineBone.localPosition;
        spineDriver.localRotation = Quaternion.identity;
        spineInitRot = Quaternion.identity;
    }

    void InitEye()
    {
        leftEyeBone = animator.GetBoneTransform(HumanBodyBones.LeftEye);
        rightEyeBone = animator.GetBoneTransform(HumanBodyBones.RightEye);
        if (vrm10)
        {
            vrmLookAtTarget = new GameObject("VRMLookAtTarget").transform;
            vrmLookAtTarget.SetParent(transform, false);
            vrm10.LookAtTarget = vrmLookAtTarget;
            vrm10.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
        }
        if (!leftEyeBone || !rightEyeBone)
        {
            foreach (var t in animator.GetComponentsInChildren<Transform>())
            {
                var n = t.name.ToLower();
                if (!leftEyeBone && (n.Contains("lefteye") || n.Contains("eye.l"))) leftEyeBone = t;
                else if (!rightEyeBone && (n.Contains("righteye") || n.Contains("eye.r"))) rightEyeBone = t;
            }
        }
        if (leftEyeBone && rightEyeBone)
        {
            eyeCenter = new GameObject("EyeCenter").transform;
            eyeCenter.SetParent(leftEyeBone.parent, false);
            eyeCenter.position = (leftEyeBone.position + rightEyeBone.position) * 0.5f;
            leftEyeDriver = new GameObject("LeftEyeDriver").transform;
            leftEyeDriver.SetParent(leftEyeBone.parent, false);
            leftEyeDriver.localPosition = leftEyeBone.localPosition;
            leftEyeDriver.localRotation = leftEyeBone.localRotation;
            rightEyeDriver = new GameObject("RightEyeDriver").transform;
            rightEyeDriver.SetParent(rightEyeBone.parent, false);
            rightEyeDriver.localPosition = rightEyeBone.localPosition;
            rightEyeDriver.localRotation = rightEyeBone.localRotation;
        }
    }

    void LateUpdate()
    {
        bool tracks = enableMouseTracking || TargetScreenPoint.HasValue || FixedGaze.HasValue;
        motionGaze = vrm10 && animator
            ? VRMate.MotionGaze.Current(animator, FixedGaze.HasValue, TargetScreenPoint.HasValue)
            : Vector4.zero;
        if ((!tracks && motionGaze.z <= 0f) || !mainCam || !animator) { wasTracking = false; StepVrmEye(false, 0f, 0f); return; }
        if (!wasTracking && !enableMouseTracking)
        {
            // Resuming for a target with the setting off: while stopped, the drivers kept the turn they last
            // followed, and the first frame would put it straight onto the bones. With the setting on this is
            // skipped, so upstream's tracking still continues from where it was.
            if (headDriver) headDriver.localRotation = Quaternion.identity;
            if (spineDriver) spineDriver.localRotation = Quaternion.identity;
            spineTrackingWeight = 0f;
        }
        wasTracking = tracks;
        var info = animator.GetCurrentAnimatorStateInfo(0);
        var next = animator.GetNextAnimatorStateInfo(0);
        bool trans = animator.IsInTransition(0);
        if (trans) nextStateHash = next.shortNameHash;
        else { currStateHash = info.shortNameHash; nextStateHash = 0; }

        if (tracks && IsAllowed("Head")) DoHead();
        if (tracks) DoSpine();
        if (IsAllowed("Eye")) DoEye();
        else StepVrmEye(false, 0f, 0f);
    }

    bool IsAllowed(string f)
    {
        bool? a = null, b = null;
        foreach (var t in trackingPermissions)
        {
            if (t.isParameter && animator.GetBool(t.stateOrParameterName)) return Get(t, f);
            int hash = Animator.StringToHash(t.stateOrParameterName);
            if (currStateHash == hash) a = Get(t, f);
            if (animator.IsInTransition(0) && nextStateHash == hash) b = Get(t, f);
        }
        if (animator.IsInTransition(0) && b.HasValue) return b.Value;
        return a ?? false;
    }
    bool Get(TrackingPermission e, string f) => f == "Head" ? e.allowHead : f == "Spine" ? e.allowSpine : e.allowEye;

    void DoHead()
    {
        if (!headBone || !headDriver) return;
        // With a fixed gaze only the eyes turn: the driver eases to identity, which leaves the animated head.
        var goal = Quaternion.identity;
        if (!FixedGaze.HasValue)
        {
            var mouse = TrackedScreenPoint();
            var world = mainCam.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, mainCam.nearClipPlane));
            var dir = (world - headDriver.position).normalized;
            var localDir = headDriver.parent.InverseTransformDirection(dir);
            float yaw = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -headYawLimit, headYawLimit);
            float pitch = Mathf.Clamp(Mathf.Asin(localDir.y) * Mathf.Rad2Deg, -headPitchLimit, headPitchLimit);
            goal = Quaternion.Euler(-pitch, yaw, 0);
            goal = Quaternion.Slerp(goal, Quaternion.identity, motionGaze.w);
        }
        headDriver.localRotation = Quaternion.Slerp(headDriver.localRotation, goal, Time.deltaTime * headSmoothness);
        var baseRot = headBone.localRotation;
        var delta = headDriver.localRotation * Quaternion.Inverse(headInitRot);
        headBone.localRotation = Quaternion.Slerp(baseRot, delta * baseRot, headBlend);
    }

    void DoSpine()
    {
        if (!spineBone || !spineDriver) return;
        // A fixed gaze fades the spine out the same way a state without permission does.
        float targetW = IsAllowed("Spine") && !FixedGaze.HasValue ? 1f - motionGaze.w : 0f;
        spineTrackingWeight = Mathf.MoveTowards(spineTrackingWeight, targetW, Time.deltaTime * spineFadeSpeed);
        float normY = Mathf.Clamp01(TrackedScreenPoint().x / Screen.width);
        float targetY = Mathf.Lerp(spineMinRotation, spineMaxRotation, normY);
        spineDriver.localRotation = Quaternion.Slerp(spineDriver.localRotation, Quaternion.Euler(0f, -targetY, 0f), Time.deltaTime * spineSmoothness);
        var baseRot = spineBone.localRotation;
        var delta = spineDriver.localRotation * Quaternion.Inverse(spineInitRot);
        float applied = spineTrackingWeight * spineBlend;
        var offset = Quaternion.Slerp(Quaternion.identity, delta, applied);
        spineBone.localRotation = offset * baseRot;
        if (chestBone)
            chestBone.localRotation = Quaternion.Slerp(Quaternion.identity, delta, 0.8f * applied) * chestBone.localRotation;
        if (upperChestBone)
            upperChestBone.localRotation = Quaternion.Slerp(Quaternion.identity, delta, 0.6f * applied) * upperChestBone.localRotation;
    }

    void DoEye()
    {
        var gaze = FixedGazeAngles();
        var mouse = TrackedScreenPoint();
        var world = mainCam.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, mainCam.nearClipPlane));
        if (vrm10 && vrmLookAtTarget)
        {
            vrmLookAtTarget.position = world;
            // UniVRM's own function, so the angles follow the convention its look-at reads them in.
            if (vrm10.isActiveAndEnabled)
            {
                // A fixed gaze is already in those angles: SetYawPitchManually takes them as seen from the look-at
                // origin, a child of the head.
                var (yaw, pitch) = gaze.HasValue ? (gaze.Value.x, gaze.Value.y)
                    : enableMouseTracking || TargetScreenPoint.HasValue
                        ? vrm10.Runtime.LookAt.CalculateYawPitchFromLookAtPosition(world)
                        : (0f, 0f);
                // Smooth only once, after blending the clip with the live cursor.
                float remaining = 1f - motionGaze.z;
                StepVrmEye(true, yaw * remaining + motionGaze.x, pitch * remaining + motionGaze.y);
            }
            return;
        }
        if (!leftEyeBone || !rightEyeBone || !eyeCenter) return;
        eyeCenter.position = (leftEyeBone.position + rightEyeBone.position) * 0.5f;
        var dir = (world - eyeCenter.position).normalized;
        var localDir = eyeCenter.parent.InverseTransformDirection(dir);
        float eyeYaw = Mathf.Clamp(Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg, -eyeYawLimit, eyeYawLimit);
        float eyePitch = Mathf.Clamp(Mathf.Asin(localDir.y) * Mathf.Rad2Deg, -eyePitchLimit, eyePitchLimit);
        if (gaze.HasValue)
        {
            // Replaces the angles toward the point. A fixed gaze is already seen from the eye bones' parent, the head,
            // which the eye rotation below is local to.
            eyeYaw = Mathf.Clamp(gaze.Value.x, -eyeYawLimit, eyeYawLimit);
            eyePitch = Mathf.Clamp(gaze.Value.y, -eyePitchLimit, eyePitchLimit);
        }
        var eyeRot = Quaternion.Euler(-eyePitch, eyeYaw, 0f);
        leftEyeDriver.localRotation = Quaternion.Slerp(leftEyeDriver.localRotation, eyeRot, Time.deltaTime * eyeSmoothness);
        rightEyeDriver.localRotation = Quaternion.Slerp(rightEyeDriver.localRotation, eyeRot, Time.deltaTime * eyeSmoothness);
        leftEyeBone.localRotation = Quaternion.Slerp(leftEyeBone.localRotation, leftEyeDriver.localRotation, eyeBlend);
        rightEyeBone.localRotation = Quaternion.Slerp(rightEyeBone.localRotation, rightEyeDriver.localRotation, eyeBlend);
    }

    // FixedGaze, or null without one. A NaN or infinite angle counts as 0, as EyeGaze takes such a target: Mathf.Clamp
    // passes NaN through, so the eye bones would get it otherwise.
    Vector2? FixedGazeAngles()
    {
        if (!FixedGaze.HasValue) return null;
        var g = FixedGaze.Value;
        float yaw = float.IsNaN(g.x) || float.IsInfinity(g.x) ? 0f : g.x;
        float pitch = float.IsNaN(g.y) || float.IsInfinity(g.y) ? 0f : g.y;
        return new Vector2(yaw, pitch);
    }

    // InitEye sets the VRM 1.0 look-at to YawPitchValue, which reads only the values handed to it; the eyes stayed
    // still while nothing handed them. That value is kept until the next one, so stopping eases it back to the front
    // (active false) instead of leaving the eyes on the last point.
    void StepVrmEye(bool active, float yaw, float pitch)
    {
        // Runtime is made in Vrm10Instance.Start; making it from here first could build the eye origin off the initial pose.
        if (!vrm10 || !vrm10.isActiveAndEnabled) return;
        // No eyeYawLimit/eyePitchLimit here: a VRM model limits its eyes itself by scaling the input with its range map,
        // so clipping first would limit twice and leave the eyes barely moving.
        if (!eyeGaze.Step(active, yaw, pitch, float.PositiveInfinity, float.PositiveInfinity, eyeSmoothness, Time.deltaTime)) return;
        // NaN fails to 0, so a broken blend cannot hand NaN to the eyes.
        float blend = eyeBlend > 0f ? Mathf.Min(eyeBlend, 1f) : 0f;
        vrm10.Runtime.LookAt.SetYawPitchManually(eyeGaze.Yaw * blend, eyeGaze.Pitch * blend);
    }

    void OnDestroy()
    {
        Destroy(headDriver?.gameObject);
        Destroy(spineDriver?.gameObject);
        Destroy(leftEyeDriver?.gameObject);
        Destroy(rightEyeDriver?.gameObject);
        Destroy(eyeCenter?.gameObject);
        Destroy(vrmLookAtTarget?.gameObject);
    }
}
