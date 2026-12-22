using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace BreakMyBones
{
    /// <summary>
    /// Standalone Unit Matchup & Bug-Testing Sandbox Controller for SandboxTest.unity:
    /// - Left palette: all 5 Skeleton units (hotkeys 1-5)
    /// - Right palette: all 7 Human defenders
    /// - Top toolbar: Setup/Fight toggle (Space), Speed (0.25x..2x), Brush (x1/x5/x10), Castle On/Off,
    ///   Base/Upgraded skeleton stats, Wound 50%, Clear team/all (C), Back to Game.
    /// - Never modifies player save data or currency.
    /// </summary>
    public class SandboxArenaController : MonoBehaviour
    {
        public static SandboxArenaController Instance { get; private set; }

        private struct PaletteItem
        {
            public bool IsSkeleton;
            public int SkeletonCardIndex;
            public BattleGridManager.GuardArchetype GuardKind;
            public string Label;
            public string Hotkey;
            public UnitArchetypeData Archetype;
            public Color AccentColor;
            public RectTransform ButtonRect;
            public Image BorderImage;
            public Image InnerImage;
        }

        private readonly List<PaletteItem> _items = new List<PaletteItem>();
        private int _selectedItemIndex;

        private bool _isFighting;
        private float _selectedSpeed = 1f;
        private int _brushCount = 1;
        private bool _castleEnabled = true;
        private bool _applyUpgrades;

        private Canvas _canvas;
        private LineRenderer _cursorRing;

        // Top Bar Controls
        private Image _fightBtnBg;
        private Image _fightBtnBorder;
        private TextMeshProUGUI _fightBtnLabel;
        private readonly Dictionary<float, Image> _speedBorders = new Dictionary<float, Image>();
        private readonly Dictionary<int, Image> _brushBorders = new Dictionary<int, Image>();
        private TextMeshProUGUI _castleToggleLabel;
        private Image _castleToggleBorder;
        private TextMeshProUGUI _statsToggleLabel;
        private Image _statsToggleBorder;
        private TextMeshProUGUI _bottomStatusText;

        private static readonly BattleGridManager.GuardArchetype[] HumanRoster =
        {
            BattleGridManager.GuardArchetype.Archer,
            BattleGridManager.GuardArchetype.Knight,
            BattleGridManager.GuardArchetype.Axeman,
            BattleGridManager.GuardArchetype.Templar,
            BattleGridManager.GuardArchetype.Priest,
            BattleGridManager.GuardArchetype.Wizard,
            BattleGridManager.GuardArchetype.EliteArcher
        };

        private void Awake()
        {
            Instance = this;
            EnsureEventSystem();
            BuildCursorRing();
        }

        private void Start()
        {
            BuildSandboxUi();
            SetFighting(false);
            SelectPaletteItem(0);
            RefreshToolbarVisuals();
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            HandleHotkeys();
            UpdatePlacementAndCursor();
            RefreshBottomStatus();
        }

        private void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.spaceKey.wasPressedThisFrame)
                SetFighting(!_isFighting);
            else if (kb.cKey.wasPressedThisFrame)
                ClearAllUnits();
            else if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame)
                SelectSkeletonCard(0);
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame)
                SelectSkeletonCard(1);
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame)
                SelectSkeletonCard(2);
            else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame)
                SelectSkeletonCard(3);
            else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame)
                SelectSkeletonCard(4);
        }

        private void SelectSkeletonCard(int cardIdx)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsSkeleton && _items[i].SkeletonCardIndex == cardIdx)
                {
                    SelectPaletteItem(i);
                    return;
                }
            }
        }

        private void UpdatePlacementAndCursor()
        {
            var camCtrl = TacticalCameraController.Instance;
            var grid = BattleGridManager.Instance;
            var run = GameRunManager.Instance;
            var mouse = Mouse.current;
            if (camCtrl == null || camCtrl.Cam == null || grid == null || run == null || mouse == null)
            {
                SetCursorVisible(false);
                return;
            }

            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                SetCursorVisible(false);
                return;
            }

            Vector2 mp = mouse.position.ReadValue();
            Vector3 w3 = camCtrl.Cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 10f));
            Vector2 worldPos = new Vector2(w3.x, w3.y);

            bool walkable = grid.IsWalkableWorldPos(worldPos);
            UpdateCursorRing(worldPos, walkable);

            if (mouse.leftButton.wasPressedThisFrame && walkable)
            {
                SpawnSelectedAt(worldPos);
            }
        }

        private void SpawnSelectedAt(Vector2 worldPos)
        {
            var run = GameRunManager.Instance;
            var grid = BattleGridManager.Instance;
            if (run == null || grid == null || _selectedItemIndex < 0 || _selectedItemIndex >= _items.Count) return;

            var item = _items[_selectedItemIndex];
            for (int i = 0; i < _brushCount; i++)
            {
                Vector2 pos = worldPos;
                if (_brushCount > 1)
                {
                    float radius = _brushCount >= 10 ? 1.55f : 0.95f;
                    float angle = (i / (float)_brushCount) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.25f, 0.25f);
                    float dist = UnityEngine.Random.Range(0.20f, radius);
                    Vector2 candidate = worldPos + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;
                    if (grid.IsWalkableWorldPos(candidate))
                        pos = candidate;
                }

                if (item.IsSkeleton)
                    run.SpawnSandboxSkeleton(item.SkeletonCardIndex, pos, _applyUpgrades);
                else
                    run.SpawnSandboxGuard(item.GuardKind, pos);
            }

            ProceduralSfx.Instance?.PlaySummon();
        }

        public void SetFighting(bool fighting)
        {
            _isFighting = fighting;
            Time.timeScale = _isFighting ? _selectedSpeed : 0f;
            RefreshToolbarVisuals();
        }

        private void SetSpeed(float speed)
        {
            _selectedSpeed = speed;
            if (_isFighting)
                Time.timeScale = _selectedSpeed;
            RefreshToolbarVisuals();
        }

        private void SetBrushCount(int count)
        {
            _brushCount = Mathf.Max(1, count);
            RefreshToolbarVisuals();
        }

        private void ToggleCastle()
        {
            _castleEnabled = !_castleEnabled;
            GameRunManager.Instance?.SetSandboxCastleEnabled(_castleEnabled);
            RefreshToolbarVisuals();
        }

        private void ToggleStatsMode()
        {
            _applyUpgrades = !_applyUpgrades;
            RefreshToolbarVisuals();
        }

        private void ClearAllUnits()
        {
            GameRunManager.Instance?.ClearSandboxEntities(null);
            ProceduralSfx.Instance?.PlayUiClick();
        }

        private void SelectPaletteItem(int idx)
        {
            if (idx < 0 || idx >= _items.Count) return;
            _selectedItemIndex = idx;
            for (int i = 0; i < _items.Count; i++)
            {
                bool sel = i == _selectedItemIndex;
                var it = _items[i];
                if (it.BorderImage != null)
                    it.BorderImage.color = sel ? it.AccentColor : GamePalette.PanelBorder;
                if (it.InnerImage != null)
                    it.InnerImage.color = sel ? Color.Lerp(GamePalette.PanelDark, it.AccentColor, 0.16f) : GamePalette.PanelDark;
            }
            ProceduralSfx.Instance?.PlayUiClick();
        }

        private void RefreshToolbarVisuals()
        {
            if (_fightBtnLabel != null)
            {
                _fightBtnLabel.text = _isFighting ? "FIGHTING (SPACE)" : "SETUP / PAUSED (SPACE)";
                _fightBtnLabel.color = _isFighting ? new Color(0.45f, 1.0f, 0.56f, 1f) : GamePalette.AmberGold;
            }
            if (_fightBtnBg != null)
                _fightBtnBg.color = _isFighting ? new Color(0.10f, 0.24f, 0.14f, 0.96f) : new Color(0.24f, 0.18f, 0.08f, 0.96f);
            if (_fightBtnBorder != null)
                _fightBtnBorder.color = _isFighting ? new Color(0.40f, 0.95f, 0.54f, 1f) : GamePalette.AmberGold;

            foreach (var kv in _speedBorders)
                if (kv.Value != null)
                    kv.Value.color = Mathf.Abs(kv.Key - _selectedSpeed) < 0.05f ? GamePalette.NecroCyan : GamePalette.PanelBorder;

            foreach (var kv in _brushBorders)
                if (kv.Value != null)
                    kv.Value.color = kv.Key == _brushCount ? GamePalette.AmberGold : GamePalette.PanelBorder;

            if (_castleToggleLabel != null)
                _castleToggleLabel.text = _castleEnabled ? "CASTLE: ON" : "CASTLE: OFF";
            if (_castleToggleBorder != null)
                _castleToggleBorder.color = _castleEnabled ? GamePalette.SoulViolet : GamePalette.PanelBorder;

            if (_statsToggleLabel != null)
                _statsToggleLabel.text = _applyUpgrades ? "STATS: UPGR" : "STATS: BASE";
            if (_statsToggleBorder != null)
                _statsToggleBorder.color = _applyUpgrades ? GamePalette.NecroCyan : GamePalette.PanelBorder;
        }

        private void RefreshBottomStatus()
        {
            if (_bottomStatusText == null || GameRunManager.Instance == null) return;
            var run = GameRunManager.Instance;
            string selName = (_selectedItemIndex >= 0 && _selectedItemIndex < _items.Count) ? _items[_selectedItemIndex].Label : "None";
            string stateTag = _isFighting ? $"<color=#6EFF8E>LIVE {_selectedSpeed:0.##}x</color>" : "<color=#FFBE4F>PAUSED SETUP</color>";
            _bottomStatusText.text =
                $"{stateTag}   •   Skeletons: <b>{run.ActiveSkeletonCount}</b>   •   Humans: <b>{run.ActiveGuardCount}</b>   •   Unit: <b>{selName}</b> (×{_brushCount})   •   LClick: Spawn   •   WASD/RDrag: Pan   •   Scroll: Zoom";
        }

        // =====================================================================
        // CURSOR & UI CONSTRUCTION
        // =====================================================================

        private void EnsureEventSystem()
        {
            var es = FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
                esGo.AddComponent<InputSystemUIInputModule>();
            }
            else if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                var legacy = es.GetComponent<StandaloneInputModule>();
                if (legacy != null) Destroy(legacy);
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
        }

        private void BuildCursorRing()
        {
            var go = new GameObject("SandboxCursorRing");
            go.transform.SetParent(transform, false);
            _cursorRing = go.AddComponent<LineRenderer>();
            _cursorRing.useWorldSpace = false;
            _cursorRing.loop = true;
            _cursorRing.startWidth = 0.065f;
            _cursorRing.endWidth = 0.065f;
            _cursorRing.material = new Material(Shader.Find("Sprites/Default"));
            _cursorRing.sortingLayerName = "VFX";
            _cursorRing.sortingOrder = 30;

            const int segments = 24;
            _cursorRing.positionCount = segments;
            for (int i = 0; i < segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                _cursorRing.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.50f, Mathf.Sin(a) * 0.50f, 0f));
            }
            _cursorRing.enabled = false;
        }

        private void SetCursorVisible(bool visible)
        {
            if (_cursorRing != null) _cursorRing.enabled = visible;
        }

        private void UpdateCursorRing(Vector2 worldPos, bool walkable)
        {
            if (_cursorRing == null) return;
            _cursorRing.enabled = true;
            _cursorRing.transform.position = new Vector3(worldPos.x, worldPos.y, 0f);
            float scale = _brushCount >= 10 ? 1.85f : (_brushCount > 1 ? 1.25f : 1.0f);
            _cursorRing.transform.localScale = Vector3.one * scale;

            Color c = !walkable
                ? GamePalette.WithAlpha(GamePalette.TextMuted, 0.45f)
                : ((_selectedItemIndex >= 0 && _selectedItemIndex < _items.Count && _items[_selectedItemIndex].IsSkeleton)
                    ? GamePalette.WithAlpha(GamePalette.NecroCyan, 0.92f)
                    : GamePalette.WithAlpha(GamePalette.BloodCrimson, 0.92f));
            _cursorRing.startColor = c;
            _cursorRing.endColor = c;
        }

        private void BuildSandboxUi()
        {
            _items.Clear();
            _speedBorders.Clear();
            _brushBorders.Clear();

            var canvasGo = new GameObject("SandboxCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 110;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var root = canvasGo.GetComponent<RectTransform>();
            BuildTopToolbar(root);
            BuildLeftSkeletonPanel(root);
            BuildRightHumanPanel(root);

            var bottomBar = CreateCard("SandboxBottomBar", root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(1380f, 38f),
                GamePalette.WithAlpha(GamePalette.AbyssBg, 0.90f), GamePalette.PanelBorder);
            _bottomStatusText = CreateLabel("StatusLabel", bottomBar, "", 15f, GamePalette.TextSecondary, FontStyles.Normal,
                new Vector2(0.5f, 0.5f), new Vector2(1340f, 28f));
            _bottomStatusText.textWrappingMode = TextWrappingModes.NoWrap;
        }

        private void BuildTopToolbar(RectTransform root)
        {
            var bar = CreateCard("SandboxTopBar", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(1876f, 56f),
                GamePalette.WithAlpha(GamePalette.PanelDark, 0.94f), GamePalette.PanelBorder);

            float x = -805f;
            var fightBtn = CreateButton("FightToggleBtn", bar, "SETUP / PAUSED (SPACE)", new Vector2(x, 0f), new Vector2(236f, 40f),
                GamePalette.PanelMid, GamePalette.AmberGold, GamePalette.AmberGold, 14f, out _fightBtnBorder, out _fightBtnBg, out _fightBtnLabel);
            fightBtn.onClick.AddListener(() => SetFighting(!_isFighting));
            x += 174f;

            float[] speeds = { 0.25f, 0.5f, 1f, 2f };
            foreach (float sp in speeds)
            {
                float captured = sp;
                var b = CreateButton($"Speed_{sp}", bar, $"{sp:0.##}x", new Vector2(x, 0f), new Vector2(64f, 38f),
                    GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.BoneIvory, 14f, out Image bBorder, out _, out _);
                _speedBorders[sp] = bBorder;
                b.onClick.AddListener(() => SetSpeed(captured));
                x += 70f;
            }
            x += 18f;

            int[] counts = { 1, 5, 10 };
            foreach (int c in counts)
            {
                int captured = c;
                var b = CreateButton($"Brush_{c}", bar, $"×{c}", new Vector2(x, 0f), new Vector2(56f, 38f),
                    GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.BoneIvory, 14f, out Image bBorder, out _, out _);
                _brushBorders[c] = bBorder;
                b.onClick.AddListener(() => SetBrushCount(captured));
                x += 62f;
            }
            x += 40f;

            var castleBtn = CreateButton("CastleToggleBtn", bar, "CASTLE: ON", new Vector2(x, 0f), new Vector2(128f, 38f),
                GamePalette.PanelMid, GamePalette.SoulViolet, GamePalette.BoneIvory, 13.5f, out _castleToggleBorder, out _, out _castleToggleLabel);
            castleBtn.onClick.AddListener(ToggleCastle);
            x += 136f;

            var statsBtn = CreateButton("StatsToggleBtn", bar, "STATS: BASE", new Vector2(x, 0f), new Vector2(128f, 38f),
                GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.BoneIvory, 13.5f, out _statsToggleBorder, out _, out _statsToggleLabel);
            statsBtn.onClick.AddListener(ToggleStatsMode);
            x += 130f;

            var woundBtn = CreateButton("WoundAllBtn", bar, "WOUND 50%", new Vector2(x, 0f), new Vector2(118f, 38f),
                GamePalette.PanelMid, new Color(0.45f, 0.92f, 0.50f, 1f), new Color(0.55f, 0.98f, 0.60f, 1f), 13.5f, out _, out _, out _);
            woundBtn.onClick.AddListener(() => { GameRunManager.Instance?.WoundAllSandboxUnits(0.5f); ProceduralSfx.Instance?.PlayHit(false); });
            x += 116f;

            var clrSkel = CreateButton("ClearSkelBtn", bar, "CLR SKEL", new Vector2(x, 0f), new Vector2(98f, 38f),
                GamePalette.PanelMid, GamePalette.NecroCyanDim, GamePalette.NecroCyan, 13f, out _, out _, out _);
            clrSkel.onClick.AddListener(() => { GameRunManager.Instance?.ClearSandboxEntities(TeamId.Skeleton); ProceduralSfx.Instance?.PlayUiClick(); });
            x += 104f;

            var clrHum = CreateButton("ClearHumanBtn", bar, "CLR HUMAN", new Vector2(x, 0f), new Vector2(106f, 38f),
                GamePalette.PanelMid, GamePalette.BloodCrimson, GamePalette.BoneIvory, 13f, out _, out _, out _);
            clrHum.onClick.AddListener(() => { GameRunManager.Instance?.ClearSandboxEntities(TeamId.Defender); ProceduralSfx.Instance?.PlayUiClick(); });
            x += 112f;

            var clrAll = CreateButton("ClearAllBtn", bar, "CLR ALL (C)", new Vector2(x, 0f), new Vector2(112f, 38f),
                GamePalette.BloodDark, GamePalette.BloodCrimson, GamePalette.BoneIvory, 13f, out _, out _, out _);
            clrAll.onClick.AddListener(ClearAllUnits);

            var backBtn = CreateButton("BackToGameBtn", bar, "BACK TO GAME", new Vector2(832f, 0f), new Vector2(168f, 40f),
                GamePalette.SoulVioletDim, GamePalette.SoulViolet, GamePalette.BoneIvory, 14f, out _, out _, out _);
            backBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                Time.timeScale = 1f;
                SceneManager.LoadScene("ArenaSiege");
            });
        }

        private void BuildLeftSkeletonPanel(RectTransform root)
        {
            var run = GameRunManager.Instance;
            var panel = CreateCard("SkeletonPalette", root, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(214f, 414f),
                GamePalette.WithAlpha(GamePalette.PanelDark, 0.92f), GamePalette.PanelBorder);

            CreateLabel("Header", panel, "SKELETONS [1-5]", 15f, GamePalette.NecroCyan, FontStyles.Bold,
                new Vector2(0.5f, 0.94f), new Vector2(196f, 26f));

            float startY = 136f;
            float stepY = 70f;
            for (int i = 0; i < GameRunManager.SkeletonCardCount; i++)
            {
                var info = run != null ? run.GetCardInfo(i) : new SkeletonCardInfo { Index = i, DisplayName = $"Skeleton {i + 1}", HotkeyLabel = (i + 1).ToString(), AccentColor = GamePalette.NecroCyan };
                AddPaletteButton(panel, startY - i * stepY, new PaletteItem
                {
                    IsSkeleton = true,
                    SkeletonCardIndex = i,
                    Label = info.DisplayName,
                    Hotkey = info.HotkeyLabel,
                    Archetype = info.Archetype,
                    AccentColor = info.AccentColor
                });
            }
        }

        private void BuildRightHumanPanel(RectTransform root)
        {
            var run = GameRunManager.Instance;
            var panel = CreateCard("HumanPalette", root, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(226f, 544f),
                GamePalette.WithAlpha(GamePalette.PanelDark, 0.92f), GamePalette.PanelBorder);

            CreateLabel("Header", panel, "HUMANS (DEFENDERS)", 15f, GamePalette.BloodCrimson, FontStyles.Bold,
                new Vector2(0.5f, 0.955f), new Vector2(208f, 26f));

            float startY = 204f;
            float stepY = 68f;
            for (int i = 0; i < HumanRoster.Length; i++)
            {
                var kind = HumanRoster[i];
                UnitArchetypeData arch = GetGuardArchetypeData(run, kind);
                string label = arch != null ? arch.displayName : kind.ToString();
                Color accent = kind == BattleGridManager.GuardArchetype.Priest
                    ? new Color(0.45f, 0.95f, 0.55f, 1f)
                    : (kind == BattleGridManager.GuardArchetype.Wizard
                        ? new Color(0.42f, 0.78f, 1.0f, 1f)
                        : (kind == BattleGridManager.GuardArchetype.EliteArcher || kind == BattleGridManager.GuardArchetype.Templar
                            ? GamePalette.AmberGold
                            : GamePalette.BloodCrimson));

                AddPaletteButton(panel, startY - i * stepY, new PaletteItem
                {
                    IsSkeleton = false,
                    GuardKind = kind,
                    Label = label,
                    Hotkey = "",
                    Archetype = arch,
                    AccentColor = accent
                });
            }
        }

        private void AddPaletteButton(RectTransform parent, float yPos, PaletteItem item)
        {
            int itemIndex = _items.Count;
            var btn = CreateButton($"UnitBtn_{item.Label}", parent, "", new Vector2(0f, yPos), new Vector2(196f, 60f),
                GamePalette.PanelDark, GamePalette.PanelBorder, GamePalette.BoneIvory, 14f, out Image border, out Image inner, out _);
            var btnRt = btn.GetComponent<RectTransform>();

            // Portrait on left
            var portGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
            var portRt = portGo.GetComponent<RectTransform>();
            portRt.SetParent(btnRt, false);
            portRt.anchorMin = portRt.anchorMax = new Vector2(0f, 0.5f);
            portRt.pivot = new Vector2(0.5f, 0.5f);
            portRt.anchoredPosition = new Vector2(28f, 0f);
            portRt.sizeDelta = new Vector2(44f, 44f);
            var portImg = portGo.GetComponent<Image>();
            portImg.preserveAspect = true;
            portImg.raycastTarget = false;
            portImg.sprite = GetPreviewSprite(item.Archetype);

            string title = string.IsNullOrEmpty(item.Hotkey) ? item.Label : $"[{item.Hotkey}] {item.Label}";
            var lbl = CreateLabel("Name", btnRt, title, 14f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.62f, 0.5f), new Vector2(134f, 44f));
            lbl.alignment = TextAlignmentOptions.Left;
            lbl.textWrappingMode = TextWrappingModes.NoWrap;

            item.ButtonRect = btnRt;
            item.BorderImage = border;
            item.InnerImage = inner;
            _items.Add(item);

            btn.onClick.AddListener(() => SelectPaletteItem(itemIndex));
        }

        private static UnitArchetypeData GetGuardArchetypeData(GameRunManager run, BattleGridManager.GuardArchetype kind)
        {
            if (run == null) return null;
            return kind switch
            {
                BattleGridManager.GuardArchetype.Templar => run.templarGuardArchetype,
                BattleGridManager.GuardArchetype.Axeman => run.axemanGuardArchetype,
                BattleGridManager.GuardArchetype.Knight => run.knightGuardArchetype,
                BattleGridManager.GuardArchetype.EliteArcher => run.eliteArcherGuardArchetype,
                BattleGridManager.GuardArchetype.Priest => run.priestGuardArchetype,
                BattleGridManager.GuardArchetype.Wizard => run.wizardGuardArchetype,
                _ => run.archerGuardArchetype != null ? run.archerGuardArchetype : run.soldierGuardArchetype
            };
        }

        private static Sprite GetPreviewSprite(UnitArchetypeData arch)
        {
            if (arch != null && arch.idleClip != null && arch.idleClip.frames != null && arch.idleClip.frames.Length > 0)
                return arch.idleClip.frames[0];
            return RuntimeSpriteFactory.BoneSprite;
        }

        // =====================================================================
        // uGUI HELPERS
        // =====================================================================

        private static RectTransform CreateCard(string name, RectTransform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, Color fillColor, Color borderColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var border = go.GetComponent<Image>();
            border.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            border.color = borderColor;

            var innerGo = new GameObject("Inner", typeof(RectTransform), typeof(Image));
            var innerRt = innerGo.GetComponent<RectTransform>();
            innerRt.SetParent(rt, false);
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(2f, 2f);
            innerRt.offsetMax = new Vector2(-2f, -2f);
            var inner = innerGo.GetComponent<Image>();
            inner.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            inner.color = fillColor;
            inner.raycastTarget = false;
            return rt;
        }

        private static Button CreateButton(string name, RectTransform parent, string label, Vector2 pos, Vector2 size,
            Color fill, Color border, Color textColor, float fontSize,
            out Image borderImg, out Image innerImg, out TextMeshProUGUI labelText)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            borderImg = go.GetComponent<Image>();
            borderImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            borderImg.color = border;

            var innerGo = new GameObject("Inner", typeof(RectTransform), typeof(Image));
            var innerRt = innerGo.GetComponent<RectTransform>();
            innerRt.SetParent(rt, false);
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(2f, 2f);
            innerRt.offsetMax = new Vector2(-2f, -2f);
            innerImg = innerGo.GetComponent<Image>();
            innerImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            innerImg.color = fill;
            innerImg.raycastTarget = false;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = innerImg;

            labelText = null;
            if (!string.IsNullOrEmpty(label))
            {
                labelText = CreateLabel("Label", rt, label, fontSize, textColor, FontStyles.Bold, new Vector2(0.5f, 0.5f), size - new Vector2(8f, 4f));
                labelText.textWrappingMode = TextWrappingModes.NoWrap;
            }
            return btn;
        }

        private static TextMeshProUGUI CreateLabel(string name, RectTransform parent, string text, float size, Color color, FontStyles style, Vector2 anchor, Vector2 boxSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = boxSize;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            var customFont = RuntimeSpriteFactory.M5x7FontAsset;
            if (customFont != null) tmp.font = customFont;
            tmp.text = text;
            tmp.fontSize = customFont != null ? size * 1.08f : size;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            return tmp;
        }
    }
}
