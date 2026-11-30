namespace VRMate
{
    /// <summary>
    /// The humanoid bones posed while sitting: spine, chest, upper chest, neck, head, shoulders, arms, hands
    /// and fingers. Bones are HumanBodyBones values as integers, since Core does not reference Unity.
    /// </summary>
    public static class UpperBody
    {
        // HumanBodyBones values: Spine 7 to RightHand 18 runs spine, chest, neck, head, shoulders, arms and
        // hands; LeftThumbProximal 24 to UpperChest 54 runs the fingers and ends with the upper chest.
        private const int Spine = 7;
        private const int RightHand = 18;
        private const int LeftThumbProximal = 24;
        private const int UpperChest = 54;

        /// <summary>
        /// False for the hips, legs, feet, toes, eyes and jaw, and for any number outside HumanBodyBones:
        /// the legs and hips keep upstream's sitting pose, and the eyes and jaw follow the face, not the clip.
        /// </summary>
        public static bool Contains(int bone)
        {
            return (bone >= Spine && bone <= RightHand) || (bone >= LeftThumbProximal && bone <= UpperChest);
        }
    }
}
