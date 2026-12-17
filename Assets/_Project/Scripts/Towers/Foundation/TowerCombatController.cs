using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Reusable tower combat controller supporting configurable targeting priority
    /// (FurthestAlongPath or Nearest), configurable range/interval/damage, optional turret aiming,
    /// and BasicProjectile launching from an explicit firePoint Transform or offset.
    /// </summary>
    public class TowerCombatController : MonoBehaviour
    {
        [Header("Combat Settings (Provisional Prototype Defaults — NOT Final Balance)")]
        [Tooltip("Horizontal XZ attack range in Unity units (provisional prototype value, not final balance).")]
        [Min(0.5f)]
        [SerializeField] private float attackRange = 5.5f;

        [Tooltip("Seconds between consecutive attacks (provisional prototype value, not final balance).")]
        [Min(0.05f)]
        [SerializeField] private float attackInterval = 0.8f;

        [Tooltip("Raw damage applied per projectile hit (provisional prototype value, not final balance).")]
        [Min(0.1f)]
        [SerializeField] private float attackDamage = 15f;

        [Tooltip("Target selection priority for enemies within AttackRange.")]
        [SerializeField] private TowerTargetingPriority targetingPriority = TowerTargetingPriority.FurthestAlongPath;

        [Header("Projectile Settings")]
        [SerializeField] private GameObject projectilePrefab;
        [Tooltip("Override projectile travel speed (<= 0 uses the projectile prefab's own speed).")]
        [SerializeField] private float projectileSpeed = 14f;
        [Tooltip("Optional explicit firing point Transform (e.g. Archer bow tip). Falls back to firePointOffset when unassigned.")]
        [SerializeField] private Transform firePoint;
        [SerializeField] private Vector3 firePointOffset = new Vector3(0f, 1.75f, 0f);

        [Header("Aiming (Optional Placeholder Turret Visual)")]
        [Tooltip("Optional child Transform rotated horizontally on the Y axis to face the active target.")]
        [SerializeField] private Transform rotatingHead;
        [Min(1f)]
        [SerializeField] private float aimRotationSpeed = 14f;

        [Header("Debug Visualization")]
        [Tooltip("Optional Scene View attack range Gizmo (disabled by default).")]
        [SerializeField] private bool showRangeGizmo = false;
        [SerializeField] private Color rangeGizmoColor = new Color(0.20f, 0.85f, 1.0f, 0.75f);

        private TowerBase towerBase;
        private EnemyBase currentTarget;
        private float cooldownTimer;
        private int totalShotsFired;
        private float attackRateSlowMultiplier = 1f;
        private float attackRateSlowRemaining = 0f;
        private float damageBuffMultiplier = 1f;
        private float damageBuffRemaining = 0f;
        private float rangeBuffBonus = 0f;
        private float rangeBuffRemaining = 0f;
        private float attackSpeedBuffMultiplier = 1f;
        private float attackSpeedBuffRemaining = 0f;
        private float globalRangeMultiplier = 1f;

        // Task 17 runtime skill state (disabled at Level 1 by default)
        private float activeBlastRadius;
        private float activeBlastAoEDamageMultiplier;
        private ArcherSkillMode activeArcherSkillMode = ArcherSkillMode.None;
        private int activePiercingExtraTargets;
        private float activePiercingDamageMultiplier;
        private float activePiercingSearchRadius;
        private float activeArcherBonusDamage;
        private float activeProjectileSlowFraction;
        private float activeProjectileSlowDuration;
        private float activeProjectileSlowCap = 0.50f;

        public float AttackRange => attackRange;
        public float AttackInterval => attackInterval;
        public float AttackDamage => attackDamage;
        public TowerTargetingPriority TargetingPriority => targetingPriority;
        public float ProjectileSpeed => projectileSpeed;
        public Transform FirePoint => firePoint;
        public Transform RotatingHead => rotatingHead;
        public EnemyBase CurrentTarget => currentTarget;
        public int TotalShotsFired => totalShotsFired;
        public bool IsSlowed => attackRateSlowRemaining > 0f && attackRateSlowMultiplier < 0.999f;
        public float ActiveAttackRateSlowMultiplier => IsSlowed ? attackRateSlowMultiplier : 1f;
        public float AttackRateSlowRemaining => Mathf.Max(0f, attackRateSlowRemaining);
        public bool HasDamageBuff => damageBuffRemaining > 0f && damageBuffMultiplier > 1.0001f;
        public float ActiveDamageBuffMultiplier => HasDamageBuff ? damageBuffMultiplier : 1f;
        public float EffectiveAttackDamage => attackDamage * ActiveDamageBuffMultiplier;
        public bool HasRangeBuff => rangeBuffRemaining > 0f && rangeBuffBonus > 0.0001f;
        public float ActiveRangeBuffBonus => HasRangeBuff ? rangeBuffBonus : 0f;
        public float GlobalRangeMultiplier => globalRangeMultiplier;
        public float EffectiveAttackRange => (attackRange * globalRangeMultiplier) + ActiveRangeBuffBonus;
        public bool HasAttackSpeedBuff => attackSpeedBuffRemaining > 0f && attackSpeedBuffMultiplier > 1.0001f;
        public float ActiveAttackSpeedBuffMultiplier => HasAttackSpeedBuff ? attackSpeedBuffMultiplier : 1f;
        public Func<float> BonusDamageProvider { get; set; }
        public float ActiveBlastRadius => activeBlastRadius;
        public float ActiveBlastAoEDamageMultiplier => activeBlastAoEDamageMultiplier;
        public ArcherSkillMode ActiveArcherSkillMode => activeArcherSkillMode;
        public bool ShowRangeGizmo
        {
            get => showRangeGizmo;
            set => showRangeGizmo = value;
        }

        public event Action<EnemyBase, BasicProjectile> OnAttackFired;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
        }

        /// <summary>
        /// Applies provisional combat stats from a TowerDefinition when OverridePrefabCombatStats is enabled.
        /// </summary>
        public void ApplyDefinition(TowerDefinition definition)
        {
            globalRangeMultiplier = GearProgressionService.GetGlobalRangeMultiplier();
            if (definition == null || !definition.OverridePrefabCombatStats) return;

            attackRange = definition.AttackRange;
            attackInterval = definition.AttackInterval;
            attackDamage = definition.AttackDamage;
            targetingPriority = definition.TargetingPriority;
            if (definition.ProjectileSpeed > 0f)
            {
                projectileSpeed = definition.ProjectileSpeed;
            }
            cooldownTimer = Mathf.Min(cooldownTimer, attackInterval);
        }

        public void SetGlobalRangeMultiplier(float multiplier)
        {
            globalRangeMultiplier = Mathf.Max(0.1f, multiplier);
        }

        /// <summary>
        /// Applies an immediate stat delta from the 3-choice in-level Tower Upgrade popup.
        /// </summary>
        public void ApplyStatUpgradeDelta(float rangeDelta, float damageDelta, float intervalMultiplier = 1f)
        {
            attackRange = Mathf.Max(0.5f, attackRange + rangeDelta);
            attackDamage = Mathf.Max(0.1f, attackDamage + damageDelta);
            if (intervalMultiplier > 0f && !Mathf.Approximately(intervalMultiplier, 1f))
            {
                attackInterval = Mathf.Max(0.12f, attackInterval * intervalMultiplier);
                cooldownTimer = Mathf.Min(cooldownTimer, attackInterval);
            }
        }

        /// <summary>
        /// Configures active Cannon Blast AoE parameters (radius <= 0 disables AoE).
        /// </summary>
        public void ConfigureCannonBlast(float radius, float aoeDamageMultiplier)
        {
            activeBlastRadius = Mathf.Max(0f, radius);
            activeBlastAoEDamageMultiplier = Mathf.Max(0f, aoeDamageMultiplier);
        }

        /// <summary>
        /// Configures active provisional Archer enhancement parameters (ArcherSkillMode.None disables).
        /// </summary>
        public void ConfigureArcherSkill(
            ArcherSkillMode mode,
            int piercingExtraTargets,
            float piercingDamageMultiplier,
            float piercingSearchRadius,
            float bonusDamage)
        {
            activeArcherSkillMode = mode;
            activePiercingExtraTargets = Mathf.Max(0, piercingExtraTargets);
            activePiercingDamageMultiplier = Mathf.Max(0f, piercingDamageMultiplier);
            activePiercingSearchRadius = Mathf.Max(0f, piercingSearchRadius);
            activeArcherBonusDamage = Mathf.Max(0f, bonusDamage);
        }

        /// <summary>
        /// Configures an optional brief movement slow applied by fired projectiles (e.g., Sandbinder Sand Bolt).
        /// </summary>
        public void ConfigureProjectileSlow(float slowFraction, float slowDuration, float slowCap = 0.50f)
        {
            activeProjectileSlowFraction = Mathf.Max(0f, slowFraction);
            activeProjectileSlowDuration = Mathf.Max(0f, slowDuration);
            activeProjectileSlowCap = Mathf.Clamp(slowCap, 0.1f, 0.65f);
        }

        /// <summary>
        /// Updates combat parameters at runtime while clamping active cooldown to the new interval.
        /// </summary>
        public void ConfigureCombatStats(float range, float interval, float damage, TowerTargetingPriority? priority = null)
        {
            attackRange = Mathf.Max(0.5f, range);
            attackInterval = Mathf.Max(0.05f, interval);
            attackDamage = Mathf.Max(0.1f, damage);
            if (priority.HasValue)
            {
                targetingPriority = priority.Value;
            }
            cooldownTimer = Mathf.Min(cooldownTimer, attackInterval);
        }

        /// <summary>
        /// Applies a temporary attack-rate slow debuff (e.g., Sand Colossus Crushing Sand Bolt).
        /// rateMultiplier in [0.1, 1.0]: 0.6 means attack cooldown ticks at 60% speed.
        /// </summary>
        public void ApplyTemporaryAttackSlow(float rateMultiplier, float durationSeconds)
        {
            if (durationSeconds <= 0f) return;
            float clamped = Mathf.Clamp(rateMultiplier, 0.1f, 1f);
            if (!IsSlowed || clamped < attackRateSlowMultiplier)
            {
                attackRateSlowMultiplier = clamped;
            }
            attackRateSlowRemaining = Mathf.Max(attackRateSlowRemaining, durationSeconds);
        }

        /// <summary>
        /// Applies a temporary damage multiplier buff (e.g., Soul Siphon Soul Reserve or Crystal Beacon).
        /// </summary>
        public void ApplyTemporaryDamageBuff(float multiplier, float durationSeconds)
        {
            if (durationSeconds <= 0f || multiplier <= 1.0001f) return;
            float clamped = Mathf.Clamp(multiplier, 1.0f, 2.5f);
            if (!HasDamageBuff || clamped >= damageBuffMultiplier)
            {
                damageBuffMultiplier = clamped;
            }
            damageBuffRemaining = Mathf.Max(damageBuffRemaining, durationSeconds);
        }

        /// <summary>
        /// Applies a non-stacking temporary attack-range bonus (strongest active bonus wins; e.g., Crystal Beacon).
        /// </summary>
        public void ApplyTemporaryRangeBuff(float bonusUnits, float durationSeconds)
        {
            if (durationSeconds <= 0f || bonusUnits <= 0.0001f) return;
            if (!HasRangeBuff || bonusUnits >= rangeBuffBonus)
            {
                rangeBuffBonus = bonusUnits;
            }
            rangeBuffRemaining = Mathf.Max(rangeBuffRemaining, durationSeconds);
        }

        /// <summary>
        /// Applies a non-stacking temporary attack-speed multiplier (strongest active bonus wins; e.g., Crystal Beacon).
        /// </summary>
        public void ApplyTemporaryAttackSpeedBuff(float speedMultiplier, float durationSeconds)
        {
            if (durationSeconds <= 0f || speedMultiplier <= 1.0001f) return;
            float clamped = Mathf.Clamp(speedMultiplier, 1.0f, 2.5f);
            if (!HasAttackSpeedBuff || clamped >= attackSpeedBuffMultiplier)
            {
                attackSpeedBuffMultiplier = clamped;
            }
            attackSpeedBuffRemaining = Mathf.Max(attackSpeedBuffRemaining, durationSeconds);
        }

        private void Update()
        {
            // Never fire if attached to an unplaced/uninitialized preview object
            if (towerBase != null && !towerBase.HasOccupiedCell) return;

            // Halt tower targeting and attacks immediately once the Player Base is defeated
            if (PlayerBaseHealth.IsAnyBaseDefeated)
            {
                currentTarget = null;
                return;
            }

            if (attackRateSlowRemaining > 0f)
            {
                attackRateSlowRemaining = Mathf.Max(0f, attackRateSlowRemaining - Time.deltaTime);
                if (attackRateSlowRemaining <= 0f)
                {
                    attackRateSlowMultiplier = 1f;
                }
            }

            if (damageBuffRemaining > 0f)
            {
                damageBuffRemaining = Mathf.Max(0f, damageBuffRemaining - Time.deltaTime);
                if (damageBuffRemaining <= 0f)
                {
                    damageBuffMultiplier = 1f;
                }
            }

            if (rangeBuffRemaining > 0f)
            {
                rangeBuffRemaining = Mathf.Max(0f, rangeBuffRemaining - Time.deltaTime);
                if (rangeBuffRemaining <= 0f)
                {
                    rangeBuffBonus = 0f;
                }
            }

            if (attackSpeedBuffRemaining > 0f)
            {
                attackSpeedBuffRemaining = Mathf.Max(0f, attackSpeedBuffRemaining - Time.deltaTime);
                if (attackSpeedBuffRemaining <= 0f)
                {
                    attackSpeedBuffMultiplier = 1f;
                }
            }

            if (cooldownTimer > 0f)
            {
                cooldownTimer = Mathf.Max(0f, Mathf.Min(cooldownTimer, attackInterval) - Time.deltaTime * ActiveAttackRateSlowMultiplier * ActiveAttackSpeedBuffMultiplier);
            }

            // Clear stale target reference immediately before re-acquiring
            if (currentTarget != null && !currentTarget.IsAlive)
            {
                currentTarget = null;
            }

            currentTarget = FindTargetInRange();

            if (currentTarget != null)
            {
                RotateHeadToward(currentTarget.transform.position, instant: false);

                if (cooldownTimer <= 0f)
                {
                    RotateHeadToward(currentTarget.transform.position, instant: true);
                    FireAt(currentTarget);
                    cooldownTimer = attackInterval;
                }
            }
        }

        /// <summary>
        /// Selects the highest-priority valid living enemy inside AttackRange according to TargetingPriority.
        /// Uses EnemyBase.ActiveEnemies with zero per-frame allocations.
        /// </summary>
        public EnemyBase FindTargetInRange()
        {
            return targetingPriority == TowerTargetingPriority.Nearest
                ? FindNearestTargetInRange()
                : FindFurthestTargetInRange();
        }

        /// <summary>
        /// Selects the nearest living enemy inside attackRange (horizontal XZ distance).
        /// Breaks exact ties using least remaining distance to the Base.
        /// </summary>
        public EnemyBase FindNearestTargetInRange()
        {
            IReadOnlyList<EnemyBase> candidates = EnemyBase.ActiveEnemies;
            if (candidates == null || candidates.Count == 0) return null;

            float effRange = EffectiveAttackRange;
            float rangeSqr = effRange * effRange;
            Vector3 myPos = transform.position;
            EnemyBase bestTarget = null;
            float bestDistSqr = float.MaxValue;
            float bestRemaining = float.PositiveInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                EnemyBase enemy = candidates[i];
                if (enemy == null || !enemy.IsAlive || enemy.IsInvulnerable) continue;

                Vector3 diff = enemy.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr > rangeSqr) continue;

                float remaining = enemy.RemainingDistanceToBase;
                if (bestTarget == null
                    || flatDistSqr < bestDistSqr - 0.0001f
                    || (Mathf.Abs(flatDistSqr - bestDistSqr) <= 0.0001f && remaining < bestRemaining))
                {
                    bestTarget = enemy;
                    bestDistSqr = flatDistSqr;
                    bestRemaining = remaining;
                }
            }

            return bestTarget;
        }

        /// <summary>
        /// Selects the living enemy inside attackRange with the least remaining distance to the Base
        /// along its own AssignedPath (RemainingDistance = AssignedPath.TotalLength - DistanceTravelled).
        /// </summary>
        public EnemyBase FindFurthestTargetInRange()
        {
            IReadOnlyList<EnemyBase> candidates = EnemyBase.ActiveEnemies;
            if (candidates == null || candidates.Count == 0) return null;

            float effRange = EffectiveAttackRange;
            float rangeSqr = effRange * effRange;
            Vector3 myPos = transform.position;
            EnemyBase bestTarget = null;
            float bestRemaining = float.PositiveInfinity;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                EnemyBase enemy = candidates[i];
                if (enemy == null || !enemy.IsAlive || enemy.IsInvulnerable) continue;

                Vector3 diff = enemy.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr > rangeSqr) continue;

                float remaining = enemy.RemainingDistanceToBase;
                if (bestTarget == null
                    || remaining < bestRemaining - 0.0001f
                    || (Mathf.Abs(remaining - bestRemaining) <= 0.0001f && flatDistSqr < bestDistSqr))
                {
                    bestTarget = enemy;
                    bestRemaining = remaining;
                    bestDistSqr = flatDistSqr;
                }
            }

            return bestTarget;
        }

        public bool IsEnemyInRange(EnemyBase enemy)
        {
            if (enemy == null || !enemy.IsAlive) return false;
            Vector3 diff = enemy.transform.position - transform.position;
            float effRange = EffectiveAttackRange;
            return (diff.x * diff.x + diff.z * diff.z) <= (effRange * effRange);
        }

        private void RotateHeadToward(Vector3 targetWorldPos, bool instant)
        {
            if (rotatingHead == null) return;

            Vector3 flatDir = targetWorldPos - rotatingHead.position;
            flatDir.y = 0f;
            if (flatDir.sqrMagnitude < 0.0001f) return;

            Quaternion targetRot = Quaternion.LookRotation(flatDir.normalized, Vector3.up);
            rotatingHead.rotation = instant
                ? targetRot
                : Quaternion.Slerp(rotatingHead.rotation, targetRot, aimRotationSpeed * Time.deltaTime);
        }

        private void FireAt(EnemyBase target)
        {
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;
            if (projectilePrefab == null || target == null || !target.IsAlive) return;

            Vector3 scaledOffset = new Vector3(
                firePointOffset.x * transform.lossyScale.x,
                firePointOffset.y * transform.lossyScale.y,
                firePointOffset.z * transform.lossyScale.z);
            Vector3 spawnPos = firePoint != null ? firePoint.position : transform.position + scaledOffset;
            GameObject projGo = Instantiate(projectilePrefab, spawnPos, Quaternion.identity);
            BasicProjectile projectile = projGo.GetComponent<BasicProjectile>();

            if (projectile == null)
            {
                Debug.LogError($"[TowerCombatController] Projectile prefab '{projectilePrefab.name}' is missing BasicProjectile.");
                Destroy(projGo);
                return;
            }

            float shotDamage = EffectiveAttackDamage;
            if (BonusDamageProvider != null)
            {
                shotDamage += Mathf.Max(0f, BonusDamageProvider.Invoke());
            }
            projectile.Initialize(target, shotDamage, projectileSpeed);
            if (activeProjectileSlowFraction > 0f && activeProjectileSlowDuration > 0f)
            {
                projectile.ConfigureOnHitSlow(activeProjectileSlowFraction, activeProjectileSlowDuration, activeProjectileSlowCap);
            }
            if (activeBlastRadius > 0f || activeArcherSkillMode != ArcherSkillMode.None)
            {
                projectile.ConfigureImpactEffects(
                    activeBlastRadius,
                    activeBlastAoEDamageMultiplier,
                    activeArcherSkillMode,
                    activePiercingExtraTargets,
                    activePiercingDamageMultiplier,
                    activePiercingSearchRadius,
                    activeArcherBonusDamage);
            }
            totalShotsFired++;
            OnAttackFired?.Invoke(target, projectile);
        }

        private void OnDrawGizmos()
        {
            if (!showRangeGizmo) return;

            Gizmos.color = rangeGizmoColor;
            DrawRangeCircle(transform.position + Vector3.up * 0.1f, attackRange, 48);
        }

        private static void DrawRangeCircle(Vector3 center, float radius, int segments)
        {
            float step = Mathf.PI * 2f / segments;
            Vector3 prev = center + new Vector3(radius, 0f, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float angle = i * step;
                Vector3 next = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                Gizmos.DrawLine(prev, next);
                prev = next;
            }
        }
    }
}
