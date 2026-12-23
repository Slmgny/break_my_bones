using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Pool;

namespace BreakMyBones
{
    public enum GameRunState
    {
        Title,
        Playing,
        Paused,
        RoundSummary,
        SkillTree,
        Victory
    }

    public struct SkeletonCardInfo
    {
        public int Index;
        public string DisplayName;
        public string HotkeyLabel;
        public UnitArchetypeData Archetype;
        public Color AccentColor;
        public float BaseCooldown;
    }

    /// <summary>
    /// Data-driven tier weight curve for a defender archetype so new classes (Priest, Mage, etc.)
    /// can plug directly into the Endless Tier algorithm with unlock, peak, and fade-out tiers.
    /// </summary>
    [Serializable]
    public class DefenderTierCurve
    {
        public BattleGridManager.GuardArchetype archetype;
        public bool isRangedOrSupport;
        public int unlockTier = 1;
        public int peakTier = 1;
        [Tooltip("-1 means this unit never phases out in endless mode.")]
        public int fadeOutTier = -1;
        public float peakWeight = 1f;

        public float EvaluateWeight(int tierNumber)
        {
            if (tierNumber < unlockTier) return 0f;
            if (fadeOutTier > 0 && tierNumber >= fadeOutTier) return 0f;
            if (peakWeight <= 0f) return 0f;

            if (tierNumber <= peakTier)
            {
                if (peakTier <= unlockTier) return peakWeight;
                float t = Mathf.Clamp01((tierNumber - unlockTier) / (float)(peakTier - unlockTier));
                return Mathf.Lerp(0.35f * peakWeight, peakWeight, t);
            }

            if (fadeOutTier > peakTier)
            {
                float t = Mathf.Clamp01((tierNumber - peakTier) / (float)(fadeOutTier - peakTier));
                return Mathf.Lerp(peakWeight, 0f, t);
            }

            return peakWeight;
        }
    }

    public struct UnitRoundStat
    {
        public string UnitId;
        public string DisplayName;
        public int SummonedCount;
        public float DamageDealt;
    }

    public struct RoundSummary
    {
        public int RoundNumber;
        public bool CastleDestroyed;
        public int HighestTierReached;
        public bool IsNewBestTier;
        public float DurationSeconds;
        public int BonesEarned;
        public int SoulOrbsEarned;
        public int DamageBonusBones;
        public float TotalDamageDealt;
        public float LowestCastlePercent;
        public int GuardsSlain;
        public UnitRoundStat[] UnitStats;
    }

    /// <summary>
    /// Single authoritative game-state & round loop owner (Title -> Playing -> SkillTree / Victory).
    /// Pools all UnitAgents & ResourcePickups, updates SpatialHashGrid once per frame, and coordinates castle waves.
    /// </summary>
    public class GameRunManager : MonoBehaviour
    {
        public static GameRunManager Instance { get; private set; }

        [Header("Unit Archetypes")]
        public UnitArchetypeData baseSkeletonArchetype;
        public UnitArchetypeData archerSkeletonArchetype;
        public UnitArchetypeData armoredSkeletonArchetype;
        public UnitArchetypeData greatswordSkeletonArchetype;
        public UnitArchetypeData necromancerSkeletonArchetype;

        public UnitArchetypeData soldierGuardArchetype;
        public UnitArchetypeData archerGuardArchetype;
        public UnitArchetypeData eliteArcherGuardArchetype;
        public UnitArchetypeData knightGuardArchetype;
        public UnitArchetypeData axemanGuardArchetype;
        public UnitArchetypeData templarGuardArchetype;
        public UnitArchetypeData priestGuardArchetype;
        public UnitArchetypeData wizardGuardArchetype;

        public Material hitFlashMaterial;

        [Header("Tiered Flat Arena Progression")]
        public bool useTieredArenaMode = false;
        public bool sandboxMode = false;
        [Range(0f, 1f)] public float tierClearEnergyRefillRatio = 0.25f;
        public int energyPerDefenderKill = 5;
        public float tierKnockbackRadius = 13.5f;
        public float tierKnockbackStepPerTier = 7.5f;

        [Header("Endless Tier Director")]
        public int maxTotalDefenders = 200;
        public int baseTierDefenderCount = 25;
        public float tierDefenderGrowthFactor = 1.60f;
        public float bossTierArmyMultiplier = 1.25f;
        public float reserveBaseDeployPerSec = 5f;
        public float reserveDeployPerTier = 1.6f;
        public float reserveMaxDeployPerSec = 22f;
        public bool enableWarHornPulses = true;
        public float warHornBaseInterval = 22f;
        public float warHornMinInterval = 13f;
        public List<DefenderTierCurve> endlessRosterCurves = new List<DefenderTierCurve>();

        [Header("Summon Cooldowns (Seconds)")]
        public float baseSkeletonCooldown = 0.28f;
        public float archerSkeletonCooldown = 0.65f;
        public float armoredSkeletonCooldown = 1.25f;
        public float greatswordSkeletonCooldown = 2.20f;
        public float necromancerSkeletonCooldown = 3.40f;

        public GameRunState State { get; private set; } = GameRunState.Title;
        public float CurrentEnergy { get; private set; }
        public float MaxEnergy { get; private set; }
        public float SummonCooldownRemaining { get; private set; }
        public float SummonCooldownDuration { get; private set; }
        public bool IsSummonOnCooldown => SummonCooldownRemaining > 0.001f;
        public float SummonCooldownRatio => SummonCooldownDuration > 0.001f ? Mathf.Clamp01(SummonCooldownRemaining / SummonCooldownDuration) : 0f;
        public int ActiveSkeletonCount => _activeSkeletons.Count;
        public int ActiveGuardCount => _activeGuards.Count;
        public int CastleReservesRemaining => _castleReserveQueue.Count;
        public int TotalRemainingDefenders => _activeGuards.Count + _castleReserveQueue.Count;
        public RoundSummary LastRoundSummary { get; private set; }

        private ObjectPool<UnitAgent> _unitPool;
        private ObjectPool<ResourcePickup> _pickupPool;
        private ObjectPool<ProjectileAgent> _projectilePool;
        private ObjectPool<SpellEffectAgent> _spellEffectPool;
        private Transform _unitsRoot;
        private Transform _pickupsRoot;
        private Transform _projectilesRoot;
        private Transform _spellEffectsRoot;

        private readonly List<UnitAgent> _activeSkeletons = new List<UnitAgent>(320);
        private readonly List<UnitAgent> _activeGuards = new List<UnitAgent>(224);
        private readonly List<ResourcePickup> _activePickups = new List<ResourcePickup>(160);
        private readonly List<ProjectileAgent> _activeProjectiles = new List<ProjectileAgent>(128);
        private readonly List<SpellEffectAgent> _activeSpellEffects = new List<SpellEffectAgent>(96);
        private readonly Queue<BattleGridManager.GuardArchetype> _castleReserveQueue = new Queue<BattleGridManager.GuardArchetype>(512);
        private readonly List<UnitAgent> _castleAttackersCache = new List<UnitAgent>(64);
        private readonly Dictionary<ICombatTarget, int> _siegeAttackCounts = new Dictionary<ICombatTarget, int>(256);

        // Bounded, deferred reactions: never spawn or recursively damage from a death callback.
        private struct UpgradeReaction
        {
            public Vector2 Position;
            public float Damage;
            public int Kind; // 0 = skeleton death, 1 = guard death, 2 = secondary blast, 3 = soul chain
            public string ArchetypeId;
            public int PrimaryId;
        }
        private struct CursedZone
        {
            public Vector2 Position;
            public float Expires;
            public SpriteRenderer Visual;
        }
        private readonly Queue<UpgradeReaction> _upgradeReactions = new Queue<UpgradeReaction>(128);
        private float _roundDurationSeconds;
        private bool _roundReachedNewBestTier;
        private readonly Dictionary<string, int> _roundUnitSummoned = new Dictionary<string, int>(8);
        private readonly Dictionary<string, float> _roundUnitDamage = new Dictionary<string, float>(8);
        private readonly List<CursedZone> _cursedZones = new List<CursedZone>(96);
        private readonly Stack<SpriteRenderer> _zoneVisualPool = new Stack<SpriteRenderer>(96);
        private readonly List<UnitAgent> _blastTargets = new List<UnitAgent>(224);
        private readonly List<UnitAgent> _commanders = new List<UnitAgent>(16);
        private int _paidSummons;
        private float _graveFloodUntil;
        public bool GraveFloodActive => RunUpgradeManager.IsActive("grave_flood") && Time.time < _graveFloodUntil;

        private void RebuildCommanderCache()
        {
            _commanders.Clear();
            if (!RunUpgradeManager.IsActive("dark_commander")) return;
            for (int i = 0; i < _activeSkeletons.Count; i++)
                if (_activeSkeletons[i].CommanderAuraActive) _commanders.Add(_activeSkeletons[i]);
        }

        public bool HasCommanderAura(Vector2 pos, int receiverId)
        {
            for (int i = 0; i < _commanders.Count; i++)
            {
                var u = _commanders[i];
                if (u.AgentId != receiverId && u.CommanderAuraActive && (u.Position - pos).sqrMagnitude <= 9f) return true;
            }
            return false;
        }

        public bool IsOnCursedGround(Vector2 pos)
        {
            for (int i = 0; i < _cursedZones.Count; i++)
                if (_cursedZones[i].Expires > Time.time && (_cursedZones[i].Position - pos).sqrMagnitude <= 4f)
                    return true;
            return false;
        }

        private void AddCursedZone(Vector2 pos)
        {
            // Bound sprite count on long endless runs. Overlapping zones never stack.
            if (_cursedZones.Count >= 96) RemoveCursedZone(0);
            SpriteRenderer visual;
            if (_zoneVisualPool.Count > 0) visual = _zoneVisualPool.Pop();
            else
            {
                var go = new GameObject("Cursed Ground");
                go.transform.SetParent(transform, false);
                visual = go.AddComponent<SpriteRenderer>();
                visual.sprite = RuntimeSpriteFactory.ShadowSprite;
                visual.sortingLayerName = "VFX";
                visual.sortingOrder = -10;
                visual.color = new Color(0.44f, 0.16f, 0.68f, 0.26f);
                // ShadowSprite has a 1:0.5 world size before scaling.
                go.transform.localScale = new Vector3(4f, 8f, 1f);
            }
            visual.transform.position = pos;
            visual.gameObject.SetActive(true);
            _cursedZones.Add(new CursedZone { Position = pos, Expires = Time.time + 6f, Visual = visual });
        }

        private void RemoveCursedZone(int index)
        {
            var visual = _cursedZones[index].Visual;
            visual.gameObject.SetActive(false);
            _zoneVisualPool.Push(visual);
            _cursedZones.RemoveAt(index);
        }

        public void QueueSoulChain(UnitAgent primary, float damage)
        {
            if (State != GameRunState.Playing || primary == null || primary.Team != TeamId.Defender ||
                !RunUpgradeManager.IsActive("soul_chain")) return;
            _upgradeReactions.Enqueue(new UpgradeReaction
            {
                Kind = 3, Position = primary.Position, PrimaryId = primary.AgentId, Damage = damage * 0.60f
            });
        }

