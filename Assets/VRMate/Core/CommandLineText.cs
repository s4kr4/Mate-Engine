using System;
using System.Collections.Generic;
using System.Text;

namespace VRMate
{
    /// <summary>
    /// Turns separate arguments back into one Windows command line. Splitting the result the way
    /// CommandLineToArgvW does gives back the same arguments, in the same order and with the same content.
    /// </summary>
    public static class CommandLineText
    {
        private static readonly char[] NeedQuotes = { ' ', '\t', '"' };

        /// <summary>
        /// The arguments separated by single spaces; empty when there are none. An argument that is empty or
        /// holds a space, a tab or a quote is put in quotes, and backslashes are doubled only where they come
        /// before a quote. Throws ArgumentNullException when args is null and ArgumentException when an
        /// element is null.
        /// </summary>
        public static string Join(IReadOnlyList<string> args)
        {
            if (args == null)
            {
                throw new ArgumentNullException(nameof(args));
            }

            var builder = new StringBuilder();
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                if (arg == null)
                {
                    throw new ArgumentException("element " + i + " is null", nameof(args));
                }

                if (i > 0)
                {
                    builder.Append(' ');
                }

                AppendArgument(builder, arg);
            }

            return builder.ToString();
        }

        private static void AppendArgument(StringBuilder builder, string arg)
        {
            // Only spaces and tabs separate arguments, so other characters, line breaks included, need no
            // quotes. Doubled quotes ("") are not used: the C runtime and CommandLineToArgvW read them
            // differently.
            if (arg.Length > 0 && arg.IndexOfAny(NeedQuotes) < 0)
            {
                // Without quotes, a backslash is special only before a quote, and there is none.
                builder.Append(arg);
                return;
            }

            builder.Append('"');
            var backslashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == '"')
                {
                    // 2n backslashes before a quote stand for n backslashes, and one more makes the quote literal.
                    builder.Append('\\', backslashes * 2 + 1).Append('"');
                }
                else
                {
                    builder.Append('\\', backslashes).Append(c);
                }

                backslashes = 0;
            }

            // The closing quote must not be escaped by the trailing backslashes.
            builder.Append('\\', backslashes * 2).Append('"');
        }
    }
}
