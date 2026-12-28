using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VRMate
{
    /// <summary>
    /// Points one arm of a VRM 1.0 avatar at what the brain names (the cursor, or the window LookTarget
    /// picks) while the avatar is idle. The arm's pose is never computed: VRMate/Point/left.vrma and
    /// right.vrma each sweep one arm from low to high, and the pose at the time whose arm angle matches the
    /// target's is copied onto that arm's shoulder, arm, hand and fingers only, blended by PointAim's weight.
    /// The head and torso follow the arm while its world rotation stays fixed.
    /// Each clip is read once, when the avatar is first found or pointing is first asked for; an arm without
    /// a loadable clip, or whose angle does not keep growing over the clip, does not point. In the editor a
    /// window cannot be pointed at (LookTarget finds no window there); the cursor can.
    /// </summary>
    // After MotionPlayer (-50), so the arm goes on top of the idle or walk pose of this frame; before
    // LookTarget (-40), which lists the windows for both, and AvatarMouseTracking (LateUpdate, order 0),
    // which turns the head and spine on top of whatever pose the bones hold.
    [DefaultExecutionOrder(-45)]
    [DisallowMultipleComponent]
    public class PointPlayer : MonoBehaviour
    {
        private const string Label = "Point";

        // The clips are sampled this often to build the angle tables.
        private const float SampleInterval = 1f / 30f;

        // A minute of samples, as WalkPlayer; the rest of a longer clip is not used.
        private const int MaxSamples = 1800;

        private static readonly HumanBodyBones[] LeftArmBones =
        {
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
        };

        private static readonly HumanBodyBones[] RightArmBones =
        {
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
        };

        // The muscles of each arm's bones, found once.
        private static int[] leftMuscles;
        private static int[] rightMuscles;

        // Only the few fixed kinds (idle state, avatar, frame, each arm's load and apply): never runs out of keys.
        private readonly WarnOnce warnings = new WarnOnce();
        private readonly AvatarWatch avatar = new AvatarWatch();
        private readonly PointAim aim = new PointAim();
        private readonly Arm left = new Arm(PointSide.Left, "left");
        private readonly Arm right = new Arm(PointSide.Right, "right");

        private PointTargetKind target = PointTargetKind.None;
        private string folder;
        private bool loadStarted;

        // The frame asked to point and an arm has a table: set even before the weight leaves 0.
        private bool tryingToPoint;

        private Animator avatarAnimator;
        private HumanPoseHandler avatarPose;
        private HumanPose targetPose;
        private HumanPose sourcePose;
        private Transform hips;
        private Transform leftUpperArm;
        private Transform leftLowerArm;
        private Transform leftHand;
        private Transform rightUpperArm;
        private Transform rightLowerArm;
        private Transform rightHand;

        public static PointPlayer Instance { get; private set; }

        /// <summary>An arm points, fades, or is about to rise; WalkPlayer neither starts nor keeps walking meanwhile.</summary>
        public bool IsPointing
        {
            get { return aim.IsPointing || tryingToPoint; }
        }

        /// <summary>Keeps what the brain asked to point at; None lowers the arm.</summary>
        public void Set(PointTargetKind value)
        {
            target = value;
            if (value == PointTargetKind.None)
            {
                return;
            }

            StartLoading();
            WarnArmProblem(left);
            WarnArmProblem(right);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            folder = Path.Combine(Application.persistentDataPath, "VRMate", Label);
        }

        private float turnTime;
        private Vector3 turnDirection;
        private float previousWeight;
        private int turnFrame = -1;

        internal float TrackingSuppression(Animator animator)
        {
            return turnFrame == Time.frameCount && animator == avatarAnimator ? previousWeight : 0f;
        }

        private void FollowArm(bool leftArm, float weight)
        {
            Transform Bone(HumanBodyBones bone) => avatarAnimator.GetBoneTransform(bone);
            var arm = Bone(leftArm ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var tip = Bone(leftArm ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal);
            if (!tip) tip = Bone(leftArm ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var head = Bone(HumanBodyBones.Head);
            if (!arm || !tip || !head) return;

            var root = avatarAnimator.transform;
            if (turnFrame != Time.frameCount - 1)
            {
                turnTime = 0f;
                previousWeight = 0f;
            }
            // Keep the last direction during release, instead of following the lowering hand.
            if (weight >= previousWeight)
            {
                turnDirection = root.InverseTransformDirection((tip.position - arm.position).normalized);
                turnTime += Time.deltaTime;
            }
            turnFrame = Time.frameCount;
            previousWeight = weight;
            float Ramp(float start, float end) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, turnTime));
            PointTurn.Apply(root, Bone(HumanBodyBones.Spine), Bone(HumanBodyBones.Chest),
                Bone(HumanBodyBones.Neck), head, arm, turnDirection,
                Ramp(.1f, .73f) * weight, Ramp(.21f, .95f) * weight);
        }

        private void LateUpdate()
        {
            if (avatar.Refresh())
            {
                SetAvatar(avatar.Animator);
            }

            tryingToPoint = false;
            if (avatarPose == null)
            {
                return;
            }

            try
            {
                var input = Measure();
                tryingToPoint = input.Wanted && (left.Table != null || right.Table != null);
                aim.Step(input, left.Table, right.Table, Time.deltaTime);
            }
            catch (Exception e)
            {
                // The arm goes back to the idle at once; the next frame tries again.
                aim.Reset();
                Warn("frame", "cannot find where to point: " + e.GetType().Name + ": " + e.Message);
                return;
            }

            if (!(aim.Weight > 0.0))
            {
                return;
            }

            var arm = aim.Side == PointSide.Left ? left : right;
            if (arm.Clip == null)
            {
                return;
            }

            try
            {
                // PointAim.Time stays within the table, which never reaches the clip's length (BuildTable).
                VrmaClipLoader.ApplyPose(avatarPose, arm.Clip, (float)aim.Time, (float)aim.Weight, Muscles(arm.Side), ref targetPose, ref sourcePose);
                FollowArm(arm.Side == PointSide.Left, (float)aim.Weight);
            }
            catch (Exception e)
            {
                // Without a table the arm never points again, so its clip is freed now rather than kept to
                // OnDestroy; this frame shows the idle arm.
                arm.Dispose();
                aim.Reset();
                Warn("apply:" + arm.Name, "cannot play pointing motion '" + arm.Name + "': " + e.Message);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            DisposeAvatarPose();
            left.Dispose();
            right.Dispose();
        }

        private void SetAvatar(Animator found)
        {
            // The weight and side belonged to the previous avatar's pose.
            aim.Reset();
            DisposeAvatarPose();
            turnFrame = -1;
            avatarAnimator = null;
            hips = leftUpperArm = leftLowerArm = leftHand = rightUpperArm = rightLowerArm = rightHand = null;

            if (!AvatarState.IsVrm10Humanoid(found))
            {
                return;
            }

            try
            {
                avatarPose = new HumanPoseHandler(found.avatar, found.transform);
                avatarAnimator = found;
                hips = found.GetBoneTransform(HumanBodyBones.Hips);
                leftUpperArm = found.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                leftLowerArm = found.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                leftHand = found.GetBoneTransform(HumanBodyBones.LeftHand);
                rightUpperArm = found.GetBoneTransform(HumanBodyBones.RightUpperArm);
                rightLowerArm = found.GetBoneTransform(HumanBodyBones.RightLowerArm);
                rightHand = found.GetBoneTransform(HumanBodyBones.RightHand);
            }
            catch (Exception e)
            {
                DisposeAvatarPose();
                avatarAnimator = null;
                Warn("avatar", "cannot read the avatar's humanoid pose: " + e.Message);
                return;
            }

            StartLoading();
        }

        private void DisposeAvatarPose()
        {
            if (avatarPose != null)
            {
                avatarPose.Dispose();
                avatarPose = null;
            }
        }

        /// <summary>
        /// The target in screen terms for this frame. Not wanted without a target, a point for it, the idle
        /// state or a camera. Values that cannot be worked out (a bone behind the camera) come out NaN, which
        /// PointAim takes as "cannot point".
        /// </summary>
        private PointInput Measure()
        {
            var nan = double.NaN;
            var view = Camera.main;
            Vector2 point;
            if (target == PointTargetKind.None || view == null || !IsIdle() || !TryGetTargetPoint(out point))
            {
                return new PointInput(false, nan, nan, nan, nan, nan, nan);
            }

            var root = avatarAnimator.transform;
            var leftAngle = nan;
            var leftDistance = nan;
            var rightAngle = nan;
            var rightDistance = nan;
            Vector2 shoulder;
            if (TryProject(view, leftUpperArm, out shoulder))
            {
                ToArm(view, root, PointSide.Left, point - shoulder, out leftAngle, out leftDistance);
            }

            if (TryProject(view, rightUpperArm, out shoulder))
            {
                ToArm(view, root, PointSide.Right, point - shoulder, out rightAngle, out rightDistance);
            }

            var sideOffset = nan;
            Vector2 center;
            if (TryProject(view, hips, out center))
            {
                // The root's +x is the avatar's right, so the target is on its left when x is negative.
                sideOffset = -ToRoot(view, root, point - center).x;
            }

            var armLength = (ArmPixels(view, leftUpperArm, leftLowerArm, leftHand) + ArmPixels(view, rightUpperArm, rightLowerArm, rightHand)) / 2.0;
            return new PointInput(true, sideOffset, leftAngle, leftDistance, rightAngle, rightDistance, armLength);
        }

        /// <summary>In Unity's screen pixels (bottom-left origin), as WorldToScreenPoint gives them.</summary>
        private bool TryGetTargetPoint(out Vector2 point)
        {
            point = default(Vector2);
            if (target == PointTargetKind.Cursor)
            {
                point = Input.mousePosition;
                return true;
            }

            var look = LookTarget.Instance;
            return look != null && look.TryGetWindowPoint(out point);
        }

        private static bool TryProject(Camera view, Transform bone, out Vector2 point)
        {
            point = default(Vector2);
            if (bone == null)
            {
                return false;
            }

            var onScreen = view.WorldToScreenPoint(bone.position);
            if (!(onScreen.z > 0f))
            {
                // Behind the camera the projection flips; an angle from it would point the other way.
                return false;
            }

            point = onScreen;
            return true;
        }

        /// <summary>A screen offset as a direction in the avatar root's space (the screen's plane seen from the camera).</summary>
        private static Vector3 ToRoot(Camera view, Transform root, Vector2 offset)
        {
            var world = view.transform.right * offset.x + view.transform.up * offset.y;
            return root.InverseTransformDirection(world);
        }

        private static void ToArm(Camera view, Transform root, PointSide side, Vector2 offset, out double angle, out double distance)
        {
            var local = ToRoot(view, root, offset);
            angle = ArmAngle(side, local.x, local.y);
            distance = offset.magnitude;
        }

        /// <summary>
        /// PointAngleTable's angle from a vector in the root's space (humanoid: +z forward, +x the body's
        /// right, +y up): 0 straight down, 90 straight out to that arm's side, 180 straight up. The clips'
        /// tables are built with the same function, so the two always agree on side and sign. Wraps within
        /// (-180, 180]: above the shoulder toward the body's centre comes out near -180, which
        /// PointAngleTable.Nearest reads as the same direction as near 180.
        /// </summary>
        private static double ArmAngle(PointSide side, double x, double y)
        {
            var outward = side == PointSide.Right ? x : -x;
            return Math.Atan2(outward, -y) * (180.0 / Math.PI);
        }

        /// <summary>
        /// The arm's length (upper arm, forearm, hand) in screen pixels at the shoulder's depth, measured
        /// sideways on the screen as WalkPlayer measures a metre. NaN when it cannot be measured.
        /// </summary>
        private static double ArmPixels(Camera view, Transform upper, Transform lower, Transform hand)
        {
            if (upper == null || lower == null || hand == null)
            {
                return double.NaN;
            }

            var length = Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position);
            var a = view.WorldToScreenPoint(upper.position);
            var b = view.WorldToScreenPoint(upper.position + view.transform.right * length);
            if (!(a.z > 0f) || !(b.z > 0f))
            {
                return double.NaN;
            }

            return Vector2.Distance(a, b);
        }

        private bool IsIdle()
        {
            string error;
            if (AvatarState.IsIdle(avatarAnimator, out error))
            {
                return true;
            }

            if (error != null)
            {
                Warn("idle", "cannot read the avatar's animator state: " + error);
            }

            return false;
        }

        private static int[] Muscles(PointSide side)
        {
            if (side == PointSide.Left)
            {
                if (leftMuscles == null)
                {
                    leftMuscles = FindMuscles(LeftArmBones);
                }

                return leftMuscles;
            }

            if (rightMuscles == null)
            {
                rightMuscles = FindMuscles(RightArmBones);
            }

            return rightMuscles;
        }

        private static int[] FindMuscles(HumanBodyBones[] bones)
        {
            var found = new List<int>();
            foreach (var bone in bones)
            {
                for (var dof = 0; dof < 3; dof++)
                {
                    // -1: the bone does not move about this axis.
                    var muscle = HumanTrait.MuscleFromBone((int)bone, dof);
                    if (muscle >= 0)
                    {
                        found.Add(muscle);
                    }
                }
            }

            return found.ToArray();
        }

        /// <summary>Once per run: a broken file is not imported again (UniVRM leaves objects behind on a failed import).</summary>
        private void StartLoading()
        {
            if (loadStarted)
            {
                return;
            }

            loadStarted = true;
            Load(left);
            Load(right);
        }

        // async void: nothing awaits the load; every failure is caught and reported here.
        private async void Load(Arm arm)
        {
            var path = Path.Combine(folder, arm.Name + ".vrma");
            VrmaClip clip = null;
            string error = null;
            try
            {
                var result = await VrmaClipLoader.LoadAsync(this, Label + "/" + arm.Name, path, "VRMate point " + arm.Name);
                clip = result.Clip;
                error = result.Error;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
            }

            if (this == null)
            {
                if (clip != null)
                {
                    clip.Dispose();
                }

                return;
            }

            if (clip == null)
            {
                arm.Problem = "cannot load pointing motion '" + arm.Name + "' from " + path + "; that arm does not point: " + error;
                WarnArmProblem(arm);
                return;
            }

            PointAngleTable table;
            string problem;
            if (!TryBuildTable(clip, arm.Side, out table, out problem))
            {
                clip.Dispose();
                arm.Problem = "cannot use pointing motion '" + arm.Name + "' from " + path + "; that arm does not point: " + problem;
                WarnArmProblem(arm);
                return;
            }

            arm.Clip = clip;
            arm.Table = table;
        }

        /// <summary>
        /// Samples the clip's hidden humanoid every SampleInterval and pairs each time with the angle from the
        /// upper arm to the index finger's tip (the hand when there is none), seen in the clip root's space.
        /// </summary>
        private static bool TryBuildTable(VrmaClip clip, PointSide side, out PointAngleTable table, out string problem)
        {
            table = null;
            problem = null;
            try
            {
                var animator = clip.Root.GetComponent<Animator>();
                var isLeft = side == PointSide.Left;
                var upper = animator != null ? animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm) : null;
                var tip = animator != null ? animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal) : null;
                if (tip == null && animator != null)
                {
                    tip = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                }

                if (upper == null || tip == null)
                {
                    problem = "the clip's humanoid has no upper arm or hand";
                    return false;
                }

                var length = clip.Clip.length;
                var times = new List<double>();
                var angles = new List<double>();
                for (var i = 0; i < MaxSamples; i++)
                {
                    // Strictly before the length: sampled exactly at its end, the clip wraps to its first frame
                    // (the arm down), and the angle would stop growing.
                    var time = i * SampleInterval;
                    if (!(time < length))
                    {
                        break;
                    }

                    clip.Clip.SampleAnimation(clip.Root, time);
                    var arm = clip.Root.transform.InverseTransformVector(tip.position - upper.position);
                    times.Add(time);
                    angles.Add(ArmAngle(side, arm.x, arm.y));
                }

                if (!PointAngleTable.TryCreate(times, angles, out table))
                {
                    problem = "the arm's angle does not keep growing over its " + times.Count + " samples";
                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                problem = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        /// <summary>Only once pointing is asked for: an avatar that never points has no use for the files.</summary>
        private void WarnArmProblem(Arm arm)
        {
            if (arm.Problem != null && target != PointTargetKind.None)
            {
                Warn("load:" + arm.Name, arm.Problem);
            }
        }

        private void Warn(string key, string message)
        {
            if (warnings.ShouldWarn(key))
            {
                Debug.LogWarning("[VRMate] " + message);
            }
        }

        /// <summary>One arm's clip and table; both null until loaded, and for good when it cannot be used.</summary>
        private sealed class Arm
        {
            public Arm(PointSide side, string name)
            {
                Side = side;
                Name = name;
            }

            public PointSide Side { get; }

            /// <summary>Also the file name without .vrma.</summary>
            public string Name { get; }

            public VrmaClip Clip { get; set; }

            public PointAngleTable Table { get; set; }

            /// <summary>Why the arm does not point, shown once pointing is asked for.</summary>
            public string Problem { get; set; }

            public void Dispose()
            {
                if (Clip != null)
                {
                    Clip.Dispose();
                    Clip = null;
                }

                Table = null;
            }
        }
    }
}
