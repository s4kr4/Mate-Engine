using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_STANDALONE_WIN
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Kirurobo;
using Debug = UnityEngine.Debug;
#endif

namespace VRMate
{
    /// <summary>
    /// Keeps where the brain asked the avatar to look and, every frame, turns it into the screen point
    /// upstream's AvatarMouseTracking follows (LookPoint decides the point; this component gathers the
    /// cursor, the head's screen position and the window rectangles). For the cursor it writes null, so
    /// upstream's tracking runs exactly as it does without VRMate. A point also drives the tracking while
    /// upstream's mouse tracking setting is off; after the last point, the head's own point is written for
    /// LookPoint.ReleaseSeconds so the body eases back instead of jumping (LookPoint.Decide). A target that
    /// was never other than the cursor leaves null written, whatever the setting. The windows are listed at most
    /// WindowListsPerSecond times a second and only while the avatar looks or points (PointPlayer, through
    /// TryGetWindowPoint) at a window; both share that one listing and its schedule. Only their rectangles
    /// are kept, never their titles. In the editor, without a VRM 1.0 avatar or without a camera, the
    /// avatar follows the cursor. While SpeechPlayer is thinking, it also fixes the eyes up and to the avatar's
    /// right, seen from the head (AvatarMouseTracking.FixedGaze), for a VRM 1.0 avatar only; the point is kept meanwhile.
    /// </summary>
    // After the components that pose the body in LateUpdate (IdlePlayer -60, WalkPlayer -55, MotionPlayer
    // -50), so the head is read where this frame shows it; before AvatarMouseTracking (LateUpdate, order 0),
    // which reads the point in the same frame.
    [DefaultExecutionOrder(-40)]
    [DisallowMultipleComponent]
    public class LookTarget : MonoBehaviour
    {
        // Windows move rarely next to a frame, and the head eases toward the point anyway.
        private const float WindowListsPerSecond = 4f;

        // Where the eyes turn while thinking, seen from the head (AvatarMouseTracking.FixedGaze): up and to the
        // avatar's right, the side of the hand at the chin. Mostly up and only a little to the side: the irises nearly
        // fill the eye opening top to bottom, so the lids hide much of an upward turn and a wide sideways one would
        // drown it out. The model's eye range maps 90 degrees to 12 to the side and 12 up, so the pupils come out at
        // about 3 degrees right and 11 up within the eye, however the thinking motion turns or tilts the head.
        // Just short of the full 90 up (about 11 of the model's 12 degrees); whether to use all of it is up to how it
        // looks in the app.
        // Design: VRMate docs/design/avatar.md (LookTarget) and decisions.md.
        private const float ThinkingGazeYaw = 25f;
        private const float ThinkingGazePitch = 85f;
        private static readonly Vector2 ThinkingGaze = new Vector2(ThinkingGazeYaw, ThinkingGazePitch);

        // Only the few fixed kinds (resolve, list, client): never runs out of keys.
        private readonly WarnOnce warnings = new WarnOnce();
        private readonly AvatarWatch avatar = new AvatarWatch();
        private readonly List<WindowCandidate> candidates = new List<WindowCandidate>(LookPoint.MaxWindowCandidates);

        private LookTargetKind target = LookTargetKind.Cursor;
        private Transform head;

        // The avatar's tracking, whose setting SaveLoadHandler may change at any time; null counts as on.
        private AvatarMouseTracking tracking;

        // Time.unscaledTime of the last frame a point was written; null until then and after an avatar change.
        private float? lastPointTime;

        // The window picked at the last listing; kept between listings, dropped when looking elsewhere.
        private DesktopRect? window;
        private float nextWindowListTime;

        // Time.frameCount of the last TryGetWindowPoint call; the window is kept while it is recent.
        private int windowPointFrame = int.MinValue;

        public static LookTarget Instance { get; private set; }

        public void Set(LookTargetKind value)
        {
            // The listing schedule is kept on purpose: the brain's messages must not be able to list the windows
            // more often than WindowListsPerSecond. A switch to a window waits at most one interval meanwhile.
            target = value;
            if (!NeedsWindow())
            {
                // A rectangle from an earlier look may be long out of date by the next look at a window.
                window = null;
            }
        }

