using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Generates crisp procedural pixel-art helper sprites at runtime (1x1 bar pixel, soft circle shadow,
    /// bone shard icon, glowing soul orb sprite, and melee slash arc) so world bars, pickups, and VFX need zero external textures.
    /// </summary>
    public static class RuntimeSpriteFactory
    {
        private static Sprite _whitePixel;
        private static Sprite _shadowEllipse;
        private static Sprite _boneSprite;
        private static Sprite _soulOrbSprite;
        private static Sprite _circleParticle;
        private static Sprite _alertExclamation;
        private static Sprite _necromancerCrest;

        // Original tiny crown-and-skull insignia, built once and shared by the title UI.
        public static Sprite NecromancerCrest
        {
            get
            {
                if (_necromancerCrest == null)
                {
                    string[] rows =
                    {
                        ".....................",
                        "....H.....H.....H....",
                        "....HH...HHH...HH....",
                        "....HHH.HHHHH.HHH....",
                        ".....HHHHHHHHHHH.....",
                        ".....OOOOOOOOOOO.....",
                        "....OXXXXXXXXXXXO....",
                        "...OXXXXXXXXXXXXXO...",
                        "..OXXXXXXXXXXXXXXXO..",
                        "..OXXOOOXXXXXOOOXXO..",
                        "..OXOOOOOXXXOOOOOXO..",
                        "..OXOOOOOXXXOOOOOXO..",
                        "...OXXXXXO OXXXXXO...",
                        "...OXXXXXOOOXXXXXO...",
                        "....OXXXXXXXXXXXO....",
                        ".....OXXXXXXXXXO.....",
                        ".....OXOXOXOXOXO.....",
                        ".....OXOXOXOXOXO.....",
                        ".....OOOOOOOOOOO.....",
                        ".......O...O.........",
                        "....................."
                    };
                    _necromancerCrest = BuildFromAscii(rows, GamePalette.AbyssBg, GamePalette.BoneIvory,
                        GamePalette.AmberGold, 21f);
                }
                return _necromancerCrest;
            }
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
                    // Crisp 10x10 pixel-art diagonal bone with dark outline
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

        public static Sprite SoulOrbSprite
        {
            get
            {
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
                    // Crisp 7x14 pixel-art red exclamation mark with black outline & bright highlight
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
