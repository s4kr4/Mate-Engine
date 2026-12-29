using System.Collections.Generic;
using UnityEngine;

namespace VRMate
{
    // Head-relative VRM LookAt inputs. Times follow the adopted clips in seconds.
    public static class MotionGaze
    {
        // Start, arrival, release, end, yaw, pitch. Brief fixations leave time for
        // the runtime's EyeGaze smoothing before the head and shoulders catch up.
        private readonly struct Cue
        {
            readonly float start, arrival, release, end;
            readonly Vector2 target;

            public Cue(float start, float arrival, float release, float end, float yaw, float pitch)
            {
                this.start = start;
                this.arrival = arrival;
                this.release = release;
                this.end = end;
                target = new Vector2(yaw, pitch);
            }

            public float Influence(float time)
            {
                return Envelope(time, start, end);
            }

            public Vector2 At(float t)
            {
                if (t <= start || t >= end) return Vector2.zero;
                float u = t < arrival ? Mathf.InverseLerp(start, arrival, t)
                    : t > release ? Mathf.InverseLerp(end, release, t) : 1f;
                return target * Mathf.SmoothStep(0, 1, u);
            }
        }

        private static readonly Cue[] WalkCues = new[] { new Cue(.46f, .72f, 1.26f, 1.84f, 0, -24), new Cue(3.74f, 4.04f, 4.47f, 4.96f, 0, -17) };

        private static readonly Dictionary<string, Cue[]> Cues = new Dictionary<string, Cue[]>(MotionFiles.NameComparer)
        {
            ["Idle/idle_fringe"] = new[] { new Cue(.8f, 1.24f, 4.82f, 5.25f, 45, 60) },
            ["Idle/idle_breath"] = new[] { new Cue(2.1f, 2.33f, 3.1f, 3.48f, -17, 6), new Cue(7.46f, 7.71f, 8.65f, 9.04f, 22, -9) },
            ["Idle/idle_sway"] = new[] { new Cue(.63f, .88f, 1.4f, 2.12f, -26, 4), new Cue(3.2f, 3.5f, 4.16f, 4.86f, 24, -6), new Cue(7.9f, 8.15f, 8.69f, 9.14f, 17, 3) },
            ["Idle/idle_stretch"] = new[] { new Cue(.86f, 1.19f, 1.68f, 2.16f, 0, -27), new Cue(2.04f, 2.7f, 5.91f, 7.2f, -9, 46), new Cue(7.6f, 8.03f, 8.84f, 10, 6, -26) },
            ["Idle/idle_shoulders"] = new[] { new Cue(.63f, .96f, 1.78f, 2.45f, 26, -23), new Cue(4.12f, 4.46f, 5.24f, 6.14f, -33, -20), new Cue(6.41f, 6.86f, 7.44f, 8.26f, 14, 18) },
            ["Idle/idle_balance"] = new[] { new Cue(.38f, .67f, 1.6f, 2.69f, -29, -9), new Cue(5.1f, 5.34f, 6.6f, 7.86f, 33, 7), new Cue(10.16f, 10.4f, 11.26f, 11.89f, -16, 4) },
            ["Talk/talk_calm"] = new[] { new Cue(.71f, .92f, 1.11f, 1.73f, 0, 15), new Cue(3.09f, 3.29f, 3.92f, 4.29f, -32, 12), new Cue(5.13f, 5.34f, 5.67f, 6.06f, 3, 16) },
            ["Think/think_lean"] = new[] { new Cue(.92f, 1.24f, 2.41f, 2.73f, 16, -14), new Cue(3.8f, 4.09f, 4.81f, 5.17f, -32, -20), new Cue(5.52f, 5.8f, 6.55f, 7.13f, 9, -7) },
            ["Walk/walk"] = WalkCues,
            ["greet_a"] = new[] { new Cue(.02f, .39f, 1.91f, 2.94f, 0, -46) },
            ["greet_b"] = new[] { new Cue(.24f, .62f, 2.18f, 2.99f, 0, -55) },
            ["joy_a"] = new[] { new Cue(.03f, .24f, .36f, .62f, 0, -23), new Cue(.59f, .78f, .93f, 1.22f, 3, 31), new Cue(1.26f, 1.44f, 1.59f, 1.97f, -4, 24) },
            ["joy_b"] = new[] { new Cue(.02f, .15f, .26f, .46f, 0, -21), new Cue(.32f, .55f, 1.22f, 1.81f, 6, 49), new Cue(2.53f, 2.8f, 3.03f, 3.37f, 0, -15) },
            ["nod_a"] = new[] { new Cue(.18f, .46f, .55f, 1.09f, 0, 59) },
            ["nod_b"] = new[] { new Cue(.13f, .38f, .45f, .74f, 0, 43), new Cue(.78f, 1.05f, 1.14f, 1.62f, 0, 34) },
            ["curious_a"] = new[] { new Cue(.05f, .25f, .86f, 1.33f, -35, 39) },
            ["curious_b"] = new[] { new Cue(.02f, .24f, .71f, 1.21f, 32, 29), new Cue(1.12f, 1.45f, 2.09f, 2.54f, -37, 32) },
            ["disagree_a"] = new[] { new Cue(.02f, .35f, .47f, .71f, 39, 4), new Cue(.67f, .93f, 1, 1.28f, -39, 6), new Cue(1.26f, 1.51f, 1.6f, 2.09f, 28, 3) },
            ["disagree_b"] = new[] { new Cue(0, .24f, .3f, .46f, -29, 3), new Cue(.45f, .6f, .67f, .83f, 29, 4), new Cue(.81f, .94f, 1.02f, 1.17f, -26, 3), new Cue(1.15f, 1.3f, 1.37f, 1.75f, 21, 3) }
        };

