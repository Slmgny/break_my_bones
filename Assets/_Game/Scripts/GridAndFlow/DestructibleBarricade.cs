using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BreakMyBones
{
    /// <summary>
    /// Destructible wooden log / boulder barricade blocking courtyard chokepoints.
    /// When destroyed by skeletons, lowers local cell cost and triggers an instant Flow Field rebuild.
    /// </summary>
    public class DestructibleBarricade : MonoBehaviour, ICombatTarget
    {
        public float maxHealth = 95f;
        public int maxAttackers = 5;
        public float bodyRadius = 0.72f;
        public Vector2Int[] occupiedCells;

        private float _currentHealth;
        private readonly HashSet<int> _attackers = new HashSet<int>();
        private SpriteRenderer _spriteRenderer;
        private MaterialPropertyBlock _mpb;
        private float _flashTimer;
        private Vector3 _baseScale;
        private float _shakeTimer;

        private Transform _hpBarRoot;
        private Transform _hpBarFill;

        public event Action<DestructibleBarricade> Destroyed;

        public TeamId Team => TeamId.Defender;
        public Vector2 Position => transform.position;
        public float BodyRadius => bodyRadius;
        public bool IsAlive => _currentHealth > 0f && gameObject.activeInHierarchy;
        public bool IsStructure => true;
        public bool HasFreeAttackerSlot => IsAlive && _attackers.Count < maxAttackers;

        private static readonly int FlashAmountId = Shader.PropertyToID("_FlashAmount");

        public void Initialize(Sprite sprite, Material hitFlashMaterial, Vector2Int[] cells, float hp)
        {
            occupiedCells = cells;
            maxHealth = hp;
            _currentHealth = hp;
            _attackers.Clear();

            var sg = GetComponent<SortingGroup>();
            if (sg == null) sg = gameObject.AddComponent<SortingGroup>();
            sg.sortingLayerName = "World";
            sg.sortingOrder = 0;

            _spriteRenderer = GetComponentInChildren<SpriteRenderer>();
            if (_spriteRenderer == null)
            {
                var vis = new GameObject("Visual");
                vis.transform.SetParent(transform, false);
                _spriteRenderer = vis.AddComponent<SpriteRenderer>();
            }

            _spriteRenderer.sprite = sprite;
            _spriteRenderer.sortingLayerName = "World";
            if (hitFlashMaterial != null)
                _spriteRenderer.sharedMaterial = hitFlashMaterial;

            // Center sprite on root
            if (sprite != null)
            {
                var b = sprite.bounds;
                _spriteRenderer.transform.localPosition = new Vector3(-b.center.x, -b.center.y, 0f);
            }

            _baseScale = transform.localScale;
            _mpb = new MaterialPropertyBlock();
            BuildWorldHealthBar();
            UpdateHealthBar();
        }

        public void ResetBarricade()
        {
            _currentHealth = maxHealth;
            _attackers.Clear();
            _flashTimer = 0f;
            _shakeTimer = 0f;
            transform.localScale = _baseScale;
            gameObject.SetActive(true);
            SetFlash(0f);
            UpdateHealthBar();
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
            _flashTimer = 0.09f;
            _shakeTimer = 0.10f;
            SetFlash(0.85f);
            UpdateHealthBar();

            ProceduralSfx.Instance?.PlayHit(false);
            VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.AmberGold, 5);

            if (_currentHealth <= 0f)
            {
                _attackers.Clear();
                VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.BoneIvory, 14);
                TacticalCameraController.Instance?.AddTrauma(0.22f);
                ProceduralSfx.Instance?.PlayHit(true);
                Destroyed?.Invoke(this);
                gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (_flashTimer > 0f)
            {
                _flashTimer -= Time.deltaTime;
                SetFlash(_flashTimer > 0f ? 0.85f : 0f);
            }

            if (_shakeTimer > 0f)
            {
                _shakeTimer -= Time.deltaTime;
                float s = Mathf.Sin(Time.time * 55f) * 0.06f * (_shakeTimer / 0.10f);
                transform.localScale = new Vector3(_baseScale.x * (1f + s), _baseScale.y * (1f - s), 1f);
                if (_shakeTimer <= 0f) transform.localScale = _baseScale;
            }
        }

        private void SetFlash(float amount)
        {
            if (_spriteRenderer == null || _mpb == null) return;
            _spriteRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(FlashAmountId, amount);
            _spriteRenderer.SetPropertyBlock(_mpb);
        }

        private void BuildWorldHealthBar()
        {
            if (_hpBarRoot != null) return;
            var root = new GameObject("BarricadeHP");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(0f, 0.95f, 0f);
            _hpBarRoot = root.transform;

            var bg = new GameObject("Bg").AddComponent<SpriteRenderer>();
            bg.transform.SetParent(_hpBarRoot, false);
            bg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            bg.color = GamePalette.AbyssBg;
            bg.sortingLayerName = "VFX";
            bg.sortingOrder = 10;
            bg.transform.localScale = new Vector3(1.15f, 0.14f, 1f);

            var fillPivot = new GameObject("FillPivot").transform;
            fillPivot.SetParent(_hpBarRoot, false);
            fillPivot.localPosition = new Vector3(-0.55f, 0f, 0f);
            _hpBarFill = fillPivot;

            var fill = new GameObject("Fill").AddComponent<SpriteRenderer>();
            fill.transform.SetParent(fillPivot, false);
            fill.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            fill.color = GamePalette.AmberGold;
            fill.sortingLayerName = "VFX";
            fill.sortingOrder = 11;
            fill.transform.localPosition = new Vector3(0.55f, 0f, 0f);
            fill.transform.localScale = new Vector3(1.10f, 0.09f, 1f);
        }

        private void UpdateHealthBar()
        {
            if (_hpBarRoot == null) return;
            float ratio = Mathf.Clamp01(_currentHealth / Mathf.Max(1f, maxHealth));
            _hpBarRoot.gameObject.SetActive(ratio < 0.999f && ratio > 0f);
            if (_hpBarFill != null)
                _hpBarFill.localScale = new Vector3(ratio, 1f, 1f);
        }
    }
}
