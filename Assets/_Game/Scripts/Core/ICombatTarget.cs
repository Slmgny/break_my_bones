using UnityEngine;

namespace BreakMyBones
{
    public enum TeamId
    {
        Skeleton = 0,
        Defender = 1
    }

    /// <summary>
    /// Unified target contract implemented by Units (Skeletons & Human Guards), Destructible Barricades, and the Main Castle.
    /// Includes attacker-slot capping so 100 skeletons don't bottleneck behind a single guard in a narrow pass.
    /// </summary>
    public interface ICombatTarget
    {
        TeamId Team { get; }
        Vector2 Position { get; }
        float BodyRadius { get; }
        bool IsAlive { get; }
        bool IsStructure { get; }

        bool HasFreeAttackerSlot { get; }
        bool TryClaimAttackerSlot(int attackerId);
        void ReleaseAttackerSlot(int attackerId);

        void TakeDamage(float amount, Vector2 hitFromWorldPos);
    }
}