        private static readonly Vector3[] Keys =
        {
            new Vector3(0.70f, 0, 0), new Vector3(0.84f, -68, 9),
            new Vector3(1.12f, -64, 10), new Vector3(2.35f, -9, 3),
            new Vector3(3.52f, -6, 2), new Vector3(3.69f, 74, -15),
            new Vector3(4.02f, 71, -13), new Vector3(5.65f, 10, 3),
            new Vector3(6.72f, 6, 1), new Vector3(6.91f, -58, -5),
            new Vector3(7.16f, -52, -4), new Vector3(8.43f, 0, 0),
            new Vector3(8.86f, 0, 0), new Vector3(9.02f, -47, 13),
            new Vector3(9.29f, -42, 10), new Vector3(9.88f, -4, 2),
            new Vector3(10.08f, 23, 0), new Vector3(11.23f, 0, 0)
        };

        private static Vector2 LookAround(float time)
        {
            for (int i = 1; i < Keys.Length; i++)
            {
                var a = Keys[i - 1];
                var b = Keys[i];
                if (time < b.x)
                {
                    float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a.x, b.x, time));
                    return new Vector2(Mathf.Lerp(a.y, b.y, u), Mathf.Lerp(a.z, b.z, u));
                }
            }
            return Vector2.zero;
        }

        private static float Envelope(float t, float start, float end)
        {
            float u = Mathf.Min((t - start + .22f) / .22f, (end + .32f - t) / .32f);
            return Mathf.SmoothStep(0f, 1f, u);
        }

        // xy: weighted VRM yaw/pitch, z: eye influence, w: suppression of head/spine tracking.
        // Quiet micro-glances should not pull the whole head off the cursor.
        public static Vector4 Sample(string name, float time, float weight)
        {
            if (string.IsNullOrEmpty(name) || !(weight > 0f) || !(time >= 0f)) return Vector4.zero;
            float influence = 0f;
            Vector2 target;
            bool turn;
            if (MotionFiles.NameComparer.Equals(name, "Idle/idle_look"))
            {
                target = LookAround(time);
                influence = Envelope(time, .7f, 11.23f);
                turn = true;
            }
            else
            {
                if (!Cues.TryGetValue(name, out var cues)) return Vector4.zero;
                bool thinking = MotionFiles.NameComparer.Equals(name, "Think/think_lean");
                target = thinking ? new Vector2(25f, 85f) : Vector2.zero;
                foreach (var cue in cues)
                {
                    target += cue.At(time);
                    influence = Mathf.Max(influence, cue.Influence(time));
                }
                turn = thinking || name.IndexOf('/') < 0 ||
                       MotionFiles.NameComparer.Equals(name, "Idle/idle_stretch") ||
                       MotionFiles.NameComparer.Equals(name, "Idle/idle_fringe");
            }

            float amount = influence * Mathf.Clamp01(weight);
            return new Vector4(target.x, target.y, 1f, turn ? 1f : 0f) * amount;
        }

        // Players submit successful pose copies in LateUpdate order. An unselected upper
        // layer also masks the gaze of the animation underneath it.
        private static int frame = -1;
        private static Animator owner;
        private static Vector4 normal;
        private static Vector4 thinking;

        internal static void Submit(Animator animator, string name, float time, float weight)
        {
            if (frame != Time.frameCount || owner != animator)
            {
                frame = Time.frameCount;
                owner = animator;
                normal = thinking = Vector4.zero;
            }
            normal *= 1f - Mathf.Clamp01(weight);
            thinking *= 1f - Mathf.Clamp01(weight);
            if (MotionFiles.NameComparer.Equals(name, "Think/think_lean"))
                thinking += Sample(name, time, weight);
            else
                normal += Sample(name, time, weight);
        }

        internal static Vector4 Current(Animator animator, bool fixedGaze, bool explicitTarget)
        {
            var pointing = PointPlayer.Instance;
            if (pointing != null)
            {
                float weight = pointing.TrackingSuppression(animator);
                if (weight > 0f) return new Vector4(0f, 0f, weight, weight);
            }
            if (frame != Time.frameCount || owner != animator) return Vector4.zero;
            if (fixedGaze) return thinking;
            if (explicitTarget || (pointing != null && pointing.IsPointing)) return Vector4.zero;
            return normal;
        }
    }
}
