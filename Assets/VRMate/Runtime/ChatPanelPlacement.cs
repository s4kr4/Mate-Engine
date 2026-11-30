using Kirurobo;
using LLMUnitySamples;
using UnityEngine;

namespace VRMate
{
    /// <summary>
    /// Lets the avatar be moved while the chat panel is open, and keeps the panel on the side of the avatar where it
    /// can be read. The chat panel is the MenuActions menu holding the ChatBot, found the way ChatBot finds it to open
    /// it. Upstream sets blockMovement on every menu entry for it, which stops dragging the window (MenuActions turns
    /// off WindowMoveHandle), the drag pose and scaling with the wheel while it is open; this component sets it to
    /// false on those entries only, and leaves the hand tracking, reaction and chibi mode blocks as they are.
    /// While the panel is open, movement only starts on the avatar's body (AllowsMoveAt): WindowMoveHandle's overlay
    /// canvas is hit by raycasts before the chat's canvas, so it gets a raycast filter that lets raycasts through only
    /// there, and the drag pose and the wheel scaling ask the same. The place that may move is decided, not the places
    /// the chat covers: what the chat draws and where (bubbles drawn past their scroll view, unclipped shaders, nested
    /// canvases) is up to its rendering and cannot be told from its parts' rectangles. The panel's distance from the
    /// avatar is kept as the scene has it; ChatPanelSide picks the side ten times a second while the panel is open,
    /// from the panel's rectangle on either side and the monitor holding the window's center, and only the sign of
    /// anchoredPosition.x is changed, as upstream's SettingsMenuPosition does for the settings menu. Upstream's
    /// SwingController would overwrite anchoredPosition every frame to follow the avatar's head, so the panel would
    /// sway with every motion that moves the head; when the panel is found it is taken out of that following, and
    /// stays where the scene places it. Not in the editor: there the Game view is not the whole window, so the
    /// panel's rectangle in the window's coordinates is wrong.
    /// </summary>
    [DisallowMultipleComponent]
    public class ChatPanelPlacement : MonoBehaviour
    {
        // Searching for the panel and the move handle, and picking the side, need not run every frame.
        private const float Interval = 0.1f;

        private static ChatPanelPlacement instance;

        // Only the few fixed kinds (chat bot, menu, panel, move handle): never runs out of keys.
        private readonly WarnOnce warnings = new WarnOnce();
        private readonly Vector3[] corners = new Vector3[4];

        // AllowsMoveAt runs on every click, wheel and raycast while the panel is open: kept to measure without
        // allocating, and the avatar and the body box are only searched again once they are gone.
        private readonly AvatarWatch avatar = new AvatarWatch();
        private readonly Vector3[] bodyCorners = new Vector3[8];
        private BoxCollider bodyBox;
        private float nextBodyBoxSearch;

        private RectTransform panel;
        private Canvas canvas;
        private UniWindowMoveHandle moveHandle;
        private UniWindowController controller;

        // The panel's distance from the center as the scene places it: the left side is -offset, the right +offset.
        private float offset;
        private float nextCheck;

        private void Awake()
        {
            // A second copy would only repeat the same work.
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }

            instance = this;
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck)
            {
                return;
            }

            nextCheck = Time.unscaledTime + Interval;

            // The filter goes in before movement is unblocked, so a click on the panel never drags the window.
            // A destroyed handle or panel compares equal to null and is searched again.
            if (moveHandle == null)
            {
                FindMoveHandle();
            }

            if (panel == null)
            {
                FindPanel();
            }

            if (panel == null)
            {
                return;
            }

            if (panel.gameObject.activeInHierarchy && !Application.isEditor)
            {
                PlaceSide();
            }
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        /// <summary>
        /// Whether a move (starting the drag, scaling with the wheel) may start at the screen point (Unity's screen
        /// coordinates, as Input.mousePosition). Anywhere while the chat panel is closed or not found, as upstream.
        /// While it is open, only on the avatar's body rectangle, edges included; not for a point that is not finite,
        /// nor when the body cannot be measured: then nothing moves rather than the chat losing a click. The panel's
        /// state and the body are read when asked, since the panel opens and closes, and the avatar moves, between
        /// this component's checks.
        /// </summary>
        public static bool AllowsMoveAt(Vector2 screenPoint)
        {
            var current = instance;
            if (current == null || current.panel == null || !current.panel.gameObject.activeInHierarchy)
            {
                return true;
            }

            if (!IsFinite(screenPoint.x) || !IsFinite(screenPoint.y))
            {
                return false;
            }

            Rect body;
            return current.TryMeasureBody(out body)
                && body.xMin <= screenPoint.x && screenPoint.x <= body.xMax
                && body.yMin <= screenPoint.y && screenPoint.y <= body.yMax;
        }

