using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Enemies;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Simple homing placeholder projectile that moves toward an EnemyBase target
    /// without physics complexity, applies damage on impact, and destroys itself cleanly.
    /// </summary>
    public class BasicProjectile : ProjectileBase
    {
        [Header("Projectile Settings (Temporary Prototype Defaults)")]
        [Tooltip("Travel speed in Unity units/sec (configurable prototype default).")]
        [Min(0.5f)]
        [SerializeField] private float speed = 14f;

        [Tooltip("Distance threshold for impact detection.")]
        [Min(0.05f)]
        [SerializeField] private float impactRadius = 0.25f;

        [Tooltip("Safety lifetime in seconds in case target tracking cannot finish.")]
        [Min(0.5f)]
        [SerializeField] private float maxLifetime = 5f;

        [Tooltip("Vertical aim offset toward the enemy's center mass.")]
        [SerializeField] private Vector3 targetAimOffset = new Vector3(0f, 0.6f, 0f);

        private EnemyBase target;
        private float damage;
        private float elapsedLifetime;
        private bool isInitialized;
        private bool hasImpacted;
        private bool wasDeflectedBySandstorm;
        private Vector3 deflectedVelocity;

        // Optional Task 17 impact effects (disabled by default for Level 1 single-target compatibility)
        private float blastAoERadius;
        private float blastAoEDamageMultiplier;
        private ArcherSkillMode archerSkillMode = ArcherSkillMode.None;
        private int piercingExtraTargets;
        private float piercingDamageMultiplier;
        private float piercingSearchRadius;
        private float archerBonusDamage;
        private float onHitSlowFraction;
        private float onHitSlowDuration;
        private float onHitSlowCap = 0.50f;

        public EnemyBase Target => target;
        public override float Speed => speed;
        public override float Damage => damage;
        public override bool IsInitialized => isInitialized;
        public bool HasImpacted => hasImpacted;
        public bool WasDeflectedBySandstorm => wasDeflectedBySandstorm;
        public float BlastAoERadius => blastAoERadius;
        public float BlastAoEDamageMultiplier => blastAoEDamageMultiplier;
        public ArcherSkillMode ActiveArcherSkillMode => archerSkillMode;
        public float OnHitSlowFraction => onHitSlowFraction;

        /// <summary>
        /// Configures an optional brief movement slow applied on primary target impact (e.g., Sandbinder Sand Bolt).
        /// </summary>
        public void ConfigureOnHitSlow(float slowFraction, float slowDuration, float slowCap = 0.50f)
        {
            onHitSlowFraction = Mathf.Max(0f, slowFraction);
            onHitSlowDuration = Mathf.Max(0f, slowDuration);
            onHitSlowCap = Mathf.Clamp(slowCap, 0.1f, 0.65f);
        }

        /// <summary>
        /// Configures optional Cannon Blast AoE or Archer enhancement effects on this projectile instance.
        /// Never called for Level 1 towers so Level 1 single-target behavior remains unchanged.
        /// </summary>
        public void ConfigureImpactEffects(
            float aoeRadius,
            float aoeDamageMult,
            ArcherSkillMode skillMode = ArcherSkillMode.None,
            int pierceTargets = 0,
            float pierceDmgMult = 0f,
            float pierceRadius = 0f,
            float bonusDmg = 0f)
        {
            blastAoERadius = Mathf.Max(0f, aoeRadius);
            blastAoEDamageMultiplier = Mathf.Max(0f, aoeDamageMult);
            archerSkillMode = skillMode;
            piercingExtraTargets = Mathf.Max(0, pierceTargets);
            piercingDamageMultiplier = Mathf.Max(0f, pierceDmgMult);
            piercingSearchRadius = Mathf.Max(0f, pierceRadius);
            archerBonusDamage = Mathf.Max(0f, bonusDmg);
        }

        /// <summary>
        /// Initializes this projectile with its target, raw damage, and optional speed override.
        /// </summary>
        public void Initialize(EnemyBase targetEnemy, float attackDamage, float speedOverride = -1f)
        {
            target = targetEnemy;
            damage = Mathf.Max(0f, attackDamage);
            if (speedOverride > 0f)
            {
                speed = speedOverride;
            }

            elapsedLifetime = 0f;
            hasImpacted = false;
            wasDeflectedBySandstorm = false;
            deflectedVelocity = Vector3.zero;
            onHitSlowFraction = 0f;
            onHitSlowDuration = 0f;
            onHitSlowCap = 0.50f;
            isInitialized = true;

            if (!IsTargetValid())
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
                return;
            }

            // Orient immediately toward the target so elongated projectiles (e.g. Normal Arrow) face forward on frame 1.
            Vector3 toTarget = (target.transform.position + targetAimOffset) - transform.position;
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(toTarget.normalized);
            }
        }

        private void Update()
        {
            if (!isInitialized || hasImpacted || PlayerBaseHealth.IsAnyBaseDefeated) return;

            elapsedLifetime += Time.deltaTime;
            if (elapsedLifetime >= maxLifetime)
            {
                Destroy(gameObject);
                return;
            }

            if (wasDeflectedBySandstorm)
            {
                transform.position += deflectedVelocity * Time.deltaTime;
                if (deflectedVelocity.sqrMagnitude > 0.0001f)
                {
                    transform.rotation = Quaternion.LookRotation(deflectedVelocity.normalized);
                }
                return;
            }

            if (!IsTargetValid())
            {
                Destroy(gameObject);
                return;
            }

            // Act II Sandstorm hazard deflection: pull projectile toward the storm's movement direction so it misses.
            IReadOnlyList<SandstormHazard> storms = SandstormHazard.ActiveSandstorms;
            if (storms != null && storms.Count > 0)
            {
                Vector3 myPos = transform.position;
                for (int i = 0; i < storms.Count; i++)
                {
                    SandstormHazard storm = storms[i];
                    if (storm == null) continue;
                    Vector3 diff = myPos - storm.transform.position;
                    float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                    if (flatDistSqr <= storm.Radius * storm.Radius)
                    {
                        Vector3 stormDir = storm.MoveDirection;
                        if (stormDir.sqrMagnitude < 0.0001f) stormDir = Vector3.right;
                        deflectedVelocity = stormDir.normalized * Mathf.Max(speed, storm.ProjectilePullStrength);
                        wasDeflectedBySandstorm = true;
                        target = null;
                        elapsedLifetime = Mathf.Max(elapsedLifetime, maxLifetime - 0.75f);
                        storm.NotifyProjectileDeflected(this);
                        transform.position += deflectedVelocity * Time.deltaTime;
                        transform.rotation = Quaternion.LookRotation(deflectedVelocity.normalized);
                        return;
                    }
                }
            }

            Vector3 targetPos = target.transform.position + targetAimOffset;
            Vector3 toTarget = targetPos - transform.position;
            float distance = toTarget.magnitude;
            float step = speed * Time.deltaTime;

            if (distance <= step + impactRadius)
            {
                Impact();
                return;
            }

            Vector3 dir = toTarget / distance;
            transform.position += dir * step;
            if (dir.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(dir);
            }
        }

        private bool IsTargetValid()
        {
            return target != null && target.IsAlive;
        }

        private void Impact()
        {
            if (hasImpacted || PlayerBaseHealth.IsAnyBaseDefeated) return;
            hasImpacted = true;

            Vector3 impactPos = IsTargetValid() ? target.transform.position : transform.position;
            EnemyBase primaryTarget = target;

            if (IsTargetValid())
            {
                primaryTarget.TakeDamage(damage);

                if (onHitSlowFraction > 0f && onHitSlowDuration > 0f && primaryTarget != null && primaryTarget.IsAlive && primaryTarget.Movement != null)
                {
                    primaryTarget.Movement.ApplyTemporarySlow(onHitSlowFraction, onHitSlowDuration, onHitSlowCap);
                }

                if ((archerSkillMode == ArcherSkillMode.FireArrow || archerSkillMode == ArcherSkillMode.HuntersMark)
                    && archerBonusDamage > 0f
                    && primaryTarget != null
                    && primaryTarget.IsAlive)
                {
                    primaryTarget.TakeDamage(archerBonusDamage);
                }
            }

            // Cannon Blast AoE splash (horizontal XZ radius around impact; excludes primary target which took direct hit)
            if (blastAoERadius > 0f && blastAoEDamageMultiplier > 0f)
            {
                float splashDamage = damage * blastAoEDamageMultiplier;
                if (splashDamage > 0f)
                {
                    ApplySplashDamage(impactPos, primaryTarget, blastAoERadius, splashDamage, maxTargets: int.MaxValue);
                }
            }

            // Provisional Archer Piercing Arrow (hits up to piercingExtraTargets nearest other enemies within search radius)
            if (archerSkillMode == ArcherSkillMode.PiercingArrow
                && piercingExtraTargets > 0
                && piercingDamageMultiplier > 0f
                && piercingSearchRadius > 0f)
            {
                float secondaryDamage = damage * piercingDamageMultiplier;
                if (secondaryDamage > 0f)
                {
                    ApplySplashDamage(impactPos, primaryTarget, piercingSearchRadius, secondaryDamage, maxTargets: piercingExtraTargets);
                }
            }

            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private static void ApplySplashDamage(
            Vector3 impactPos,
            EnemyBase excludeTarget,
            float radius,
            float splashDamage,
            int maxTargets)
        {
            IReadOnlyList<EnemyBase> active = EnemyBase.ActiveEnemies;
            if (active == null || active.Count == 0) return;

            float radiusSqr = radius * radius;
            List<(EnemyBase enemy, float distSqr)> candidates = new List<(EnemyBase, float)>();

            for (int i = 0; i < active.Count; i++)
            {
                EnemyBase candidate = active[i];
                if (candidate == null || !candidate.IsAlive || ReferenceEquals(candidate, excludeTarget)) continue;

                Vector3 diff = candidate.transform.position - impactPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr <= radiusSqr)
                {
                    candidates.Add((candidate, flatDistSqr));
                }
            }

            if (candidates.Count == 0) return;

            if (candidates.Count > 1 && maxTargets < candidates.Count)
            {
                candidates.Sort((a, b) => a.distSqr.CompareTo(b.distSqr));
            }

            int hitCount = Mathf.Min(maxTargets, candidates.Count);
            for (int i = 0; i < hitCount; i++)
            {
                EnemyBase enemy = candidates[i].enemy;
                if (enemy != null && enemy.IsAlive)
                {
                    enemy.TakeDamage(splashDamage);
                }
            }
        }
    }
}
