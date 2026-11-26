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

        private Vector2 _guardPostOrigin;
        private Vector2 _facingDir = Vector2.right;
        private ICombatTarget _currentTarget;
        private readonly HashSet<int> _attackersOnMe = new HashSet<int>();

        private float _scanTimer;
        private float _attackCooldownTimer;
        private int _attackComboIndex;

        private UnitSpriteAnimator _animator;
        private Transform _hpBarRoot;
        private Transform _hpBarFill;
        private SpriteRenderer _hpFillRenderer;

        public event Action<UnitAgent> Died;

        public TeamId Team => Archetype != null ? Archetype.team : TeamId.Skeleton;
        public Vector2 Position => transform.position;
        public float BodyRadius => Archetype != null ? Archetype.bodyRadius : 0.35f;
        public bool IsAlive => State != UnitState.Dying && CurrentHealth > 0f && gameObject.activeInHierarchy;
        public bool IsStructure => false;
        public bool HasFreeAttackerSlot => IsAlive && _attackersOnMe.Count < (Archetype != null ? Archetype.maxAttackers : 3);

        private void Awake()
        {
            AgentId = _nextAgentId++;
            var sg = GetComponent<SortingGroup>();
            if (sg == null) sg = gameObject.AddComponent<SortingGroup>();
            sg.sortingLayerName = "World";
            sg.sortingOrder = 0;

            _animator = gameObject.AddComponent<UnitSpriteAnimator>();
            BuildWorldHealthBar();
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
            bool playSummonAnim = false)
        {
            Archetype = archetype;
            transform.position = worldPos;
            _guardPostOrigin = worldPos;

            MaxHealth = archetype.maxHealth * hpMult;
            CurrentHealth = MaxHealth;
            AttackDamage = archetype.attackDamage * dmgMult;
            AttacksPerSecond = archetype.attacksPerSecond * atkSpdMult;
            MoveSpeed = archetype.moveSpeed * moveSpdMult;
            DamageReduction = Mathf.Clamp(armorReduction, 0f, 0.65f);
            HasRebirthAvailable = canRebirth;

            _attackersOnMe.Clear();
            ReleaseCurrentTarget();

            _scanTimer = UnityEngine.Random.Range(0f, 0.14f);
            _attackCooldownTimer = 0f;
            _attackComboIndex = 0;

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

        public void TickUnit(float dt)
        {
            if (!gameObject.activeInHierarchy) return;

            if (_attackCooldownTimer > 0f)
                _attackCooldownTimer -= dt;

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
                if (TryAcquireTarget())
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
                    if (distToCastleEdge <= Archetype.aggroRange * 0.9f && castle.TryClaimAttackerSlot(AgentId))
                    {
                        _currentTarget = castle;
                        State = UnitState.Engaging;
                        return true;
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
                // Defender guard holds post (with subtle separation if bumped)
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

        private bool TickReturningToPost(float dt)
        {
            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.16f;
                if (Vector2.Distance(Position, _guardPostOrigin) < Archetype.leashRange * 0.7f && TryAcquireTarget())
                {
                    State = UnitState.Engaging;
                    return true;
                }
            }

            Vector2 toPost = _guardPostOrigin - Position;
            if (toPost.magnitude <= 0.28f)
            {
                EnterMarching();
                return false;
            }

            Vector2 sep = BattleGridManager.Instance.SpatialGrid.ComputeSeparation(AgentId, Position, BodyRadius, Team);
            Vector2 dir = (toPost.normalized + sep * 0.65f).normalized;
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

            // Guard leash check: don't chase skeletons out to the outer necromancer perimeter
            if (Team == TeamId.Defender && Vector2.Distance(Position, _guardPostOrigin) > Archetype.leashRange)
            {
                ReleaseCurrentTarget();
                State = UnitState.ReturningToPost;
                return true;
            }

            // Skeleton dynamic re-target: if chasing a barricade/distant guard and a closer guard steps in front, switch cleanly
            _scanTimer -= dt;
            if (Team == TeamId.Skeleton && _scanTimer <= 0f)
            {
                _scanTimer = 0.22f;
                if (_currentTarget.IsStructure)
                {
                    var closerGuard = BattleGridManager.Instance.SpatialGrid.FindNearestAvailableEnemy(Position, Archetype.attackRange + 0.8f, TeamId.Defender);
                    if (closerGuard != null && !closerGuard.IsStructure && closerGuard.TryClaimAttackerSlot(AgentId))
                    {
                        _currentTarget.ReleaseAttackerSlot(AgentId);
                        _currentTarget = closerGuard;
                    }
                }
            }

            Vector2 toTarget = _currentTarget.Position - Position;
            float edgeDist = toTarget.magnitude - _currentTarget.BodyRadius;

            if (edgeDist <= Archetype.attackRange)
            {
                EnterAttacking();
                return false;
            }

            Vector2 seekDir = toTarget.sqrMagnitude > 0.001f ? toTarget.normalized : _facingDir;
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
                if (edgeDist > Archetype.attackRange + 0.30f)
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
            if (Archetype.attackClips == null || Archetype.attackClips.Length == 0)
            {
                PerformMeleeImpact();
                _attackCooldownTimer = 1f / Mathf.Max(0.2f, AttacksPerSecond);
                return;
            }

            var clip = Archetype.attackClips[_attackComboIndex % Archetype.attackClips.Length];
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
                onImpact: PerformMeleeImpact,
                forceRestart: true);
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
                }
            }
        }

        private bool TryAcquireTarget()
        {
            TeamId enemyTeam = Team == TeamId.Skeleton ? TeamId.Defender : TeamId.Skeleton;
            var candidate = BattleGridManager.Instance.SpatialGrid.FindNearestAvailableEnemy(
                Position,
                Archetype.aggroRange,
                enemyTeam,
                requireSlot: true);

            if (candidate != null && candidate.TryClaimAttackerSlot(AgentId))
            {
                ReleaseCurrentTarget();
                _currentTarget = candidate;
                return true;
            }
            return false;
        }

        private void ReleaseCurrentTarget()
        {
            if (_currentTarget != null)
            {
                _currentTarget.ReleaseAttackerSlot(AgentId);
                _currentTarget = null;
            }
        }

        private void MoveAlong(Vector2 dir, float speed, float dt)
        {
            if (dir.sqrMagnitude < 0.0004f) return;
            Vector2 prev = Position;
            Vector2 desired = prev + dir * (speed * dt);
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
        }

        private void EnterDying()
        {
            State = UnitState.Dying;
            ReleaseCurrentTarget();
            _attackersOnMe.Clear();
            if (_hpBarRoot != null) _hpBarRoot.gameObject.SetActive(false);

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
