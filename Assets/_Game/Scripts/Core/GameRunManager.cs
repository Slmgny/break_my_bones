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
        SkillTree,
        Victory
    }

    public struct RoundSummary
    {
        public int RoundNumber;
        public bool CastleDestroyed;
        public int BonesEarned;
        public int SoulOrbsEarned;
        public int DamageBonusBones;
        public float TotalDamageDealt;
        public float LowestCastlePercent;
        public int GuardsSlain;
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
        public UnitArchetypeData armoredSkeletonArchetype;
        public UnitArchetypeData greatswordSkeletonArchetype;

        public UnitArchetypeData soldierGuardArchetype;
        public UnitArchetypeData knightGuardArchetype;
        public UnitArchetypeData templarGuardArchetype;

        public Material hitFlashMaterial;

        public GameRunState State { get; private set; } = GameRunState.Title;
        public float CurrentEnergy { get; private set; }
        public float MaxEnergy { get; private set; }
        public int ActiveSkeletonCount => _activeSkeletons.Count;
        public int ActiveGuardCount => _activeGuards.Count;
        public RoundSummary LastRoundSummary { get; private set; }

        private ObjectPool<UnitAgent> _unitPool;
        private ObjectPool<ResourcePickup> _pickupPool;
        private Transform _unitsRoot;
        private Transform _pickupsRoot;

        private readonly List<UnitAgent> _activeSkeletons = new List<UnitAgent>(256);
        private readonly List<UnitAgent> _activeGuards = new List<UnitAgent>(96);
        private readonly List<ResourcePickup> _activePickups = new List<ResourcePickup>(128);

        // Current round accumulators
        private int _roundBonesCollected;
        private int _roundSoulOrbsCollected;
        private float _roundSkeletonDamageDealt;
        private int _roundGuardsSlain;
        private float _roundEndGraceTimer;

        public event Action<GameRunState> StateChanged;
        public event Action EnergyChanged;
        public event Action<CurrencyKind, int> PickupBanked;
        public event Action<string, Color> MilestoneBannerRequested;

        private void Awake()
        {
            Instance = this;
            _unitsRoot = new GameObject("ActiveUnits").transform;
            _unitsRoot.SetParent(transform, false);

            _pickupsRoot = new GameObject("ActivePickups").transform;
            _pickupsRoot.SetParent(transform, false);

            _unitPool = new ObjectPool<UnitAgent>(
                CreatePooledUnit,
                u => u.gameObject.SetActive(true),
                u => u.gameObject.SetActive(false),
                u => { if (u != null) Destroy(u.gameObject); },
                false,
                128,
                512);

            _pickupPool = new ObjectPool<ResourcePickup>(
                CreatePooledPickup,
                p => p.gameObject.SetActive(true),
                p => p.gameObject.SetActive(false),
                p => { if (p != null) Destroy(p.gameObject); },
                false,
                64,
                256);
        }

        private void Start()
        {
            if (CastleController.Instance != null)
            {
                CastleController.Instance.ThresholdBroken += OnCastleThresholdBroken;
                CastleController.Instance.CastleDestroyed += OnCastleDestroyed;
            }

            // Populate atmospheric courtyard garrison on the live Title backdrop!
            PrepareBattlefield();
            EnterTitleState();
        }

        public void EnterTitleState()
        {
            Time.timeScale = 1f;
            PrepareBattlefield();
            TacticalCameraController.Instance?.SetTitleDrift(true);
            TacticalCameraController.Instance?.SetInputLocked(true);
            SetState(GameRunState.Title);
        }

        public void StartNewRound()
        {
            Time.timeScale = 1f;
            PrepareBattlefield();

            var upgrades = UpgradeTreeManager.Instance;
            MaxEnergy = upgrades != null ? upgrades.MaxEnergy : 80f;
            CurrentEnergy = MaxEnergy;
            _roundBonesCollected = 0;
            _roundSoulOrbsCollected = 0;
            _roundSkeletonDamageDealt = 0f;
            _roundGuardsSlain = 0;
            _roundEndGraceTimer = 0f;

            TacticalCameraController.Instance?.SetTitleDrift(false);
            TacticalCameraController.Instance?.SetInputLocked(false);
            TacticalCameraController.Instance?.SetTargetZoom(11.2f);

            EnergyChanged?.Invoke();
            SetState(GameRunState.Playing);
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
                Time.timeScale = 1f;
                TacticalCameraController.Instance?.SetInputLocked(false);
                SetState(GameRunState.Playing);
            }
        }

        public void RetreatAndEndRound()
        {
            if (State != GameRunState.Playing && State != GameRunState.Paused) return;
            Time.timeScale = 1f;
            ConcludeRound(castleDestroyed: false);
        }

        public bool CanAffordSummon()
        {
            float cost = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.SkeletonEnergyCost : 10f;
            return CurrentEnergy + 0.001f >= cost;
        }

        public bool TrySummonSkeletonAt(Vector2 worldPos)
        {
            if (State != GameRunState.Playing) return false;
            var upgrades = UpgradeTreeManager.Instance;
            float cost = upgrades != null ? upgrades.SkeletonEnergyCost : 10f;
            if (CurrentEnergy + 0.001f < cost) return false;

            CurrentEnergy = Mathf.Max(0f, CurrentEnergy - cost);
            EnergyChanged?.Invoke();

            SpawnSingleSkeleton(worldPos, isBonusTwin: false);

            // Keystone: Twin Summon chance!
            if (upgrades != null && upgrades.TwinSummonChance > 0f && UnityEngine.Random.value < upgrades.TwinSummonChance)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle.normalized * 0.42f;
                Vector2 twinPos = BattleGridManager.Instance.IsValidSummonPosition(worldPos + offset) ? worldPos + offset : worldPos;
                SpawnSingleSkeleton(twinPos, isBonusTwin: true);
                VfxPoolManager.Instance?.SpawnFloatingText(twinPos, "Twin Summon!", GamePalette.NecroCyan, 0.85f);
            }

            ProceduralSfx.Instance?.PlaySummon();
            return true;
        }

        private void SpawnSingleSkeleton(Vector2 worldPos, bool isBonusTwin)
        {
            var upgrades = UpgradeTreeManager.Instance;
            UnitArchetypeData chosen = baseSkeletonArchetype;
            float armor = 0f;
            bool isElite = false;

            if (upgrades != null)
            {
                float roll = UnityEngine.Random.value;
                if (greatswordSkeletonArchetype != null && roll < upgrades.GreatswordSkeletonChance)
                {
                    chosen = greatswordSkeletonArchetype;
                    isElite = true;
                }
                else if (armoredSkeletonArchetype != null && roll < upgrades.GreatswordSkeletonChance + upgrades.ArmoredSkeletonChance)
                {
                    chosen = armoredSkeletonArchetype;
                    armor = 0.25f;
                    isElite = true;
                }
            }

            float hpMult = upgrades != null ? upgrades.SkeletonHealthMult : 1f;
            float dmgMult = upgrades != null ? upgrades.SkeletonDamageMult : 1f;
            float atkSpdMult = upgrades != null ? upgrades.SkeletonAttackSpeedMult : 1f;
            float moveMult = upgrades != null ? upgrades.SkeletonMoveSpeedMult : 1f;
            bool canRebirth = upgrades != null && upgrades.UndyingRebirthChance > 0f && UnityEngine.Random.value < upgrades.UndyingRebirthChance;

            var unit = _unitPool.Get();
            unit.Died -= OnUnitDied;
            unit.Died += OnUnitDied;
            unit.Spawn(chosen, worldPos, hitFlashMaterial, hpMult, dmgMult, atkSpdMult, moveMult, armor, canRebirth, playSummonAnim: true);
            _activeSkeletons.Add(unit);

            VfxPoolManager.Instance?.PlaySummonBurst(worldPos, isElite || isBonusTwin);
        }

        public void SpawnDefenderGuard(BattleGridManager.GuardArchetype kind, Vector2 worldPos)
        {
            UnitArchetypeData data = kind switch
            {
                BattleGridManager.GuardArchetype.Knight => knightGuardArchetype != null ? knightGuardArchetype : soldierGuardArchetype,
                BattleGridManager.GuardArchetype.Templar => templarGuardArchetype != null ? templarGuardArchetype : soldierGuardArchetype,
                _ => soldierGuardArchetype
            };
            if (data == null) return;

            var unit = _unitPool.Get();
            unit.Died -= OnUnitDied;
            unit.Died += OnUnitDied;
            float armor = kind == BattleGridManager.GuardArchetype.Templar ? 0.20f : (kind == BattleGridManager.GuardArchetype.Knight ? 0.10f : 0f);
            unit.Spawn(data, worldPos, hitFlashMaterial, armorReduction: armor, playSummonAnim: false);
            _activeGuards.Add(unit);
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

        public void RecordDamageDealt(TeamId attackerTeam, float amount)
        {
            if (attackerTeam == TeamId.Skeleton)
                _roundSkeletonDamageDealt += amount;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (State == GameRunState.Playing || State == GameRunState.Paused)
                    TogglePause();
            }

            if (State != GameRunState.Playing && State != GameRunState.Title)
                return;

            float dt = Time.deltaTime;
            RebuildSpatialGrid();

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

            // Check loss / harvest condition during active run: out of summon energy AND zero living skeletons left!
            if (State == GameRunState.Playing && !CanAffordSummon() && _activeSkeletons.Count == 0 && CastleController.Instance != null && CastleController.Instance.IsAlive)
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

        private void OnCastleThresholdBroken(int percentLabel, int soulOrbs)
        {
            if (State != GameRunState.Playing) return;

            MilestoneBannerRequested?.Invoke(
                $"CASTLE {percentLabel}% BREACHED! +{soulOrbs} SOUL ORBS • ROYAL GUARDS DEPLOYED!",
                GamePalette.SoulViolet);

            // Spawn Royal Reinforcement wave from the 4 castle sides!
            Vector2[] gates =
            {
                new Vector2(0f, -2.5f),
                new Vector2(0f, 2.5f),
                new Vector2(-2.8f, 0f),
                new Vector2(2.8f, 0f)
            };

            int waveStrength = percentLabel == 75 ? 1 : (percentLabel == 50 ? 2 : 3);
            for (int g = 0; g < gates.Length; g++)
            {
                Vector2 basePos = gates[g];
                SpawnDefenderGuard(BattleGridManager.GuardArchetype.Soldier, basePos + UnityEngine.Random.insideUnitCircle * 0.45f);
                if (waveStrength >= 2)
                    SpawnDefenderGuard(BattleGridManager.GuardArchetype.Knight, basePos + UnityEngine.Random.insideUnitCircle * 0.55f);
                if (waveStrength >= 3 && g % 2 == 0)
                    SpawnDefenderGuard(BattleGridManager.GuardArchetype.Templar, basePos + UnityEngine.Random.insideUnitCircle * 0.45f);
            }
        }

        private void OnCastleDestroyed()
        {
            if (State != GameRunState.Playing) return;
            ConcludeRound(castleDestroyed: true);
        }

        private void ConcludeRound(bool castleDestroyed)
        {
            // Bank any uncollected pickups still lying on the courtyard so the player never loses earned drops!
            for (int i = _activePickups.Count - 1; i >= 0; i--)
            {
                var p = _activePickups[i];
                BankPickupImmediate(p);
                _pickupPool.Release(p);
            }
            _activePickups.Clear();

            // Convert total skeleton combat damage into bonus Bones (Roguelite guaranteed forward progress!)
            float bonusMult = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.DamageToBoneBonusMult : 1f;
            int damageBonusBones = Mathf.Max(2, Mathf.RoundToInt((_roundSkeletonDamageDealt / 32f) * bonusMult));
            UpgradeTreeManager.Instance?.AddCurrencies(damageBonusBones, 0, saveImmediately: false);
            _roundBonesCollected += damageBonusBones;

            float castlePct = CastleController.Instance != null ? CastleController.Instance.HealthRatio * 100f : 0f;

            LastRoundSummary = new RoundSummary
            {
                RoundNumber = UpgradeTreeManager.Instance != null ? UpgradeTreeManager.Instance.CurrentRound : 1,
                CastleDestroyed = castleDestroyed,
                BonesEarned = _roundBonesCollected,
                SoulOrbsEarned = _roundSoulOrbsCollected,
                DamageBonusBones = damageBonusBones,
                TotalDamageDealt = _roundSkeletonDamageDealt,
                LowestCastlePercent = castleDestroyed ? 0f : castlePct,
                GuardsSlain = _roundGuardsSlain
            };

            UpgradeTreeManager.Instance?.IncrementRound(castleDestroyed);

            if (!castleDestroyed)
                ProceduralSfx.Instance?.PlayDefeat();

            TacticalCameraController.Instance?.SetInputLocked(true);
            SetState(castleDestroyed ? GameRunState.Victory : GameRunState.SkillTree);
        }

        private void PrepareBattlefield()
        {
            ClearAllActiveEntities();
            BattleGridManager.Instance?.InitializeArena();
            BattleGridManager.Instance?.ResetBarricadesAndRebuild();
            CastleController.Instance?.ResetCastle();

            if (BattleGridManager.Instance != null)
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
            for (int i = _activeSkeletons.Count - 1; i >= 0; i--)
            {
                var u = _activeSkeletons[i];
                u.Died -= OnUnitDied;
                _unitPool.Release(u);
            }
            _activeSkeletons.Clear();

            for (int i = _activeGuards.Count - 1; i >= 0; i--)
            {
                var g = _activeGuards[i];
                g.Died -= OnUnitDied;
                _unitPool.Release(g);
            }
            _activeGuards.Clear();

            for (int i = _activePickups.Count - 1; i >= 0; i--)
            {
                _pickupPool.Release(_activePickups[i]);
            }
            _activePickups.Clear();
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
            _unitPool.Release(unit);
        }

        private void OnPickupCollected(ResourcePickup pickup)
        {
            if (!_activePickups.Remove(pickup)) return;
            BankPickupImmediate(pickup);
            _pickupPool.Release(pickup);
        }

        private void BankPickupImmediate(ResourcePickup pickup)
        {
            if (pickup.Kind == CurrencyKind.Bone)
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

        private void SetState(GameRunState next)
        {
            State = next;
            StateChanged?.Invoke(State);
        }
    }
}
