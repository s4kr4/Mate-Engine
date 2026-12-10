using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate
{
    /// <summary>
    /// Keeps the radial menu where it was opened. While the menu is open, upstream's MenuActions moves it each frame
    /// toward the head bone by 1 - followSmoothness of the remaining distance, and the scene sets 0.975, so the ring
    /// sways along with the idle motion of the avatar. Setting followSmoothness to 1 makes that step zero. followBone is
    /// left on rather than turned off: MenuActions also uses it to place the ring at the head at the moment it opens,
    /// and turning it off would stop that as well. The value is changed in code rather than in the upstream scene, as
    /// ChatRadialButton does, so that merging upstream scene changes does not conflict with ours. MenuActions reads the
    /// field each frame, so changing it once at startup is enough.
    /// </summary>
    public static class RadialMenuPlacement
    {
        /// <summary>
        /// Sets followSmoothness to 1 on every MenuActions in the scene, inactive and disabled ones included, leaving
        /// the other fields as they are. Only scene objects are searched, not Resources.FindObjectsOfTypeAll, which
        /// would also change the prefab and scene assets. Returns the number of MenuActions found, and warns when there
        /// is none.
        /// </summary>
        public static int PinWhereOpened()
        {
            var found = 0;
            foreach (var actions in Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                found++;
                actions.followSmoothness = 1f;
            }

            if (found == 0)
            {
                Debug.LogWarning("[VRMate] no MenuActions in the scene; the radial menu keeps following the head while open");
            }

            return found;
        }
    }
}
