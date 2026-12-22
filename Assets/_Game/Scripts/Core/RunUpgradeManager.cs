using System;
using System.Collections.Generic;
using UnityEngine;

namespace BreakMyBones
{
    [Serializable]
    public class RunUpgradeDefinition
    {
        public string id;
        public string name;
        public string category;
        public string rarity;
        public string[] tags;
        public string targetUnitId;
        public string condition;
        public string effect;
        public string cost;

        public string DisplayCategory => category switch
        {
            "UnitSpecialization" => "UNIT SPECIALIZATION",
            _ => string.IsNullOrEmpty(category) ? "UPGRADE" : category.ToUpperInvariant()
        };

        public string DisplayTargetUnit => targetUnitId switch
        {
            "skeleton_base" => "Base Skeleton",
            "skeleton_archer" => "Skeleton Archer",
            "skeleton_armored" => "Armored Skeleton",
            "skeleton_greatsword" => "Greatsword Skeleton",
            "skeleton_necromancer" => "Dark Necromancer",
            _ => targetUnitId
        };
    }

    [Serializable]
    internal class RunUpgradeDatabaseWrapper
    {
        public List<RunUpgradeDefinition> upgrades = new List<RunUpgradeDefinition>();
    }

    /// <summary>
    /// Loads the editable JSON Run Upgrades database from Resources/RunUpgradesDatabase.json,
    /// manages per-run selected upgrades (reset every new siege), and rolls weighted non-repeating 3-card drafts.
    /// </summary>
    public class RunUpgradeManager : MonoBehaviour
    {
        public static RunUpgradeManager Instance { get; private set; }

        private readonly List<RunUpgradeDefinition> _allUpgrades = new List<RunUpgradeDefinition>();
        private readonly List<RunUpgradeDefinition> _activeUpgrades = new List<RunUpgradeDefinition>();
        private readonly HashSet<string> _activeIds = new HashSet<string>();

        public IReadOnlyList<RunUpgradeDefinition> AllUpgrades => _allUpgrades;
        public IReadOnlyList<RunUpgradeDefinition> ActiveUpgrades => _activeUpgrades;
        public int ActiveUpgradeCount => _activeUpgrades.Count;

        public event Action ActiveUpgradesChanged;

        // Only offer cards whose gameplay effects are implemented.
        private static readonly HashSet<string> ImplementedIds = new HashSet<string>
        {
            "fragile_tide", "heavy_bones", "glass_bow", "rotting_fury", "blood_debt", "bloody_siege",
            "mass_excavation", "siege_shield", "barbed_bone_arrow", "reaping_cleave",
            "bone_swarm", "castle_shadow", "shot_from_the_shadows", "last_breath_fury",
            "siege_pressure", "rhythm_of_slaughter",
            "cursed_splinter", "dark_commander", "bone_shrapnel", "call_of_betrayal",
            "grave_flood", "bone_behemoth", "soul_chain", "cursed_ground"
        };

        private int _baseSummonCount;

        // Four most recent actual deaths after choosing Rhythm of Slaughter.
        // Scaled game time keeps the four-second window paused when gameplay is paused.
        private readonly Queue<float> _recentDeaths = new Queue<float>(4);
        public bool IsFrenzyActive => HasUpgrade("rhythm_of_slaughter") &&
            _recentDeaths.Count == 4 && Time.time - _recentDeaths.Peek() <= 4f;

        public bool RegisterBattleDeath()
        {
            if (!HasUpgrade("rhythm_of_slaughter")) return false;
            bool wasActive = IsFrenzyActive;
            if (_recentDeaths.Count == 4) _recentDeaths.Dequeue();
            _recentDeaths.Enqueue(Time.time);
            return !wasActive && IsFrenzyActive;
        }

        // In this radial arena the castle is central; the inner half of each
        // map axis defines the castle-side zone rather than an arbitrary left/right half.
        public static bool IsInCastleSide(Vector2 pos)
        {
            var grid = BattleGridManager.Instance;
            var castle = CastleController.Instance;
            if (grid == null || castle == null || !castle.IsAlive) return false;
            Rect bounds = grid.WorldBounds;
            Vector2 delta = pos - castle.Position;
            float extentX = delta.x < 0f ? castle.Position.x - bounds.xMin : bounds.xMax - castle.Position.x;
            float extentY = delta.y < 0f ? castle.Position.y - bounds.yMin : bounds.yMax - castle.Position.y;
            return Mathf.Abs(delta.x) <= Mathf.Max(0f, extentX) * 0.5f &&
                   Mathf.Abs(delta.y) <= Mathf.Max(0f, extentY) * 0.5f;
        }

