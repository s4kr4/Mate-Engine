using System.Collections.Generic;
using Kirurobo;
using UnityEngine;
#if UNITY_STANDALONE_WIN
using System;
using System.Diagnostics;
using Debug = UnityEngine.Debug;
#endif

namespace VRMate
{
    /// <summary>
    /// Brings the window back to the size state and the position it had when the app last ran, and saves
    /// the position into settings.json whenever it settles. Upstream saves the size state but restores it
    /// only from AvatarSettingsMenu, which the main scene does not contain, and never saves the position.
    /// WindowPlacement decides where the window goes, RestoreSequence in what order it is written, and
    /// PlacementSaver when to save; this component reads and writes UniWindowController and SaveLoadHandler.
    /// The position is written before the size, a step per frame, and both are read back until they match:
    /// Unity rewrites the size of a window that moves onto a monitor with another scale, so the size is
    /// written once the window is already at the target monitor's scale, and the frame in which Unity
    /// applies the change is not known in advance. Positions and monitor rectangles both come from
    /// UniWindowController, so they share its coordinates; values from the WinAPI (top-left origin) are not
    /// mixed in.
    /// The same rewrite happens while the app runs: Unity scales the size of a window dragged onto a monitor
    /// with another scale by the ratio of the scales, after which the size no longer matches the size state
    /// and no position would be saved. So the scale of the window's monitor is read every frame, and the
    /// size state's size is written back when ScaleChangeResize finds the size to be the size state times
    /// that ratio. A size upstream sets on purpose, such as the whole monitor of the big screen mode, does
    /// not fit the ratio and is left alone. The scale change is remembered for a while, as the size may
    /// change some frames after the scale does. Not in the editor: the Game view is not the whole window.
    /// </summary>
    [DisallowMultipleComponent]
    public class WindowPlacementKeeper : MonoBehaviour
    {
        // How long the window may keep a size other than its size state before that is reported once.
        private const float SizeWarningSeconds = 5f;

        // The window size and position may differ from the requested ones by rounding to whole pixels.
        private const float PixelTolerance = 1f;

        private static WindowPlacementKeeper instance;

        private readonly PlacementSaver saver = new PlacementSaver();
        private readonly ScaleChangeResize scaleChange = new ScaleChangeResize();
        private readonly WarnOnce warnings = new WarnOnce();
        private readonly List<ScreenRect> monitors = new List<ScreenRect>();

        private Phase phase = Phase.WaitingForWindow;
        private UniWindowController controller;
        private RestoreSequence restore;
        private Vector2 targetSize;
        private Vector2 targetPosition;
        private float trackingSince;
        private bool sizeEverMatched;
#if UNITY_STANDALONE_WIN
        private IntPtr ownWindow;
#endif

        private enum Phase
        {
            WaitingForWindow,
            Restoring,
            Tracking,
        }

        private void Awake()
        {
            // A second copy would restore the window again and save the same position twice.
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }

            instance = this;
        }

        private void Update()
        {
            var handler = SaveLoadHandler.Instance;
            if (handler == null || handler.data == null || !FindController())
            {
                return;
            }

            var settings = handler.data;
            switch (phase)
            {
                case Phase.WaitingForWindow:
                    // Before the native window exists, windowSize reads as zero and writes go nowhere.
                    var size = controller.windowSize;
                    if (!(size.x > 0f && size.y > 0f))
                    {
                        return;
                    }

                    BeginRestore(settings, size);
                    phase = Phase.Restoring;
                    StepRestore();
                    return;

                case Phase.Restoring:
                    StepRestore();
                    return;

                default:
                    RewriteSizeAfterScaleChange(settings);
                    var position = controller.windowPosition;
                    if (saver.Tick(Time.unscaledTime, position.x, position.y, SizeMatches(settings)))
                    {
                        Save(handler, position);
                    }

                    return;
            }
        }