        private void ProcessUpgradeReactions()
        {
            for (int i = _cursedZones.Count - 1; i >= 0; i--)
                if (_cursedZones[i].Expires <= Time.time) RemoveCursedZone(i);
            // Work budget per frame; pending reactions are retained, not dropped.
            int budget = Mathf.Min(48, _upgradeReactions.Count);
            for (int i = 0; i < budget && _upgradeReactions.Count > 0 && State == GameRunState.Playing; i++)
            {
                var r = _upgradeReactions.Dequeue();
                switch (r.Kind)
                {
                    case 0:
                        if (RunUpgradeManager.IsActive("bone_behemoth"))
                        {
                            UnitAgent nearest = null;
                            float best = float.PositiveInfinity;
                            for (int j = 0; j < _activeSkeletons.Count; j++)
                            {
                                var u = _activeSkeletons[j];
                                float d = (u.Position - r.Position).sqrMagnitude;
                                if (u.CanAbsorbBone && d < best) { nearest = u; best = d; }
                            }
                            nearest?.AbsorbBone();
                        }
                        if (RunUpgradeManager.IsActive("bone_shrapnel"))
                            ApplyShrapnel(r.Position, r.Damage, radius: 2.2f, secondary: false);
                        break;
                    case 1:
                        if (RunUpgradeManager.IsActive("cursed_ground")) AddCursedZone(r.Position);
                        if (RunUpgradeManager.IsActive("call_of_betrayal") && _activeSkeletons.Count < 420 &&
                            UnityEngine.Random.value < 0.35f)
                        {
                            int card = r.ArchetypeId == "guard_knight" || r.ArchetypeId == "guard_templar" ? 2 :
                                r.ArchetypeId == "guard_axeman" ? 3 : 0;
                            SpawnSingleSkeleton(r.Position, card, isBonusTwin: true);
                            VfxPoolManager.Instance?.PlayImpactSparks(r.Position, GamePalette.SoulViolet, 5);
                        }
                        break;
                    case 2: ApplyShrapnel(r.Position, r.Damage, radius: 1.3f, secondary: true); break;
                    case 3: ApplySoulChain(r); break;
                }
            }
        }

        private void ApplyShrapnel(Vector2 pos, float damage, float radius, bool secondary)
        {
            VfxPoolManager.Instance?.PlayImpactSparks(pos, GamePalette.SoulViolet, secondary ? 4 : 8);
            // Snapshot candidates, because a unit can release itself immediately on death.
            _blastTargets.Clear();
            for (int i = 0; i < _activeGuards.Count; i++)
            {
                var g = _activeGuards[i];
                if (g.IsAlive && (g.Position - pos).sqrMagnitude <= radius * radius) _blastTargets.Add(g);
            }
            for (int i = 0; i < _blastTargets.Count; i++)
            {
                var g = _blastTargets[i];
                if (!g.IsAlive) continue;
                Vector2 hitPos = g.Position;
                g.TakeDamage(damage, pos);
                RecordDamageDealt(TeamId.Skeleton, damage);
                if (!secondary && !g.IsAlive)
                    _upgradeReactions.Enqueue(new UpgradeReaction { Kind = 2, Position = hitPos, Damage = damage * 0.50f });
            }
            var bars = BattleGridManager.Instance?.Barricades;
            if (bars == null) return;
            for (int i = 0; i < bars.Count; i++)
            {
                var b = bars[i];
                if (b != null && b.IsAlive && Vector2.Distance(pos, b.Position) <= radius + b.BodyRadius)
                {
                    b.TakeDamage(damage, pos);
                    RecordDamageDealt(TeamId.Skeleton, damage);
                }
            }
        }

        private void ApplySoulChain(UpgradeReaction r)
        {
            Vector2 pos = r.Position;
            int previousId = -1;
            for (int bounce = 0; bounce < 2; bounce++)
            {
                UnitAgent nearest = null;
                float best = 9f;
                for (int i = 0; i < _activeGuards.Count; i++)
                {
                    var g = _activeGuards[i];
                    if (!g.IsAlive || g.AgentId == r.PrimaryId || g.AgentId == previousId) continue;
                    float d = (g.Position - pos).sqrMagnitude;
                    if (d <= best) { best = d; nearest = g; }
                }
                if (nearest == null) break;
                Vector2 hitPos = nearest.Position;
                previousId = nearest.AgentId;
                nearest.ApplySoulCurse();
                nearest.TakeDamage(r.Damage, pos);
                RecordDamageDealt(TeamId.Skeleton, r.Damage);
                VfxPoolManager.Instance?.PlayImpactSparks(hitPos, GamePalette.SoulViolet, 5);
                pos = hitPos;
            }
        }

        private void ClearUpgradeReactions()
        {
            _upgradeReactions.Clear();
            _blastTargets.Clear();
            _commanders.Clear();
            for (int i = _cursedZones.Count - 1; i >= 0; i--) RemoveCursedZone(i);
        }

        private void RebuildSiegePressure()
        {
            _siegeAttackCounts.Clear();
            if (!RunUpgradeManager.IsActive("siege_pressure")) return;
            for (int i = 0; i < _activeSkeletons.Count; i++)
            {
                var target = _activeSkeletons[i].TacticalAttackTarget;
                if (target == null) continue;
                _siegeAttackCounts.TryGetValue(target, out int count);
                _siegeAttackCounts[target] = count + 1;
            }
        }

        public float ApplySiegePressure(ICombatTarget target, float damage)
        {
            return RunUpgradeManager.IsActive("siege_pressure") && target != null && target.Team == TeamId.Defender &&
                _siegeAttackCounts.TryGetValue(target, out int count) && count >= 3 ? damage * 1.30f : damage;
        }

        // Actual death, not pool release: animation duration must not shift the death window.
        public void NotifyBattleDeath(UnitAgent unit)
        {
            if (State != GameRunState.Playing || unit == null) return;
            if (unit.Team == TeamId.Skeleton && RunUpgradeManager.IsActive("last_breath_fury"))
            {
                for (int i = 0; i < _activeSkeletons.Count; i++)
                {
                    var ally = _activeSkeletons[i];
                    if (ally != unit && ally.IsAlive && (ally.Position - unit.Position).sqrMagnitude <= 9f)
                        ally.GrantLastBreath();
                }
            }
            if (unit.Team == TeamId.Skeleton && (RunUpgradeManager.IsActive("bone_shrapnel") || RunUpgradeManager.IsActive("bone_behemoth")))
                _upgradeReactions.Enqueue(new UpgradeReaction { Kind = 0, Position = unit.Position, Damage = unit.MaxHealth * 0.40f });
            if (unit.Team == TeamId.Defender && (RunUpgradeManager.IsActive("call_of_betrayal") || RunUpgradeManager.IsActive("cursed_ground")))
                _upgradeReactions.Enqueue(new UpgradeReaction { Kind = 1, Position = unit.Position, ArchetypeId = unit.Archetype?.unitId });
            if (RunUpgradeManager.Instance != null && RunUpgradeManager.Instance.RegisterBattleDeath())
                VfxPoolManager.Instance?.SpawnFloatingText(unit.Position, "FRENZY!", GamePalette.NecroCyan, 1.1f);
        }
        private float _reserveDeployAccumulator;
        private int _reserveGateCursor;
        private float _castleDefenseAlertTimer;
        private float _castleAlertBroadcastCooldown;

        public bool IsCastleUnderAttack => _castleDefenseAlertTimer > 0f;

        // Current round accumulators
        private int _roundBonesCollected;
        private int _roundSoulOrbsCollected;
        private float _roundSkeletonDamageDealt;
        private int _roundGuardsSlain;
        private float _roundEndGraceTimer;
        private float _warHornTimer;
        private bool _hasPlayerStartedRound;

        public const int SkeletonCardCount = 5;
        public int SelectedCardIndex { get; private set; } = 0;
        public bool IsUpgradeDraftOpen { get; private set; }

        private readonly Queue<int> _pendingDraftTiers = new Queue<int>();
        private Coroutine _draftDelayCoroutine;

        public event Action<GameRunState> StateChanged;
        public event Action EnergyChanged;
        public event Action<int> SelectedCardChanged;
        public event Action<CurrencyKind, int> PickupBanked;
        public event Action<string, Color> MilestoneBannerRequested;
        public event Action<int, bool, List<RunUpgradeDefinition>> UpgradeDraftOpened;
        public event Action UpgradeDraftClosed;

        private void Awake()
        {
            Instance = this;
            _unitsRoot = new GameObject("ActiveUnits").transform;
            _unitsRoot.SetParent(transform, false);

            _pickupsRoot = new GameObject("ActivePickups").transform;
            _pickupsRoot.SetParent(transform, false);

            _projectilesRoot = new GameObject("ActiveProjectiles").transform;
            _projectilesRoot.SetParent(transform, false);

            _spellEffectsRoot = new GameObject("ActiveSpellEffects").transform;
            _spellEffectsRoot.SetParent(transform, false);

            _unitPool = new ObjectPool<UnitAgent>(
                CreatePooledUnit,
                u => { if (u != null) u.gameObject.SetActive(true); },
                u => { if (u != null) u.gameObject.SetActive(false); },
                u => { if (u != null) Destroy(u.gameObject); },
                false,
                160,
                1024);

            EnsureDefaultRosterCurves();

            _pickupPool = new ObjectPool<ResourcePickup>(
                CreatePooledPickup,
                p => { if (p != null) p.gameObject.SetActive(true); },
                p => { if (p != null) p.gameObject.SetActive(false); },
                p => { if (p != null) Destroy(p.gameObject); },
                false,
                64,
                256);

            _projectilePool = new ObjectPool<ProjectileAgent>(
                CreatePooledProjectile,
                pr => { if (pr != null) pr.gameObject.SetActive(true); },
                pr => { if (pr != null) pr.gameObject.SetActive(false); },
                pr => { if (pr != null) Destroy(pr.gameObject); },
                false,
                128,
                512);

            _spellEffectPool = new ObjectPool<SpellEffectAgent>(
                CreatePooledSpellEffect,
                fx => { if (fx != null) fx.gameObject.SetActive(true); },
                fx => { if (fx != null) fx.gameObject.SetActive(false); },
                fx => { if (fx != null) Destroy(fx.gameObject); },
                false,
                64,
                256);

            if (RunUpgradeManager.Instance == null && GetComponent<RunUpgradeManager>() == null)
                gameObject.AddComponent<RunUpgradeManager>();
        }

        private void Start()
        {
            if (CastleController.Instance != null)
            {
                CastleController.Instance.ThresholdBroken += OnCastleThresholdBroken;
                CastleController.Instance.TierCleared += OnCastleTierCleared;
                CastleController.Instance.CastleDamaged += OnCastleDamaged;
                CastleController.Instance.CastleDestroyed += OnCastleDestroyed;
            }

            if (sandboxMode)
            {
                EnterSandboxState();
                return;
            }

            // Populate atmospheric courtyard garrison on the live Title backdrop!
            PrepareBattlefield();
            EnterTitleState();
        }

        public void EnterSandboxState()
        {
            ClearAllActiveEntities();
            BattleGridManager.Instance?.InitializeArena();
            BattleGridManager.Instance?.ResetBarricadesAndRebuild();
            CastleController.Instance?.ResetCastle();

            TacticalCameraController.Instance?.SetTitleDrift(false);
            TacticalCameraController.Instance?.SetInputLocked(false);
            BattleGridManager.Instance?.SyncCameraBounds();
            float startZoom = TacticalCameraController.Instance != null ? TacticalCameraController.Instance.defaultGameplayOrthoSize : 14f;
            TacticalCameraController.Instance?.SetTargetZoom(startZoom);
            SetState(GameRunState.Playing);
        }

        public void SpawnSandboxSkeleton(int cardIndex, Vector2 worldPos, bool applyUpgrades)
        {
            var info = GetCardInfo(cardIndex);
            UnitArchetypeData chosen = info.Archetype != null ? info.Archetype : baseSkeletonArchetype;
            if (chosen == null) return;

            var upgrades = applyUpgrades ? UpgradeTreeManager.Instance : null;
            float hpMult = upgrades != null ? upgrades.GetUnitHealthMult(chosen.unitId) : 1f;
            float dmgMult = upgrades != null ? upgrades.GetUnitDamageMult(chosen.unitId) : 1f;
            float atkSpdMult = upgrades != null ? upgrades.GetUnitAttackSpeedMult(chosen.unitId) : 1f;
            float moveMult = upgrades != null ? upgrades.SkeletonMoveSpeedMult : 1f;
            float armor = cardIndex == 2 ? (upgrades != null ? upgrades.ArmoredCardDamageReduction : 0.25f) : 0f;
            float bonusRange = 0f;
            int bonusMinions = cardIndex == 4 && upgrades != null ? upgrades.LichBonusMinions : 0;

            var unit = _unitPool.Get();
            unit.Died -= OnUnitDied;
            unit.Died += OnUnitDied;
            unit.Spawn(chosen, worldPos, hitFlashMaterial, hpMult, dmgMult, atkSpdMult, moveMult, armor,
                canRebirth: false, playSummonAnim: false, bonusAttackRange: bonusRange, bonusMinionsPerCast: bonusMinions);
            _activeSkeletons.Add(unit);
            VfxPoolManager.Instance?.PlaySummonBurst(worldPos, isElite: cardIndex > 0);
        }

