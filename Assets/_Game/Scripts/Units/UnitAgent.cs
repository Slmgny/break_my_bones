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
        private static readonly ICombatTarget[] SharedHitBuffer = new ICombatTarget[12];
        private static readonly UnitAgent[] SharedAllyBuffer = new UnitAgent[24];

        public int AgentId { get; private set; }
        public int SpawnGeneration { get; private set; }
        public UnitArchetypeData Archetype { get; private set; }
        public UnitState State { get; private set; }

        // Runtime scaled stats
        public float MaxHealth { get; private set; }
        public float CurrentHealth { get; private set; }
        private float _runDamage, _runAttackSpeed, _runMoveSpeed;
        private bool _boneSwarm, _castleShadow, _shadowShot;
        private float _splinterUntil, _soulCurseUntil, _uniquePulseTimer;
        private bool _onCursedGround, _commanderAura, _commanderStarted, _graveRunner;
        private int _behemothStacks;
        private float BehemothMultiplier => 1f + 0.12f * _behemothStacks;
        private float VisualScale => Archetype.scaleMultiplier * (1f + 0.08f * _behemothStacks);
        public bool CommanderAuraActive => IsAlive && _commanderStarted;
        public bool CanAbsorbBone => IsAlive && Team == TeamId.Skeleton && !IsRangedUnit;
        private bool IsSoulCursed => Team == TeamId.Defender && Time.time < _soulCurseUntil;
        private bool IsSplinterCursed => Team == TeamId.Defender && Time.time < _splinterUntil;
        private float _tacticalScanTimer, _lastBreathUntil;
        private bool HasLastBreath => Team == TeamId.Skeleton && _lastBreathUntil > Time.time;
        private bool InFrenzy => Team == TeamId.Skeleton && RunUpgradeManager.Instance != null &&
            RunUpgradeManager.Instance.IsFrenzyActive;

        public float AttackDamage => _runDamage * (_shadowShot ? 1.25f : 1f) * (InFrenzy ? 1.35f : 1f) * BehemothMultiplier * (IsSplinterCursed ? 0.85f : 1f);
        public float AttacksPerSecond => _runAttackSpeed * (_boneSwarm ? 1.20f : 1f) *
            (HasLastBreath ? 1.30f : 1f) * (InFrenzy ? 1.30f : 1f) *
            (_commanderAura ? 1.25f : 1f) * (_onCursedGround && Team == TeamId.Skeleton ? 1.25f : 1f) *
            (Team == TeamId.Skeleton && GameRunManager.Instance != null && GameRunManager.Instance.GraveFloodActive ? 1.30f : 1f);
        public float MoveSpeed => _runMoveSpeed * (_castleShadow ? 1.15f : 1f) * (HasLastBreath ? 1.20f : 1f) * (_graveRunner ? 1.50f : 1f) * (_onCursedGround && Team == TeamId.Defender ? 0.75f : 1f);
        public float DamageReduction { get; private set; }
        public bool HasRebirthAvailable { get; private set; }
        private float _bonusAttackRange;
        private float _baseMaxHealth, _baseDamage, _baseAttackSpeed, _baseMoveSpeed;
        private float _runAttackRangeMultiplier = 1f;
        private bool _runHealthDecay;

        private bool IsRangedUnit => Archetype != null && Archetype.isRanged;
        private float EffectiveAttackRange => ((Archetype != null ? Archetype.attackRange : 0.95f) + _bonusAttackRange) * _runAttackRangeMultiplier;

        private Vector2 _guardPostOrigin;
        private bool _hasPatrolRoute;
        private float _patrolRadius;
        private Vector2 _patrolTargetPos;
        private float _patrolPauseTimer;
        private float _patrolLegTimer;
        private Vector2 _facingDir = Vector2.right;
        private ICombatTarget _currentTarget;
        private int _currentTargetGeneration;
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
        private float _meleeSpecialTimer;
        private int _archerShotCounter;
        private bool _nextShotIsPiercing;
        private float _deathFailSafeTimer;
        private bool _deathDispatched;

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
            AgentId = _nextAgentId++;
            SpawnGeneration++;
            State = UnitState.Marching;
            transform.position = worldPos;
            _guardPostOrigin = worldPos;
            _hasPatrolRoute = false;
            _patrolRadius = 0f;
            _patrolTargetPos = worldPos;
            _patrolPauseTimer = 0f;
            _patrolLegTimer = 0f;

            MaxHealth = archetype.maxHealth * hpMult;
            CurrentHealth = MaxHealth;
            _baseMaxHealth = MaxHealth;
            _baseDamage = archetype.attackDamage * dmgMult;
            _baseAttackSpeed = archetype.attacksPerSecond * atkSpdMult;
            _baseMoveSpeed = archetype.moveSpeed * moveSpdMult;
            _boneSwarm = _castleShadow = _shadowShot = false;
            _lastBreathUntil = 0f;
            _splinterUntil = _soulCurseUntil = 0f;
            _onCursedGround = _commanderAura = _commanderStarted = _graveRunner = false;
            _behemothStacks = 0;
            _uniquePulseTimer = UnityEngine.Random.Range(0f, 0.5f);
            _tacticalScanTimer = UnityEngine.Random.Range(0f, 0.20f);
            DamageReduction = Mathf.Clamp(armorReduction, 0f, 0.65f);
            HasRebirthAvailable = canRebirth;
            _bonusAttackRange = bonusAttackRange;
            RefreshRunUpgradeStats();
            _bonusMinionsPerCast = Mathf.Max(0, bonusMinionsPerCast);
            _slowTimer = 0f;
            _slowFactor = 1f;
            _fieldSummonTimer = archetype.canSummonMinions ? Mathf.Min(2.2f, archetype.minionSummonCooldown * 0.4f) : 0f;
            _meleeSpecialTimer = archetype.hasMeleeSpecial ? Mathf.Min(2.4f, archetype.meleeSpecialCooldown * 0.35f) : 0f;
            _archerShotCounter = 0;
            _nextShotIsPiercing = false;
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
            _deathFailSafeTimer = 0f;
            _deathDispatched = false;
            _currentTargetGeneration = 0;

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

        // Recompute from permanent stats (never multiply an already modified value).
        public void RefreshRunUpgradeStats()
        {
            if (Archetype == null || State == UnitState.Dying || CurrentHealth <= 0f) return;
            float ratio = MaxHealth > 0f ? CurrentHealth / MaxHealth : 1f;
            float hp = 1f, damage = 1f, attackSpeed = 1f, movement = 1f, range = 1f;
            var mgr = RunUpgradeManager.Instance;
            if (mgr != null)
                mgr.GetStatMultipliers(Archetype, out hp, out damage, out attackSpeed, out movement, out range);
            MaxHealth = _baseMaxHealth * hp * BehemothMultiplier;
            CurrentHealth = MaxHealth * Mathf.Clamp01(ratio);
            _runDamage = _baseDamage * damage;
            _runAttackSpeed = _baseAttackSpeed * attackSpeed;
            _runMoveSpeed = _baseMoveSpeed * movement;
            _runAttackRangeMultiplier = range;
            _runHealthDecay = Team == TeamId.Skeleton && RunUpgradeManager.IsActive("rotting_fury");
            UpdateHealthBar();
        }

        // Stop counting units that are only marching, out of range or knocked back.
        public ICombatTarget TacticalAttackTarget
        {
            get
            {
                if (!IsAlive || Team != TeamId.Skeleton || State != UnitState.Attacking ||
                    _isBeingKnockedBack || !IsValidEnemyTarget(_currentTarget)) return null;
                float reach = EffectiveAttackRange + (IsRangedUnit ? 0.85f : 0.30f);
                return Vector2.Distance(Position, _currentTarget.Position) - _currentTarget.BodyRadius <= reach
                    ? _currentTarget : null;
            }
        }

        public void GrantLastBreath()
        {
            if (IsAlive && Team == TeamId.Skeleton)
                _lastBreathUntil = Time.time + 3f;
        }

        private void TickTacticalConditions(float dt)
        {
            if (Team != TeamId.Skeleton) return;
            _castleShadow = RunUpgradeManager.IsActive("castle_shadow") &&
                RunUpgradeManager.IsInCastleSide(Position);

            // Stagger proximity queries; at least three allies, excluding this skeleton.
            _tacticalScanTimer -= dt;
            if (_tacticalScanTimer > 0f) return;
            _tacticalScanTimer = 0.20f;
            var grid = BattleGridManager.Instance?.SpatialGrid;
            _boneSwarm = RunUpgradeManager.IsActive("bone_swarm") && grid != null &&
                grid.QueryAlliesInRadius(AgentId, Position, 3f, TeamId.Skeleton, SharedAllyBuffer, 3) >= 3;
            _shadowShot = RunUpgradeManager.IsActive("shot_from_the_shadows") && grid != null &&
                grid.QueryAlliesInRadius(AgentId, Position, 3f, TeamId.Defender, SharedAllyBuffer, 1) == 0;
        }

        private bool HasSpecialization(string unitId, string upgradeId) =>
            Team == TeamId.Skeleton && Archetype != null && Archetype.unitId == unitId &&
            RunUpgradeManager.IsActive(upgradeId);

        public bool TryDeflectArrow(Vector2 fromPos)
        {
            if (!IsAlive || Team != TeamId.Skeleton || Archetype == null || Archetype.unitId != "skeleton_armored")
                return false;
            float chance = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.ArmoredArrowDeflectChance : 0f;
            if (chance <= 0f || UnityEngine.Random.value >= chance)
                return false;

            VfxPoolManager.Instance?.PlayImpactSparks(Position + Vector2.up * 0.35f, new Color(0.85f, 0.92f, 1f, 1f), 5);
            VfxPoolManager.Instance?.SpawnFloatingText(Position + Vector2.up * 0.72f, "DEFLECT!", new Color(0.75f, 0.92f, 1f, 1f), 0.72f);
            return true;
        }

        // Typed combat damage without changing ICombatTarget or existing callers outside combat.
        public static void ApplyTypedDamage(ICombatTarget victim, float amount, Vector2 origin, bool ranged, UnitAgent source = null, bool isSpell = false)
        {
            if (victim is UnitAgent unit && unit.Team == TeamId.Skeleton)
            {
                if (!ranged && unit.IsRangedUnit && RunUpgradeManager.IsActive("glass_bow")) amount *= 1.50f;
                if (ranged && unit.HasSpecialization("skeleton_armored", "siege_shield")) amount *= 0.70f;
                if (isSpell && unit.Archetype != null && unit.Archetype.unitId == "skeleton_armored" && UpgradeTreeManager.Instance != null)
                    amount *= UpgradeTreeManager.Instance.ArmoredSpellDamageMult;
            }
            if (victim is UnitAgent damaged) damaged.TakeDamageFrom(amount, origin, source);
            else victim.TakeDamage(amount, origin);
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

            if (State == UnitState.Dying)
            {
                _deathFailSafeTimer -= dt;
                _animator.TickAnimator(dt, false);
                if (_deathFailSafeTimer <= 0f)
                    FinishDeathAndRelease();
                return;
            }

            if (CurrentHealth <= 0f)
            {
                EnterDying();
                return;
            }

            TickTacticalConditions(dt);
            if (!TickUniqueConditions(dt)) return;

            // Silent health decay: do not use TakeDamage each frame (minimum hit, sparks and audio).
            if (_runHealthDecay && dt > 0f)
            {
                CurrentHealth = Mathf.Max(0f, CurrentHealth - MaxHealth * 0.04f * dt);
                UpdateHealthBar();
                if (CurrentHealth <= 0f)
                {
                    if (!TryRebirth()) EnterDying();
                    return;
                }
            }

            if (_isBeingKnockedBack)
            {
                _knockbackElapsed += dt;
                float t = Mathf.Clamp01(_knockbackElapsed / _knockbackDuration);
                transform.position = Vector2.Lerp(_knockbackStartPos, _knockbackEndPos, Ease.OutCubic(t));
                if (t >= 1f)
                {
                    _isBeingKnockedBack = false;
                    if (State != UnitState.Dying && CurrentHealth > 0f)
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
            if (_meleeSpecialTimer > 0f)
                _meleeSpecialTimer -= dt;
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

        public void GrantGraveRunner() => _graveRunner = true;

        public void ApplySoulCurse()
        {
            if (IsAlive && Team == TeamId.Defender) _soulCurseUntil = Time.time + 3f;
        }

        public void AbsorbBone()
        {
            if (!CanAbsorbBone) return;
            if (_behemothStacks < 5)
            {
                _behemothStacks++;
                RefreshRunUpgradeStats();
            }
            Heal(MaxHealth * 0.15f);
            _animator.SetFacing(Mathf.Abs(_facingDir.x) < 0.05f ? 1f : _facingDir.x, VisualScale);
        }

        private bool TickUniqueConditions(float dt)
        {
            if (dt <= 0f) return true;
            _uniquePulseTimer -= dt;
            if (_uniquePulseTimer > 0f) return true;
            _uniquePulseTimer += 0.5f;
            var run = GameRunManager.Instance;
            _onCursedGround = RunUpgradeManager.IsActive("cursed_ground") && run != null && run.IsOnCursedGround(Position);
            _commanderAura = Team == TeamId.Skeleton && RunUpgradeManager.IsActive("dark_commander") &&
                run != null && run.HasCommanderAura(Position, AgentId);
            if (Team == TeamId.Skeleton)
            {
                if (_onCursedGround) Heal(MaxHealth * 0.015f, quiet: true);
                return true;
            }
            // Non-stacking periodic damage: 5% max HP/s from Soul Chain, 3%/s from Cursed Ground.
            float pulse = MaxHealth * ((IsSoulCursed ? 0.025f : 0f) + (_onCursedGround ? 0.015f : 0f));
            if (pulse <= 0f) return true;
            if (IsSplinterCursed) pulse *= 1.25f;
            if (run != null) pulse = run.ApplySiegePressure(this, pulse);
            pulse *= 1f - DamageReduction;
            CurrentHealth = Mathf.Max(0f, CurrentHealth - pulse);
            run?.RecordDamageDealt(TeamId.Skeleton, pulse, Archetype != null ? Archetype.unitId : null);
            UpdateHealthBar();
            if (CurrentHealth > 0f) return true;
            EnterDying();
            return false;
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
                            SetCurrentTarget(castle, claimedSlot: false);
                            State = UnitState.Engaging;
                            return true;
                        }
                        if (castle.TryClaimAttackerSlot(AgentId))
                        {
                            SetCurrentTarget(castle, claimedSlot: true);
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
            if (!IsValidEnemyTarget(_currentTarget))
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
                    if (closerGuard != null && !closerGuard.IsStructure && closerGuard.Team != Team)
                    {
                        if (IsRangedUnit)
                        {
                            SetCurrentTarget(closerGuard, claimedSlot: false);
                        }
                        else if (closerGuard.TryClaimAttackerSlot(AgentId))
                        {
                            SetCurrentTarget(closerGuard, claimedSlot: true);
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
                        if (priorityAttacker != null && priorityAttacker.Team != Team)
                        {
                            bool claimed = !IsRangedUnit && priorityAttacker.TryClaimAttackerSlot(AgentId);
                            SetCurrentTarget(priorityAttacker, claimed);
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
                                if (openSkeleton != null && openSkeleton.Team != Team && openSkeleton.TryClaimAttackerSlot(AgentId))
                                {
                                    SetCurrentTarget(openSkeleton, claimedSlot: true);
                                }
                            }
                        }
                    }
                }
            }

            Vector2 toTarget = _currentTarget.Position - Position;
            float edgeDist = toTarget.magnitude - _currentTarget.BodyRadius;

            // Tactical kiting (e.g. Castle Wizard): back away while cast is on cooldown if threat gets too close!
            if (Archetype.enableKiting && _attackCooldownTimer > 0f && edgeDist < Archetype.kitingMinRange)
            {
                if (TryStepKitingAway(_currentTarget.Position, dt))
                    return true;
            }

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
            if (!IsValidEnemyTarget(_currentTarget))
            {
                if (_animator.IsClipFinished || _animator.IsLooping)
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
                _animator.SetFacing(_facingDir.x, VisualScale);
            }

            // Gently slide laterally if overlapping heavily while attacking
            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius * 0.85f, Team);
            if (sep.sqrMagnitude > 0.25f)
            {
                Vector2 nextPos = BattleGridManager.Instance.PushOutOfWalls(Position + sep * (dt * 1.1f), Position);
                transform.position = nextPos;
            }

            if (_animator.IsClipFinished || _animator.IsLooping)
            {
                if (Team == TeamId.Defender && _castleDefenseOverrideTimer > 0f && !(_currentTarget is UnitAgent currUa && currUa.IsAttackingCastle))
                {
                    var priorityAttacker = GameRunManager.Instance?.FindNearestCastleAttacker(Position, 0f, preferOpenSlot: !IsRangedUnit);
                    if (priorityAttacker != null && priorityAttacker.Team != Team)
                    {
                        bool claimed = !IsRangedUnit && priorityAttacker.TryClaimAttackerSlot(AgentId);
                        SetCurrentTarget(priorityAttacker, claimed);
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
                    // Kiting ranged casters maintain safe distance between spell casts
                    if (Archetype.enableKiting && TryStepKitingFromNearestThreat(dt))
                        return;
                    _animator.PlayClip(Archetype.idleClip, loop: true);
                }
            }
        }

        private void EnterMarching()
        {
            if (State == UnitState.Dying || CurrentHealth <= 0f) return;
            State = UnitState.Marching;
            _animator.PlayClip(Team == TeamId.Skeleton ? (Archetype.walkClip ?? Archetype.idleClip) : Archetype.idleClip, loop: true);
        }

        private void EnterAttacking()
        {
            if (State == UnitState.Dying || CurrentHealth <= 0f) return;
            State = UnitState.Attacking;
            if (_attackCooldownTimer <= 0f)
                StartAttackSwing();
            else
                _animator.PlayClip(Archetype.idleClip, loop: true);
        }

        private void StartAttackSwing()
        {
            if (!IsAlive) return;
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

            // Melee Special Attack (Armored Axeman 360° AoE / Armored Knight high-CD Flaming Sword)
            if (!IsRangedUnit && Archetype != null && Archetype.hasMeleeSpecial && _meleeSpecialTimer <= 0f)
            {
                StartMeleeSpecialSwing();
                return;
            }

            // Royal Marksman Rapid-Fire / Piercing Arrow mode toggle
            if (IsRangedUnit && Archetype != null && Archetype.hasRapidAndPiercingModes)
            {
                StartArcherModeShot();
                return;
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
            UnitAgent best = null;
            float lowestRatio = 0.92f;

            if (grid != null)
            {
                int count = grid.QueryAlliesInRadius(AgentId, Position, range, Team, SharedAllyBuffer, SharedAllyBuffer.Length);
                for (int i = 0; i < count; i++)
                {
                    var ally = SharedAllyBuffer[i];
                    if (ally == null || !ally.IsAlive || ally.IsSoulCursed) continue;
                    float ratio = ally.CurrentHealth / Mathf.Max(1f, ally.MaxHealth);
                    if (ratio < lowestRatio)
                    {
                        lowestRatio = ratio;
                        best = ally;
                    }
                }
            }

            // Also consider self if wounded
            float selfRatio = CurrentHealth / Mathf.Max(1f, MaxHealth);
            if (!IsSoulCursed && selfRatio < lowestRatio)
                best = this;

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
                    _animator.SetFacing(_facingDir.x, VisualScale);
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
            if (target == null || !target.IsAlive || target.CurrentHealth >= target.MaxHealth || target.IsSoulCursed)
                target = FindMostWoundedAllyInRange(EffectiveAttackRange + 1.5f);
            _healTarget = null;
            if (target == null || !target.IsAlive) return;

            Vector2 center = target.Position;
            target.Heal(Archetype.healAmount);

            int fxShown = 0;
            if (Archetype.healEffectFrames != null && Archetype.healEffectFrames.Length > 0)
            {
                GameRunManager.Instance?.SpawnSpellEffect(Archetype.healEffectFrames, center + Vector2.up * 0.2f, fps: 10f, scale: Archetype.spellEffectScale, tint: Color.white);
                fxShown++;
            }

            if (Archetype.healRadius > 0.25f)
            {
                VfxPoolManager.Instance?.PlayShockwaveRing(center, Archetype.healRadius * 0.88f, new Color(0.42f, 0.96f, 0.48f, 1f), 0.42f);

                // Heal self too if standing inside the AoE circle
                if (!ReferenceEquals(target, this) && CurrentHealth < MaxHealth && Vector2.Distance(Position, center) <= Archetype.healRadius)
                    Heal(Archetype.healAmount);

                var grid = BattleGridManager.Instance?.SpatialGrid;
                if (grid != null)
                {
                    int allies = grid.QueryAlliesInRadius(target.AgentId, center, Archetype.healRadius, Team, SharedAllyBuffer, SharedAllyBuffer.Length);
                    for (int i = 0; i < allies; i++)
                    {
                        var ally = SharedAllyBuffer[i];
                        if (ally != null && ally.IsAlive && ally.CurrentHealth < ally.MaxHealth)
                        {
                            ally.Heal(Archetype.healAmount);
                            if (fxShown < 5 && Archetype.healEffectFrames != null && Archetype.healEffectFrames.Length > 0)
                            {
                                GameRunManager.Instance?.SpawnSpellEffect(Archetype.healEffectFrames, ally.Position + Vector2.up * 0.2f, fps: 10f, scale: Archetype.spellEffectScale * 0.9f, tint: Color.white);
                                fxShown++;
                            }
                        }
                    }
                }
            }

            ProceduralSfx.Instance?.PlayHealChime();
        }

        private void StartArcherModeShot()
        {
            _nextShotIsPiercing = _archerShotCounter >= Mathf.Max(1, Archetype.rapidShotsBeforePierce);
            SpriteClipData clip;
            float effectiveAps;
            if (_nextShotIsPiercing)
            {
                _archerShotCounter = 0;
                clip = (Archetype.piercingAttackClip != null && Archetype.piercingAttackClip.frames != null && Archetype.piercingAttackClip.frames.Length > 0)
                    ? Archetype.piercingAttackClip
                    : (Archetype.attackClips != null && Archetype.attackClips.Length > 0 ? Archetype.attackClips[Archetype.attackClips.Length - 1] : null);
                effectiveAps = AttacksPerSecond * 0.85f;
            }
            else
            {
                _archerShotCounter++;
                clip = (Archetype.attackClips != null && Archetype.attackClips.Length > 0) ? Archetype.attackClips[0] : null;
                effectiveAps = AttacksPerSecond * Mathf.Max(1f, Archetype.rapidFireSpeedMult);
            }

            float desiredCycle = 1f / Mathf.Max(0.2f, effectiveAps);
            if (clip == null || clip.frames == null || clip.frames.Length == 0)
            {
                PerformRangedShot();
                _attackCooldownTimer = desiredCycle;
                return;
            }

            float baseClipDur = Mathf.Max(0.22f, clip.totalDuration);
            float animSpeed = Mathf.Clamp(baseClipDur / (desiredCycle * 0.85f), 0.90f, 3.2f);
            _attackCooldownTimer = Mathf.Max(0.02f, desiredCycle - (baseClipDur / animSpeed));
            _animator.PlayClip(clip, loop: false, speedMultiplier: animSpeed, onImpact: PerformRangedShot, forceRestart: true);
        }

        private void StartMeleeSpecialSwing()
        {
            _meleeSpecialTimer = Archetype.meleeSpecialCooldown;
            var clip = Archetype.meleeSpecialClip;
            float desiredCycle = 1f / Mathf.Max(0.2f, AttacksPerSecond);
            if (clip == null || clip.frames == null || clip.frames.Length == 0)
            {
                PerformMeleeSpecialImpact();
                _attackCooldownTimer = desiredCycle;
                return;
            }

            float baseClipDur = Mathf.Max(0.25f, clip.totalDuration);
            float animSpeed = Mathf.Clamp(baseClipDur / (desiredCycle * 0.95f), 0.90f, 2.2f);
            _attackCooldownTimer = Mathf.Max(0.05f, desiredCycle - (baseClipDur / animSpeed));
            _animator.PlayClip(clip, loop: false, speedMultiplier: animSpeed, onImpact: PerformMeleeSpecialImpact, forceRestart: true);
        }

        private void PerformMeleeSpecialImpact()
        {
            if (!IsAlive || Archetype == null) return;

            TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
            float radius = Mathf.Max(1.2f, Archetype.meleeSpecialRadius);
            int maxHits = Mathf.Clamp(Archetype.meleeSpecialMaxTargets, 1, SharedHitBuffer.Length);
            float arcCos = Archetype.meleeSpecialIs360 ? -2f : -0.05f;
            float dmg = AttackDamage * Mathf.Max(1f, Archetype.meleeSpecialDamageMult);

            int hitCount = BattleGridManager.Instance.SpatialGrid.QueryMeleeArc(
                Position,
                _facingDir,
                radius,
                arcCos,
                enemyTeam,
                SharedHitBuffer,
                maxHits);

            for (int i = 0; i < hitCount; i++)
            {
                var victim = SharedHitBuffer[i];
                if (victim != null && victim.IsAlive)
                {
                    ApplyTypedDamage(victim, dmg, Position, ranged: false, source: this);
                    GameRunManager.Instance?.RecordDamageDealt(Team, dmg, Archetype != null ? Archetype.unitId : null);
                }
            }

            Vector2 fxPos = Archetype.meleeSpecialIs360 ? Position : Position + _facingDir.normalized * 0.85f;
            VfxPoolManager.Instance?.PlayShockwaveRing(fxPos, radius * 0.92f, Archetype.meleeSpecialRingColor, 0.36f);
            VfxPoolManager.Instance?.PlayImpactSparks(fxPos, Archetype.meleeSpecialRingColor, 10);
            if (Archetype.meleeSpecialEffectFrames != null && Archetype.meleeSpecialEffectFrames.Length > 0)
                GameRunManager.Instance?.SpawnSpellEffect(Archetype.meleeSpecialEffectFrames, fxPos + Vector2.up * 0.2f, fps: 12f, scale: 1.45f, tint: Color.white);
            ProceduralSfx.Instance?.PlayHit(heavy: true);
        }

        private bool TryStepKitingFromNearestThreat(float dt)
        {
            TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
            var grid = BattleGridManager.Instance?.SpatialGrid;
            ICombatTarget threat = grid?.FindNearestAvailableEnemy(Position, Archetype.kitingMinRange, enemyTeam, requireSlot: false);
            if (threat == null || !threat.IsAlive) return false;
            return TryStepKitingAway(threat.Position, dt);
        }

        private bool TryStepKitingAway(Vector2 threatPos, float dt)
        {
            Vector2 away = Position - threatPos;
            float dist = away.magnitude;
            if (dist >= Archetype.kitingMinRange) return false;

            Vector2 retreatDir = dist > 0.05f ? away / dist : -_facingDir;
            Vector2 retreatDest = Position + retreatDir * 2.5f;
            retreatDir = ApplyCastleAvoidance(retreatDir, retreatDest);
            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
            Vector2 steer = (retreatDir + sep * 0.55f);
            if (steer.sqrMagnitude < 0.001f) return false;
            steer.Normalize();

            MoveAlong(steer, MoveSpeed * Mathf.Max(0.45f, Archetype.kitingSpeedMult), dt);
            _animator.PlayClip(Archetype.walkClip ?? Archetype.idleClip, loop: true, speedMultiplier: 1.0f);
            return true;
        }

        private void StartFieldMinionSummon()
        {
            float cdMult = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.LichSummonCooldownMult : 1f;
            _fieldSummonTimer = Archetype.minionSummonCooldown * cdMult;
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
            if (HasSpecialization("skeleton_necromancer", "dark_commander"))
            {
                count++;
                _commanderStarted = true;
            }
            GameRunManager.Instance?.SpawnNecromancerMinions(ritualPos, count);
            ProceduralSfx.Instance?.PlaySpellCast();
        }

        public void Heal(float amount, bool quiet = false)
        {
            if (!IsAlive || IsSoulCursed || amount <= 0f || CurrentHealth >= MaxHealth) return;
            float before = CurrentHealth;
            CurrentHealth = Mathf.Min(MaxHealth, CurrentHealth + amount);
            float gained = CurrentHealth - before;
            if (gained > 0f) UpdateHealthBar();
            if (!quiet && gained > 0.5f)
            {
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

            ICombatTarget target = IsValidEnemyTarget(_currentTarget) ? _currentTarget : null;
            if (target == null)
            {
                if (_currentTarget != null) ReleaseCurrentTarget();
                TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
                target = BattleGridManager.Instance?.SpatialGrid?.FindNearestAvailableEnemy(Position, EffectiveAttackRange + 1.5f, enemyTeam, requireSlot: false);
                if (target == null && Team == TeamId.Skeleton && CastleController.Instance != null && CastleController.Instance.IsAlive)
                {
                    float distToCastle = Vector2.Distance(Position, CastleController.Instance.Position) - CastleController.Instance.BodyRadius;
                    if (distToCastle <= EffectiveAttackRange + 1.5f)
                        target = CastleController.Instance;
                }
            }

            if (target == null || !target.IsAlive || target.Team == Team) return;

            if (Team == TeamId.Skeleton && ReferenceEquals(target, CastleController.Instance))
                _recentCastleHitTimer = 3.5f;

            Vector2 toTarget = target.Position - Position;
            if (Mathf.Abs(toTarget.x) > 0.05f)
            {
                _facingDir = toTarget.normalized;
                _animator.SetFacing(_facingDir.x, VisualScale);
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
                    if (Archetype.spellAoeRadius >= 2.4f)
                        VfxPoolManager.Instance?.PlayShockwaveRing(strikePos, Archetype.spellAoeRadius * 0.90f, GamePalette.NecroCyan, 0.34f);

                    TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
                    var grid = BattleGridManager.Instance?.SpatialGrid;
                    int hitCount = grid != null
                        ? grid.QueryMeleeArc(strikePos, Vector2.right, Archetype.spellAoeRadius, -2f, enemyTeam, SharedHitBuffer, SharedHitBuffer.Length)
                        : 0;
                    bool hitCastle = false;
                    bool chainQueued = false;
                    for (int i = 0; i < hitCount; i++)
                    {
                        var v = SharedHitBuffer[i];
                        if (v == null || !v.IsAlive) continue;
                        if (Team == TeamId.Skeleton && RunUpgradeManager.IsActive("soul_chain") && v is UnitAgent cursed)
                        {
                            cursed.ApplySoulCurse();
                            if (!chainQueued) { GameRunManager.Instance?.QueueSoulChain(cursed, AttackDamage); chainQueued = true; }
                        }
                        ApplyTypedDamage(v, AttackDamage, strikePos, ranged: true, source: this, isSpell: true);
                        GameRunManager.Instance?.RecordDamageDealt(Team, AttackDamage, Archetype != null ? Archetype.unitId : null);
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
                            GameRunManager.Instance?.RecordDamageDealt(Team, AttackDamage, Archetype != null ? Archetype.unitId : null);
                        }
                    }
                }
                else
                {
                    if (Team == TeamId.Skeleton && RunUpgradeManager.IsActive("soul_chain") && target is UnitAgent cursed)
                    {
                        cursed.ApplySoulCurse();
                        GameRunManager.Instance?.QueueSoulChain(cursed, AttackDamage);
                    }
                    ApplyTypedDamage(target, AttackDamage, Position, ranged: true, source: this, isSpell: true);
                    GameRunManager.Instance?.RecordDamageDealt(Team, AttackDamage, Archetype != null ? Archetype.unitId : null);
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
                    impactEffectScale: Archetype.spellEffectScale,
                    source: this,
                    isArrow: false);
                ProceduralSfx.Instance?.PlaySpellCast();
            }
            else if (Archetype.hasRapidAndPiercingModes && _nextShotIsPiercing)
            {
                _nextShotIsPiercing = false;
                float pierceDmg = AttackDamage * Mathf.Max(1f, Archetype.piercingDamageMult);
                GameRunManager.Instance?.SpawnProjectile(
                    Archetype.projectileSprite,
                    Team,
                    muzzlePos,
                    aimPos,
                    target,
                    pierceDmg,
                    Mathf.Max(20f, Archetype.projectileSpeed * 1.25f),
                    0.06f,
                    maxPierceTargets: Mathf.Max(2, Archetype.piercingMaxTargets),
                    tint: GamePalette.AmberGold,
                    source: this,
                    isArrow: true);
                ProceduralSfx.Instance?.PlayBowShoot();
            }
            else
            {
                int ricochets = (Team == TeamId.Skeleton && Archetype.unitId == "skeleton_archer" && UpgradeTreeManager.Instance != null)
                    ? UpgradeTreeManager.Instance.ArcherRicochetTargets
                    : 0;
                GameRunManager.Instance?.SpawnProjectile(
                    Archetype.projectileSprite,
                    Team,
                    muzzlePos,
                    aimPos,
                    target,
                    AttackDamage,
                    Archetype.projectileSpeed,
                    Archetype.projectileArcHeight,
                    slowFactor: HasSpecialization("skeleton_archer", "barbed_bone_arrow") ? 0.75f : 1f,
                    slowDuration: HasSpecialization("skeleton_archer", "barbed_bone_arrow") ? 2f : 0f,
                    source: this,
                    isArrow: true,
                    remainingRicochets: ricochets);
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
            float arcCos = -0.15f;
            bool reaping = HasSpecialization("skeleton_greatsword", "reaping_cleave");
            int extraCleaveTargets = reaping ? 2 : 0;
            bool expandedCleave = false;
            if (Team == TeamId.Skeleton && Archetype.unitId == "skeleton_greatsword" && UpgradeTreeManager.Instance != null)
            {
                float cleaveBonus = UpgradeTreeManager.Instance.GreatswordCleaveReachBonus;
                if (cleaveBonus > 0f)
                {
                    reach += cleaveBonus;
                    arcCos = Mathf.Min(arcCos, UpgradeTreeManager.Instance.GreatswordCleaveArcCos);
                    extraCleaveTargets += UpgradeTreeManager.Instance.GreatswordCleaveExtraTargets;
                    expandedCleave = true;
                }
            }
            int maxHits = Mathf.Clamp(Archetype.maxCleaveTargets + extraCleaveTargets, 1, SharedHitBuffer.Length);

            int hitCount = BattleGridManager.Instance.SpatialGrid.QueryMeleeArc(
                Position,
                _facingDir,
                reach,
                arcCosThreshold: arcCos,
                enemyTeam,
                SharedHitBuffer,
                maxHits);

            if (expandedCleave)
                VfxPoolManager.Instance?.PlayShockwaveRing(Position, reach * 0.85f, GamePalette.SoulViolet, 0.20f);

            // Also ensure locked structure (Castle / Barricade) gets hit if right in front of us
            if (hitCount == 0 && IsValidEnemyTarget(_currentTarget))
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
                if (victim != null && victim.IsAlive && victim.Team != Team)
                {
                    float dmg = i == 0 ? AttackDamage : AttackDamage * (reaping ? 0.60f : 0.75f);
                    if (victim.IsStructure && HasSpecialization("skeleton_armored", "siege_shield")) dmg *= 1.35f;
                    ApplyTypedDamage(victim, dmg, Position, ranged: false, source: this);
                    if (reaping && victim is UnitAgent && !victim.IsAlive)
                        Heal(MaxHealth * 0.15f);
                    GameRunManager.Instance?.RecordDamageDealt(Team, dmg, Archetype != null ? Archetype.unitId : null);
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

            if (candidate != null && candidate.Team != Team)
            {
                SetCurrentTarget(candidate, claimed);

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
            if (!IsAlive || Team != TeamId.Defender || threat == null || !threat.IsAlive || threat.Team == Team) return;
            if (State == UnitState.Engaging || State == UnitState.Attacking || State == UnitState.Dying) return;
            if (Vector2.Distance(Position, _guardPostOrigin) > EffectiveLeashRange * 0.92f) return;

            // Prefer closest enemy within our own vision if one is nearer, otherwise rally to the called threat
            var localTarget = BattleGridManager.Instance?.SpatialGrid?.FindNearestAvailableEnemy(Position, EffectiveAggroRange, TeamId.Skeleton, requireSlot: true);
            ICombatTarget chosen = (localTarget != null && localTarget.Team != Team) ? localTarget : threat;

            bool claimed = !IsRangedUnit && chosen.TryClaimAttackerSlot(AgentId);
            SetCurrentTarget(chosen, claimed);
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

            if (priorityThreat == null || !priorityThreat.IsAlive || priorityThreat.Team == Team) return;
            if (_currentTarget is UnitAgent ua && IsValidEnemyTarget(ua) && ua.IsAttackingCastle) return;
            if (State == UnitState.Attacking && !_animator.IsClipFinished && !_animator.IsLooping) return;

            bool claimed = !IsRangedUnit && priorityThreat.TryClaimAttackerSlot(AgentId);
            SetCurrentTarget(priorityThreat, claimed);
            State = UnitState.Engaging;
        }

        private void SetCurrentTarget(ICombatTarget target, bool claimedSlot)
        {
            ReleaseCurrentTarget();
            _currentTarget = target;
            _claimedTargetSlot = claimedSlot;
            _currentTargetGeneration = target is UnitAgent ua ? ua.SpawnGeneration : 0;
        }

        private bool IsValidEnemyTarget(ICombatTarget target)
        {
            if (target == null || !target.IsAlive || target.Team == Team)
                return false;
            if (target is UnitAgent ua && ReferenceEquals(target, _currentTarget))
                return ua.SpawnGeneration == _currentTargetGeneration;
            return true;
        }

        private void ReleaseCurrentTarget()
        {
            _castleWrapSign = 0;
            if (_currentTarget != null)
            {
                if (_claimedTargetSlot)
                    _currentTarget.ReleaseAttackerSlot(AgentId);
                _currentTarget = null;
                _currentTargetGeneration = 0;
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
                _animator.SetFacing(_facingDir.x, VisualScale);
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

        public void TakeDamage(float amount, Vector2 hitFromWorldPos) => TakeDamageFrom(amount, hitFromWorldPos, null);

        private void TakeDamageFrom(float amount, Vector2 hitFromWorldPos, UnitAgent source)
        {
            if (!IsAlive) return;

            // Incoming modifiers are applied here once, regardless of melee/projectile/spell source.
            if (IsSplinterCursed) amount *= 1.25f;
            if (Team == TeamId.Skeleton && RunUpgradeManager.IsActive("castle_shadow") &&
                RunUpgradeManager.IsInCastleSide(Position)) amount *= 0.85f;
            amount = GameRunManager.Instance != null ? GameRunManager.Instance.ApplySiegePressure(this, amount) : amount;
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
                if (TryRebirth()) return;
                if (HasSpecialization("skeleton_base", "cursed_splinter") && source != null &&
                    source.IsAlive && source.Team == TeamId.Defender)
                    source._splinterUntil = Time.time + 4f;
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

        private bool TryRebirth()
        {
            if (Team != TeamId.Skeleton || !HasRebirthAvailable) return false;
            HasRebirthAvailable = false;
            CurrentHealth = MaxHealth * 0.45f;
            UpdateHealthBar();
            VfxPoolManager.Instance?.PlaySummonBurst(Position, isElite: true);
            VfxPoolManager.Instance?.SpawnFloatingText(Position, "Reborn!", GamePalette.NecroCyan, 0.9f);
            return true;
        }

        private void EnterDying()
        {
            if (State == UnitState.Dying) return;
            State = UnitState.Dying;
            GameRunManager.Instance?.NotifyBattleDeath(this);
            _isBeingKnockedBack = false;
            _deathFailSafeTimer = 1.6f;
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
                int bones = 1;
                if (UpgradeTreeManager.Instance != null &&
                    UpgradeTreeManager.Instance.BonusBoneDropChance > 0f &&
                    UnityEngine.Random.value < UpgradeTreeManager.Instance.BonusBoneDropChance)
                {
                    bones += 1;
                }
                var run = GameRunManager.Instance;
                if (run != null)
                {
                    if (!run.sandboxMode)
                        UpgradeTreeManager.Instance?.RecordEnemyKill(Archetype.unitId);
                    run.SpawnCurrencyDrops(Position, bones, 0);
                    run.SpawnEnergyDrop(Position, run.energyPerDefenderKill);
                }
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
            if (_deathDispatched) return;
            _deathDispatched = true;
            Died?.Invoke(this);
        }

        public void PrepareForPoolRelease()
        {
            _isBeingKnockedBack = false;
            _deathFailSafeTimer = 0f;
            _deathDispatched = false;
            ReleaseCurrentTarget();
            _attackersOnMe.Clear();
            _healTarget = null;
            _recentCastleHitTimer = 0f;
            _castleDefenseOverrideTimer = 0f;
            _alertIconTimer = 0f;
            _animator?.ResetAnimatorState();
            if (_hpBarRoot != null) _hpBarRoot.gameObject.SetActive(false);
            if (_alertIconRenderer != null) _alertIconRenderer.gameObject.SetActive(false);
            State = UnitState.Marching;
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
