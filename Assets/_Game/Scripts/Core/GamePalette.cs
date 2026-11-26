using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Single source of truth for all colors in Break My Bones (Art Bible: Dark Medieval Necromancy).
    /// </summary>
    public static class GamePalette
    {
        // UI Surfaces & Borders
        public static readonly Color AbyssBg       = Hex("#11151C");
        public static readonly Color PanelDark     = Hex("#191F2B");
        public static readonly Color PanelMid      = Hex("#242D3D");
        public static readonly Color PanelHover    = Hex("#303C52");
        public static readonly Color PanelBorder   = Hex("#42516B");

        // Gameplay & Currency Accents
        public static readonly Color NecroCyan     = Hex("#3CE8B5"); // Summon energy & player highlights
        public static readonly Color NecroCyanDim  = Hex("#1D7A61");
        public static readonly Color BoneIvory     = Hex("#F2E8D5"); // Bones currency & primary numbers
        public static readonly Color SoulViolet    = Hex("#C26EFF"); // Soul Orbs prestige currency & keystones
        public static readonly Color SoulVioletDim = Hex("#5B2E82");
        public static readonly Color BloodCrimson  = Hex("#E34B56"); // Castle / Guard health & alerts
        public static readonly Color BloodDark     = Hex("#591C22");
        public static readonly Color AmberGold     = Hex("#F5B841"); // Milestones, crown, victory

        // Text
        public static readonly Color TextPrimary   = Hex("#F4EFE6");
        public static readonly Color TextSecondary = Hex("#9AA7BD");
        public static readonly Color TextMuted     = Hex("#627087");

        // World Overlays
        public static readonly Color SpawnZoneTint = new Color(0.24f, 0.91f, 0.71f, 0.16f);
        public static readonly Color SpawnZoneLine = new Color(0.24f, 0.91f, 0.71f, 0.55f);
        public static readonly Color ShadowTint    = new Color(0.05f, 0.07f, 0.11f, 0.42f);

        public static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        private static Color Hex(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.white;
        }
    }
}
