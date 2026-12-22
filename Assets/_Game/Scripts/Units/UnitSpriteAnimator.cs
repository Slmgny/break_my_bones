using System;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Lightweight high-FPS Aseprite clip player for 200+ simultaneous units.
    /// Synchronizes attack playback speed with AttackSpeed stat and fires OnImpactFrame on the exact sword-strike frame.
    /// </summary>
    public class UnitSpriteAnimator : MonoBehaviour
    {
        private Transform _visualPivot;
        private SpriteRenderer _spriteRenderer;
        private MaterialPropertyBlock _mpb;

        private SpriteClipData _currentClip;
        private int _frameIndex;
        private float _frameTimer;
        private float _playbackSpeed = 1f;
        private bool _loopCurrent;
        private bool _impactFiredThisCycle;
        private bool _clipFinished;

        private Action _onImpactCallback;
        private Action _onCompleteCallback;

        private float _flashTimer;
        private float _bobPhase;

        private static readonly int FlashAmountId = Shader.PropertyToID("_FlashAmount");
        private static readonly int StripBakedShadowId = Shader.PropertyToID("_StripBakedShadow");

        public static bool HideBakedCharacterShadows = true;

        public bool IsClipFinished => _clipFinished;
        public bool IsLooping => _loopCurrent;
        public SpriteRenderer Renderer => _spriteRenderer;

        public void SetupVisualHierarchy(Material hitFlashMat, Vector2 visualOffset, float scaleMult)
        {
            if (_visualPivot == null)
            {
                _visualPivot = new GameObject("VisualPivot").transform;
                _visualPivot.SetParent(transform, false);

                var spriteGo = new GameObject("Sprite");
                spriteGo.transform.SetParent(_visualPivot, false);
                _spriteRenderer = spriteGo.AddComponent<SpriteRenderer>();
                _spriteRenderer.sortingLayerName = "World";
                _spriteRenderer.sortingOrder = 0;
            }

            if (hitFlashMat != null)
                _spriteRenderer.sharedMaterial = hitFlashMat;

            _spriteRenderer.transform.localPosition = new Vector3(visualOffset.x, visualOffset.y, 0f);
            _visualPivot.localScale = new Vector3(scaleMult, scaleMult, 1f);
            _mpb ??= new MaterialPropertyBlock();
            _bobPhase = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            ResetAnimatorState();
        }

        public void ResetAnimatorState()
        {
            _currentClip = null;
            _onImpactCallback = null;
            _onCompleteCallback = null;
            _clipFinished = true;
            _loopCurrent = false;
            _frameIndex = 0;
            _frameTimer = 0f;
            _impactFiredThisCycle = false;
            _flashTimer = 0f;
            SetFlash(0f);
        }

        public void SetFacing(float dirX, float scaleMult)
        {
            if (_visualPivot == null || Mathf.Abs(dirX) < 0.05f) return;
            float sign = dirX >= 0f ? 1f : -1f;
            _visualPivot.localScale = new Vector3(sign * scaleMult, scaleMult, 1f);
        }

        public void SetTeamTint(TeamId team)
        {
            if (_spriteRenderer == null) return;
            // Preserve the original pixel art: subtle cool attackers / warm defenders.
            _spriteRenderer.color = team == TeamId.Skeleton
                ? new Color(0.78f, 1f, 0.94f, 1f)
                : new Color(1f, 0.83f, 0.77f, 1f);
        }

        public void TriggerHitFlash(float duration = 0.09f)
        {
            _flashTimer = duration;
            SetFlash(0.92f);
        }

        public void PlayClip(SpriteClipData clip, bool loop, float speedMultiplier = 1f, Action onImpact = null, Action onComplete = null, bool forceRestart = false)
        {
            if (clip == null || clip.frames == null || clip.frames.Length == 0)
            {
                _clipFinished = true;
                onImpact?.Invoke();
                onComplete?.Invoke();
                return;
            }

            if (!forceRestart && _currentClip == clip && !_clipFinished)
            {
                _playbackSpeed = Mathf.Max(0.1f, speedMultiplier);
                return;
            }

            _currentClip = clip;
            _loopCurrent = loop;
            _playbackSpeed = Mathf.Max(0.1f, speedMultiplier);
            _frameIndex = 0;
            _frameTimer = 0f;
            _impactFiredThisCycle = false;
            _clipFinished = false;
            _onImpactCallback = onImpact;
            _onCompleteCallback = onComplete;

            ApplyFrame(0);
        }

        public void TickAnimator(float dt, bool isMoving)
        {
            if (_flashTimer > 0f)
            {
                _flashTimer -= dt;
                if (_flashTimer <= 0f)
                    SetFlash(0f);
            }

            // Subtle breathing / stride bounce on pivot Y so units feel alive
            if (_visualPivot != null)
            {
                _bobPhase += dt * (isMoving ? 14f : 3.5f);
                float bobY = isMoving ? Mathf.Abs(Mathf.Sin(_bobPhase)) * 0.045f : Mathf.Sin(_bobPhase) * 0.015f;
                _visualPivot.localPosition = new Vector3(0f, bobY, 0f);
            }

            if (_currentClip == null || _currentClip.frames == null || _currentClip.frames.Length == 0 || _clipFinished)
                return;

            float frameDur = (_currentClip.frameDurations != null && _frameIndex < _currentClip.frameDurations.Length)
                ? Mathf.Max(0.02f, _currentClip.frameDurations[_frameIndex])
                : 0.10f;

            _frameTimer += dt * _playbackSpeed;
            while (_frameTimer >= frameDur && !_clipFinished)
            {
                _frameTimer -= frameDur;
                _frameIndex++;

                if (_frameIndex >= _currentClip.frames.Length)
                {
                    if (_loopCurrent)
                    {
                        _frameIndex = 0;
                        _impactFiredThisCycle = false;
                        ApplyFrame(0);
                    }
                    else
                    {
                        _frameIndex = _currentClip.frames.Length - 1;
                        _clipFinished = true;
                        var cb = _onCompleteCallback;
                        _onCompleteCallback = null;
                        cb?.Invoke();
                        break;
                    }
                }
                else
                {
                    ApplyFrame(_frameIndex);
                }

                frameDur = (_currentClip.frameDurations != null && _frameIndex < _currentClip.frameDurations.Length)
                    ? Mathf.Max(0.02f, _currentClip.frameDurations[_frameIndex])
                    : 0.10f;
            }
        }

        private void ApplyFrame(int idx)
        {
            if (_spriteRenderer != null && idx >= 0 && idx < _currentClip.frames.Length)
            {
                _spriteRenderer.sprite = _currentClip.frames[idx];
            }

            if (!_impactFiredThisCycle && _onImpactCallback != null && idx == _currentClip.impactFrameIndex)
            {
                _impactFiredThisCycle = true;
                _onImpactCallback.Invoke();
            }
        }

        private void SetFlash(float amount)
        {
            if (_spriteRenderer == null || _mpb == null) return;
            _spriteRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(FlashAmountId, amount);
            _mpb.SetFloat(StripBakedShadowId, HideBakedCharacterShadows ? 1f : 0f);
            _spriteRenderer.SetPropertyBlock(_mpb);
        }
    }
}
