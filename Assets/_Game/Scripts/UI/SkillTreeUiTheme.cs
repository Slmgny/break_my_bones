using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Holds direct asset references to the Dark Ages UI tilesheet and user-provided pixel icons
    /// so sliced frames and badges work reliably in both the Unity Editor and standalone builds.
    /// </summary>
    [CreateAssetMenu(menuName = "BreakMyBones/Skill Tree UI Theme", fileName = "SkillTreeUiTheme")]
    public class SkillTreeUiTheme : ScriptableObject
    {
        public Texture2D darkAgesTilesheet;
        public Texture2D iconsRpgSheet;
        public Texture2D hourglassIcon;
        public Texture2D lightningIcon;
        public Texture2D boneIcon;
        public Texture2D padlockIcon;
        public Font m5x7Font;
        public Texture2D settingsCogIcon;
        public Texture2D exitDoorwayIcon;

        [Header("Music Tracks")]
        public AudioClip menuMusic;
        public AudioClip battleMusic;
    }
}