        private void OnApplicationQuit()
        {
            var handler = SaveLoadHandler.Instance;
            if (phase != Phase.Tracking || handler == null || handler.data == null || controller == null)
            {
                return;
            }

            var position = controller.windowPosition;
            if (saver.ShouldSaveOnQuit(position.x, position.y, SizeMatches(handler.data)))
            {
                Save(handler, position);
            }
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        private bool FindController()
        {
            if (controller == null)
            {
                // current searches the scene while none is cached; once found it is kept here.
                controller = UniWindowController.current;
            }

            return controller != null;
        }

        // The targets are decided once, from the window as it was before anything is written to it.
        private void BeginRestore(SaveLoadHandler.SettingsData settings, Vector2 size)
        {
            var position = controller.windowPosition;
            Debug.Log("[VRMate] the window started at " + position.x + "," + position.y + " " + size.x + "x" + size.y);

            targetSize = SizeOf(settings.windowSizeState);
            restore = new RestoreSequence(TryFindTargetPosition(settings, out targetPosition));
        }

        // Carries out the one step RestoreSequence asks for this frame, judged on the window as read now.
        private void StepRestore()
        {
            var position = controller.windowPosition;
            var step = restore.Next(SizeIs(targetSize), Within(position, targetPosition));
            switch (step)
            {
                case RestoreStep.SetPosition:
                    controller.windowPosition = targetPosition;
                    return;

                case RestoreStep.SetSize:
                    controller.windowSize = targetSize;
                    return;

                case RestoreStep.Done:
                case RestoreStep.GiveUp:
                    // Giving up adds no warning of its own. SizeMatches reports a size that never matched;
                    // a position that never matched is not reported.
                    if (step == RestoreStep.Done && restore.Rounds >= 2)
                    {
                        Debug.Log("[VRMate] the window was restored in " + restore.Rounds + " rounds");
                    }

                    saver.Begin(position.x, position.y);
                    trackingSince = Time.unscaledTime;
                    phase = Phase.Tracking;
                    return;
            }
        }

        private void RewriteSizeAfterScaleChange(SaveLoadHandler.SettingsData settings)
        {
            float scale;
            if (!TryReadScale(out scale))
            {
                return;
            }

            var size = controller.windowSize;
            var expected = SizeOf(settings.windowSizeState);
            if (scaleChange.Observe(Time.unscaledTime, scale, size.x, size.y, expected.x, expected.y))
            {
                controller.windowSize = expected;
                Debug.Log("[VRMate] the window size was rewritten after the scale changed " + scaleChange.From + " -> " + scaleChange.To);
            }
            else if (scaleChange.Capped && warnings.ShouldWarn("scale"))
            {
                Debug.LogWarning(
                    "[VRMate] the window size keeps changing with the scale; it is rewritten at most "
                    + ScaleChangeResize.MaxRewrites + " times in " + ScaleChangeResize.RewriteWindowSeconds + " s");
            }
        }

#if UNITY_STANDALONE_WIN
        // The scale of the monitor the window is on; false in the editor and while the window cannot be found.
        private bool TryReadScale(out float scale)
        {
            scale = 0f;
            if (Application.isEditor)
            {
                return false;
            }

            try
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
                        return false;
                    }
                }

                scale = MonitorHelper.GetScaleForWindow(ownWindow);
                return true;
            }
            catch (Exception e)
            {
                // Caught so that a failing read leaves the position saving after it running.
                if (warnings.ShouldWarn("scale read"))
                {
                    Debug.LogWarning("[VRMate] cannot read the window's scale; its size is not rewritten after a scale change: " + e.GetType().Name + ": " + e.Message);
                }

                return false;
            }
        }
#else
        // Outside Windows there is no monitor scale to read.
        private bool TryReadScale(out float scale)
        {
            scale = 0f;
            return false;
        }
#endif

        private bool TryFindTargetPosition(SaveLoadHandler.SettingsData settings, out Vector2 target)
        {
            target = Vector2.zero;
            if (!settings.hasWindowPosition)
            {
                return false;
            }

            monitors.Clear();
            var count = UniWindowController.GetMonitorCount();
            for (var i = 0; i < count; i++)
            {
                // A monitor that cannot be read comes back as Rect.zero, which WindowPlacement ignores.
                var rect = UniWindowController.GetMonitorRect(i);
                monitors.Add(new ScreenRect(rect.x, rect.y, rect.width, rect.height));
            }

            var size = SizeOf(settings.windowSizeState);
            float x;
            float y;
            if (!WindowPlacement.TryRestore(settings.windowPositionX, settings.windowPositionY, size.x, size.y, monitors, out x, out y))
            {
                return false;
            }

            target = new Vector2(x, y);
            return true;
        }

        // Also false while the window is stretched over a whole monitor (AvatarBigScreenHandler), so the
        // position it has then is not saved.
        private bool SizeMatches(SaveLoadHandler.SettingsData settings)
        {
            var expected = SizeOf(settings.windowSizeState);
            var actual = controller.windowSize;
            var matches = SizeIs(expected);
            if (matches)
            {
                sizeEverMatched = true;
            }
            else if (!sizeEverMatched
                && Time.unscaledTime - trackingSince >= SizeWarningSeconds
                && warnings.ShouldWarn("size"))
            {
                Debug.LogWarning(
                    "[VRMate] the window size " + actual.x + "x" + actual.y + " has not matched the size state "
                    + settings.windowSizeState + " (" + expected.x + "x" + expected.y + "); the window position is not saved");
            }

            return matches;
        }

        // A plain comparison, so judging the restore leaves the size warning's state alone.
        private bool SizeIs(Vector2 expected)
        {
            return Within(controller.windowSize, expected);
        }

        private static bool Within(Vector2 actual, Vector2 expected)
        {
            return Mathf.Abs(actual.x - expected.x) <= PixelTolerance && Mathf.Abs(actual.y - expected.y) <= PixelTolerance;
        }

        private static void Save(SaveLoadHandler handler, Vector2 position)
        {
            handler.data.hasWindowPosition = true;
            handler.data.windowPositionX = position.x;
            handler.data.windowPositionY = position.y;
            handler.SaveToDisk();
        }

        // The same sizes as SettingsHandlerButtons.CycleWindowSize; a value outside the enum is Normal.
        private static Vector2 SizeOf(SaveLoadHandler.SettingsData.WindowSizeState state)
        {
            switch (state)
            {
                case SaveLoadHandler.SettingsData.WindowSizeState.Big:
                    return new Vector2(2048f, 1536f);
                case SaveLoadHandler.SettingsData.WindowSizeState.Small:
                    return new Vector2(768f, 512f);
                default:
                    return new Vector2(1536f, 1024f);
            }
        }
    }
}
