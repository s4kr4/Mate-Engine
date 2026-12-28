using UnityEngine;

namespace VRMate
{
    internal static class PointTurn
    {
        public static void Apply(Transform root, Transform spine, Transform chest, Transform neckBone,
            Transform head, Transform arm, Vector3 aim, float face, float torso)
        {
            var yaw = Mathf.Atan2(aim.x, Mathf.Max(.01f, aim.z)) * Mathf.Rad2Deg;
            var pitch = -Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)) * Mathf.Rad2Deg;
            var original = arm.rotation;
            var up = root.up;
            void Turn(Transform joint, float amount)
            {
                if (joint) joint.rotation = Quaternion.AngleAxis(amount, up) * joint.rotation;
            }
            var body = Mathf.Clamp(yaw * .28f, -18f, 18f) * torso;
            Turn(spine, body * .4f);
            Turn(chest, body * .6f);
            arm.rotation = original;
            var neck = Mathf.Clamp(yaw * .61f, -39f, 39f) * face;
            Turn(neckBone, neck * .42f);
            Turn(head, neck * .58f);
            var right = Quaternion.AngleAxis(body + neck, up) * root.right;
            head.rotation = Quaternion.AngleAxis(Mathf.Clamp(pitch * .55f, -24f, 21f) * face, right) * head.rotation;
        }
    }
}
