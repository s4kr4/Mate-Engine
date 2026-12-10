using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate
{
    /// <summary>
    /// Shows or hides the shadow behind the avatar, following the backdropShadow setting (toggled from the tray menu).
    /// That shadow is drawn by a transparent plane in the upstream scene whose material uses ShaderName, which draws
    /// only where the shadow falls. Turning that plane's renderer off removes the shadow behind the avatar while the
    /// light keeps casting the shadows on the body; turning the light off would remove both.
    /// The plane is found by its shader rather than its name, so that a child with the same name in an avatar model is
    /// not taken for it. The setting is read every frame, so that the plane follows it however it changes (as
    /// LookTarget reads the tracking setting each time); only the planes found at Start are handled.
    /// </summary>
    [DisallowMultipleComponent]
    public class BackdropShadow : MonoBehaviour
    {
        public const string ShaderName = "Custom/TransparentShadow";

        private List<Renderer> receivers = new List<Renderer>();

        /// <summary>Whether the shadow behind the avatar is drawn. Without SaveLoadHandler it is, as upstream draws it.</summary>
        public static bool Shown
        {
            get
            {
                var handler = SaveLoadHandler.Instance;
                return handler == null || handler.data.backdropShadow;
            }
        }

        /// <summary>Flips the setting and saves it. Does nothing without SaveLoadHandler, which has nowhere to keep it.</summary>
        public static void Toggle()
        {
            var handler = SaveLoadHandler.Instance;
            if (handler == null)
            {
                return;
            }

            handler.data.backdropShadow = !handler.data.backdropShadow;
            handler.SaveToDisk();
        }

        /// <summary>
        /// The renderers in the scene, inactive ones included, with any material whose shader is exactly ShaderName, each
        /// once. Only scene objects are searched, not Resources.FindObjectsOfTypeAll, which would also return the prefab
        /// and scene assets (as in ChatRadialButton).
        /// </summary>
        public static List<Renderer> FindReceivers()
        {
            var found = new List<Renderer>();
            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (HasShadowMaterial(renderer))
                {
                    found.Add(renderer);
                }
            }

            return found;
        }

        /// <summary>
        /// Sets enabled of each renderer to shown, leaving its GameObject's active state alone. Destroyed ones are skipped:
        /// the plane is part of the scene and could be removed by upstream code after Start.
        /// </summary>
        public static void Apply(IEnumerable<Renderer> receivers, bool shown)
        {
            foreach (var renderer in receivers)
            {
                if (renderer == null)
                {
                    continue;
                }

                renderer.enabled = shown;
            }
        }

        private static bool HasShadowMaterial(Renderer renderer)
        {
            foreach (var material in renderer.sharedMaterials)
            {
                if (material != null && material.shader != null && string.Equals(material.shader.name, ShaderName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void Start()
        {
            receivers = FindReceivers();
            if (receivers.Count == 0)
            {
                Debug.LogWarning("[VRMate] no renderer with shader '" + ShaderName + "'; the shadow behind the avatar cannot be hidden");
            }
        }

        private void LateUpdate()
        {
            Apply(receivers, Shown);
        }
    }
}
