using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.Base
{
    public enum PlayerBaseState
    {
        Active = 0,
        Defeated = 1
    }

    /// <summary>
    /// Modular Player Base health and defeat state controller.
    /// Listens to the existing EnemyBase arrival lifecycle, deducts each enemy's configured
    /// LeakDamage at most once per enemy instance, clamps HP within [0, MaxHp], and transitions
    /// cleanly to Defeated exactly once when HP reaches zero.
    /// </summary>
    public class PlayerBaseHealth : MonoBehaviour
    {
        public static PlayerBaseHealth Instance { get; private set; }

        /// <summary>
        /// True when an active PlayerBaseHealth in the scene has reached the Defeated state.
        /// Used by gameplay systems (enemy movement, tower combat, projectiles) to halt cleanly on defeat.
        /// </summary>
        public static bool IsAnyBaseDefeated => Instance != null && Instance.IsDefeated;

        [Header("Base Health Settings (Prototype Defaults)")]
        [Tooltip("Maximum Base HP for this prototype (default: 20).")]
        [Min(1)]
        [SerializeField] private int maxHp = 20;

        [Tooltip("Initial Base HP when Play Mode starts (default: 20, clamped to [1, MaxHp]).")]
        [Min(1)]
        [SerializeField] private int initialHp = 20;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private int currentHp = 20;
        [SerializeField] private PlayerBaseState state = PlayerBaseState.Active;
        [SerializeField] private int totalLeaksReceived;
        [SerializeField] private int totalLeakDamageTaken;

        private readonly HashSet<EntityId> processedEnemyIds = new HashSet<EntityId>();
        private bool hasTriggeredDefeat;

        public int MaxHp => maxHp;
        public int InitialHp => initialHp;
        public int CurrentHp => currentHp;
        public PlayerBaseState State => state;
        public bool IsActive => state == PlayerBaseState.Active;
        public bool IsDefeated => state == PlayerBaseState.Defeated;
        public int TotalLeaksReceived => totalLeaksReceived;
        public int TotalLeakDamageTaken => totalLeakDamageTaken;

        /// <summary>
        /// Fired whenever Base HP changes. Parameters: (currentHp, maxHp).
        /// </summary>
        public event Action<int, int> OnHealthChanged;

        /// <summary>
        /// Fired when leak damage is applied. Parameters: (appliedDamage, currentHp, maxHp).
        /// </summary>
        public event Action<int, int, int> OnDamageApplied;

        /// <summary>
        /// Fired exactly once when Base HP reaches zero and state becomes Defeated.
        /// </summary>
        public event Action OnBaseDefeated;

        private void OnValidate()
        {
            maxHp = Mathf.Max(1, maxHp);
            initialHp = Mathf.Clamp(initialHp, 1, maxHp);

            if (!Application.isPlaying)
            {
                currentHp = initialHp;
                state = PlayerBaseState.Active;
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning($"[PlayerBaseHealth] Multiple instances detected; replacing active reference with '{name}'.");
            }
            Instance = this;

            maxHp = Mathf.Max(1, maxHp);
            int effectiveMaxHp = GearProgressionService.GetEffectiveMaxBaseHp(maxHp);
            if (effectiveMaxHp != maxHp)
            {
                maxHp = Mathf.Max(1, effectiveMaxHp);
                initialHp = maxHp;
            }

            initialHp = Mathf.Clamp(initialHp, 1, maxHp);
            currentHp = initialHp;
            state = PlayerBaseState.Active;
            hasTriggeredDefeat = false;
            totalLeaksReceived = 0;
            totalLeakDamageTaken = 0;
            processedEnemyIds.Clear();
        }

        /// <summary>
        /// Applies a Gear permanent Max HP Base tier value at level initialization (e.g., 20 -> 24 -> 27 -> 30).
        /// </summary>
        public void ApplyGearProgressionMaxHp(int targetMaxHp)
        {
            if (IsDefeated || hasTriggeredDefeat) return;
            int clamped = Mathf.Max(1, targetMaxHp);
            maxHp = clamped;
            initialHp = clamped;
            currentHp = clamped;
            OnHealthChanged?.Invoke(currentHp, maxHp);
        }

        private void OnEnable()
        {
            EnemyBase.OnAnyEnemyReachedBase += HandleEnemyReachedBase;
        }

        private void OnDisable()
        {
            EnemyBase.OnAnyEnemyReachedBase -= HandleEnemyReachedBase;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Applies incoming leak damage to the Base, clamping HP strictly within [0, MaxHp].
        /// If a sourceEnemy is provided, guarantees that enemy instance can damage the Base at most once.
        /// Returns the actual HP deducted (0 if defeated, invalid damage, or duplicate enemy).
        /// </summary>
        public int ApplyLeakDamage(int damage, EnemyBase sourceEnemy = null)
        {
            if (IsDefeated || hasTriggeredDefeat || LevelCompletionController.IsAnyLevelVictory)
            {
                return 0;
            }

            if (damage <= 0)
            {
                return 0;
            }

            if (sourceEnemy != null)
            {
                EntityId enemyId = sourceEnemy.GetEntityId();
                if (!processedEnemyIds.Add(enemyId))
                {
                    Debug.LogWarning($"[PlayerBaseHealth] Ignored duplicate leak damage attempt from enemy '{sourceEnemy.name}'.");
                    return 0;
                }
            }

            int previousHp = currentHp;
            currentHp = Mathf.Clamp(currentHp - damage, 0, maxHp);
            int applied = previousHp - currentHp;

            if (applied <= 0)
            {
                return 0;
            }

            totalLeaksReceived++;
            totalLeakDamageTaken += applied;

            string sourceLabel = sourceEnemy != null ? sourceEnemy.name : "Direct";
            Debug.Log($"[PlayerBaseHealth] Base took {damage} leak damage from {sourceLabel} (applied={applied}, HP={currentHp}/{maxHp}).");

            OnDamageApplied?.Invoke(applied, currentHp, maxHp);
            OnHealthChanged?.Invoke(currentHp, maxHp);

            if (currentHp <= 0)
            {
                TriggerDefeat();
            }

            return applied;
        }

        /// <summary>
        /// Applies leak damage from an EnemyBase using its configured EnemyStats.LeakDamage.
        /// Guarantees one enemy instance can only apply leak damage once.
        /// </summary>
        public int ApplyEnemyLeakDamage(EnemyBase enemy)
        {
            if (enemy == null) return 0;

            int leakDamage = enemy.Stats != null ? enemy.Stats.LeakDamage : 1;
            return ApplyLeakDamage(leakDamage, enemy);
        }

        private void HandleEnemyReachedBase(EnemyBase enemy, int leakDamage)
        {
            // Prefer EnemyStats.LeakDamage directly when available; fall back to event payload.
            int effectiveDamage = (enemy != null && enemy.Stats != null) ? enemy.Stats.LeakDamage : leakDamage;
            ApplyLeakDamage(effectiveDamage, enemy);
        }

        /// <summary>
        /// Restores Base HP up to MaxHp (clamped, used by AI Debug controls).
        /// </summary>
        public void HealBase(int amount)
        {
            if (amount <= 0) return;
            hasTriggeredDefeat = false;
            state = PlayerBaseState.Active;
            currentHp = Mathf.Clamp(currentHp + amount, 1, maxHp);
            OnHealthChanged?.Invoke(currentHp, maxHp);
        }

        private void TriggerDefeat()
        {
            if (hasTriggeredDefeat) return;

            hasTriggeredDefeat = true;
            currentHp = 0;
            state = PlayerBaseState.Defeated;

            // Halt all remaining active enemies in place without destroying them so they remain inspectable.
            IReadOnlyList<EnemyBase> activeEnemies = EnemyBase.ActiveEnemies;
            for (int i = 0; i < activeEnemies.Count; i++)
            {
                EnemyBase enemy = activeEnemies[i];
                if (enemy != null && enemy.Movement != null)
                {
                    enemy.Movement.StopMovement();
                }
            }

            Debug.Log($"[PlayerBaseHealth] BASE DEFEATED! (HP: {currentHp}/{maxHp}, TotalLeaks: {totalLeaksReceived}).");
            OnBaseDefeated?.Invoke();
        }
    }
}
