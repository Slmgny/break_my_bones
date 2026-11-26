using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace BreakMyBones
{
    /// <summary>
    /// Complete dark-medieval uGUI shell & HUD for Break My Bones:
    /// - Live-backdrop Title Screen
    /// - Gameplay HUD (Castle HP bar with 75/50/25% threshold markers, Energy bar, Horde count, Bones & Soul Orbs, Zoom/Retreat/Pause)
    /// - Full-screen interactive 12-node branching Necromancer Skill Tree with connecting lines & Run Summary inspector
    /// - Pause/Settings & Victory screens with smooth unscaled fade transitions.
    /// </summary>
    public class GameUiController : MonoBehaviour
    {
        public static GameUiController Instance { get; private set; }

        private Canvas _canvas;
        private CanvasGroup _fadeOverlay;

        // Screen Roots
        private GameObject _titleScreen;
        private GameObject _hudScreen;
        private GameObject _skillTreeScreen;
        private GameObject _pauseScreen;
        private GameObject _victoryScreen;

        // Title animation
        private TextMeshProUGUI _titlePromptPulse;

        // HUD Elements
        private UnityEngine.UI.Image _castleHpFill;
        private TextMeshProUGUI _castleHpText;
        private float _displayedCastleFill = 1f;

        private UnityEngine.UI.Image _energyFill;
        private TextMeshProUGUI _energyText;
        private float _displayedEnergyFill = 1f;

        private TextMeshProUGUI _hordeCountText;
        private TextMeshProUGUI _roundBadgeText;
        private TextMeshProUGUI _hudBoneText;
        private TextMeshProUGUI _hudSoulText;
        private RectTransform _hudBoneBadge;
        private RectTransform _hudSoulBadge;

        private CanvasGroup _milestoneBannerGroup;
        private TextMeshProUGUI _milestoneBannerText;
        private Coroutine _bannerCoroutine;

        // Skill Tree Elements
        private readonly Dictionary<string, NodeWidget> _nodeWidgets = new Dictionary<string, NodeWidget>();
        private readonly List<EdgeWidget> _edgeWidgets = new List<EdgeWidget>();
        private string _selectedNodeId = "necromancy_core";

        private TextMeshProUGUI _treeBoneBalanceText;
        private TextMeshProUGUI _treeSoulBalanceText;
        private TextMeshProUGUI _summaryHeaderText;
        private TextMeshProUGUI _summaryStatsText;
        private TextMeshProUGUI _selectedNodeTitleText;
        private TextMeshProUGUI _selectedNodeLevelText;
        private TextMeshProUGUI _selectedNodeDescText;
        private TextMeshProUGUI _selectedNodeEffectText;
        private UnityEngine.UI.Button _purchaseNodeButton;
        private UnityEngine.UI.Image _purchaseBtnBg;
        private TextMeshProUGUI _purchaseBtnLabel;

        // Victory Screen Elements
        private TextMeshProUGUI _victoryStatsText;

        private class NodeWidget
        {
            public SkillNodeDefinition Def;
            public RectTransform Rect;
            public UnityEngine.UI.Image OuterBorder;
            public UnityEngine.UI.Image InnerFill;
            public UnityEngine.UI.Image CurrencyDot;
            public TextMeshProUGUI TitleLabel;
            public TextMeshProUGUI LevelBadge;
            public UnityEngine.UI.Button Button;
        }

        private class EdgeWidget
        {
            public string ParentId;
            public string ChildId;
            public UnityEngine.UI.Image LineImage;
        }

        private void Awake()
        {
            Instance = this;
            EnsureEventSystem();
            BuildCanvasAndScreens();
        }

        private void Start()
        {
            if (GameRunManager.Instance != null)
            {
                GameRunManager.Instance.StateChanged += OnGameStateChanged;
                GameRunManager.Instance.EnergyChanged += RefreshHudValues;
                GameRunManager.Instance.PickupBanked += OnPickupBanked;
                GameRunManager.Instance.MilestoneBannerRequested += ShowMilestoneBanner;
            }

            if (CastleController.Instance != null)
            {
                CastleController.Instance.HealthChanged += OnCastleHealthChanged;
            }

            if (UpgradeTreeManager.Instance != null)
            {
                UpgradeTreeManager.Instance.CurrencyOrTreeChanged += RefreshAllCurrencyAndTreeViews;
            }

            RefreshAllCurrencyAndTreeViews();
            RefreshHudValues();
            if (GameRunManager.Instance != null)
                ApplyScreenVisibility(GameRunManager.Instance.State, instant: true);
        }

        private void Update()
        {
            if (_titleScreen != null && _titleScreen.activeSelf && _titlePromptPulse != null)
            {
                float a = Mathf.Lerp(0.55f, 1.0f, (Mathf.Sin(Time.unscaledTime * 3.8f) + 1f) * 0.5f);
                _titlePromptPulse.color = GamePalette.WithAlpha(GamePalette.NecroCyan, a);
            }

            if (_hudScreen != null && _hudScreen.activeSelf)
            {
                float targetCastle = CastleController.Instance != null ? CastleController.Instance.HealthRatio : 1f;
                _displayedCastleFill = Mathf.Lerp(_displayedCastleFill, targetCastle, Time.unscaledDeltaTime * 9f);
                if (_castleHpFill != null) _castleHpFill.fillAmount = _displayedCastleFill;

                var run = GameRunManager.Instance;
                if (run != null)
                {
                    float targetEnergy = run.MaxEnergy > 0f ? run.CurrentEnergy / run.MaxEnergy : 0f;
                    _displayedEnergyFill = Mathf.Lerp(_displayedEnergyFill, targetEnergy, Time.unscaledDeltaTime * 11f);
                    if (_energyFill != null) _energyFill.fillAmount = _displayedEnergyFill;
                    if (_hordeCountText != null)
                        _hordeCountText.text = $"Skeletons: <b>{run.ActiveSkeletonCount}</b>   •   Guards: <b>{run.ActiveGuardCount}</b>";
                }
            }
        }

        private void OnGameStateChanged(GameRunState state)
        {
            ApplyScreenVisibility(state, instant: false);
        }

        private void ApplyScreenVisibility(GameRunState state, bool instant)
        {
            if (!instant && _fadeOverlay != null)
            {
                StopAllCoroutines();
                StartCoroutine(FadeTransitionRoutine(state));
                return;
            }

            SetScreensForState(state);
        }

        private System.Collections.IEnumerator FadeTransitionRoutine(GameRunState nextState)
        {
            _fadeOverlay.blocksRaycasts = true;
            yield return Ease.Tween(0.14f, t => _fadeOverlay.alpha = t, Ease.OutCubic, unscaled: true);
            SetScreensForState(nextState);
            yield return Ease.Tween(0.18f, t => _fadeOverlay.alpha = 1f - t, Ease.OutCubic, unscaled: true);
            _fadeOverlay.blocksRaycasts = false;
        }

        private void SetScreensForState(GameRunState state)
        {
            _titleScreen.SetActive(state == GameRunState.Title);
            _hudScreen.SetActive(state == GameRunState.Playing || state == GameRunState.Paused);
            _pauseScreen.SetActive(state == GameRunState.Paused);
            _skillTreeScreen.SetActive(state == GameRunState.SkillTree);
            _victoryScreen.SetActive(state == GameRunState.Victory);

            if (state == GameRunState.Playing)
            {
                _displayedCastleFill = CastleController.Instance != null ? CastleController.Instance.HealthRatio : 1f;
                _displayedEnergyFill = 1f;
                RefreshHudValues();
            }
            else if (state == GameRunState.SkillTree)
            {
                PopulateRunSummaryAndTree();
            }
            else if (state == GameRunState.Victory)
            {
                PopulateVictorySummary();
            }
        }

        private void OnCastleHealthChanged(float cur, float max)
        {
            if (_castleHpText != null)
                _castleHpText.text = $"MAIN CASTLE   {Mathf.CeilToInt(cur)} / {Mathf.CeilToInt(max)}";
        }

        private void OnPickupBanked(CurrencyKind kind, int amount)
        {
            RefreshAllCurrencyAndTreeViews();
            RectTransform badge = kind == CurrencyKind.Bone ? _hudBoneBadge : _hudSoulBadge;
            if (badge != null && badge.gameObject.activeInHierarchy)
            {
                StartCoroutine(Ease.Tween(0.16f, t =>
                {
                    float s = t < 0.5f ? Mathf.Lerp(1f, 1.22f, t * 2f) : Mathf.Lerp(1.22f, 1f, (t - 0.5f) * 2f);
                    badge.localScale = Vector3.one * s;
                }, Ease.OutBack, unscaled: true));
            }
        }

        private void ShowMilestoneBanner(string message, Color accentColor)
        {
            if (_milestoneBannerGroup == null || _milestoneBannerText == null) return;
            if (_bannerCoroutine != null) StopCoroutine(_bannerCoroutine);
            _bannerCoroutine = StartCoroutine(MilestoneBannerRoutine(message, accentColor));
        }

        private System.Collections.IEnumerator MilestoneBannerRoutine(string message, Color accentColor)
        {
            _milestoneBannerText.text = message;
            _milestoneBannerText.color = accentColor;
            _milestoneBannerGroup.gameObject.SetActive(true);
            var rt = _milestoneBannerGroup.GetComponent<RectTransform>();

            yield return Ease.Tween(0.28f, t =>
            {
                _milestoneBannerGroup.alpha = Mathf.Clamp01(t * 1.4f);
                rt.localScale = Vector3.one * Mathf.Lerp(0.65f, 1.0f, t);
            }, Ease.OutBack, unscaled: true);

            float wait = 0f;
            while (wait < 2.2f) { wait += Time.unscaledDeltaTime; yield return null; }

            yield return Ease.Tween(0.25f, t => _milestoneBannerGroup.alpha = 1f - t, Ease.OutCubic, unscaled: true);
            _milestoneBannerGroup.gameObject.SetActive(false);
        }

        public void RefreshHudValues()
        {
            var run = GameRunManager.Instance;
            var upg = UpgradeTreeManager.Instance;
            if (run != null && _energyText != null)
            {
                float cost = upg != null ? upg.SkeletonEnergyCost : 10f;
                _energyText.text = $"ENERGY: {Mathf.FloorToInt(run.CurrentEnergy)} / {Mathf.FloorToInt(run.MaxEnergy)}  <size=78%><color=#9AA7BD>(Cost: {cost:0})</color></size>";
            }
            if (upg != null && _roundBadgeText != null)
            {
                _roundBadgeText.text = $"ROUND {upg.CurrentRound}";
            }
            if (CastleController.Instance != null && _castleHpText != null)
            {
                _castleHpText.text = $"MAIN CASTLE   {Mathf.CeilToInt(CastleController.Instance.CurrentHealth)} / {Mathf.CeilToInt(CastleController.Instance.maxHealth)}";
            }
        }

        public void RefreshAllCurrencyAndTreeViews()
        {
            var upg = UpgradeTreeManager.Instance;
            if (upg == null) return;

            if (_hudBoneText != null) _hudBoneText.text = $"{upg.Bones}";
            if (_hudSoulText != null) _hudSoulText.text = $"{upg.SoulOrbs}";
            if (_treeBoneBalanceText != null) _treeBoneBalanceText.text = $"Bones: <b>{upg.Bones}</b>";
            if (_treeSoulBalanceText != null) _treeSoulBalanceText.text = $"Soul Orbs: <b>{upg.SoulOrbs}</b>";

            RefreshSkillTreeVisuals();
            RefreshSelectedNodeDetails();
        }

        // =====================================================================
        // UI CONSTRUCTION (Clean uGUI 1920x1080 ScaleWithScreenSize)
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

        private void BuildCanvasAndScreens()
        {
            var canvasGo = new GameObject("GameCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();

            var rootRect = canvasGo.GetComponent<RectTransform>();
            BuildTitleScreen(rootRect);
            BuildHudScreen(rootRect);
            BuildSkillTreeScreen(rootRect);
            BuildPauseScreen(rootRect);
            BuildVictoryScreen(rootRect);

            // Topmost transition fade overlay
            var fadeGo = CreatePanel("ScreenTransitionOverlay", rootRect, GamePalette.AbyssBg, stretchFull: true);
            _fadeOverlay = fadeGo.AddComponent<CanvasGroup>();
            _fadeOverlay.alpha = 0f;
            _fadeOverlay.blocksRaycasts = false;
            _fadeOverlay.interactable = false;
        }

        private void BuildTitleScreen(RectTransform parent)
        {
            _titleScreen = CreatePanel("TitleScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.52f), stretchFull: true);
            var root = _titleScreen.GetComponent<RectTransform>();

            var centerCard = CreateCard("TitleHeroCard", root, new Vector2(0.5f, 0.54f), new Vector2(880f, 470f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.90f), GamePalette.PanelBorder);

            CreateText("GenreCaption", centerCard, "REVERSE TOWER DEFENSE  •  NECROMANCER ROGUELITE", 18f, GamePalette.NecroCyan, FontStyles.Bold, new Vector2(0.5f, 0.84f), new Vector2(780f, 34f));
            CreateText("MainTitle", centerCard, "BREAK MY BONES", 64f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.67f), new Vector2(820f, 86f));
            CreateText("SubDesc", centerCard,
                "Summon your skeletal horde from the outer perimeter, smash through chokepoints and guards, and raze the Main Castle.\nEvery fallen siege fuels a deadlier army.",
                20f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.45f), new Vector2(760f, 78f));

            var startBtn = CreateStyledButton("StartSiegeButton", centerCard, "START SIEGE", new Vector2(-155f, -135f), new Vector2(280f, 64f), GamePalette.NecroCyanDim, GamePalette.NecroCyan, GamePalette.TextPrimary, 24f);
            startBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.StartNewRound();
            });

            var treeBtn = CreateStyledButton("OpenTreeFromTitleBtn", centerCard, "SKILL TREE", new Vector2(155f, -135f), new Vector2(280f, 64f), GamePalette.SoulVioletDim, GamePalette.SoulViolet, GamePalette.BoneIvory, 22f);
            treeBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.OpenSkillTreeFromTitle();
            });

            var promptPill = CreateAnchoredCard("BottomPromptPill", root, new Vector2(0.5f, 0.10f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1180f, 44f), GamePalette.WithAlpha(GamePalette.AbyssBg, 0.88f), GamePalette.PanelBorder);
            _titlePromptPulse = CreateText("BottomPrompt", promptPill, "LEFT CLICK / HOLD: SUMMON HORDE   •   SCROLL WHEEL: ZOOM IN / OUT   •   RIGHT DRAG / WASD: PAN CAMERA",
                16f, GamePalette.NecroCyan, FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(1140f, 32f));
        }

        private void BuildHudScreen(RectTransform parent)
        {
            _hudScreen = new GameObject("HudScreen", typeof(RectTransform));
            var rt = _hudScreen.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            StretchFull(rt);

            // 1. TOP-CENTER: Main Castle Boss Health Bar + 75% / 50% / 25% Threshold Markers
            var castlePanel = CreateAnchoredCard("CastleHealthPanel", rt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(660f, 78f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.93f), GamePalette.PanelBorder);

            var barBg = CreateAnchoredCard("CastleBarBg", castlePanel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(620f, 28f), GamePalette.AbyssBg, GamePalette.BloodDark);
            var fillGo = new GameObject("CastleHpFill", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.SetParent(barBg, false);
            StretchFull(fillRt, padding: 3f);
            _castleHpFill = fillGo.GetComponent<UnityEngine.UI.Image>();
            _castleHpFill.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            _castleHpFill.type = UnityEngine.UI.Image.Type.Filled;
            _castleHpFill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            _castleHpFill.fillOrigin = (int)UnityEngine.UI.Image.OriginHorizontal.Left;
            _castleHpFill.color = GamePalette.BloodCrimson;
            _castleHpFill.raycastTarget = false;

            // Threshold ticks at 25%, 50%, 75%
            float[] ticks = { 0.25f, 0.50f, 0.75f };
            foreach (float tk in ticks)
            {
                var tickGo = new GameObject($"Tick_{tk:P0}", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                var trt = tickGo.GetComponent<RectTransform>();
                trt.SetParent(barBg, false);
                trt.anchorMin = new Vector2(tk, 0f);
                trt.anchorMax = new Vector2(tk, 1f);
                trt.pivot = new Vector2(0.5f, 0.5f);
                trt.sizeDelta = new Vector2(3f, 6f);
                var img = tickGo.GetComponent<UnityEngine.UI.Image>();
                img.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                img.color = GamePalette.SoulViolet;
                img.raycastTarget = false;
            }

            _castleHpText = CreateText("CastleHpLabel", castlePanel, "MAIN CASTLE   1200 / 1200", 20f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.73f), new Vector2(600f, 28f));

            // 2. TOP-LEFT: Necromancer Energy Pool & Horde Counter
            var energyPanel = CreateAnchoredCard("EnergyHudPanel", rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(430f, 108f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.93f), GamePalette.PanelBorder);

            _roundBadgeText = CreateText("RoundBadge", energyPanel, "ROUND 1", 16f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.16f, 0.82f), new Vector2(115f, 24f));
            _roundBadgeText.alignment = TextAlignmentOptions.Left;

            _hordeCountText = CreateText("HordeCounter", energyPanel, "Skeletons: 0   •   Guards: 34", 16f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.63f, 0.82f), new Vector2(290f, 24f));
            _hordeCountText.alignment = TextAlignmentOptions.Right;

            var eBarBg = CreateAnchoredCard("EnergyBarBg", energyPanel, new Vector2(0.5f, 0.44f), new Vector2(0.5f, 0.44f), Vector2.zero, new Vector2(394f, 30f), GamePalette.AbyssBg, GamePalette.NecroCyanDim);
            var eFillGo = new GameObject("EnergyFill", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var eFillRt = eFillGo.GetComponent<RectTransform>();
            eFillRt.SetParent(eBarBg, false);
            StretchFull(eFillRt, padding: 3f);
            _energyFill = eFillGo.GetComponent<UnityEngine.UI.Image>();
            _energyFill.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            _energyFill.type = UnityEngine.UI.Image.Type.Filled;
            _energyFill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            _energyFill.color = GamePalette.NecroCyan;
            _energyFill.raycastTarget = false;

            _energyText = CreateText("EnergyValueLabel", energyPanel, "ENERGY: 80 / 80", 17f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.15f), new Vector2(390f, 24f));

            // 3. TOP-RIGHT: Currency Badges + Tactical Camera / Retreat / Pause Buttons
            var rightPanel = CreateAnchoredCard("RightHudPanel", rt, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -24f), new Vector2(430f, 108f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.93f), GamePalette.PanelBorder);

            _hudBoneBadge = CreateCurrencyBadge(rightPanel, "BoneBadge", new Vector2(-108f, 24f), RuntimeSpriteFactory.BoneSprite, GamePalette.BoneIvory, "BONES", out _hudBoneText);
            _hudSoulBadge = CreateCurrencyBadge(rightPanel, "SoulBadge", new Vector2(100f, 24f), RuntimeSpriteFactory.SoulOrbSprite, GamePalette.SoulViolet, "SOULS", out _hudSoulText);

            var zoomBtn = CreateStyledButton("ZoomOverviewBtn", rightPanel, "Map (Tab)", new Vector2(-132f, -28f), new Vector2(130f, 36f), GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.TextPrimary, 15f);
            zoomBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                TacticalCameraController.Instance?.ToggleOverviewZoom();
            });

            var retreatBtn = CreateStyledButton("RetreatBtn", rightPanel, "End Round", new Vector2(4f, -28f), new Vector2(126f, 36f), GamePalette.BloodDark, GamePalette.BloodCrimson, GamePalette.BoneIvory, 15f);
            retreatBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.RetreatAndEndRound();
            });

            var pauseBtn = CreateStyledButton("PauseBtn", rightPanel, "Pause", new Vector2(134f, -28f), new Vector2(118f, 36f), GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.TextPrimary, 15f);
            pauseBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.TogglePause();
            });

            // 4. Milestone Banner (below Castle HP bar)
            var bannerCard = CreateAnchoredCard("MilestoneBanner", rt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -116f), new Vector2(820f, 48f), GamePalette.WithAlpha(GamePalette.AbyssBg, 0.92f), GamePalette.SoulViolet);
            _milestoneBannerGroup = bannerCard.gameObject.AddComponent<CanvasGroup>();
            _milestoneBannerText = CreateText("MilestoneLabel", bannerCard, "", 19f, GamePalette.SoulViolet, FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(780f, 36f));
            bannerCard.gameObject.SetActive(false);

            // 5. Bottom subtle tactical controls bar
            var hintBar = CreateAnchoredCard("BottomHintBar", rt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(1120f, 38f), GamePalette.WithAlpha(GamePalette.AbyssBg, 0.86f), GamePalette.PanelBorder);
            CreateText("HintText", hintBar,
                "Left Click / Hold on Outer Green Ring: Summon Skeletons   •   Scroll: Zoom In / Out   •   Right Drag / WASD: Pan Camera",
                15f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.5f), new Vector2(1080f, 28f));
        }

        private RectTransform CreateCurrencyBadge(RectTransform parent, string name, Vector2 pos, Sprite iconSprite, Color accent, string caption, out TextMeshProUGUI valueLabel)
        {
            var badge = CreateCard(name, parent, new Vector2(0.5f, 0.5f), new Vector2(188f, 42f), GamePalette.AbyssBg, GamePalette.PanelBorder);
            badge.anchoredPosition = pos;

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.SetParent(badge, false);
            iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.anchoredPosition = new Vector2(24f, 0f);
            iconRt.sizeDelta = new Vector2(26f, 26f);
            var img = iconGo.GetComponent<UnityEngine.UI.Image>();
            img.sprite = iconSprite;
            img.preserveAspect = true;
            img.raycastTarget = false;

            var cap = CreateText("Caption", badge, caption, 13f, GamePalette.TextMuted, FontStyles.Bold, new Vector2(0.42f, 0.5f), new Vector2(70f, 24f));
            cap.alignment = TextAlignmentOptions.Left;

            valueLabel = CreateText("Value", badge, "0", 22f, accent, FontStyles.Bold, new Vector2(0.76f, 0.5f), new Vector2(76f, 30f));
            valueLabel.alignment = TextAlignmentOptions.Right;
            return badge;
        }

        private void BuildSkillTreeScreen(RectTransform parent)
        {
            _skillTreeScreen = CreatePanel("SkillTreeScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.92f), stretchFull: true);
            var root = _skillTreeScreen.GetComponent<RectTransform>();

            // Large 86% screen container (1660 x 930)
            var window = CreateCard("SkillTreeWindow", root, new Vector2(0.5f, 0.5f), new Vector2(1660f, 930f), GamePalette.PanelDark, GamePalette.PanelBorder);

            // Header bar
            var header = CreateAnchoredCard("Header", window, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(1620f, 74f), GamePalette.AbyssBg, GamePalette.PanelBorder);
            var hdrTitle = CreateText("TreeHeaderTitle", header, "NECROMANCER DARK ARTS TREE", 30f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.28f, 0.5f), new Vector2(780f, 48f));
            hdrTitle.alignment = TextAlignmentOptions.Left;

            _treeBoneBalanceText = CreateText("TreeBoneBalance", header, "Bones: 0", 24f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.72f, 0.5f), new Vector2(240f, 40f));
            _treeSoulBalanceText = CreateText("TreeSoulBalance", header, "Soul Orbs: 0", 24f, GamePalette.SoulViolet, FontStyles.Bold, new Vector2(0.89f, 0.5f), new Vector2(260f, 40f));

            // Left Pane: Interactive Visual Graph Area (1090 x 804)
            var graphPane = CreateAnchoredCard("GraphCanvasPane", window, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(20f, 20f), new Vector2(1090f, 804f), GamePalette.AbyssBg, GamePalette.PanelBorder);

            // Branch Headers inside Graph Pane
            CreateText("BranchSwarm", graphPane, "SWARM & TIDE PATH", 16f, GamePalette.NecroCyan, FontStyles.Bold, new Vector2(0.21f, 0.94f), new Vector2(260f, 28f));
            CreateText("BranchBrutal", graphPane, "BRUTALITY & HASTE PATH", 16f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.50f, 0.94f), new Vector2(280f, 28f));
            CreateText("BranchUndying", graphPane, "IRON MARROW & HARVEST PATH", 16f, GamePalette.SoulViolet, FontStyles.Bold, new Vector2(0.80f, 0.94f), new Vector2(310f, 28f));

            var edgesLayer = new GameObject("EdgesLayer", typeof(RectTransform)).GetComponent<RectTransform>();
            edgesLayer.SetParent(graphPane, false);
            edgesLayer.anchorMin = edgesLayer.anchorMax = new Vector2(0.5f, 0.5f);
            edgesLayer.anchoredPosition = new Vector2(0f, -24f);
            edgesLayer.sizeDelta = Vector2.zero;

            var nodesLayer = new GameObject("NodesLayer", typeof(RectTransform)).GetComponent<RectTransform>();
            nodesLayer.SetParent(graphPane, false);
            nodesLayer.anchorMin = nodesLayer.anchorMax = new Vector2(0.5f, 0.5f);
            nodesLayer.anchoredPosition = new Vector2(0f, -24f);
            nodesLayer.sizeDelta = Vector2.zero;

            // Right Pane: Round Harvest Summary + Selected Skill Node Inspector (510 x 804)
            var sidePane = CreateAnchoredCard("InspectorSidePane", window, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 20f), new Vector2(510f, 804f), GamePalette.PanelMid, GamePalette.PanelBorder);

            // Round Harvest Box (Top of Side Pane)
            var summaryBox = CreateAnchoredCard("RoundSummaryBox", sidePane, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -18f), new Vector2(474f, 220f), GamePalette.AbyssBg, GamePalette.PanelBorder);
            _summaryHeaderText = CreateText("SummaryTitle", summaryBox, "ROUND HARVEST", 22f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.5f, 0.84f), new Vector2(440f, 34f));
            _summaryStatsText = CreateText("SummaryDetails", summaryBox, "", 17f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.40f), new Vector2(436f, 150f));
            _summaryStatsText.alignment = TextAlignmentOptions.TopLeft;

            // Node Inspector Box (Middle of Side Pane)
            var detailBox = CreateAnchoredCard("SelectedNodeBox", sidePane, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -24f), new Vector2(474f, 390f), GamePalette.PanelDark, GamePalette.PanelBorder);
            _selectedNodeTitleText = CreateText("NodeTitle", detailBox, "", 26f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.86f), new Vector2(434f, 40f));
            _selectedNodeLevelText = CreateText("NodeLevel", detailBox, "", 18f, GamePalette.NecroCyan, FontStyles.Bold, new Vector2(0.5f, 0.74f), new Vector2(434f, 28f));
            _selectedNodeDescText = CreateText("NodeDesc", detailBox, "", 18f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.52f), new Vector2(430f, 110f));
            _selectedNodeEffectText = CreateText("NodeEffect", detailBox, "", 18f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.5f, 0.28f), new Vector2(430f, 56f));

            _purchaseNodeButton = CreateStyledButton("PurchaseUpgradeBtn", detailBox, "UPGRADE", new Vector2(0f, -142f), new Vector2(420f, 60f), GamePalette.NecroCyanDim, GamePalette.NecroCyan, GamePalette.TextPrimary, 21f);
            _purchaseBtnBg = _purchaseNodeButton.GetComponent<UnityEngine.UI.Image>();
            _purchaseBtnLabel = _purchaseNodeButton.GetComponentInChildren<TextMeshProUGUI>();
            _purchaseNodeButton.onClick.AddListener(() =>
            {
                if (!UpgradeTreeManager.Instance.TryPurchase(_selectedNodeId))
                    ProceduralSfx.Instance?.PlayUiClick();
            });

            // Next Siege Button (Bottom of Side Pane)
            var nextRoundBtn = CreateStyledButton("NextRoundSiegeBtn", sidePane, "LAUNCH NEXT SIEGE!", new Vector2(0f, -348f), new Vector2(474f, 74f), GamePalette.BloodCrimson, GamePalette.AmberGold, GamePalette.TextPrimary, 25f);
            nextRoundBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.StartNewRound();
            });

            BuildTreeNodesAndEdges(nodesLayer, edgesLayer);
        }

        private void BuildTreeNodesAndEdges(RectTransform nodesLayer, RectTransform edgesLayer)
        {
            _nodeWidgets.Clear();
            _edgeWidgets.Clear();

            var upg = UpgradeTreeManager.Instance;
            if (upg == null) upg = FindAnyObjectByType<UpgradeTreeManager>();
            if (upg == null) return;

            var list = upg.Nodes;
            // 1. Connecting Lines
            for (int i = 0; i < list.Count; i++)
            {
                var node = list[i];
                if (string.IsNullOrEmpty(node.parentId)) continue;
                var parentNode = upg.GetNode(node.parentId);
                if (parentNode == null) continue;

                var lineGo = new GameObject($"Edge_{parentNode.id}_{node.id}", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                var lrt = lineGo.GetComponent<RectTransform>();
                lrt.SetParent(edgesLayer, false);

                Vector2 diff = node.treeUiPosition - parentNode.treeUiPosition;
                lrt.anchoredPosition = (parentNode.treeUiPosition + node.treeUiPosition) * 0.5f;
                lrt.sizeDelta = new Vector2(diff.magnitude, 5f);
                float angle = Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg;
                lrt.localRotation = Quaternion.Euler(0f, 0f, angle);

                var img = lineGo.GetComponent<UnityEngine.UI.Image>();
                img.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                img.color = GamePalette.PanelBorder;
                img.raycastTarget = false;

                _edgeWidgets.Add(new EdgeWidget { ParentId = parentNode.id, ChildId = node.id, LineImage = img });
            }

            // 2. Node Cards
            for (int i = 0; i < list.Count; i++)
            {
                var def = list[i];
                Vector2 size = def.isKeystone ? new Vector2(192f, 84f) : new Vector2(176f, 76f);

                var borderGo = new GameObject($"Node_{def.id}", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
                var rt = borderGo.GetComponent<RectTransform>();
                rt.SetParent(nodesLayer, false);
                rt.anchoredPosition = def.treeUiPosition;
                rt.sizeDelta = size;

                var outerImg = borderGo.GetComponent<UnityEngine.UI.Image>();
                outerImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                outerImg.color = GamePalette.PanelBorder;

                var innerGo = new GameObject("Inner", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                var innerRt = innerGo.GetComponent<RectTransform>();
                innerRt.SetParent(rt, false);
                StretchFull(innerRt, padding: 3f);
                var innerImg = innerGo.GetComponent<UnityEngine.UI.Image>();
                innerImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                innerImg.color = GamePalette.PanelDark;
                innerImg.raycastTarget = false;

                var dotGo = new GameObject("CurrencyIcon", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                var dotRt = dotGo.GetComponent<RectTransform>();
                dotRt.SetParent(rt, false);
                dotRt.anchorMin = dotRt.anchorMax = new Vector2(0f, 1f);
                dotRt.anchoredPosition = new Vector2(18f, -18f);
                dotRt.sizeDelta = new Vector2(18f, 18f);
                var dotImg = dotGo.GetComponent<UnityEngine.UI.Image>();
                dotImg.sprite = def.costCurrency == CurrencyKind.SoulOrb ? RuntimeSpriteFactory.SoulOrbSprite : RuntimeSpriteFactory.BoneSprite;
                dotImg.preserveAspect = true;
                dotImg.raycastTarget = false;

                var titleTxt = CreateText("Title", rt, def.title, 15f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.54f, 0.64f), new Vector2(size.x - 36f, 38f));
                var lvTxt = CreateText("Level", rt, "Lv 0/5", 14f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.5f, 0.22f), new Vector2(size.x - 16f, 22f));

                var btn = borderGo.GetComponent<UnityEngine.UI.Button>();
                btn.targetGraphic = innerImg;
                string capturedId = def.id;
                btn.onClick.AddListener(() =>
                {
                    _selectedNodeId = capturedId;
                    ProceduralSfx.Instance?.PlayUiClick();
                    RefreshSkillTreeVisuals();
                    RefreshSelectedNodeDetails();
                });

                _nodeWidgets[def.id] = new NodeWidget
                {
                    Def = def,
                    Rect = rt,
                    OuterBorder = outerImg,
                    InnerFill = innerImg,
                    CurrencyDot = dotImg,
                    TitleLabel = titleTxt,
                    LevelBadge = lvTxt,
                    Button = btn
                };
            }
        }

        private void PopulateRunSummaryAndTree()
        {
            var s = GameRunManager.Instance != null ? GameRunManager.Instance.LastRoundSummary : default;
            if (_summaryHeaderText != null)
            {
                _summaryHeaderText.text = s.TotalDamageDealt > 0f ? $"ROUND {s.RoundNumber} HARVEST" : "DARK ARTS PREPARATION";
            }

            if (_summaryStatsText != null)
            {
                if (s.TotalDamageDealt > 0f || s.GuardsSlain > 0)
                {
                    _summaryStatsText.text =
                        $"• Bones Gathered: <color=#F2E8D5><b>+{s.BonesEarned}</b></color> <size=85%>(Damage Bonus: +{s.DamageBonusBones})</size>\n" +
                        $"• Soul Orbs Earned: <color=#C26EFF><b>+{s.SoulOrbsEarned}</b></color>\n" +
                        $"• Guards Slain: <b>{s.GuardsSlain}</b>\n" +
                        $"• Total Siege Damage: <b>{Mathf.RoundToInt(s.TotalDamageDealt)}</b>\n" +
                        $"• Castle Remaining HP: <color=#E34B56><b>{s.LowestCastlePercent:0}%</b></color>";
                }
                else
                {
                    _summaryStatsText.text =
                        "• Harvest <color=#F2E8D5><b>Bones</b></color> from slain courtyard guards.\n" +
                        "• Breach the Castle's <color=#C26EFF><b>75%, 50%, 25%</b></color> HP thresholds for <color=#C26EFF><b>Soul Orbs</b></color>.\n" +
                        "• Select any node to permanently empower your horde!";
                }
            }

            RefreshAllCurrencyAndTreeViews();
        }

        private void RefreshSkillTreeVisuals()
        {
            var upg = UpgradeTreeManager.Instance;
            if (upg == null) return;

            foreach (var edge in _edgeWidgets)
            {
                bool parentBought = upg.GetLevel(edge.ParentId) > 0;
                bool childBought = upg.GetLevel(edge.ChildId) > 0;
                edge.LineImage.color = childBought ? GamePalette.NecroCyan : (parentBought ? GamePalette.PanelBorder : GamePalette.WithAlpha(GamePalette.PanelBorder, 0.35f));
            }

            foreach (var kv in _nodeWidgets)
            {
                var w = kv.Value;
                int lv = upg.GetLevel(w.Def.id);
                bool unlocked = upg.IsNodeUnlocked(w.Def);
                bool maxed = lv >= w.Def.maxLevel;
                bool affordable = upg.CanPurchase(w.Def);
                bool selected = w.Def.id == _selectedNodeId;

                int cost = upg.GetNextLevelCost(w.Def);
                string curTag = w.Def.costCurrency == CurrencyKind.SoulOrb ? "Souls" : "Bones";
                w.LevelBadge.text = maxed ? $"MAX ({lv}/{w.Def.maxLevel})" : $"Lv {lv}/{w.Def.maxLevel}  •  {cost} {curTag}";

                if (selected)
                {
                    w.OuterBorder.color = GamePalette.AmberGold;
                }
                else if (maxed)
                {
                    w.OuterBorder.color = GamePalette.NecroCyan;
                }
                else if (affordable)
                {
                    w.OuterBorder.color = w.Def.isKeystone ? GamePalette.SoulViolet : GamePalette.NecroCyan;
                }
                else
                {
                    w.OuterBorder.color = unlocked ? GamePalette.PanelBorder : GamePalette.WithAlpha(GamePalette.PanelBorder, 0.35f);
                }

                w.InnerFill.color = !unlocked
                    ? GamePalette.WithAlpha(GamePalette.AbyssBg, 0.85f)
                    : (lv > 0 ? GamePalette.PanelMid : GamePalette.PanelDark);

                w.TitleLabel.color = unlocked ? GamePalette.BoneIvory : GamePalette.TextMuted;
                w.LevelBadge.color = maxed ? GamePalette.NecroCyan : (affordable ? GamePalette.AmberGold : GamePalette.TextSecondary);
            }
        }

        private void RefreshSelectedNodeDetails()
        {
            var upg = UpgradeTreeManager.Instance;
            if (upg == null) return;
            var node = upg.GetNode(_selectedNodeId) ?? upg.Nodes[0];
            if (node == null) return;

            int lv = upg.GetLevel(node.id);
            bool unlocked = upg.IsNodeUnlocked(node);
            bool maxed = lv >= node.maxLevel;
            bool canBuy = upg.CanPurchase(node);
            int cost = upg.GetNextLevelCost(node);
            string curName = node.costCurrency == CurrencyKind.SoulOrb ? "Soul Orbs" : "Bones";

            if (_selectedNodeTitleText != null) _selectedNodeTitleText.text = node.title;
            if (_selectedNodeLevelText != null)
                _selectedNodeLevelText.text = maxed ? $"LEVEL {lv} / {node.maxLevel} (MAXED)" : $"LEVEL {lv} / {node.maxLevel}";
            if (_selectedNodeDescText != null) _selectedNodeDescText.text = node.description;
            if (_selectedNodeEffectText != null) _selectedNodeEffectText.text = upg.FormatEffectPreview(node);

            if (_purchaseNodeButton != null)
            {
                _purchaseNodeButton.interactable = canBuy;
                if (maxed)
                {
                    _purchaseBtnLabel.text = "MAX LEVEL";
                    _purchaseBtnBg.color = GamePalette.PanelMid;
                }
                else if (!unlocked)
                {
                    var parentNode = upg.GetNode(node.parentId);
                    _purchaseBtnLabel.text = $"REQUIRES: {(parentNode != null ? parentNode.title : "Parent Node")}";
                    _purchaseBtnBg.color = GamePalette.AbyssBg;
                }
                else
                {
                    _purchaseBtnLabel.text = $"UPGRADE  ({cost} {curName})";
                    _purchaseBtnBg.color = canBuy
                        ? (node.costCurrency == CurrencyKind.SoulOrb ? GamePalette.SoulVioletDim : GamePalette.NecroCyanDim)
                        : GamePalette.AbyssBg;
                }
            }
        }

        private void BuildPauseScreen(RectTransform parent)
        {
            _pauseScreen = CreatePanel("PauseScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.80f), stretchFull: true);
            var root = _pauseScreen.GetComponent<RectTransform>();

            var card = CreateCard("PauseCard", root, new Vector2(0.5f, 0.5f), new Vector2(560f, 540f), GamePalette.PanelDark, GamePalette.PanelBorder);
            CreateText("PauseTitle", card, "GAME PAUSED", 34f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.86f), new Vector2(480f, 48f));

            // Audio Sliders
            CreateVolumeSlider(card, "Ambience", new Vector2(0f, 110f), 0.45f, v => ProceduralSfx.Instance?.SetMusicGain(v));
            CreateVolumeSlider(card, "SFX Volume", new Vector2(0f, 35f), 0.75f, v => ProceduralSfx.Instance?.SetSfxGain(v));

            var resumeBtn = CreateStyledButton("ResumeBtn", card, "RESUME", new Vector2(0f, -55f), new Vector2(380f, 56f), GamePalette.NecroCyanDim, GamePalette.NecroCyan, GamePalette.TextPrimary, 21f);
            resumeBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.TogglePause();
            });

            var endRoundBtn = CreateStyledButton("PauseToTreeBtn", card, "END ROUND & SKILL TREE", new Vector2(0f, -125f), new Vector2(380f, 52f), GamePalette.SoulVioletDim, GamePalette.SoulViolet, GamePalette.BoneIvory, 18f);
            endRoundBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.RetreatAndEndRound();
            });

            var titleBtn = CreateStyledButton("BackToTitleBtn", card, "MAIN MENU", new Vector2(0f, -192f), new Vector2(380f, 50f), GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.TextSecondary, 18f);
            titleBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.EnterTitleState();
            });
        }

        private void CreateVolumeSlider(RectTransform parent, string label, Vector2 anchoredPos, float initial, System.Action<float> onChanged)
        {
            var row = new GameObject($"Slider_{label}", typeof(RectTransform)).GetComponent<RectTransform>();
            row.SetParent(parent, false);
            row.anchorMin = row.anchorMax = new Vector2(0.5f, 0.5f);
            row.anchoredPosition = anchoredPos;
            row.sizeDelta = new Vector2(420f, 52f);

            var lbl = CreateText("Label", row, label, 18f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.22f, 0.5f), new Vector2(160f, 32f));
            lbl.alignment = TextAlignmentOptions.Left;

            var sliderGo = new GameObject("Slider", typeof(RectTransform), typeof(UnityEngine.UI.Slider));
            var srt = sliderGo.GetComponent<RectTransform>();
            srt.SetParent(row, false);
            srt.anchorMin = srt.anchorMax = new Vector2(0.70f, 0.5f);
            srt.sizeDelta = new Vector2(220f, 24f);

            var bg = CreatePanel("Bg", srt, GamePalette.AbyssBg, stretchFull: true);
            bg.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, -10f);

            var fillArea = new GameObject("FillArea", typeof(RectTransform)).GetComponent<RectTransform>();
            fillArea.SetParent(srt, false);
            StretchFull(fillArea, padding: 4f);

            var fill = CreatePanel("Fill", fillArea, GamePalette.NecroCyan, stretchFull: true).GetComponent<RectTransform>();

            var handle = new GameObject("Handle", typeof(RectTransform), typeof(UnityEngine.UI.Image)).GetComponent<RectTransform>();
            handle.SetParent(srt, false);
            handle.sizeDelta = new Vector2(18f, 26f);
            var hImg = handle.GetComponent<UnityEngine.UI.Image>();
            hImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            hImg.color = GamePalette.BoneIvory;

            var slider = sliderGo.GetComponent<UnityEngine.UI.Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = initial;
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = hImg;
            slider.onValueChanged.AddListener(v => onChanged?.Invoke(v));
        }

        private void BuildVictoryScreen(RectTransform parent)
        {
            _victoryScreen = CreatePanel("VictoryScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.88f), stretchFull: true);
            var root = _victoryScreen.GetComponent<RectTransform>();

            var card = CreateCard("VictoryCard", root, new Vector2(0.5f, 0.5f), new Vector2(760f, 520f), GamePalette.PanelDark, GamePalette.AmberGold);
            CreateText("VictoryCaption", card, "STRONGHOLD FALLEN! THE BONE LEGION TRIUMPHS!", 19f, GamePalette.NecroCyan, FontStyles.Bold, new Vector2(0.5f, 0.86f), new Vector2(680f, 32f));
            CreateText("VictoryMain", card, "CASTLE DESTROYED!", 54f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.5f, 0.72f), new Vector2(680f, 68f));

            _victoryStatsText = CreateText("VictoryStats", card, "", 20f, GamePalette.BoneIvory, FontStyles.Normal, new Vector2(0.5f, 0.45f), new Vector2(640f, 150f));

            var keepPlayingBtn = CreateStyledButton("ContinueSkillTreeBtn", card, "SKILL TREE (CONTINUE)", new Vector2(-155f, -175f), new Vector2(300f, 62f), GamePalette.SoulVioletDim, GamePalette.SoulViolet, GamePalette.BoneIvory, 18f);
            keepPlayingBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                SetScreensForState(GameRunState.SkillTree);
            });

            var againBtn = CreateStyledButton("ReplaySiegeBtn", card, "SIEGE AGAIN!", new Vector2(165f, -175f), new Vector2(280f, 62f), GamePalette.NecroCyanDim, GamePalette.NecroCyan, GamePalette.TextPrimary, 20f);
            againBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.StartNewRound();
            });
        }

        private void PopulateVictorySummary()
        {
            var s = GameRunManager.Instance != null ? GameRunManager.Instance.LastRoundSummary : default;
            if (_victoryStatsText != null)
            {
                _victoryStatsText.text =
                    $"The Main Castle was razed to the ground on <b>Round {s.RoundNumber}</b>!\n\n" +
                    $"Bones Gathered: <color=#F2E8D5><b>+{s.BonesEarned}</b></color>   •   Soul Orbs: <color=#C26EFF><b>+{s.SoulOrbsEarned}</b></color>\n" +
                    $"Guards Slain: <b>{s.GuardsSlain}</b>   •   Total Siege Damage: <b>{Mathf.RoundToInt(s.TotalDamageDealt)}</b>";
            }
        }

        // =====================================================================
        // UI HELPER PRIMITIVES
        // =====================================================================

        private static GameObject CreatePanel(string name, RectTransform parent, Color color, bool stretchFull)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            if (stretchFull) StretchFull(rt);
            var img = go.GetComponent<UnityEngine.UI.Image>();
            img.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            img.color = color;
            return go;
        }

        private static RectTransform CreateCard(string name, RectTransform parent, Vector2 anchor, Vector2 size, Color fill, Color border)
        {
            return CreateAnchoredCard(name, parent, anchor, anchor, Vector2.zero, size, fill, border);
        }

        private static RectTransform CreateAnchoredCard(string name, RectTransform parent, Vector2 anchorPoint, Vector2 pivot, Vector2 anchoredPos, Vector2 size, Color fill, Color border)
        {
            var borderGo = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rt = borderGo.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorPoint;
            rt.anchorMax = anchorPoint;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            var bImg = borderGo.GetComponent<UnityEngine.UI.Image>();
            bImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            bImg.color = border;

            var fillGo = new GameObject("Surface", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var fRt = fillGo.GetComponent<RectTransform>();
            fRt.SetParent(rt, false);
            StretchFull(fRt, padding: 2f);

            var fImg = fillGo.GetComponent<UnityEngine.UI.Image>();
            fImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            fImg.color = fill;

            return rt;
        }

        private static TextMeshProUGUI CreateText(string name, RectTransform parent, string content, float fontSize, Color color, FontStyles style, Vector2 anchor, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = content;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static UnityEngine.UI.Button CreateStyledButton(string name, RectTransform parent, string label, Vector2 centerOffset, Vector2 size, Color bgColor, Color borderColor, Color textColor, float fontSize)
        {
            var borderGo = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rt = borderGo.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = centerOffset;
            rt.sizeDelta = size;

            var bImg = borderGo.GetComponent<UnityEngine.UI.Image>();
            bImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            bImg.color = borderColor;
            bImg.raycastTarget = false;

            var fillGo = new GameObject("BtnFill", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
            var fRt = fillGo.GetComponent<RectTransform>();
            fRt.SetParent(rt, false);
            StretchFull(fRt, padding: 2f);

            var fImg = fillGo.GetComponent<UnityEngine.UI.Image>();
            fImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            fImg.color = bgColor;

            var btn = fillGo.GetComponent<UnityEngine.UI.Button>();
            btn.targetGraphic = fImg;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.22f, 1.22f, 1.22f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.65f);
            colors.fadeDuration = 0.12f;
            btn.colors = colors;

            CreateText("Label", fRt, label, fontSize, textColor, FontStyles.Bold, new Vector2(0.5f, 0.5f), size - new Vector2(12f, 6f));
            return btn;
        }

        private static void StretchFull(RectTransform rt, float padding = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padding, padding);
            rt.offsetMax = new Vector2(-padding, -padding);
        }
    }
}