        /// <summary>
        /// The avatar's body rectangle in Unity's screen coordinates: the eight corners of upstream's BoxCollider on
        /// Model, scaled by the avatar's localScale about Model's origin, placed by Model's Transform and projected by
        /// Camera.main. The box, not the renderers' bounds: those hold the arms spread out in the bind pose, about
        /// twice the body's width, and reached over the chat's side towards the avatar at the default size. The
        /// avatar size setting scales the avatar, not Model, so the box is scaled here; its scale is read on every
        /// call, as the wheel changes it between this component's checks. False when there is no Model, enabled box,
        /// avatar or camera, or a corner is behind the camera or not finite.
        /// </summary>
        private bool TryMeasureBody(out Rect body)
        {
            body = default(Rect);
            var view = Camera.main;
            var box = FindBodyBox();
            avatar.Refresh();
            var animator = avatar.Animator;
            if (view == null || box == null || !box.enabled || animator == null)
            {
                return false;
            }

            var scale = animator.transform.localScale;
            var center = box.center;
            var half = box.size * 0.5f;
            var model = box.transform;
            var index = 0;
            for (var x = -1f; x <= 1f; x += 2f)
            {
                for (var y = -1f; y <= 1f; y += 2f)
                {
                    for (var z = -1f; z <= 1f; z += 2f)
                    {
                        var local = center + new Vector3(x * half.x, y * half.y, z * half.z);
                        bodyCorners[index++] = model.TransformPoint(Vector3.Scale(local, scale));
                    }
                }
            }

            var left = float.PositiveInfinity;
            var right = float.NegativeInfinity;
            var bottom = float.PositiveInfinity;
            var top = float.NegativeInfinity;
            foreach (var corner in bodyCorners)
            {
                var point = view.WorldToScreenPoint(corner);
                if (!(point.z > 0f))
                {
                    // Behind the camera the projection flips; such a rectangle would be wrong, not just loose.
                    return false;
                }

                // Mathf.Min and Max drop or keep a NaN depending on the order, so the rectangle would not be the
                // corners' at all.
                if (!IsFinite(point.x) || !IsFinite(point.y))
                {
                    return false;
                }

                left = Mathf.Min(left, point.x);
                right = Mathf.Max(right, point.x);
                bottom = Mathf.Min(bottom, point.y);
                top = Mathf.Max(top, point.y);
            }

            body = Rect.MinMaxRect(left, bottom, right, top);
            return true;
        }

        /// <summary>
        /// The BoxCollider on the active GameObject named Model (upstream's avatar parent), or null. Kept, as
        /// GameObject.Find walks the scene and this runs on every click, wheel and raycast while the panel is open;
        /// searched again, at most every AvatarLocator.SearchInterval, once it is gone or Model is inactive.
        /// </summary>
        private BoxCollider FindBodyBox()
        {
            if (bodyBox != null && bodyBox.gameObject.activeInHierarchy)
            {
                return bodyBox;
            }

            bodyBox = null;
            if (Time.unscaledTime < nextBodyBoxSearch)
            {
                return null;
            }

            nextBodyBoxSearch = Time.unscaledTime + AvatarLocator.SearchInterval;
            var model = GameObject.Find("Model");
            if (model != null)
            {
                bodyBox = model.GetComponent<BoxCollider>();
            }

            return bodyBox;
        }

        /// <summary>
        /// MenuActions turns WindowMoveHandle off and on (as its moveCanvas), so inactive ones are searched too.
        /// </summary>
        private void FindMoveHandle()
        {
            var handles = FindObjectsByType<UniWindowMoveHandle>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (handles.Length == 0)
            {
                Warn("move handle", "no UniWindowMoveHandle; the window may be dragged from over the chat panel");
                return;
            }

            foreach (var handle in handles)
            {
                if (handle.GetComponent<ChatPanelRaycastFilter>() == null)
                {
                    handle.gameObject.AddComponent<ChatPanelRaycastFilter>();
                }
            }

            moveHandle = handles[0];
        }

