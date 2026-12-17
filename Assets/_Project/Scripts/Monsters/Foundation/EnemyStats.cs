using UnityEngine;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Stores configurable and runtime statistics for an active enemy instance.
    /// Values are populated from an EnemyDefinition during initialization.
    /// </summary>
    public class EnemyStats : MonoBehaviour
    {
        [Header("Configured Statistics (Populated from EnemyDefinition)")]
        [SerializeField] private float maxHealth = 50f;
        [SerializeField] private float defense = 0f;
        [SerializeField] private float moveSpeed = 3f;
        [SerializeField] private int leakDamage = 1;

        [Header("Runtime State")]
        [SerializeField] private float currentHealth;

        public float MaxHealth => maxHealth;
        public float CurrentHealth => currentHealth;
        public float Defense => defense;
        public float MoveSpeed => moveSpeed;
        public int LeakDamage => leakDamage;
        public bool IsAlive => currentHealth > 0.001f;

        /// <summary>
        /// Initializes configured stats and runtime HP from the supplied EnemyDefinition.
        /// </summary>
        public void Initialize(EnemyDefinition definition)
        {
            if (definition == null)
            {
                Debug.LogWarning($"[EnemyStats] {name}: initialized without an EnemyDefinition; keeping Inspector values.");
                currentHealth = maxHealth;
                return;
            }

            maxHealth = Mathf.Max(1f, definition.MaxHealth);
            defense = Mathf.Max(0f, definition.Defense);
            moveSpeed = Mathf.Max(0.1f, definition.MoveSpeed);
            leakDamage = Mathf.Max(1, definition.LeakDamage);
            currentHealth = maxHealth;
        }

        /// <summary>
        /// Computes mitigated damage using the universal DEF formula:
        /// DamageTaken = RawDamage * (100 / (100 + max(0, DEF))).
        /// Separate from HP and any future Shield mechanic.
        /// </summary>
        public static float CalculateMitigatedDamage(float rawDamage, float defenseValue)
        {
            if (rawDamage <= 0f || float.IsNaN(rawDamage) || float.IsInfinity(rawDamage))
            {
                return 0f;
            }

            float safeDef = (float.IsNaN(defenseValue) || float.IsInfinity(defenseValue))
                ? 0f
                : Mathf.Max(0f, defenseValue);

            if (safeDef <= 0f)
            {
                return rawDamage;
            }

            return rawDamage * (100f / (100f + safeDef));
        }

        /// <summary>
        /// Applies incoming raw combat damage mitigated proportionally by DEF:
        /// DamageTaken = RawDamage * (100 / (100 + DEF)), clamping runtime HP at zero.
        /// Returns the actual HP lost.
        /// </summary>
        public float ApplyDamage(float rawDamage)
        {
            if (!IsAlive || rawDamage <= 0f) return 0f;

            float mitigatedDamage = CalculateMitigatedDamage(rawDamage, defense);
            if (mitigatedDamage <= 0f) return 0f;

            float previousHealth = currentHealth;
            currentHealth = Mathf.Max(0f, currentHealth - mitigatedDamage);
            if (currentHealth <= 0.01f) currentHealth = 0f;
            return previousHealth - currentHealth;
        }

        /// <summary>
        /// Applies pre-mitigated damage directly to runtime HP (used for Rage Armor overflow without double mitigation).
        /// </summary>
        public float ApplyMitigatedDamage(float mitigatedDamage)
        {
            if (!IsAlive || mitigatedDamage <= 0f) return 0f;

            float previousHealth = currentHealth;
            currentHealth = Mathf.Max(0f, currentHealth - mitigatedDamage);
            if (currentHealth <= 0.01f) currentHealth = 0f;
            return previousHealth - currentHealth;
        }

        /// <summary>
        /// Updates runtime DEF (clamped >= 0 so division by zero or damage amplification cannot occur).
        /// </summary>
        public void SetDefense(float newDefense)
        {
            defense = (float.IsNaN(newDefense) || float.IsInfinity(newDefense))
                ? 0f
                : Mathf.Max(0f, newDefense);
        }

        /// <summary>
        /// Updates runtime movement speed (used for testing or future slow/buff modifiers).
        /// </summary>
        public void SetMoveSpeed(float newSpeed)
        {
            moveSpeed = Mathf.Max(0.1f, newSpeed);
        }

        /// <summary>
        /// Restores HP up to maxHealth and returns the actual HP restored (0 if dead or already full).
        /// </summary>
        public float Heal(float amount)
        {
            if (!IsAlive || amount <= 0f || currentHealth >= maxHealth) return 0f;
            float previous = currentHealth;
            currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
            return currentHealth - previous;
        }

        /// <summary>
        /// Applies runtime stat overrides for derived units (e.g., Sandstone Guardian split children)
        /// without modifying the shared EnemyDefinition ScriptableObject.
        /// </summary>
        public void ApplyRuntimeStatOverrides(float newMaxHealth, float newDefense, float newMoveSpeed)
        {
            maxHealth = Mathf.Max(1f, newMaxHealth);
            currentHealth = maxHealth;
            defense = Mathf.Max(0f, newDefense);
            moveSpeed = Mathf.Max(0.1f, newMoveSpeed);
        }
    }
}
