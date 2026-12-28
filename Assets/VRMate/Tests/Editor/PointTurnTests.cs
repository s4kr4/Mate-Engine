using System;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    public class PointTurnTests
    {
        [TestCase(-1, 1)]
        [TestCase(1, -1)]
        [TestCase(-1, 0)]
        [TestCase(1, 0)]
        public void TurnsTowardFingerWithoutRotatingArm(int side, int elevation)
        {
            var root = new GameObject("avatar").transform;
            try
            {
                root.rotation = Quaternion.Euler(0, 42, 0);
                Transform Joint(Transform parent)
                {
                    var bone = new GameObject().transform;
                    bone.SetParent(parent, false);
                    return bone;
                }
                var spine = Joint(root);
                var chest = Joint(spine);
                var neck = Joint(chest);
                var head = Joint(neck);
                var arm = Joint(chest);
                var before = arm.rotation;
                var aim = new Vector3(side, elevation, .4f).normalized;
                var type = Type.GetType("VRMate.PointTurn, Assembly-CSharp", true);
                type.GetMethod("Apply").Invoke(null, new object[] {
                    root, spine, chest, neck, head, arm, aim, 1f, 1f });
                var facing = root.InverseTransformDirection(head.forward);
                Assert.That(facing.x * side, Is.GreaterThan(.6f));
                float expectedPitch = elevation > 0 ? 23.58f : elevation < 0 ? -21f : 0f;
                Assert.That(Mathf.Asin(facing.y) * Mathf.Rad2Deg, Is.EqualTo(expectedPitch).Within(.05f));
                Assert.That(root.InverseTransformDirection(chest.forward).x * side,
                    Is.InRange(.28f, .32f));
                Assert.That(Quaternion.Angle(before, arm.rotation), Is.LessThan(.05f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }
    }
}
