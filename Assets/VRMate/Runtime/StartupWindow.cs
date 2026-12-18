#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VRMate
{
    internal static class StartupWindow
    {
        private const int DwmwaCloak = 13;
        private static IntPtr window;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        // Keep the window visible to UniWindowController while excluding it from desktop composition.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void HideFrame()
        {
            var hwnd = IntPtr.Zero;
            while ((hwnd = FindWindowEx(IntPtr.Zero, hwnd, "UnityWndClass", null)) != IntPtr.Zero)
            {
                GetWindowThreadProcessId(hwnd, out uint owner);
                if (owner != GetCurrentProcessId())
                {
                    continue;
                }

                int cloak = 1;
                if (DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloak, sizeof(int)) == 0)
                {
                    window = hwnd;
                }
                return;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static async void RevealAfterPresent()
        {
            if (window == IntPtr.Zero)
            {
                return;
            }

            try
            {
                // UniWindowController applies transparency in Update. Wait for that frame to be presented.
                await Awaitable.EndOfFrameAsync();
                await Awaitable.NextFrameAsync();
            }
            finally
            {
                int cloak = 0;
                DwmSetWindowAttribute(window, DwmwaCloak, ref cloak, sizeof(int));
                window = IntPtr.Zero;
            }
        }
    }
}
#endif
