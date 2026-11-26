using System;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Lightweight pooled 2D animated spell effect player (zero allocations at runtime).
    /// Plays sliced 100x100 pixel-art spell strips (Heal, Smite, Frost Burst, Fireball Explosion, Necrotic Blast, Summon Circle)
    /// and automatically returns itself to GameRunManager's ObjectPool upon completion.
    /// </summary>
    public class SpellEffectAgent : MonoBehaviour
    {
        private SpriteRenderer _renderer;
        private Sprite[] _frames;
        private float _frameDuration;
        private float _elapsed;
        private int _currentIndex;
        private Action<SpellEffectAgent> _onFinished;
        private bool _active;

        private void Awake()
        {
            var visGo = new GameObject("SpellSprite");
            visGo.transform.SetParent(transform, false);
            _renderer = visGo.AddComponent<SpriteRenderer>();
            _renderer.sortingLayerName = "VFX";
            _renderer.sortingOrder = 18;
        }

        public void Play(
            Sprite[] frames,
            Vector2 worldPos,
            float fps,
            float scale,
            Color tint,
            Action<SpellEffectAgent> onFinished)
        {
            _frames = frames;
            _frameDuration = 1f / Mathf.Max(4f, fps);
            _elapsed = 0f;
            _currentIndex = 0;
            _onFinished = onFinished;

            if (_frames == null || _frames.Length == 0)
            {
                _active = false;
                onFinished?.Invoke(this);
                return;
            }

            _active = true;
            transform.position = new Vector3(worldPos.x, worldPos.y, 0f);
            if (_renderer != null)
            {
                _renderer.sprite = _frames[0];
                _renderer.color = tint;
                _renderer.transform.localScale = Vector3.one * Mathf.Max(0.25f, scale);
            }
        }

        public void TickEffect(float dt)
        {
            if (!_active) return;

            _elapsed += dt;
            int nextIndex = Mathf.FloorToInt(_elapsed / _frameDuration);
            if (nextIndex >= _frames.Length)
            {
                _active = false;
                var cb = _onFinished;
                _onFinished = null;
                _frames = null;
                cb?.Invoke(this);
                return;
            }

            if (nextIndex != _currentIndex)
            {
                _currentIndex = nextIndex;
                if (_renderer != null)
                    _renderer.sprite = _frames[_currentIndex];
            }
        }
    }
}
