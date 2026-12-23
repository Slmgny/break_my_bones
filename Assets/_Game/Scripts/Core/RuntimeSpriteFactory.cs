using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Provides runtime helper sprites for world bars/pickups/VFX and slices the user's
    /// Dark Ages UI tilesheet (32x32-Tilesheet_3) and pixel-art icons for the Skill Tree.
    /// </summary>
    public static class RuntimeSpriteFactory
    {
        private static Sprite _whitePixel;
        private static Sprite _shadowEllipse;
        private static Sprite _boneSprite;
        private static Sprite _soulOrbSprite;
        private static Sprite _energyOrbSprite;
        private static Sprite _circleParticle;
        private static Sprite _alertExclamation;

        // Dark Ages UI sliced frames (loaded from Resources/SkillTreeUiTheme)
        private static bool _darkAgesLoaded;
        private static Sprite _daOrnatePanel;
        private static Sprite _daBannerDark;
        private static Sprite _daNodeFrame; // 32x32-Tilesheet_3 (pure black interior)
        private static Sprite _daTitleBox;  // 32x32-Tilesheet_1 (ornate dark box for Title/Pause)
        private static Sprite _daUpgradeCardBox; // 32x32-Tilesheet_2 (ornate box for Run Upgrade cards)
        private static TMP_FontAsset _m5x7FontAsset;

        // User-provided UI icon sprites
        private static readonly Dictionary<string, Sprite> _badges = new Dictionary<string, Sprite>();
        private static Sprite _uiBoneSprite;
        private static Sprite _uiPadlockSprite;
        private static Sprite _uiLightningSprite;
        private static Sprite _uiHourglassSprite;
        private static Sprite _uiSettingsCogSprite;
        private static Sprite _uiExitDoorwaySprite;

        public static Sprite DarkAgesOrnatePanel { get { EnsureDarkAgesSprites(); return _daOrnatePanel ?? WhitePixelSprite; } }
        public static Sprite DarkAgesBannerHeader { get { EnsureDarkAgesSprites(); return _daBannerDark ?? WhitePixelSprite; } }
        public static Sprite DarkAgesBannerDark { get { EnsureDarkAgesSprites(); return _daBannerDark ?? WhitePixelSprite; } }
        public static Sprite DarkAgesNodeFrame { get { EnsureDarkAgesSprites(); return _daNodeFrame ?? WhitePixelSprite; } }
        public static Sprite DarkAgesTitleBox { get { EnsureDarkAgesSprites(); return _daTitleBox ?? _daNodeFrame ?? WhitePixelSprite; } }
        public static Sprite DarkAgesUpgradeCardBox { get { EnsureDarkAgesSprites(); return _daUpgradeCardBox ?? _daTitleBox ?? WhitePixelSprite; } }
        public static Sprite UiSettingsCogIcon { get { EnsureDarkAgesSprites(); return _uiSettingsCogSprite ?? WhitePixelSprite; } }
        public static Sprite UiExitDoorwayIcon { get { EnsureDarkAgesSprites(); return _uiExitDoorwaySprite ?? WhitePixelSprite; } }
        public static TMP_FontAsset M5x7FontAsset { get { EnsureDarkAgesSprites(); return _m5x7FontAsset; } }
        public static Sprite DarkAgesNodeLocked { get { EnsureDarkAgesSprites(); return _daNodeFrame ?? WhitePixelSprite; } }
        public static Sprite DarkAgesNodeStandard { get { EnsureDarkAgesSprites(); return _daNodeFrame ?? WhitePixelSprite; } }
        public static Sprite DarkAgesNodeSpecial { get { EnsureDarkAgesSprites(); return _daNodeFrame ?? WhitePixelSprite; } }
        public static bool HasDarkAgesTheme { get { EnsureDarkAgesSprites(); return _daNodeFrame != null; } }

        public static Sprite UiBoneIcon { get { EnsureDarkAgesSprites(); return _uiBoneSprite ?? BoneSprite; } }
        public static Sprite UiPadlockIcon { get { EnsureDarkAgesSprites(); return _uiPadlockSprite ?? WhitePixelSprite; } }
        public static Sprite UiLightningIcon { get { EnsureDarkAgesSprites(); return _uiLightningSprite ?? WhitePixelSprite; } }
        public static Sprite UiHourglassIcon { get { EnsureDarkAgesSprites(); return _uiHourglassSprite ?? WhitePixelSprite; } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCache()
        {
            _whitePixel = null;
            _shadowEllipse = null;
            _boneSprite = null;
            _soulOrbSprite = null;
            _energyOrbSprite = null;
            _circleParticle = null;
            _alertExclamation = null;
            _darkAgesLoaded = false;
            _daOrnatePanel = null;
            _daBannerDark = null;
            _daNodeFrame = null;
            _daTitleBox = null;
            _daUpgradeCardBox = null;
            _m5x7FontAsset = null;
            _badges.Clear();
            _uiBoneSprite = null;
            _uiPadlockSprite = null;
            _uiLightningSprite = null;
            _uiHourglassSprite = null;
            _uiSettingsCogSprite = null;
            _uiExitDoorwaySprite = null;
        }

        private static void EnsureDarkAgesSprites()
        {
            if (_darkAgesLoaded && _daNodeFrame != null && _daTitleBox != null && _daUpgradeCardBox != null
                && _uiBoneSprite != null && _uiSettingsCogSprite != null && _uiExitDoorwaySprite != null
                && _m5x7FontAsset != null) return;
            _darkAgesLoaded = true;
            _badges.Clear();

            var theme = Resources.Load<SkillTreeUiTheme>("SkillTreeUiTheme");
            if (theme == null) return;

            if (theme.darkAgesTilesheet != null)
            {
                Texture2D tex = theme.darkAgesTilesheet;
                // Exact black-interior frames from 384x352 32x32-Tilesheet.png (Unity bottom-left origin)
                // 32x32-Tilesheet_3: rect (193, 223, 30, 29)
                _daNodeFrame = SliceSafe(tex, new Rect(193, 223, 30, 29), new Vector4(6, 6, 6, 6), 100f);
                // 32x32-Tilesheet_1: rect (209, 273, 62, 62)
                _daTitleBox = SliceSafe(tex, new Rect(209, 273, 62, 62), new Vector4(16, 16, 16, 16), 100f);
                // 32x32-Tilesheet_2: rect (305, 273, 62, 62)
                _daUpgradeCardBox = SliceSafe(tex, new Rect(305, 273, 62, 62), new Vector4(16, 16, 16, 16), 100f);
                _daBannerDark = SliceSafe(tex, new Rect(0, 229, 64, 19), new Vector4(14, 5, 14, 5), 100f);
                _daOrnatePanel = SliceSafe(tex, new Rect(0, 256, 96, 96), new Vector4(24, 24, 24, 24), 100f);
            }

            if (theme.m5x7Font != null && _m5x7FontAsset == null)
            {
                _m5x7FontAsset = TMP_FontAsset.CreateFontAsset(theme.m5x7Font);
                if (_m5x7FontAsset != null && _m5x7FontAsset.atlasTexture != null)
                {
                    _m5x7FontAsset.atlasTexture.filterMode = FilterMode.Point;
                    _m5x7FontAsset.name = "M5X7_RuntimeFontAsset";
                }
            }

            if (theme.settingsCogIcon != null)
                _uiSettingsCogSprite = SliceFull(theme.settingsCogIcon);
            if (theme.exitDoorwayIcon != null)
                _uiExitDoorwaySprite = SliceFull(theme.exitDoorwayIcon);

            if (theme.boneIcon != null)
                _uiBoneSprite = SliceFull(theme.boneIcon);
            if (theme.padlockIcon != null)
                _uiPadlockSprite = SliceFull(theme.padlockIcon);
            if (theme.lightningIcon != null)
                _uiLightningSprite = SliceFull(theme.lightningIcon);
            if (theme.hourglassIcon != null)
                _uiHourglassSprite = SliceFull(theme.hourglassIcon);

            if (theme.iconsRpgSheet != null)
            {
                Texture2D rpg = theme.iconsRpgSheet;
                _badges["Damage"] = SliceSafe(rpg, new Rect(0, 240, 16, 16), Vector4.zero, 16f);        // Sword
                _badges["AttackSpeed"] = SliceSafe(rpg, new Rect(31, 111, 18, 18), Vector4.zero, 18f);  // Icons_RPG_77
                _badges["ArcherArrow"] = SliceSafe(rpg, new Rect(80, 224, 16, 16), Vector4.zero, 16f);  // Fletched Arrow
                _badges["ArcherSpeed"] = SliceSafe(rpg, new Rect(16, 96, 16, 16), Vector4.zero, 16f);   // Triple Fast Arrows
                _badges["Health"] = SliceSafe(rpg, new Rect(48, 160, 16, 16), Vector4.zero, 16f);       // Heart
                _badges["SpecialStar"] = SliceSafe(rpg, new Rect(64, 160, 16, 16), Vector4.zero, 16f);  // Star
            }

            if (_uiHourglassSprite != null) _badges["SummonSpeed"] = _uiHourglassSprite;
            if (_uiLightningSprite != null) _badges["Energy"] = _uiLightningSprite;
            if (_uiBoneSprite != null)
            {
                _badges["Bone"] = _uiBoneSprite;
                _badges["CostDown"] = _uiBoneSprite;
                _badges["Harvest"] = _uiBoneSprite;
            }
            if (_uiPadlockSprite != null)
            {
                _badges["Unlock"] = _uiPadlockSprite;
                _badges["Locked"] = _uiPadlockSprite;
                _badges["Question"] = _uiPadlockSprite;
            }
        }

        private static Sprite SliceFull(Texture2D tex)
        {
            if (tex == null) return null;
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), Mathf.Max(tex.width, tex.height));
        }

        private static Sprite SliceSafe(Texture2D tex, Rect rect, Vector4 border, float ppu)
        {
            if (tex == null || rect.xMax > tex.width || rect.yMax > tex.height) return null;
            return Sprite.Create(tex, rect, new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect, border);
        }

        public static Sprite GetSkillBadgeSprite(string badgeKind)
        {
            EnsureDarkAgesSprites();
            string key = string.IsNullOrEmpty(badgeKind) ? "SpecialStar" : badgeKind;

            // Route legacy special badge names to the Star icon from Icons_RPG.png
            if (key == "Ricochet" || key == "Deflect" || key == "SpellWard" || key == "WideCleave" || key == "ExtraMinion")
                key = "SpecialStar";

            if (_badges.TryGetValue(key, out var sprite) && sprite != null)
                return sprite;

            if (_badges.TryGetValue("SpecialStar", out var star) && star != null)
                return star;

            return _uiPadlockSprite ?? WhitePixelSprite;
        }

        public static Color GetSkillBadgeTint(string badgeKind)
        {
            // Keep all user-provided pixel icons strictly in their original colors.
            return Color.white;
        }

        public static Sprite WhitePixelSprite
        {
            get
            {
                if (_whitePixel == null)
                {
                    var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    var cols = new Color[16];
                    for (int i = 0; i < 16; i++) cols[i] = Color.white;
                    tex.SetPixels(cols);
                    tex.Apply();
                    _whitePixel = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
                }
                return _whitePixel;
            }
        }

        public static Sprite ShadowSprite
        {
            get
            {
                if (_shadowEllipse == null)
                {
                    int w = 16, h = 8;
                    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            float nx = (x + 0.5f - w * 0.5f) / (w * 0.48f);
                            float ny = (y + 0.5f - h * 0.5f) / (h * 0.48f);
                            float d = nx * nx + ny * ny;
                            tex.SetPixel(x, y, d <= 1f ? new Color(1f, 1f, 1f, 1f) : Color.clear);
                        }
                    }
                    tex.Apply();
                    _shadowEllipse = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
                }
                return _shadowEllipse;
            }
        }

        public static Sprite BoneSprite
        {
            get
            {
                if (_boneSprite == null)
                {
                    string[] rows =
                    {
                        "..........",
                        "..OO......",
                        ".OXXO.....",
                        ".OXXXO....",
                        "..OOXXO...",
                        "...OXXOO..",
                        "....OXXXO.",
                        ".....OXXO.",
                        "......OO..",
                        ".........."
                    };
                    _boneSprite = BuildFromAscii(rows, new Color(0.10f, 0.11f, 0.15f, 1f), GamePalette.BoneIvory, Color.white, 16f);
                }
                return _boneSprite;
            }
        }

        public static Sprite StarSprite => SoulOrbSprite;

        public static Sprite SoulOrbSprite
        {
            get
            {
                EnsureDarkAgesSprites();
                if (_badges.TryGetValue("SpecialStar", out var star) && star != null)
                    return star;

                if (_soulOrbSprite == null)
                {
                    string[] rows =
                    {
                        "....OOOO....",
                        "..OOXXXXOO..",
                        ".OXXHHHHXXO.",
                        ".OXHHHHHHXO.",
                        "OXXHHWWWHXXO",
                        "OXXHWWWWXXXO",
                        "OXXHHWWXXXXO",
                        "OXXXXHHXXXXO",
                        ".OXXXXXXXXO.",
                        ".OXXXXXXXXO.",
                        "..OOXXXXOO..",
                        "....OOOO...."
                    };
                    int h = rows.Length;
                    int w = rows[0].Length;
                    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                    for (int y = 0; y < h; y++)
                    {
                        string row = rows[h - 1 - y];
                        for (int x = 0; x < w; x++)
                        {
                            char c = row[x];
                            Color col = Color.clear;
                            if (c == 'O') col = GamePalette.SoulVioletDim;
                            else if (c == 'X') col = GamePalette.SoulViolet;
                            else if (c == 'H') col = new Color(0.88f, 0.68f, 1f, 1f);
                            else if (c == 'W') col = Color.white;
                            tex.SetPixel(x, y, col);
                        }
                    }
                    tex.Apply();
                    _soulOrbSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
                }
                return _soulOrbSprite;
            }
        }

        public static Sprite EnergyOrbSprite
        {
            get
            {
                if (_energyOrbSprite == null)
                {
                    string[] rows =
                    {
                        "....OOOO....",
                        "..OOXXXXOO..",
                        ".OXXHHHHXXO.",
                        ".OXHHHHHHXO.",
                        "OXXHHWWWHXXO",
                        "OXXHWWWWXXXO",
                        "OXXHHWWXXXXO",
                        "OXXXXHHXXXXO",
                        ".OXXXXXXXXO.",
                        ".OXXXXXXXXO.",
                        "..OOXXXXOO..",
                        "....OOOO...."
                    };
                    int h = rows.Length;
                    int w = rows[0].Length;
                    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                    Color brightCyan = new Color(0.62f, 1f, 0.88f, 1f);
                    for (int y = 0; y < h; y++)
                    {
                        string row = rows[h - 1 - y];
                        for (int x = 0; x < w; x++)
                        {
                            char c = row[x];
                            Color col = Color.clear;
                            if (c == 'O') col = GamePalette.NecroCyanDim;
                            else if (c == 'X') col = GamePalette.NecroCyan;
                            else if (c == 'H') col = brightCyan;
                            else if (c == 'W') col = Color.white;
                            tex.SetPixel(x, y, col);
                        }
                    }
                    tex.Apply();
                    _energyOrbSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 16f);
                }
                return _energyOrbSprite;
            }
        }

        public static Sprite ParticlePixelSprite
        {
            get
            {
                if (_circleParticle == null)
                {
                    var tex = new Texture2D(3, 3, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                    for (int y = 0; y < 3; y++)
                        for (int x = 0; x < 3; x++)
                            tex.SetPixel(x, y, Color.white);
                    tex.Apply();
                    _circleParticle = Sprite.Create(tex, new Rect(0, 0, 3, 3), new Vector2(0.5f, 0.5f), 16f);
                }
                return _circleParticle;
            }
        }

        public static Sprite AlertExclamationSprite
        {
            get
            {
                if (_alertExclamation == null)
                {
                    string[] rows =
                    {
                        ".OOOOO.",
                        "OXXHXXO",
                        "OXXHXXO",
                        "OXXHXXO",
                        "OXXHXXO",
                        "OXXXXXO",
                        ".OXXXO.",
                        ".OXXXO.",
                        "..OOO..",
                        ".......",
                        ".OOOOO.",
                        "OXXHXXO",
                        "OXXXXXO",
                        ".OOOOO."
                    };
                    _alertExclamation = BuildFromAscii(
                        rows,
                        outline: new Color(0.06f, 0.04f, 0.06f, 1f),
                        fill: new Color(0.98f, 0.16f, 0.22f, 1f),
                        highlight: new Color(1.0f, 0.62f, 0.58f, 1f),
                        ppu: 14f);
                }
                return _alertExclamation;
            }
        }

        private static Sprite BuildFromAscii(string[] rows, Color outline, Color fill, Color highlight, float ppu)
        {
            int h = rows.Length;
            int w = rows[0].Length;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            for (int y = 0; y < h; y++)
            {
                string r = rows[h - 1 - y];
                for (int x = 0; x < w; x++)
                {
                    char c = r[x];
                    Color col = Color.clear;
                    if (c == 'O') col = outline;
                    else if (c == 'X') col = fill;
                    else if (c == 'H') col = highlight;
                    tex.SetPixel(x, y, col);
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), ppu);
        }
    }
}
