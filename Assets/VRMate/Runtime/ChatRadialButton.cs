using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate
{
    /// <summary>
    /// Keeps the chat button on the radial menu while the avatar sits on the taskbar. Upstream's CircleSelector hides
    /// a Xamin.Button while any Animator bool named in its hideIfAnimatorBool is true, and the scene's chat button
    /// names isTaskbarSit there, so the chat could not be opened from the menu while sitting. The name is removed from
    /// that button in code rather than in the upstream scene, as ChatPanelPlacement does with blockMovement, so that
    /// merging upstream scene changes does not conflict with ours. CircleSelector reads the array each time it decides,
    /// so changing it once at startup is enough.
    /// </summary>
    public static class ChatRadialButton
    {
        public const string ChatId = "chat";
        public const string TaskbarSitParam = "isTaskbarSit";

        /// <summary>
        /// Removes every isTaskbarSit from hideIfAnimatorBool of each button whose id is exactly chat, inactive ones
        /// included, keeping the other names in their order; the other conditions and the other buttons are left as
        /// they are. Only scene objects are searched, not Resources.FindObjectsOfTypeAll, which would also change the
        /// prefab and scene assets. Returns the number of chat buttons found, and warns when there is none.
        /// </summary>
        public static int ShowWhileTaskbarSitting()
        {
            var found = 0;
            foreach (var button in Object.FindObjectsByType<Xamin.Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!string.Equals(button.id, ChatId, StringComparison.Ordinal))
                {
                    continue;
                }

                found++;
                var names = button.hideIfAnimatorBool;
                if (names != null && names.Contains(TaskbarSitParam, StringComparer.Ordinal))
                {
                    button.hideIfAnimatorBool = names.Where(name => !string.Equals(name, TaskbarSitParam, StringComparison.Ordinal)).ToArray();
                }
            }

            if (found == 0)
            {
                Debug.LogWarning("[VRMate] no radial menu button with id '" + ChatId + "'; the chat stays hidden from the menu while sitting on the taskbar");
            }

            return found;
        }
    }
}
