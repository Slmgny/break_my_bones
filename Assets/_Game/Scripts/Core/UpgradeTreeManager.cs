using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace BreakMyBones
{
    [Serializable]
    public class SkillNodeDefinition
    {
        public string id;
        public string title;
        public string description;
        public string parentId;
        public CurrencyKind costCurrency;
        public int baseCost;
        public float costGrowth = 1.45f;
        public int maxLevel = 5;
        public bool isKeystone;
        public Vector2 treeUiPosition; // Pixel offset inside Skill Tree graph canvas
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
    /// Owns the persistent 12-node branching Necromancer Skill Tree (Bones + Soul Orbs) and JSON save file.
    /// Computes all live stat multipliers applied to summoned skeletons and Necromancer energy.
    /// </summary>
    public class UpgradeTreeManager : MonoBehaviour
    {
        public static UpgradeTreeManager Instance { get; private set; }

        private readonly List<SkillNodeDefinition> _nodes = new List<SkillNodeDefinition>();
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

        // Computed Necromancer & Skeleton Stats
        public float MaxEnergy => 80f + GetLevel("necromancy_core") * 25f + GetLevel("soul_well") * 35f;
        public float SkeletonEnergyCost => GetCardEnergyCost(0);
        public float SummonRateMultiplier => 1f + GetLevel("rapid_ritual") * 0.22f;
        public float SkeletonMoveSpeedMult => 1f + GetLevel("rapid_ritual") * 0.08f;
        public float SkeletonDamageMult => 1f + GetLevel("sharpened_blades") * 0.22f;
        public float SkeletonAttackSpeedMult => 1f + GetLevel("frenzy_bones") * 0.16f;
        public float SkeletonHealthMult => 1f + GetLevel("reinforced_marrow") * 0.25f;
        public float BoneDropMultiplier => 1f + GetLevel("bone_harvest") * 0.25f;
        public float DamageToBoneBonusMult => 1f + GetLevel("bone_harvest") * 0.20f;

        // Keystone Unlocks & Card Upgrades
        public bool IsArcherCardUnlocked => GetLevel("skeleton_archer") >= 1;
        public float ArcherCardBonusDmgMult => GetLevel("skeleton_archer") >= 2 ? 1.25f : 1.0f;
        public float ArcherCardBonusRange => GetLevel("skeleton_archer") >= 2 ? 1.5f : 0f;

        public bool IsArmoredCardUnlocked => GetLevel("armored_legion") >= 1;
        public bool IsGreatswordCardUnlocked => GetLevel("greatsword_champion") >= 1;
        public bool IsNecromancerCardUnlocked => GetLevel("skeleton_necromancer") >= 1;
        public float ArmoredCardDamageReduction => GetLevel("armored_legion") >= 2 ? 0.40f : 0.25f;
        public float ArmoredCardBonusHpMult => GetLevel("armored_legion") >= 2 ? 1.25f : 1.0f;
        public float GreatswordCardBonusDmgMult => GetLevel("greatsword_champion") >= 2 ? 1.35f : 1.0f;
        public float NecromancerCardBonusDmgMult => GetLevel("skeleton_necromancer") >= 2 ? 1.25f : 1.0f;
        public int NecromancerBonusMinions => GetLevel("skeleton_necromancer") >= 2 ? 1 : 0;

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

        // Legacy probability helpers preserved cleanly
        public float TwinSummonChance => GetLevel("twin_summon") switch { 1 => 0.20f, 2 => 0.35f, 3 => 0.50f, _ => 0f };
        public float GreatswordSkeletonChance => GetLevel("greatsword_champion") switch { 1 => 0.18f, 2 => 0.32f, _ => 0f };
        public float ArmoredSkeletonChance => GetLevel("armored_legion") switch { 1 => 0.20f, 2 => 0.35f, _ => 0f };
        public float UndyingRebirthChance => GetLevel("undying_will") switch { 1 => 0.25f, 2 => 0.45f, _ => 0f };

        private void Awake()
        {
            Instance = this;
            BuildSkillTreeCatalog();
            LoadProgress();
        }

        public int GetLevel(string nodeId)
        {
            return _levels.TryGetValue(nodeId, out int lv) ? lv : 0;
        }

        public SkillNodeDefinition GetNode(string nodeId)
        {
            if (_nodes.Count == 0) BuildSkillTreeCatalog();
            for (int i = 0; i < _nodes.Count; i++)
                if (_nodes[i].id == nodeId) return _nodes[i];
            return null;
        }

        public bool IsNodeUnlocked(SkillNodeDefinition node)
        {
            if (node == null) return false;
            if (string.IsNullOrEmpty(node.parentId)) return true;
            return GetLevel(node.parentId) >= 1;
        }

        public int GetNextLevelCost(SkillNodeDefinition node)
        {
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
                if (kv.Value > 0)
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
                            _levels[entry.id] = entry.level;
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
            int lv = GetLevel(node.id);
            bool maxed = lv >= node.maxLevel;
            return node.id switch
            {
                "necromancy_core" => maxed
                    ? $"Starting Energy: {80 + lv * 25}"
                    : $"Starting Energy: {80 + lv * 25} -> {80 + (lv + 1) * 25}",
                "bone_efficiency" => maxed
                    ? $"Skeleton Cost: {Mathf.Max(4, 10 - lv)} Energy (also discounts elite cards)"
                    : $"Skeleton Cost: {Mathf.Max(4, 10 - lv)} -> {Mathf.Max(4, 10 - (lv + 1))} Energy (also discounts elite cards)",
                "rapid_ritual" => maxed
                    ? $"Summon Rate +{lv * 22}%, Move Speed +{lv * 8}%"
                    : $"Summon Rate +{lv * 22}% -> +{(lv + 1) * 22}%, Move +{lv * 8}% -> +{(lv + 1) * 8}%",
                "twin_summon" => $"Free Twin Skeleton Chance: {(lv == 0 ? "0% -> 20%" : lv == 1 ? "20% -> 35%" : lv == 2 ? "35% -> 50%" : "50%")}",
                "sharpened_blades" => maxed
                    ? $"Skeleton Damage: +{lv * 22}%"
                    : $"Skeleton Damage: +{lv * 22}% -> +{(lv + 1) * 22}%",
                "frenzy_bones" => maxed
                    ? $"Attack Speed: +{lv * 16}%"
                    : $"Attack Speed: +{lv * 16}% -> +{(lv + 1) * 16}%",
                "skeleton_archer" => lv == 0
                    ? "Unlock Card [2] Skeleton Archer (Ranged Bone Arrows)"
                    : (lv == 1 ? "Archer Card: +25% Arrow Damage, +1.5 Attack Range" : "Card [2] Unlocked • +25% Arrow Damage, +1.5 Range (MAX)"),
                "greatsword_champion" => lv == 0
                    ? "Unlock Card [4] Greatsword Skeleton (AoE Cleave)"
                    : (lv == 1 ? "Greatsword Card: +35% Bonus Cleave Damage" : "Card [4] Unlocked • +35% Bonus Damage (MAX)"),
                "skeleton_necromancer" => lv == 0
                    ? "Unlock Card [5] Dark Necromancer (Necrotic AoE + Summons Skeletons)"
                    : (lv == 1 ? "Necromancer Card: +25% Blast Damage, +1 Raised Skeleton per cast" : "Card [5] Unlocked • +25% Blast Damage, 3 Raised Skeletons (MAX)"),
                "reinforced_marrow" => maxed
                    ? $"Skeleton Max HP: +{lv * 25}%"
                    : $"Skeleton Max HP: +{lv * 25}% -> +{(lv + 1) * 25}%",
                "bone_harvest" => maxed
                    ? $"Bone Yield: +{lv * 25}%"
                    : $"Bone Yield: +{lv * 25}% -> +{(lv + 1) * 25}%",
                "armored_legion" => lv == 0
                    ? "Unlock Card [3] Armored Skeleton (25% Armor)"
                    : (lv == 1 ? "Armored Card: 25% -> 40% Armor, +25% Bonus HP" : "Card [3] Unlocked • 40% Armor, +25% Bonus HP (MAX)"),
                "soul_well" => maxed
                    ? $"Bonus Soul Pool: +{lv * 35} Energy"
                    : $"Bonus Soul Pool: +{lv * 35} -> +{(lv + 1) * 35} Energy",
                "undying_will" => $"Rebirth on Death Chance: {(lv == 0 ? "0% -> 25%" : lv == 1 ? "25% -> 45%" : "45%")}",
                _ => ""
            };
        }

        private void BuildSkillTreeCatalog()
        {
            _nodes.Clear();

            // Coordinates inside 1090x804 graph canvas (0,0 = center) — 3 symmetric non-overlapping branches
            // ROOT (Bottom Center)
            _nodes.Add(new SkillNodeDefinition
            {
                id = "necromancy_core",
                title = "Dark Energy Pool",
                description = "Permanently increases the fixed summoning energy pool you start each siege with.",
                parentId = "",
                costCurrency = CurrencyKind.Bone,
                baseCost = 10,
                costGrowth = 1.45f,
                maxLevel = 8,
                treeUiPosition = new Vector2(0f, -275f)
            });

            // LEFT BRANCH — SWARM (100+ Skeletons!)
            _nodes.Add(new SkillNodeDefinition
            {
                id = "bone_efficiency",
                title = "Cheap Bones",
                description = "Reduces the energy cost per skeleton. Essential for flooding the gates with massive hordes!",
                parentId = "necromancy_core",
                costCurrency = CurrencyKind.Bone,
                baseCost = 18,
                costGrowth = 1.75f,
                maxLevel = 6,
                treeUiPosition = new Vector2(-320f, -125f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "rapid_ritual",
                title = "Rapid Ritual",
                description = "Increases hold-to-summon brush speed and boosts skeleton movement speed.",
                parentId = "bone_efficiency",
                costCurrency = CurrencyKind.Bone,
                baseCost = 16,
                costGrowth = 1.50f,
                maxLevel = 5,
                treeUiPosition = new Vector2(-420f, 30f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "soul_well",
                title = "Deep Soul Well",
                description = "Adds a massive flat energy bonus for relentless large-scale swarm sieges.",
                parentId = "bone_efficiency",
                costCurrency = CurrencyKind.Bone,
                baseCost = 28,
                costGrowth = 1.60f,
                maxLevel = 5,
                treeUiPosition = new Vector2(-215f, 30f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "twin_summon",
                title = "Twin Summon [Seal]",
                description = "Each summoned skeleton has a chance to raise a second twin skeleton beside it for zero energy!",
                parentId = "rapid_ritual",
                costCurrency = CurrencyKind.SoulOrb,
                baseCost = 2,
                costGrowth = 2.0f,
                maxLevel = 3,
                isKeystone = true,
                treeUiPosition = new Vector2(-405f, 195f)
            });

            // CENTER BRANCH — BRUTALITY & ATTACK SPEED
            _nodes.Add(new SkillNodeDefinition
            {
                id = "sharpened_blades",
                title = "Wicked Blades",
                description = "Increases melee attack damage dealt by all skeletons to guards, barricades, and the castle.",
                parentId = "necromancy_core",
                costCurrency = CurrencyKind.Bone,
                baseCost = 12,
                costGrowth = 1.48f,
                maxLevel = 8,
                treeUiPosition = new Vector2(0f, -125f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "frenzy_bones",
                title = "Bone Frenzy",
                description = "Increases skeleton attack speed and accelerates weapon swing animation tempo.",
                parentId = "sharpened_blades",
                costCurrency = CurrencyKind.Bone,
                baseCost = 18,
                costGrowth = 1.55f,
                maxLevel = 6,
                treeUiPosition = new Vector2(0f, 30f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "skeleton_archer",
                title = "Bone Archers [Seal]",
                description = "Unlocks Card [2] to directly summon ranged Skeleton Archers firing bone arrows! Level 2 boosts arrow damage and range.",
                parentId = "frenzy_bones",
                costCurrency = CurrencyKind.SoulOrb,
                baseCost = 2,
                costGrowth = 2.0f,
                maxLevel = 2,
                isKeystone = true,
                treeUiPosition = new Vector2(-135f, 195f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "greatsword_champion",
                title = "Greatsword [Seal]",
                description = "Unlocks Card [4] to directly summon AoE-cleaving Greatsword Champions! Level 2 boosts their cleave damage.",
                parentId = "frenzy_bones",
                costCurrency = CurrencyKind.SoulOrb,
                baseCost = 2,
                costGrowth = 2.2f,
                maxLevel = 2,
                isKeystone = true,
                treeUiPosition = new Vector2(135f, 195f)
            });

            // RIGHT BRANCH — MARROW, HARVEST & UNDYING LEGION
            _nodes.Add(new SkillNodeDefinition
            {
                id = "reinforced_marrow",
                title = "Iron Marrow",
                description = "Increases skeleton maximum health to withstand armored knights and royal templars.",
                parentId = "necromancy_core",
                costCurrency = CurrencyKind.Bone,
                baseCost = 12,
                costGrowth = 1.46f,
                maxLevel = 8,
                treeUiPosition = new Vector2(320f, -125f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "bone_harvest",
                title = "Bone Harvest",
                description = "Increases Bones dropped by slain guards and boosts end-of-round siege damage conversion.",
                parentId = "reinforced_marrow",
                costCurrency = CurrencyKind.Bone,
                baseCost = 15,
                costGrowth = 1.52f,
                maxLevel = 6,
                treeUiPosition = new Vector2(215f, 30f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "armored_legion",
                title = "Armored Legion [Seal]",
                description = "Unlocks Card [3] to directly summon high-HP Armored Skeletons! Level 2 upgrades their armor and HP.",
                parentId = "reinforced_marrow",
                costCurrency = CurrencyKind.SoulOrb,
                baseCost = 2,
                costGrowth = 2.2f,
                maxLevel = 2,
                isKeystone = true,
                treeUiPosition = new Vector2(420f, 30f)
            });

            // APEX KEYSTONE
            _nodes.Add(new SkillNodeDefinition
            {
                id = "undying_will",
                title = "Undying Will [Mythic]",
                description = "Fallen skeletons have a chance to reassemble their bones once and rise again at 45% HP!",
                parentId = "armored_legion",
                costCurrency = CurrencyKind.SoulOrb,
                baseCost = 4,
                costGrowth = 2.0f,
                maxLevel = 2,
                isKeystone = true,
                treeUiPosition = new Vector2(405f, 195f)
            });

            _nodes.Add(new SkillNodeDefinition
            {
                id = "skeleton_necromancer",
                title = "Necromancer [Seal]",
                description = "Unlocks Card [5] to summon Dark Necromancers that unleash Necrotic AoE blasts and raise free Skeleton minions on the battlefield!",
                parentId = "soul_well",
                costCurrency = CurrencyKind.SoulOrb,
                baseCost = 4,
                costGrowth = 2.0f,
                maxLevel = 2,
                isKeystone = true,
                treeUiPosition = new Vector2(-240f, 320f)
            });
        }
    }
}