        /// <summary>
        /// The center of the window the avatar would look at, in Unity's screen coordinates, listing the windows
        /// on the same schedule as looking does. False in the editor, before the first listing, without a fitting
        /// window, or when the avatar's client area or the screen size is unusable. Called every frame it points
        /// at a window: that keeps the picked window from being dropped while the avatar looks elsewhere.
        /// </summary>
        public bool TryGetWindowPoint(out Vector2 point)
        {
            point = default(Vector2);
            windowPointFrame = Time.frameCount;

            var client = ReadClient();
            if (!client.HasValue)
            {
                return false;
            }

            RefreshWindow();
            if (!window.HasValue)
            {
                return false;
            }

            // Resolve falls back to the cursor when the client area or the screen size is unusable; a NaN
            // cursor makes that fallback recognisable, so the arm never points at the cursor by mistake.
            var nowhere = new ScreenPoint(double.NaN, double.NaN);
            var resolved = LookPoint.Resolve(LookTargetKind.Window, nowhere, nowhere, window, client, Screen.width, Screen.height);
            if (double.IsNaN(resolved.X) || double.IsNaN(resolved.Y))
            {
                return false;
            }

            point = new Vector2((float)resolved.X, (float)resolved.Y);
            return true;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
        }

        private void LateUpdate()
        {
            if (avatar.Refresh())
            {
                SetAvatar(avatar.Animator);
            }

            if (!NeedsWindow())
            {
                // Pointing at a window has ended (Set already dropped it for looks).
                window = null;
            }

            Vector3? point = null;
            Vector3? headPoint = null;
            try
            {
                point = FindPoint();

                // Only a release can use it, and a release only follows a written point.
                if (point == null && lastPointTime.HasValue)
                {
                    headPoint = FindHeadPoint();
                }
            }
            catch (Exception e)
            {
                Warn("resolve", "cannot find where to look; the avatar follows the cursor: " + e.GetType().Name + ": " + e.Message);
            }

            // Read every frame: the settings menu may switch it at any time, a release included.
            var trackingEnabled = tracking == null || tracking.enableMouseTracking;
            double? secondsSincePoint = lastPointTime.HasValue ? Time.unscaledTime - lastPointTime.Value : (double?)null;
            switch (LookPoint.Decide(point.HasValue, headPoint.HasValue, trackingEnabled, secondsSincePoint))
            {
                case LookWrite.Point:
                    lastPointTime = Time.unscaledTime;
                    AvatarMouseTracking.TargetScreenPoint = point;
                    break;
                case LookWrite.Head:
                    AvatarMouseTracking.TargetScreenPoint = headPoint;
                    break;
                default:
                    AvatarMouseTracking.TargetScreenPoint = null;
                    break;
            }

            // Thinking fixes the eyes on top of the look above, which is kept as it is: once thinking ends, the
            // avatar eases back to it. Only for a VRM 1.0 avatar, like the look.
            var speech = SpeechPlayer.Instance;
            AvatarMouseTracking.FixedGaze = speech != null && speech.IsThinking && head != null ? ThinkingGaze : (Vector2?)null;
        }

        private void OnDisable()
        {
            AvatarMouseTracking.TargetScreenPoint = null;
            AvatarMouseTracking.FixedGaze = null;
        }

