using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace VRMate
{
    /// <summary>
    /// Restarts the built app: starts the same exe with the same arguments and quits only once that start
    /// succeeded, so a failed restart leaves the app running instead of making it disappear. The brain is
    /// neither waited for nor stopped: quitting closes its input through BrainLauncher and it exits by
    /// itself, freeing its port well before the new app starts its own brain a few seconds later. Not meant
    /// for the editor, where the exe is the editor itself.
    /// </summary>
    public static class AppRestarter
    {
        /// <summary>True when the new app was started and this one is quitting; false (with a warning) otherwise.</summary>
        public static bool Restart()
        {
            try
            {
                string exe;
                using (var current = Process.GetCurrentProcess())
                {
                    exe = current.MainModule.FileName;
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = CommandLineText.Join(ArgumentsAfterExe()),
                    WorkingDirectory = Path.GetDirectoryName(exe),

                    // ShellExecute does not let the new app inherit handles. Inheriting the brain's input pipe
                    // would keep it open after this app quits, so the old brain would never see the end of its
                    // input and would never exit.
                    UseShellExecute = true,
                };

                // Disposing only releases the handle; the new app keeps running. ShellExecute may also report
                // success without a handle (null), which still means it was started.
                using (Process.Start(startInfo))
                {
                }
            }
            catch (Exception e)
            {
                // A missing exe, or a command line longer than Windows allows.
                Debug.LogWarning("[VRMate] MateEngine is not restarted: " + Describe(e));
                return false;
            }

            Application.Quit();
            return true;
        }

        private static string[] ArgumentsAfterExe()
        {
            var all = Environment.GetCommandLineArgs();
            if (all.Length <= 1)
            {
                return new string[0];
            }

            var rest = new string[all.Length - 1];
            Array.Copy(all, 1, rest, 0, rest.Length);
            return rest;
        }

        /// <summary>The exception type and message on one line.</summary>
        private static string Describe(Exception e)
        {
            var win32 = e as Win32Exception;
            var text = e.GetType().Name + (win32 != null ? " " + win32.NativeErrorCode : string.Empty) + ": " + e.Message;
            var builder = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                // NEL, LINE SEPARATOR and PARAGRAPH SEPARATOR break lines too.
                var lineBreak = c == '\r' || c == '\n' || c == (char)0x0085 || c == (char)0x2028 || c == (char)0x2029;
                builder.Append(lineBreak ? ' ' : c);
            }

            return builder.ToString();
        }
    }
}
