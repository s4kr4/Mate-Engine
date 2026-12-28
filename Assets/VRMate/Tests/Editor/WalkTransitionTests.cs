using System;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    public class WalkTransitionTests
    {
        private static Type Runtime => Type.GetType("VRMate.WalkTransition, Assembly-CSharp", true);

        [Test]
        public void ThighLoadingAlternatesAndFadesWithWalk()
        {
            float Load(float t, bool right = false, float weight = 1f, string clip = "Walk/walk_8") =>
                (float)Runtime.GetMethod("ThighLoad").Invoke(null, new object[] { clip, t, right, weight });
            Assert.That(Load(.1f), Is.EqualTo(100f).Within(.001f));
            Assert.That(Load(.7f, true), Is.EqualTo(100f).Within(.001f));
            Assert.That(Load(.7f), Is.Zero);
            Assert.That(Load(1.2f, false, .5f), Is.EqualTo(25f).Within(.001f));
            Assert.That(Load(.1f, false, 1f, "Walk/other"), Is.Zero);
            Assert.That(Load(.1f, false, 0f), Is.Zero);
        }

        [TestCase(90f)]
        [TestCase(-90f)]
        public void LeadsThenReturnsWithoutChangingEndpoints(float turn)
        {
            var state = Activator.CreateInstance(Runtime);
            Vector2 Step(float weight) => (Vector2)Runtime.GetMethod("Advance").Invoke(state, new object[] { weight, turn });
            Assert.That(Step(0f), Is.EqualTo(Vector2.zero));
            var start = Step(.5f);
            Assert.That(start.x, Is.EqualTo(.71f).Within(.001f));
            Assert.That(start.y, Is.EqualTo(turn * .22f).Within(.001f));
            Assert.That(Step(1f), Is.EqualTo(Vector2.right));
            var stop = Step(.5f);
            Assert.That(stop.x, Is.EqualTo(.29f).Within(.001f));
            Assert.That(stop.y, Is.EqualTo(-turn * .2f).Within(.001f));
            Assert.That(Step(0f), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void ReversingHalfwayDoesNotSnapTheHead()
        {
            var state = Activator.CreateInstance(Runtime);
            Vector2 Step(float weight) => (Vector2)Runtime.GetMethod("Advance").Invoke(state, new object[] { weight, 90f });
            var a = Step(.5f);
            var b = Step(.499f);
            Assert.That(Mathf.Abs(a.y - b.y), Is.LessThan(.2f));
            Assert.That(Mathf.Abs(a.x - b.x), Is.LessThan(.01f));
            Assert.That(Step(0f), Is.EqualTo(Vector2.zero));
            Assert.That(Step(.5f), Is.EqualTo(a));
        }

        [TestCase(0f, 0f)]
        [TestCase(.5f, .008f)]
        [TestCase(1f, 0f)]
        public void SoleOffsetOnlyDuringTransition(float weight, float expected)
        {
            var offset = Runtime.GetMethod("Lift").Invoke(null, new object[] { weight, -.008f });
            Assert.That((float)offset, Is.EqualTo(expected).Within(.00001f));
        }
    }
}
