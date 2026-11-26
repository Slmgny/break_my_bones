using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BreakMyBones
{
    public enum UnitState
    {
        Summoning,
        Marching,
        Engaging,
        Attacking,
        ReturningToPost,
        Dying
    }

    /// <summary>
    /// Autonomous combat agent driving both Necromancer Skeletons and Castle Defender Guards.
    /// Uses FlowField + SpatialHashGrid separation when marching, attacker-slot capping to prevent gate jams,
    /// guard leash radius, and frame-accurate Aseprite melee strike detection.
    /// </summary>
    public class UnitAgent : MonoBehaviour, ICombatTarget
    {
        private static int _nextAgentId = 1;
        private static readonly ICombatTarget[] SharedHitBuffer = new ICombatTarget[8];
        private static readonly UnitAgent[] SharedAllyBuffer = new UnitAgent[20];

        public int AgentId { get; private set; }
        public UnitArchetypeData Archetype { get; private set; }
        public UnitState State { get; private set; }

        // Runtime scaled stats
        public float MaxHealth { get; private set; }
        public float CurrentHealth { get; private set; }
        public float AttackDamage { get; private set; }
        public float AttacksPerSecond { get; private set; }
        public float MoveSpeed { get; private set; }
        public float DamageReduction { get; private set; }
        public bool HasRebirthAvailable { get; private set; }
        private float _bonusAttackRange;

        private bool IsRangedUnit => Archetype != null && Archetype.isRanged;
        private float EffectiveAttackRange => (Archetype != null ? Archetype.attackRange : 0.95f) + _bonusAttackRange;

        private Vector2 _guardPostOrigin;
        private bool _hasPatrolRoute;
        private float _patrolRadius;
        private Vector2 _patrolTargetPos;
        private float _patrolPauseTimer;
        private float _patrolLegTimer;
        private Vector2 _facingDir = Vector2.right;
        private ICombatTarget _currentTarget;
        private bool _claimedTargetSlot;
        private readonly HashSet<int> _attackersOnMe = new HashSet<int>();

        private float _scanTimer;
        private float _attackCooldownTimer;
        private float _alertPopupCooldown;
        private float _recentCastleHitTimer;
        private float _castleDefenseOverrideTimer;
        private int _castleWrapSign;
        private int _attackComboIndex;
        private int _lastCastComboIndex;
        private float _slowTimer;
        private float _slowFactor = 1f;
        private float _fieldSummonTimer;
        private int _bonusMinionsPerCast;
        private UnitAgent _healTarget;

        private bool _isBeingKnockedBack;
        private Vector2 _knockbackStartPos;
        private Vector2 _knockbackEndPos;
        private float _knockbackElapsed;
        private float _knockbackDuration;

        private UnitSpriteAnimator _animator;
        private Transform _hpBarRoot;
        private Transform _hpBarFill;
        private SpriteRenderer _hpFillRenderer;
        private SpriteRenderer _alertIconRenderer;
        private float _alertIconTimer;
        private const float AlertIconDuration = 1.15f;

        public event Action<UnitAgent> Died;

        public TeamId Team => Archetype != null ? Archetype.team : TeamId.Skeleton;
        public Vector2 Position => transform.position;
        public float BodyRadius => Archetype != null ? Archetype.bodyRadius : 0.35f;
        public bool IsAlive => State != UnitState.Dying && CurrentHealth > 0f && gameObject.activeInHierarchy;
        public bool IsStructure => false;
        public bool HasFreeAttackerSlot => IsAlive && _attackersOnMe.Count < (Archetype != null ? Archetype.maxAttackers : 3);
        public bool IsTargetingCastle => IsAlive && Team == TeamId.Skeleton && CastleController.Instance != null && ReferenceEquals(_currentTarget, CastleController.Instance);
        public bool IsAttackingCastle => IsAlive && Team == TeamId.Skeleton && (IsTargetingCastle || _recentCastleHitTimer > 0f);
        public bool IsInCastleDefenseAlert => _castleDefenseOverrideTimer > 0f;

        private void Awake()
        {
            AgentId = _nextAgentId++;
            var sg = GetComponent<SortingGroup>();
            if (sg == null) sg = gameObject.AddComponent<SortingGroup>();
            sg.sortingLayerName = "World";
            sg.sortingOrder = 0;

            _animator = gameObject.AddComponent<UnitSpriteAnimator>();
            BuildWorldHealthBar();
            BuildAlertExclamationIcon();
        }

        public void Spawn(
            UnitArchetypeData archetype,
            Vector2 worldPos,
            Material hitFlashMat,
            float hpMult = 1f,
            float dmgMult = 1f,
            float atkSpdMult = 1f,
            float moveSpdMult = 1f,
            float armorReduction = 0f,
            bool canRebirth = false,
            bool playSummonAnim = false,
            float bonusAttackRange = 0f,
            int bonusMinionsPerCast = 0)
        {
            Archetype = archetype;
            transform.position = worldPos;
            _guardPostOrigin = worldPos;
            _hasPatrolRoute = false;
            _patrolRadius = 0f;
            _patrolTargetPos = worldPos;
            _patrolPauseTimer = 0f;
            _patrolLegTimer = 0f;

            MaxHealth = archetype.maxHealth * hpMult;
            CurrentHealth = MaxHealth;
            AttackDamage = archetype.attackDamage * dmgMult;
            AttacksPerSecond = archetype.attacksPerSecond * atkSpdMult;
            MoveSpeed = archetype.moveSpeed * moveSpdMult;
            DamageReduction = Mathf.Clamp(armorReduction, 0f, 0.65f);
            HasRebirthAvailable = canRebirth;
            _bonusAttackRange = bonusAttackRange;
            _bonusMinionsPerCast = Mathf.Max(0, bonusMinionsPerCast);
            _slowTimer = 0f;
            _slowFactor = 1f;
            _fieldSummonTimer = archetype.canSummonMinions ? Mathf.Min(2.2f, archetype.minionSummonCooldown * 0.4f) : 0f;
            _healTarget = null;

            _attackersOnMe.Clear();
            ReleaseCurrentTarget();

            _scanTimer = UnityEngine.Random.Range(0f, 0.14f);
            _attackCooldownTimer = 0f;
            _alertPopupCooldown = 0f;
            _recentCastleHitTimer = 0f;
            _castleDefenseOverrideTimer = 0f;
            _castleWrapSign = 0;
            _alertIconTimer = 0f;
            if (_alertIconRenderer != null) _alertIconRenderer.gameObject.SetActive(false);
            _attackComboIndex = 0;
            _isBeingKnockedBack = false;

            // Default facing toward center for skeletons, outward for guards
            _facingDir = archetype.team == TeamId.Skeleton
                ? (-worldPos).normalized
                : (worldPos.sqrMagnitude > 0.1f ? worldPos.normalized : Vector2.down);
            if (_facingDir.sqrMagnitude < 0.01f) _facingDir = Vector2.right;

            _animator.SetupVisualHierarchy(hitFlashMat, archetype.visualLocalOffset, archetype.scaleMultiplier);
            _animator.SetFacing(_facingDir.x, archetype.scaleMultiplier);

            if (_hpFillRenderer != null)
            {
                _hpFillRenderer.color = archetype.team == TeamId.Skeleton ? GamePalette.NecroCyan : GamePalette.BloodCrimson;
            }
            UpdateHealthBar();

            if (playSummonAnim && archetype.summonClip != null && archetype.summonClip.frames != null && archetype.summonClip.frames.Length > 0)
            {
                State = UnitState.Summoning;
                // Play brisk 0.42s summon rise so horde spawning feels snappy and responsive
                float summonSpeed = Mathf.Max(1.6f, archetype.summonClip.totalDuration / 0.42f);
                _animator.PlayClip(archetype.summonClip, loop: false, speedMultiplier: summonSpeed, onComplete: () =>
                {
                    if (State == UnitState.Summoning)
                        EnterMarching();
                }, forceRestart: true);
            }
            else
            {
                EnterMarching();
            }
        }

        public void ConfigurePatrol(Vector2 anchorPos, float patrolRadius)
        {
            _guardPostOrigin = anchorPos;
            _patrolRadius = Mathf.Max(0f, patrolRadius);
            _hasPatrolRoute = _patrolRadius > 0.5f;
            _patrolPauseTimer = UnityEngine.Random.Range(0f, 1.1f);
            _patrolLegTimer = 0f;
            if (_hasPatrolRoute)
            {
                PickNextPatrolWaypoint();
            }
        }

        public void ApplyRadialKnockback(Vector2 center, float targetDistance, float duration = 0.55f, float minExtraPush = 6.0f)
        {
            if (!IsAlive) return;
            ReleaseCurrentTarget();
            _attackersOnMe.Clear();

            Vector2 away = Position - center;
            float currentDist = away.magnitude;
            Vector2 dir = currentDist > 0.05f
                ? away / currentDist
                : new Vector2(Mathf.Cos(AgentId * 2.399f), Mathf.Sin(AgentId * 2.399f));

            float jitter = Mathf.Clamp(targetDistance * 0.10f, 1.2f, 3.2f);
            float pushDist = Mathf.Max(targetDistance + UnityEngine.Random.Range(-jitter * 0.65f, jitter), currentDist + minExtraPush);
            Vector2 desiredEnd = center + dir * pushDist;

            // Step outward safely along walkable terrain with fine granularity for long knockback arcs
            Vector2 safeEnd = Position;
            const int steps = 24;
            for (int s = 1; s <= steps; s++)
            {
                Vector2 sample = Vector2.Lerp(Position, desiredEnd, s / (float)steps);
                if (BattleGridManager.Instance != null && BattleGridManager.Instance.IsWalkableWorldPos(sample))
                    safeEnd = sample;
                else
                    break;
            }

            _isBeingKnockedBack = true;
            _knockbackStartPos = Position;
            _knockbackEndPos = safeEnd;
            _knockbackElapsed = 0f;
            _knockbackDuration = Mathf.Max(0.25f, duration);
            State = UnitState.Marching;
            _animator.TriggerHitFlash(0.22f);
            VfxPoolManager.Instance?.PlayImpactSparks(Position, GamePalette.NecroCyan, 4);
        }

        public void TickUnit(float dt)
        {
            if (!gameObject.activeInHierarchy) return;

            if (_isBeingKnockedBack)
            {
                _knockbackElapsed += dt;
                float t = Mathf.Clamp01(_knockbackElapsed / _knockbackDuration);
                transform.position = Vector2.Lerp(_knockbackStartPos, _knockbackEndPos, Ease.OutCubic(t));
                if (t >= 1f)
                {
                    _isBeingKnockedBack = false;
                    EnterMarching();
                }
                _animator.TickAnimator(dt, false);
                return;
            }

            if (_attackCooldownTimer > 0f)
                _attackCooldownTimer -= dt;
            if (_alertPopupCooldown > 0f)
                _alertPopupCooldown -= dt;
            if (_recentCastleHitTimer > 0f)
                _recentCastleHitTimer -= dt;
            if (_castleDefenseOverrideTimer > 0f)
                _castleDefenseOverrideTimer -= dt;
            if (_slowTimer > 0f)
            {
                _slowTimer -= dt;
                if (_slowTimer <= 0f) _slowFactor = 1f;
            }
            if (_fieldSummonTimer > 0f)
                _fieldSummonTimer -= dt;
            TickAlertIcon(dt);

            bool movingThisFrame = false;

            switch (State)
            {
                case UnitState.Summoning:
                    break;

                case UnitState.Marching:
                    movingThisFrame = TickMarching(dt);
                    break;

                case UnitState.ReturningToPost:
                    movingThisFrame = TickReturningToPost(dt);
                    break;

                case UnitState.Engaging:
                    movingThisFrame = TickEngaging(dt);
                    break;

                case UnitState.Attacking:
                    TickAttacking(dt);
                    break;

                case UnitState.Dying:
                    break;
            }

            _animator.TickAnimator(dt, movingThisFrame);
        }

        private bool TickMarching(float dt)
        {
            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.14f;
                if (Archetype != null && Archetype.canSummonMinions && _fieldSummonTimer <= 0f &&
                    GameRunManager.Instance != null && GameRunManager.Instance.CanSpawnNecromancerMinion())
                {
                    StartFieldMinionSummon();
                    return false;
                }
                if (Archetype != null && Archetype.isHealer && _attackCooldownTimer <= 0f)
                {
                    var wounded = FindMostWoundedAllyInRange(EffectiveAttackRange);
                    if (wounded != null)
                    {
                        _healTarget = wounded;
                        State = UnitState.Attacking;
                        StartHealCast();
                        return false;
                    }
                }
                if (TryAcquireTarget(triggerAlert: Team == TeamId.Defender))
                {
                    State = UnitState.Engaging;
                    return true;
                }
            }

            if (Team == TeamId.Skeleton)
            {
                // Skeletons flow inexorably toward the central Castle!
                var castle = CastleController.Instance;
                if (castle != null && castle.IsAlive)
                {
                    float distToCastleEdge = Vector2.Distance(Position, castle.Position) - castle.BodyRadius;
                    float castleAcquireDist = IsRangedUnit
                        ? Mathf.Max(EffectiveAttackRange, Archetype.aggroRange * 0.9f)
                        : Archetype.aggroRange * 0.9f;
                    if (distToCastleEdge <= castleAcquireDist)
                    {
                        if (IsRangedUnit)
                        {
                            ReleaseCurrentTarget();
                            _currentTarget = castle;
                            _claimedTargetSlot = false;
                            State = UnitState.Engaging;
                            return true;
                        }
                        if (castle.TryClaimAttackerSlot(AgentId))
                        {
                            ReleaseCurrentTarget();
                            _currentTarget = castle;
                            _claimedTargetSlot = true;
                            State = UnitState.Engaging;
                            return true;
                        }
                    }
                }

                Vector2 flowDir = BattleGridManager.Instance.Flow.SampleDirection(Position);
                Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
                Vector2 desiredVel = (flowDir + sep * 0.85f);
                if (desiredVel.sqrMagnitude > 1f) desiredVel.Normalize();

                MoveAlong(desiredVel, MoveSpeed, dt);
                _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true, speedMultiplier: 1.05f);
                return desiredVel.sqrMagnitude > 0.02f;
            }
            else
            {
                if (_hasPatrolRoute)
                {
                    return TickDefenderPatrol(dt);
                }

                // Stationary defender guard holds post (with subtle separation if bumped)
                float distFromPost = Vector2.Distance(Position, _guardPostOrigin);
                if (distFromPost > 0.45f)
                {
                    State = UnitState.ReturningToPost;
                    return true;
                }

                Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
                if (sep.sqrMagnitude > 0.04f)
                {
                    MoveAlong(sep, MoveSpeed * 0.55f, dt);
                    _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true);
                    return true;
                }

                _animator.PlayClip(Archetype.idleClip, loop: true);
                return false;
            }
        }

        private bool TickDefenderPatrol(float dt)
        {
            // If pulled far outside patrol sector, walk back toward anchor first (unless responding to Castle alarm)
            if (_castleDefenseOverrideTimer <= 0f && Vector2.Distance(Position, _guardPostOrigin) > _patrolRadius + 2.5f)
            {
                State = UnitState.ReturningToPost;
                return true;
            }

            if (_patrolPauseTimer > 0f)
            {
                _patrolPauseTimer -= dt;
                if (_patrolPauseTimer <= 0f)
                {
                    PickNextPatrolWaypoint();
                }

                Vector2 idleSep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
                if (idleSep.sqrMagnitude > 0.06f)
                {
                    MoveAlong(idleSep, MoveSpeed * 0.45f, dt);
                    _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true, speedMultiplier: 0.8f);
                    return true;
                }

                _animator.PlayClip(Archetype.idleClip, loop: true);
                return false;
            }

            _patrolLegTimer += dt;
            Vector2 toWaypoint = _patrolTargetPos - Position;
            if (toWaypoint.magnitude <= 0.45f || _patrolLegTimer > 7.5f)
            {
                _patrolPauseTimer = UnityEngine.Random.Range(0.7f, 1.9f);
                _patrolLegTimer = 0f;
                _animator.PlayClip(Archetype.idleClip, loop: true);
                return false;
            }

            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
            Vector2 navDir = ApplyCastleAvoidance(toWaypoint.normalized, _patrolTargetPos);
            Vector2 dir = (navDir + sep * 0.65f);
            if (dir.sqrMagnitude > 0.001f) dir.Normalize();

            MoveAlong(dir, MoveSpeed * 0.68f, dt);
            _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true, speedMultiplier: 0.82f);
            return true;
        }

        private void PickNextPatrolWaypoint()
        {
            var grid = BattleGridManager.Instance;
            _patrolLegTimer = 0f;
            if (grid == null)
            {
                _patrolTargetPos = _guardPostOrigin;
                return;
            }

            float minLegDist = _patrolRadius * 0.35f;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                float dist = UnityEngine.Random.Range(_patrolRadius * 0.30f, _patrolRadius);
                Vector2 candidate = _guardPostOrigin + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;

                if (Vector2.Distance(candidate, Position) < minLegDist && attempt < 6)
                    continue;

                if (grid.IsWalkableWorldPos(candidate) && !grid.IsValidSummonPosition(candidate))
                {
                    _patrolTargetPos = candidate;
                    return;
                }
            }

            _patrolTargetPos = _guardPostOrigin;
        }

        private bool TickReturningToPost(float dt)
        {
            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.16f;
                if (Vector2.Distance(Position, _guardPostOrigin) < EffectiveLeashRange * 0.78f && TryAcquireTarget(triggerAlert: Team == TeamId.Defender))
                {
                    State = UnitState.Engaging;
                    return true;
                }
            }

            Vector2 toPost = _guardPostOrigin - Position;
            float returnThreshold = _hasPatrolRoute ? Mathf.Max(1.0f, _patrolRadius * 0.55f) : 0.28f;
            if (toPost.magnitude <= returnThreshold)
            {
                if (_hasPatrolRoute) PickNextPatrolWaypoint();
                EnterMarching();
                return false;
            }

            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
            Vector2 navDir = ApplyCastleAvoidance(toPost.normalized, _guardPostOrigin);
            Vector2 dir = (navDir + sep * 0.65f).normalized;
            MoveAlong(dir, MoveSpeed * 1.05f, dt);
            _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true);
            return true;
        }

        private bool TickEngaging(float dt)
        {
            if (_currentTarget == null || !_currentTarget.IsAlive)
            {
                ReleaseCurrentTarget();
                EnterMarching();
                return false;
            }

            // Guard leash check: don't chase skeletons all the way out of defense sector (bypassed during Castle Defense Alert)
            if (Team == TeamId.Defender && _castleDefenseOverrideTimer <= 0f && Vector2.Distance(Position, _guardPostOrigin) > EffectiveLeashRange)
            {
                ReleaseCurrentTarget();
                State = UnitState.ReturningToPost;
                return true;
            }

            // Dynamic re-target:
            // - Skeletons switch from structure to nearby guard
            // - Guards prioritize base-attacking skeletons first, then opportunistically pick open-slot skeletons
            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.22f;
                if (Team == TeamId.Skeleton && _currentTarget.IsStructure)
                {
                    float scanDist = IsRangedUnit ? EffectiveAttackRange : Archetype.attackRange + 0.8f;
                    var closerGuard = BattleGridManager.Instance.SpatialGrid.FindNearestAvailableEnemy(Position, scanDist, TeamId.Defender, requireSlot: !IsRangedUnit);
                    if (closerGuard != null && !closerGuard.IsStructure)
                    {
                        if (IsRangedUnit)
                        {
                            ReleaseCurrentTarget();
                            _currentTarget = closerGuard;
                            _claimedTargetSlot = false;
                        }
                        else if (closerGuard.TryClaimAttackerSlot(AgentId))
                        {
                            ReleaseCurrentTarget();
                            _currentTarget = closerGuard;
                            _claimedTargetSlot = true;
                        }
                    }
                }
                else if (Team == TeamId.Defender)
                {
                    bool currentIsCastleAttacker = _currentTarget is UnitAgent currUa && currUa.IsAttackingCastle;
                    if (!currentIsCastleAttacker)
                    {
                        float searchRange = _castleDefenseOverrideTimer > 0f ? 0f : EffectiveAggroRange;
                        var priorityAttacker = GameRunManager.Instance?.FindNearestCastleAttacker(Position, searchRange, preferOpenSlot: !IsRangedUnit);
                        if (priorityAttacker != null)
                        {
                            ReleaseCurrentTarget();
                            _currentTarget = priorityAttacker;
                            _claimedTargetSlot = !IsRangedUnit && priorityAttacker.TryClaimAttackerSlot(AgentId);
                        }
                    }

                    if (!IsRangedUnit && !_claimedTargetSlot)
                    {
                        if (_currentTarget.TryClaimAttackerSlot(AgentId))
                        {
                            _claimedTargetSlot = true;
                        }
                        else
                        {
                            bool stillNotCastleAttacker = !(_currentTarget is UnitAgent ua && ua.IsAttackingCastle);
                            if (stillNotCastleAttacker)
                            {
                                var openSkeleton = BattleGridManager.Instance.SpatialGrid.FindNearestAvailableEnemy(Position, EffectiveAggroRange, TeamId.Skeleton, requireSlot: true);
                                if (openSkeleton != null && openSkeleton.TryClaimAttackerSlot(AgentId))
                                {
                                    ReleaseCurrentTarget();
                                    _currentTarget = openSkeleton;
                                    _claimedTargetSlot = true;
                                }
                            }
                        }
                    }
                }
            }

            Vector2 toTarget = _currentTarget.Position - Position;
            float edgeDist = toTarget.magnitude - _currentTarget.BodyRadius;

            if (edgeDist <= EffectiveAttackRange)
            {
                EnterAttacking();
                return false;
            }

            Vector2 seekDir = toTarget.sqrMagnitude > 0.001f ? toTarget.normalized : _facingDir;
            bool targetingCastle = CastleController.Instance != null && ReferenceEquals(_currentTarget, CastleController.Instance);
            if (!targetingCastle)
            {
                seekDir = ApplyCastleAvoidance(seekDir, _currentTarget.Position);
            }
            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
            Vector2 steer = (seekDir + sep * 0.70f).normalized;

            MoveAlong(steer, MoveSpeed * 1.08f, dt);
            _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true, speedMultiplier: 1.12f);
            return true;
        }

        private void TickAttacking(float dt)
        {
            if (_currentTarget == null || !_currentTarget.IsAlive)
            {
                if (_animator.IsClipFinished)
                {
                    ReleaseCurrentTarget();
                    EnterMarching();
                }
                return;
            }

            Vector2 toTarget = _currentTarget.Position - Position;
            float edgeDist = toTarget.magnitude - _currentTarget.BodyRadius;

            if (Mathf.Abs(toTarget.x) > 0.05f)
            {
                _facingDir = toTarget.normalized;
                _animator.SetFacing(_facingDir.x, Archetype.scaleMultiplier);
            }

            // Gently slide laterally if overlapping heavily while attacking
            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius * 0.85f, Team);
            if (sep.sqrMagnitude > 0.25f)
            {
                Vector2 nextPos = BattleGridManager.Instance.PushOutOfWalls(Position + sep * (dt * 1.1f), Position);
                transform.position = nextPos;
            }

            if (_animator.IsClipFinished)
            {
                if (Team == TeamId.Defender && _castleDefenseOverrideTimer > 0f && !(_currentTarget is UnitAgent currUa && currUa.IsAttackingCastle))
                {
                    var priorityAttacker = GameRunManager.Instance?.FindNearestCastleAttacker(Position, 0f, preferOpenSlot: !IsRangedUnit);
                    if (priorityAttacker != null)
                    {
                        ReleaseCurrentTarget();
                        _currentTarget = priorityAttacker;
                        _claimedTargetSlot = !IsRangedUnit && priorityAttacker.TryClaimAttackerSlot(AgentId);
                        State = UnitState.Engaging;
                        return;
                    }
                }

                if (edgeDist > EffectiveAttackRange + (IsRangedUnit ? 0.85f : 0.30f))
                {
                    State = UnitState.Engaging;
                    return;
                }

                if (_attackCooldownTimer <= 0f)
                {
                    StartAttackSwing();
                }
                else
                {
                    _animator.PlayClip(Archetype.idleClip, loop: true);
                }
            }
        }

        private void EnterMarching()
        {
            State = UnitState.Marching;
            _animator.PlayClip(Team == TeamId.Skeleton ? (Archetype.walkClip ?? Archetype.idleClip) : Archetype.idleClip, loop: true);
        }

        private void EnterAttacking()
        {
            State = UnitState.Attacking;
            if (_attackCooldownTimer <= 0f)
                StartAttackSwing();
            else
                _animator.PlayClip(Archetype.idleClip, loop: true);
        }

        private void StartAttackSwing()
        {
            if (Archetype != null && Archetype.canSummonMinions && _fieldSummonTimer <= 0f &&
                GameRunManager.Instance != null && GameRunManager.Instance.CanSpawnNecromancerMinion())
            {
                StartFieldMinionSummon();
                return;
            }

            if (Archetype != null && Archetype.isHealer)
            {
                var wounded = FindMostWoundedAllyInRange(EffectiveAttackRange);
                if (wounded != null)
                {
                    _healTarget = wounded;
                    StartHealCast();
                    return;
                }
            }

            if (Archetype.attackClips == null || Archetype.attackClips.Length == 0)
            {
                PerformMeleeImpact();
                _attackCooldownTimer = 1f / Mathf.Max(0.2f, AttacksPerSecond);
                return;
            }

            _lastCastComboIndex = _attackComboIndex % Archetype.attackClips.Length;
            var clip = Archetype.attackClips[_lastCastComboIndex];
            _attackComboIndex++;

            float desiredCycle = 1f / Mathf.Max(0.2f, AttacksPerSecond);
            float baseClipDur = Mathf.Max(0.25f, clip.totalDuration);

            // Scale animation speed with AttackSpeed stat so faster attack speed genuinely swings faster!
            float animSpeed = Mathf.Clamp(baseClipDur / (desiredCycle * 0.85f), 0.85f, 2.8f);
            float actualAnimTime = baseClipDur / animSpeed;
            _attackCooldownTimer = Mathf.Max(0.03f, desiredCycle - actualAnimTime);

            _animator.PlayClip(
                clip,
                loop: false,
                speedMultiplier: animSpeed,
                onImpact: IsRangedUnit ? PerformRangedShot : PerformMeleeImpact,
                forceRestart: true);
        }

        private UnitAgent FindMostWoundedAllyInRange(float range)
        {
            var grid = BattleGridManager.Instance?.SpatialGrid;
            if (grid == null) return null;

            int count = grid.QueryAlliesInRadius(AgentId, Position, range, Team, SharedAllyBuffer, SharedAllyBuffer.Length);
            UnitAgent best = null;
            float lowestRatio = 0.92f;
            for (int i = 0; i < count; i++)
            {
                var ally = SharedAllyBuffer[i];
                if (ally == null || !ally.IsAlive) continue;
                float ratio = ally.CurrentHealth / Mathf.Max(1f, ally.MaxHealth);
                if (ratio < lowestRatio)
                {
                    lowestRatio = ratio;
                    best = ally;
                }
            }
            return best;
        }

        private void StartHealCast()
        {
            if (_healTarget != null && _healTarget.IsAlive)
            {
                Vector2 toAlly = _healTarget.Position - Position;
                if (Mathf.Abs(toAlly.x) > 0.05f)
                {
                    _facingDir = toAlly.normalized;
                    _animator.SetFacing(_facingDir.x, Archetype.scaleMultiplier);
                }
            }

            var clip = Archetype.healClip;
            float desiredCycle = 1f / Mathf.Max(0.2f, AttacksPerSecond);
            if (clip == null || clip.frames == null || clip.frames.Length == 0)
            {
                PerformHealCast();
                _attackCooldownTimer = desiredCycle;
                return;
            }

            float baseClipDur = Mathf.Max(0.25f, clip.totalDuration);
            float animSpeed = Mathf.Clamp(baseClipDur / (desiredCycle * 0.85f), 0.85f, 2.2f);
            _attackCooldownTimer = Mathf.Max(0.05f, desiredCycle - (baseClipDur / animSpeed));

            _animator.PlayClip(clip, loop: false, speedMultiplier: animSpeed, onImpact: PerformHealCast, forceRestart: true);
        }

        private void PerformHealCast()
        {
            if (!IsAlive || Archetype == null) return;

            UnitAgent target = _healTarget;
            if (target == null || !target.IsAlive || target.CurrentHealth >= target.MaxHealth)
                target = FindMostWoundedAllyInRange(EffectiveAttackRange + 1.5f);
            _healTarget = null;
            if (target == null || !target.IsAlive) return;

            Vector2 center = target.Position;
            target.Heal(Archetype.healAmount);

            if (Archetype.healRadius > 0.25f)
            {
                var grid = BattleGridManager.Instance?.SpatialGrid;
                if (grid != null)
                {
                    int allies = grid.QueryAlliesInRadius(target.AgentId, center, Archetype.healRadius, Team, SharedAllyBuffer, SharedAllyBuffer.Length);
                    for (int i = 0; i < allies; i++)
                    {
                        if (SharedAllyBuffer[i] != null && SharedAllyBuffer[i].IsAlive && SharedAllyBuffer[i].CurrentHealth < SharedAllyBuffer[i].MaxHealth)
                            SharedAllyBuffer[i].Heal(Archetype.healAmount * 0.7f);
                    }
                }
            }

            if (Archetype.healEffectFrames != null && Archetype.healEffectFrames.Length > 0)
                GameRunManager.Instance?.SpawnSpellEffect(Archetype.healEffectFrames, center + Vector2.up * 0.2f, fps: 10f, scale: Archetype.spellEffectScale, tint: Color.white);
            ProceduralSfx.Instance?.PlayHealChime();
        }

        private void StartFieldMinionSummon()
        {
            _fieldSummonTimer = Archetype.minionSummonCooldown;
            State = UnitState.Attacking;
            var clip = Archetype.fieldSummonClip;
            if (clip == null || clip.frames == null || clip.frames.Length == 0)
            {
                PerformFieldMinionSummon();
                _attackCooldownTimer = 0.45f;
                return;
            }

            _attackCooldownTimer = 0.45f;
            _animator.PlayClip(clip, loop: false, speedMultiplier: 1.15f, onImpact: PerformFieldMinionSummon, forceRestart: true);
        }

        private void PerformFieldMinionSummon()
        {
            if (!IsAlive || Archetype == null) return;
            Vector2 ritualPos = Position + _facingDir.normalized * 1.1f;
            if (BattleGridManager.Instance != null && !BattleGridManager.Instance.IsWalkableWorldPos(ritualPos))
                ritualPos = Position;

            if (Archetype.fieldSummonEffectFrames != null && Archetype.fieldSummonEffectFrames.Length > 0)
                GameRunManager.Instance?.SpawnSpellEffect(Archetype.fieldSummonEffectFrames, ritualPos, fps: 10f, scale: Archetype.spellEffectScale, tint: Color.white);

            int count = Mathf.Max(1, Archetype.minionsPerCast + _bonusMinionsPerCast);
            GameRunManager.Instance?.SpawnNecromancerMinions(ritualPos, count);
            ProceduralSfx.Instance?.PlaySpellCast();
        }

        public void Heal(float amount)
        {
            if (!IsAlive || amount <= 0f || CurrentHealth >= MaxHealth) return;
            float before = CurrentHealth;
            CurrentHealth = Mathf.Min(MaxHealth, CurrentHealth + amount);
            float gained = CurrentHealth - before;
            if (gained > 0.5f)
            {
                UpdateHealthBar();
                VfxPoolManager.Instance?.SpawnFloatingText(Position + Vector2.up * 0.7f, $"+{Mathf.RoundToInt(gained)}", new Color(0.42f, 0.96f, 0.48f, 1f), 0.78f);
            }
        }

        public void ApplySlow(float factor, float duration)
        {
            if (!IsAlive || duration <= 0f) return;
            _slowFactor = Mathf.Min(_slowFactor, Mathf.Clamp(factor, 0.35f, 1f));
            _slowTimer = Mathf.Max(_slowTimer, duration);
        }

        private void PerformRangedShot()
        {
            if (!IsAlive || Archetype == null) return;

            ICombatTarget target = _currentTarget;
            if (target == null || !target.IsAlive)
            {
                TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
                target = BattleGridManager.Instance?.SpatialGrid?.FindNearestAvailableEnemy(Position, EffectiveAttackRange + 1.5f, enemyTeam, requireSlot: false);
                if (target == null && Team == TeamId.Skeleton && CastleController.Instance != null && CastleController.Instance.IsAlive)
                {
                    float distToCastle = Vector2.Distance(Position, CastleController.Instance.Position) - CastleController.Instance.BodyRadius;
                    if (distToCastle <= EffectiveAttackRange + 1.5f)
                        target = CastleController.Instance;
                }
            }

            if (target == null || !target.IsAlive) return;

            if (Team == TeamId.Skeleton && ReferenceEquals(target, CastleController.Instance))
                _recentCastleHitTimer = 3.5f;

            Vector2 toTarget = target.Position - Position;
            if (Mathf.Abs(toTarget.x) > 0.05f)
            {
                _facingDir = toTarget.normalized;
                _animator.SetFacing(_facingDir.x, Archetype.scaleMultiplier);
            }

            bool hasAnimatedProjectile = Archetype.projectileFlightFrames != null && Archetype.projectileFlightFrames.Length > 0;
            bool castGroundSpell = Archetype.usesGroundTargetedSpell ||
                (hasAnimatedProjectile && _lastCastComboIndex == 0 && Archetype.primaryImpactEffectFrames != null && Archetype.primaryImpactEffectFrames.Length > 0);

            if (castGroundSpell)
            {
                Vector2 strikePos = target.Position;
                if (Archetype.primaryImpactEffectFrames != null && Archetype.primaryImpactEffectFrames.Length > 0)
                    GameRunManager.Instance?.SpawnSpellEffect(Archetype.primaryImpactEffectFrames, strikePos + Vector2.up * 0.25f, fps: 12f, scale: Archetype.spellEffectScale, tint: Color.white);

                if (Archetype.spellAoeRadius > 0.1f)
                {
                    TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
                    var grid = BattleGridManager.Instance?.SpatialGrid;
                    int hitCount = grid != null
                        ? grid.QueryMeleeArc(strikePos, Vector2.right, Archetype.spellAoeRadius, -2f, enemyTeam, SharedHitBuffer, SharedHitBuffer.Length)
                        : 0;
                    bool hitCastle = false;
                    for (int i = 0; i < hitCount; i++)
                    {
                        var v = SharedHitBuffer[i];
                        if (v == null || !v.IsAlive) continue;
                        v.TakeDamage(AttackDamage, strikePos);
                        GameRunManager.Instance?.RecordDamageDealt(Team, AttackDamage);
                        if (Archetype.spellSlowDuration > 0f && v is UnitAgent ua)
                            ua.ApplySlow(Archetype.spellSlowFactor, Archetype.spellSlowDuration);
                        if (ReferenceEquals(v, CastleController.Instance)) hitCastle = true;
                    }
                    if (!hitCastle && Team == TeamId.Skeleton && CastleController.Instance != null && CastleController.Instance.IsAlive)
                    {
                        float dCastle = Vector2.Distance(strikePos, CastleController.Instance.Position) - CastleController.Instance.BodyRadius;
                        if (dCastle <= Archetype.spellAoeRadius)
                        {
                            CastleController.Instance.TakeDamage(AttackDamage, strikePos);
                            GameRunManager.Instance?.RecordDamageDealt(Team, AttackDamage);
                        }
                    }
                }
                else
                {
                    target.TakeDamage(AttackDamage, Position);
                    GameRunManager.Instance?.RecordDamageDealt(Team, AttackDamage);
                    if (Archetype.spellSlowDuration > 0f && target is UnitAgent ua)
                        ua.ApplySlow(Archetype.spellSlowFactor, Archetype.spellSlowDuration);
                }

                ProceduralSfx.Instance?.PlaySpellCast();
                return;
            }

            Vector2 muzzlePos = Position + new Vector2(_facingDir.x * 0.35f, 0.48f);
            Vector2 aimPos = target.Position + Vector2.up * (target.IsStructure ? 0.55f : 0.35f);

            if (hasAnimatedProjectile)
            {
                GameRunManager.Instance?.SpawnProjectile(
                    Archetype.projectileSprite,
                    Team,
                    muzzlePos,
                    aimPos,
                    target,
                    AttackDamage,
                    Archetype.projectileSpeed,
                    Archetype.projectileArcHeight,
                    flightFrames: Archetype.projectileFlightFrames,
                    aoeRadius: Archetype.spellAoeRadius,
                    slowFactor: 1f,
                    slowDuration: 0f,
                    impactEffectFrames: Archetype.secondaryImpactEffectFrames,
                    impactEffectScale: Archetype.spellEffectScale);
                ProceduralSfx.Instance?.PlaySpellCast();
            }
            else
            {
                GameRunManager.Instance?.SpawnProjectile(
                    Archetype.projectileSprite,
                    Team,
                    muzzlePos,
                    aimPos,
                    target,
                    AttackDamage,
                    Archetype.projectileSpeed,
                    Archetype.projectileArcHeight);
                ProceduralSfx.Instance?.PlayBowShoot();
            }
        }

        /// <summary>
        /// Triggered on the exact impact frame of the pixel-art attack animation!
        /// Checks actual spatial reach & swing arc so hits connect authentically with the weapon swing.
        /// </summary>
        private void PerformMeleeImpact()
        {
            if (!IsAlive) return;

            TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
            float reach = Archetype.attackRange + 0.42f;
            int maxHits = Mathf.Max(1, Archetype.maxCleaveTargets);

            int hitCount = BattleGridManager.Instance.SpatialGrid.QueryMeleeArc(
                Position,
                _facingDir,
                reach,
                arcCosThreshold: -0.15f,
                enemyTeam,
                SharedHitBuffer,
                maxHits);

            // Also ensure locked structure (Castle / Barricade) gets hit if right in front of us
            if (hitCount == 0 && _currentTarget != null && _currentTarget.IsAlive)
            {
                float d = Vector2.Distance(Position, _currentTarget.Position) - _currentTarget.BodyRadius;
                if (d <= reach + 0.15f)
                {
                    SharedHitBuffer[0] = _currentTarget;
                    hitCount = 1;
                }
            }

            for (int i = 0; i < hitCount; i++)
            {
                var victim = SharedHitBuffer[i];
                if (victim != null && victim.IsAlive)
                {
                    float dmg = i == 0 ? AttackDamage : AttackDamage * 0.75f;
                    victim.TakeDamage(dmg, Position);
                    GameRunManager.Instance?.RecordDamageDealt(Team, dmg);
                    if (Team == TeamId.Skeleton && ReferenceEquals(victim, CastleController.Instance))
                        _recentCastleHitTimer = 3.5f;
                }
            }
        }

        private float EffectiveAggroRange => Team == TeamId.Defender
            ? Mathf.Max(Archetype != null ? Archetype.aggroRange : 9.5f, IsRangedUnit ? 11.0f : 9.5f)
            : (IsRangedUnit ? Mathf.Max(Archetype != null ? Archetype.aggroRange : 8.5f, EffectiveAttackRange + 1.0f) : (Archetype != null ? Archetype.aggroRange : 3.2f));

        private float EffectiveLeashRange => Team == TeamId.Defender
            ? Mathf.Max(Mathf.Max(Archetype != null ? Archetype.leashRange : 18f, 18f), _patrolRadius + 10f)
            : (Archetype != null ? Archetype.leashRange : 4.5f);

        private float EffectiveAlertCallRadius => Archetype != null && Archetype.alertCallRadius > 0.5f
            ? Archetype.alertCallRadius
            : 11.5f;

        private bool TryAcquireTarget(bool triggerAlert = false)
        {
            TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
            float range = EffectiveAggroRange;
            var grid = BattleGridManager.Instance.SpatialGrid;

            ICombatTarget candidate = null;
            bool claimed = false;

            if (Team == TeamId.Defender)
            {
                float castleSearchRange = _castleDefenseOverrideTimer > 0f ? 0f : range;
                var castleAttacker = GameRunManager.Instance?.FindNearestCastleAttacker(Position, castleSearchRange, preferOpenSlot: !IsRangedUnit);
                if (castleAttacker != null)
                {
                    candidate = castleAttacker;
                    if (!IsRangedUnit)
                        claimed = candidate.TryClaimAttackerSlot(AgentId);
                }
            }

            if (candidate == null)
            {
                if (IsRangedUnit)
                {
                    // Ranged archers focus-fire freely without consuming melee attacker slots
                    candidate = grid.FindNearestAvailableEnemy(Position, range, enemyTeam, requireSlot: false);
                }
                else
                {
                    candidate = grid.FindNearestAvailableEnemy(Position, range, enemyTeam, requireSlot: true);
                    if (candidate != null)
                    {
                        claimed = candidate.TryClaimAttackerSlot(AgentId);
                    }
                    else if (Team == TeamId.Defender)
                    {
                        // Defenders must still spot and rush toward skeletons even if 3 allies already engaged them!
                        candidate = grid.FindNearestAvailableEnemy(Position, range, enemyTeam, requireSlot: false);
                    }
                }
            }

            if (candidate != null)
            {
                ReleaseCurrentTarget();
                _currentTarget = candidate;
                _claimedTargetSlot = claimed;

                if (triggerAlert && Team == TeamId.Defender)
                {
                    TriggerSpotAlert(candidate, propagateToAllies: true);
                }
                return true;
            }
            return false;
        }

        private void TriggerSpotAlert(ICombatTarget threat, bool propagateToAllies)
        {
            if (_alertPopupCooldown <= 0f)
            {
                _alertPopupCooldown = 3.5f;
                ShowAlertExclamation();
            }

            if (!propagateToAllies || threat == null || !threat.IsAlive) return;

            var spatial = BattleGridManager.Instance?.SpatialGrid;
            if (spatial == null) return;

            int allyCount = spatial.QueryAlliesInRadius(
                AgentId,
                Position,
                EffectiveAlertCallRadius,
                TeamId.Defender,
                SharedAllyBuffer,
                SharedAllyBuffer.Length);

            for (int i = 0; i < allyCount; i++)
            {
                var ally = SharedAllyBuffer[i];
                if (ally != null && ally.IsAlive)
                {
                    ally.ReceiveAllyAlert(threat);
                }
            }
        }

        public void ReceiveAllyAlert(ICombatTarget threat)
        {
            if (!IsAlive || Team != TeamId.Defender || threat == null || !threat.IsAlive) return;
            if (State == UnitState.Engaging || State == UnitState.Attacking || State == UnitState.Dying) return;
            if (Vector2.Distance(Position, _guardPostOrigin) > EffectiveLeashRange * 0.92f) return;

            // Prefer closest enemy within our own vision if one is nearer, otherwise rally to the called threat
            var localTarget = BattleGridManager.Instance?.SpatialGrid?.FindNearestAvailableEnemy(Position, EffectiveAggroRange, TeamId.Skeleton, requireSlot: true);
            ICombatTarget chosen = localTarget ?? threat;

            ReleaseCurrentTarget();
            _currentTarget = chosen;
            _claimedTargetSlot = chosen.TryClaimAttackerSlot(AgentId);
            State = UnitState.Engaging;

            TriggerSpotAlert(chosen, propagateToAllies: false);
        }

        public void ReceiveCastleDefenseAlert(ICombatTarget priorityThreat)
        {
            if (!IsAlive || Team != TeamId.Defender || State == UnitState.Dying) return;

            _castleDefenseOverrideTimer = 7.0f;
            if (_alertPopupCooldown <= 0f)
            {
                _alertPopupCooldown = 3.5f;
                ShowAlertExclamation();
            }

            if (priorityThreat == null || !priorityThreat.IsAlive) return;
            if (_currentTarget is UnitAgent ua && ua.IsAttackingCastle) return;
            if (State == UnitState.Attacking && !_animator.IsClipFinished) return;

            ReleaseCurrentTarget();
            _currentTarget = priorityThreat;
            _claimedTargetSlot = !IsRangedUnit && priorityThreat.TryClaimAttackerSlot(AgentId);
            State = UnitState.Engaging;
        }

        private void ReleaseCurrentTarget()
        {
            _castleWrapSign = 0;
            if (_currentTarget != null)
            {
                if (_claimedTargetSlot)
                    _currentTarget.ReleaseAttackerSlot(AgentId);
                _currentTarget = null;
                _claimedTargetSlot = false;
            }
        }

        private Vector2 ApplyCastleAvoidance(Vector2 desiredDir, Vector2 destPos)
        {
            var grid = BattleGridManager.Instance;
            if (grid == null || !grid.HasCastleObstacle)
            {
                _castleWrapSign = 0;
                return desiredDir;
            }

            Rect castleRect = grid.CastleObstacleBounds;
            const float rectPad = 0.25f;
            Rect paddedRect = new Rect(
                castleRect.xMin - rectPad,
                castleRect.yMin - rectPad,
                castleRect.width + rectPad * 2f,
                castleRect.height + rectPad * 2f);

            if (!SegmentIntersectsRect(Position, destPos, paddedRect))
            {
                _castleWrapSign = 0;
                return desiredDir;
            }

            Vector2 center = grid.CastleObstacleCenter;
            Vector2 toCastle = center - Position;
            float distToCastle = toCastle.magnitude;
            if (distToCastle < 0.001f)
                return desiredDir;

            Vector2 toCastleDir = toCastle / distToCastle;
            Vector2 tangentCCW = new Vector2(-toCastleDir.y, toCastleDir.x);

            if (_castleWrapSign == 0)
            {
                Vector2 destOffset = destPos - center;
                float sideDot = Vector2.Dot(tangentCCW, destOffset);
                if (Mathf.Abs(sideDot) > 0.30f)
                    _castleWrapSign = sideDot > 0f ? 1 : -1;
                else
                    _castleWrapSign = (AgentId % 2 == 0) ? 1 : -1;
            }

            Vector2 tangentDir = _castleWrapSign > 0 ? tangentCCW : -tangentCCW;
            float avoidRadius = grid.CastleAvoidanceRadius;
            if (distToCastle < avoidRadius)
            {
                // Gentle outward radial push so units glide cleanly outside the Castle corners
                Vector2 radialOut = -toCastleDir;
                float pushWeight = Mathf.Clamp01((avoidRadius - distToCastle) / 1.2f) * 0.65f;
                return (tangentDir + radialOut * pushWeight).normalized;
            }

            return tangentDir;
        }

        private static bool SegmentIntersectsRect(Vector2 a, Vector2 b, Rect r)
        {
            Vector2 d = b - a;
            float tMin = 0.02f;
            float tMax = 0.96f;

            if (Mathf.Abs(d.x) < 0.0001f)
            {
                if (a.x < r.xMin || a.x > r.xMax) return false;
            }
            else
            {
                float invD = 1f / d.x;
                float t1 = (r.xMin - a.x) * invD;
                float t2 = (r.xMax - a.x) * invD;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                tMin = Mathf.Max(tMin, t1);
                tMax = Mathf.Min(tMax, t2);
                if (tMin > tMax) return false;
            }

            if (Mathf.Abs(d.y) < 0.0001f)
            {
                if (a.y < r.yMin || a.y > r.yMax) return false;
            }
            else
            {
                float invD = 1f / d.y;
                float t1 = (r.yMin - a.y) * invD;
                float t2 = (r.yMax - a.y) * invD;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                tMin = Mathf.Max(tMin, t1);
                tMax = Mathf.Min(tMax, t2);
                if (tMin > tMax) return false;
            }

            return tMin <= tMax;
        }

        private void MoveAlong(Vector2 dir, float speed, float dt)
        {
            if (dir.sqrMagnitude < 0.0004f) return;
            Vector2 prev = Position;
            Vector2 desired = prev + dir * (speed * _slowFactor * dt);
            Vector2 resolved = BattleGridManager.Instance.PushOutOfWalls(desired, prev);
            transform.position = resolved;

            if (Mathf.Abs(dir.x) > 0.08f)
            {
                _facingDir = dir.normalized;
                _animator.SetFacing(_facingDir.x, Archetype.scaleMultiplier);
            }
        }

        public bool TryClaimAttackerSlot(int attackerId)
        {
            if (!IsAlive) return false;
            if (_attackersOnMe.Contains(attackerId)) return true;
            int cap = Archetype != null ? Archetype.maxAttackers : 3;
            if (_attackersOnMe.Count >= cap) return false;
            _attackersOnMe.Add(attackerId);
            return true;
        }

        public void ReleaseAttackerSlot(int attackerId)
        {
            _attackersOnMe.Remove(attackerId);
        }

        public void TakeDamage(float amount, Vector2 hitFromWorldPos)
        {
            if (!IsAlive) return;

            float finalDmg = Mathf.Max(1f, amount * (1f - DamageReduction));
            CurrentHealth = Mathf.Max(0f, CurrentHealth - finalDmg);
            _animator.TriggerHitFlash(0.085f);
            UpdateHealthBar();

            Color sparkCol = Team == TeamId.Skeleton ? GamePalette.BoneIvory : GamePalette.BloodCrimson;
            VfxPoolManager.Instance?.PlayImpactSparks(Position, sparkCol, 5);
            ProceduralSfx.Instance?.PlayHit(false);

            // Subtle knockbackaway from strike
            Vector2 away = Position - hitFromWorldPos;
            if (away.sqrMagnitude > 0.001f)
            {
                Vector2 pushed = BattleGridManager.Instance.PushOutOfWalls(Position + away.normalized * 0.07f, Position);
                transform.position = pushed;
            }

            if (CurrentHealth <= 0f)
            {
                // Keystone check: Undying Bones rebirth chance!
                if (Team == TeamId.Skeleton && HasRebirthAvailable)
                {
                    HasRebirthAvailable = false;
                    CurrentHealth = MaxHealth * 0.45f;
                    UpdateHealthBar();
                    VfxPoolManager.Instance?.PlaySummonBurst(Position, isElite: true);
                    VfxPoolManager.Instance?.SpawnFloatingText(Position, "Reborn!", GamePalette.NecroCyan, 0.9f);
                    return;
                }

                EnterDying();
            }
            else if (Team == TeamId.Defender && (State == UnitState.Marching || State == UnitState.ReturningToPost))
            {
                if (TryAcquireTarget(triggerAlert: true))
                {
                    State = UnitState.Engaging;
                }
            }
        }

        private void EnterDying()
        {
            State = UnitState.Dying;
            ReleaseCurrentTarget();
            _attackersOnMe.Clear();
            _recentCastleHitTimer = 0f;
            _castleDefenseOverrideTimer = 0f;
            if (_hpBarRoot != null) _hpBarRoot.gameObject.SetActive(false);
            if (_alertIconRenderer != null) _alertIconRenderer.gameObject.SetActive(false);
            _alertIconTimer = 0f;

            Color burstCol = Team == TeamId.Skeleton ? GamePalette.BoneIvory : GamePalette.BloodCrimson;
            VfxPoolManager.Instance?.PlayImpactSparks(Position, burstCol, 10);

            if (Team == TeamId.Defender && Archetype != null)
            {
                int bones = UnityEngine.Random.Range(Archetype.boneDropMin, Archetype.boneDropMax + 1);
                if (UpgradeTreeManager.Instance != null)
                    bones = Mathf.RoundToInt(bones * UpgradeTreeManager.Instance.BoneDropMultiplier);
                GameRunManager.Instance?.SpawnCurrencyDrops(Position, Mathf.Max(1, bones), Archetype.bonusSoulOrbs);
            }

            var dClip = Archetype != null ? Archetype.deathClip : null;
            if (dClip != null && dClip.frames != null && dClip.frames.Length > 0)
            {
                _animator.PlayClip(dClip, loop: false, speedMultiplier: 1.15f, onComplete: FinishDeathAndRelease, forceRestart: true);
            }
            else
            {
                FinishDeathAndRelease();
            }
        }

        private void FinishDeathAndRelease()
        {
            Died?.Invoke(this);
        }

        private void BuildWorldHealthBar()
        {
            var root = new GameObject("UnitHP");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(0f, 1.35f, 0f);
            _hpBarRoot = root.transform;

            var bg = new GameObject("Bg").AddComponent<SpriteRenderer>();
            bg.transform.SetParent(_hpBarRoot, false);
            bg.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            bg.color = GamePalette.AbyssBg;
            bg.sortingLayerName = "VFX";
            bg.sortingOrder = 10;
            bg.transform.localScale = new Vector3(0.76f, 0.10f, 1f);

            var fillPivot = new GameObject("FillPivot").transform;
            fillPivot.SetParent(_hpBarRoot, false);
            fillPivot.localPosition = new Vector3(-0.36f, 0f, 0f);
            _hpBarFill = fillPivot;

            _hpFillRenderer = new GameObject("Fill").AddComponent<SpriteRenderer>();
            _hpFillRenderer.transform.SetParent(fillPivot, false);
            _hpFillRenderer.sprite = RuntimeSpriteFactory.WhitePixelSprite;
            _hpFillRenderer.color = GamePalette.BloodCrimson;
            _hpFillRenderer.sortingLayerName = "VFX";
            _hpFillRenderer.sortingOrder = 11;
            _hpFillRenderer.transform.localPosition = new Vector3(0.36f, 0f, 0f);
            _hpFillRenderer.transform.localScale = new Vector3(0.72f, 0.065f, 1f);

            _hpBarRoot.gameObject.SetActive(false);
        }

        private void BuildAlertExclamationIcon()
        {
            var go = new GameObject("AlertExclamation");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 1.55f, 0f);
            _alertIconRenderer = go.AddComponent<SpriteRenderer>();
            _alertIconRenderer.sprite = RuntimeSpriteFactory.AlertExclamationSprite;
            _alertIconRenderer.sortingLayerName = "VFX";
            _alertIconRenderer.sortingOrder = 42;
            go.SetActive(false);
        }

        private void ShowAlertExclamation()
        {
            if (_alertIconRenderer == null) return;
            _alertIconTimer = AlertIconDuration;
            _alertIconRenderer.color = Color.white;
            _alertIconRenderer.transform.localPosition = new Vector3(0f, 1.78f, 0f);
            _alertIconRenderer.transform.localScale = Vector3.one * 0.45f;
            _alertIconRenderer.gameObject.SetActive(true);
        }

        private void TickAlertIcon(float dt)
        {
            if (_alertIconTimer <= 0f || _alertIconRenderer == null) return;
            _alertIconTimer -= dt;
            if (_alertIconTimer <= 0f)
            {
                _alertIconRenderer.gameObject.SetActive(false);
                return;
            }

            float t = 1f - (_alertIconTimer / AlertIconDuration);
            float scale = t < 0.18f
                ? Mathf.Lerp(0.45f, 1.18f, Ease.OutBack(t / 0.18f))
                : (t < 0.35f ? Mathf.Lerp(1.18f, 0.96f, (t - 0.18f) / 0.17f) : 0.96f);
            float yOffset = 1.78f + Mathf.Sin(Mathf.Min(1f, t * 2.5f) * Mathf.PI * 0.5f) * 0.22f;
            float alpha = t < 0.72f ? 1f : 1f - ((t - 0.72f) / 0.28f);

            _alertIconRenderer.transform.localScale = Vector3.one * scale;
            _alertIconRenderer.transform.localPosition = new Vector3(0f, yOffset, 0f);
            _alertIconRenderer.color = new Color(1f, 1f, 1f, alpha);
        }

        private void UpdateHealthBar()
        {
            if (_hpBarRoot == null) return;
            float ratio = Mathf.Clamp01(CurrentHealth / Mathf.Max(1f, MaxHealth));
            _hpBarRoot.gameObject.SetActive(ratio < 0.995f && ratio > 0f);
            if (_hpBarFill != null)
                _hpBarFill.localScale = new Vector3(ratio, 1f, 1f);
        }
    }
}