        public void SpawnSandboxGuard(BattleGridManager.GuardArchetype kind, Vector2 worldPos)
        {
            SpawnDefenderGuard(kind, worldPos, enablePatrol: false, patrolRadius: 0f);
            VfxPoolManager.Instance?.PlayImpactSparks(worldPos, GamePalette.AmberGold, 5);
        }

        public void ClearSandboxEntities(TeamId? onlyTeam = null)
        {
            if (onlyTeam == null)
            {
                ClearAllActiveEntities();
                return;
            }

            if (onlyTeam == TeamId.Skeleton)
            {
                for (int i = _activeSkeletons.Count - 1; i >= 0; i--)
                {
                    var u = _activeSkeletons[i];
                    u.Died -= OnUnitDied;
                    u.PrepareForPoolRelease();
                    _unitPool.Release(u);
                }
                _activeSkeletons.Clear();
            }
            else
            {
                for (int i = _activeGuards.Count - 1; i >= 0; i--)
                {
                    var g = _activeGuards[i];
                    g.Died -= OnUnitDied;
                    g.PrepareForPoolRelease();
                    _unitPool.Release(g);
                }
                _activeGuards.Clear();
            }
        }

        public void WoundAllSandboxUnits(float targetHealthRatio = 0.5f)
        {
            targetHealthRatio = Mathf.Clamp(targetHealthRatio, 0.1f, 0.95f);
            for (int i = 0; i < _activeGuards.Count; i++)
            {
                var g = _activeGuards[i];
                if (g == null || !g.IsAlive) continue;
                float targetHp = g.MaxHealth * targetHealthRatio;
                if (g.CurrentHealth > targetHp)
                {
                    float raw = (g.CurrentHealth - targetHp) / Mathf.Max(0.25f, 1f - g.DamageReduction);
                    g.TakeDamage(raw, g.Position);
                }
            }
            for (int i = 0; i < _activeSkeletons.Count; i++)
            {
                var s = _activeSkeletons[i];
                if (s == null || !s.IsAlive) continue;
                float targetHp = s.MaxHealth * targetHealthRatio;
                if (s.CurrentHealth > targetHp)
                {
                    float raw = (s.CurrentHealth - targetHp) / Mathf.Max(0.25f, 1f - s.DamageReduction);
                    s.TakeDamage(raw, s.Position);
                }
            }
        }

        public void SetSandboxCastleEnabled(bool enabled)
        {
            if (CastleController.Instance == null) return;
            CastleController.Instance.gameObject.SetActive(enabled);
            if (enabled)
                CastleController.Instance.ResetCastle();
        }

        public void EnterTitleState()
        {
            CancelUpgradeDraftFlow();
            RunUpgradeManager.Instance?.ResetRunUpgrades();
            Time.timeScale = 1f;
            SummonCooldownRemaining = 0f;
            SummonCooldownDuration = 0f;
            PrepareBattlefield();
            TacticalCameraController.Instance?.SetTitleDrift(true);
            TacticalCameraController.Instance?.SetInputLocked(true);
            SetState(GameRunState.Title);
        }

        public void StartNewRound()
        {
            CancelUpgradeDraftFlow();
            RunUpgradeManager.Instance?.ResetRunUpgrades();
            Time.timeScale = 1f;
            PrepareBattlefield();

            var upgrades = UpgradeTreeManager.Instance;
            MaxEnergy = upgrades != null ? upgrades.MaxEnergy : 150f;
            CurrentEnergy = MaxEnergy;
            _roundBonesCollected = 0;
            _roundSoulOrbsCollected = 0;
            _roundSkeletonDamageDealt = 0f;
            _roundGuardsSlain = 0;
            _roundDurationSeconds = 0f;
            _roundReachedNewBestTier = false;
            _roundUnitSummoned.Clear();
            _roundUnitDamage.Clear();
            _roundEndGraceTimer = 0f;
            _warHornTimer = 0f;
            _hasPlayerStartedRound = false;
            _reserveDeployAccumulator = 0f;
            _reserveGateCursor = 0;
            _castleDefenseAlertTimer = 0f;
            _castleAlertBroadcastCooldown = 0f;
            SummonCooldownRemaining = 0f;
            SummonCooldownDuration = 0f;

            if (useTieredArenaMode && upgrades != null && upgrades.BestTierReached < 1)
                upgrades.RecordTierReached(1);

            TacticalCameraController.Instance?.SetTitleDrift(false);
            TacticalCameraController.Instance?.SetInputLocked(false);
            BattleGridManager.Instance?.SyncCameraBounds();
            float startZoom = TacticalCameraController.Instance != null ? TacticalCameraController.Instance.defaultGameplayOrthoSize : 14f;
            TacticalCameraController.Instance?.SetTargetZoom(startZoom);

            EnsureValidSelectedCard();
            EnergyChanged?.Invoke();
            SetState(GameRunState.Playing);
        }

        public void OpenSkillTreeAfterRound()
        {
            Time.timeScale = 1f;
            TacticalCameraController.Instance?.SetInputLocked(true);
            SetState(GameRunState.SkillTree);
        }

        public void OpenSkillTreeFromTitle()
        {
            Time.timeScale = 1f;
            TacticalCameraController.Instance?.SetTitleDrift(true);
            TacticalCameraController.Instance?.SetInputLocked(true);
            LastRoundSummary = new RoundSummary
            {
                RoundNumber = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.CurrentRound : 1,
                LowestCastlePercent = 100f
            };
            SetState(GameRunState.SkillTree);
        }

        public void ResetAllProgressAndReturnToTitle()
        {
            CancelUpgradeDraftFlow();
            RunUpgradeManager.Instance?.ResetRunUpgrades();
            Time.timeScale = 1f;
            UpgradeTreeManager.Instance?.ResetAllProgress();
            LastRoundSummary = default;
            _roundBonesCollected = 0;
            _roundSoulOrbsCollected = 0;
            _roundSkeletonDamageDealt = 0f;
            _roundGuardsSlain = 0;
            _roundDurationSeconds = 0f;
            _roundReachedNewBestTier = false;
            _roundUnitSummoned.Clear();
            _roundUnitDamage.Clear();
            _roundEndGraceTimer = 0f;
            _warHornTimer = 0f;
            _hasPlayerStartedRound = false;
            _reserveDeployAccumulator = 0f;
            _reserveGateCursor = 0;
            _castleDefenseAlertTimer = 0f;
            _castleAlertBroadcastCooldown = 0f;
            SummonCooldownRemaining = 0f;
            SummonCooldownDuration = 0f;

            MaxEnergy = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.MaxEnergy : 150f;
            CurrentEnergy = MaxEnergy;
            SelectedCardIndex = 0;
            SelectedCardChanged?.Invoke(0);
            EnergyChanged?.Invoke();

            EnterTitleState();
        }

        public void TogglePause()
        {
            if (State == GameRunState.Playing)
            {
                Time.timeScale = 0f;
                TacticalCameraController.Instance?.SetInputLocked(true);
                SetState(GameRunState.Paused);
            }
            else if (State == GameRunState.Paused)
            {
                Time.timeScale = IsUpgradeDraftOpen ? 0.10f : 1f;
                TacticalCameraController.Instance?.SetInputLocked(IsUpgradeDraftOpen);
                SetState(GameRunState.Playing);
            }
        }

        public void RetreatAndEndRound()
        {
            if (State != GameRunState.Playing && State != GameRunState.Paused) return;
            Time.timeScale = 1f;
            ConcludeRound(castleDestroyed: false);
        }

        public SkeletonCardInfo GetCardInfo(int index)
        {
            return index switch
            {
                1 => new SkeletonCardInfo
                {
                    Index = 1,
                    DisplayName = "Archer",
                    HotkeyLabel = "2",
                    Archetype = archerSkeletonArchetype,
                    AccentColor = new Color(0.55f, 0.92f, 0.48f, 1f),
                    BaseCooldown = archerSkeletonCooldown
                },
                2 => new SkeletonCardInfo
                {
                    Index = 2,
                    DisplayName = "Armored",
                    HotkeyLabel = "3",
                    Archetype = armoredSkeletonArchetype,
                    AccentColor = new Color(0.42f, 0.74f, 0.98f, 1f),
                    BaseCooldown = armoredSkeletonCooldown
                },
                3 => new SkeletonCardInfo
                {
                    Index = 3,
                    DisplayName = "Greatsword",
                    HotkeyLabel = "4",
                    Archetype = greatswordSkeletonArchetype,
                    AccentColor = GamePalette.SoulViolet,
                    BaseCooldown = greatswordSkeletonCooldown
                },
                4 => new SkeletonCardInfo
                {
                    Index = 4,
                    DisplayName = "Necromancer",
                    HotkeyLabel = "5",
                    Archetype = necromancerSkeletonArchetype,
                    AccentColor = new Color(0.40f, 0.96f, 0.56f, 1f),
                    BaseCooldown = necromancerSkeletonCooldown
                },
                _ => new SkeletonCardInfo
                {
                    Index = 0,
                    DisplayName = "Skeleton",
                    HotkeyLabel = "1",
                    Archetype = baseSkeletonArchetype,
                    AccentColor = GamePalette.NecroCyan,
                    BaseCooldown = baseSkeletonCooldown
                }
            };
        }

        public bool IsCardUnlocked(int index)
        {
            var upgrades = UpgradeTreeManager.Instance;
            return index switch
            {
                0 => true,
                1 => archerSkeletonArchetype != null && upgrades != null && upgrades.IsArcherCardUnlocked,
                2 => armoredSkeletonArchetype != null && upgrades != null && upgrades.IsArmoredCardUnlocked,
                3 => greatswordSkeletonArchetype != null && upgrades != null && upgrades.IsGreatswordCardUnlocked,
                4 => necromancerSkeletonArchetype != null && upgrades != null && upgrades.IsNecromancerCardUnlocked,
                _ => false
            };
        }

        public float GetCardEnergyCost(int index)
        {
            var upgrades = UpgradeTreeManager.Instance;
            if (upgrades != null) return upgrades.GetCardEnergyCost(index);
            return index switch { 1 => 14f, 2 => 18f, 3 => 26f, 4 => 38f, _ => 10f };
        }

        public float GetCardEffectiveCooldown(int index)
        {
            float baseCd = GetCardInfo(index).BaseCooldown;
            float rateMult = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.SummonRateMultiplier : 1f;
            float runMult = RunUpgradeManager.Instance != null ? RunUpgradeManager.Instance.SummonCooldownMultiplier : 1f;
            return Mathf.Max(0.08f, baseCd / Mathf.Max(0.5f, rateMult) * runMult);
        }

        public bool SelectSkeletonCard(int index)
        {
            if (index < 0 || index >= SkeletonCardCount || !IsCardUnlocked(index))
                return false;

            SelectedCardIndex = index;
            SelectedCardChanged?.Invoke(SelectedCardIndex);
            return true;
        }

        public void EnsureValidSelectedCard()
        {
            if (!IsCardUnlocked(SelectedCardIndex))
            {
                SelectedCardIndex = 0;
                SelectedCardChanged?.Invoke(0);
            }
        }

        public bool CanAffordSelectedCard()
        {
            if (!IsCardUnlocked(SelectedCardIndex)) return false;
            float cost = GetCardEnergyCost(SelectedCardIndex);
            return CurrentEnergy + 0.001f >= cost;
        }

