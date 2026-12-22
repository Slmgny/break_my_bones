using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BreakMyBones
{
    public enum SkillNodeVisibility
    {
        Hidden = 0,
        Mystery = 1,
        Visible = 2
    }

    [Serializable]
    public class SkillNodeDefinition
    {
        public string id;
        public string title;
        public string description;
        public string parentId;
        public float gridX;
        public float gridY;
        public int requiredClearedTier;
        public string costCurrencyName;
        public CurrencyKind costCurrency;
        public int baseCost;
        public float costGrowth = 1.45f;
        public int maxLevel = 5;
        public bool isKeystone;
        public string iconUnitId;
        public string badgeKind;
        public Vector2 treeUiPosition;
    }

    [Serializable]
    internal class SkillTreeDatabasePayload
    {
        public List<SkillNodeDefinition> nodes = new List<SkillNodeDefinition>();
    }

    [Serializable]
    public class PlayerSaveData
    {
        public int bones = 0;
        public int soulOrbs = 0;
        public int currentRound = 1;
        public int victories = 0;
        public int bestTierReached = 0;
        public List<NodeLevelEntry> nodeLevels = new List<NodeLevelEntry>();
    }

    [Serializable]
    public class NodeLevelEntry
    {
        public string id;
        public int level;
    }

    /// <summary>
    /// Owns the persistent radial, fog-of-war Necromancer Skill Tree loaded from Resources/SkillTreeDatabase.json.
    /// Provides per-unit stat multipliers and unit-specific special abilities with no general combat stat nodes.
    /// </summary>
    public class UpgradeTreeManager : MonoBehaviour
    {
        public static UpgradeTreeManager Instance { get; private set; }

        public const float GridCellSpacing = 114f;

        private readonly List<SkillNodeDefinition> _nodes = new List<SkillNodeDefinition>();
        private readonly Dictionary<string, SkillNodeDefinition> _nodeMap = new Dictionary<string, SkillNodeDefinition>();
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>();
        private PlayerSaveData _save = new PlayerSaveData();

        public event Action CurrencyOrTreeChanged;

        public int Bones => _save.bones;
        public int SoulOrbs => _save.soulOrbs;
        public int CurrentRound => _save.currentRound;
        public int Victories => _save.victories;
        public int BestTierReached => _save.bestTierReached;

        public IReadOnlyList<SkillNodeDefinition> Nodes
        {
            get
            {
                if (_nodes.Count == 0) BuildSkillTreeCatalog();
                return _nodes;
            }
        }

        private string SaveFilePath => Path.Combine(Application.persistentDataPath, "break_my_bones_save.json");

        // Energy, Economy & Utility (only non-unit-specific progression kept)
        public float MaxEnergy => 80f + GetLevel("necromancy_core") * 25f + GetLevel("soul_well") * 35f;
        public float SkeletonEnergyCost => GetCardEnergyCost(0);
        public float SummonRateMultiplier => 1f + GetLevel("rapid_ritual") * 0.22f;
        public float SkeletonMoveSpeedMult => 1f;
        public float BoneDropMultiplier => 1f + GetLevel("bone_harvest") * 0.25f;
        public float DamageToBoneBonusMult => 1f + GetLevel("bone_harvest") * 0.20f;

        // Global Special Utilities
        public float TwinSummonChance => GetLevel("twin_summon") switch { 1 => 0.20f, 2 => 0.35f, >= 3 => 0.50f, _ => 0f };
        public float UndyingRebirthChance => 0f;

        // Card Unlocks
        public bool IsArcherCardUnlocked => GetLevel("skeleton_archer") >= 1;
        public bool IsArmoredCardUnlocked => GetLevel("armored_legion") >= 1;
        public bool IsGreatswordCardUnlocked => GetLevel("greatsword_champion") >= 1;
        public bool IsNecromancerCardUnlocked => GetLevel("skeleton_necromancer") >= 1;

        // Unit-Specific Special Abilities
        public int ArcherRicochetTargets => GetLevel("archer_ricochet") >= 1 ? 1 : 0;
        public float ArmoredCardDamageReduction => 0.25f;
        public float ArmoredArrowDeflectChance => GetLevel("armored_deflect") switch
        {
            1 => 0.50f,
            2 => 0.75f,
            >= 3 => 1.00f,
            _ => 0f
        };
        public float ArmoredSpellDamageMult => GetLevel("armored_spell_ward") >= 1 ? 0.50f : 1.0f;

        public float GreatswordCleaveReachBonus => GetLevel("greatsword_wide_cleave") * 0.45f;
        public float GreatswordCleaveArcCos => GetLevel("greatsword_wide_cleave") switch
        {
            1 => -0.45f,
            >= 2 => -0.75f,
            _ => -0.15f
        };
        public int GreatswordCleaveExtraTargets => GetLevel("greatsword_wide_cleave");

        public float LichSummonCooldownMult => Mathf.Max(0.45f, 1f - GetLevel("lich_summon_speed") * 0.10f);
        public int LichBonusMinions => GetLevel("lich_extra_minion") >= 1 ? 1 : 0;

        public float GetUnitHealthMult(string unitId)
        {
            return unitId switch
            {
                "skeleton_base" => 1f + GetLevel("base_health") * 0.10f,
                "skeleton_armored" => 1f + GetLevel("armored_health") * 0.12f,
                "skeleton_greatsword" => 1f + GetLevel("greatsword_health") * 0.10f,
                _ => 1f
            };
        }

        public float GetUnitDamageMult(string unitId)
        {
            return unitId switch
            {
                "skeleton_base" => 1f + GetLevel("base_damage") * 0.08f,
                "skeleton_archer" => 1f + GetLevel("archer_damage") * 0.10f,
                "skeleton_armored" => 1f + GetLevel("armored_damage") * 0.10f,
                "skeleton_greatsword" => 1f + GetLevel("greatsword_damage") * 0.10f,
                "skeleton_necromancer" => 1f + GetLevel("lich_damage") * 0.12f,
                _ => 1f
            };
        }

        public float GetUnitAttackSpeedMult(string unitId)
        {
            return unitId switch
            {
                "skeleton_base" => 1f + GetLevel("base_attack_speed") * 0.06f,
                "skeleton_archer" => 1f + GetLevel("archer_attack_speed") * 0.08f,
                _ => 1f
            };
        }

        public float GetCardEnergyCost(int cardIndex)
        {
            int effLv = GetLevel("bone_efficiency");
            return cardIndex switch
            {
                1 => Mathf.Max(6f, 14f - effLv * 1.2f),
                2 => Mathf.Max(8f, 18f - effLv * 1.5f),
                3 => Mathf.Max(12f, 26f - effLv * 2.0f),
                4 => Mathf.Max(18f, 38f - effLv * 2.5f),
                _ => Mathf.Max(4f, 10f - effLv * 1.0f)
            };
        }

        private void Awake()
        {
            Instance = this;
            BuildSkillTreeCatalog();
            LoadProgress();
        }

        public int GetLevel(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return 0;
            return _levels.TryGetValue(nodeId, out int lv) ? lv : 0;
        }

        public SkillNodeDefinition GetNode(string nodeId)
        {
            if (_nodes.Count == 0) BuildSkillTreeCatalog();
            if (string.IsNullOrEmpty(nodeId)) return null;
            return _nodeMap.TryGetValue(nodeId, out var def) ? def : null;
        }

        public bool IsTierRequirementMet(SkillNodeDefinition node)
        {
            if (node == null || node.requiredClearedTier <= 0) return true;
            // Clearing Tier N advances the castle to Tier N+1 and records BestTierReached >= N+1.
            return _save.bestTierReached > node.requiredClearedTier;
        }

        public bool IsNodeUnlocked(SkillNodeDefinition node)
        {
            if (node == null) return false;
            if (!IsTierRequirementMet(node)) return false;
            if (string.IsNullOrEmpty(node.parentId)) return true;
            return GetLevel(node.parentId) >= 1;
        }

        /// <summary>
        /// Fog-of-war visibility for radial expansion:
        /// - Root & purchased nodes are Visible.
        /// - Direct children of purchased nodes (when tier requirement is met) are Visible.
        /// - Direct children of Visible Lv 0 nodes (or tier-gated nodes off a Visible parent) show as '?'.
        /// - Anything further away stays Hidden.
        /// </summary>
        public SkillNodeVisibility GetNodeVisibility(SkillNodeDefinition node)
        {
            if (node == null) return SkillNodeVisibility.Hidden;
            if (string.IsNullOrEmpty(node.parentId)) return SkillNodeVisibility.Visible;
            if (GetLevel(node.id) > 0) return SkillNodeVisibility.Visible;

            var parent = GetNode(node.parentId);
            if (parent == null) return SkillNodeVisibility.Hidden;

            var parentVis = GetNodeVisibility(parent);
            if (parentVis == SkillNodeVisibility.Hidden) return SkillNodeVisibility.Hidden;

            if (!IsTierRequirementMet(node))
                return parentVis == SkillNodeVisibility.Visible ? SkillNodeVisibility.Mystery : SkillNodeVisibility.Hidden;

            if (GetLevel(parent.id) >= 1)
                return SkillNodeVisibility.Visible;

            return parentVis == SkillNodeVisibility.Visible ? SkillNodeVisibility.Mystery : SkillNodeVisibility.Hidden;
        }

        public int GetNextLevelCost(SkillNodeDefinition node)
        {
            if (node == null) return 0;
            int lv = GetLevel(node.id);
            if (lv >= node.maxLevel) return 0;
            return Mathf.Max(1, Mathf.RoundToInt(node.baseCost * Mathf.Pow(node.costGrowth, lv)));
        }

        public bool CanPurchase(SkillNodeDefinition node)
        {
            if (node == null) return false;
            int lv = GetLevel(node.id);
            if (lv >= node.maxLevel || !IsNodeUnlocked(node)) return false;
            int cost = GetNextLevelCost(node);
            return node.costCurrency == CurrencyKind.Bone ? _save.bones >= cost : _save.soulOrbs >= cost;
        }

        public bool TryPurchase(string nodeId)
        {
            var node = GetNode(nodeId);
            if (!CanPurchase(node)) return false;

            int cost = GetNextLevelCost(node);
            if (node.costCurrency == CurrencyKind.Bone)
                _save.bones -= cost;
            else
                _save.soulOrbs -= cost;

            _levels[node.id] = GetLevel(node.id) + 1;
            SaveProgress();
            ProceduralSfx.Instance?.PlayUpgrade();
            CurrencyOrTreeChanged?.Invoke();
            return true;
        }

        public void AddCurrencies(int bones, int soulOrbs, bool saveImmediately = false)
        {
            _save.bones = Mathf.Max(0, _save.bones + bones);
            _save.soulOrbs = Mathf.Max(0, _save.soulOrbs + soulOrbs);
            if (saveImmediately) SaveProgress();
            CurrencyOrTreeChanged?.Invoke();
        }

        public void IncrementRound(bool won)
        {
            _save.currentRound++;
            if (won) _save.victories++;
            SaveProgress();
            CurrencyOrTreeChanged?.Invoke();
        }

        public bool RecordTierReached(int tierNumber)
        {
            if (tierNumber <= _save.bestTierReached) return false;
            _save.bestTierReached = tierNumber;
            SaveProgress();
            CurrencyOrTreeChanged?.Invoke();
            return true;
        }

        public void ResetAllProgress()
        {
            _levels.Clear();
            _save = new PlayerSaveData { bones = 0, soulOrbs = 0, currentRound = 1, victories = 0, bestTierReached = 0 };
            if (File.Exists(SaveFilePath))
                File.Delete(SaveFilePath);
            CurrencyOrTreeChanged?.Invoke();
        }

        public void SaveProgress()
        {
            _save.nodeLevels.Clear();
            foreach (var kv in _levels)
            {
                if (kv.Value > 0 && _nodeMap.ContainsKey(kv.Key))
                    _save.nodeLevels.Add(new NodeLevelEntry { id = kv.Key, level = kv.Value });
            }

            try
            {
                File.WriteAllText(SaveFilePath, JsonUtility.ToJson(_save, true));
            }
            catch (Exception)
            {
                // Ignore disk write locks in restricted environments
            }
        }

        public void LoadProgress()
        {
            _levels.Clear();
            if (File.Exists(SaveFilePath))
            {
                try
                {
                    string json = File.ReadAllText(SaveFilePath);
                    var loaded = JsonUtility.FromJson<PlayerSaveData>(json);
                    if (loaded != null)
                    {
                        _save = loaded;
                        foreach (var entry in _save.nodeLevels)
                        {
                            if (_nodeMap.TryGetValue(entry.id, out var def))
                                _levels[entry.id] = Mathf.Clamp(entry.level, 0, def.maxLevel);
                        }
                    }
                }
                catch (Exception)
                {
                    _save = new PlayerSaveData();
                }
            }
            CurrencyOrTreeChanged?.Invoke();
        }

        public string FormatEffectPreview(SkillNodeDefinition node)
        {
            if (node == null) return "";
            int lv = GetLevel(node.id);
            bool maxed = lv >= node.maxLevel;

            return node.id switch
            {
                "necromancy_core" => maxed
                    ? $"Starting Energy: {80 + lv * 25}"
                    : $"Starting Energy: {80 + lv * 25} -> {80 + (lv + 1) * 25}",
                "bone_efficiency" => maxed
                    ? $"Base Cost: {Mathf.Max(4, 10 - lv)} Energy (all cards discounted)"
                    : $"Base Cost: {Mathf.Max(4, 10 - lv)} -> {Mathf.Max(4, 10 - (lv + 1))} Energy (discounts all cards)",
                "soul_well" => maxed
                    ? $"Bonus Soul Pool: +{lv * 35} Energy"
                    : $"Bonus Soul Pool: +{lv * 35} -> +{(lv + 1) * 35} Energy",
                "bone_harvest" => maxed
                    ? $"Bone Yield: +{lv * 25}%  •  End Bonus: +{lv * 20}%"
                    : $"Bone Yield: +{lv * 25}% -> +{(lv + 1) * 25}%",
                "rapid_ritual" => maxed
                    ? $"Summon Speed: +{lv * 22}%"
                    : $"Summon Speed: +{lv * 22}% -> +{(lv + 1) * 22}%",
                "twin_summon" => lv switch
                {
                    0 => "Twin Summon Chance: 0% -> 20%",
                    1 => "Twin Summon Chance: 20% -> 35%",
                    2 => "Twin Summon Chance: 35% -> 50%",
                    _ => "Twin Summon Chance: 50% (MAX)"
                },

                // Base Skeleton
                "base_damage" => maxed ? $"Base Skeleton DMG: +{lv * 8}%" : $"Base Skeleton DMG: +{lv * 8}% -> +{(lv + 1) * 8}%",
                "base_attack_speed" => maxed ? $"Base Skeleton ATK SPD: +{lv * 6}%" : $"Base Skeleton ATK SPD: +{lv * 6}% -> +{(lv + 1) * 6}%",
                "base_health" => maxed ? $"Base Skeleton HP: +{lv * 10}%" : $"Base Skeleton HP: +{lv * 10}% -> +{(lv + 1) * 10}%",

                // Armored Skeleton
                "armored_legion" => lv == 0 ? "Unlock Card [3] Armored Skeleton (25% Armor)" : "Card [3] Unlocked (MAX)",
                "armored_health" => maxed ? $"Armored HP: +{lv * 12}%" : $"Armored HP: +{lv * 12}% -> +{(lv + 1) * 12}%",
                "armored_damage" => maxed ? $"Armored DMG: +{lv * 10}%" : $"Armored DMG: +{lv * 10}% -> +{(lv + 1) * 10}%",
                "armored_deflect" => lv switch
                {
                    0 => "Arrow Deflect Chance: 0% -> 50%",
                    1 => "Arrow Deflect Chance: 50% -> 75%",
                    2 => "Arrow Deflect Chance: 75% -> 100%",
                    _ => "Arrow Deflect Chance: 100% (MAX)"
                },
                "armored_spell_ward" => lv == 0 ? "Magic Damage Taken: 100% -> 50%" : "Magic Damage Taken: 50% (MAX)",

                // Skeleton Archer
                "skeleton_archer" => lv == 0 ? "Unlock Card [2] Skeleton Archer" : "Card [2] Unlocked (MAX)",
                "archer_damage" => maxed ? $"Archer DMG: +{lv * 10}%" : $"Archer DMG: +{lv * 10}% -> +{(lv + 1) * 10}%",
                "archer_attack_speed" => maxed ? $"Archer ATK SPD: +{lv * 8}%" : $"Archer ATK SPD: +{lv * 8}% -> +{(lv + 1) * 8}%",
                "archer_ricochet" => lv == 0 ? "Arrows bounce to +1 extra target (75% DMG)" : "Ricochet: +1 extra target (MAX)",

                // Greatsword Skeleton
                "greatsword_champion" => lv == 0 ? "Unlock Card [4] Greatsword Skeleton (AoE Cleave)" : "Card [4] Unlocked (MAX)",
                "greatsword_damage" => maxed ? $"Greatsword DMG: +{lv * 10}%" : $"Greatsword DMG: +{lv * 10}% -> +{(lv + 1) * 10}%",
                "greatsword_health" => maxed ? $"Greatsword HP: +{lv * 10}%" : $"Greatsword HP: +{lv * 10}% -> +{(lv + 1) * 10}%",
                "greatsword_wide_cleave" => lv switch
                {
                    0 => "Cleave Size: +0.45 reach, wider arc, +1 max target",
                    1 => "Cleave Size: +0.90 reach, near-360° arc, +2 max targets",
                    _ => "Cleave Size: +0.90 reach, +2 targets (MAX)"
                },

                // Dark Lich (Necromancer)
                "skeleton_necromancer" => lv == 0 ? "Unlock Card [5] Dark Lich (Requires Tier 5 Cleared)" : "Card [5] Unlocked (MAX)",
                "lich_damage" => maxed ? $"Lich Attack DMG: +{lv * 12}%" : $"Lich Attack DMG: +{lv * 12}% -> +{(lv + 1) * 12}%",
                "lich_summon_speed" => maxed ? $"Lich Summon Cooldown: -{lv * 10}%" : $"Lich Summon Cooldown: -{lv * 10}% -> -{(lv + 1) * 10}%",
                "lich_extra_minion" => lv == 0 ? "Raises +1 extra skeleton per cast" : "Extra Raised Skeleton: +1 (MAX)",
                _ => ""
            };
        }

        private void BuildSkillTreeCatalog()
        {
            _nodes.Clear();
            _nodeMap.Clear();

            var asset = Resources.Load<TextAsset>("SkillTreeDatabase");
            if (asset != null && !string.IsNullOrEmpty(asset.text))
            {
                try
                {
                    var payload = JsonUtility.FromJson<SkillTreeDatabasePayload>(asset.text);
                    if (payload != null && payload.nodes != null)
                    {
                        foreach (var def in payload.nodes)
                        {
                            if (def == null || string.IsNullOrEmpty(def.id)) continue;
                            def.costCurrency = string.Equals(def.costCurrencyName, "SoulOrb", StringComparison.OrdinalIgnoreCase)
                                ? CurrencyKind.SoulOrb
                                : CurrencyKind.Bone;
                            def.treeUiPosition = new Vector2(def.gridX * GridCellSpacing, def.gridY * GridCellSpacing);
                            _nodes.Add(def);
                            _nodeMap[def.id] = def;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[UpgradeTreeManager] Failed to parse SkillTreeDatabase.json: {e.Message}");
                }
            }

            if (_nodes.Count == 0)
            {
                Debug.LogWarning("[UpgradeTreeManager] SkillTreeDatabase.json missing or empty; using minimal root fallback.");
                var root = new SkillNodeDefinition
                {
                    id = "necromancy_core",
                    title = "Dark Energy Pool",
                    description = "Permanently increases starting summoning energy.",
                    parentId = "",
                    gridX = 0,
                    gridY = 0,
                    costCurrency = CurrencyKind.Bone,
                    baseCost = 10,
                    costGrowth = 1.45f,
                    maxLevel = 8,
                    isKeystone = true,
                    badgeKind = "Energy",
                    treeUiPosition = Vector2.zero
                };
                _nodes.Add(root);
                _nodeMap[root.id] = root;
            }
        }
    }
}
