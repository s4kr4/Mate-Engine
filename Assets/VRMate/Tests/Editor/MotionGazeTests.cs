using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    public class MotionGazeTests
    {
        // Runtime components are in Assembly-CSharp.
        private static Type Runtime => Type.GetType("VRMate.MotionGaze, Assembly-CSharp", true);

        private static Vector4 Sample(string clip, float time, float weight = 1f)
        {
            return (Vector4)Runtime.GetMethod("Sample").Invoke(null, new object[] { clip, time, weight });
        }

        [Test]
        public void FringeLooksUpRightAndSuppressesTrackingThroughAllThreeTouches()
        {
            const string clip = "Idle/idle_fringe";
            Assert.That(Sample(clip, .25f), Is.EqualTo(Vector4.zero));
            // The eyes lead slightly and are still moving as the hand rises.
            var beforeLift = Sample(clip, .94f).y;
            Assert.That(beforeLift, Is.InRange(1f, 59f));
            Assert.That(Sample(clip, 1.1f).y, Is.InRange(beforeLift + 1f, 59f));
            foreach (float t in new[] { 1.3f, 2.3f, 2.7f, 3.55f, 4.45f, 4.8f })
                Assert.That(Sample(clip, t), Is.EqualTo(new Vector4(45, 60, 1, 1)));
            Assert.That(Sample(clip, 5.7f), Is.EqualTo(Vector4.zero));
        }

        [TestCase("Idle/idle_fringe", 2.7f)]
        [TestCase("Idle/idle_breath", 2.5f)]
        [TestCase("Idle/idle_sway", 1f)]
        [TestCase("Idle/idle_stretch", 4f)]
        [TestCase("Idle/idle_shoulders", 1.5f)]
        [TestCase("Idle/idle_look", .9f)]
        [TestCase("Idle/idle_balance", 1f)]
        [TestCase("Talk/talk_calm", 3.5f)]
        [TestCase("Think/think_lean", 2f)]
        [TestCase("Walk/walk", 1f)]
        [TestCase("nod_a", .5f)]
        [TestCase("nod_b", .42f)]
        [TestCase("disagree_a", .4f)]
        [TestCase("disagree_b", .25f)]
        [TestCase("curious_a", .4f)]
        [TestCase("curious_b", .4f)]
        [TestCase("joy_a", .8f)]
        [TestCase("joy_b", .7f)]
        [TestCase("greet_a", 1f)]
        [TestCase("greet_b", 1f)]
        public void SelectedClipDrivesEyesOnlyAtItsOwnWeight(string clip, float time)
        {
            var full = Sample(clip, time);
            Assert.That(full.z, Is.EqualTo(1f).Within(.001f));
            Assert.That(Math.Abs(full.x) + Math.Abs(full.y), Is.GreaterThan(10));
            Assert.That(Sample(clip, time, .5f), Is.EqualTo(full * .5f));
            Assert.That(Sample(clip, time, 0), Is.EqualTo(Vector4.zero));
        }

        [Test]
        public void ExcludedClipsAndUnknownNamesLeaveTrackingAlone()
        {
            foreach (var clip in new[] { "hi_a", "hi_b", "wave_a", "wave_b", "explain_a", "explain_b",
                "Talk/talk_explain", "Point/left", "Point/right", "Idle/custom", "Talk/idle_look" })
            {
                for (int i = 0; i < 120; i++)
                    Assert.That(Sample(clip, i / 10f), Is.EqualTo(Vector4.zero), clip);
            }
        }

        [Test]
        public void UpperLayersMaskIdleAndExplicitTargetsWin()
        {
            var go = new GameObject("gaze test");
            var animator = go.AddComponent<Animator>();
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            void Submit(string name, float time, float weight) =>
                Runtime.GetMethod("Submit", flags).Invoke(null, new object[] { animator, name, time, weight });
            Vector4 Read(bool thinking = false, bool explicitTarget = false) =>
                (Vector4)Runtime.GetMethod("Current", flags).Invoke(null, new object[] { animator, thinking, explicitTarget });
            try
            {
                Submit("Idle/idle_look", .9f, 1f);
                Assert.That(Read().w, Is.EqualTo(1));
                Assert.That(Read(false, true), Is.EqualTo(Vector4.zero));
                Assert.That(Read(true), Is.EqualTo(Vector4.zero));
                Submit("wave_a", .5f, .5f);
                Assert.That(Read().z, Is.EqualTo(.5f));
                Submit("wave_a", .5f, 1f);
                Assert.That(Read(), Is.EqualTo(Vector4.zero));
                Submit("Think/think_lean", 2f, 1f);
                Assert.That(Read().z, Is.Zero);
                Assert.That(Read(true).x, Is.EqualTo(41f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void GazeLeadsTheTurnAndReleasesTheCursor()
        {
            const string look = "Idle/idle_look";
            Assert.That(Sample(look, 0), Is.EqualTo(Vector4.zero));
            Assert.That(Sample(look, .6f).z, Is.InRange(.01f, .99f));
            Assert.That(Sample(look, .9f).x, Is.LessThan(-60));
            Assert.That(Sample(look, 3.9f).x, Is.GreaterThan(60));
            Assert.That(Sample(look, 11.4f).z, Is.InRange(.01f, .99f));
            Assert.That(Sample(look, 12), Is.EqualTo(Vector4.zero));
            Assert.That(Sample("Idle/idle_breath", 5f), Is.EqualTo(Vector4.zero));
            Assert.That(Sample("Think/think_lean", 2f).x, Is.EqualTo(41f));
        }
    }
}