        public bool CanAffordAnyUnlockedCard()
        {
            return CurrentEnergy + 0.001f >= GetCardEnergyCost(0);
        }

        public bool CanAffordSummon()
        {
            return CanAffordSelectedCard();
        }

        public bool TrySummonSkeletonAt(Vector2 worldPos)
        {
            if (State != GameRunState.Playing || IsSummonOnCooldown) return false;
            EnsureValidSelectedCard();

            var upgrades = UpgradeTreeManager.Instance;
            int cardIndex = SelectedCardIndex;
            float cost = GetCardEnergyCost(cardIndex);
            if (CurrentEnergy + 0.001f < cost) return false;

            CurrentEnergy = Mathf.Max(0f, CurrentEnergy - cost);
            EnergyChanged?.Invoke();
            _hasPlayerStartedRound = true;

            SpawnSingleSkeleton(worldPos, cardIndex, isBonusTwin: false);

            // Keystone: Twin Summon chance!
            if (upgrades != null && upgrades.TwinSummonChance > 0f && UnityEngine.Random.value < upgrades.TwinSummonChance)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle.normalized * 0.42f;
                Vector2 twinPos = BattleGridManager.Instance.IsValidSummonPosition(worldPos + offset) ? worldPos + offset : worldPos;
                SpawnSingleSkeleton(twinPos, cardIndex, isBonusTwin: true);
                VfxPoolManager.Instance?.SpawnFloatingText(twinPos, "Twin Summon!", GamePalette.NecroCyan, 0.85f);
            }

            // Run upgrades grant free copies without charging energy or invoking this method again.
            var runUpgrades = RunUpgradeManager.Instance;
            if (cardIndex == 0 && runUpgrades != null && runUpgrades.RegisterBaseSummon())
                SpawnRunBonusCopy(worldPos, 0, "Mass Excavation!");
            if (RunUpgradeManager.IsActive("blood_debt") && UnityEngine.Random.value < 0.40f)
                SpawnRunBonusCopy(worldPos, cardIndex, "Blood Debt!");

            if (RunUpgradeManager.IsActive("grave_flood") && ++_paidSummons % 5 == 0)
            {
                _graveFloodUntil = Time.time + 3f;
                for (int i = 0; i < 4 && _activeSkeletons.Count < 420; i++)
                {
                    Vector2 offset = UnityEngine.Random.insideUnitCircle * 1.1f;
                    var grid = BattleGridManager.Instance;
                    Vector2 pos = grid != null && grid.IsValidSummonPosition(worldPos + offset) ? worldPos + offset : worldPos;
                    SpawnSingleSkeleton(pos, 0, isBonusTwin: true);
                    _activeSkeletons[_activeSkeletons.Count - 1].GrantGraveRunner();
                }
                VfxPoolManager.Instance?.SpawnFloatingText(worldPos, "GRAVE FLOOD!", GamePalette.SoulViolet, 1.1f);
            }

            float cd = GetCardEffectiveCooldown(cardIndex);
            SummonCooldownDuration = cd;
            SummonCooldownRemaining = cd;

            ProceduralSfx.Instance?.PlaySummon();
            return true;
        }

        private void SpawnRunBonusCopy(Vector2 worldPos, int cardIndex, string label)
        {
            if (_activeSkeletons.Count >= 420) return;
            Vector2 offset = UnityEngine.Random.insideUnitCircle.normalized * 0.42f;
            var grid = BattleGridManager.Instance;
            Vector2 pos = grid != null && grid.IsValidSummonPosition(worldPos + offset) ? worldPos + offset : worldPos;
            SpawnSingleSkeleton(pos, cardIndex, isBonusTwin: true);
            VfxPoolManager.Instance?.SpawnFloatingText(pos, label, GamePalette.NecroCyan, 0.85f);
        }

        private void SpawnSingleSkeleton(Vector2 worldPos, int cardIndex, bool isBonusTwin)
        {
            var upgrades = UpgradeTreeManager.Instance;
            var info = GetCardInfo(cardIndex);
            UnitArchetypeData chosen = info.Archetype != null ? info.Archetype : baseSkeletonArchetype;
            float armor = 0f;
            bool isElite = cardIndex > 0;

            float hpMult = upgrades != null ? upgrades.GetUnitHealthMult(chosen.unitId) : 1f;
            float dmgMult = upgrades != null ? upgrades.GetUnitDamageMult(chosen.unitId) : 1f;
            float atkSpdMult = upgrades != null ? upgrades.GetUnitAttackSpeedMult(chosen.unitId) : 1f;
            float moveMult = upgrades != null ? upgrades.SkeletonMoveSpeedMult : 1f;
            float bonusRange = 0f;
            int bonusMinions = 0;

            if (cardIndex == 2 && armoredSkeletonArchetype != null)
            {
                armor = upgrades != null ? upgrades.ArmoredCardDamageReduction : 0.25f;
            }
            else if (cardIndex == 4 && necromancerSkeletonArchetype != null)
            {
                bonusMinions = upgrades != null ? upgrades.LichBonusMinions : 0;
            }

            bool canRebirth = upgrades != null && upgrades.UndyingRebirthChance > 0f && UnityEngine.Random.value < upgrades.UndyingRebirthChance;

            var unit = _unitPool.Get();
            unit.Died -= OnUnitDied;
            unit.Died += OnUnitDied;
            unit.Spawn(chosen, worldPos, hitFlashMaterial, hpMult, dmgMult, atkSpdMult, moveMult, armor, canRebirth, playSummonAnim: true, bonusAttackRange: bonusRange, bonusMinionsPerCast: bonusMinions);
            _activeSkeletons.Add(unit);

            if (!sandboxMode && chosen != null && !string.IsNullOrEmpty(chosen.unitId))
            {
                _roundUnitSummoned.TryGetValue(chosen.unitId, out int prev);
                _roundUnitSummoned[chosen.unitId] = prev + 1;
            }

            VfxPoolManager.Instance?.PlaySummonBurst(worldPos, isElite || isBonusTwin);
        }

        public bool CanSpawnNecromancerMinion()
        {
            return State == GameRunState.Playing && baseSkeletonArchetype != null && _activeSkeletons.Count < 420;
        }

