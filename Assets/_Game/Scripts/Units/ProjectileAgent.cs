using System;
using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Lightweight pooled 2D arrow projectile (zero Rigidbody2D overhead) supporting parabolic flight arc,
    /// velocity-aligned rotation, soft target tracking, wall collision, and spatial-hash impact fallback.
    /// </summary>
    public class ProjectileAgent : MonoBehaviour
    {
        private static readonly ICombatTarget[] SharedAoeBuffer = new ICombatTarget[16];

        private SpriteRenderer _renderer;
        private TeamId _ownerTeam;
        private Vector2 _startPos;
        private Vector2 _targetPos;
        private Vector2 _prevVisualPos;
        private ICombatTarget _lockedTarget;
        private float _damage;
        private float _arcHeight;
        private float _duration;
        private float _elapsed;
        private float _aoeRadius;
        private float _slowFactor;
        private float _slowDuration;
        private Sprite[] _flightFrames;
        private Sprite[] _impactEffectFrames;
        private float _impactEffectScale = 1f;
        private Action<ProjectileAgent> _onFinished;
        private bool _active;

        private void Awake()
        {
            var visGo = new GameObject("ArrowSprite");
            visGo.transform.SetParent(transform, false);
            _renderer = visGo.AddComponent<SpriteRenderer>();
            _renderer.sortingLayerName = "VFX";
            _renderer.sortingOrder = 16;
        }

        public void Launch(
            Sprite sprite,
            TeamId ownerTeam,
            Vector2 startPos,
            Vector2 targetPos,
            ICombatTarget lockedTarget,
            float damage,
            float speed,
            float arcHeight,
            Action<ProjectileAgent> onFinished,
            Sprite[] flightFrames = null,
            float aoeRadius = 0f,
            float slowFactor = 1f,
            float slowDuration = 0f,
            Sprite[] impactEffectFrames = null,
            float impactEffectScale = 1f)
        {
            _ownerTeam = ownerTeam;
            _startPos = startPos;
            _targetPos = targetPos;
            _prevVisualPos = startPos;
            _lockedTarget = lockedTarget;
            _damage = damage;
            _arcHeight = Mathf.Max(0f, arcHeight);
            _aoeRadius = Mathf.Max(0f, aoeRadius);
            _slowFactor = Mathf.Clamp(slowFactor, 0.25f, 1f);
            _slowDuration = Mathf.Max(0f, slowDuration);
            _flightFrames = flightFrames;
            _impactEffectFrames = impactEffectFrames;
            _impactEffectScale = Mathf.Max(0.35f, impactEffectScale);
            _onFinished = onFinished;
            _elapsed = 0f;
            _active = true;

            float dist = Vector2.Distance(startPos, targetPos);
            _duration = Mathf.Clamp(dist / Mathf.Max(2f, speed), 0.08f, 1.35f);

            if (_renderer != null)
            {
                Sprite initSprite = (_flightFrames != null && _flightFrames.Length > 0) ? _flightFrames[0] : sprite;
                _renderer.sprite = initSprite != null ? initSprite : RuntimeSpriteFactory.BoneSprite;
                _renderer.color = Color.white;
                _renderer.transform.localScale = Vector3.one * (_flightFrames != null && _flightFrames.Length > 0 ? 1.0f : 0.92f);
            }

            transform.position = new Vector3(startPos.x, startPos.y, 0f);
            Vector2 initDir = targetPos - startPos;
            if (initDir.sqrMagnitude > 0.0001f)
            {
                float angle = Mathf.Atan2(initDir.y, initDir.x) * Mathf.Rad2Deg;
                transform.rotation = Quaternion.Euler(0f, 0f, angle);
            }
        }

        public void TickProjectile(float dt)
        {
            if (!_active) return;

            // Softly track living target so moving units do not trivially dodge every arrow
            if (_lockedTarget != null && _lockedTarget.IsAlive)
            {
                Vector2 aim = _lockedTarget.Position + Vector2.up * (_lockedTarget.IsStructure ? 0.55f : 0.35f);
                _targetPos = Vector2.Lerp(_targetPos, aim, Mathf.Clamp01(dt * 12f));
            }

            _elapsed += dt;
            float t = Mathf.Clamp01(_elapsed / _duration);

            if (_flightFrames != null && _flightFrames.Length > 1 && _renderer != null)
            {
                int frameIdx = Mathf.FloorToInt(_elapsed * 12f) % _flightFrames.Length;
                _renderer.sprite = _flightFrames[frameIdx];
            }

            Vector2 groundPos = Vector2.Lerp(_startPos, _targetPos, t);
            float arc = Mathf.Sin(t * Mathf.PI) * _arcHeight;
            Vector2 visualPos = groundPos + new Vector2(0f, arc);

            Vector2 vel = visualPos - _prevVisualPos;
            if (vel.sqrMagnitude > 0.00001f)
            {
                float angle = Mathf.Atan2(vel.y, vel.x) * Mathf.Rad2Deg;
                transform.rotation = Quaternion.Euler(0f, 0f, angle);
            }

            transform.position = new Vector3(visualPos.x, visualPos.y, 0f);
            _prevVisualPos = visualPos;

            // Stop on impassable terrain walls (e.g. stone walls on MainGame) without blocking Castle hits
            if (t > 0.12f && t < 0.92f && BattleGridManager.Instance != null)
            {
                if (!BattleGridManager.Instance.IsWalkableWorldPos(groundPos))
                {
                    bool nearCastle = CastleController.Instance != null &&
                                      Vector2.Distance(groundPos, CastleController.Instance.Position) <= CastleController.Instance.BodyRadius + 0.9f;
                    if (!nearCastle)
                    {
                        ImpactAndFinish(groundPos, hitTarget: null);
                        return;
                    }
                }
            }

            // Early impact if close to locked target in second half of flight
            if (t >= 0.40f && _lockedTarget != null && _lockedTarget.IsAlive)
            {
                float hitRad = _lockedTarget.BodyRadius + 0.25f;
                if (Vector2.Distance(groundPos, _lockedTarget.Position) <= hitRad)
                {
                    ImpactAndFinish(groundPos, _lockedTarget);
                    return;
                }
            }

            if (t >= 1f)
            {
                ICombatTarget hit = ResolveImpactTarget(groundPos);
                ImpactAndFinish(groundPos, hit);
            }
        }

        private ICombatTarget ResolveImpactTarget(Vector2 pos)
        {
            if (_lockedTarget != null && _lockedTarget.IsAlive)
            {
                float maxMissDist = _lockedTarget.BodyRadius + 1.15f;
                if (Vector2.Distance(pos, _lockedTarget.Position) <= maxMissDist)
                    return _lockedTarget;
            }

            TeamId enemyTeam = _ownerTeam == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
            var grid = BattleGridManager.Instance?.SpatialGrid;
            if (grid != null)
            {
                var nearby = grid.FindNearestAvailableEnemy(pos, 0.85f, enemyTeam, requireSlot: false);
                if (nearby != null && nearby.IsAlive)
                    return nearby;
            }

            if (_ownerTeam == TeamId.Skeleton && CastleController.Instance != null && CastleController.Instance.IsAlive)
            {
                if (Vector2.Distance(pos, CastleController.Instance.Position) <= CastleController.Instance.BodyRadius + 0.85f)
                    return CastleController.Instance;
            }

            return null;
        }

        private void ImpactAndFinish(Vector2 impactPos, ICombatTarget hitTarget)
        {
            if (!_active) return;
            _active = false;

            if (_impactEffectFrames != null && _impactEffectFrames.Length > 0)
            {
                GameRunManager.Instance?.SpawnSpellEffect(_impactEffectFrames, impactPos, fps: 12f, scale: _impactEffectScale, tint: Color.white);
            }

            if (_aoeRadius > 0.1f)
            {
                TeamId enemyTeam = _ownerTeam == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
                var grid = BattleGridManager.Instance?.SpatialGrid;
                int hits = grid != null
                    ? grid.QueryMeleeArc(impactPos, Vector2.right, _aoeRadius, -2f, enemyTeam, SharedAoeBuffer, SharedAoeBuffer.Length)
                    : 0;

                bool hitCastle = false;
                for (int i = 0; i < hits; i++)
                {
                    var victim = SharedAoeBuffer[i];
                    if (victim == null || !victim.IsAlive) continue;
                    victim.TakeDamage(_damage, impactPos);
                    GameRunManager.Instance?.RecordDamageDealt(_ownerTeam, _damage);
                    if (_slowDuration > 0f && victim is UnitAgent ua)
                        ua.ApplySlow(_slowFactor, _slowDuration);
                    if (ReferenceEquals(victim, CastleController.Instance))
                        hitCastle = true;
                }

                if (!hitCastle && _ownerTeam == TeamId.Skeleton && CastleController.Instance != null && CastleController.Instance.IsAlive)
                {
                    float distToCastle = Vector2.Distance(impactPos, CastleController.Instance.Position) - CastleController.Instance.BodyRadius;
                    if (distToCastle <= _aoeRadius)
                    {
                        CastleController.Instance.TakeDamage(_damage, impactPos);
                        GameRunManager.Instance?.RecordDamageDealt(_ownerTeam, _damage);
                    }
                }
            }
            else if (hitTarget != null && hitTarget.IsAlive)
            {
                hitTarget.TakeDamage(_damage, _startPos);
                GameRunManager.Instance?.RecordDamageDealt(_ownerTeam, _damage);
                if (_slowDuration > 0f && hitTarget is UnitAgent ua)
                    ua.ApplySlow(_slowFactor, _slowDuration);
            }
            else
            {
                VfxPoolManager.Instance?.PlayImpactSparks(impactPos, GamePalette.TextSecondary, 3);
            }

            var cb = _onFinished;
            _onFinished = null;
            _lockedTarget = null;
            _flightFrames = null;
            _impactEffectFrames = null;
            cb?.Invoke(this);
        }
    }
}
