using System;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    public class ToeRollTests
    {
        private static Vector2 Angles(float time, bool right, float weight = 1f, string clip = "Walk/walk_8")
        {
            var type = Type.GetType("VRMate.ToeRoll, Assembly-CSharp", true);
            return (Vector2)type.GetMethod("Angles").Invoke(null, new object[] { clip, time, right, weight });
        }

        [Test]
        public void PushOffMatchesBothSidesAndRepeats()
        {
            var peak = Angles(33f / 45f, false);
            Assert.That(peak.x, Is.EqualTo(10.215f).Within(.02f));
            Assert.That(peak.y, Is.EqualTo(25.557f).Within(.02f));
            Assert.That(Angles(33f / 45f, true), Is.EqualTo(Vector2.zero));
            for (int i = 0; i < 54; i++)
            {
                float t = i / 45f;
                Assert.That(Vector2.Distance(Angles(t, false), Angles(t + .6f, true)), Is.LessThan(.001f));
                Assert.That(Vector2.Distance(Angles(t, false), Angles(t + 1.2f, false)), Is.LessThan(.001f));
            }
        }

        [Test]
        public void FadesWithWalkAndLeavesOtherClipsAlone()
        {
            Assert.That(Angles(.7f, false, .5f), Is.EqualTo(.5f * Angles(.7f, false)));
            Assert.That(Angles(.7f, false, 0f), Is.EqualTo(Vector2.zero));
            Assert.That(Angles(.7f, false, 1f, "Walk/walk_7"), Is.EqualTo(Vector2.zero));
            Assert.That(Angles(.7f, false, 1f, "jog_2"), Is.EqualTo(Vector2.zero));
        }
    }
}
