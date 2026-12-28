using System.Collections.Generic;
using UnityEngine;

namespace VRMate
{
    internal sealed class WalkTransition
    {
        private float peak;
        private SkinnedMeshRenderer shoes;
        private Mesh baked;
        private ToeRoll leftToe;
        private ToeRoll rightToe;
        private SkinnedMeshRenderer thighs;
        private int leftLoad, rightLoad;
        private bool loaded;

        public static float ThighLoad(string clip, float time, bool right, float weight)
        {
            if (weight <= 0f || !MotionFiles.NameComparer.Equals(clip, "Walk/walk_8")) return 0f;
            // 36 samples per cycle. Build tension from three frames before contact.
            float frame = Mathf.Repeat(time * 30f + (right ? 18f : 0f) + 3f, 36f) - 3f;
            return 100f * Mathf.Clamp01(weight) * Mathf.SmoothStep(0f, 1f, (frame + 3f) / 6f)
                * Mathf.SmoothStep(0f, 1f, (13f - frame) / 10f);
        }

        private void SetLoad(float left, float right)
        {
            if (!thighs || (!loaded && left == 0f && right == 0f)) return;
            thighs.SetBlendShapeWeight(leftLoad, left);
            thighs.SetBlendShapeWeight(rightLoad, right);
            loaded = left > 0f || right > 0f;
        }
        private readonly List<Vector3> vertices = new List<Vector3>();
        private float floor = float.NaN;
        private bool HasShoes => shoes && shoes.enabled && shoes.gameObject.activeInHierarchy;

        // x is the upper body blend, y is the additional yaw in degrees.
        public Vector2 Advance(float weight, float turn)
        {
            if (weight <= 0f) peak = 0f;
            peak = Mathf.Max(peak, weight);
            // On a short or interrupted step, unwind the lead continuously from the peak.
            float stop = peak >= 1f ? 1f : Mathf.SmoothStep(0f, 1f, (peak - weight) / .4f);
            float bell = 4f * weight * (1f - weight);
            return new Vector2(weight + Mathf.Lerp(.21f, -.21f, stop) * bell,
                turn * Mathf.Lerp(.22f, -.20f, stop) * bell);
        }

        public static float Lift(float weight, float offset)
        {
            float gain = Mathf.SmoothStep(0f, 1f, Mathf.Min(weight, 1f - weight) * 12f);
            return -offset * gain;
        }

        public void Bind(Animator animator)
        {
            foreach (var renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer.sharedMesh) continue;
                int l = renderer.sharedMesh.GetBlendShapeIndex("Loading.L");
                int r = renderer.sharedMesh.GetBlendShapeIndex("Loading.R");
                if (l >= 0 && r >= 0)
                {
                    thighs = renderer;
                    leftLoad = l;
                    rightLoad = r;
                }
                if (renderer.name != "shoes" || shoes) continue;
                shoes = renderer;
                leftToe = ToeRoll.Bind(animator, shoes, false);
                rightToe = ToeRoll.Bind(animator, shoes, true);
                baked = new Mesh();
                baked.MarkDynamic();
            }
        }

        public void Clear()
        {
            if (baked) Object.Destroy(baked);
            baked = null;
            shoes = null;
            leftToe = rightToe = null;
            Reset();
            thighs = null;
            loaded = false;
        }

        public void Reset()
        {
            SetLoad(0f, 0f);
            peak = 0f;
            floor = float.NaN;
        }

        // Capture the idle floor once, before applying the first walk sample.
        public void Begin()
        {
            if (peak == 0f && HasShoes) floor = Ground();
        }

        private float Ground()
        {
            shoes.BakeMesh(baked);
            baked.GetVertices(vertices);
            var row = shoes.localToWorldMatrix.GetRow(1);
            float lowest = float.PositiveInfinity;
            foreach (var v in vertices)
                lowest = Mathf.Min(lowest, row.x * v.x + row.y * v.y + row.z * v.z + row.w);
            return lowest;
        }

        public void Apply(Animator animator, float degrees, float weight, string clip, float time)
        {
            leftToe?.Apply(ToeRoll.Angles(clip, time, false, weight));
            rightToe?.Apply(ToeRoll.Angles(clip, time, true, weight));
            SetLoad(ThighLoad(clip, time, false, weight), ThighLoad(clip, time, true, weight));
            if (weight >= 1f) return;
            void Rotate(HumanBodyBones bone, float share)
            {
                var joint = animator.GetBoneTransform(bone);
                if (joint) joint.rotation = Quaternion.AngleAxis(degrees * share, animator.transform.up) * joint.rotation;
            }
            Rotate(HumanBodyBones.Spine, .16f);
            Rotate(HumanBodyBones.Chest, .26f);
            Rotate(HumanBodyBones.Neck, .24f);
            Rotate(HumanBodyBones.Head, .34f);

            if (!HasShoes || float.IsNaN(floor)) return;
            float offset = Ground() - floor;
            if (Mathf.Abs(offset) < .03f * animator.humanScale)
                animator.GetBoneTransform(HumanBodyBones.Hips).position += Vector3.up * Lift(weight, offset);
        }
    }
}
