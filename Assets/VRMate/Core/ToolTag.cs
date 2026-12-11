using System;

namespace VRMate
{
    /// <summary>One tag shown under a reply's text: the text it shows and whether the tool succeeded.</summary>
    public sealed class ToolTag : IEquatable<ToolTag>
    {
        public ToolTag(string label, bool ok)
        {
            Label = label;
            Ok = ok;
        }

        /// <summary>The text the tag shows, as given (null and empty included).</summary>
        public string Label { get; }

        /// <summary>False for a tool that returned a failure.</summary>
        public bool Ok { get; }

        /// <summary>Equal when the labels are ordinally equal (two nulls included) and Ok is the same.</summary>
        public bool Equals(ToolTag other)
        {
            return !ReferenceEquals(other, null) && Ok == other.Ok && string.Equals(Label, other.Label, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as ToolTag);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((Label == null ? 0 : StringComparer.Ordinal.GetHashCode(Label)) * 397) ^ Ok.GetHashCode();
            }
        }
    }
}