        private void OnDestroy()
        {
            AvatarMouseTracking.TargetScreenPoint = null;
            AvatarMouseTracking.FixedGaze = null;
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void SetAvatar(Animator found)
        {
            // VRM 0.x is out of scope and keeps upstream's tracking of the cursor.
            head = AvatarState.IsVrm10Humanoid(found) ? found.GetBoneTransform(HumanBodyBones.Head) : null;

            // RequireComponent(typeof(Animator)) puts it on the Animator's GameObject.
            tracking = head != null ? found.GetComponent<AvatarMouseTracking>() : null;

            // A point written for the previous avatar is not this one's to release.
            lastPointTime = null;
        }

        /// <summary>The head's screen point, or null without an avatar, a camera or a head in front of it.</summary>
        private Vector3? FindHeadPoint()
        {
            if (head == null)
            {
                return null;
            }

            var view = Camera.main;
            ScreenPoint headPoint;
            if (view == null || !TryGetHeadPoint(view, out headPoint))
            {
                return null;
            }

            return new Vector3((float)headPoint.X, (float)headPoint.Y, 0f);
        }

        private bool TryGetHeadPoint(Camera view, out ScreenPoint headPoint)
        {
            headPoint = default(ScreenPoint);
            var onScreen = view.WorldToScreenPoint(head.position);
            if (!(onScreen.z > 0f))
            {
                // Behind the camera the projection flips; looking there would turn the head away.
                return false;
            }

            headPoint = new ScreenPoint(onScreen.x, onScreen.y);
            return true;
        }

        /// <summary>Null for the cursor and whenever the target's point cannot be found (Decide then picks what to write).</summary>
        private Vector3? FindPoint()
        {
            if (target == LookTargetKind.Cursor || head == null)
            {
                return null;
            }

            var view = Camera.main;
            if (view == null)
            {
                return null;
            }

            var mouse = Input.mousePosition;
            var cursor = new ScreenPoint(mouse.x, mouse.y);
            var headPoint = cursor;
            DesktopRect? client = null;
            if (target == LookTargetKind.User && !TryGetHeadPoint(view, out headPoint))
            {
                return null;
            }
            else if (target == LookTargetKind.Window)
            {
                client = ReadClient();
                if (!client.HasValue)
                {
                    return null;
                }

                RefreshWindow();
                if (!window.HasValue)
                {
                    return null;
                }
            }

            var resolved = LookPoint.Resolve(target, cursor, headPoint, window, client, Screen.width, Screen.height);
            return new Vector3((float)resolved.X, (float)resolved.Y, 0f);
        }

        /// <summary>
        /// The avatar's client area in desktop coordinates, or null. Not in the editor (as WalkPlayer): there
        /// the Game view is not the whole window, so a point measured from the window would be off.
        /// </summary>
        private DesktopRect? ReadClient()
        {
            if (Application.isEditor)
            {
                return null;
            }

            DesktopRect? client = null;
            try
            {
                client = Desktop.ReadClient();
            }
            catch (Exception e)
            {
                Warn("client", "cannot read the avatar window's position; looking at windows follows the cursor: " + e.GetType().Name + ": " + e.Message);
            }

            return client;
        }

        private void RefreshWindow()
        {
            if (Time.unscaledTime < nextWindowListTime)
            {
                return;
            }

            nextWindowListTime = Time.unscaledTime + 1f / WindowListsPerSecond;
            window = null;
            try
            {
                Desktop.ListWindows(candidates);
                DesktopRect picked;
                if (LookPoint.TryPickWindow(candidates, out picked))
                {
                    window = picked;
                }
            }
            catch (Exception e)
            {
                Warn("list", "cannot list the windows; looking at windows follows the cursor: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                candidates.Clear();
            }
        }

        /// <summary>
        /// Looking at a window, or pointing at one this frame or the last. The last frame counts because Set runs
        /// in Update, before PointPlayer asks again in this frame's LateUpdate.
        /// </summary>
        private bool NeedsWindow()
        {
            return target == LookTargetKind.Window || windowPointFrame >= Time.frameCount - 1;
        }

        private void Warn(string key, string message)
        {
            if (warnings.ShouldWarn(key))
            {
                Debug.LogWarning("[VRMate] " + message);
            }
        }

#if UNITY_STANDALONE_WIN
        /// <summary>
        /// The WinAPI side, in its desktop coordinates (top-left origin). The window conditions copy those
        /// upstream's AvatarWindowHandler uses for the windows it may sit on (UpdateCachedWindows and the
        /// private IsSameProcessWindow, IsEffectivelyTransparentWindow, IsLikelyUniWindowMascot,
        /// IsSitEligibleWindow and IsCloaked, with the main scene's settings); the size limits are in LookPoint.
        /// Upstream keeps the taskbars apart to sit on them; here they count as part of the shell.
        /// </summary>
        private static class Desktop
        {
            private const int DwmwaCloaked = 14;
            private const uint GaRoot = 2;
            private const int GwlStyle = -16;
            private const int GwlExStyle = -20;
            private const long WsCaption = 0x00C00000;
            private const long WsExLayered = 0x00080000;
            private const long WsExTransparent = 0x00000020;
            private const long WsExToolWindow = 0x00000080;
            private const long WsExNoActivate = 0x08000000;
            private const uint LwaColorKey = 0x00000001;
            private const uint LwaAlpha = 0x00000002;

            // AvatarWindowHandler.layeredAlphaIgnoreBelow in the main scene (ignoreLayered* are all on there).
            private const byte LayeredAlphaIgnoreBelow = 230;

            // Class names are at most 256 characters. Used only to decide the flags, then cleared.
            private static readonly StringBuilder className = new StringBuilder(256);

            // A static method kept in a static field: the delegate must outlive every EnumWindows call,
            // and only a static callback can be marshalled under IL2CPP.
            private static readonly WinApi.EnumWindowsDelegate Callback = OnWindow;

            private static uint ownProcess;
            private static IntPtr ownWindow;

            // Set only while EnumWindows runs; it calls back on this thread before it returns.
            private static List<WindowCandidate> listing;
            private static Exception callbackError;

            /// <summary>Front to back, at most LookPoint.MaxWindowCandidates visible windows.</summary>
            public static void ListWindows(List<WindowCandidate> into)
            {
                if (ownProcess == 0)
                {
                    using (var process = Process.GetCurrentProcess())
                    {
                        ownProcess = (uint)process.Id;
                    }
                }

                listing = into;
                callbackError = null;
                try
                {
                    // False also when the callback stopped early; that is not an error.
                    WinApi.EnumWindows(Callback, IntPtr.Zero);
                }
                finally
                {
                    listing = null;
                }

                if (callbackError != null)
                {
                    throw new InvalidOperationException("reading a window failed", callbackError);
                }
            }

            /// <summary>Null when the avatar's window is not there (yet) or cannot be read.</summary>
            public static DesktopRect? ReadClient()
            {
                if (ownWindow == IntPtr.Zero || !WinApi.IsWindow(ownWindow))
                {
                    // MainWindowHandle searches the process's windows; it is only asked again when the window changes.
                    using (var process = Process.GetCurrentProcess())
                    {
                        ownWindow = process.MainWindowHandle;
                    }

                    if (ownWindow == IntPtr.Zero)
                    {
                        return null;
                    }
                }

                WinApi.RECT client;
                if (!WinApi.GetClientRect(ownWindow, out client))
                {
                    return null;
                }

                var origin = new WinApi.POINT();
                if (!ClientToScreen(ownWindow, ref origin))
                {
                    return null;
                }

                long right = (long)origin.x + client.right;
                long bottom = (long)origin.y + client.bottom;
                if (right > int.MaxValue || bottom > int.MaxValue)
                {
                    return null;
                }

                return new DesktopRect(origin.x, origin.y, (int)right, (int)bottom);
            }

            [AOT.MonoPInvokeCallback(typeof(WinApi.EnumWindowsDelegate))]
            private static bool OnWindow(IntPtr hWnd, IntPtr lParam)
            {
                // An exception must not unwind through the native EnumWindows.
                try
                {
                    // An invisible window is never picked; leaving it out lets the limit reach the visible
                    // windows behind the many invisible ones every desktop has.
                    if (listing == null || !WinApi.IsWindowVisible(hWnd))
                    {
                        return listing != null;
                    }

                    listing.Add(Describe(hWnd));
                    return listing.Count < LookPoint.MaxWindowCandidates;
                }
                catch (Exception e)
                {
                    callbackError = e;
                    return false;
                }
            }

            /// <summary>
            /// Cheap checks first. Once one condition fails the window can never be picked, so the later (more
            /// costly) checks are skipped and their flags left false.
            /// </summary>
            private static WindowCandidate Describe(IntPtr hWnd)
            {
                // A window closed while listing reads as an empty rectangle, which is never picked.
                WinApi.RECT r;
                var rect = WinApi.GetWindowRect(hWnd, out r) ? new DesktopRect(r.left, r.top, r.right, r.bottom) : default(DesktopRect);

                // IsSameProcessWindow.
                uint process;
                GetWindowThreadProcessId(hWnd, out process);
                if (process == ownProcess)
                {
                    // GetWindowTextLength would also send an own window a message.
                    return new WindowCandidate(rect, true, false, false, false, false, true, false, false, false);
                }

                if (WinApi.IsIconic(hWnd))
                {
                    return new WindowCandidate(rect, true, true, false, false, false, false, false, false, false);
                }

                // IsSitEligibleWindow and IsCloaked.
                var isTopLevel = WinApi.GetParent(hWnd) == IntPtr.Zero && WinApi.GetAncestor(hWnd, GaRoot) == hWnd;
                var titleLength = GetWindowTextLength(hWnd);
                var cloaked = 0;
                DwmGetWindowAttribute(hWnd, DwmwaCloaked, out cloaked, sizeof(int));
                if (!isTopLevel || titleLength == 0 || cloaked != 0)
                {
                    return new WindowCandidate(rect, true, false, cloaked != 0, titleLength > 0, isTopLevel, false, false, false, false);
                }

                className.Length = 0;
                try
                {
                    GetClassName(hWnd, className, className.Capacity);
                    if (IsShell(className))
                    {
                        return new WindowCandidate(rect, true, false, false, true, true, false, true, false, false);
                    }

                    var exStyle = GetWindowLongPtr(hWnd, GwlExStyle).ToInt64();
                    var style = GetWindowLongPtr(hWnd, GwlStyle).ToInt64();
                    var layered = (exStyle & WsExLayered) != 0;
                    uint colorKey;
                    byte alpha = 0;
                    uint flags = 0;
                    var hasAttributes = layered && GetLayeredWindowAttributes(hWnd, out colorKey, out alpha, out flags);
                    var isTransparent = IsEffectivelyTransparent(exStyle, style, hasAttributes, alpha, flags, titleLength, className);
                    var isMascot = IsLikelyMascot(exStyle, style, hasAttributes, alpha, flags, titleLength, className);
                    return new WindowCandidate(rect, true, false, false, true, true, false, false, isTransparent, isMascot);
                }
                finally
                {
                    className.Length = 0;
                }
            }

            /// <summary>The class names IsSitEligibleWindow refuses, and the taskbars UpdateCachedWindows keeps apart.</summary>
            private static bool IsShell(StringBuilder cls)
            {
                return Same(cls, "Progman") || Same(cls, "WorkerW") || Same(cls, "DV2ControlHost") || Same(cls, "MsgrIMEWindowClass")
                    || StartsWith(cls, "#") || Contains(cls, "Desktop")
                    || Same(cls, "Shell_TrayWnd") || Same(cls, "Shell_SecondaryTrayWnd");
            }

            /// <summary>IsEffectivelyTransparentWindow.</summary>
            private static bool IsEffectivelyTransparent(long exStyle, long style, bool hasAttributes, byte alpha, uint flags, int titleLength, StringBuilder cls)
            {
                if ((exStyle & WsExLayered) == 0)
                {
                    return false;
                }

                if ((exStyle & WsExTransparent) != 0 || (exStyle & (WsExToolWindow | WsExNoActivate)) != 0)
                {
                    return true;
                }

                if (hasAttributes && ((flags & LwaColorKey) != 0 || ((flags & LwaAlpha) != 0 && alpha <= LayeredAlphaIgnoreBelow)))
                {
                    return true;
                }

                var hasCaption = (style & WsCaption) != 0;
                return !hasCaption && (titleLength <= 1 || Same(cls, "UnityWndClass") || Same(cls, "UnityGUIView"));
            }

            /// <summary>IsLikelyUniWindowMascot.</summary>
            private static bool IsLikelyMascot(long exStyle, long style, bool hasAttributes, byte alpha, uint flags, int titleLength, StringBuilder cls)
            {
                if ((exStyle & WsExLayered) == 0)
                {
                    return false;
                }

                var toolOrNoActivate = (exStyle & (WsExToolWindow | WsExNoActivate)) != 0;
                var clickThrough = (exStyle & WsExTransparent) != 0;
                var translucent = hasAttributes && (((flags & LwaAlpha) != 0 && alpha < 255) || (flags & LwaColorKey) != 0);
                if (!(toolOrNoActivate || clickThrough || translucent))
                {
                    return false;
                }

                return ((style & WsCaption) == 0 && titleLength <= 1) || Same(cls, "UnityWndClass");
            }

            // Ordinal comparisons on the buffer, as upstream's SBEq, SBStartsWith and SBContains, so no string is made.
            private static bool Same(StringBuilder sb, string s)
            {
                return sb.Length == s.Length && StartsWith(sb, s);
            }

            private static bool StartsWith(StringBuilder sb, string s)
            {
                if (sb.Length < s.Length)
                {
                    return false;
                }

                for (var i = 0; i < s.Length; i++)
                {
                    if (sb[i] != s[i])
                    {
                        return false;
                    }
                }

                return true;
            }

            private static bool Contains(StringBuilder sb, string s)
            {
                for (var i = 0; i <= sb.Length - s.Length; i++)
                {
                    var j = 0;
                    while (j < s.Length && sb[i + j] == s[j])
                    {
                        j++;
                    }

                    if (j == s.Length)
                    {
                        return true;
                    }
                }

                return false;
            }

            private static IntPtr GetWindowLongPtr(IntPtr hWnd, int index)
            {
                return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, index) : GetWindowLong32(hWnd, index);
            }

            // Kirurobo.WinApi has no declarations for these (its GetWindowThreadProcessId takes a 64-bit id,
            // its GetWindowLong returns a 64-bit value on 32-bit too and its GetClassName is ANSI).
            [DllImport("user32.dll")]
            private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

            [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
            private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

            [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
            private static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint pcrKey, out byte pbAlpha, out uint pdwFlags);

            [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
            private static extern int GetWindowTextLength(IntPtr hWnd);

            [DllImport("dwmapi.dll")]
            private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool ClientToScreen(IntPtr hWnd, ref WinApi.POINT lpPoint);
        }
#else
        /// <summary>No desktop windows to look at outside Windows: looking at a window follows the cursor.</summary>
        private static class Desktop
        {
            public static void ListWindows(List<WindowCandidate> into)
            {
            }

            public static DesktopRect? ReadClient()
            {
                return null;
            }
        }
#endif
    }
}
