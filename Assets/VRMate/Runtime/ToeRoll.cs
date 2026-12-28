using System;
using UnityEngine;

namespace VRMate
{
    internal sealed class ToeRoll
    {
        // Paired ankle and toe angles measured on the bound shoe. The same curve
        // repeats on the opposite foot half a stride later. Outside it the shoe rests.
        private static readonly Vector2[] Curve =
        {
            Vector2.zero,
            new Vector2(0.0140f, 0.0798f),
            new Vector2(0.0841f, 0.4131f),
            new Vector2(0.2071f, 1.0091f),
            new Vector2(0.3955f, 1.8542f),
            new Vector2(0.6454f, 2.9202f),
            new Vector2(0.9197f, 4.1690f),
            new Vector2(1.2206f, 5.5564f),
            new Vector2(1.5442f, 7.0422f),
            new Vector2(1.8892f, 8.5967f),
            new Vector2(2.3072f, 10.3511f),
            new Vector2(2.8349f, 12.4057f),
            new Vector2(3.7858f, 14.9598f),
            new Vector2(5.0945f, 17.8325f),
            new Vector2(6.7476f, 20.6666f),
            new Vector2(8.3416f, 23.2464f),
            new Vector2(9.6207f, 25.0577f),
            new Vector2(10.2248f, 25.5569f),
            new Vector2(9.8109f, 23.4968f),
            new Vector2(8.2714f, 19.3749f),
            new Vector2(6.0738f, 13.9860f),
            new Vector2(3.6084f, 8.2173f),
            new Vector2(1.4021f, 3.1859f),
            new Vector2(0.1340f, 0.3093f),
            Vector2.zero
        };

        public static Vector2 Angles(string clip, float time, bool right, float weight)
        {
            if (weight <= 0f || !MotionFiles.NameComparer.Equals(clip, "Walk/walk_8"))
                return Vector2.zero;

            float sample = Mathf.Repeat(time * 45f + (right ? 27f : 0f), 54f) - 16f;
            if (!(sample >= 0f && sample < Curve.Length - 1)) return Vector2.zero;
            int index = (int)sample;
            return Vector2.Lerp(Curve[index], Curve[index + 1], sample - index) * weight;
        }

        private readonly Transform foot;
        private readonly Transform toes;
        private readonly Vector3 axis;

        private ToeRoll(Transform foot, Transform toes, Vector3 axis)
        {
            this.foot = foot;
            this.toes = toes;
            this.axis = axis;
        }

        public static ToeRoll Bind(Animator animator, SkinnedMeshRenderer shoes, bool right)
        {
            var foot = animator.GetBoneTransform(right ? HumanBodyBones.RightFoot : HumanBodyBones.LeftFoot);
            var toes = animator.GetBoneTransform(right ? HumanBodyBones.RightToes : HumanBodyBones.LeftToes);
            if (!foot || !toes || !shoes || !shoes.sharedMesh) return null;
            var bones = shoes.bones;
            int index = Array.IndexOf(bones, foot);
            if (index < 0 || Array.IndexOf(bones, toes) < 0) return null;
            var bind = shoes.sharedMesh.bindposes;
            if (index >= bind.Length) return null;
            var across = shoes.transform.InverseTransformDirection(animator.transform.right);
            return new ToeRoll(foot, toes, bind[index].MultiplyVector(across).normalized);
        }

        public void Apply(Vector2 degrees)
        {
            if (!foot || !toes || degrees.y <= 0f) return;
            var across = foot.TransformDirection(axis);
            foot.rotation = Quaternion.AngleAxis(degrees.x, across) * foot.rotation;
            toes.rotation = Quaternion.AngleAxis(-degrees.y, across) * toes.rotation;
        }
    }
}
