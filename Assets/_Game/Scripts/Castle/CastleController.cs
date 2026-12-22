using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BreakMyBones
{
    [Serializable]
    public struct CastleTierSpec
    {
        public int tierNumber;
        public string tierName;
        public float maxHealth;
        public float visualScale;
        public Color tintColor;
        public int clearSoulOrbs;
        public int clearBonusBones;
    }

    /// <summary>
    /// Central enemy stronghold (Main Castle).
    /// Supports both single-castle mode (MainGame) and 5-tier seamless escalation mode (ArenaSiege).
    /// Fires threshold milestones at 75%, 50%, 25%, and 0% HP — showering Soul Orbs and spawning Royal Reinforcement Guards!
    /// </summary>
    public class CastleController : MonoBehaviour, ICombatTarget
    {
        public static CastleController Instance { get; private set; }

        [Header("Castle Settings")]
        public float maxHealth = 1200f;
        public float bodyRadius = 2.05f;
        public int maxAttackers = 36;

        [Header("Tiered Arena Progression (Endless)")]
        public bool tieredProgressionEnabled = false;
        public bool endlessTierMode = true;
        public float endlessHpGrowthFactor = 1.75f;
        public float bossTierHpMultiplier = 1.30f;
        public CastleTierSpec[] tiers = new[]
        {
            new CastleTierSpec { tierNumber = 1, tierName = "TIER 1 — OUTPOST",           maxHealth = 450f,  visualScale = 1.25f, tintColor = new Color(0.95f, 0.92f, 0.86f, 1f), clearSoulOrbs = 2,  clearBonusBones = 12 },
            new CastleTierSpec { tierNumber = 2, tierName = "TIER 2 — BARRACKS",          maxHealth = 950f,  visualScale = 1.38f, tintColor = new Color(0.84f, 0.92f, 1.00f, 1f), clearSoulOrbs = 3,  clearBonusBones = 24 },
            new CastleTierSpec { tierNumber = 3, tierName = "TIER 3 — BASTION",           maxHealth = 1750f, visualScale = 1.52f, tintColor = new Color(1.00f, 0.90f, 0.72f, 1f), clearSoulOrbs = 4,  clearBonusBones = 38 },
            new CastleTierSpec { tierNumber = 4, tierName = "TIER 4 — CITADEL",           maxHealth = 2950f, visualScale = 1.66f, tintColor = new Color(1.00f, 0.80f, 0.78f, 1f), clearSoulOrbs = 5,  clearBonusBones = 54 },
            new CastleTierSpec { tierNumber = 5, tierName = "TIER 5 — GRAND KEEP [BOSS]", maxHealth = 6700f, visualScale = 1.84f, tintColor = new Color(0.92f, 0.76f, 1.00f, 1f), clearSoulOrbs = 12, clearBonusBones = 90 }
        };

        private static readonly string[] EndlessRankNames =
        {
            "OUTPOST", "BARRACKS", "BASTION", "CITADEL", "GRAND KEEP",
            "ROYAL FORTRESS", "IRON STRONGHOLD", "SOVEREIGN CITADEL", "IMPERIAL KEEP", "ETERNAL BASTION"
        };

        private static readonly Color[] EndlessTierTints =
        {
            new Color(0.95f, 0.92f, 0.86f, 1f),
            new Color(0.84f, 0.92f, 1.00f, 1f),
            new Color(1.00f, 0.90f, 0.72f, 1f),
            new Color(1.00f, 0.78f, 0.76f, 1f)
        };

        private CastleTierSpec _activeSpec;

        public Sprite castleBodySprite;
        public Sprite castleFlagSprite;
        public Material hitFlashMaterial;

        private float _currentHealth;
        private readonly HashSet<int> _attackers = new HashSet<int>();
        private readonly bool[] _thresholdTriggered = new bool[3]; // 75%, 50%, 25%

        private SpriteRenderer _bodyRenderer;
        private SpriteRenderer _plinthRenderer;
        private SpriteRenderer _flagRenderer;
        private Transform _flagTransform;
        private MaterialPropertyBlock _mpb;
        private float _flashTimer;
        private float _shakeTimer;
        private Vector3 _baseVisualScale = Vector3.one * 1.45f;
        private Transform _visualRoot;

        public int CurrentTierIndex { get; private set; }
        public int CurrentTierNumber => tieredProgressionEnabled ? CurrentTierIndex + 1 : 1;
        public bool IsBossTier => tieredProgressionEnabled && (CurrentTierNumber % 5 == 0);
        public int MaxTierCount => tieredProgressionEnabled && !endlessTierMode && tiers != null && tiers.Length > 0 ? tiers.Length : int.MaxValue;
        public string DisplayTitle => tieredProgressionEnabled && !string.IsNullOrEmpty(_activeSpec.tierName)
            ? _activeSpec.tierName : "MAIN CASTLE";

        public float CurrentHealth => _currentHealth;
        public float HealthRatio => Mathf.Clamp01(_currentHealth / Mathf.Max(1f, maxHealth));

        public event Action<float, float> HealthChanged;
        public event Action<Vector2> CastleDamaged;
        public event Action<int, int> ThresholdBroken; // (thresholdPercent, soulOrbsRewarded)
        public event Action<int, int, int> TierCleared; // (clearedTierNumber, nextTierIndex, soulOrbsRewarded)
        public event Action CastleDestroyed;

        public TeamId Team => TeamId.Defender;
        public Vector2 Position => transform.position;
        public float BodyRadius => bodyRadius;
        public bool IsAlive => _currentHealth > 0f;
        public bool IsStructure => true;
        public bool HasFreeAttackerSlot => IsAlive && _attackers.Count < maxAttackers;

        private static readonly int FlashAmountId = Shader.PropertyToID("_FlashAmount");

        private void Awake()
        {
            Instance = this;
            BuildVisuals();
            ResetCastle();
        }

        public void ResetCastle()
        {
            if (tieredProgressionEnabled && tiers != null && tiers.Length > 0)
            {
                ApplyTier(0, playPop: false);
            }
            else
            {
                CurrentTierIndex = 0;
                _currentHealth = maxHealth;
                _attackers.Clear();
                for (int i = 0; i < _thresholdTriggered.Length; i++)
                    _thresholdTriggered[i] = false;

                _flashTimer = 0f;
                _shakeTimer = 0f;
                if (_visualRoot != null)
                {
                    _visualRoot.localScale = _baseVisualScale;
                    _visualRoot.gameObject.SetActive(true);
                }
                if (_bodyRenderer != null) _bodyRenderer.color = Color.white;
                RefreshFortressAppearance();
                SetFlash(0f);
                HealthChanged?.Invoke(_currentHealth, maxHealth);
            }
        }

        public CastleTierSpec BuildSpecForTier(int tierIndex)
        {
            tierIndex = Mathf.Max(0, tierIndex);
            int tierNum = tierIndex + 1;
            bool isBoss = tierNum % 5 == 0;

            if (!endlessTierMode && tiers != null && tierIndex < tiers.Length)
                return tiers[tierIndex];

            // Curated early tiers, then true exponential endless growth anchored at Tier 4 (plus boss multiplier every 5th tier)
            float baseHp = tierNum switch
            {
                1 => 450f,
                2 => 950f,
                3 => 1750f,
                4 => 2950f,
                _ => Mathf.Min(999_999_950f, Mathf.Round((2950f * Mathf.Pow(Mathf.Max(1.05f, endlessHpGrowthFactor), tierNum - 4)) / 50f) * 50f)
            };
            if (isBoss)
                baseHp = Mathf.Min(999_999_950f, Mathf.Round((baseHp * Mathf.Max(1f, bossTierHpMultiplier)) / 50f) * 50f);

            string rankName = EndlessRankNames[tierIndex % EndlessRankNames.Length];
            string fullTitle = isBoss
                ? $"TIER {tierNum} — {rankName} [BOSS]"
                : $"TIER {tierNum} — {rankName}";

            float scale = Mathf.Min(2.15f, 1.25f + tierIndex * 0.11f + (isBoss ? 0.10f : 0f));
            Color tint = isBoss
                ? new Color(0.92f, 0.72f, 1.00f, 1f)
                : EndlessTierTints[tierIndex % EndlessTierTints.Length];

            int baseSouls = 2 + tierIndex;
            int souls = isBoss ? baseSouls * 2 : baseSouls;
            int bones = (12 + tierIndex * 14) * (isBoss ? 2 : 1);

            return new CastleTierSpec
            {
                tierNumber = tierNum,
                tierName = fullTitle,
                maxHealth = baseHp,
                visualScale = scale,
                tintColor = tint,
                clearSoulOrbs = souls,
                clearBonusBones = bones
            };
        }

        public void ApplyTier(int tierIndex, bool playPop = true)
        {
            CurrentTierIndex = Mathf.Max(0, tierIndex);
            var spec = BuildSpecForTier(CurrentTierIndex);
            _activeSpec = spec;

            maxHealth = spec.maxHealth;
            _currentHealth = maxHealth;
            _attackers.Clear();
            for (int i = 0; i < _thresholdTriggered.Length; i++)
                _thresholdTriggered[i] = false;

            _baseVisualScale = Vector3.one * spec.visualScale;
            bodyRadius = 1.65f * spec.visualScale;

            if (_visualRoot != null)
            {
                _visualRoot.localScale = _baseVisualScale;
                _visualRoot.gameObject.SetActive(true);
            }
            if (_bodyRenderer != null)
            {
                _bodyRenderer.color = spec.tintColor;
            }

            RefreshFortressAppearance();
            _flashTimer = playPop ? 0.16f : 0f;
            _shakeTimer = playPop ? 0.25f : 0f;
            SetFlash(playPop ? 0.85f : 0f);
            HealthChanged?.Invoke(_currentHealth, maxHealth);
        }

        public bool TryClaimAttackerSlot(int attackerId)
        {
            if (!IsAlive) return false;
            if (_attackers.Contains(attackerId)) return true;
            if (_attackers.Count >= maxAttackers) return false;
            _attackers.Add(attackerId);
            return true;
        }

        public void ReleaseAttackerSlot(int attackerId)
        {
            _attackers.Remove(attackerId);
        }

        public void TakeDamage(float amount, Vector2 hitFromWorldPos)
        {
            if (!IsAlive) return;

            if (GameRunManager.Instance != null)
                amount = GameRunManager.Instance.ApplySiegePressure(this, amount);
            _currentHealth = Mathf.Max(0f, _currentHealth - amount);
            _flashTimer = 0.085f;
            _shakeTimer = 0.12f;
            SetFlash(0.75f);

            VfxPoolManager.Instance?.PlayImpactSparks(
                Vector2.Lerp(Position, hitFromWorldPos, 0.65f),
                GamePalette.AmberGold,
                6);
            ProceduralSfx.Instance?.PlayHit(false);

            HealthChanged?.Invoke(_currentHealth, maxHealth);
            if (_currentHealth > 0f)
                CastleDamaged?.Invoke(hitFromWorldPos);

            float ratio = HealthRatio;
            int tierBonus = tieredProgressionEnabled ? CurrentTierIndex + (IsBossTier ? 1 : 0) : 0;
            CheckThreshold(0, 0.75f, 75, soulOrbs: 1 + tierBonus, ratio);
            CheckThreshold(1, 0.50f, 50, soulOrbs: 2 + tierBonus, ratio);
            CheckThreshold(2, 0.25f, 25, soulOrbs: 3 + tierBonus, ratio);

            if (_currentHealth <= 0f)
            {
                _attackers.Clear();
                bool hasNextTier = tieredProgressionEnabled && (endlessTierMode || (tiers != null && CurrentTierIndex < tiers.Length - 1));
                if (hasNextTier)
                {
                    var clearedSpec = _activeSpec;
                    TacticalCameraController.Instance?.AddTrauma(0.55f);
                    ProceduralSfx.Instance?.PlaySoulMilestone();
                    VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.SoulViolet, 32);
                    VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.NecroCyan, 24);
                    GameRunManager.Instance?.SpawnCurrencyDrops(Position, clearedSpec.clearBonusBones, clearedSpec.clearSoulOrbs);

                    int nextIndex = CurrentTierIndex + 1;
                    TierCleared?.Invoke(clearedSpec.tierNumber, nextIndex, clearedSpec.clearSoulOrbs);
                }
                else
                {
                    int finalBones = tieredProgressionEnabled ? _activeSpec.clearBonusBones : 25;
                    int finalSouls = tieredProgressionEnabled ? _activeSpec.clearSoulOrbs : 6;
                    TacticalCameraController.Instance?.AddTrauma(0.65f);
                    ProceduralSfx.Instance?.PlayVictory();
                    VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.SoulViolet, 36);
                    VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.AmberGold, 30);
                    GameRunManager.Instance?.SpawnCurrencyDrops(Position, boneCount: finalBones, soulOrbCount: finalSouls);
                    CastleDestroyed?.Invoke();
                }
            }
        }

        private void CheckThreshold(int index, float ratioLimit, int labelPercent, int soulOrbs, float currentRatio)
        {
            if (_thresholdTriggered[index] || currentRatio > ratioLimit || _currentHealth <= 0f)
                return;

            _thresholdTriggered[index] = true;
            RefreshFortressAppearance();
            TacticalCameraController.Instance?.AddTrauma(0.42f);
            ProceduralSfx.Instance?.PlaySoulMilestone();
            VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.SoulViolet, 24);
            VfxPoolManager.Instance?.SpawnFloatingText(Position + Vector2.up * 1.6f, $"CASTLE {labelPercent}%! +{soulOrbs} SOUL ORBS!", GamePalette.SoulViolet, 1.35f);

            GameRunManager.Instance?.SpawnCurrencyDrops(Position + Vector2.down * 1.4f, boneCount: 8 + index * 4, soulOrbCount: soulOrbs);
            ThresholdBroken?.Invoke(labelPercent, soulOrbs);
        }

        private void Update()
        {
            if (_flashTimer > 0f)
            {
                _flashTimer -= Time.deltaTime;
                if (_flashTimer <= 0f) SetFlash(0f);
            }

            if (_shakeTimer > 0f && _visualRoot != null)
            {
                _shakeTimer -= Time.deltaTime;
                float s = Mathf.Sin(Time.time * 60f) * 0.055f * Mathf.Clamp01(_shakeTimer / 0.14f);
                _visualRoot.localScale = new Vector3(_baseVisualScale.x * (1f + s), _baseVisualScale.y * (1f - s), 1f);
                if (_shakeTimer <= 0f) _visualRoot.localScale = _baseVisualScale;
            }

            if (_flagTransform != null)
            {
                float wave = Mathf.Sin(Time.time * 4.5f) * 5f;
                _flagTransform.localRotation = Quaternion.Euler(0f, 0f, wave);
            }
        }

        private void BuildVisuals()
        {
            var sg = GetComponent<SortingGroup>();
            if (sg == null) sg = gameObject.AddComponent<SortingGroup>();
            sg.sortingLayerName = "World";
            sg.sortingOrder = 0;

            var existing = transform.Find("CastleVisualRoot");
            if (existing != null)
            {
                _visualRoot = existing;
                _baseVisualScale = _visualRoot.localScale;
                var bodyChild = _visualRoot.Find("Body");
                if (bodyChild != null) _bodyRenderer = bodyChild.GetComponent<SpriteRenderer>();
                _flagTransform = _visualRoot.Find("BannerFlag");
                if (_flagTransform != null) _flagRenderer = _flagTransform.GetComponent<SpriteRenderer>();
                BuildFortressFoundation();
                _mpb = new MaterialPropertyBlock();
                return;
            }

            _visualRoot = new GameObject("CastleVisualRoot").transform;
            _visualRoot.SetParent(transform, false);
            _visualRoot.localScale = _baseVisualScale;

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(_visualRoot, false);
            _bodyRenderer = bodyGo.AddComponent<SpriteRenderer>();
            _bodyRenderer.sprite = castleBodySprite != null ? castleBodySprite : RuntimeSpriteFactory.WhitePixelSprite;
            _bodyRenderer.sortingLayerName = "World";
            _bodyRenderer.sortingOrder = 0;
            if (hitFlashMaterial != null)
                _bodyRenderer.sharedMaterial = hitFlashMaterial;

            if (castleBodySprite != null)
            {
                var b = castleBodySprite.bounds;
                bodyGo.transform.localPosition = new Vector3(-b.center.x, -b.center.y + 0.15f, 0f);
            }

            if (castleFlagSprite != null)
            {
                var flagGo = new GameObject("BannerFlag");
                flagGo.transform.SetParent(_visualRoot, false);
                var flagSr = flagGo.AddComponent<SpriteRenderer>();
                _flagRenderer = flagSr;
                flagSr.sprite = castleFlagSprite;
                flagSr.sortingLayerName = "World";
                flagSr.sortingOrder = 2;
                flagGo.transform.localPosition = new Vector3(-0.62f, 1.52f, 0f);
                _flagTransform = flagGo.transform;
            }

            BuildFortressFoundation();
            _mpb = new MaterialPropertyBlock();
        }

        private void BuildFortressFoundation()
        {
            if (_visualRoot == null || _plinthRenderer != null) return;
            var foundation = new GameObject("FortressFoundation_VisualOnly");
            foundation.transform.SetParent(_visualRoot, false);
            foundation.transform.localPosition = new Vector3(0f, -0.36f, 0f);
            foundation.transform.localScale = Vector3.one * 0.9f;
            _plinthRenderer = foundation.AddComponent<SpriteRenderer>();
            _plinthRenderer.sprite = RuntimeSpriteFactory.CastlePlinth;
            _plinthRenderer.sortingLayerName = "World";
            _plinthRenderer.sortingOrder = -2;
        }

        // Update only at resets, tier transitions and existing health milestones.
        private void RefreshFortressAppearance()
        {
            Color rankTint = !tieredProgressionEnabled ? Color.white :
                IsBossTier ? new Color(0.94f, 0.66f, 1f, 1f) :
                CurrentTierNumber >= 4 ? new Color(1f, 0.75f, 0.60f, 1f) :
                CurrentTierNumber >= 2 ? new Color(0.83f, 0.93f, 1f, 1f) : Color.white;
            if (_flagRenderer != null)
                _flagRenderer.color = rankTint;
            if (_plinthRenderer == null) return;
            float damageShade = HealthRatio <= 0.25f ? 0.55f : HealthRatio <= 0.5f ? 0.72f :
                                HealthRatio <= 0.75f ? 0.88f : 1f;
            Color tint = Color.Lerp(rankTint, new Color(0.63f, 0.48f, 0.47f, 1f), 1f - damageShade);
            _plinthRenderer.color = new Color(tint.r * damageShade, tint.g * damageShade,
                tint.b * damageShade, 1f);
        }

        private void SetFlash(float amount)
        {
            if (_bodyRenderer == null || _mpb == null) return;
            _bodyRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(FlashAmountId, amount);
            _bodyRenderer.SetPropertyBlock(_mpb);
        }
    }
}