        public static bool IsActive(string id) => Instance != null && Instance.HasUpgrade(id);

        public float SummonCooldownMultiplier =>
            (HasUpgrade("fragile_tide") ? 0.70f : 1f) *
            (HasUpgrade("blood_debt") ? 1.25f : 1f) *
            (IsFrenzyActive ? 0.80f : 1f);

        // Only successful paid Base Skeleton summons count; bonus copies never recurse.
        public bool RegisterBaseSummon()
        {
            if (!HasUpgrade("mass_excavation")) return false;
            _baseSummonCount++;
            return _baseSummonCount % 3 == 0;
        }

        public void GetStatMultipliers(UnitArchetypeData unit, out float hp, out float damage,
            out float attackSpeed, out float movement, out float range)
        {
            hp = damage = attackSpeed = movement = range = 1f;
            if (unit == null) return;
            if (unit.team == TeamId.Defender)
            {
                if (HasUpgrade("bloody_siege")) { damage *= 1.40f; attackSpeed *= 1.20f; }
                return;
            }

            if (HasUpgrade("fragile_tide")) hp *= 0.75f;
            if (HasUpgrade("heavy_bones") && !unit.isRanged)
            {
                hp *= 1.45f; damage *= 1.25f; movement *= 0.80f;
            }
            if (HasUpgrade("glass_bow") && unit.isRanged)
            {
                attackSpeed *= 1.40f; range *= 1.20f;
            }
            if (HasUpgrade("rotting_fury")) { damage *= 1.50f; movement *= 1.25f; }
            if (HasUpgrade("bloody_siege")) { damage *= 1.65f; attackSpeed *= 1.30f; movement *= 1.20f; }
            if (unit.unitId == "skeleton_base" && HasUpgrade("mass_excavation")) movement *= 1.20f;
            if (unit.unitId == "skeleton_archer" && HasUpgrade("barbed_bone_arrow")) range *= 1.20f;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            ReloadDatabase();
        }

        public void ReloadDatabase()
        {
            _allUpgrades.Clear();
            TextAsset asset = Resources.Load<TextAsset>("RunUpgradesDatabase");
            if (asset == null || string.IsNullOrEmpty(asset.text))
            {
                Debug.LogWarning("[RunUpgradeManager] Resources/RunUpgradesDatabase.json not found or empty.");
                return;
            }

            var wrapper = JsonUtility.FromJson<RunUpgradeDatabaseWrapper>(asset.text);
            if (wrapper?.upgrades != null)
            {
                for (int i = 0; i < wrapper.upgrades.Count; i++)
                {
                    var def = wrapper.upgrades[i];
                    if (def != null && !string.IsNullOrEmpty(def.id))
                        _allUpgrades.Add(def);
                }
            }
        }

        public bool HasUpgrade(string id)
        {
            return !string.IsNullOrEmpty(id) && _activeIds.Contains(id);
        }

        public void ResetRunUpgrades()
        {
            _baseSummonCount = 0;
            _recentDeaths.Clear();
            if (_activeUpgrades.Count == 0 && _activeIds.Count == 0)
                return;

            _activeUpgrades.Clear();
            _activeIds.Clear();
            ActiveUpgradesChanged?.Invoke();
        }

        public void SelectUpgrade(RunUpgradeDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.id) || !ImplementedIds.Contains(def.id) || _activeIds.Contains(def.id))
                return;

