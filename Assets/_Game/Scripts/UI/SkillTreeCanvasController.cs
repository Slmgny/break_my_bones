using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BreakMyBones
{
    /// <summary>
    /// Interactive radial pan/zoom canvas for the Meta Skill Tree using the black-interior
    /// 32x32-Tilesheet_3 frame, user-provided pixel icons, unshaded skeleton portraits,
    /// orthogonal 90-degree connectors, and fog-of-war padlock nodes.
    /// </summary>
    public class SkillTreeCanvasController : MonoBehaviour, IBeginDragHandler, IDragHandler, IScrollHandler
    {
        private RectTransform _viewport;
        private RectTransform _contentRoot;
        private RectTransform _edgesLayer;
        private RectTransform _nodesLayer;
        private Action<string> _onNodeSelected;

        private readonly Dictionary<string, NodeWidget> _nodeWidgets = new Dictionary<string, NodeWidget>();
        private readonly List<EdgeWidget> _edgeWidgets = new List<EdgeWidget>();

        private static readonly Dictionary<string, Sprite> _shadowlessUnitSprites = new Dictionary<string, Sprite>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPortraitCache()
        {
            _shadowlessUnitSprites.Clear();
        }

        private Vector2 _lastDragLocal;
        private float _zoom = 0.85f;
        private const float MinZoom = 0.45f;
        private const float MaxZoom = 1.65f;
        private const float PanLimitX = 1150f;
        private const float PanLimitY = 1280f;

        private class NodeWidget
        {
            public SkillNodeDefinition Def;
            public GameObject Root;
            public RectTransform Rect;
            public GameObject SelectedOutline;
            public Image FrameImage;
            public Image CenterIcon;
            public Image CenterIconRight; // Used only for Twin Summon (2 side-by-side base skeletons)
            public Image BadgeIcon;       // No dark/colored background box behind badge
            public GameObject FooterGroup;
            public Image CurrencyIcon;
            public TextMeshProUGUI LevelText;
            public Button Button;
        }

        private class EdgeWidget
        {
            public string ParentId;
            public string ChildId;
            public GameObject Root;
            public Image SegA;
            public Image SegB;
        }

        public void Initialize(RectTransform viewport, Action<string> onNodeSelected)
        {
            _viewport = viewport;
            _onNodeSelected = onNodeSelected;

            _contentRoot = new GameObject("TreePanZoomRoot", typeof(RectTransform)).GetComponent<RectTransform>();
            _contentRoot.SetParent(viewport, false);
            _contentRoot.anchorMin = _contentRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _contentRoot.pivot = new Vector2(0.5f, 0.5f);
            _contentRoot.anchoredPosition = Vector2.zero;
            _contentRoot.sizeDelta = new Vector2(2400f, 2400f);

            _edgesLayer = new GameObject("EdgesLayer", typeof(RectTransform)).GetComponent<RectTransform>();
            _edgesLayer.SetParent(_contentRoot, false);
            _edgesLayer.anchorMin = _edgesLayer.anchorMax = new Vector2(0.5f, 0.5f);
            _edgesLayer.anchoredPosition = Vector2.zero;
            _edgesLayer.sizeDelta = Vector2.zero;

            _nodesLayer = new GameObject("NodesLayer", typeof(RectTransform)).GetComponent<RectTransform>();
            _nodesLayer.SetParent(_contentRoot, false);
            _nodesLayer.anchorMin = _nodesLayer.anchorMax = new Vector2(0.5f, 0.5f);
            _nodesLayer.anchoredPosition = Vector2.zero;
            _nodesLayer.sizeDelta = Vector2.zero;

            BuildGraph();
            ResetView();
        }

        public void ResetView()
        {
            _zoom = 0.85f;
            if (_contentRoot != null)
            {
                _contentRoot.localScale = Vector3.one * _zoom;
                _contentRoot.anchoredPosition = Vector2.zero;
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_viewport == null) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, eventData.position, eventData.pressEventCamera, out _lastDragLocal);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_viewport == null || _contentRoot == null) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, eventData.position, eventData.pressEventCamera, out Vector2 current))
            {
                Vector2 delta = current - _lastDragLocal;
                _lastDragLocal = current;
                Vector2 next = _contentRoot.anchoredPosition + delta;
                next.x = Mathf.Clamp(next.x, -PanLimitX * _zoom, PanLimitX * _zoom);
                next.y = Mathf.Clamp(next.y, -PanLimitY * _zoom, PanLimitY * _zoom);
                _contentRoot.anchoredPosition = next;
            }
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (_contentRoot == null) return;
            float scroll = eventData.scrollDelta.y;
            if (Mathf.Abs(scroll) < 0.01f) return;

            float nextZoom = Mathf.Clamp(_zoom + scroll * 0.10f, MinZoom, MaxZoom);
            if (Mathf.Abs(nextZoom - _zoom) < 0.001f) return;

            _zoom = nextZoom;
            _contentRoot.localScale = Vector3.one * _zoom;
            Vector2 pos = _contentRoot.anchoredPosition;
            pos.x = Mathf.Clamp(pos.x, -PanLimitX * _zoom, PanLimitX * _zoom);
            pos.y = Mathf.Clamp(pos.y, -PanLimitY * _zoom, PanLimitY * _zoom);
            _contentRoot.anchoredPosition = pos;
        }

        public void BuildGraph()
        {
            if (_nodesLayer == null || _edgesLayer == null) return;

            for (int i = _edgesLayer.childCount - 1; i >= 0; i--)
                Destroy(_edgesLayer.GetChild(i).gameObject);
            for (int i = _nodesLayer.childCount - 1; i >= 0; i--)
                Destroy(_nodesLayer.GetChild(i).gameObject);

            _nodeWidgets.Clear();
            _edgeWidgets.Clear();

            var upg = UpgradeTreeManager.Instance;
            if (upg == null) upg = FindAnyObjectByType<UpgradeTreeManager>();
            if (upg == null) return;

            var list = upg.Nodes;

            // 1. Orthogonal (90-degree elbow) connectors
            for (int i = 0; i < list.Count; i++)
            {
                var node = list[i];
                if (string.IsNullOrEmpty(node.parentId)) continue;
                var parent = upg.GetNode(node.parentId);
                if (parent == null) continue;

                var edgeRoot = new GameObject($"Edge_{parent.id}_{node.id}", typeof(RectTransform));
                var ert = edgeRoot.GetComponent<RectTransform>();
                ert.SetParent(_edgesLayer, false);
                ert.anchorMin = ert.anchorMax = new Vector2(0.5f, 0.5f);
                ert.anchoredPosition = Vector2.zero;
                ert.sizeDelta = Vector2.zero;

                Vector2 a = parent.treeUiPosition;
                Vector2 b = node.treeUiPosition;
                Vector2 elbow = new Vector2(b.x, a.y);

                Image segA = CreateEdgeSegment(ert, "SegA", a, elbow, 5f);
                Image segB = CreateEdgeSegment(ert, "SegB", elbow, b, 5f);

                _edgeWidgets.Add(new EdgeWidget
                {
                    ParentId = parent.id,
                    ChildId = node.id,
                    Root = edgeRoot,
                    SegA = segA,
                    SegB = segB
                });
            }

            // 2. Square 32x32-Tilesheet_3 Nodes (black interior, NO colored background boxes)
            for (int i = 0; i < list.Count; i++)
            {
                var def = list[i];
                float size = def.isKeystone ? 92f : 86f;

                var rootGo = new GameObject($"Node_{def.id}", typeof(RectTransform), typeof(Button));
                var rt = rootGo.GetComponent<RectTransform>();
                rt.SetParent(_nodesLayer, false);
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = def.treeUiPosition;
                rt.sizeDelta = new Vector2(size, size);

                // Black-interior 32x32-Tilesheet_3 frame
                var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image));
                var frameRt = frameGo.GetComponent<RectTransform>();
                frameRt.SetParent(rt, false);
                frameRt.anchorMin = frameRt.anchorMax = new Vector2(0.5f, 0.5f);
                frameRt.anchoredPosition = Vector2.zero;
                frameRt.sizeDelta = new Vector2(size, size);
                var frameImg = frameGo.GetComponent<Image>();
                frameImg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
                frameImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
                frameImg.pixelsPerUnitMultiplier = 0.50f;
                frameImg.color = Color.white;
                frameImg.raycastTarget = true;

                // Thin hollow outline shown ONLY for the currently selected node (no filled box!)
                var selectedOutline = CreateHollowOutline(frameRt, size + 6f, 2f, GamePalette.BoneIvory);
                selectedOutline.SetActive(false);

                // Primary center icon (unit sprite OR utility icon OR padlock)
                var iconGo = new GameObject("CenterIcon", typeof(RectTransform), typeof(Image));
                var iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.SetParent(frameRt, false);
                iconRt.anchorMin = iconRt.anchorMax = new Vector2(0.5f, 0.55f);
                iconRt.anchoredPosition = Vector2.zero;
                iconRt.sizeDelta = new Vector2(size - 24f, size - 28f);
                var iconImg = iconGo.GetComponent<Image>();
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;

                // Secondary center icon for Twin Summon (2 side-by-side base skeletons)
                var iconRightGo = new GameObject("CenterIconRight", typeof(RectTransform), typeof(Image));
                var iconRightRt = iconRightGo.GetComponent<RectTransform>();
                iconRightRt.SetParent(frameRt, false);
                iconRightRt.anchorMin = iconRightRt.anchorMax = new Vector2(0.5f, 0.55f);
                iconRightRt.anchoredPosition = new Vector2(14f, 0f);
                iconRightRt.sizeDelta = new Vector2(size - 38f, size - 36f);
                var iconRightImg = iconRightGo.GetComponent<Image>();
                iconRightImg.preserveAspect = true;
                iconRightImg.raycastTarget = false;
                iconRightGo.SetActive(false);

                // Transparent-background Top-Right Mini Stat Badge (directly on corner, no black box!)
                var badgeIconGo = new GameObject("TopRightBadge", typeof(RectTransform), typeof(Image));
                var badgeIconRt = badgeIconGo.GetComponent<RectTransform>();
                badgeIconRt.SetParent(frameRt, false);
                badgeIconRt.anchorMin = badgeIconRt.anchorMax = new Vector2(1f, 1f);
                badgeIconRt.pivot = new Vector2(1f, 1f);
                badgeIconRt.anchoredPosition = new Vector2(-6f, -6f);
                badgeIconRt.sizeDelta = new Vector2(24f, 24f);
                var badgeIcon = badgeIconGo.GetComponent<Image>();
                badgeIcon.preserveAspect = true;
                badgeIcon.raycastTarget = false;

                // Bottom Compact Level Counter + Currency Icon (no heavy colored fill)
                var footerGo = new GameObject("Footer", typeof(RectTransform));
                var footerRt = footerGo.GetComponent<RectTransform>();
                footerRt.SetParent(frameRt, false);
                footerRt.anchorMin = footerRt.anchorMax = new Vector2(0.5f, 0f);
                footerRt.pivot = new Vector2(0.5f, 0.0f);
                footerRt.anchoredPosition = new Vector2(0f, -20f);
                footerRt.sizeDelta = new Vector2(size, 18f);

                var curGo = new GameObject("CurrencyIcon", typeof(RectTransform), typeof(Image));
                var curRt = curGo.GetComponent<RectTransform>();
                curRt.SetParent(footerRt, false);
                curRt.anchorMin = curRt.anchorMax = new Vector2(0.18f, 0.5f);
                curRt.anchoredPosition = Vector2.zero;
                curRt.sizeDelta = new Vector2(14f, 14f);
                var curImg = curGo.GetComponent<Image>();
                curImg.sprite = def.costCurrency == CurrencyKind.SoulOrb
                    ? RuntimeSpriteFactory.SoulOrbSprite
                    : RuntimeSpriteFactory.UiBoneIcon;
                curImg.preserveAspect = true;
                curImg.raycastTarget = false;

                var lvGo = new GameObject("LevelText", typeof(RectTransform), typeof(TextMeshProUGUI));
                var lvRt = lvGo.GetComponent<RectTransform>();
                lvRt.SetParent(footerRt, false);
                lvRt.anchorMin = Vector2.zero;
                lvRt.anchorMax = Vector2.one;
                lvRt.offsetMin = new Vector2(18f, 0f);
                lvRt.offsetMax = Vector2.zero;
                var lvTxt = lvGo.GetComponent<TextMeshProUGUI>();
                var customFont = RuntimeSpriteFactory.M5x7FontAsset;
                if (customFont != null) lvTxt.font = customFont;
                lvTxt.text = "0/5";
                lvTxt.fontSize = customFont != null ? 15f : 13f;
                lvTxt.fontStyle = FontStyles.Bold;
                lvTxt.alignment = TextAlignmentOptions.Center;
                lvTxt.color = GamePalette.BoneIvory;
                lvTxt.raycastTarget = false;

                var btn = rootGo.GetComponent<Button>();
                btn.targetGraphic = frameImg;
                btn.transition = Selectable.Transition.None;
                string capturedId = def.id;
                btn.onClick.AddListener(() =>
                {
                    ProceduralSfx.Instance?.PlayUiClick();
                    _onNodeSelected?.Invoke(capturedId);
                });

                _nodeWidgets[def.id] = new NodeWidget
                {
                    Def = def,
                    Root = rootGo,
                    Rect = rt,
                    SelectedOutline = selectedOutline,
                    FrameImage = frameImg,
                    CenterIcon = iconImg,
                    CenterIconRight = iconRightImg,
                    BadgeIcon = badgeIcon,
                    FooterGroup = footerGo,
                    CurrencyIcon = curImg,
                    LevelText = lvTxt,
                    Button = btn
                };
            }
        }

        public void RefreshVisuals(string selectedNodeId)
        {
            var upg = UpgradeTreeManager.Instance;
            if (upg == null) return;

            for (int i = 0; i < _edgeWidgets.Count; i++)
            {
                var edge = _edgeWidgets[i];
                var childNode = upg.GetNode(edge.ChildId);
                var vis = upg.GetNodeVisibility(childNode);
                bool showEdge = vis != SkillNodeVisibility.Hidden;
                edge.Root.SetActive(showEdge);
                if (!showEdge) continue;

                bool childBought = upg.GetLevel(edge.ChildId) > 0;
                bool parentBought = upg.GetLevel(edge.ParentId) > 0;
                Color lineCol = childBought
                    ? new Color(0.95f, 0.80f, 0.30f, 1f)
                    : (vis == SkillNodeVisibility.Visible && parentBought
                        ? new Color(0.58f, 0.54f, 0.38f, 0.88f)
                        : new Color(0.28f, 0.28f, 0.30f, 0.72f));

                edge.SegA.color = lineCol;
                edge.SegB.color = lineCol;
            }

            foreach (var kv in _nodeWidgets)
            {
                var w = kv.Value;
                var vis = upg.GetNodeVisibility(w.Def);
                if (vis == SkillNodeVisibility.Hidden)
                {
                    w.Root.SetActive(false);
                    continue;
                }

                w.Root.SetActive(true);
                bool isMystery = vis == SkillNodeVisibility.Mystery;
                bool selected = w.Def.id == selectedNodeId;
                int lv = upg.GetLevel(w.Def.id);
                bool maxed = lv >= w.Def.maxLevel;
                bool isTwin = w.Def.badgeKind == "Twin";
                bool isUnlock = w.Def.badgeKind == "Unlock";
                float size = w.Def.isKeystone ? 92f : 86f;

                w.FrameImage.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
                w.FrameImage.color = Color.white;
                w.SelectedOutline.SetActive(selected);

                if (isMystery)
                {
                    w.CenterIcon.rectTransform.anchoredPosition = Vector2.zero;
                    w.CenterIcon.rectTransform.sizeDelta = new Vector2(36f, 36f);
                    w.CenterIcon.sprite = RuntimeSpriteFactory.UiPadlockIcon;
                    w.CenterIcon.color = Color.white;
                    w.CenterIconRight.gameObject.SetActive(false);
                    w.BadgeIcon.gameObject.SetActive(false);
                    w.FooterGroup.SetActive(false);
                    continue;
                }

                if (isTwin)
                {
                    Sprite baseSkel = ResolveUnitSprite("skeleton_base");
                    w.CenterIcon.sprite = baseSkel != null ? baseSkel : RuntimeSpriteFactory.UiBoneIcon;
                    w.CenterIcon.color = Color.white;
                    w.CenterIcon.rectTransform.anchoredPosition = new Vector2(-14f, 0f);
                    w.CenterIcon.rectTransform.sizeDelta = new Vector2(size - 38f, size - 36f);

                    w.CenterIconRight.sprite = baseSkel != null ? baseSkel : RuntimeSpriteFactory.UiBoneIcon;
                    w.CenterIconRight.color = Color.white;
                    w.CenterIconRight.gameObject.SetActive(baseSkel != null);
                    w.BadgeIcon.gameObject.SetActive(false);
                }
                else
                {
                    w.CenterIconRight.gameObject.SetActive(false);
                    w.CenterIcon.rectTransform.anchoredPosition = Vector2.zero;

                    Sprite unitSprite = ResolveUnitSprite(w.Def.iconUnitId);
                    bool hasUnitIcon = unitSprite != null;
                    if (hasUnitIcon)
                    {
                        w.CenterIcon.sprite = unitSprite;
                        w.CenterIcon.color = Color.white; // Always unshaded, bright skeleton sprite
                        w.CenterIcon.rectTransform.sizeDelta = new Vector2(size - 22f, size - 26f);

                        bool showBadge = !isUnlock || lv == 0;
                        w.BadgeIcon.gameObject.SetActive(showBadge);
                        if (showBadge)
                        {
                            w.BadgeIcon.sprite = RuntimeSpriteFactory.GetSkillBadgeSprite(isUnlock ? "Locked" : w.Def.badgeKind);
                            w.BadgeIcon.color = RuntimeSpriteFactory.GetSkillBadgeTint(isUnlock ? "Locked" : w.Def.badgeKind);
                        }
                    }
                    else
                    {
                        w.CenterIcon.sprite = RuntimeSpriteFactory.GetSkillBadgeSprite(w.Def.badgeKind);
                        w.CenterIcon.color = RuntimeSpriteFactory.GetSkillBadgeTint(w.Def.badgeKind);
                        w.CenterIcon.rectTransform.sizeDelta = new Vector2(40f, 40f);
                        w.BadgeIcon.gameObject.SetActive(false);
                    }
                }

                w.FooterGroup.SetActive(true);
                w.CurrencyIcon.sprite = w.Def.costCurrency == CurrencyKind.SoulOrb
                    ? RuntimeSpriteFactory.SoulOrbSprite
                    : RuntimeSpriteFactory.UiBoneIcon;
                w.CurrencyIcon.gameObject.SetActive(!maxed);
                w.LevelText.text = maxed ? "MAX" : $"{lv}/{w.Def.maxLevel}";
                w.LevelText.color = maxed ? new Color(0.55f, 0.96f, 0.65f, 1f) : GamePalette.BoneIvory;
            }
        }

        public static Sprite ResolveUnitSprite(string unitId)
        {
            if (string.IsNullOrEmpty(unitId) || GameRunManager.Instance == null) return null;
            if (_shadowlessUnitSprites.TryGetValue(unitId, out var cached) && cached != null)
                return cached;

            var run = GameRunManager.Instance;
            UnitArchetypeData arch = unitId switch
            {
                "skeleton_base" => run.baseSkeletonArchetype,
                "skeleton_archer" => run.archerSkeletonArchetype,
                "skeleton_armored" => run.armoredSkeletonArchetype,
                "skeleton_greatsword" => run.greatswordSkeletonArchetype,
                "skeleton_necromancer" => run.necromancerSkeletonArchetype,
                _ => null
            };
            if (arch == null) return null;

            Sprite raw = null;
            if (arch.idleClip != null && arch.idleClip.frames != null && arch.idleClip.frames.Length > 0)
                raw = arch.idleClip.frames[0];
            else if (arch.walkClip != null && arch.walkClip.frames != null && arch.walkClip.frames.Length > 0)
                raw = arch.walkClip.frames[0];

            if (raw == null) return null;

            Sprite stripped = CreateShadowlessSprite(raw, unitId);
            _shadowlessUnitSprites[unitId] = stripped;
            return stripped;
        }

        /// <summary>
        /// Creates a cached portrait copy with semi-transparent ground shadow pixels (alpha &lt; 235)
        /// stripped out via a one-time RenderTexture blit so it works even on non-readable Aseprite textures.
        /// </summary>
        private static Sprite CreateShadowlessSprite(Sprite src, string label)
        {
            if (src == null || src.texture == null) return src;
            Texture2D srcTex = src.texture;
            Rect sr = src.textureRect;
            int w = Mathf.RoundToInt(sr.width);
            int h = Mathf.RoundToInt(sr.height);
            if (w <= 0 || h <= 0 || srcTex.width <= 0 || srcTex.height <= 0) return src;

            RenderTexture prevActive = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                Vector2 uvScale = new Vector2(sr.width / srcTex.width, sr.height / srcTex.height);
                Vector2 uvOffset = new Vector2(sr.x / srcTex.width, sr.y / srcTex.height);
                Graphics.Blit(srcTex, rt, uvScale, uvOffset);

                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, linear: false)
                {
                    name = $"ShadowlessPortrait_{label}",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);

                Color32[] pixels = tex.GetPixels32();
                int minX = w, maxX = -1, minY = h, maxY = -1;
                for (int y = 0; y < h; y++)
                {
                    int rowOffset = y * w;
                    bool isGroundRow = y <= 5;
                    for (int x = 0; x < w; x++)
                    {
                        Color32 c = pixels[rowOffset + x];
                        bool isOpaqueShadow = isGroundRow &&
                            Mathf.Abs(c.r - 83) <= 22 &&
                            Mathf.Abs(c.g - 69) <= 22 &&
                            Mathf.Abs(c.b - 69) <= 22;

                        if (c.a < 235 || isOpaqueShadow)
                        {
                            pixels[rowOffset + x] = new Color32(0, 0, 0, 0);
                        }
                        else
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }

                tex.SetPixels32(pixels);
                tex.Apply(false, false);

                if (maxX < minX || maxY < minY)
                    return src;

                int padX0 = Mathf.Max(0, minX - 1);
                int padY0 = Mathf.Max(0, minY - 1);
                int padX1 = Mathf.Min(w - 1, maxX + 1);
                int padY1 = Mathf.Min(h - 1, maxY + 1);
                Rect tightRect = new Rect(padX0, padY0, padX1 - padX0 + 1, padY1 - padY0 + 1);

                return Sprite.Create(tex, tightRect, new Vector2(0.5f, 0.5f), src.pixelsPerUnit);
            }
            catch (Exception)
            {
                return src;
            }
            finally
            {
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static GameObject CreateHollowOutline(RectTransform parent, float size, float thickness, Color color)
        {
            var container = new GameObject("SelectedOutline", typeof(RectTransform));
            var rt = container.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(size, size);

            AddBar(rt, "Top", new Vector2(0f, size * 0.5f - thickness * 0.5f), new Vector2(size, thickness), color);
            AddBar(rt, "Bottom", new Vector2(0f, -size * 0.5f + thickness * 0.5f), new Vector2(size, thickness), color);
            AddBar(rt, "Left", new Vector2(-size * 0.5f + thickness * 0.5f, 0f), new Vector2(thickness, size), color);
            AddBar(rt, "Right", new Vector2(size * 0.5f - thickness * 0.5f, 0f), new Vector2(thickness, size), color);
            return container;
        }

        private static void AddBar(RectTransform parent, string name, Vector2 pos, Vector2 size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            img.color = color;
            img.raycastTarget = false;
        }

        private static Image CreateEdgeSegment(RectTransform parent, string name, Vector2 start, Vector2 end, float thickness)
        {
            Vector2 delta = end - start;
            bool isHoriz = Mathf.Abs(delta.x) >= Mathf.Abs(delta.y);
            float length = isHoriz ? Mathf.Abs(delta.x) : Mathf.Abs(delta.y);
            if (length < 0.5f) length = thickness;

            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = (start + end) * 0.5f;
            rt.sizeDelta = isHoriz
                ? new Vector2(length + thickness, thickness)
                : new Vector2(thickness, length + thickness);

            var img = go.GetComponent<Image>();
            img.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            img.color = new Color(0.28f, 0.28f, 0.30f, 0.72f);
            img.raycastTarget = false;
            return img;
        }
    }
}
