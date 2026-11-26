using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BreakMyBones
{
    /// <summary>
    /// Central enemy stronghold (Main Castle).
    /// Fires threshold milestones at 75%, 50%, 25%, and 0% HP — showering Soul Orbs and spawning Royal Reinforcement Guards!
    /// </summary>
    public class CastleController : MonoBehaviour, ICombatTarget
    {
        public static CastleController Instance { get; private set; }

        [Header("Castle Settings")]
        public float maxHealth = 1200f;
        public float bodyRadius = 2.05f;
        public int maxAttackers = 32;

        public Sprite castleBodySprite;
        public Sprite castleFlagSprite;
        public Material hitFlashMaterial;

        private float _currentHealth;
        private readonly HashSet<int> _attackers = new HashSet<int>();
        private readonly bool[] _thresholdTriggered = new bool[3]; // 75%, 50%, 25%

        private SpriteRenderer _bodyRenderer;
        private Transform _flagTransform;
        private MaterialPropertyBlock _mpb;
        private float _flashTimer;
        private float _shakeTimer;
        private Vector3 _baseVisualScale = Vector3.one * 1.45f;
        private Transform _visualRoot;

        public float CurrentHealth => _currentHealth;
        public float HealthRatio => Mathf.Clamp01(_currentHealth / Mathf.Max(1f, maxHealth));

        public event Action<float, float> HealthChanged;
        public event Action<int, int> ThresholdBroken; // (thresholdPercent, soulOrbsRewarded)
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
            SetFlash(0f);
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

            float ratio = HealthRatio;
            CheckThreshold(0, 0.75f, 75, soulOrbs: 2, ratio);
            CheckThreshold(1, 0.50f, 50, soulOrbs: 3, ratio);
            CheckThreshold(2, 0.25f, 25, soulOrbs: 4, ratio);

            if (_currentHealth <= 0f)
            {
                _attackers.Clear();
                TacticalCameraController.Instance?.AddTrauma(0.65f);
                ProceduralSfx.Instance?.PlayVictory();
                VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.SoulViolet, 36);
                VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.AmberGold, 30);
                GameRunManager.Instance?.SpawnCurrencyDrops(Position, boneCount: 25, soulOrbCount: 6);
                CastleDestroyed?.Invoke();
            }
        }

        private void CheckThreshold(int index, float ratioLimit, int labelPercent, int soulOrbs, float currentRatio)
        {
            if (_thresholdTriggered[index] || currentRatio > ratioLimit || _currentHealth <= 0f)
                return;

            _thresholdTriggered[index] = true;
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
                float s = Mathf.Sin(Time.time * 60f) * 0.055f * (_shakeTimer / 0.12f);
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
                flagSr.sprite = castleFlagSprite;
                flagSr.sortingLayerName = "World";
                flagSr.sortingOrder = 2;
                flagGo.transform.localPosition = new Vector3(-0.62f, 1.52f, 0f);
                _flagTransform = flagGo.transform;
            }

            _mpb = new MaterialPropertyBlock();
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
