using System;

namespace VRMate
{
    /// <summary>Blends humanoid muscle values with one weight for the upper body and another for the rest.</summary>
    public static class PoseBlend
    {
        /// <summary>
        /// Moves target toward source in place: muscle i by upperWeight where upper[i] is true, by
        /// lowerWeight otherwise (also past the end of upper). Only the first min(target, source) muscles
        /// change. Weights are clamped to 0..1; a muscle at weight 0 keeps its value exactly, so the part of
        /// the body the clip does not reach stays bit for bit with whatever posed it.
        /// </summary>
        public static void Blend(float[] target, float[] source, bool[] upper, float upperWeight, float lowerWeight)
        {
            upperWeight = Clamp01(upperWeight);
            lowerWeight = Clamp01(lowerWeight);
            var count = Math.Min(target.Length, source.Length);
            for (var i = 0; i < count; i++)
            {
                var weight = i < upper.Length && upper[i] ? upperWeight : lowerWeight;
                if (weight > 0f)
                {
                    // The same expression as Mathf.Lerp, so equal weights give the whole-body blend's values.
                    target[i] = target[i] + (source[i] - target[i]) * weight;
                }
            }
        }

        private static float Clamp01(float value)
        {
            return value > 1f ? 1f : (value > 0f ? value : 0f);
        }
    }
}
