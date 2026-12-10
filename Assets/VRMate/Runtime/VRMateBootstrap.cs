using LLMUnitySamples;
using UnityEngine;

namespace VRMate
{
    /// <summary>
    /// Creates the VRMate components from code instead of placing them in the upstream scene, so that
    /// merging upstream scene changes does not conflict with ours.
    /// </summary>
    public static class VRMateBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateComponents()
        {
            if (BrainLink.Instance != null || Object.FindFirstObjectByType<BrainLink>() != null)
            {
                return;
            }

            var root = new GameObject("VRMate");
            Object.DontDestroyOnLoad(root);
            root.AddComponent<SpeechPlayer>();
            root.AddComponent<ExpressionPlayer>();
            root.AddComponent<IdlePlayer>();
            root.AddComponent<WalkPlayer>();
            root.AddComponent<MotionPlayer>();
            root.AddComponent<PointPlayer>();
            root.AddComponent<LookTarget>();
            root.AddComponent<WindowSitProbe>();
            root.AddComponent<WindowPlacementKeeper>();
            root.AddComponent<ChatPanelPlacement>();
            root.AddComponent<BackdropShadow>();
            root.AddComponent<BrainLauncher>();
            root.AddComponent<BrainLink>();
            InitializeChatBot();

            // After the scene has loaded, so its radial menu and its buttons exist. Once is enough: the menu reads them each time it opens.
            ChatRadialButton.ShowWhileTaskbarSitting();
            RadialMenuPlacement.PinWhereOpened();
        }

        /// <summary>
        /// The chat panel starts inactive, and ChatBot.Start waits until it is first opened. Initialized here, it shows
        /// replies and heard sentences, and opens itself for them, from the start; the panel stays closed until then.
        /// Called after SpeechPlayer and BrainLink exist: ChatBot subscribes to their instances, and while the panel is
        /// closed its Update does not run to subscribe again.
        /// </summary>
        private static void InitializeChatBot()
        {
            var chatBot = Object.FindFirstObjectByType<ChatBot>(FindObjectsInactive.Include);
            if (chatBot != null)
            {
                chatBot.Initialize();
            }
        }
    }
}
