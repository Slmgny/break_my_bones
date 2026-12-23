using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BreakMyBones
{
    public enum CurrencyKind
    {
        Bone,
        SoulOrb,
        Energy
    }

    /// <summary>
    /// Pooled Bone, Star & Energy Orb drop that pops out with a juicy bounce, lingers briefly,
    /// accelerates toward the mouse cursor if nearby, and collects smoothly.
    /// Energy orbs require mouse hover to collect and expire after a short duration.
    /// </summary>
    public class ResourcePickup : MonoBehaviour
    {
        public CurrencyKind Kind { get; private set; }
        public int Amount { get; private set; }
        public bool WasExpired { get; private set; }

        private SpriteRenderer _renderer;
        private SpriteRenderer _shadow;

        private Vector2 _groundPos;
        private Vector2 _velocity;
        private float _heightZ;
        private float _verticalVel;
        private float _age;
        private float _collectAge;
        private float _autoCollectDelay;
        private float _lifetime;
        private bool _collecting;
        private Action<ResourcePickup> _onCollected;

        private void Awake()
        {
            var shadowGo = new GameObject("Shadow");
            shadowGo.transform.SetParent(transform, false);
            _shadow = shadowGo.AddComponent<SpriteRenderer>();
            _shadow.sprite = RuntimeSpriteFactory.ShadowSprite;
            _shadow.color = GamePalette.ShadowTint;
            _shadow.sortingLayerName = "Shadows";
            _shadow.sortingOrder = 2;
            _shadow.transform.localScale = new Vector3(0.55f, 0.55f, 1f);

            var visGo = new GameObject("Icon");
            visGo.transform.SetParent(transform, false);
            _renderer = visGo.AddComponent<SpriteRenderer>();
            _renderer.sortingLayerName = "VFX";
            _renderer.sortingOrder = 18;
        }

        public void Launch(CurrencyKind kind, int amount, Vector2 startPos, Action<ResourcePickup> onCollected)
        {
            Kind = kind;
            Amount = amount;
            WasExpired = false;
            _onCollected = onCollected;

            _groundPos = startPos;
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float speed = kind == CurrencyKind.SoulOrb
                ? UnityEngine.Random.Range(1.8f, 3.4f)
                : kind == CurrencyKind.Energy
                    ? UnityEngine.Random.Range(1.2f, 2.6f)
                    : UnityEngine.Random.Range(1.0f, 2.4f);
            _velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed;

            _heightZ = 0.25f;
            _verticalVel = UnityEngine.Random.Range(3.2f, 4.8f);
            _age = 0f;
            _collectAge = 0f;
            _autoCollectDelay = kind == CurrencyKind.Energy
                ? float.PositiveInfinity
                : (kind == CurrencyKind.SoulOrb ? 0.95f : 0.65f);
            _lifetime = kind == CurrencyKind.Energy ? 12f : float.PositiveInfinity;
            _collecting = false;

            _renderer.color = Color.white;
            _renderer.sprite = kind switch
            {
                CurrencyKind.SoulOrb => RuntimeSpriteFactory.StarSprite,
                CurrencyKind.Energy => RuntimeSpriteFactory.EnergyOrbSprite,
                _ => RuntimeSpriteFactory.BoneSprite
            };
            float baseScale = kind switch
            {
                CurrencyKind.SoulOrb => 1.35f,
                CurrencyKind.Energy => 1.20f,
                _ => 1.05f
            };
            _renderer.transform.localScale = Vector3.one * baseScale;

            UpdateTransforms();
        }

        public void ForceCollectNow()
        {
            _collecting = true;
            _autoCollectDelay = 0f;
        }

        public void TickPickup(float dt)
        {
            _age += dt;

            if (!_collecting)
            {
                // Parabolic bounce on courtyard floor
                if (_heightZ > 0f || _verticalVel > 0f)
                {
                    _groundPos += _velocity * dt;
                    _velocity *= Mathf.Max(0f, 1f - dt * 3.5f);
                    _verticalVel -= 14f * dt;
                    _heightZ += _verticalVel * dt;
                    if (_heightZ <= 0f)
                    {
                        _heightZ = 0f;
                        if (Mathf.Abs(_verticalVel) > 1.2f)
                            _verticalVel = -_verticalVel * 0.35f;
                        else
                            _verticalVel = 0f;
                    }
                }
                else
                {
                    // Gentle hover pulse
                    _heightZ = 0.08f + Mathf.Sin(_age * 5.5f) * 0.05f;
                }

                // Cursor proximity magnet OR auto-collect timer
                if (_age >= _autoCollectDelay)
                {
                    _collecting = true;
                    _collectAge = 0f;
                }
                else if (Mouse.current != null && TacticalCameraController.Instance != null)
                {
                    Vector2 mp = Mouse.current.position.ReadValue();
                    Vector3 wp = TacticalCameraController.Instance.Cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, 10f));
                    float hoverRadius = Kind == CurrencyKind.Energy ? 2.2f : 2.6f;
                    if (Vector2.Distance(_groundPos, wp) < hoverRadius)
                    {
                        _collecting = true;
                        _collectAge = 0f;
                        if (_renderer != null) _renderer.color = Color.white;
                    }
                }

                if (!_collecting && Kind == CurrencyKind.Energy)
                {
                    float remaining = _lifetime - _age;
                    if (remaining <= 0f)
                    {
                        WasExpired = true;
                        var cb = _onCollected;
                        _onCollected = null;
                        cb?.Invoke(this);
                        return;
                    }

                    if (remaining < 2.5f && _renderer != null)
                    {
                        float blink = 0.35f + 0.65f * Mathf.Abs(Mathf.Sin(_age * 10f));
                        float fade = Mathf.Clamp01(remaining / 2.5f);
                        _renderer.color = new Color(1f, 1f, 1f, Mathf.Clamp01(fade * blink));
                    }
                }

                UpdateTransforms();
            }
            else
            {
                _collectAge += dt;
                // Zip upward toward top-left Energy HUD bar (Energy) or top-right bank (Bones/Stars)
                var cam = TacticalCameraController.Instance != null ? TacticalCameraController.Instance.Cam : Camera.main;
                Vector2 targetWorld = _groundPos + new Vector2(0f, 3f);
                if (cam != null)
                {
                    Vector3 hudCorner = Kind == CurrencyKind.Energy
                        ? cam.ViewportToWorldPoint(new Vector3(0.14f, 0.92f, 10f))
                        : cam.ViewportToWorldPoint(new Vector3(0.90f, 0.92f, 10f));
                    targetWorld = new Vector2(hudCorner.x, hudCorner.y);
                }

                _groundPos = Vector2.MoveTowards(_groundPos, targetWorld, dt * 28f);
                _heightZ = Mathf.Lerp(_heightZ, 0f, dt * 10f);
                UpdateTransforms();

                if (Vector2.Distance(_groundPos, targetWorld) < 0.45f || _collectAge > 1.5f)
                {
                    var cb = _onCollected;
                    _onCollected = null;
                    cb?.Invoke(this);
                }
            }
        }

        private void UpdateTransforms()
        {
            transform.position = new Vector3(_groundPos.x, _groundPos.y, 0f);
            if (_renderer != null)
                _renderer.transform.localPosition = new Vector3(0f, _heightZ, 0f);
        }
    }
}