            _activeIds.Add(def.id);
            _activeUpgrades.Add(def);
            ActiveUpgradesChanged?.Invoke();
        }

        public List<RunUpgradeDefinition> RollUpgradeOffer(int clearedTierNumber, int count = 3)
        {
            if (_allUpgrades.Count == 0) ReloadDatabase();

            var offer = new List<RunUpgradeDefinition>(count);
            bool isUniqueTier = clearedTierNumber > 0 && (clearedTierNumber % 5 == 0);

            if (isUniqueTier)
            {
                var uniquePool = CollectEligibleUpgrades(uniqueOnly: true);
                PickRandomDistinct(uniquePool, count, offer);

                // Safe fallback if all 6 Unique upgrades were already claimed earlier in a long endless run
                if (offer.Count < count)
                {
                    var fallbackPool = CollectEligibleUpgrades(uniqueOnly: false);
                    for (int i = fallbackPool.Count - 1; i >= 0; i--)
                    {
                        if (offer.Contains(fallbackPool[i]))
                            fallbackPool.RemoveAt(i);
                    }
                    PickWeightedByRarity(fallbackPool, clearedTierNumber, count - offer.Count, offer);
                }
                return offer;
            }

            var normalPool = CollectEligibleUpgrades(uniqueOnly: false);
            PickWeightedByRarity(normalPool, clearedTierNumber, count, offer);
            return offer;
        }

        private List<RunUpgradeDefinition> CollectEligibleUpgrades(bool uniqueOnly)
        {
            var pool = new List<RunUpgradeDefinition>();
            for (int i = 0; i < _allUpgrades.Count; i++)
            {
                var def = _allUpgrades[i];
                if (!ImplementedIds.Contains(def.id) || _activeIds.Contains(def.id)) continue;

                bool isUnique = string.Equals(def.category, "Unique", StringComparison.OrdinalIgnoreCase);
                if (uniqueOnly != isUnique) continue;

                if (string.Equals(def.category, "UnitSpecialization", StringComparison.OrdinalIgnoreCase) &&
                    !IsTargetUnitUnlocked(def.targetUnitId))
                {
                    continue;
                }

                pool.Add(def);
            }
            return pool;
        }

        private static bool IsTargetUnitUnlocked(string targetUnitId)
        {
            if (string.IsNullOrEmpty(targetUnitId) || string.Equals(targetUnitId, "skeleton_base", StringComparison.OrdinalIgnoreCase))
                return true;

            var tree = UpgradeTreeManager.Instance;
            if (tree == null) return false;

            return targetUnitId switch
            {
                "skeleton_archer" => tree.IsArcherCardUnlocked,
                "skeleton_armored" => tree.IsArmoredCardUnlocked,
                "skeleton_greatsword" => tree.IsGreatswordCardUnlocked,
                "skeleton_necromancer" => tree.IsNecromancerCardUnlocked,
                _ => true
            };
        }

        private static void PickRandomDistinct(List<RunUpgradeDefinition> pool, int count, List<RunUpgradeDefinition> output)
        {
            for (int i = 0; i < count && pool.Count > 0; i++)
            {
                int idx = UnityEngine.Random.Range(0, pool.Count);
                output.Add(pool[idx]);
                pool.RemoveAt(idx);
            }
        }

        private static void PickWeightedByRarity(List<RunUpgradeDefinition> pool, int clearedTierNumber, int count, List<RunUpgradeDefinition> output)
        {
            var commons = new List<RunUpgradeDefinition>();
            var rares = new List<RunUpgradeDefinition>();
            var epics = new List<RunUpgradeDefinition>();

            for (int i = 0; i < pool.Count; i++)
            {
                var def = pool[i];
                if (string.Equals(def.rarity, "Epic", StringComparison.OrdinalIgnoreCase))
                    epics.Add(def);
                else if (string.Equals(def.rarity, "Rare", StringComparison.OrdinalIgnoreCase))
                    rares.Add(def);
                else
                    commons.Add(def);
            }

            float t = Mathf.Clamp01((Mathf.Max(1, clearedTierNumber) - 1) / 7f);
            float wCommon = Mathf.Lerp(0.70f, 0.40f, t);
            float wRare = Mathf.Lerp(0.25f, 0.40f, t);
            float wEpic = Mathf.Lerp(0.05f, 0.20f, t);

            for (int i = 0; i < count; i++)
            {
                float cW = commons.Count > 0 ? wCommon : 0f;
                float rW = rares.Count > 0 ? wRare : 0f;
                float eW = epics.Count > 0 ? wEpic : 0f;
                float total = cW + rW + eW;
                if (total <= 0f) break;

                float roll = UnityEngine.Random.value * total;
                List<RunUpgradeDefinition> chosenBucket;
                if (roll < cW)
                    chosenBucket = commons;
                else if (roll < cW + rW)
                    chosenBucket = rares;
                else
                    chosenBucket = epics;

                int pickIdx = UnityEngine.Random.Range(0, chosenBucket.Count);
                output.Add(chosenBucket[pickIdx]);
                chosenBucket.RemoveAt(pickIdx);
            }
        }

        public static Color GetRarityColor(string rarity, string category)
        {
            if (string.Equals(category, "Unique", StringComparison.OrdinalIgnoreCase))
                return GamePalette.AmberGold;
            if (string.Equals(rarity, "Epic", StringComparison.OrdinalIgnoreCase))
                return GamePalette.SoulViolet;
            if (string.Equals(rarity, "Rare", StringComparison.OrdinalIgnoreCase))
                return GamePalette.NecroCyan;
            return GamePalette.BoneIvory;
        }
    }
}
