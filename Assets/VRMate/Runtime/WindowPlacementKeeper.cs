using System.Collections.Generic;
using Kirurobo;
using UnityEngine;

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
        private readonly WarnOnce warnings = new WarnOnce();
        private readonly List<ScreenRect> monitors = new List<ScreenRect>();

        private Phase phase = Phase.WaitingForWindow;
        private UniWindowController controller;
        private RestoreSequence restore;
        private Vector2 targetSize;
        private Vector2 targetPosition;
        private float trackingSince;
        private bool sizeEverMatched;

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
