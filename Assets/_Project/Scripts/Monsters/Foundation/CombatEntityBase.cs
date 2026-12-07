using UnityEngine;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Abstract OOP base class for damageable combat entities (enemies, elites, bosses).
    /// </summary>
    public abstract class CombatEntityBase : MonoBehaviour
    {
        public abstract bool IsAlive { get; }
        public abstract bool IsInvulnerable { get; }
        public abstract void TakeDamage(float amount);
    }

    /// <summary>
    /// Abstract OOP base class for roaming non-targetable environmental hazards (Sandstorm, Ice Blizzard).
    /// </summary>
    public abstract class EnvironmentalHazardBase : MonoBehaviour
    {
        public abstract float Radius { get; }
        public abstract float MoveSpeed { get; }
        public abstract float Duration { get; }
        public abstract float DamagePerSecond { get; }
        public abstract Vector3 MoveDirection { get; }

        public abstract void Initialize(Vector3 startPosition, Vector3 initialMoveDirection, float durationOverride = -1f);
    }
}
