using System.Collections.Generic;

namespace VRMate
{
    /// <summary>Where one tag goes: X from the left edge, Y down from the top edge.</summary>
    public struct TagPosition
    {
        public TagPosition(float x, float y)
        {
            X = x;
            Y = y;
        }

        public float X { get; }

        public float Y { get; }
    }

    public sealed class TagFlowResult
    {
        public TagFlowResult(IReadOnlyList<TagPosition> positions, float height)
        {
            Positions = positions;
            Height = height;
        }

        /// <summary>One position per width, in the same order. Never null.</summary>
        public IReadOnlyList<TagPosition> Positions { get; }

        /// <summary>Rows × row height + the gaps between rows; 0 without tags.</summary>
        public float Height { get; }
    }

    /// <summary>
    /// Lays tags out left to right in rows, like words in a line of text.
    /// </summary>
    public static class TagFlow
    {
        /// <summary>
        /// Puts each tag gapX after the one before it, or at the left of the next row (gapY below) when it would reach
        /// past maxWidth. A tag wider than maxWidth gets a row of its own. Widths and a maxWidth that are negative or
        /// not finite count as 0, so the result is always finite.
        /// </summary>
        public static TagFlowResult Layout(IReadOnlyList<float> widths, float maxWidth, float rowHeight, float gapX, float gapY)
        {
            var count = widths == null ? 0 : widths.Count;
            var positions = new TagPosition[count];
            if (count == 0)
            {
                return new TagFlowResult(positions, 0f);
            }

            maxWidth = NonNegative(maxWidth);
            var rows = 1;
            var y = 0f;
            var right = 0f;
            for (var i = 0; i < count; i++)
            {
                var width = NonNegative(widths[i]);
                var x = 0f;
                if (i > 0)
                {
                    x = right + gapX;
                    if (x + width > maxWidth)
                    {
                        rows++;
                        y += rowHeight + gapY;
                        x = 0f;
                    }
                }

                positions[i] = new TagPosition(x, y);
                right = x + width;
            }

            return new TagFlowResult(positions, rows * rowHeight + (rows - 1) * gapY);
        }

        private static float NonNegative(float value)
        {
            // NaN fails the comparison too.
            return value > 0f && !float.IsInfinity(value) ? value : 0f;
        }
    }
}