        /// <summary>
        /// The menu holding the ChatBot, as ChatBot.MenuPanel finds it. Every entry for it is unblocked: the scene has
        /// two MenuActions, each with an entry for the panel, and MenuActions.IsMovementBlocked asks all of them. The
        /// panel is also taken out of SwingController's following (StopSwingFollowing).
        /// </summary>
        private void FindPanel()
        {
            var chatBot = FindFirstObjectByType<ChatBot>(FindObjectsInactive.Include);
            if (chatBot == null)
            {
                Warn("chat bot", "no ChatBot; the chat panel keeps blocking movement and stays on its side");
                return;
            }

            var all = FindObjectsByType<MenuActions>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var menu = FindMenu(all, chatBot.transform);
            if (menu == null)
            {
                Warn("menu", "no MenuActions menu holds the chat panel; it keeps blocking movement and stays on its side");
                return;
            }

            // Without a rectangle its side cannot be measured, so it is left to upstream and movement stays blocked.
            var rect = menu.transform as RectTransform;
            if (rect == null)
            {
                Warn("panel", "the chat panel '" + menu.name + "' has no RectTransform; it keeps blocking movement and stays on its side");
                return;
            }

            panel = rect;
            canvas = rect.GetComponentInParent<Canvas>(true);
            if (canvas != null)
            {
                canvas = canvas.rootCanvas;
            }

            offset = Mathf.Abs(rect.anchoredPosition.x);
            StopSwingFollowing(menu);

            foreach (var actions in all)
            {
                if (actions.menuEntries == null)
                {
                    continue;
                }

                foreach (var entry in actions.menuEntries)
                {
                    if (entry != null && entry.menu == menu)
                    {
                        entry.blockMovement = false;
                    }
                }
            }
        }

