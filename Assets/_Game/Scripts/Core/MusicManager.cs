using System.Collections.Generic;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Dual-deck crossfading music controller for Break My Bones:
    /// - Menu deck plays continuously across Title, Round Summary, Skill Tree, and Victory.
    /// - Battle deck restarts and fades in smoothly on siege start, crossfades out when the round ends.
    /// - Smooth pitch slow-motion and volume ducking during Upgrade Draft cards (unscaled time).
    /// - Volume ducking while Paused.
    /// </summary>
    public class MusicManager : MonoBehaviour
    {
        private const string MusicVolPrefKey = "bmb_music_vol";
        private const float MaxMusicLinearVolume = 0.22f;

        public static MusicManager Instance { get; private set; }

        [Header("Tracks (auto-loaded from SkillTreeUiTheme if empty)")]
        public AudioClip menuMusic;
        public AudioClip battleMusic;

        [Header("Mix & Transitions")]
        [Range(0f, 1f)] public float masterMusicVolume = 0.45f;
        public float initialFadeInSeconds = 1.2f;
        public float toBattleCrossfadeSeconds = 1.6f;
        public float toMenuCrossfadeSeconds = 1.8f;

        [Header("Draft Slow-Mo & Pause Ducking")]
        [Range(0.4f, 1.0f)] public float draftTargetPitch = 0.72f;
        [Range(0.1f, 1.0f)] public float draftVolumeMultiplier = 0.58f;
        [Range(0.1f, 1.0f)] public float pauseVolumeMultiplier = 0.35f;

        private AudioSource _menuSource;
        private AudioSource _battleSource;

        private enum DeckTarget { None, Menu, Battle }
        private DeckTarget _activeDeck = DeckTarget.None;

        private float _menuMix;
        private float _battleMix;
        private float _activeFadeDuration = 1.2f;

        private bool _isDraftSlowMo;
        private bool _isPaused;
        private float _currentPitch = 1f;
        private float _currentDuck = 1f;
        private bool _subscribed;

        public bool HasMusicClips => menuMusic != null || battleMusic != null;
        private float EffectiveMusicVolume => (masterMusicVolume * masterMusicVolume) * MaxMusicLinearVolume;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticInstance()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            if (menuMusic == null || battleMusic == null)
            {
                var theme = Resources.Load<SkillTreeUiTheme>("SkillTreeUiTheme");
                if (theme != null)
                {
                    if (menuMusic == null) menuMusic = theme.menuMusic;
                    if (battleMusic == null) battleMusic = theme.battleMusic;
                }
            }

            masterMusicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicVolPrefKey, masterMusicVolume));

            _menuSource = CreateDeckSource(menuMusic);
            _battleSource = CreateDeckSource(battleMusic);
        }

        private AudioSource CreateDeckSource(AudioClip clip)
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.clip = clip;
            src.playOnAwake = false;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = 0f;
            src.pitch = 1f;
            return src;
        }

        private void Start()
        {
            TrySubscribe();
            var initialState = GameRunManager.Instance != null ? GameRunManager.Instance.State : GameRunState.Title;
            ApplyState(initialState, initialBoot: true);
        }

        private void OnEnable()
        {
            TrySubscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            if (Instance == this) Instance = null;
        }

        private void TrySubscribe()
        {
            if (_subscribed || GameRunManager.Instance == null) return;
            GameRunManager.Instance.StateChanged += OnStateChanged;
            GameRunManager.Instance.UpgradeDraftOpened += OnUpgradeDraftOpened;
            GameRunManager.Instance.UpgradeDraftClosed += OnUpgradeDraftClosed;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;
            if (GameRunManager.Instance != null)
            {
                GameRunManager.Instance.StateChanged -= OnStateChanged;
                GameRunManager.Instance.UpgradeDraftOpened -= OnUpgradeDraftOpened;
                GameRunManager.Instance.UpgradeDraftClosed -= OnUpgradeDraftClosed;
            }
            _subscribed = false;
        }

        public void SetMusicVolume(float value)
        {
            masterMusicVolume = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(MusicVolPrefKey, masterMusicVolume);
        }

        private void OnStateChanged(GameRunState state)
        {
            ApplyState(state, initialBoot: false);
        }

        private void OnUpgradeDraftOpened(int clearedTier, bool isBossUnique, List<RunUpgradeDefinition> offer)
        {
            _isDraftSlowMo = true;
        }

        private void OnUpgradeDraftClosed()
        {
            _isDraftSlowMo = false;
        }

        private void ApplyState(GameRunState state, bool initialBoot)
        {
            switch (state)
            {
                case GameRunState.Paused:
                    _isPaused = true;
                    break;

                case GameRunState.Playing:
                {
                    bool resumingFromPause = _isPaused;
                    _isPaused = false;
                    SwitchToDeck(DeckTarget.Battle, initialBoot ? initialFadeInSeconds : toBattleCrossfadeSeconds, restartIfNew: !resumingFromPause);
                    break;
                }

                case GameRunState.Title:
                case GameRunState.RoundSummary:
                case GameRunState.SkillTree:
                case GameRunState.Victory:
                default:
                    _isPaused = false;
                    _isDraftSlowMo = false;
                    SwitchToDeck(DeckTarget.Menu, initialBoot ? initialFadeInSeconds : toMenuCrossfadeSeconds, restartIfNew: false);
                    break;
            }
        }

        private void SwitchToDeck(DeckTarget target, float fadeSeconds, bool restartIfNew)
        {
            _activeFadeDuration = Mathf.Max(0.1f, fadeSeconds);
            bool changed = _activeDeck != target;
            _activeDeck = target;

            if (target == DeckTarget.Menu && _menuSource != null && _menuSource.clip != null)
            {
                if (!_menuSource.isPlaying)
                {
                    _menuSource.time = 0f;
                    _menuSource.Play();
                }
            }
            else if (target == DeckTarget.Battle && _battleSource != null && _battleSource.clip != null)
            {
                if (changed && restartIfNew)
                {
                    _battleSource.time = 0f;
                    _battleSource.pitch = 1f;
                    _battleSource.Play();
                }
                else if (!_battleSource.isPlaying)
                {
                    _battleSource.Play();
                }
            }
        }

        private void Update()
        {
            if (!_subscribed) TrySubscribe();

            float dt = Time.unscaledDeltaTime;
            float fadeRate = 1f / Mathf.Max(0.1f, _activeFadeDuration);

            float menuTarget = _activeDeck == DeckTarget.Menu ? 1f : 0f;
            float battleTarget = _activeDeck == DeckTarget.Battle ? 1f : 0f;

            _menuMix = Mathf.MoveTowards(_menuMix, menuTarget, dt * fadeRate);
            _battleMix = Mathf.MoveTowards(_battleMix, battleTarget, dt * fadeRate);

            float targetPitch = _isDraftSlowMo ? draftTargetPitch : 1f;
            float pitchDur = _isDraftSlowMo ? 0.45f : 0.35f;
            _currentPitch = Mathf.MoveTowards(_currentPitch, targetPitch, dt * (Mathf.Abs(1f - draftTargetPitch) / pitchDur));

            float targetDuck = _isPaused
                ? pauseVolumeMultiplier
                : (_isDraftSlowMo ? draftVolumeMultiplier : 1f);
            float duckRate = 1f / 0.30f;
            _currentDuck = Mathf.MoveTowards(_currentDuck, targetDuck, dt * duckRate);

            if (_menuSource != null)
            {
                _menuSource.volume = _menuMix * EffectiveMusicVolume * _currentDuck;
                if (_menuMix <= 0.0001f && _menuSource.isPlaying && menuTarget <= 0f)
                    _menuSource.Stop();
            }

            if (_battleSource != null)
            {
                _battleSource.pitch = _currentPitch;
                _battleSource.volume = _battleMix * EffectiveMusicVolume * _currentDuck;
                if (_battleMix <= 0.0001f && _battleSource.isPlaying && battleTarget <= 0f)
                    _battleSource.Stop();
            }
        }
    }
}
