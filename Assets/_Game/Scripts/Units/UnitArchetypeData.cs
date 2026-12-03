using System;
using UnityEngine;

namespace BreakMyBones
{
    [Serializable]
    public class SpriteClipData
    {
        public string clipName;
        public Sprite[] frames;
        public float[] frameDurations;
        public float totalDuration;
        public int impactFrameIndex = -1;
        public bool loop;
    }

    /// <summary>
    /// Data-driven unit definition holding combat stats and pre-extracted Aseprite animation frames.
    /// Supports automatic impact-frame synchronization (reads Aseprite 'OnAttackHit' event or defaults to 55% swing frame).
    /// </summary>
    [CreateAssetMenu(menuName = "BreakMyBones/Unit Archetype", fileName = "UnitArchetype")]
    public class UnitArchetypeData : ScriptableObject
    {
        [Header("Identity")]
        public string unitId = "skeleton";
        public string displayName = "Skeleton Warrior";
        public TeamId team = TeamId.Skeleton;

        [Header("Base Combat Stats")]
        public float maxHealth = 38f;
        public float attackDamage = 9f;
        public float attacksPerSecond = 1.15f;
        public float moveSpeed = 2.85f;
        public float aggroRange = 3.2f;
        public float attackRange = 0.92f;
        public float leashRange = 4.5f;
        public float alertCallRadius = 11.5f;
        public float bodyRadius = 0.36f;
        public int maxAttackers = 3;
        public int maxCleaveTargets = 1;

        [Header("Ranged Combat & Magic Spells")]
        public bool isRanged = false;
        public Sprite projectileSprite;
        public float projectileSpeed = 14f;
        public float projectileArcHeight = 0.45f;
        public bool usesGroundTargetedSpell = false;
        public float spellAoeRadius = 0f;
        public float spellSlowFactor = 1f;
        public float spellSlowDuration = 0f;
        public Sprite[] projectileFlightFrames;
        public Sprite[] primaryImpactEffectFrames;
        public Sprite[] secondaryImpactEffectFrames;
        public float spellEffectScale = 1.0f;

        [Header("Healer Support (Priest)")]
        public bool isHealer = false;
        public float healAmount = 26f;
        public float healRadius = 1.8f;
        public SpriteClipData healClip;
        public Sprite[] healEffectFrames;

        [Header("Battlefield Summoner (Necromancer)")]
        public bool canSummonMinions = false;
        public float minionSummonCooldown = 6.5f;
        public int minionsPerCast = 2;
        public SpriteClipData fieldSummonClip;
        public Sprite[] fieldSummonEffectFrames;

        [Header("Tactical Kiting (Wizard)")]
        public bool enableKiting = false;
        public float kitingMinRange = 4.4f;
        public float kitingSpeedMult = 0.88f;

        [Header("Rapid & Piercing Archer Modes (Royal Marksman)")]
        public bool hasRapidAndPiercingModes = false;
        public int rapidShotsBeforePierce = 3;
        public float rapidFireSpeedMult = 1.65f;
        public float piercingDamageMult = 1.45f;
        public int piercingMaxTargets = 6;
        public SpriteClipData piercingAttackClip;

        [Header("Melee Special Attack (Axeman Spin / Knight Flaming Sword)")]
        public bool hasMeleeSpecial = false;
        public float meleeSpecialCooldown = 6.0f;
        public float meleeSpecialRadius = 2.2f;
        public float meleeSpecialDamageMult = 1.5f;
        public int meleeSpecialMaxTargets = 8;
        public bool meleeSpecialIs360 = true;
        public SpriteClipData meleeSpecialClip;
        public Sprite[] meleeSpecialEffectFrames;
        public Color meleeSpecialRingColor = new Color(1f, 0.55f, 0.18f, 1f);

        [Header("Rewards (Defenders)")]
        public int boneDropMin = 2;
        public int boneDropMax = 3;
        public int bonusSoulOrbs = 0;

        [Header("Visual & Feet Alignment")]
        public Vector2 visualLocalOffset;
        public float scaleMultiplier = 1f;

        [Header("Aseprite Clips")]
        public SpriteClipData summonClip;
        public SpriteClipData idleClip;
        public SpriteClipData walkClip;
        public SpriteClipData[] attackClips;
        public SpriteClipData hurtClip;
        public SpriteClipData deathClip;
    }
}