        private static GameObject FindMenu(MenuActions[] all, Transform chatBot)
        {
            foreach (var actions in all)
            {
                if (actions.menuEntries == null)
                {
                    continue;
                }

                foreach (var entry in actions.menuEntries)
                {
                    if (entry != null && entry.menu != null && chatBot.IsChildOf(entry.menu.transform))
                    {
                        return entry.menu;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Clears menuObject on every SwingController entry that follows the panel, which SwingController then skips,
        /// so the panel is no longer moved with the avatar's head and only this component writes its position. Disabled
        /// and inactive controllers are included, as they may be turned on later. Only menuObject is cleared: the
        /// other entries, the entry's other fields and the follows lists are upstream's and are left as they are.
        /// </summary>
        private static void StopSwingFollowing(GameObject target)
        {
            foreach (var swing in FindObjectsByType<SwingController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (swing.follows == null)
                {
                    continue;
                }

                foreach (var entry in swing.follows)
                {
                    if (entry != null && entry.menuObject == target)
                    {
                        entry.menuObject = null;
                    }
                }
            }
        }

        private void PlaceSide()
        {
            if (controller == null)
            {
                // current searches the scene while none is cached; once found it is kept here.
                controller = UniWindowController.current;
            }

            float monitorLeft;
            float monitorRight;
            if (controller == null || Screen.width <= 0 || Screen.height <= 0 || !TryFindMonitor(out monitorLeft, out monitorRight))
            {
                return;
            }

            // Both sides are measured from where the panel is now, by the shift of anchoredPosition.x that would put
            // it there, so it is never moved just to be measured.
            var x = panel.anchoredPosition.x;
            var defaultShift = SideSign(ChatPanelSideKind.Default) * offset - x;
            var oppositeShift = SideSign(ChatPanelSideKind.Opposite) * offset - x;

            float defaultLeft;
            float defaultRight;
            float oppositeLeft;
            float oppositeRight;
            MeasureShifted(defaultShift, out defaultLeft, out defaultRight);
            MeasureShifted(oppositeShift, out oppositeLeft, out oppositeRight);

            var side = ChatPanelSide.Choose(monitorLeft, monitorRight, defaultLeft, defaultRight, oppositeLeft, oppositeRight);
            ApplySide(side);
        }

        /// <summary>
        /// Puts the panel on the side: only the sign of anchoredPosition.x changes, which moves the panel at once.
        /// </summary>
        private void ApplySide(ChatPanelSideKind side)
        {
            if (panel == null)
            {
                return;
            }

            var position = panel.anchoredPosition;
            var target = SideSign(side) * offset;
            if (position.x != target)
            {
                panel.anchoredPosition = new Vector2(target, position.y);
            }
        }

        // The default side is the scene's, on the left of the avatar.
        private static float SideSign(ChatPanelSideKind side)
        {
            return side == ChatPanelSideKind.Default ? -1f : 1f;
        }

        /// <summary>
        /// The left and right of the panel moved by dx along anchoredPosition.x, in UniWindowController's coordinates:
        /// windowPosition plus the screen point, scaled from Unity's pixels to the window's, as in WalkPlayer.Measure.
        /// Moving anchoredPosition.x by dx moves the panel by dx along its parent's x axis.
        /// </summary>
        private void MeasureShifted(float dx, out float left, out float right)
        {
            var parent = panel.parent;
            var shift = parent != null ? parent.TransformVector(dx, 0f, 0f) : new Vector3(dx, 0f, 0f);
            var view = CanvasCamera();

            panel.GetWorldCorners(corners);
            left = float.PositiveInfinity;
            right = float.NegativeInfinity;
            foreach (var corner in corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(view, corner + shift);
                left = Mathf.Min(left, point.x);
                right = Mathf.Max(right, point.x);
            }

            var client = controller.clientSize;
            var scaleX = client.x > 0f ? client.x / Screen.width : 1f;
            var window = controller.windowPosition.x;
            left = window + left * scaleX;
            right = window + right * scaleX;
        }

        /// <summary>
        /// The monitor holding the window's center (edges included; the lower index first), or else the one the window
        /// overlaps most. False when the window is on no readable monitor: the panel then stays where it is.
        /// </summary>
        private bool TryFindMonitor(out float left, out float right)
        {
            left = 0f;
            right = 0f;

            var window = controller.windowPosition;
            var client = controller.clientSize;
            var centerX = window.x + client.x / 2f;
            var centerY = window.y + client.y / 2f;
            var best = 0f;
            var found = false;

            var count = UniWindowController.GetMonitorCount();
            for (var i = 0; i < count; i++)
            {
                var monitor = UniWindowController.GetMonitorRect(i);
                if (!IsReadable(monitor))
                {
                    continue;
                }

                if (monitor.xMin <= centerX && centerX <= monitor.xMax && monitor.yMin <= centerY && centerY <= monitor.yMax)
                {
                    left = monitor.xMin;
                    right = monitor.xMax;
                    return true;
                }

                var overlap = Overlap(window.x, window.x + client.x, monitor.xMin, monitor.xMax) * Overlap(window.y, window.y + client.y, monitor.yMin, monitor.yMax);
                if (overlap > best)
                {
                    best = overlap;
                    left = monitor.xMin;
                    right = monitor.xMax;
                    found = true;
                }
            }

            return found;
        }

        // A monitor that cannot be read comes back as Rect.zero, which has no width.
        private static bool IsReadable(Rect monitor)
        {
            return IsFinite(monitor.x) && IsFinite(monitor.y)
                && monitor.width > 0f && monitor.height > 0f && IsFinite(monitor.width) && IsFinite(monitor.height);
        }

        private static float Overlap(float start, float end, float otherStart, float otherEnd)
        {
            return Mathf.Max(0f, Mathf.Min(end, otherEnd) - Mathf.Max(start, otherStart));
        }

        // A screen space overlay canvas has no camera, whatever its worldCamera says.
        private Camera CanvasCamera()
        {
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private void Warn(string key, string message)
        {
            if (warnings.ShouldWarn(key))
            {
                Debug.LogWarning("[VRMate] " + message);
            }
        }
    }

    /// <summary>
    /// Goes on WindowMoveHandle (ChatPanelPlacement adds it). While the chat panel is open its raycast only hits on
    /// the avatar's body, so a click or drag anywhere else reaches the chat's canvas instead of dragging the window;
    /// while the panel is closed or not found, it hits as before. Only ever added from code, so it shares
    /// ChatPanelPlacement's file.
    /// </summary>
    [DisallowMultipleComponent]
    internal sealed class ChatPanelRaycastFilter : MonoBehaviour, ICanvasRaycastFilter
    {
        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            return ChatPanelPlacement.AllowsMoveAt(screenPoint);
        }
    }
}