        public void SpawnNecromancerMinions(Vector2 aroundPos, int count)
        {
            if (!CanSpawnNecromancerMinion() || count <= 0) return;
            var grid = BattleGridManager.Instance;
            int allowed = Mathf.Min(count, 420 - _activeSkeletons.Count);
            for (int i = 0; i < allowed; i++)
            {
                float angle = (i / (float)Mathf.Max(1, allowed)) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.35f, 0.35f);
                Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.55f;
                Vector2 spawnPos = (grid != null && grid.IsWalkableWorldPos(aroundPos + offset)) ? aroundPos + offset : aroundPos;
                SpawnSingleSkeleton(spawnPos, cardIndex: 0, isBonusTwin: true);
            }
        }

        public void SpawnSpellEffect(Sprite[] frames, Vector2 worldPos, float fps = 12f, float scale = 1f, Color? tint = null)
        {
            if (_spellEffectPool == null || frames == null || frames.Length == 0) return;
            var fx = _spellEffectPool.Get();
            fx.Play(frames, worldPos, fps, scale, tint ?? Color.white, OnSpellEffectFinished);
            _activeSpellEffects.Add(fx);
        }

        private void OnSpellEffectFinished(SpellEffectAgent fx)
        {
            if (!_activeSpellEffects.Remove(fx)) return;
            _spellEffectPool.Release(fx);
        }

        public void SpawnProjectile(
            Sprite sprite,
            TeamId ownerTeam,
            Vector2 startPos,
            Vector2 targetPos,
            ICombatTarget lockedTarget,
            float damage,
            float speed,
            float arcHeight,
            Sprite[] flightFrames = null,
            float aoeRadius = 0f,
            float slowFactor = 1f,
            float slowDuration = 0f,
            Sprite[] impactEffectFrames = null,
            float impactEffectScale = 1f,
            int maxPierceTargets = 1,
            Color? tint = null,
            UnitAgent source = null,
            bool isArrow = false,
            int remainingRicochets = 0)
        {
            if (_projectilePool == null) return;
            var proj = _projectilePool.Get();
            proj.Launch(sprite, ownerTeam, startPos, targetPos, lockedTarget, damage, speed, arcHeight, OnProjectileFinished,
                flightFrames, aoeRadius, slowFactor, slowDuration, impactEffectFrames, impactEffectScale, maxPierceTargets, tint, source,
                isArrow, remainingRicochets);
            _activeProjectiles.Add(proj);
        }

        public void TrySpawnRicochetArrow(
            Vector2 fromPos,
            UnitAgent primaryTarget,
            float sourceDamage,
            Sprite arrowSprite,
            UnitAgent source,
            int remainingRicochets,
            float slowFactor,
            float slowDuration)
        {
            if (State != GameRunState.Playing || remainingRicochets <= 0 || _projectilePool == null) return;
            int excludeId = primaryTarget != null ? primaryTarget.AgentId : -1;
            UnitAgent nearest = null;
            float bestSqr = 4.8f * 4.8f;
            for (int i = 0; i < _activeGuards.Count; i++)
            {
                var g = _activeGuards[i];
                if (g == null || !g.IsAlive || g.AgentId == excludeId) continue;
                float d = (g.Position - fromPos).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    nearest = g;
                }
            }
            if (nearest == null) return;
            SpawnProjectile(
                arrowSprite,
                TeamId.Skeleton,
                fromPos + Vector2.up * 0.35f,
                nearest.Position + Vector2.up * 0.35f,
                nearest,
                sourceDamage * 0.75f,
                speed: 17f,
                arcHeight: 0.32f,
                slowFactor: slowFactor,
                slowDuration: slowDuration,
                tint: new Color(0.95f, 1f, 0.85f, 1f),
                source: source,
                isArrow: true,
                remainingRicochets: remainingRicochets - 1);
        }

        private void OnProjectileFinished(ProjectileAgent proj)
        {
            if (!_activeProjectiles.Remove(proj)) return;
            _projectilePool.Release(proj);
        }

        public void SpawnDefenderGuard(BattleGridManager.GuardArchetype kind, Vector2 worldPos, bool enablePatrol = false, float patrolRadius = 0f)
        {
            UnitArchetypeData archerFallback = archerGuardArchetype != null ? archerGuardArchetype : soldierGuardArchetype;
            UnitArchetypeData data = kind switch
            {
                BattleGridManager.GuardArchetype.Templar => templarGuardArchetype != null ? templarGuardArchetype : knightGuardArchetype,
                BattleGridManager.GuardArchetype.Axeman => axemanGuardArchetype != null ? axemanGuardArchetype : knightGuardArchetype,
                BattleGridManager.GuardArchetype.Knight => knightGuardArchetype != null ? knightGuardArchetype : archerFallback,
                BattleGridManager.GuardArchetype.EliteArcher => eliteArcherGuardArchetype != null ? eliteArcherGuardArchetype : archerFallback,
                BattleGridManager.GuardArchetype.Priest => priestGuardArchetype != null ? priestGuardArchetype : archerFallback,
                BattleGridManager.GuardArchetype.Wizard => wizardGuardArchetype != null ? wizardGuardArchetype : archerFallback,
                BattleGridManager.GuardArchetype.Archer => archerFallback,
                _ => archerFallback
            };
            if (data == null) return;

            var unit = _unitPool.Get();
            unit.Died -= OnUnitDied;
            unit.Died += OnUnitDied;
            float armor = kind switch
            {
                BattleGridManager.GuardArchetype.Templar => 0.20f,
                BattleGridManager.GuardArchetype.Axeman => 0.12f,
                _ => 0f
            };
            unit.Spawn(data, worldPos, hitFlashMaterial, armorReduction: armor, playSummonAnim: false);
            if (enablePatrol && patrolRadius > 0.5f)
            {
                unit.ConfigurePatrol(worldPos, patrolRadius);
            }
            _activeGuards.Add(unit);

            if (State == GameRunState.Playing && IsCastleUnderAttack)
            {
                bool ranged = data != null && data.isRanged;
                var priority = FindNearestCastleAttacker(worldPos, 0f, preferOpenSlot: !ranged);
                unit.ReceiveCastleDefenseAlert(priority);
            }
        }

        public void SpawnCurrencyDrops(Vector2 worldPos, int boneCount, int soulOrbCount)
        {
            // Group large bone piles into crisp stacks so 40 deaths stay silky smooth
            int boneOrbsToSpawn = Mathf.Min(boneCount, 6);
            int remainingBones = boneCount;
            for (int i = 0; i < boneOrbsToSpawn; i++)
            {
                int share = (i == boneOrbsToSpawn - 1) ? remainingBones : Mathf.Max(1, boneCount / boneOrbsToSpawn);
                remainingBones -= share;
                var p = _pickupPool.Get();
                p.Launch(CurrencyKind.Bone, share, worldPos, OnPickupCollected);
                _activePickups.Add(p);
            }

            for (int i = 0; i < soulOrbCount; i++)
            {
                var p = _pickupPool.Get();
                p.Launch(CurrencyKind.SoulOrb, 1, worldPos, OnPickupCollected);
                _activePickups.Add(p);
            }
        }

        public void SpawnEnergyDrop(Vector2 worldPos, int amount)
        {
            if (amount <= 0 || sandboxMode) return;
            var p = _pickupPool.Get();
            p.Launch(CurrencyKind.Energy, amount, worldPos, OnPickupCollected);
            _activePickups.Add(p);
        }

        public void RecordDamageDealt(TeamId attackerTeam, float amount, string attackerUnitId = null)
        {
            if (attackerTeam != TeamId.Skeleton || amount <= 0f) return;
            _roundSkeletonDamageDealt += amount;
            if (!string.IsNullOrEmpty(attackerUnitId))
            {
                _roundUnitDamage.TryGetValue(attackerUnitId, out float prev);
                _roundUnitDamage[attackerUnitId] = prev + amount;
            }
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (!sandboxMode && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (State == GameRunState.Playing || State == GameRunState.Paused)
                    TogglePause();
            }

            if (State != GameRunState.Playing && State != GameRunState.Title)
                return;

            float dt = Time.deltaTime;
            if (sandboxMode && dt <= 0.00001f)
            {
                RebuildSpatialGrid();
                return;
            }
            if (!sandboxMode && State == GameRunState.Playing)
                _roundDurationSeconds += dt;
            if (State == GameRunState.Playing)
            {
                if (SummonCooldownRemaining > 0f)
                    SummonCooldownRemaining = Mathf.Max(0f, SummonCooldownRemaining - dt);
                if (_castleDefenseAlertTimer > 0f)
                    _castleDefenseAlertTimer = Mathf.Max(0f, _castleDefenseAlertTimer - dt);
                if (_castleAlertBroadcastCooldown > 0f)
                    _castleAlertBroadcastCooldown = Mathf.Max(0f, _castleAlertBroadcastCooldown - dt);
            }
            RebuildSpatialGrid();
            RebuildSiegePressure();
            RebuildCommanderCache();

            // Tick skeletons & guards (iterate backward safely in case death releases mid-tick)
            for (int i = _activeSkeletons.Count - 1; i >= 0; i--)
            {
                if (i < _activeSkeletons.Count)
                    _activeSkeletons[i].TickUnit(dt);
            }

            for (int i = _activeGuards.Count - 1; i >= 0; i--)
            {
                if (i < _activeGuards.Count)
                    _activeGuards[i].TickUnit(dt);
            }

            for (int i = _activePickups.Count - 1; i >= 0; i--)
            {
                if (i < _activePickups.Count)
                    _activePickups[i].TickPickup(dt);
            }

            for (int i = _activeProjectiles.Count - 1; i >= 0; i--)
            {
                if (i < _activeProjectiles.Count)
                    _activeProjectiles[i].TickProjectile(dt);
            }

            for (int i = _activeSpellEffects.Count - 1; i >= 0; i--)
            {
                if (i < _activeSpellEffects.Count)
                    _activeSpellEffects[i].TickEffect(dt);
            }

            if (State == GameRunState.Playing) ProcessUpgradeReactions();

            if (!sandboxMode && State == GameRunState.Playing && useTieredArenaMode && CastleController.Instance != null && CastleController.Instance.IsAlive)
            {
                if (_castleReserveQueue.Count > 0)
                    TickCastleReserves(dt);
                if (enableWarHornPulses && _hasPlayerStartedRound)
                    TickWarHornReinforcements(dt);
            }

            // Check loss / harvest condition during active run: cannot afford even the base skeleton AND zero living skeletons left!
            if (!sandboxMode && State == GameRunState.Playing && !CanAffordAnyUnlockedCard() && _activeSkeletons.Count == 0 && CastleController.Instance != null && CastleController.Instance.IsAlive)
            {
                _roundEndGraceTimer += dt;
                if (_roundEndGraceTimer >= 0.85f)
                {
                    ConcludeRound(castleDestroyed: false);
                }
            }
            else
            {
                _roundEndGraceTimer = 0f;
            }
        }

        private void RebuildSpatialGrid()
        {
            var grid = BattleGridManager.Instance?.SpatialGrid;
            if (grid == null) return;
            grid.Clear();

            for (int i = 0; i < _activeSkeletons.Count; i++)
            {
                var u = _activeSkeletons[i];
                if (u != null && u.IsAlive)
                    grid.Insert(u.AgentId, u.Position, u.BodyRadius, TeamId.Skeleton, u);
            }

            for (int i = 0; i < _activeGuards.Count; i++)
            {
                var g = _activeGuards[i];
                if (g != null && g.IsAlive)
                    grid.Insert(g.AgentId, g.Position, g.BodyRadius, TeamId.Defender, g);
            }

            var barricades = BattleGridManager.Instance.Barricades;
            for (int i = 0; i < barricades.Count; i++)
            {
                var b = barricades[i];
                if (b != null && b.IsAlive)
                    grid.Insert(100000 + i, b.Position, b.BodyRadius, TeamId.Defender, b);
            }
        }

        public UnitAgent FindNearestCastleAttacker(Vector2 fromPos, float maxRange, bool preferOpenSlot)
        {
            float maxRangeSq = maxRange > 0f ? maxRange * maxRange : float.MaxValue;
            UnitAgent bestSlot = null;
            float bestSlotSq = float.MaxValue;
            UnitAgent bestAny = null;
            float bestAnySq = float.MaxValue;

            for (int i = 0; i < _activeSkeletons.Count; i++)
            {
                var sk = _activeSkeletons[i];
                if (sk == null || !sk.IsAlive || !sk.IsAttackingCastle) continue;

                float dSq = (sk.Position - fromPos).sqrMagnitude;
                if (dSq > maxRangeSq) continue;

                if (dSq < bestAnySq)
                {
                    bestAnySq = dSq;
                    bestAny = sk;
                }
                if (preferOpenSlot && sk.HasFreeAttackerSlot && dSq < bestSlotSq)
                {
                    bestSlotSq = dSq;
                    bestSlot = sk;
                }
            }

            return preferOpenSlot && bestSlot != null ? bestSlot : bestAny;
        }

        private void OnCastleDamaged(Vector2 hitFromWorldPos)
        {
            if (State != GameRunState.Playing) return;

            _castleDefenseAlertTimer = 6.5f;
            if (_castleAlertBroadcastCooldown > 0f) return;

            _castleAlertBroadcastCooldown = 0.35f;
            AlertAllGuardsForCastleDefense(hitFromWorldPos);
        }

        private void AlertAllGuardsForCastleDefense(Vector2 hitFromWorldPos)
        {
            _castleAttackersCache.Clear();
            for (int i = 0; i < _activeSkeletons.Count; i++)
            {
                var sk = _activeSkeletons[i];
                if (sk != null && sk.IsAlive && sk.IsAttackingCastle)
                    _castleAttackersCache.Add(sk);
            }

            // Fallback if the triggering arrow's skeleton already fell
            if (_castleAttackersCache.Count == 0)
            {
                UnitAgent fallback = null;
                float bestSq = float.MaxValue;
                for (int i = 0; i < _activeSkeletons.Count; i++)
                {
                    var sk = _activeSkeletons[i];
                    if (sk == null || !sk.IsAlive) continue;
                    float dSq = (sk.Position - hitFromWorldPos).sqrMagnitude;
                    if (dSq < bestSq)
                    {
                        bestSq = dSq;
                        fallback = sk;
                    }
                }
                if (fallback != null)
                    _castleAttackersCache.Add(fallback);
            }

            for (int i = 0; i < _activeGuards.Count; i++)
            {
                var guard = _activeGuards[i];
                if (guard == null || !guard.IsAlive) continue;

                bool preferSlot = guard.Archetype == null || !guard.Archetype.isRanged;
                UnitAgent chosen = PickBestCastleAttackerForGuard(guard.Position, preferSlot);
                guard.ReceiveCastleDefenseAlert(chosen);
            }
        }

        private UnitAgent PickBestCastleAttackerForGuard(Vector2 guardPos, bool preferOpenSlot)
        {
            if (_castleAttackersCache.Count == 0) return null;

            UnitAgent bestSlot = null;
            float bestSlotSq = float.MaxValue;
            UnitAgent bestAny = null;
            float bestAnySq = float.MaxValue;

            for (int i = 0; i < _castleAttackersCache.Count; i++)
            {
                var sk = _castleAttackersCache[i];
                if (sk == null || !sk.IsAlive) continue;

                float dSq = (sk.Position - guardPos).sqrMagnitude;
                if (dSq < bestAnySq)
                {
                    bestAnySq = dSq;
                    bestAny = sk;
                }
                if (preferOpenSlot && sk.HasFreeAttackerSlot && dSq < bestSlotSq)
                {
                    bestSlotSq = dSq;
                    bestSlot = sk;
                }
            }

            return preferOpenSlot && bestSlot != null ? bestSlot : bestAny;
        }

        private void OnCastleThresholdBroken(int percentLabel, int soulOrbs)
        {
            if (State != GameRunState.Playing) return;

            MilestoneBannerRequested?.Invoke(
                $"CASTLE {percentLabel}% BREACHED! • ROYAL GUARDS DEPLOYED!",
                Color.white);

            // Spawn Royal Reinforcement wave from the 4 castle sides matched to current Endless Tier composition;
            // any overflow beyond maxTotalDefenders enters the Castle Reserve Queue so wave strength is never lost.
            int curTierIdx = CastleController.Instance != null ? CastleController.Instance.CurrentTierIndex : 0;
            int curTierNum = CastleController.Instance != null ? CastleController.Instance.CurrentTierNumber : 1;
            int waveStrength = percentLabel == 75 ? 1 : (percentLabel == 50 ? 2 : 3);
            int desiredWave = Mathf.Min(24, 4 + waveStrength * 2 + curTierIdx);
            int room = Mathf.Max(0, maxTotalDefenders - _activeGuards.Count);
            int immediate = Mathf.Min(room, desiredWave);
            int overflow = desiredWave - immediate;

            if (immediate > 0)
            {
                var comp = ComputeCompositionForTier(curTierNum, immediate);
                SpawnGateReinforcementBatch(comp, sparksColor: GamePalette.SoulViolet);
            }
            if (overflow > 0)
            {
                var reserveComp = ComputeCompositionForTier(curTierNum, overflow);
                EnqueueReserveComposition(reserveComp);
            }
        }

        private void TickWarHornReinforcements(float dt)
        {
            var castle = CastleController.Instance;
            int curTierIdx = castle.CurrentTierIndex;
            float interval = Mathf.Max(warHornMinInterval, warHornBaseInterval - curTierIdx * 1.1f);
            _warHornTimer += dt;
            if (_warHornTimer < interval) return;

            _warHornTimer = 0f;
            int desiredPulse = 4 + Mathf.Min(16, curTierIdx * 2 + (castle.IsBossTier ? 4 : 0));
            int room = Mathf.Max(0, maxTotalDefenders - _activeGuards.Count);
            int immediate = Mathf.Min(room, desiredPulse);
            int overflow = desiredPulse - immediate;

            if (immediate > 0)
            {
                var comp = ComputeCompositionForTier(castle.CurrentTierNumber, immediate);
                SpawnGateReinforcementBatch(comp, sparksColor: GamePalette.AmberGold);
            }
            if (overflow > 0)
            {
                var reserveComp = ComputeCompositionForTier(castle.CurrentTierNumber, overflow);
                EnqueueReserveComposition(reserveComp);
            }

            ProceduralSfx.Instance?.PlayWarHorn();
            VfxPoolManager.Instance?.SpawnFloatingText(
                castle.Position + Vector2.up * 2.35f,
                $"WAR HORN! +{desiredPulse} GUARDS!",
                GamePalette.AmberGold,
                1.15f);
        }

        private void TickCastleReserves(float dt)
        {
            if (_activeGuards.Count >= maxTotalDefenders)
            {
                _reserveDeployAccumulator = 0f;
                return;
            }

            int curTierIdx = CastleController.Instance != null ? CastleController.Instance.CurrentTierIndex : 0;
            float deployRate = Mathf.Min(reserveMaxDeployPerSec, reserveBaseDeployPerSec + curTierIdx * reserveDeployPerTier);
            _reserveDeployAccumulator += dt * deployRate;

            int room = Mathf.Max(0, maxTotalDefenders - _activeGuards.Count);
            int toSpawn = Mathf.Min(Mathf.FloorToInt(_reserveDeployAccumulator), room, _castleReserveQueue.Count);
            if (toSpawn <= 0) return;

            _reserveDeployAccumulator -= toSpawn;
            GetCastleGatePositions(out Vector2 g0, out Vector2 g1, out Vector2 g2, out Vector2 g3);

            for (int i = 0; i < toSpawn; i++)
            {
                var kind = _castleReserveQueue.Dequeue();
                Vector2 gateCenter = (_reserveGateCursor % 4) switch
                {
                    0 => g0,
                    1 => g1,
                    2 => g2,
                    _ => g3
                };
                Vector2 pos = gateCenter + UnityEngine.Random.insideUnitCircle * 0.65f;
                SpawnDefenderGuard(kind, pos, enablePatrol: true, patrolRadius: 5.5f);

                if (_reserveGateCursor % 3 == 0)
                    VfxPoolManager.Instance?.PlayImpactSparks(pos, GamePalette.AmberGold, 4);
                _reserveGateCursor++;
            }
        }

        private void EnqueueReserveComposition(Dictionary<BattleGridManager.GuardArchetype, int> comp)
        {
            if (comp == null || comp.Count == 0) return;
            var interleaved = BuildInterleavedGuardOrder(comp);
            for (int i = 0; i < interleaved.Count; i++)
            {
                _castleReserveQueue.Enqueue(interleaved[i]);
            }
        }

        private List<BattleGridManager.GuardArchetype> BuildInterleavedGuardOrder(Dictionary<BattleGridManager.GuardArchetype, int> comp)
        {
            var supportQueue = new List<BattleGridManager.GuardArchetype>();
            var meleeQueue = new List<BattleGridManager.GuardArchetype>();

            EnsureDefaultRosterCurves();
            foreach (var curve in endlessRosterCurves)
            {
                if (!comp.TryGetValue(curve.archetype, out int cnt) || cnt <= 0) continue;
                var targetList = curve.isRangedOrSupport ? supportQueue : meleeQueue;
                for (int i = 0; i < cnt; i++) targetList.Add(curve.archetype);
            }

            int total = supportQueue.Count + meleeQueue.Count;
            var queue = new List<BattleGridManager.GuardArchetype>(total);
            int mIdx = 0, sIdx = 0;
            while (mIdx < meleeQueue.Count || sIdx < supportQueue.Count)
            {
                if (mIdx < meleeQueue.Count) queue.Add(meleeQueue[mIdx++]);
                if (mIdx < meleeQueue.Count) queue.Add(meleeQueue[mIdx++]);
                if (sIdx < supportQueue.Count) queue.Add(supportQueue[sIdx++]);
            }
            return queue;
        }

        private static void GetCastleGatePositions(out Vector2 g0, out Vector2 g1, out Vector2 g2, out Vector2 g3)
        {
            Vector2 castlePos = CastleController.Instance != null ? CastleController.Instance.Position : Vector2.zero;
            float gateOffset = (CastleController.Instance != null ? CastleController.Instance.BodyRadius : 2.2f) + 0.9f;
            g0 = castlePos + new Vector2(0f, -gateOffset);
            g1 = castlePos + new Vector2(0f, gateOffset);
            g2 = castlePos + new Vector2(-gateOffset * 1.1f, 0f);
            g3 = castlePos + new Vector2(gateOffset * 1.1f, 0f);
        }

        private void SpawnGateReinforcementBatch(Dictionary<BattleGridManager.GuardArchetype, int> comp, Color sparksColor)
        {
            GetCastleGatePositions(out Vector2 g0, out Vector2 g1, out Vector2 g2, out Vector2 g3);

            int gIdx = 0;
            foreach (var kv in comp)
            {
                for (int i = 0; i < kv.Value; i++)
                {
                    Vector2 gateCenter = (gIdx % 4) switch
                    {
                        0 => g0,
                        1 => g1,
                        2 => g2,
                        _ => g3
                    };
                    Vector2 basePos = gateCenter + UnityEngine.Random.insideUnitCircle * 0.65f;
                    gIdx++;
                    SpawnDefenderGuard(kv.Key, basePos, enablePatrol: true, patrolRadius: 4.5f);
                    VfxPoolManager.Instance?.PlayImpactSparks(basePos, sparksColor, 4);
                }
            }
        }

        private void OnCastleTierCleared(int clearedTierNumber, int nextTierIndex, int soulOrbsRewarded)
        {
            if (State != GameRunState.Playing) return;

            var castle = CastleController.Instance;
            Vector2 castlePos = castle != null ? castle.Position : Vector2.zero;

            ClearUpgradeReactions();

            // 1. Clear leftover old-tier guards, reserves & projectiles so the next tier spawns its own fresh garrison
            _castleReserveQueue.Clear();
            _reserveDeployAccumulator = 0f;
            _reserveGateCursor = 0;
            _castleDefenseAlertTimer = 0f;
            _castleAlertBroadcastCooldown = 0f;
            for (int i = _activeGuards.Count - 1; i >= 0; i--)
            {
                var g = _activeGuards[i];
                g.Died -= OnUnitDied;
                g.PrepareForPoolRelease();
                _unitPool.Release(g);
            }
            _activeGuards.Clear();

            for (int i = _activeProjectiles.Count - 1; i >= 0; i--)
            {
                _projectilePool.Release(_activeProjectiles[i]);
            }
            _activeProjectiles.Clear();

            for (int i = _activeSpellEffects.Count - 1; i >= 0; i--)
            {
                _spellEffectPool.Release(_activeSpellEffects[i]);
            }
            _activeSpellEffects.Clear();

            // 2. Blast surviving skeletons radially — escalating per tier but capped inside arena bounds
            int tierStep = Mathf.Max(0, clearedTierNumber - 1);
            float rawPush = Mathf.Max(10.0f, tierKnockbackRadius) + tierStep * Mathf.Max(2.0f, tierKnockbackStepPerTier);
            var grid = BattleGridManager.Instance;
            float arenaHalfMin = grid != null ? Mathf.Min(grid.GridWidth, grid.GridHeight) * BattleGridManager.CellSize * 0.5f : 24f;
            float pushDist = Mathf.Min(rawPush, Mathf.Max(28f, arenaHalfMin * 0.90f));
            float minExtraPush = 5.0f + Mathf.Min(15.0f, tierStep * 2.5f);
            float kbDuration = Mathf.Clamp(0.48f + tierStep * 0.08f, 0.45f, 0.85f);
            float trauma = Mathf.Clamp(0.48f + tierStep * 0.10f, 0.45f, 0.90f);

            VfxPoolManager.Instance?.PlayShockwaveRing(castlePos, pushDist * 0.92f, GamePalette.SoulViolet, kbDuration);
            VfxPoolManager.Instance?.PlayShockwaveRing(castlePos, pushDist * 0.60f, GamePalette.AmberGold, kbDuration * 0.78f);
            TacticalCameraController.Instance?.AddTrauma(trauma);

            for (int i = 0; i < _activeSkeletons.Count; i++)
            {
                if (_activeSkeletons[i] != null && _activeSkeletons[i].IsAlive)
                    _activeSkeletons[i].ApplyRadialKnockback(castlePos, pushDist, kbDuration, minExtraPush);
            }

            // 3. Refill a small burst of Energy so the player can reinforce their surviving horde
            if (tierClearEnergyRefillRatio > 0f)
            {
                float refill = MaxEnergy * tierClearEnergyRefillRatio;
                CurrentEnergy = Mathf.Min(MaxEnergy, CurrentEnergy + refill);
                EnergyChanged?.Invoke();
            }

            // 4. Advance Castle to Next Tier, record Best Tier, & Spawn Scaled Defenders!
            _warHornTimer = 0f;
            castle?.ApplyTier(nextTierIndex, playPop: true);
            SpawnTierGarrison(nextTierIndex, castlePos);

            int nextTierNum = nextTierIndex + 1;
            bool newBest = UpgradeTreeManager.Instance != null && UpgradeTreeManager.Instance.RecordTierReached(nextTierNum);
            if (newBest) _roundReachedNewBestTier = true;

            string nextTitle = castle != null ? castle.DisplayTitle : $"TIER {nextTierNum}";
            string bestTag = newBest ? " • NEW BEST!" : "";
            int refillPct = Mathf.RoundToInt(tierClearEnergyRefillRatio * 100f);
            string starLabel = soulOrbsRewarded == 1 ? "STAR" : "STARS";
            string starPart = soulOrbsRewarded > 0 ? $" +{soulOrbsRewarded} {starLabel} •" : "";
            MilestoneBannerRequested?.Invoke(
                $"TIER {clearedTierNumber} RAZED!{starPart} +{refillPct}% ENERGY • {nextTitle}{bestTag}",
                Color.white);

            if (!sandboxMode)
            {
                _pendingDraftTiers.Enqueue(clearedTierNumber);
                if (!IsUpgradeDraftOpen && _draftDelayCoroutine == null)
                {
                    _draftDelayCoroutine = StartCoroutine(OpenUpgradeDraftAfterDelay(0.60f));
                }
            }
        }

        private System.Collections.IEnumerator OpenUpgradeDraftAfterDelay(float delaySeconds)
        {
            yield return new WaitForSecondsRealtime(delaySeconds);
            _draftDelayCoroutine = null;
            if (State == GameRunState.Playing && !IsUpgradeDraftOpen)
                TryOpenNextUpgradeDraft();
        }

        private void TryOpenNextUpgradeDraft()
        {
            while (_pendingDraftTiers.Count > 0)
            {
                int clearedTier = _pendingDraftTiers.Dequeue();
                var mgr = RunUpgradeManager.Instance;
                if (mgr == null) continue;

                var offer = mgr.RollUpgradeOffer(clearedTier, 3);
                if (offer == null || offer.Count == 0) continue;

                bool isBoss = clearedTier > 0 && (clearedTier % 5 == 0);
                IsUpgradeDraftOpen = true;
                Time.timeScale = 0.10f;
                TacticalCameraController.Instance?.SetInputLocked(true);
                UpgradeDraftOpened?.Invoke(clearedTier, isBoss, offer);
                return;
            }

            IsUpgradeDraftOpen = false;
            if (State == GameRunState.Playing)
            {
                Time.timeScale = 1f;
                TacticalCameraController.Instance?.SetInputLocked(false);
            }
            UpgradeDraftClosed?.Invoke();
        }

        public void ConfirmRunUpgradeSelection(RunUpgradeDefinition chosen)
        {
            if (chosen != null)
            {
                RunUpgradeManager.Instance?.SelectUpgrade(chosen);
                // Cards affect both surviving and newly spawned units; preserve HP percentage.
                for (int i = 0; i < _activeSkeletons.Count; i++) _activeSkeletons[i].RefreshRunUpgradeStats();
                for (int i = 0; i < _activeGuards.Count; i++) _activeGuards[i].RefreshRunUpgradeStats();
                EnergyChanged?.Invoke();
                ProceduralSfx.Instance?.PlayUpgrade();
                MilestoneBannerRequested?.Invoke($"UPGRADE SELECTED: {chosen.name.ToUpperInvariant()}", RunUpgradeManager.GetRarityColor(chosen.rarity, chosen.category));
            }

            if (_pendingDraftTiers.Count > 0 && State == GameRunState.Playing)
                TryOpenNextUpgradeDraft();
            else
                CancelUpgradeDraftFlow();
        }

        private void CancelUpgradeDraftFlow()
        {
            if (_draftDelayCoroutine != null)
            {
                StopCoroutine(_draftDelayCoroutine);
                _draftDelayCoroutine = null;
            }
            _pendingDraftTiers.Clear();
            bool wasOpen = IsUpgradeDraftOpen;
            IsUpgradeDraftOpen = false;
            if (State == GameRunState.Playing)
            {
                Time.timeScale = 1f;
                TacticalCameraController.Instance?.SetInputLocked(false);
            }
            if (wasOpen)
                UpgradeDraftClosed?.Invoke();
        }

        public void EnsureDefaultRosterCurves()
        {
            if (endlessRosterCurves != null && endlessRosterCurves.Count > 0) return;

            // Full 7-class Human roster (all classes remain active with distinct roles — none fade out):
            // Melee frontline: Knight (T1+), Axeman (T2+), Templar (T3+)
            // Ranged/Support backline: Castle Archer (T1+), Priest Healer (T3+), Wizard AoE Mage (T4+), Royal Marksman EliteArcher (T5+)
            endlessRosterCurves = new List<DefenderTierCurve>
            {
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.Archer,      isRangedOrSupport = true,  unlockTier = 1, peakTier = 2, fadeOutTier = -1, peakWeight = 0.55f },
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.Knight,      isRangedOrSupport = false, unlockTier = 1, peakTier = 1, fadeOutTier = -1, peakWeight = 0.55f },
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.Axeman,      isRangedOrSupport = false, unlockTier = 2, peakTier = 4, fadeOutTier = -1, peakWeight = 0.80f },
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.Templar,     isRangedOrSupport = false, unlockTier = 3, peakTier = 7, fadeOutTier = -1, peakWeight = 1.00f },
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.Priest,      isRangedOrSupport = true,  unlockTier = 3, peakTier = 7, fadeOutTier = -1, peakWeight = 0.70f },
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.Wizard,      isRangedOrSupport = true,  unlockTier = 4, peakTier = 8, fadeOutTier = -1, peakWeight = 0.75f },
                new DefenderTierCurve { archetype = BattleGridManager.GuardArchetype.EliteArcher, isRangedOrSupport = true,  unlockTier = 5, peakTier = 9, fadeOutTier = -1, peakWeight = 1.00f }
            };
        }

        public Dictionary<BattleGridManager.GuardArchetype, int> ComputeCompositionForTier(int tierNumber, int totalCount)
        {
            EnsureDefaultRosterCurves();
            var result = new Dictionary<BattleGridManager.GuardArchetype, int>();
            if (totalCount <= 0) return result;

            var supportList = new List<(BattleGridManager.GuardArchetype kind, float w)>();
            var meleeList = new List<(BattleGridManager.GuardArchetype kind, float w)>();
            float supportWeightSum = 0f;
            float meleeWeightSum = 0f;

            for (int i = 0; i < endlessRosterCurves.Count; i++)
            {
                var curve = endlessRosterCurves[i];
                float w = curve.EvaluateWeight(tierNumber);
                if (w <= 0.0001f) continue;

                if (curve.isRangedOrSupport)
                {
                    supportList.Add((curve.archetype, w));
                    supportWeightSum += w;
                }
                else
                {
                    meleeList.Add((curve.archetype, w));
                    meleeWeightSum += w;
                }
            }

            int supportCount = 0;
            int meleeCount = 0;
            if (supportWeightSum > 0f && meleeWeightSum > 0f)
            {
                // ~34% ranged/support backline once Priest/Wizard/EliteArcher unlock, ~66% melee frontline
                float supportRatio = tierNumber >= 4 ? 0.34f : 0.30f;
                supportCount = Mathf.Clamp(Mathf.RoundToInt(totalCount * supportRatio), 1, totalCount);
                meleeCount = totalCount - supportCount;
            }
            else if (supportWeightSum > 0f)
            {
                supportCount = totalCount;
            }
            else
            {
                meleeCount = totalCount;
            }

            DistributeByWeights(supportList, supportWeightSum, supportCount, result);
            DistributeByWeights(meleeList, meleeWeightSum, meleeCount, result);
            return result;
        }

        private static void DistributeByWeights(
            List<(BattleGridManager.GuardArchetype kind, float w)> pool,
            float weightSum,
            int count,
            Dictionary<BattleGridManager.GuardArchetype, int> output)
        {
            if (pool.Count == 0 || weightSum <= 0f || count <= 0) return;

            int assigned = 0;
            int bestIdx = 0;
            float bestW = -1f;

            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].w > bestW) { bestW = pool[i].w; bestIdx = i; }
                int c = Mathf.FloorToInt(count * (pool[i].w / weightSum));
                if (c > 0)
                {
                    output[pool[i].kind] = output.TryGetValue(pool[i].kind, out int existing) ? existing + c : c;
                    assigned += c;
                }
            }

            int remainder = count - assigned;
            if (remainder > 0)
            {
                var topKind = pool[bestIdx].kind;
                output[topKind] = output.TryGetValue(topKind, out int existing) ? existing + remainder : remainder;
            }
        }

        public int ComputeTotalArmyForTier(int tierIndex)
        {
            tierIndex = Mathf.Max(0, tierIndex);
            bool isBoss = (tierIndex + 1) % 5 == 0;
            double raw = Math.Max(1, baseTierDefenderCount)
                * Math.Pow(Math.Max(1.05, tierDefenderGrowthFactor), tierIndex)
                * (isBoss ? Math.Max(1.0, bossTierArmyMultiplier) : 1.0);
            return Mathf.Clamp((int)Math.Round(raw), 1, 99999);
        }

        private void SpawnTierGarrison(int tierIndex, Vector2 center)
        {
            var grid = BattleGridManager.Instance;
            if (grid == null) return;

            _castleReserveQueue.Clear();
            _reserveDeployAccumulator = 0f;
            _reserveGateCursor = 0;

            int tierNumber = tierIndex + 1;
            bool isUpgradeWave = tierIndex > 0;
            bool isBoss = tierNumber % 5 == 0;

            // Exponential Defender Army Budget: active battlefield capped at maxTotalDefenders for smooth FPS,
            // with all excess defenders held in _castleReserveQueue and streamed continuously through the gates.
            int totalArmy = ComputeTotalArmyForTier(tierIndex);
            int activeBudget = Mathf.Min(maxTotalDefenders, totalArmy);
            int reserveCount = Mathf.Max(0, totalArmy - activeBudget);

            int centerCount = tierIndex == 0
                ? Mathf.Min(14, activeBudget)
                : Mathf.RoundToInt(activeBudget * (isBoss ? 0.56f : 0.50f));
            int patrolCount = Mathf.Max(0, activeBudget - centerCount);

            var centerComp = ComputeCompositionForTier(tierNumber, centerCount);
            var patrolComp = ComputeCompositionForTier(tierNumber, patrolCount);
            if (reserveCount > 0)
            {
                var reserveComp = ComputeCompositionForTier(tierNumber, reserveCount);
                EnqueueReserveComposition(reserveComp);
            }

            int cArchers  = centerComp.TryGetValue(BattleGridManager.GuardArchetype.Archer, out int ca) ? ca : 0;
            int cTemplars = centerComp.TryGetValue(BattleGridManager.GuardArchetype.Templar, out int ct) ? ct : 0;
            int cAxemen   = centerComp.TryGetValue(BattleGridManager.GuardArchetype.Axeman, out int cx) ? cx : 0;
            int cKnights  = centerComp.TryGetValue(BattleGridManager.GuardArchetype.Knight, out int ck) ? ck : 0;

            float innerR = (CastleController.Instance != null ? CastleController.Instance.BodyRadius : 2.2f) + 1.3f;
            float tierRingBonus = Mathf.Min(10.5f, tierIndex * 1.35f);
            float maxR = Mathf.Min(innerR + 7.2f + tierRingBonus, Mathf.Min(grid.GridWidth, grid.GridHeight) * 0.36f);

            // Archers stand in the protected inner ring behind the melee vanguard
            SpawnGuardRing(BattleGridManager.GuardArchetype.Archer, cArchers, center, innerR, innerR + 2.2f, patrolRadius: 2.0f, playSpawnSparks: isUpgradeWave);
            SpawnGuardRing(BattleGridManager.GuardArchetype.Templar, cTemplars, center, innerR + 1.4f, Mathf.Lerp(innerR + 2.2f, maxR, 0.58f), patrolRadius: 2.4f, playSpawnSparks: isUpgradeWave);
            SpawnGuardRing(BattleGridManager.GuardArchetype.Axeman, cAxemen, center, innerR + 1.8f, Mathf.Lerp(innerR + 2.6f, maxR, 0.80f), patrolRadius: 2.8f, playSpawnSparks: isUpgradeWave);
            SpawnGuardRing(BattleGridManager.GuardArchetype.Knight, cKnights, center, innerR + 2.2f, maxR, patrolRadius: 3.2f, playSpawnSparks: isUpgradeWave);

            // Any future support/melee types added to endlessRosterCurves spawn automatically as well!
            foreach (var kv in centerComp)
            {
                if (kv.Key != BattleGridManager.GuardArchetype.Archer &&
                    kv.Key != BattleGridManager.GuardArchetype.Templar &&
                    kv.Key != BattleGridManager.GuardArchetype.Axeman &&
                    kv.Key != BattleGridManager.GuardArchetype.Knight)
                {
                    SpawnGuardRing(kv.Key, kv.Value, center, innerR + 1.2f, maxR, patrolRadius: 2.5f, playSpawnSparks: isUpgradeWave);
                }
            }

            SpawnMapPatrolSquads(center, maxR + 4.5f, patrolComp, playSpawnSparks: isUpgradeWave);
        }

        private void SpawnGuardRing(BattleGridManager.GuardArchetype kind, int count, Vector2 center, float minR, float maxR, float patrolRadius = 0f, bool playSpawnSparks = false)
        {
            var grid = BattleGridManager.Instance;
            if (count <= 0 || grid == null) return;

            int subRings = count > 28 ? 5 : (count > 16 ? 4 : (count > 8 ? 3 : 2));
            for (int i = 0; i < count; i++)
            {
                float angle = (i / (float)count) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.12f, 0.12f);
                float ringT = subRings > 1 ? (i % subRings) / (float)(subRings - 1) : 0.5f;
                float r = Mathf.Lerp(minR, maxR, Mathf.Clamp01(ringT * 0.85f + UnityEngine.Random.Range(0f, 0.18f)));
                Vector2 candidate = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r;

                Vector2 spawnPos = grid.IsWalkableWorldPos(candidate)
                    ? candidate
                    : center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * minR;

                if (grid.IsWalkableWorldPos(spawnPos))
                {
                    SpawnDefenderGuard(kind, spawnPos, enablePatrol: patrolRadius > 0.5f, patrolRadius: patrolRadius);
                    if (playSpawnSparks && (i % 3 == 0))
                        VfxPoolManager.Instance?.PlayImpactSparks(spawnPos, GamePalette.AmberGold, 4);
                }
            }
        }

        private void SpawnMapPatrolSquads(Vector2 center, float minDistFromCastle, Dictionary<BattleGridManager.GuardArchetype, int> comp, bool playSpawnSparks = false)
        {
            var grid = BattleGridManager.Instance;
            if (grid == null || comp == null || comp.Count == 0) return;

            var queue = BuildInterleavedGuardOrder(comp);
            int total = queue.Count;
            if (total <= 0) return;

            Rect bounds = grid.WorldBounds;
            float edgeMargin = BattleGridManager.SpawnPerimeterThickness + 5.0f;
            float minX = bounds.xMin + edgeMargin;
            float maxX = bounds.xMax - edgeMargin;
            float minY = bounds.yMin + edgeMargin;
            float maxY = bounds.yMax - edgeMargin;
            if (minX >= maxX || minY >= maxY) return;

            // Larger squads on higher tiers (3 -> 4 guards per squad) for dramatic reinforcements
            int squadSize = total >= 40 ? 4 : 3;
            int squadCount = Mathf.Max(1, Mathf.CeilToInt(total / (float)squadSize));
            float patrolRadius = Mathf.Clamp(Mathf.Min(maxX - minX, maxY - minY) * 0.16f, 6.5f, 11.5f);

            int cursor = 0;
            for (int s = 0; s < squadCount && cursor < queue.Count; s++)
            {
                // Distribute squads around the arena in concentric elliptical rings with slight organic jitter
                float baseAngle = (s / (float)squadCount) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.22f, 0.22f);
                float ringFactor = (s % 2 == 0) ? UnityEngine.Random.Range(0.42f, 0.65f) : UnityEngine.Random.Range(0.68f, 0.90f);

                float halfW = (maxX - minX) * 0.5f;
                float halfH = (maxY - minY) * 0.5f;
                Vector2 anchor = bounds.center + new Vector2(
                    Mathf.Cos(baseAngle) * halfW * ringFactor,
                    Mathf.Sin(baseAngle) * halfH * ringFactor);

                // Push outside castle core defense ring if too close
                Vector2 fromCastle = anchor - center;
                if (fromCastle.magnitude < minDistFromCastle)
                {
                    Vector2 pushDir = fromCastle.sqrMagnitude > 0.01f ? fromCastle.normalized : new Vector2(Mathf.Cos(baseAngle), Mathf.Sin(baseAngle));
                    anchor = center + pushDir * minDistFromCastle;
                }

                anchor.x = Mathf.Clamp(anchor.x, minX, maxX);
                anchor.y = Mathf.Clamp(anchor.y, minY, maxY);

                // Validate anchor is walkable and outside spawn zone
                if (!grid.IsWalkableWorldPos(anchor) || grid.IsValidSummonPosition(anchor))
                {
                    bool found = false;
                    for (int attempt = 0; attempt < 12; attempt++)
                    {
                        Vector2 test = new Vector2(UnityEngine.Random.Range(minX, maxX), UnityEngine.Random.Range(minY, maxY));
                        if (Vector2.Distance(test, center) >= minDistFromCastle && grid.IsWalkableWorldPos(test) && !grid.IsValidSummonPosition(test))
                        {
                            anchor = test;
                            found = true;
                            break;
                        }
                    }
                    if (!found) continue;
                }

                int members = Mathf.Min(squadSize, queue.Count - cursor);
                for (int m = 0; m < members; m++)
                {
                    var kind = queue[cursor++];
                    float mAngle = (m / (float)members) * Mathf.PI * 2f;
                    Vector2 pos = anchor + new Vector2(Mathf.Cos(mAngle), Mathf.Sin(mAngle)) * 1.25f;
                    if (!grid.IsWalkableWorldPos(pos)) pos = anchor;

                    SpawnDefenderGuard(kind, pos, enablePatrol: true, patrolRadius: patrolRadius);
                }

                if (playSpawnSparks)
                    VfxPoolManager.Instance?.PlayImpactSparks(anchor, GamePalette.BloodCrimson, 5);
            }
        }

        private void OnCastleDestroyed()
        {
            if (State != GameRunState.Playing) return;
            ConcludeRound(castleDestroyed: true);
        }

        private void ConcludeRound(bool castleDestroyed)
        {
            CancelUpgradeDraftFlow();
            Time.timeScale = 1f;
            // Bank any uncollected pickups still lying on the courtyard so the player never loses earned drops!
            for (int i = _activePickups.Count - 1; i >= 0; i--)
            {
                var p = _activePickups[i];
                if (p.Kind != CurrencyKind.Energy)
                    BankPickupImmediate(p);
                _pickupPool.Release(p);
            }
            _activePickups.Clear();

            int damageBonusBones = 0;

            float castlePct = CastleController.Instance != null ? CastleController.Instance.HealthRatio * 100f : 0f;

            int reachedTier = CastleController.Instance != null ? CastleController.Instance.CurrentTierNumber : 1;
            if (useTieredArenaMode && UpgradeTreeManager.Instance != null && UpgradeTreeManager.Instance.RecordTierReached(reachedTier))
                _roundReachedNewBestTier = true;

            LastRoundSummary = new RoundSummary
            {
                RoundNumber = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.CurrentRound : 1,
                CastleDestroyed = castleDestroyed,
                HighestTierReached = reachedTier,
                IsNewBestTier = _roundReachedNewBestTier,
                DurationSeconds = _roundDurationSeconds,
                BonesEarned = _roundBonesCollected,
                SoulOrbsEarned = _roundSoulOrbsCollected,
                DamageBonusBones = damageBonusBones,
                TotalDamageDealt = _roundSkeletonDamageDealt,
                LowestCastlePercent = castleDestroyed ? 0f : castlePct,
                GuardsSlain = _roundGuardsSlain,
                UnitStats = BuildUnitRoundStats()
            };

            UpgradeTreeManager.Instance?.IncrementRound(castleDestroyed);

            if (!castleDestroyed)
                ProceduralSfx.Instance?.PlayDefeat();

            TacticalCameraController.Instance?.SetInputLocked(true);
            SetState(castleDestroyed ? GameRunState.Victory : GameRunState.RoundSummary);
        }

        private UnitRoundStat[] BuildUnitRoundStats()
        {
            var stats = new List<UnitRoundStat>(SkeletonCardCount);
            for (int i = 0; i < SkeletonCardCount; i++)
            {
                var info = GetCardInfo(i);
                string uid = info.Archetype != null ? info.Archetype.unitId : null;
                if (string.IsNullOrEmpty(uid)) continue;
                _roundUnitSummoned.TryGetValue(uid, out int summoned);
                _roundUnitDamage.TryGetValue(uid, out float dmg);
                if (summoned <= 0 && dmg <= 0.1f) continue;

                stats.Add(new UnitRoundStat
                {
                    UnitId = uid,
                    DisplayName = info.DisplayName,
                    SummonedCount = summoned,
                    DamageDealt = dmg
                });
            }

            stats.Sort((a, b) =>
            {
                int cmp = b.DamageDealt.CompareTo(a.DamageDealt);
                return cmp != 0 ? cmp : b.SummonedCount.CompareTo(a.SummonedCount);
            });
            return stats.ToArray();
        }

        private void PrepareBattlefield()
        {
            ClearAllActiveEntities();
            BattleGridManager.Instance?.InitializeArena();
            BattleGridManager.Instance?.ResetBarricadesAndRebuild();
            CastleController.Instance?.ResetCastle();

            if (useTieredArenaMode)
            {
                Vector2 castlePos = CastleController.Instance != null ? CastleController.Instance.Position : Vector2.zero;
                SpawnTierGarrison(0, castlePos);
            }
            else if (BattleGridManager.Instance != null)
            {
                var spawns = BattleGridManager.Instance.InitialGuardSpawns;
                for (int i = 0; i < spawns.Count; i++)
                {
                    SpawnDefenderGuard(spawns[i].Archetype, spawns[i].Position);
                }
            }
        }

        private void ClearAllActiveEntities()
        {
            ClearUpgradeReactions();
            _paidSummons = 0;
            _graveFloodUntil = 0f;
            _castleReserveQueue.Clear();
            _reserveDeployAccumulator = 0f;
            _reserveGateCursor = 0;
            _castleDefenseAlertTimer = 0f;
            _castleAlertBroadcastCooldown = 0f;
            _castleAttackersCache.Clear();
            _siegeAttackCounts.Clear();

            for (int i = _activeSkeletons.Count - 1; i >= 0; i--)
            {
                var u = _activeSkeletons[i];
                u.Died -= OnUnitDied;
                u.PrepareForPoolRelease();
                _unitPool.Release(u);
            }
            _activeSkeletons.Clear();

            for (int i = _activeGuards.Count - 1; i >= 0; i--)
            {
                var g = _activeGuards[i];
                g.Died -= OnUnitDied;
                g.PrepareForPoolRelease();
                _unitPool.Release(g);
            }
            _activeGuards.Clear();

            for (int i = _activePickups.Count - 1; i >= 0; i--)
            {
                _pickupPool.Release(_activePickups[i]);
            }
            _activePickups.Clear();

            for (int i = _activeProjectiles.Count - 1; i >= 0; i--)
            {
                _projectilePool.Release(_activeProjectiles[i]);
            }
            _activeProjectiles.Clear();

            for (int i = _activeSpellEffects.Count - 1; i >= 0; i--)
            {
                _spellEffectPool.Release(_activeSpellEffects[i]);
            }
            _activeSpellEffects.Clear();
        }

        private void OnUnitDied(UnitAgent unit)
        {
            unit.Died -= OnUnitDied;
            if (unit.Team == TeamId.Skeleton)
            {
                _activeSkeletons.Remove(unit);
            }
            else
            {
                _activeGuards.Remove(unit);
                _roundGuardsSlain++;
            }
            unit.PrepareForPoolRelease();
            _unitPool.Release(unit);
        }

        private void OnPickupCollected(ResourcePickup pickup)
        {
            if (!_activePickups.Remove(pickup)) return;
            if (!pickup.WasExpired)
                BankPickupImmediate(pickup);
            _pickupPool.Release(pickup);
        }

        private void BankPickupImmediate(ResourcePickup pickup)
        {
            if (sandboxMode) return;
            if (pickup.Kind == CurrencyKind.Energy)
            {
                CurrentEnergy = Mathf.Min(MaxEnergy, CurrentEnergy + pickup.Amount);
                EnergyChanged?.Invoke();
                ProceduralSfx.Instance?.PlayBonePickup();
            }
            else if (pickup.Kind == CurrencyKind.Bone)
            {
                _roundBonesCollected += pickup.Amount;
                UpgradeTreeManager.Instance?.AddCurrencies(pickup.Amount, 0);
                ProceduralSfx.Instance?.PlayBonePickup();
            }
            else
            {
                _roundSoulOrbsCollected += pickup.Amount;
                UpgradeTreeManager.Instance?.AddCurrencies(0, pickup.Amount);
                ProceduralSfx.Instance?.PlaySoulMilestone();
            }
            PickupBanked?.Invoke(pickup.Kind, pickup.Amount);
        }

        private UnitAgent CreatePooledUnit()
        {
            var go = new GameObject("PooledUnit");
            go.transform.SetParent(_unitsRoot, false);
            return go.AddComponent<UnitAgent>();
        }

        private ResourcePickup CreatePooledPickup()
        {
            var go = new GameObject("PooledPickup");
            go.transform.SetParent(_pickupsRoot, false);
            return go.AddComponent<ResourcePickup>();
        }

        private ProjectileAgent CreatePooledProjectile()
        {
            var go = new GameObject("PooledProjectile");
            go.transform.SetParent(_projectilesRoot, false);
            return go.AddComponent<ProjectileAgent>();
        }

        private SpellEffectAgent CreatePooledSpellEffect()
        {
            var go = new GameObject("PooledSpellEffect");
            go.transform.SetParent(_spellEffectsRoot, false);
            return go.AddComponent<SpellEffectAgent>();
        }

        private void SetState(GameRunState next)
        {
            State = next;
            StateChanged?.Invoke(State);
        }
    }
}
