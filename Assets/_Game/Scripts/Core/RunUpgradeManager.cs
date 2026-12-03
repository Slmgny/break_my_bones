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
            if (_activeUpgrades.Count == 0 && _activeIds.Count == 0)
                return;

            _activeUpgrades.Clear();
            _activeIds.Clear();
            ActiveUpgradesChanged?.Invoke();
        }

        public void SelectUpgrade(RunUpgradeDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.id) || _activeIds.Contains(def.id))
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
                if (_activeIds.Contains(def.id)) continue;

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
