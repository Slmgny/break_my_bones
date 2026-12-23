using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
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
        private GameObject _roundSummaryScreen;
        private GameObject _skillTreeScreen;
        private GameObject _pauseScreen;
        private GameObject _victoryScreen;
        private GameObject _resetConfirmModal;
        private GameObject _resetTreeConfirmModal;
        private GameObject _titleSettingsModal;
        private GameObject _upgradeDraftModal;
        private UnityEngine.UI.Slider _titleMusicSlider;
        private UnityEngine.UI.Slider _titleSfxSlider;
        private UnityEngine.UI.Slider _pauseMusicSlider;
        private UnityEngine.UI.Slider _pauseSfxSlider;

        // Round Summary Screen Elements
        private TextMeshProUGUI _rsTitleText;
        private TextMeshProUGUI _rsTierValue;
        private TextMeshProUGUI _rsTierSubText;
        private TextMeshProUGUI _rsDurationValue;
        private TextMeshProUGUI _rsKillsValue;
        private TextMeshProUGUI _rsDamageValue;
        private TextMeshProUGUI _rsBonesValue;
        private TextMeshProUGUI _rsSoulsValue;
        private RectTransform _rsUnitRowsContainer;
        private GameObject _rsEmptyUnitsLabel;

        // Run Upgrades Draft & Active Viewer
        private TextMeshProUGUI _draftTitleText;
        private TextMeshProUGUI _draftSubtitleText;
        private readonly List<DraftCardWidget> _draftCards = new List<DraftCardWidget>();
        private UnityEngine.UI.Button _hudUpgradesToggleBtn;
        private TextMeshProUGUI _hudUpgradesToggleLabel;
        private GameObject _hudUpgradesDrawer;
        private RectTransform _hudUpgradesCardContainer;
        private GameObject _hudUpgradesEmptyLabel;
        private TextMeshProUGUI _pauseUpgradesHeaderText;
        private TextMeshProUGUI _pauseUpgradesListText;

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

        // Bottom Summon Card Bar
        private readonly List<SummonCardWidget> _summonCards = new List<SummonCardWidget>();
        private bool _wasSummonOnCooldown;
        private float _cardReadyPopTimer;

        // Skill Tree Elements
        private SkillTreeCanvasController _skillTreeCanvas;
        private string _selectedNodeId = "necromancy_core";

        private TextMeshProUGUI _treeBoneBalanceText;
        private TextMeshProUGUI _treeSoulBalanceText;
        private TextMeshProUGUI _summaryHeaderText;
        private TextMeshProUGUI _summaryStatsText;
        private Image _selectedNodePreviewUnit;
        private Image _selectedNodePreviewUnitRight;
        private Image _selectedNodePreviewBadge;
        private TextMeshProUGUI _selectedNodeTitleText;
        private TextMeshProUGUI _selectedNodeLevelText;
        private TextMeshProUGUI _selectedNodeDescText;
        private TextMeshProUGUI _selectedNodeEffectText;
        private UnityEngine.UI.Button _purchaseNodeButton;
        private UnityEngine.UI.Image _purchaseBtnBg;
        private TextMeshProUGUI _purchaseBtnLabel;
        private UnityEngine.UI.Button _resetTreeButton;
        private TextMeshProUGUI _resetTreeBtnLabel;

        // Victory Screen Elements
        private TextMeshProUGUI _victoryStatsText;

        private class SummonCardWidget
        {
            public int Index;
            public RectTransform Rect;
            public UnityEngine.UI.Image OuterBorder;
            public GameObject SelectedOutline;
            public UnityEngine.UI.Image Portrait;
            public UnityEngine.UI.Image CooldownOverlay;
            public TextMeshProUGUI CooldownText;
            public TextMeshProUGUI HotkeyLabel;
            public TextMeshProUGUI CostLabel;
            public TextMeshProUGUI NameLabel;
            public GameObject LockedBadge;
            public UnityEngine.UI.Button Button;
            public float BaseY;
        }

        private class DraftCardWidget
        {
            public RunUpgradeDefinition BoundDef;
            public GameObject Root;
            public UnityEngine.UI.Image OuterBorder;
            public UnityEngine.UI.Image HeaderBg;
            public TextMeshProUGUI CategoryRarityText;
            public TextMeshProUGUI NameText;
            public TextMeshProUGUI TagsText;
            public TextMeshProUGUI MetaText;
            public TextMeshProUGUI EffectText;
            public TextMeshProUGUI CostText;
            public UnityEngine.UI.Button Button;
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
                GameRunManager.Instance.SelectedCardChanged += OnSelectedCardChanged;
                GameRunManager.Instance.PickupBanked += OnPickupBanked;
                GameRunManager.Instance.MilestoneBannerRequested += ShowMilestoneBanner;
                GameRunManager.Instance.UpgradeDraftOpened += OnUpgradeDraftOpened;
                GameRunManager.Instance.UpgradeDraftClosed += OnUpgradeDraftClosed;
            }

            if (CastleController.Instance != null)
            {
                CastleController.Instance.HealthChanged += OnCastleHealthChanged;
            }

            if (UpgradeTreeManager.Instance != null)
            {
                UpgradeTreeManager.Instance.CurrencyOrTreeChanged += RefreshAllCurrencyAndTreeViews;
            }

            if (RunUpgradeManager.Instance != null)
            {
                RunUpgradeManager.Instance.ActiveUpgradesChanged += RefreshRunUpgradesViews;
            }

            RefreshAllCurrencyAndTreeViews();
            RefreshHudValues();
            RefreshSummonCardBar();
            RefreshRunUpgradesViews();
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
                UpdateSummonCardCooldowns();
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
            if (_roundSummaryScreen != null) _roundSummaryScreen.SetActive(state == GameRunState.RoundSummary);
            _skillTreeScreen.SetActive(state == GameRunState.SkillTree);
            _victoryScreen.SetActive(state == GameRunState.Victory);
            if (_resetConfirmModal != null) _resetConfirmModal.SetActive(false);
            if (_resetTreeConfirmModal != null) _resetTreeConfirmModal.SetActive(false);
            if (_titleSettingsModal != null) _titleSettingsModal.SetActive(false);
            if (state != GameRunState.Playing && _hudUpgradesDrawer != null) _hudUpgradesDrawer.SetActive(false);
            if (state != GameRunState.Playing && state != GameRunState.Paused && _upgradeDraftModal != null) _upgradeDraftModal.SetActive(false);
            if (state == GameRunState.Paused)
            {
                SyncVolumeSliders();
                RefreshRunUpgradesViews();
            }

            if (state == GameRunState.Playing)
            {
                _displayedCastleFill = CastleController.Instance != null ? CastleController.Instance.HealthRatio : 1f;
                _displayedEnergyFill = 1f;
                RefreshHudValues();
                RefreshSummonCardBar();
            }
            else if (state == GameRunState.RoundSummary)
            {
                PopulateRoundSummaryScreen();
            }
            else if (state == GameRunState.SkillTree)
            {
                _skillTreeCanvas?.ResetView();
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
            {
                string title = CastleController.Instance != null ? CastleController.Instance.DisplayTitle : "MAIN CASTLE";
                _castleHpText.text = $"{title}   {Mathf.CeilToInt(cur):N0} / {Mathf.CeilToInt(max):N0}";
            }
        }

        private void OnPickupBanked(CurrencyKind kind, int amount)
        {
            if (kind == CurrencyKind.Energy) return;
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
            _milestoneBannerText.color = Color.white;
            var rt = _milestoneBannerGroup.GetComponent<RectTransform>();
            const float startY = -155f;
            rt.anchoredPosition = new Vector2(0f, startY);
            rt.localScale = Vector3.one * 0.90f;
            _milestoneBannerGroup.alpha = 0f;
            _milestoneBannerGroup.gameObject.SetActive(true);

            // Phase 1: Crisp pop-in while lifting slightly
            yield return Ease.Tween(0.18f, t =>
            {
                _milestoneBannerGroup.alpha = t;
                rt.localScale = Vector3.one * Mathf.Lerp(0.90f, 1.0f, t);
                rt.anchoredPosition = new Vector2(0f, Mathf.Lerp(startY, -148f, t));
            }, Ease.OutCubic, unscaled: true);

            // Phase 2: Clear readable hold drifting smoothly upward
            yield return Ease.Tween(0.85f, t =>
            {
                rt.anchoredPosition = new Vector2(0f, Mathf.Lerp(-148f, -138f, t));
            }, Ease.OutCubic, unscaled: true);

            // Phase 3: Graceful float-up and slow fade-out
            yield return Ease.Tween(1.35f, t =>
            {
                _milestoneBannerGroup.alpha = 1f - t;
                rt.anchoredPosition = new Vector2(0f, Mathf.Lerp(-138f, -96f, t));
            }, Ease.OutCubic, unscaled: true);

            _milestoneBannerGroup.gameObject.SetActive(false);
        }

        private void OnSelectedCardChanged(int cardIndex)
        {
            RefreshHudValues();
            RefreshSummonCardBar();
        }

        public void RefreshHudValues()
        {
            var run = GameRunManager.Instance;
            var upg = UpgradeTreeManager.Instance;
            if (run != null && _energyText != null)
            {
                var cardInfo = run.GetCardInfo(run.SelectedCardIndex);
                float cost = run.GetCardEnergyCost(run.SelectedCardIndex);
                _energyText.text = $"ENERGY: {Mathf.FloorToInt(run.CurrentEnergy)} / {Mathf.FloorToInt(run.MaxEnergy)}  ({cardInfo.DisplayName}: {cost:0})";
            }
            if (upg != null && _roundBadgeText != null)
            {
                bool showBest = run != null && run.useTieredArenaMode && upg.BestTierReached > 0;
                _roundBadgeText.text = showBest
                    ? $"ROUND {upg.CurrentRound}  •  BEST T{upg.BestTierReached}"
                    : $"ROUND {upg.CurrentRound}";
            }
            if (CastleController.Instance != null && _castleHpText != null)
            {
                _castleHpText.text = $"{CastleController.Instance.DisplayTitle}   {Mathf.CeilToInt(CastleController.Instance.CurrentHealth):N0} / {Mathf.CeilToInt(CastleController.Instance.maxHealth):N0}";
            }
            RefreshSummonCardBar();
        }

        public void RefreshAllCurrencyAndTreeViews()
        {
            var upg = UpgradeTreeManager.Instance;
            if (upg == null) return;

            if (_hudBoneText != null) _hudBoneText.text = $"{upg.Bones}";
            if (_hudSoulText != null) _hudSoulText.text = $"{upg.SoulOrbs}";
            if (_treeBoneBalanceText != null) _treeBoneBalanceText.text = $"Bones: <b>{upg.Bones}</b>";
            if (_treeSoulBalanceText != null) _treeSoulBalanceText.text = $"Stars: <b>{upg.SoulOrbs}</b>";
            if (_roundBadgeText != null)
            {
                bool showBest = GameRunManager.Instance != null && GameRunManager.Instance.useTieredArenaMode && upg.BestTierReached > 0;
                _roundBadgeText.text = showBest ? $"ROUND {upg.CurrentRound}  •  BEST T{upg.BestTierReached}" : $"ROUND {upg.CurrentRound}";
            }

            RefreshSkillTreeVisuals();
            RefreshSelectedNodeDetails();
            RefreshSummonCardBar();
            if (_resetTreeButton != null)
            {
                bool hasNodes = upg.HasAnyPurchasedNodes();
                _resetTreeButton.interactable = hasNodes;
                if (_resetTreeBtnLabel != null)
                    _resetTreeBtnLabel.color = hasNodes ? GamePalette.BoneIvory : GamePalette.TextMuted;
            }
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
            BuildRoundSummaryScreen(rootRect);
            BuildSkillTreeScreen(rootRect);
            BuildPauseScreen(rootRect);
            BuildVictoryScreen(rootRect);
            BuildResetConfirmModal(rootRect);
            BuildResetTreeConfirmModal(rootRect);
            BuildTitleSettingsModal(rootRect);
            BuildUpgradeDraftModal(rootRect);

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

            _titlePromptPulse = null;

            var window = new GameObject("TitleHeroCard", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            window.SetParent(root, false);
            window.anchorMin = window.anchorMax = new Vector2(0.5f, 0.5f);
            window.pivot = new Vector2(0.5f, 0.5f);
            window.anchoredPosition = Vector2.zero;
            window.sizeDelta = new Vector2(560f, 580f);
            var winImg = window.GetComponent<Image>();
            winImg.sprite = RuntimeSpriteFactory.DarkAgesTitleBox;
            winImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            winImg.pixelsPerUnitMultiplier = 0.45f;
            winImg.color = Color.white;

            var title = CreateText("MainTitle", window, "BREAK MY BONES", 56f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Normal, new Vector2(0.5f, 0.80f), new Vector2(490f, 84f));
            title.fontSize = 62f;

            var dividerGo = new GameObject("TitleDivider", typeof(RectTransform), typeof(Image));
            var divRt = dividerGo.GetComponent<RectTransform>();
            divRt.SetParent(window, false);
            divRt.anchorMin = divRt.anchorMax = new Vector2(0.5f, 0.68f);
            divRt.pivot = new Vector2(0.5f, 0.5f);
            divRt.anchoredPosition = Vector2.zero;
            divRt.sizeDelta = new Vector2(360f, 2f);
            var divImg = dividerGo.GetComponent<Image>();
            divImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            divImg.color = new Color(0.50f, 0.48f, 0.44f, 0.65f);
            divImg.raycastTarget = false;

            CreateClassicMenuButton("StartSiegeButton", window, "START SIEGE", new Vector2(0f, 54f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.StartNewRound();
            });

            CreateClassicMenuButton("OpenTreeFromTitleBtn", window, "SKILL TREE", new Vector2(0f, 0f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.OpenSkillTreeFromTitle();
            });

            CreateClassicMenuButton("TitleSettingsBtn", window, "SETTINGS", new Vector2(0f, -54f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                if (_titleSettingsModal != null)
                {
                    SyncVolumeSliders();
                    _titleSettingsModal.transform.SetAsLastSibling();
                    _titleSettingsModal.SetActive(true);
                }
            });

            CreateClassicMenuButton("TitleSandboxTestBtn", window, "SANDBOX TEST", new Vector2(0f, -108f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                Time.timeScale = 1f;
                SceneManager.LoadScene("SandboxTest");
            });

            CreateClassicMenuButton("TitleResetProgressBtn", window, "RESET PROGRESS", new Vector2(0f, -162f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                OpenResetConfirmModal();
            });
        }

        private void BuildTitleSettingsModal(RectTransform parent)
        {
            _titleSettingsModal = CreatePanel("TitleSettingsModal", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.78f), stretchFull: true);
            var root = _titleSettingsModal.GetComponent<RectTransform>();

            var card = new GameObject("TitleSettingsCard", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            card.SetParent(root, false);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = Vector2.zero;
            card.sizeDelta = new Vector2(520f, 380f);
            var cardImg = card.GetComponent<Image>();
            cardImg.sprite = RuntimeSpriteFactory.DarkAgesTitleBox;
            cardImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            cardImg.pixelsPerUnitMultiplier = 0.45f;
            cardImg.color = Color.white;

            var title = CreateText("SettingsTitle", card, "SETTINGS", 42f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Normal, new Vector2(0.5f, 0.82f), new Vector2(420f, 52f));
            title.fontSize = 48f;

            float curMusic = ProceduralSfx.Instance != null ? ProceduralSfx.Instance.musicGain : PlayerPrefs.GetFloat("bmb_music_vol", 0.45f);
            float curSfx = ProceduralSfx.Instance != null ? ProceduralSfx.Instance.sfxGain : PlayerPrefs.GetFloat("bmb_sfx_vol", 0.50f);
            _titleMusicSlider = CreateVolumeSlider(card, "Music Volume", new Vector2(0f, 44f), curMusic, v =>
            {
                ProceduralSfx.Instance?.SetMusicGain(v);
                SyncVolumeSliders();
            });
            _titleSfxSlider = CreateVolumeSlider(card, "SFX Volume", new Vector2(0f, -26f), curSfx, v =>
            {
                ProceduralSfx.Instance?.SetSfxGain(v);
                SyncVolumeSliders();
            });

            CreateClassicMenuButton("TitleSettingsBackBtn", card, "BACK", new Vector2(0f, -124f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                _titleSettingsModal.SetActive(false);
            });

            _titleSettingsModal.SetActive(false);
        }

        private static Button CreateClassicMenuButton(string name, RectTransform parent, string labelText, Vector2 offset, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(ClassicMenuButton));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = offset;
            rt.sizeDelta = new Vector2(360f, 48f);

            // Invisible hit-target graphic so hovering anywhere on the line triggers glow
            var hitImg = go.GetComponent<Image>();
            hitImg.color = new Color(0f, 0f, 0f, 0f);
            hitImg.raycastTarget = true;

            var lbl = CreateText("Label", rt, labelText, 30f, new Color(0.72f, 0.70f, 0.65f, 1f), FontStyles.Normal, new Vector2(0.5f, 0.5f), new Vector2(360f, 48f));
            lbl.fontSize = 38f;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = hitImg;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var hover = go.GetComponent<ClassicMenuButton>();
            hover.label = lbl;
            hover.baseText = labelText;
            hover.normalColor = new Color(0.72f, 0.70f, 0.65f, 1f);
            hover.hoverColor = Color.white;
            hover.hoverScale = 1.08f;

            return btn;
        }

        private void BuildHudScreen(RectTransform parent)
        {
            _hudScreen = new GameObject("HudScreen", typeof(RectTransform));
            var rt = _hudScreen.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            StretchFull(rt);

            // 1. TOP-CENTER: Main Castle Boss Health Bar + 75% / 50% / 25% Threshold Markers (32x32-Tilesheet_3)
            var castlePanel = CreateAnchoredCard("CastleHealthPanel", rt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(660f, 82f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.93f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(castlePanel.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);

            var barBg = CreateAnchoredCard("CastleBarBg", castlePanel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(616f, 28f), GamePalette.AbyssBg, GamePalette.BloodDark);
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

            _castleHpText = CreateText("CastleHpLabel", castlePanel, "MAIN CASTLE   1,200 / 1,200", 18.5f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.73f), new Vector2(632f, 28f));
            _castleHpText.textWrappingMode = TextWrappingModes.NoWrap;

            // 2. TOP-LEFT: Necromancer Energy Pool & Horde Counter (32x32-Tilesheet_3)
            var energyPanel = CreateAnchoredCard("EnergyHudPanel", rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(436f, 112f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.93f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(energyPanel.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);

            _roundBadgeText = CreateText("RoundBadge", energyPanel, "ROUND 1", 20f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.80f), new Vector2(394f, 30f));
            _roundBadgeText.alignment = TextAlignmentOptions.Left;
            _roundBadgeText.textWrappingMode = TextWrappingModes.NoWrap;

            _hordeCountText = null;

            var eBarBg = CreateAnchoredCard("EnergyBarBg", energyPanel, new Vector2(0.5f, 0.46f), new Vector2(0.5f, 0.46f), Vector2.zero, new Vector2(394f, 28f), GamePalette.AbyssBg, GamePalette.PanelBorder);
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

            _energyText = CreateText("EnergyValueLabel", energyPanel, "ENERGY: 80 / 80", 19f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.17f), new Vector2(398f, 28f));

            // 2b. Compact Run Upgrades Toggle & Drawer below EnergyHudPanel
            _hudUpgradesToggleBtn = CreateStyledButton("HudUpgradesToggleBtn", rt, "UPGRADES (0)", new Vector2(0f, 0f), new Vector2(184f, 32f), GamePalette.PanelDark, GamePalette.PanelBorder, GamePalette.BoneIvory, 13.5f);
            var upgBtnRt = _hudUpgradesToggleBtn.transform.parent.GetComponent<RectTransform>();
            upgBtnRt.anchorMin = upgBtnRt.anchorMax = new Vector2(0f, 1f);
            upgBtnRt.pivot = new Vector2(0f, 1f);
            upgBtnRt.anchoredPosition = new Vector2(28f, -146f);
            _hudUpgradesToggleLabel = _hudUpgradesToggleBtn.GetComponentInChildren<TextMeshProUGUI>();
            _hudUpgradesToggleBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                if (_hudUpgradesDrawer != null)
                    _hudUpgradesDrawer.SetActive(!_hudUpgradesDrawer.activeSelf);
            });
            upgBtnRt.gameObject.SetActive(false);

            var drawerRt = CreateAnchoredCard("HudUpgradesDrawer", rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -184f), new Vector2(440f, 540f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.96f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(drawerRt.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);
            _hudUpgradesDrawer = drawerRt.gameObject;
            CreateText("DrawerTitle", drawerRt, "ACTIVE RUN UPGRADES", 18f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.955f), new Vector2(400f, 28f));

            // Scrollable card list viewport
            var scrollGo = new GameObject("UpgradesScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(RectMask2D));
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.SetParent(drawerRt, false);
            scrollRt.anchorMin = new Vector2(0f, 0f);
            scrollRt.anchorMax = new Vector2(1f, 1f);
            scrollRt.offsetMin = new Vector2(16f, 16f);
            scrollRt.offsetMax = new Vector2(-16f, -46f);
            var scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.color = new Color(0f, 0f, 0f, 0f);
            scrollBg.raycastTarget = true;

            var contentGo = new GameObject("CardsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            _hudUpgradesCardContainer = contentGo.GetComponent<RectTransform>();
            _hudUpgradesCardContainer.SetParent(scrollRt, false);
            _hudUpgradesCardContainer.anchorMin = new Vector2(0f, 1f);
            _hudUpgradesCardContainer.anchorMax = new Vector2(1f, 1f);
            _hudUpgradesCardContainer.pivot = new Vector2(0.5f, 1f);
            _hudUpgradesCardContainer.anchoredPosition = Vector2.zero;
            _hudUpgradesCardContainer.sizeDelta = Vector2.zero;

            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.spacing = 10f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = scrollGo.GetComponent<ScrollRect>();
            scroll.viewport = scrollRt;
            scroll.content = _hudUpgradesCardContainer;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 28f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var emptyLbl = CreateText("EmptyLabel", scrollRt, "No run upgrades selected yet.\nClear Castle Tiers to draft upgrades.", 16f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.5f), new Vector2(360f, 80f));
            _hudUpgradesEmptyLabel = emptyLbl.gameObject;
            _hudUpgradesDrawer.SetActive(false);

            // 3. TOP-RIGHT: Compact Currency Panel ONLY (Map & End Round buttons removed)
            var rightPanel = CreateAnchoredCard("RightHudPanel", rt, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -24f), new Vector2(416f, 66f), GamePalette.WithAlpha(GamePalette.PanelDark, 0.93f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(rightPanel.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);

            // Subtle vertical divider between Bones and Stars
            var curDividerGo = new GameObject("CurrencyDivider", typeof(RectTransform), typeof(Image));
            var curDivRt = curDividerGo.GetComponent<RectTransform>();
            curDivRt.SetParent(rightPanel, false);
            curDivRt.anchorMin = curDivRt.anchorMax = new Vector2(0.5f, 0.5f);
            curDivRt.pivot = new Vector2(0.5f, 0.5f);
            curDivRt.anchoredPosition = Vector2.zero;
            curDivRt.sizeDelta = new Vector2(2f, 34f);
            var curDivImg = curDividerGo.GetComponent<Image>();
            curDivImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            curDivImg.color = new Color(0.55f, 0.53f, 0.48f, 0.45f);
            curDivImg.raycastTarget = false;

            _hudBoneBadge = CreateCurrencyBadge(rightPanel, "BoneBadge", new Vector2(-100f, 0f), RuntimeSpriteFactory.UiBoneIcon, Color.white, "BONES", out _hudBoneText);
            _hudSoulBadge = CreateCurrencyBadge(rightPanel, "SoulBadge", new Vector2(100f, 0f), RuntimeSpriteFactory.StarSprite, Color.white, "STARS", out _hudSoulText);

            // 3b. BOTTOM-RIGHT: End Round Doorway Button (left) + Settings Cogwheel Button (right)
            var endRoundGo = new GameObject("HudEndRoundBtn", typeof(RectTransform), typeof(Image), typeof(Button));
            var endRoundRt = endRoundGo.GetComponent<RectTransform>();
            endRoundRt.SetParent(rt, false);
            endRoundRt.anchorMin = endRoundRt.anchorMax = new Vector2(1f, 0f);
            endRoundRt.pivot = new Vector2(1f, 0f);
            endRoundRt.anchoredPosition = new Vector2(-94f, 22f);
            endRoundRt.sizeDelta = new Vector2(56f, 56f);
            var endRoundFrame = endRoundGo.GetComponent<Image>();
            endRoundFrame.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            endRoundFrame.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            endRoundFrame.pixelsPerUnitMultiplier = 0.50f;
            endRoundFrame.color = Color.white;
            endRoundFrame.raycastTarget = true;

            var doorGo = new GameObject("DoorIcon", typeof(RectTransform), typeof(Image));
            var doorRt = doorGo.GetComponent<RectTransform>();
            doorRt.SetParent(endRoundRt, false);
            doorRt.anchorMin = doorRt.anchorMax = new Vector2(0.5f, 0.5f);
            doorRt.anchoredPosition = Vector2.zero;
            doorRt.sizeDelta = new Vector2(32f, 32f);
            var doorImg = doorGo.GetComponent<Image>();
            doorImg.sprite = RuntimeSpriteFactory.UiExitDoorwayIcon;
            doorImg.preserveAspect = true;
            doorImg.color = Color.white;
            doorImg.raycastTarget = false;

            var endRoundBtn = endRoundGo.GetComponent<Button>();
            endRoundBtn.targetGraphic = endRoundFrame;
            endRoundBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.RetreatAndEndRound();
            });

            var settingsGo = new GameObject("HudSettingsBtn", typeof(RectTransform), typeof(Image), typeof(Button));
            var settingsRt = settingsGo.GetComponent<RectTransform>();
            settingsRt.SetParent(rt, false);
            settingsRt.anchorMin = settingsRt.anchorMax = new Vector2(1f, 0f);
            settingsRt.pivot = new Vector2(1f, 0f);
            settingsRt.anchoredPosition = new Vector2(-28f, 22f);
            settingsRt.sizeDelta = new Vector2(56f, 56f);
            var settingsFrame = settingsGo.GetComponent<Image>();
            settingsFrame.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            settingsFrame.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            settingsFrame.pixelsPerUnitMultiplier = 0.50f;
            settingsFrame.color = Color.white;
            settingsFrame.raycastTarget = true;

            var cogGo = new GameObject("CogIcon", typeof(RectTransform), typeof(Image));
            var cogRt = cogGo.GetComponent<RectTransform>();
            cogRt.SetParent(settingsRt, false);
            cogRt.anchorMin = cogRt.anchorMax = new Vector2(0.5f, 0.5f);
            cogRt.anchoredPosition = Vector2.zero;
            cogRt.sizeDelta = new Vector2(32f, 32f);
            var cogImg = cogGo.GetComponent<Image>();
            cogImg.sprite = RuntimeSpriteFactory.UiSettingsCogIcon;
            cogImg.preserveAspect = true;
            cogImg.color = Color.white;
            cogImg.raycastTarget = false;

            var settingsBtn = settingsGo.GetComponent<Button>();
            settingsBtn.targetGraphic = settingsFrame;
            settingsBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.TogglePause();
            });

            // 4. Frameless floating Milestone Banner (no background box, fades while rising)
            var bannerGo = new GameObject("MilestoneBanner", typeof(RectTransform), typeof(CanvasGroup));
            var bannerRt = bannerGo.GetComponent<RectTransform>();
            bannerRt.SetParent(rt, false);
            bannerRt.anchorMin = bannerRt.anchorMax = new Vector2(0.5f, 1f);
            bannerRt.pivot = new Vector2(0.5f, 1f);
            bannerRt.anchoredPosition = new Vector2(0f, -155f);
            bannerRt.sizeDelta = new Vector2(1100f, 54f);
            _milestoneBannerGroup = bannerGo.GetComponent<CanvasGroup>();
            _milestoneBannerGroup.blocksRaycasts = false;
            _milestoneBannerText = CreateText("MilestoneLabel", bannerRt, "", 23f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(1080f, 48f));
            _milestoneBannerText.textWrappingMode = TextWrappingModes.NoWrap;
            _milestoneBannerText.outlineWidth = 0.22f;
            _milestoneBannerText.outlineColor = new Color32(10, 10, 14, 235);
            bannerGo.SetActive(false);

            // 5. Bottom Skeleton Selection Card Bar (1 / 2 / 3 / 4 / 5) — Bottom hint bar removed
            BuildSummonCardBar(rt);
        }

        private void BuildSummonCardBar(RectTransform hudRoot)
        {
            _summonCards.Clear();

            // Invisible floating container (no outer dock box)
            var dock = new GameObject("SummonCardBar", typeof(RectTransform)).GetComponent<RectTransform>();
            dock.SetParent(hudRoot, false);
            dock.anchorMin = dock.anchorMax = new Vector2(0.5f, 0f);
            dock.pivot = new Vector2(0.5f, 0f);
            dock.anchoredPosition = new Vector2(0f, 24f);
            dock.sizeDelta = new Vector2(760f, 132f);

            var run = GameRunManager.Instance != null ? GameRunManager.Instance : FindAnyObjectByType<GameRunManager>();
            float[] xOffsets = { -296f, -148f, 0f, 148f, 296f };

            for (int i = 0; i < GameRunManager.SkeletonCardCount; i++)
            {
                var info = run != null ? run.GetCardInfo(i) : new SkeletonCardInfo
                {
                    Index = i,
                    DisplayName = i == 1 ? "Archer" : (i == 2 ? "Armored" : (i == 3 ? "Greatsword" : (i == 4 ? "Necromancer" : "Skeleton"))),
                    HotkeyLabel = (i + 1).ToString(),
                    AccentColor = GamePalette.NecroCyan
                };

                var borderGo = new GameObject($"SummonCard_{info.DisplayName}", typeof(RectTransform), typeof(Image), typeof(Button));
                var cardRt = borderGo.GetComponent<RectTransform>();
                cardRt.SetParent(dock, false);
                cardRt.anchorMin = cardRt.anchorMax = new Vector2(0.5f, 0.5f);
                cardRt.pivot = new Vector2(0.5f, 0.5f);
                cardRt.anchoredPosition = new Vector2(xOffsets[i], 0f);
                cardRt.sizeDelta = new Vector2(136f, 124f);

                var outerImg = borderGo.GetComponent<Image>();
                outerImg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
                outerImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
                outerImg.pixelsPerUnitMultiplier = 0.50f;
                outerImg.color = Color.white;
                outerImg.raycastTarget = true;

                // Thin hollow white outline shown ONLY on the selected card
                var selectedOutline = CreateHollowSelectionOutline(cardRt, 136f, 124f, 2f, Color.white);
                selectedOutline.SetActive(false);

                // Top-left hotkey label [1]..[5] (inset cleanly inside frame)
                var hkText = CreateText("HotkeyText", cardRt, info.HotkeyLabel, 19f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.18f, 0.82f), new Vector2(28f, 26f));

                // Top-right bold white energy cost label (inset cleanly inside frame)
                var costText = CreateText("CostText", cardRt, "10", 21f, Color.white, FontStyles.Bold, new Vector2(0.72f, 0.82f), new Vector2(46f, 26f));
                costText.alignment = TextAlignmentOptions.Right;

                // Center unit portrait (shadowless + larger to fill card)
                var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                var portraitRt = portraitGo.GetComponent<RectTransform>();
                portraitRt.SetParent(cardRt, false);
                portraitRt.anchorMin = portraitRt.anchorMax = new Vector2(0.5f, 0.52f);
                portraitRt.pivot = new Vector2(0.5f, 0.5f);
                portraitRt.sizeDelta = new Vector2(82f, 82f);
                var portraitImg = portraitGo.GetComponent<Image>();
                portraitImg.preserveAspect = true;
                portraitImg.raycastTarget = false;
                Sprite previewSprite = info.Archetype != null
                    ? SkillTreeCanvasController.ResolveUnitSprite(info.Archetype.unitId)
                    : null;
                portraitImg.sprite = previewSprite != null ? previewSprite : RuntimeSpriteFactory.UiBoneIcon;

                // Bottom unit name (larger + bold)
                var nameText = CreateText("UnitName", cardRt, info.DisplayName, 18f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.145f), new Vector2(120f, 26f));

                // Shared Cooldown overlay (vertical fill from bottom + countdown seconds)
                var cdGo = new GameObject("CooldownOverlay", typeof(RectTransform), typeof(Image));
                var cdRt = cdGo.GetComponent<RectTransform>();
                cdRt.SetParent(cardRt, false);
                StretchFull(cdRt, padding: 6f);
                var cdImg = cdGo.GetComponent<Image>();
                cdImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                cdImg.color = new Color(0.04f, 0.05f, 0.09f, 0.74f);
                cdImg.type = Image.Type.Filled;
                cdImg.fillMethod = Image.FillMethod.Vertical;
                cdImg.fillOrigin = (int)Image.OriginVertical.Bottom;
                cdImg.raycastTarget = false;
                cdGo.SetActive(false);

                var cdText = CreateText("CooldownText", cardRt, "", 20f, Color.white, FontStyles.Normal, new Vector2(0.5f, 0.54f), new Vector2(120f, 34f));
                cdText.gameObject.SetActive(false);

                // Locked padlock overlay badge
                var lockGo = new GameObject("LockedBadge", typeof(RectTransform), typeof(Image));
                var lockRt = lockGo.GetComponent<RectTransform>();
                lockRt.SetParent(cardRt, false);
                lockRt.anchorMin = lockRt.anchorMax = new Vector2(0.5f, 0.54f);
                lockRt.sizeDelta = new Vector2(34f, 34f);
                var lockImg = lockGo.GetComponent<Image>();
                lockImg.sprite = RuntimeSpriteFactory.UiPadlockIcon;
                lockImg.preserveAspect = true;
                lockImg.color = Color.white;
                lockImg.raycastTarget = false;

                var btn = borderGo.GetComponent<Button>();
                btn.targetGraphic = outerImg;
                btn.transition = Selectable.Transition.None;
                int capturedIndex = i;
                btn.onClick.AddListener(() =>
                {
                    ProceduralSfx.Instance?.PlayUiClick();
                    if (GameRunManager.Instance != null && !GameRunManager.Instance.SelectSkeletonCard(capturedIndex))
                    {
                        var camCtrl = TacticalCameraController.Instance;
                        if (camCtrl != null)
                        {
                            Vector2 worldCenter = camCtrl.transform.position;
                            VfxPoolManager.Instance?.SpawnFloatingText(worldCenter, "Unlock in Skill Tree!", GamePalette.BoneIvory, 0.9f);
                        }
                    }
                });

                _summonCards.Add(new SummonCardWidget
                {
                    Index = i,
                    Rect = cardRt,
                    OuterBorder = outerImg,
                    SelectedOutline = selectedOutline,
                    Portrait = portraitImg,
                    CooldownOverlay = cdImg,
                    CooldownText = cdText,
                    HotkeyLabel = hkText,
                    CostLabel = costText,
                    NameLabel = nameText,
                    LockedBadge = lockGo,
                    Button = btn,
                    BaseY = 0f
                });
            }
        }

        private static GameObject CreateHollowSelectionOutline(RectTransform parent, float width, float height, float thickness, Color color)
        {
            var container = new GameObject("SelectedOutline", typeof(RectTransform));
            var rt = container.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(width, height);

            AddOutlineBar(rt, "Top", new Vector2(0f, height * 0.5f - thickness * 0.5f), new Vector2(width, thickness), color);
            AddOutlineBar(rt, "Bottom", new Vector2(0f, -height * 0.5f + thickness * 0.5f), new Vector2(width, thickness), color);
            AddOutlineBar(rt, "Left", new Vector2(-width * 0.5f + thickness * 0.5f, 0f), new Vector2(thickness, height), color);
            AddOutlineBar(rt, "Right", new Vector2(width * 0.5f - thickness * 0.5f, 0f), new Vector2(thickness, height), color);
            return container;
        }

        private static void AddOutlineBar(RectTransform parent, string name, Vector2 pos, Vector2 size, Color color)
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

        private void UpdateSummonCardCooldowns()
        {
            var run = GameRunManager.Instance;
            if (run == null || _summonCards.Count == 0) return;

            bool onCd = run.IsSummonOnCooldown;
            float ratio = run.SummonCooldownRatio;
            float rem = run.SummonCooldownRemaining;

            if (_wasSummonOnCooldown && !onCd)
                _cardReadyPopTimer = 0.16f;
            _wasSummonOnCooldown = onCd;

            if (_cardReadyPopTimer > 0f)
                _cardReadyPopTimer = Mathf.Max(0f, _cardReadyPopTimer - Time.unscaledDeltaTime);

            for (int i = 0; i < _summonCards.Count; i++)
            {
                var w = _summonCards[i];
                bool unlocked = run.IsCardUnlocked(w.Index);
                bool showCd = unlocked && onCd;

                if (w.CooldownOverlay != null)
                {
                    w.CooldownOverlay.gameObject.SetActive(showCd);
                    if (showCd) w.CooldownOverlay.fillAmount = ratio;
                }

                if (w.CooldownText != null)
                {
                    bool showTxt = showCd && rem >= 0.05f;
                    w.CooldownText.gameObject.SetActive(showTxt);
                    if (showTxt) w.CooldownText.text = $"{rem:0.0}s";
                }

                if (w.Rect != null)
                {
                    if (_cardReadyPopTimer > 0f && unlocked && w.Index == run.SelectedCardIndex)
                    {
                        float s = 1f + Mathf.Sin((_cardReadyPopTimer / 0.16f) * Mathf.PI) * 0.07f;
                        w.Rect.localScale = Vector3.one * s;
                    }
                    else
                    {
                        w.Rect.localScale = Vector3.one;
                    }
                }
            }
        }

        private void RefreshSummonCardBar()
        {
            if (_summonCards.Count == 0) return;
            var run = GameRunManager.Instance;
            if (run == null) return;

            for (int i = 0; i < _summonCards.Count; i++)
            {
                var w = _summonCards[i];
                var info = run.GetCardInfo(w.Index);
                bool unlocked = run.IsCardUnlocked(w.Index);
                bool selected = unlocked && run.SelectedCardIndex == w.Index;
                float cost = run.GetCardEnergyCost(w.Index);
                bool affordable = unlocked && run.CurrentEnergy + 0.001f >= cost;

                if (w.Portrait != null)
                {
                    Sprite previewSprite = info.Archetype != null
                        ? SkillTreeCanvasController.ResolveUnitSprite(info.Archetype.unitId)
                        : null;
                    w.Portrait.sprite = previewSprite != null ? previewSprite : RuntimeSpriteFactory.UiBoneIcon;
                    w.Portrait.color = unlocked
                        ? (affordable ? Color.white : new Color(0.65f, 0.65f, 0.68f, 0.85f))
                        : new Color(0.18f, 0.18f, 0.20f, 0.55f);
                }

                if (w.LockedBadge != null) w.LockedBadge.SetActive(!unlocked);

                w.Rect.anchoredPosition = new Vector2(w.Rect.anchoredPosition.x, selected ? w.BaseY + 10f : w.BaseY);
                if (w.OuterBorder != null)
                {
                    w.OuterBorder.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
                    w.OuterBorder.color = Color.white;
                }
                if (w.SelectedOutline != null) w.SelectedOutline.SetActive(selected);

                w.HotkeyLabel.color = selected ? Color.white : (unlocked ? GamePalette.BoneIvory : GamePalette.TextMuted);
                w.NameLabel.color = unlocked ? (selected ? Color.white : GamePalette.BoneIvory) : GamePalette.TextMuted;

                if (unlocked)
                {
                    w.CostLabel.text = $"{cost:0}";
                    w.CostLabel.color = affordable ? Color.white : GamePalette.TextMuted;
                }
                else
                {
                    w.CostLabel.text = "---";
                    w.CostLabel.color = GamePalette.TextMuted;
                }
            }
        }

        private RectTransform CreateCurrencyBadge(RectTransform parent, string name, Vector2 pos, Sprite iconSprite, Color accent, string caption, out TextMeshProUGUI valueLabel)
        {
            var badge = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            badge.SetParent(parent, false);
            badge.anchorMin = badge.anchorMax = new Vector2(0.5f, 0.5f);
            badge.pivot = new Vector2(0.5f, 0.5f);
            badge.anchoredPosition = pos;
            badge.sizeDelta = new Vector2(188f, 46f);

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.SetParent(badge, false);
            iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.anchoredPosition = new Vector2(20f, 0f);
            iconRt.sizeDelta = new Vector2(28f, 28f);
            var img = iconGo.GetComponent<UnityEngine.UI.Image>();
            img.sprite = iconSprite;
            img.preserveAspect = true;
            img.raycastTarget = false;

            var cap = CreateText("Caption", badge, caption, 17f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Bold, new Vector2(0.43f, 0.5f), new Vector2(76f, 26f));
            cap.alignment = TextAlignmentOptions.Left;

            valueLabel = CreateText("Value", badge, "0", 24f, accent, FontStyles.Bold, new Vector2(0.78f, 0.5f), new Vector2(80f, 32f));
            valueLabel.alignment = TextAlignmentOptions.Right;
            return badge;
        }

        private void BuildRoundSummaryScreen(RectTransform parent)
        {
            _roundSummaryScreen = CreatePanel("RoundSummaryScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.86f), stretchFull: true);
            var root = _roundSummaryScreen.GetComponent<RectTransform>();

            var window = new GameObject("RoundSummaryWindow", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            window.SetParent(root, false);
            window.anchorMin = window.anchorMax = new Vector2(0.5f, 0.5f);
            window.pivot = new Vector2(0.5f, 0.5f);
            window.anchoredPosition = Vector2.zero;
            window.sizeDelta = new Vector2(980f, 740f);
            var winImg = window.GetComponent<Image>();
            winImg.sprite = RuntimeSpriteFactory.DarkAgesTitleBox;
            winImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            winImg.pixelsPerUnitMultiplier = 0.45f;
            winImg.color = Color.white;

            _rsTitleText = CreateText("RsTitle", window, "ROUND 1 SUMMARY", 40f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Bold, new Vector2(0.5f, 0.90f), new Vector2(880f, 52f));
            _rsTitleText.fontSize = 46f;

            var divGo = new GameObject("RsDivider", typeof(RectTransform), typeof(Image));
            var divRt = divGo.GetComponent<RectTransform>();
            divRt.SetParent(window, false);
            divRt.anchorMin = divRt.anchorMax = new Vector2(0.5f, 0.84f);
            divRt.pivot = new Vector2(0.5f, 0.5f);
            divRt.sizeDelta = new Vector2(860f, 2f);
            var divImg = divGo.GetComponent<Image>();
            divImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            divImg.color = new Color(0.50f, 0.48f, 0.44f, 0.65f);
            divImg.raycastTarget = false;

            // Top Metric Strip (5 cards across 880px)
            float[] cardX = { -356f, -184f, -12f, 160f, 342f };
            float[] cardW = { 160f, 160f, 160f, 160f, 184f };

            var tierCard = CreateDarkAgesMetricBox(window, "TierBox", new Vector2(cardX[0], 210f), new Vector2(cardW[0], 98f));
            CreateText("Cap", tierCard, "TIER", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.5f, 0.77f), new Vector2(140f, 22f));
            _rsTierValue = CreateText("Val", tierCard, "Tier 1", 26f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.44f), new Vector2(146f, 34f));
            _rsTierSubText = CreateText("Sub", tierCard, "", 12f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.5f, 0.18f), new Vector2(146f, 18f));

            var timeCard = CreateDarkAgesMetricBox(window, "TimeBox", new Vector2(cardX[1], 210f), new Vector2(cardW[1], 98f));
            CreateText("Cap", timeCard, "TIME", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.5f, 0.77f), new Vector2(140f, 22f));
            _rsDurationValue = CreateText("Val", timeCard, "00:00", 26f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.38f), new Vector2(146f, 34f));

            var killsCard = CreateDarkAgesMetricBox(window, "KillsBox", new Vector2(cardX[2], 210f), new Vector2(cardW[2], 98f));
            CreateText("Cap", killsCard, "SLAIN", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.5f, 0.77f), new Vector2(140f, 22f));
            _rsKillsValue = CreateText("Val", killsCard, "0", 26f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.38f), new Vector2(146f, 34f));

            var dmgCard = CreateDarkAgesMetricBox(window, "DamageBox", new Vector2(cardX[3], 210f), new Vector2(cardW[3], 98f));
            CreateText("Cap", dmgCard, "DAMAGE", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.5f, 0.77f), new Vector2(140f, 22f));
            _rsDamageValue = CreateText("Val", dmgCard, "0", 26f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.38f), new Vector2(146f, 34f));

            var earnedCard = CreateDarkAgesMetricBox(window, "EarnedBox", new Vector2(cardX[4], 210f), new Vector2(cardW[4], 98f));
            CreateText("Cap", earnedCard, "EARNED", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.5f, 0.79f), new Vector2(160f, 22f));

            var bIconGo = new GameObject("BoneIcon", typeof(RectTransform), typeof(Image));
            var bIconRt = bIconGo.GetComponent<RectTransform>();
            bIconRt.SetParent(earnedCard, false);
            bIconRt.anchorMin = bIconRt.anchorMax = new Vector2(0.24f, 0.46f);
            bIconRt.sizeDelta = new Vector2(20f, 20f);
            var bIconImg = bIconGo.GetComponent<Image>();
            bIconImg.sprite = RuntimeSpriteFactory.UiBoneIcon;
            bIconImg.preserveAspect = true;
            bIconImg.raycastTarget = false;
            _rsBonesValue = CreateText("BonesVal", earnedCard, "+0", 20f, Color.white, FontStyles.Bold, new Vector2(0.62f, 0.46f), new Vector2(96f, 26f));
            _rsBonesValue.alignment = TextAlignmentOptions.Left;

            var sIconGo = new GameObject("SoulIcon", typeof(RectTransform), typeof(Image));
            var sIconRt = sIconGo.GetComponent<RectTransform>();
            sIconRt.SetParent(earnedCard, false);
            sIconRt.anchorMin = sIconRt.anchorMax = new Vector2(0.24f, 0.20f);
            sIconRt.sizeDelta = new Vector2(20f, 20f);
            var sIconImg = sIconGo.GetComponent<Image>();
            sIconImg.sprite = RuntimeSpriteFactory.StarSprite;
            sIconImg.preserveAspect = true;
            sIconImg.raycastTarget = false;
            _rsSoulsValue = CreateText("SoulsVal", earnedCard, "+0", 20f, Color.white, FontStyles.Bold, new Vector2(0.62f, 0.20f), new Vector2(96f, 26f));
            _rsSoulsValue.alignment = TextAlignmentOptions.Left;

            // Army Breakdown Box
            var tableBox = CreateDarkAgesMetricBox(window, "UnitBreakdownBox", new Vector2(0f, -52f), new Vector2(880f, 354f));

            var hdrUnit = CreateText("HdrUnit", tableBox, "UNIT", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.18f, 0.90f), new Vector2(220f, 26f));
            hdrUnit.alignment = TextAlignmentOptions.Left;
            CreateText("HdrSum", tableBox, "SUMMONED", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.45f, 0.90f), new Vector2(140f, 26f));
            CreateText("HdrDmg", tableBox, "DAMAGE", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.64f, 0.90f), new Vector2(150f, 26f));
            CreateText("HdrShare", tableBox, "SHARE", 15f, GamePalette.TextSecondary, FontStyles.Bold, new Vector2(0.85f, 0.90f), new Vector2(180f, 26f));

            var hdrLine = new GameObject("HdrLine", typeof(RectTransform), typeof(Image));
            var hrt = hdrLine.GetComponent<RectTransform>();
            hrt.SetParent(tableBox, false);
            hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0.845f);
            hrt.sizeDelta = new Vector2(820f, 2f);
            var himg = hdrLine.GetComponent<Image>();
            himg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            himg.color = new Color(0.42f, 0.40f, 0.36f, 0.55f);
            himg.raycastTarget = false;

            var rowsGo = new GameObject("UnitRows", typeof(RectTransform), typeof(VerticalLayoutGroup));
            _rsUnitRowsContainer = rowsGo.GetComponent<RectTransform>();
            _rsUnitRowsContainer.SetParent(tableBox, false);
            _rsUnitRowsContainer.anchorMin = new Vector2(0.5f, 0.5f);
            _rsUnitRowsContainer.anchorMax = new Vector2(0.5f, 0.5f);
            _rsUnitRowsContainer.pivot = new Vector2(0.5f, 1f);
            _rsUnitRowsContainer.anchoredPosition = new Vector2(0f, 114f);
            _rsUnitRowsContainer.sizeDelta = new Vector2(832f, 276f);
            var rlg = rowsGo.GetComponent<VerticalLayoutGroup>();
            rlg.spacing = 4f;
            rlg.childAlignment = TextAnchor.UpperCenter;
            rlg.childControlWidth = true;
            rlg.childControlHeight = false;
            rlg.childForceExpandWidth = true;
            rlg.childForceExpandHeight = false;

            var emptyUnits = CreateText("EmptyUnits", tableBox, "No skeletons were summoned this round.", 19f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.44f), new Vector2(600f, 40f));
            _rsEmptyUnitsLabel = emptyUnits.gameObject;

            // Bottom Action Buttons (3 Dark Ages framed classic hover buttons)
            CreateRoundSummaryButton("RsSkillTreeBtn", window, "SKILL TREE", new Vector2(-290f, -296f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.OpenSkillTreeAfterRound();
            });
            CreateRoundSummaryButton("RsNextRoundBtn", window, "NEXT ROUND", new Vector2(0f, -296f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.StartNewRound();
            });
            CreateRoundSummaryButton("RsMainMenuBtn", window, "MAIN MENU", new Vector2(290f, -296f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.EnterTitleState();
            });

            _roundSummaryScreen.SetActive(false);
        }

        private static RectTransform CreateDarkAgesMetricBox(RectTransform parent, string name, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            img.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            img.pixelsPerUnitMultiplier = 0.50f;
            img.color = Color.white;
            img.raycastTarget = false;
            return rt;
        }

        private static void CreateRoundSummaryButton(string name, RectTransform parent, string labelText, Vector2 pos, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(ClassicMenuButton));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(256f, 62f);

            var bg = go.GetComponent<Image>();
            bg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            bg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            bg.pixelsPerUnitMultiplier = 0.50f;
            bg.color = Color.white;

            var lbl = CreateText("Label", rt, labelText, 24f, new Color(0.76f, 0.74f, 0.68f, 1f), FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(236f, 48f));
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var hover = go.GetComponent<ClassicMenuButton>();
            hover.label = lbl;
            hover.baseText = labelText;
            hover.normalColor = new Color(0.76f, 0.74f, 0.68f, 1f);
            hover.hoverColor = Color.white;
            hover.hoverScale = 1.05f;
        }

        private void PopulateRoundSummaryScreen()
        {
            var s = GameRunManager.Instance != null ? GameRunManager.Instance.LastRoundSummary : default;

            if (_rsTitleText != null) _rsTitleText.text = $"ROUND {s.RoundNumber} SUMMARY";
            if (_rsTierValue != null) _rsTierValue.text = $"Tier {Mathf.Max(1, s.HighestTierReached)}";
            if (_rsTierSubText != null) _rsTierSubText.text = s.IsNewBestTier ? "NEW BEST!" : "";

            int totalSec = Mathf.Max(0, Mathf.FloorToInt(s.DurationSeconds));
            if (_rsDurationValue != null) _rsDurationValue.text = $"{totalSec / 60:00}:{totalSec % 60:00}";
            if (_rsKillsValue != null) _rsKillsValue.text = $"{s.GuardsSlain:N0}";
            if (_rsDamageValue != null) _rsDamageValue.text = $"{Mathf.RoundToInt(s.TotalDamageDealt):N0}";
            if (_rsBonesValue != null) _rsBonesValue.text = $"+{s.BonesEarned:N0}";
            if (_rsSoulsValue != null) _rsSoulsValue.text = $"+{s.SoulOrbsEarned:N0}";

            if (_rsUnitRowsContainer == null) return;
            for (int i = _rsUnitRowsContainer.childCount - 1; i >= 0; i--)
                Destroy(_rsUnitRowsContainer.GetChild(i).gameObject);

            var stats = s.UnitStats;
            bool hasRows = stats != null && stats.Length > 0;
            if (_rsEmptyUnitsLabel != null) _rsEmptyUnitsLabel.SetActive(!hasRows);
            if (!hasRows) return;

            float totalDmg = 0f;
            for (int i = 0; i < stats.Length; i++) totalDmg += stats[i].DamageDealt;
            if (totalDmg <= 0.01f) totalDmg = 1f;

            for (int i = 0; i < stats.Length; i++)
            {
                var st = stats[i];
                float share = Mathf.Clamp01(st.DamageDealt / totalDmg);

                var rowGo = new GameObject($"UnitRow_{st.UnitId}", typeof(RectTransform));
                var rowRt = rowGo.GetComponent<RectTransform>();
                rowRt.SetParent(_rsUnitRowsContainer, false);
                rowRt.sizeDelta = new Vector2(832f, 52f);

                // Subtle alternating strip
                if (i % 2 == 1)
                {
                    var rowBg = rowGo.AddComponent<Image>();
                    rowBg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                    rowBg.color = new Color(1f, 1f, 1f, 0.035f);
                    rowBg.raycastTarget = false;
                }

                // Shadowless portrait
                var pGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                var pRt = pGo.GetComponent<RectTransform>();
                pRt.SetParent(rowRt, false);
                pRt.anchorMin = pRt.anchorMax = new Vector2(0.055f, 0.5f);
                pRt.sizeDelta = new Vector2(44f, 44f);
                var pImg = pGo.GetComponent<Image>();
                Sprite unitSp = SkillTreeCanvasController.ResolveUnitSprite(st.UnitId);
                pImg.sprite = unitSp != null ? unitSp : RuntimeSpriteFactory.UiBoneIcon;
                pImg.preserveAspect = true;
                pImg.raycastTarget = false;

                var nameTxt = CreateText("Name", rowRt, st.DisplayName, 20f, Color.white, FontStyles.Bold, new Vector2(0.22f, 0.5f), new Vector2(200f, 32f));
                nameTxt.alignment = TextAlignmentOptions.Left;

                CreateText("Summoned", rowRt, $"x{st.SummonedCount}", 20f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Bold, new Vector2(0.45f, 0.5f), new Vector2(120f, 32f));
                CreateText("Damage", rowRt, $"{Mathf.RoundToInt(st.DamageDealt):N0}", 20f, Color.white, FontStyles.Bold, new Vector2(0.64f, 0.5f), new Vector2(140f, 32f));

                // Share bar + percentage
                var barTrackGo = new GameObject("ShareTrack", typeof(RectTransform), typeof(Image));
                var barTrackRt = barTrackGo.GetComponent<RectTransform>();
                barTrackRt.SetParent(rowRt, false);
                barTrackRt.anchorMin = barTrackRt.anchorMax = new Vector2(0.81f, 0.5f);
                barTrackRt.sizeDelta = new Vector2(106f, 12f);
                var trackImg = barTrackGo.GetComponent<Image>();
                trackImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                trackImg.color = new Color(0.18f, 0.18f, 0.20f, 0.90f);
                trackImg.raycastTarget = false;

                var barFillGo = new GameObject("ShareFill", typeof(RectTransform), typeof(Image));
                var barFillRt = barFillGo.GetComponent<RectTransform>();
                barFillRt.SetParent(barTrackRt, false);
                barFillRt.anchorMin = new Vector2(0f, 0f);
                barFillRt.anchorMax = new Vector2(share, 1f);
                barFillRt.offsetMin = Vector2.zero;
                barFillRt.offsetMax = Vector2.zero;
                var fillImg = barFillGo.GetComponent<Image>();
                fillImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                fillImg.color = new Color(0.92f, 0.90f, 0.85f, 0.95f);
                fillImg.raycastTarget = false;

                var pctTxt = CreateText("Pct", rowRt, $"{Mathf.RoundToInt(share * 100f)}%", 18f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Bold, new Vector2(0.935f, 0.5f), new Vector2(68f, 28f));
                pctTxt.alignment = TextAlignmentOptions.Right;
            }
        }

        private void BuildSkillTreeScreen(RectTransform parent)
        {
            _skillTreeScreen = CreatePanel("SkillTreeScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.94f), stretchFull: true);
            var root = _skillTreeScreen.GetComponent<RectTransform>();

            // Large container framed with Dark Ages UI ornate border (1680 x 940)
            var window = CreateCard("SkillTreeWindow", root, new Vector2(0.5f, 0.5f), new Vector2(1680f, 940f), GamePalette.PanelDark, GamePalette.PanelBorder);
            ApplyDarkAgesFrame(window.gameObject, RuntimeSpriteFactory.DarkAgesOrnatePanel, 0.5f);

            // Header bar with Dark Ages UI black banner (never blue)
            var header = CreateAnchoredCard("Header", window, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(1600f, 70f), new Color(0.06f, 0.06f, 0.07f, 1f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(header.gameObject, RuntimeSpriteFactory.DarkAgesBannerDark, 0.45f);
            var hdrTitle = CreateText("TreeHeaderTitle", header, "NECROMANCER SKILL TREE", 28f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.24f, 0.5f), new Vector2(640f, 44f));
            hdrTitle.alignment = TextAlignmentOptions.Left;

            _treeBoneBalanceText = CreateText("TreeBoneBalance", header, "Bones: 0", 22f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.71f, 0.5f), new Vector2(220f, 38f));
            _treeSoulBalanceText = CreateText("TreeSoulBalance", header, "Stars: 0", 22f, Color.white, FontStyles.Bold, new Vector2(0.88f, 0.5f), new Vector2(240f, 38f));

            // Left Pane: Interactive Radial Pan/Zoom Viewport (1110 x 796)
            var graphPane = CreateAnchoredCard("GraphCanvasPane", window, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(36f, 30f), new Vector2(1110f, 796f), new Color(0.05f, 0.06f, 0.08f, 1f), GamePalette.PanelBorder);
            var graphImg = graphPane.GetComponent<Image>();
            if (graphImg != null) graphImg.raycastTarget = true;
            var rectMask = graphPane.gameObject.AddComponent<RectMask2D>();
            rectMask.padding = new Vector4(4f, 4f, 4f, 4f);

            _skillTreeCanvas = graphPane.gameObject.AddComponent<SkillTreeCanvasController>();
            _skillTreeCanvas.Initialize(graphPane, nodeId =>
            {
                _selectedNodeId = nodeId;
                RefreshSkillTreeVisuals();
                RefreshSelectedNodeDetails();
            });

            // Subtle corner hint + Center button
            var hint = CreateText("PanZoomHint", graphPane, "Drag to pan  •  Scroll to zoom", 14f, GamePalette.TextMuted, FontStyles.Normal, new Vector2(0.16f, 0.035f), new Vector2(300f, 24f));
            hint.alignment = TextAlignmentOptions.Left;

            var centerBtnGo = new GameObject("CenterTreeBtn", typeof(RectTransform), typeof(Image), typeof(Button));
            var centerBtnRt = centerBtnGo.GetComponent<RectTransform>();
            centerBtnRt.SetParent(graphPane, false);
            centerBtnRt.anchorMin = centerBtnRt.anchorMax = new Vector2(0.5f, 0.5f);
            centerBtnRt.pivot = new Vector2(0.5f, 0.5f);
            centerBtnRt.anchoredPosition = new Vector2(490f, -366f);
            centerBtnRt.sizeDelta = new Vector2(104f, 36f);
            var centerBtnImg = centerBtnGo.GetComponent<Image>();
            centerBtnImg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            centerBtnImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            centerBtnImg.pixelsPerUnitMultiplier = 0.50f;
            centerBtnImg.color = Color.white;
            CreateText("Label", centerBtnRt, "CENTER", 15f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(96f, 30f));
            var centerBtn = centerBtnGo.GetComponent<Button>();
            centerBtn.targetGraphic = centerBtnImg;
            centerBtn.transition = Selectable.Transition.None;
            centerBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                _skillTreeCanvas?.ResetView();
            });

            var resetBtnGo = new GameObject("ResetTreeBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(ClassicMenuButton));
            var resetBtnRt = resetBtnGo.GetComponent<RectTransform>();
            resetBtnRt.SetParent(graphPane, false);
            resetBtnRt.anchorMin = resetBtnRt.anchorMax = new Vector2(0.5f, 0.5f);
            resetBtnRt.pivot = new Vector2(0.5f, 0.5f);
            resetBtnRt.anchoredPosition = new Vector2(358f, -366f);
            resetBtnRt.sizeDelta = new Vector2(140f, 36f);
            var resetBtnImg = resetBtnGo.GetComponent<Image>();
            resetBtnImg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            resetBtnImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            resetBtnImg.pixelsPerUnitMultiplier = 0.50f;
            resetBtnImg.color = Color.white;
            _resetTreeBtnLabel = CreateText("Label", resetBtnRt, "RESET TREE", 15f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(132f, 30f));
            _resetTreeButton = resetBtnGo.GetComponent<Button>();
            _resetTreeButton.targetGraphic = resetBtnImg;
            _resetTreeButton.transition = Selectable.Transition.None;
            _resetTreeButton.onClick.AddListener(() =>
            {
                var upg = UpgradeTreeManager.Instance;
                if (upg == null || !upg.HasAnyPurchasedNodes()) return;
                ProceduralSfx.Instance?.PlayUiClick();
                if (_resetTreeConfirmModal != null)
                {
                    _resetTreeConfirmModal.transform.SetAsLastSibling();
                    if (_fadeOverlay != null) _fadeOverlay.transform.SetAsLastSibling();
                    _resetTreeConfirmModal.SetActive(true);
                }
            });
            var resetHover = resetBtnGo.GetComponent<ClassicMenuButton>();
            resetHover.label = _resetTreeBtnLabel;
            resetHover.baseText = "RESET TREE";
            resetHover.normalColor = GamePalette.BoneIvory;
            resetHover.hoverColor = Color.white;
            resetHover.hoverScale = 1.04f;

            // Right Pane: Round Harvest Summary + Selected Skill Node Inspector (486 x 796)
            var sidePane = CreateAnchoredCard("InspectorSidePane", window, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-36f, 30f), new Vector2(486f, 796f), GamePalette.PanelMid, GamePalette.PanelBorder);

            // Round Harvest Box (Top of Side Pane)
            var summaryBox = CreateAnchoredCard("RoundSummaryBox", sidePane, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(458f, 198f), new Color(0.06f, 0.06f, 0.07f, 1f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(summaryBox.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);
            _summaryHeaderText = CreateText("SummaryTitle", summaryBox, "ROUND HARVEST", 20f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.5f, 0.84f), new Vector2(424f, 30f));
            _summaryStatsText = CreateText("SummaryDetails", summaryBox, "", 16f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.40f), new Vector2(418f, 134f));
            _summaryStatsText.alignment = TextAlignmentOptions.TopLeft;

            // Node Inspector Box (Middle of Side Pane)
            var detailBox = CreateAnchoredCard("SelectedNodeBox", sidePane, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -16f), new Vector2(458f, 444f), new Color(0.06f, 0.06f, 0.07f, 1f), GamePalette.PanelBorder);
            ApplyDarkAgesFrame(detailBox.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);

            // Big Icon Preview (32x32-Tilesheet_3 black-interior frame + unshaded Unit Sprite + transparent Badge)
            var previewGo = new GameObject("NodePreviewFrame", typeof(RectTransform), typeof(Image));
            var previewRt = previewGo.GetComponent<RectTransform>();
            previewRt.SetParent(detailBox, false);
            previewRt.anchorMin = previewRt.anchorMax = new Vector2(0.5f, 0.83f);
            previewRt.anchoredPosition = Vector2.zero;
            previewRt.sizeDelta = new Vector2(96f, 96f);
            var previewFrame = previewGo.GetComponent<Image>();
            previewFrame.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            previewFrame.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            previewFrame.pixelsPerUnitMultiplier = 0.50f;
            previewFrame.color = Color.white;
            previewFrame.raycastTarget = false;

            var previewUnitGo = new GameObject("PreviewUnit", typeof(RectTransform), typeof(Image));
            var previewUnitRt = previewUnitGo.GetComponent<RectTransform>();
            previewUnitRt.SetParent(previewRt, false);
            previewUnitRt.anchorMin = previewUnitRt.anchorMax = new Vector2(0.5f, 0.5f);
            previewUnitRt.anchoredPosition = Vector2.zero;
            previewUnitRt.sizeDelta = new Vector2(68f, 68f);
            _selectedNodePreviewUnit = previewUnitGo.GetComponent<Image>();
            _selectedNodePreviewUnit.preserveAspect = true;
            _selectedNodePreviewUnit.raycastTarget = false;

            var previewUnitRightGo = new GameObject("PreviewUnitRight", typeof(RectTransform), typeof(Image));
            var previewUnitRightRt = previewUnitRightGo.GetComponent<RectTransform>();
            previewUnitRightRt.SetParent(previewRt, false);
            previewUnitRightRt.anchorMin = previewUnitRightRt.anchorMax = new Vector2(0.5f, 0.5f);
            previewUnitRightRt.anchoredPosition = new Vector2(15f, 0f);
            previewUnitRightRt.sizeDelta = new Vector2(54f, 54f);
            _selectedNodePreviewUnitRight = previewUnitRightGo.GetComponent<Image>();
            _selectedNodePreviewUnitRight.preserveAspect = true;
            _selectedNodePreviewUnitRight.raycastTarget = false;
            previewUnitRightGo.SetActive(false);

            var previewBadgeGo = new GameObject("PreviewBadge", typeof(RectTransform), typeof(Image));
            var previewBadgeRt = previewBadgeGo.GetComponent<RectTransform>();
            previewBadgeRt.SetParent(previewRt, false);
            previewBadgeRt.anchorMin = previewBadgeRt.anchorMax = new Vector2(1f, 1f);
            previewBadgeRt.pivot = new Vector2(1f, 1f);
            previewBadgeRt.anchoredPosition = new Vector2(-6f, -6f);
            previewBadgeRt.sizeDelta = new Vector2(28f, 28f);
            _selectedNodePreviewBadge = previewBadgeGo.GetComponent<Image>();
            _selectedNodePreviewBadge.preserveAspect = true;
            _selectedNodePreviewBadge.raycastTarget = false;

            _selectedNodeTitleText = CreateText("NodeTitle", detailBox, "", 24f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.65f), new Vector2(420f, 36f));
            _selectedNodeLevelText = CreateText("NodeLevel", detailBox, "", 16f, GamePalette.NecroCyan, FontStyles.Bold, new Vector2(0.5f, 0.56f), new Vector2(420f, 26f));
            _selectedNodeDescText = CreateText("NodeDesc", detailBox, "", 16f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.40f), new Vector2(414f, 96f));
            _selectedNodeEffectText = CreateText("NodeEffect", detailBox, "", 16f, GamePalette.AmberGold, FontStyles.Bold, new Vector2(0.5f, 0.25f), new Vector2(414f, 48f));

            var purchaseGo = new GameObject("PurchaseUpgradeBtn", typeof(RectTransform), typeof(Image), typeof(Button));
            var purchaseRt = purchaseGo.GetComponent<RectTransform>();
            purchaseRt.SetParent(detailBox, false);
            purchaseRt.anchorMin = purchaseRt.anchorMax = new Vector2(0.5f, 0.5f);
            purchaseRt.pivot = new Vector2(0.5f, 0.5f);
            purchaseRt.anchoredPosition = new Vector2(0f, -172f);
            purchaseRt.sizeDelta = new Vector2(408f, 58f);
            _purchaseBtnBg = purchaseGo.GetComponent<Image>();
            _purchaseBtnBg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            _purchaseBtnBg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            _purchaseBtnBg.pixelsPerUnitMultiplier = 0.50f;
            _purchaseBtnBg.color = Color.white;
            _purchaseBtnLabel = CreateText("Label", purchaseRt, "UPGRADE", 20f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(388f, 48f));
            _purchaseNodeButton = purchaseGo.GetComponent<Button>();
            _purchaseNodeButton.targetGraphic = _purchaseBtnBg;
            _purchaseNodeButton.transition = Selectable.Transition.None;
            _purchaseNodeButton.onClick.AddListener(() =>
            {
                if (!UpgradeTreeManager.Instance.TryPurchase(_selectedNodeId))
                    ProceduralSfx.Instance?.PlayUiClick();
            });

            // Next Siege Button (Bottom of Side Pane — Dark Ages frame + classic hover glow)
            var nextRoundGo = new GameObject("NextRoundSiegeBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(ClassicMenuButton));
            var nextRoundRt = nextRoundGo.GetComponent<RectTransform>();
            nextRoundRt.SetParent(sidePane, false);
            nextRoundRt.anchorMin = nextRoundRt.anchorMax = new Vector2(0.5f, 0.5f);
            nextRoundRt.pivot = new Vector2(0.5f, 0.5f);
            nextRoundRt.anchoredPosition = new Vector2(0f, -342f);
            nextRoundRt.sizeDelta = new Vector2(458f, 72f);
            var nextRoundBg = nextRoundGo.GetComponent<Image>();
            nextRoundBg.sprite = RuntimeSpriteFactory.DarkAgesNodeFrame;
            nextRoundBg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            nextRoundBg.pixelsPerUnitMultiplier = 0.45f;
            nextRoundBg.color = Color.white;
            var nextRoundLabel = CreateText("Label", nextRoundRt, "LAUNCH NEXT SIEGE!", 24f, new Color(0.78f, 0.76f, 0.70f, 1f), FontStyles.Bold, new Vector2(0.5f, 0.5f), new Vector2(436f, 56f));
            var nextRoundBtn = nextRoundGo.GetComponent<Button>();
            nextRoundBtn.targetGraphic = nextRoundBg;
            nextRoundBtn.transition = Selectable.Transition.None;
            nextRoundBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.StartNewRound();
            });
            var nextHover = nextRoundGo.GetComponent<ClassicMenuButton>();
            nextHover.label = nextRoundLabel;
            nextHover.baseText = "LAUNCH NEXT SIEGE!";
            nextHover.normalColor = new Color(0.78f, 0.76f, 0.70f, 1f);
            nextHover.hoverColor = Color.white;
            nextHover.hoverScale = 1.03f;
        }

        private static void ApplyDarkAgesFrame(GameObject target, Sprite sprite, float ppuMult)
        {
            if (target == null || sprite == null || !RuntimeSpriteFactory.HasDarkAgesTheme) return;
            var img = target.GetComponent<Image>();
            if (img == null) return;
            var surface = target.transform.Find("Surface");
            if (surface != null) surface.gameObject.SetActive(false);
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = ppuMult;
            img.color = Color.white;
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
                    bool tiered = GameRunManager.Instance != null && GameRunManager.Instance.useTieredArenaMode;
                    int bestTier = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.BestTierReached : s.HighestTierReached;
                    string tierLine = tiered
                        ? $"• Tier Reached: <color=#F5C451><b>Tier {s.HighestTierReached}</b></color> <size=85%>(Best: Tier {Mathf.Max(bestTier, s.HighestTierReached)})</size>\n"
                        : $"• Castle Remaining HP: <color=#E34B56><b>{s.LowestCastlePercent:0}%</b></color>\n";

                    _summaryStatsText.text =
                        tierLine +
                        $"• Bones Gathered: <color=#F2E8D5><b>+{s.BonesEarned}</b></color>\n" +
                        $"• Stars Earned: <color=#FFFFFF><b>+{s.SoulOrbsEarned}</b></color>\n" +
                        $"• Guards Slain: <b>{s.GuardsSlain}</b>  •  Siege DMG: <b>{Mathf.RoundToInt(s.TotalDamageDealt)}</b>";
                }
                else
                {
                    _summaryStatsText.text =
                        "• Harvest <color=#F2E8D5><b>Bones</b></color> from slain courtyard guards (1 per kill).\n" +
                        "• Clear Castle Tiers to earn <b>Stars</b> for special skeleton powers.\n" +
                        "• Unlock nodes to reveal new branches across the dark!";
                }
            }

            RefreshAllCurrencyAndTreeViews();
        }

        private void RefreshSkillTreeVisuals()
        {
            _skillTreeCanvas?.RefreshVisuals(_selectedNodeId);
        }

        private void RefreshSelectedNodeDetails()
        {
            var upg = UpgradeTreeManager.Instance;
            if (upg == null) return;
            var node = upg.GetNode(_selectedNodeId) ?? upg.Nodes[0];
            if (node == null) return;

            var vis = upg.GetNodeVisibility(node);
            if (vis == SkillNodeVisibility.Mystery || vis == SkillNodeVisibility.Hidden)
            {
                bool tierLocked = !upg.IsTierRequirementMet(node);
                bool killLocked = !upg.IsKillRequirementMet(node);
                int curKills = killLocked ? upg.GetEnemyKillCount(node.requiredKillUnitIds) : 0;
                string killLabel = string.IsNullOrEmpty(node.requiredKillDisplayName) ? "Enemies" : node.requiredKillDisplayName;
                bool parentBought = string.IsNullOrEmpty(node.parentId) || upg.GetLevel(node.parentId) >= 1;

                if (_selectedNodePreviewUnit != null)
                {
                    _selectedNodePreviewUnit.rectTransform.anchoredPosition = Vector2.zero;
                    _selectedNodePreviewUnit.rectTransform.sizeDelta = new Vector2(44f, 44f);
                    _selectedNodePreviewUnit.sprite = RuntimeSpriteFactory.UiPadlockIcon;
                    _selectedNodePreviewUnit.color = Color.white;
                }
                if (_selectedNodePreviewUnitRight != null)
                    _selectedNodePreviewUnitRight.gameObject.SetActive(false);
                if (_selectedNodePreviewBadge != null)
                    _selectedNodePreviewBadge.gameObject.SetActive(false);

                if (_selectedNodeTitleText != null) _selectedNodeTitleText.text = (killLocked && parentBought) ? node.title : "???";
                if (_selectedNodeLevelText != null) _selectedNodeLevelText.text = (tierLocked || killLocked) ? "SEALED" : "UNDISCOVERED";
                if (_selectedNodeDescText != null)
                {
                    if (killLocked && !parentBought && !string.IsNullOrEmpty(node.parentId))
                    {
                        var parentNode = upg.GetNode(node.parentId);
                        string parentTitle = parentNode != null ? parentNode.title : "the previous node";
                        _selectedNodeDescText.text = $"Unlock {parentTitle} and slay {node.requiredKillCount} {killLabel} ({curKills} / {node.requiredKillCount}) to break this seal.";
                    }
                    else if (killLocked)
                    {
                        _selectedNodeDescText.text = $"Slay {node.requiredKillCount} {killLabel} to break the seal and unlock this unit.\nProgress: {curKills} / {node.requiredKillCount}";
                    }
                    else if (tierLocked && !string.IsNullOrEmpty(node.parentId))
                    {
                        var parentNode = upg.GetNode(node.parentId);
                        string parentTitle = parentNode != null ? parentNode.title : "the previous node";
                        _selectedNodeDescText.text = $"Clear Tier {node.requiredClearedTier} and unlock {parentTitle} to reveal this dark unit.";
                    }
                    else if (tierLocked)
                    {
                        _selectedNodeDescText.text = $"Clear Tier {node.requiredClearedTier} to break the seal and reveal this dark unit.";
                    }
                    else
                    {
                        _selectedNodeDescText.text = "Unlock the connected node to reveal this upgrade.";
                    }
                }
                if (_selectedNodeEffectText != null) _selectedNodeEffectText.text = "";

                if (_purchaseNodeButton != null)
                {
                    _purchaseNodeButton.interactable = false;
                    if (killLocked)
                        _purchaseBtnLabel.text = $"REQUIRES: {curKills} / {node.requiredKillCount} {killLabel.ToUpperInvariant()}";
                    else if (tierLocked)
                        _purchaseBtnLabel.text = $"REQUIRES: CLEAR TIER {node.requiredClearedTier}";
                    else
                        _purchaseBtnLabel.text = "LOCKED";
                    _purchaseBtnLabel.color = GamePalette.TextMuted;
                    _purchaseBtnBg.color = new Color(0.62f, 0.62f, 0.65f, 0.90f);
                }
                return;
            }

            int lv = upg.GetLevel(node.id);
            bool unlocked = upg.IsNodeUnlocked(node);
            bool maxed = lv >= node.maxLevel;
            bool canBuy = upg.CanPurchase(node);
            int cost = upg.GetNextLevelCost(node);
            string curName = node.costCurrency == CurrencyKind.SoulOrb ? (cost == 1 ? "Star" : "Stars") : "Bones";

            bool isTwin = node.badgeKind == "Twin";
            bool isUnlock = node.badgeKind == "Unlock";
            if (isTwin)
            {
                Sprite baseSkel = SkillTreeCanvasController.ResolveUnitSprite("skeleton_base");
                if (_selectedNodePreviewUnit != null)
                {
                    _selectedNodePreviewUnit.rectTransform.anchoredPosition = new Vector2(-15f, 0f);
                    _selectedNodePreviewUnit.rectTransform.sizeDelta = new Vector2(54f, 54f);
                    _selectedNodePreviewUnit.sprite = baseSkel != null ? baseSkel : RuntimeSpriteFactory.UiBoneIcon;
                    _selectedNodePreviewUnit.color = Color.white;
                }
                if (_selectedNodePreviewUnitRight != null)
                {
                    _selectedNodePreviewUnitRight.sprite = baseSkel != null ? baseSkel : RuntimeSpriteFactory.UiBoneIcon;
                    _selectedNodePreviewUnitRight.color = Color.white;
                    _selectedNodePreviewUnitRight.gameObject.SetActive(baseSkel != null);
                }
                if (_selectedNodePreviewBadge != null)
                    _selectedNodePreviewBadge.gameObject.SetActive(false);
            }
            else
            {
                if (_selectedNodePreviewUnitRight != null)
                    _selectedNodePreviewUnitRight.gameObject.SetActive(false);

                Sprite unitSprite = SkillTreeCanvasController.ResolveUnitSprite(node.iconUnitId);
                if (_selectedNodePreviewUnit != null)
                {
                    _selectedNodePreviewUnit.rectTransform.anchoredPosition = Vector2.zero;
                    _selectedNodePreviewUnit.rectTransform.sizeDelta = unitSprite != null ? new Vector2(68f, 68f) : new Vector2(44f, 44f);
                    _selectedNodePreviewUnit.sprite = unitSprite != null ? unitSprite : RuntimeSpriteFactory.GetSkillBadgeSprite(node.badgeKind);
                    _selectedNodePreviewUnit.color = unitSprite != null ? Color.white : RuntimeSpriteFactory.GetSkillBadgeTint(node.badgeKind);
                }
                if (_selectedNodePreviewBadge != null)
                {
                    bool showBadge = unitSprite != null && (!isUnlock || lv == 0);
                    _selectedNodePreviewBadge.gameObject.SetActive(showBadge);
                    if (showBadge)
                    {
                        string badgeKey = isUnlock ? "Locked" : node.badgeKind;
                        _selectedNodePreviewBadge.sprite = RuntimeSpriteFactory.GetSkillBadgeSprite(badgeKey);
                        _selectedNodePreviewBadge.color = RuntimeSpriteFactory.GetSkillBadgeTint(badgeKey);
                    }
                }
            }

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
                    _purchaseBtnLabel.color = GamePalette.TextMuted;
                    _purchaseBtnBg.color = new Color(0.62f, 0.62f, 0.65f, 0.90f);
                }
                else if (!unlocked)
                {
                    var parentNode = upg.GetNode(node.parentId);
                    _purchaseBtnLabel.text = $"REQUIRES: {(parentNode != null ? parentNode.title : "Parent Node")}";
                    _purchaseBtnLabel.color = GamePalette.TextMuted;
                    _purchaseBtnBg.color = new Color(0.62f, 0.62f, 0.65f, 0.90f);
                }
                else
                {
                    _purchaseBtnLabel.text = $"UPGRADE  ({cost} {curName})";
                    _purchaseBtnLabel.color = canBuy ? Color.white : GamePalette.TextMuted;
                    _purchaseBtnBg.color = canBuy ? Color.white : new Color(0.62f, 0.62f, 0.65f, 0.90f);
                }
            }
        }

        private void BuildPauseScreen(RectTransform parent)
        {
            _pauseScreen = CreatePanel("PauseScreen", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.80f), stretchFull: true);
            var root = _pauseScreen.GetComponent<RectTransform>();

            var card = new GameObject("PauseCard", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            card.SetParent(root, false);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = new Vector2(-220f, 0f);
            card.sizeDelta = new Vector2(540f, 600f);
            var cardImg = card.GetComponent<Image>();
            cardImg.sprite = RuntimeSpriteFactory.DarkAgesTitleBox;
            cardImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            cardImg.pixelsPerUnitMultiplier = 0.45f;
            cardImg.color = Color.white;

            var pauseTitle = CreateText("PauseTitle", card, "SETTINGS", 42f, new Color(0.92f, 0.90f, 0.85f, 1f), FontStyles.Normal, new Vector2(0.5f, 0.88f), new Vector2(460f, 52f));
            pauseTitle.fontSize = 48f;

            // Audio Sliders
            float curPauseMusic = ProceduralSfx.Instance != null ? ProceduralSfx.Instance.musicGain : PlayerPrefs.GetFloat("bmb_music_vol", 0.45f);
            float curPauseSfx = ProceduralSfx.Instance != null ? ProceduralSfx.Instance.sfxGain : PlayerPrefs.GetFloat("bmb_sfx_vol", 0.50f);
            _pauseMusicSlider = CreateVolumeSlider(card, "Music Volume", new Vector2(0f, 145f), curPauseMusic, v =>
            {
                ProceduralSfx.Instance?.SetMusicGain(v);
                SyncVolumeSliders();
            });
            _pauseSfxSlider = CreateVolumeSlider(card, "SFX Volume", new Vector2(0f, 75f), curPauseSfx, v =>
            {
                ProceduralSfx.Instance?.SetSfxGain(v);
                SyncVolumeSliders();
            });

            CreateClassicMenuButton("ResumeBtn", card, "RESUME", new Vector2(0f, -16f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.TogglePause();
            });

            CreateClassicMenuButton("PauseToTreeBtn", card, "END ROUND", new Vector2(0f, -76f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.RetreatAndEndRound();
            });

            CreateClassicMenuButton("BackToTitleBtn", card, "MAIN MENU", new Vector2(0f, -136f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                GameRunManager.Instance?.EnterTitleState();
            });

            CreateClassicMenuButton("PauseResetProgressBtn", card, "RESET PROGRESS", new Vector2(0f, -196f), () =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                OpenResetConfirmModal();
            });

            var upgPanel = CreateAnchoredCard("PauseUpgradesCard", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(280f, 0f), new Vector2(400f, 600f), GamePalette.PanelDark, GamePalette.PanelBorder);
            ApplyDarkAgesFrame(upgPanel.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.45f);
            _pauseUpgradesHeaderText = CreateText("PauseUpgTitle", upgPanel, "ACTIVE RUN UPGRADES (0)", 18f, GamePalette.BoneIvory, FontStyles.Normal, new Vector2(0.5f, 0.93f), new Vector2(368f, 34f));
            _pauseUpgradesListText = CreateText("PauseUpgList", upgPanel, "", 14f, GamePalette.BoneIvory, FontStyles.Normal, new Vector2(0.5f, 0.455f), new Vector2(364f, 510f));
            _pauseUpgradesListText.alignment = TextAlignmentOptions.TopLeft;
        }

        private void BuildUpgradeDraftModal(RectTransform parent)
        {
            _draftCards.Clear();
            _upgradeDraftModal = CreatePanel("UpgradeDraftModal", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.62f), stretchFull: true);
            var root = _upgradeDraftModal.GetComponent<RectTransform>();

            _draftTitleText = CreateText("DraftTitle", root, "TIER CLEARED — CHOOSE AN UPGRADE", 34f, GamePalette.BoneIvory, FontStyles.Normal, new Vector2(0.5f, 0.84f), new Vector2(1180f, 48f));
            _draftSubtitleText = CreateText("DraftSubtitle", root, "Active for this run only (10% Slow Motion while drafting)", 17f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.78f), new Vector2(960f, 30f));

            float[] cardX = { -425f, 0f, 425f };
            for (int i = 0; i < 3; i++)
            {
                var cardGo = new GameObject($"DraftCard_{i}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(DraftCardHoverEffect));
                var cardRt = cardGo.GetComponent<RectTransform>();
                cardRt.SetParent(root, false);
                cardRt.anchorMin = cardRt.anchorMax = new Vector2(0.5f, 0.5f);
                cardRt.pivot = new Vector2(0.5f, 0.5f);
                cardRt.anchoredPosition = new Vector2(cardX[i], -32f);
                cardRt.sizeDelta = new Vector2(395f, 470f);
                var borderImg = cardGo.GetComponent<Image>();
                borderImg.sprite = RuntimeSpriteFactory.DarkAgesUpgradeCardBox;
                borderImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
                borderImg.pixelsPerUnitMultiplier = 0.45f;
                borderImg.color = Color.white;
                borderImg.raycastTarget = true;

                // Subtle brighten overlay & crisp outline on whole-card hover
                var glowGo = new GameObject("HoverGlowOverlay", typeof(RectTransform), typeof(Image));
                var glowRt = glowGo.GetComponent<RectTransform>();
                glowRt.SetParent(cardRt, false);
                StretchFull(glowRt, padding: 10f);
                var glowImg = glowGo.GetComponent<Image>();
                glowImg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
                glowImg.color = new Color(1f, 1f, 0.96f, 0.12f);
                glowImg.raycastTarget = false;
                glowGo.SetActive(false);

                var hoverOutline = CreateHollowSelectionOutline(cardRt, 395f, 470f, 2f, Color.white);
                hoverOutline.SetActive(false);

                var catText = CreateText("CatRarity", cardRt, "TACTICAL • COMMON", 17f, GamePalette.BoneIvory, FontStyles.Bold, new Vector2(0.5f, 0.89f), new Vector2(340f, 30f));
                catText.textWrappingMode = TextWrappingModes.NoWrap;

                var nameText = CreateText("CardName", cardRt, "Upgrade Name", 28f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.80f), new Vector2(340f, 40f));
                var tagsText = CreateText("CardTags", cardRt, "[Swarm]", 16f, new Color(0.82f, 0.80f, 0.76f, 1f), FontStyles.Normal, new Vector2(0.5f, 0.72f), new Vector2(340f, 26f));
                var metaText = CreateText("CardMeta", cardRt, "", 18f, new Color(0.96f, 0.88f, 0.68f, 1f), FontStyles.Bold, new Vector2(0.5f, 0.615f), new Vector2(338f, 68f));
                metaText.alignment = TextAlignmentOptions.Top;

                var effectText = CreateText("CardEffect", cardRt, "", 20f, Color.white, FontStyles.Normal, new Vector2(0.5f, 0.305f), new Vector2(338f, 224f));
                effectText.alignment = TextAlignmentOptions.Top;

                int captured = i;
                var cardBtn = cardGo.GetComponent<Button>();
                cardBtn.targetGraphic = borderImg;
                cardBtn.transition = Selectable.Transition.None;
                cardBtn.onClick.AddListener(() => OnDraftCardClicked(captured));

                var hover = cardGo.GetComponent<DraftCardHoverEffect>();
                hover.hoverOverlay = glowGo;
                hover.hoverOutline = hoverOutline;
                hover.hoverScale = 1.04f;

                _draftCards.Add(new DraftCardWidget
                {
                    Root = cardRt.gameObject,
                    OuterBorder = borderImg,
                    HeaderBg = null,
                    CategoryRarityText = catText,
                    NameText = nameText,
                    TagsText = tagsText,
                    MetaText = metaText,
                    EffectText = effectText,
                    CostText = null,
                    Button = cardBtn
                });
            }

            _upgradeDraftModal.SetActive(false);
        }

        private void OnUpgradeDraftOpened(int clearedTierNumber, bool isBossUnique, List<RunUpgradeDefinition> offer)
        {
            if (_upgradeDraftModal == null) return;
            if (_hudUpgradesDrawer != null) _hudUpgradesDrawer.SetActive(false);
            if (_milestoneBannerGroup != null)
            {
                if (_bannerCoroutine != null) { StopCoroutine(_bannerCoroutine); _bannerCoroutine = null; }
                _milestoneBannerGroup.gameObject.SetActive(false);
            }

            _draftTitleText.text = isBossUnique
                ? $"BOSS TIER {clearedTierNumber} RAZED — CHOOSE A UNIQUE BLESSING"
                : $"TIER {clearedTierNumber} CLEARED — CHOOSE AN UPGRADE";
            _draftTitleText.color = GamePalette.BoneIvory;
            _draftSubtitleText.text = isBossUnique
                ? "Boss Milestone Special • Persists for this run only (10% Slow Motion)"
                : "Persists for this run only • Unpicked cards stay in pool (10% Slow Motion)";

            for (int i = 0; i < _draftCards.Count; i++)
            {
                var w = _draftCards[i];
                if (offer == null || i >= offer.Count)
                {
                    w.BoundDef = null;
                    w.Root.SetActive(false);
                    continue;
                }

                var def = offer[i];
                w.BoundDef = def;
                w.Root.SetActive(true);

                Color rCol = RunUpgradeManager.GetRarityColor(def.rarity, def.category);
                if (w.OuterBorder != null)
                {
                    w.OuterBorder.sprite = RuntimeSpriteFactory.DarkAgesUpgradeCardBox;
                    w.OuterBorder.color = Color.white;
                }

                string rarityLabel = string.Equals(def.category, "Unique", StringComparison.OrdinalIgnoreCase)
                    ? "UNIQUE BLESSING"
                    : $"{def.DisplayCategory}  •  {def.rarity.ToUpperInvariant()}";
                w.CategoryRarityText.text = rarityLabel;
                w.CategoryRarityText.color = Color.Lerp(GamePalette.BoneIvory, rCol, 0.72f);

                w.NameText.text = def.name;
                w.NameText.color = Color.white;

                w.TagsText.text = (def.tags != null && def.tags.Length > 0)
                    ? $"[{string.Join("]  [", def.tags)}]"
                    : "";

                string metaLine = "";
                if (!string.IsNullOrEmpty(def.targetUnitId))
                    metaLine = $"Target: {def.DisplayTargetUnit}";
                else if (!string.IsNullOrEmpty(def.condition))
                    metaLine = $"Condition: {def.condition}";
                else if (isBossUnique)
                    metaLine = "Special Boss Milestone Power";
                else if (string.Equals(def.category, "Pact", StringComparison.OrdinalIgnoreCase))
                    metaLine = "Double-Edged Blood Pact";

                w.MetaText.text = metaLine;
                w.EffectText.rectTransform.anchorMin = w.EffectText.rectTransform.anchorMax = new Vector2(0.5f, string.IsNullOrEmpty(metaLine) ? 0.36f : 0.305f);
                w.EffectText.text = string.IsNullOrEmpty(def.cost)
                    ? def.effect
                    : $"{def.effect}\n\n<color=#FF7A7A><b>COST: {def.cost}</b></color>";
            }

            _upgradeDraftModal.SetActive(true);
        }

        private void OnUpgradeDraftClosed()
        {
            if (_upgradeDraftModal != null)
                _upgradeDraftModal.SetActive(false);
        }

        private void OnDraftCardClicked(int idx)
        {
            if (idx < 0 || idx >= _draftCards.Count) return;
            var def = _draftCards[idx].BoundDef;
            if (def == null) return;
            GameRunManager.Instance?.ConfirmRunUpgradeSelection(def);
        }

        private void RefreshRunUpgradesViews()
        {
            var mgr = RunUpgradeManager.Instance;
            int count = mgr != null ? mgr.ActiveUpgradeCount : 0;

            if (_hudUpgradesToggleBtn != null)
            {
                var btnRoot = _hudUpgradesToggleBtn.transform.parent.gameObject;
                btnRoot.SetActive(count > 0);
                if (_hudUpgradesToggleLabel != null)
                    _hudUpgradesToggleLabel.text = $"UPGRADES ({count})";
            }

            var sb = new System.Text.StringBuilder();
            if (mgr == null || count == 0)
            {
                sb.Append("<color=#9AA7BD>No run upgrades selected yet.\nClear Castle Tiers to draft upgrades.</color>");
            }
            else
            {
                var list = mgr.ActiveUpgrades;
                for (int i = 0; i < list.Count; i++)
                {
                    var u = list[i];
                    string hex = ColorUtility.ToHtmlStringRGB(RunUpgradeManager.GetRarityColor(u.rarity, u.category));
                    sb.AppendLine($"<b><color=#{hex}>• {u.name}</color></b> <color=#9AA7BD>({u.DisplayCategory})</color>");
                    sb.AppendLine($"  {u.effect}");
                    if (!string.IsNullOrEmpty(u.cost))
                        sb.AppendLine($"  <color=#E05353>Cost: {u.cost}</color>");
                }
            }

            // Rebuild card-by-card active upgrade cards inside HUD drawer
            if (_hudUpgradesCardContainer != null)
            {
                for (int i = _hudUpgradesCardContainer.childCount - 1; i >= 0; i--)
                    Destroy(_hudUpgradesCardContainer.GetChild(i).gameObject);

                if (_hudUpgradesEmptyLabel != null)
                    _hudUpgradesEmptyLabel.SetActive(mgr == null || count == 0);

                if (mgr != null && count > 0)
                {
                    var list = mgr.ActiveUpgrades;
                    for (int i = 0; i < list.Count; i++)
                        CreateActiveUpgradeMiniCard(_hudUpgradesCardContainer, list[i]);
                }
            }

            string formatted = sb.ToString();
            if (_pauseUpgradesHeaderText != null) _pauseUpgradesHeaderText.text = $"ACTIVE RUN UPGRADES ({count})";
            if (_pauseUpgradesListText != null) _pauseUpgradesListText.text = formatted;
        }

        private static void CreateActiveUpgradeMiniCard(RectTransform parent, RunUpgradeDefinition u)
        {
            if (u == null) return;
            var cardGo = new GameObject($"ActiveCard_{u.id}", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            var cardRt = cardGo.GetComponent<RectTransform>();
            cardRt.SetParent(parent, false);

            var bg = cardGo.GetComponent<Image>();
            bg.sprite = RuntimeSpriteFactory.DarkAgesUpgradeCardBox;
            bg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            bg.pixelsPerUnitMultiplier = 0.55f;
            bg.color = Color.white;
            bg.raycastTarget = false;

            var vlg = cardGo.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(20, 20, 16, 16);
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var fitter = cardGo.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Color rCol = RunUpgradeManager.GetRarityColor(u.rarity, u.category);
            string rarityLabel = string.Equals(u.category, "Unique", StringComparison.OrdinalIgnoreCase)
                ? "UNIQUE BLESSING"
                : $"{u.DisplayCategory}  •  {u.rarity.ToUpperInvariant()}";

            AddMiniCardLine(cardRt, "Rarity", rarityLabel, 13f, Color.Lerp(GamePalette.BoneIvory, rCol, 0.72f), FontStyles.Bold);
            AddMiniCardLine(cardRt, "Name", u.name, 19f, Color.white, FontStyles.Bold);

            if (!string.IsNullOrEmpty(u.targetUnitId))
                AddMiniCardLine(cardRt, "Meta", $"Target: {u.DisplayTargetUnit}", 14f, new Color(0.96f, 0.88f, 0.68f, 1f), FontStyles.Bold);
            else if (!string.IsNullOrEmpty(u.condition))
                AddMiniCardLine(cardRt, "Meta", $"Condition: {u.condition}", 14f, new Color(0.96f, 0.88f, 0.68f, 1f), FontStyles.Bold);

            string body = string.IsNullOrEmpty(u.cost)
                ? u.effect
                : $"{u.effect}\n\n<color=#FF7A7A><b>COST: {u.cost}</b></color>";
            AddMiniCardLine(cardRt, "Effect", body, 15f, Color.white, FontStyles.Normal);
        }

        private static void AddMiniCardLine(RectTransform parent, string name, string text, float fontSize, Color color, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            var customFont = RuntimeSpriteFactory.M5x7FontAsset;
            if (customFont != null) tmp.font = customFont;
            tmp.text = text;
            tmp.fontSize = customFont != null ? fontSize * 1.25f : fontSize;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
        }

        private void BuildResetConfirmModal(RectTransform parent)
        {
            _resetConfirmModal = CreatePanel("ResetConfirmModal", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.84f), stretchFull: true);
            var root = _resetConfirmModal.GetComponent<RectTransform>();

            var card = CreateCard("ResetConfirmCard", root, new Vector2(0.5f, 0.5f), new Vector2(620f, 300f), GamePalette.PanelDark, GamePalette.BloodCrimson);
            CreateText("ResetConfirmTitle", card, "RESET ALL PROGRESS?", 30f, GamePalette.BloodCrimson, FontStyles.Bold, new Vector2(0.5f, 0.80f), new Vector2(560f, 44f));
            CreateText("ResetConfirmDesc", card,
                "This will permanently erase all Bones, Stars, Skill Tree upgrades, and Round progress.\nStart fresh from Round 1?",
                19f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.50f), new Vector2(550f, 84f));

            var cancelBtn = CreateStyledButton("CancelResetBtn", card, "CANCEL", new Vector2(-135f, -92f), new Vector2(230f, 52f), GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.TextPrimary, 19f);
            cancelBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                _resetConfirmModal.SetActive(false);
            });

            var confirmBtn = CreateStyledButton("ConfirmResetBtn", card, "CONFIRM RESET", new Vector2(135f, -92f), new Vector2(230f, 52f), GamePalette.BloodCrimson, GamePalette.AmberGold, GamePalette.BoneIvory, 19f);
            confirmBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                _resetConfirmModal.SetActive(false);
                GameRunManager.Instance?.ResetAllProgressAndReturnToTitle();
                RefreshAllCurrencyAndTreeViews();
                RefreshHudValues();
            });

            _resetConfirmModal.SetActive(false);
        }

        private void BuildResetTreeConfirmModal(RectTransform parent)
        {
            _resetTreeConfirmModal = CreatePanel("ResetTreeConfirmModal", parent, GamePalette.WithAlpha(GamePalette.AbyssBg, 0.80f), stretchFull: true);
            var root = _resetTreeConfirmModal.GetComponent<RectTransform>();

            var card = new GameObject("ResetTreeConfirmCard", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            card.SetParent(root, false);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = Vector2.zero;
            card.sizeDelta = new Vector2(620f, 300f);
            var cardImg = card.GetComponent<Image>();
            cardImg.sprite = RuntimeSpriteFactory.DarkAgesTitleBox;
            cardImg.type = RuntimeSpriteFactory.HasDarkAgesTheme ? Image.Type.Sliced : Image.Type.Simple;
            cardImg.pixelsPerUnitMultiplier = 0.45f;
            cardImg.color = Color.white;

            CreateText("ResetTreeConfirmTitle", card, "RESET SKILL TREE?", 32f, Color.white, FontStyles.Bold, new Vector2(0.5f, 0.78f), new Vector2(560f, 44f));
            CreateText("ResetTreeConfirmDesc", card,
                "Refund all spent Bones and Stars and reset every Skill Tree upgrade to Level 0?\n(Your Round, Best Tier, and Kill progress will be kept.)",
                18f, GamePalette.TextSecondary, FontStyles.Normal, new Vector2(0.5f, 0.50f), new Vector2(540f, 84f));

            var cancelBtn = CreateStyledButton("CancelResetTreeBtn", card, "CANCEL", new Vector2(-135f, -86f), new Vector2(220f, 50f), GamePalette.PanelMid, GamePalette.PanelBorder, GamePalette.BoneIvory, 19f);
            ApplyDarkAgesFrame(cancelBtn.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.50f);
            cancelBtn.onClick.AddListener(() =>
            {
                ProceduralSfx.Instance?.PlayUiClick();
                _resetTreeConfirmModal.SetActive(false);
            });

            var confirmBtn = CreateStyledButton("ConfirmResetTreeBtn", card, "RESET TREE", new Vector2(135f, -86f), new Vector2(220f, 50f), GamePalette.PanelMid, GamePalette.PanelBorder, Color.white, 19f);
            ApplyDarkAgesFrame(confirmBtn.gameObject, RuntimeSpriteFactory.DarkAgesNodeFrame, 0.50f);
            confirmBtn.onClick.AddListener(() =>
            {
                _resetTreeConfirmModal.SetActive(false);
                UpgradeTreeManager.Instance?.RefundAllTreeNodes();
                _selectedNodeId = "necromancy_core";
                RefreshAllCurrencyAndTreeViews();
            });

            _resetTreeConfirmModal.SetActive(false);
        }

        private void OpenResetConfirmModal()
        {
            if (_resetConfirmModal != null)
            {
                _resetConfirmModal.transform.SetAsLastSibling();
                if (_fadeOverlay != null) _fadeOverlay.transform.SetAsLastSibling();
                _resetConfirmModal.SetActive(true);
            }
        }

        private void SyncVolumeSliders()
        {
            float music = ProceduralSfx.Instance != null ? ProceduralSfx.Instance.musicGain : PlayerPrefs.GetFloat("bmb_music_vol", 0.45f);
            float sfx = ProceduralSfx.Instance != null ? ProceduralSfx.Instance.sfxGain : PlayerPrefs.GetFloat("bmb_sfx_vol", 0.50f);
            if (_titleMusicSlider != null) _titleMusicSlider.SetValueWithoutNotify(music);
            if (_pauseMusicSlider != null) _pauseMusicSlider.SetValueWithoutNotify(music);
            if (_titleSfxSlider != null) _titleSfxSlider.SetValueWithoutNotify(sfx);
            if (_pauseSfxSlider != null) _pauseSfxSlider.SetValueWithoutNotify(sfx);
        }

        private UnityEngine.UI.Slider CreateVolumeSlider(RectTransform parent, string label, Vector2 anchoredPos, float initial, System.Action<float> onChanged)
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
            return slider;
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
                    $"Bones Gathered: <color=#F2E8D5><b>+{s.BonesEarned}</b></color>   •   Stars: <color=#FFFFFF><b>+{s.SoulOrbsEarned}</b></color>\n" +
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
            var customFont = RuntimeSpriteFactory.M5x7FontAsset;
            if (customFont != null) tmp.font = customFont;
            tmp.text = content;
            tmp.fontSize = customFont != null ? fontSize * 1.25f : fontSize;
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
