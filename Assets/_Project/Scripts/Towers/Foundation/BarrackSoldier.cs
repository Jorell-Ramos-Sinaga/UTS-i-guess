using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Combat;
using Crystalforge.Gameplay.Enemies;

namespace Crystalforge.Gameplay.Towers
{
    public enum SoldierBehaviorState
    {
        Patrolling = 0,
        Chasing = 1,
        Attacking = 2,
        Dead = 3
    }

    /// <summary>
    /// Modular Barrack Level 1 Soldier unit.
    /// Patrols around its Barrack's guard center, detects and chases valid enemies inside its guard radius
    /// (strictly clamped to never leave the guard radius), performs single-target melee attacks
    /// (multiple soldiers can attack the same enemy simultaneously), physically obstructs enemies via
    /// IPathObstruction, and survives independently if its parent Barrack is destroyed.
    /// </summary>
    public class BarrackSoldier : MonoBehaviour, IPathObstruction
    {
        private static readonly List<BarrackSoldier> activeSoldiers = new List<BarrackSoldier>();
        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");

        [Header("Soldier Stats (Provisional Prototype Defaults — NOT Final Balance)")]
        [Min(1f)]
        [SerializeField] private float maxHp = 20f;
        [Min(0.1f)]
        [SerializeField] private float meleeDamage = 3f;
        [Min(0.05f)]
        [SerializeField] private float attackInterval = 1.2f;
        [Min(0.2f)]
        [SerializeField] private float meleeRange = 1.0f;
        [Min(0.2f)]
        [SerializeField] private float moveSpeed = 3.5f;

        [Header("Obstruction & Movement Settings")]
        [Min(0.1f)]
        [SerializeField] private float blockRadius = 0.55f;
        [SerializeField] private float rotationSpeed = 12f;
        [SerializeField] private float separationRadius = 0.65f;
        [SerializeField] private float separationStrength = 1.6f;
        [SerializeField] private float patrolPauseDuration = 0.75f;

        [Header("Placeholder Hit Feedback")]
        [SerializeField] private Color hitFlashColor = Color.white;
        [SerializeField] private float hitFlashDuration = 0.10f;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private float currentHp = 20f;
        [SerializeField] private SoldierBehaviorState state = SoldierBehaviorState.Patrolling;
        [SerializeField] private bool parentBarrackDestroyed;

        private Vector3 guardCenter;
        private float guardRadius = 4f;
        private int slotIndex;
        private bool isInitialized;
        private bool isAlive;
        private EnemyBase currentTarget;
        private float attackCooldown;
        private Vector3 patrolTarget;
        private float patrolPauseTimer;
        private int patrolStep;
        private float activeDamageProtectionFraction;
        private float activeDamageProtectionRemaining;

        private Renderer[] cachedRenderers;
        private MaterialPropertyBlock hitFlashBlock;
        private Coroutine hitFlashCoroutine;

        public static IReadOnlyList<BarrackSoldier> ActiveSoldiers => activeSoldiers;

        public float MaxHp => maxHp;
        public float CurrentHp => currentHp;
        public float MeleeDamage => meleeDamage;
        public float AttackInterval => attackInterval;
        public float MeleeRange => meleeRange;
        public float MoveSpeed => moveSpeed;
        public Vector3 GuardCenter => guardCenter;
        public float GuardRadius => guardRadius;
        public bool IsAlive => isAlive && currentHp > 0f;
        public bool HasDamageProtection => activeDamageProtectionRemaining > 0f && activeDamageProtectionFraction > 0.0001f;
        public float ActiveDamageProtectionFraction => HasDamageProtection ? activeDamageProtectionFraction : 0f;
        public float DamageProtectionRemaining => Mathf.Max(0f, activeDamageProtectionRemaining);
        public bool ParentBarrackDestroyed => parentBarrackDestroyed;
        public SoldierBehaviorState State => state;
        public EnemyBase CurrentTarget => currentTarget;
        public ObstructionKind Kind => ObstructionKind.Soldier;
        public Vector3 Position => transform.position;
        public float BlockRadius => blockRadius;

        public event Action<BarrackSoldier, float> OnDamaged;
        public event Action<BarrackSoldier> OnDied;
        public event Action<BarrackSoldier, EnemyBase> OnAttackedEnemy;

        private void Awake()
        {
            cachedRenderers = GetComponentsInChildren<Renderer>(true);
        }

        private void OnEnable()
        {
            if (!activeSoldiers.Contains(this))
            {
                activeSoldiers.Add(this);
            }
            if (isInitialized && IsAlive)
            {
                PathObstructionRegistry.Register(this);
            }
        }

        private void OnDisable()
        {
            activeSoldiers.Remove(this);
            PathObstructionRegistry.Unregister(this);
        }

        /// <summary>
        /// Initializes this soldier with its guard boundary and configurable stats from BarrackTower.
        /// </summary>
        public void Initialize(
            Vector3 homeCenter,
            float homeGuardRadius,
            int assignedSlotIndex,
            float configuredHp,
            float configuredDamage,
            float configuredAttackInterval,
            float configuredMeleeRange,
            float configuredMoveSpeed)
        {
            guardCenter = new Vector3(homeCenter.x, 0f, homeCenter.z);
            guardRadius = Mathf.Max(0.5f, homeGuardRadius);
            slotIndex = assignedSlotIndex;

            maxHp = Mathf.Max(1f, configuredHp);
            meleeDamage = Mathf.Max(0.1f, configuredDamage);
            attackInterval = Mathf.Max(0.05f, configuredAttackInterval);
            meleeRange = Mathf.Max(0.2f, configuredMeleeRange);
            moveSpeed = Mathf.Max(0.2f, configuredMoveSpeed);

            currentHp = maxHp;
            isAlive = true;
            isInitialized = true;
            parentBarrackDestroyed = false;
            currentTarget = null;
            attackCooldown = 0f;
            state = SoldierBehaviorState.Patrolling;
            patrolStep = 0;
            patrolPauseTimer = 0f;
            activeDamageProtectionFraction = 0f;
            activeDamageProtectionRemaining = 0f;

            // Clamp starting position strictly within guardRadius
            transform.position = ClampToGuardRadius(transform.position);
            patrolTarget = PushOutsideBuildings(ComputeNextPatrolPoint());
            transform.position = PushOutsideBuildings(transform.position);

            PathObstructionRegistry.Register(this);
        }

        /// <summary>
        /// Applies upgraded Barrack soldier stats to an already-deployed living soldier,
        /// adding any max HP increase to current HP without resetting damage already taken.
        /// </summary>
        public void ApplyUpgradeStats(BarrackConfig upgradedCfg)
        {
            if (!IsAlive) return;

            float newMaxHp = Mathf.Max(1f, upgradedCfg.soldierMaxHp);
            float hpDelta = Mathf.Max(0f, newMaxHp - maxHp);
            maxHp = newMaxHp;
            currentHp = Mathf.Min(maxHp, currentHp + hpDelta);

            guardRadius = Mathf.Max(0.5f, upgradedCfg.guardRadius);
            meleeDamage = Mathf.Max(0.1f, upgradedCfg.soldierMeleeDamage);
            attackInterval = Mathf.Max(0.05f, upgradedCfg.soldierAttackInterval);
            meleeRange = Mathf.Max(0.2f, upgradedCfg.soldierMeleeRange);
            moveSpeed = Mathf.Max(0.2f, upgradedCfg.soldierMoveSpeed);
            attackCooldown = Mathf.Min(attackCooldown, attackInterval);
        }

        /// <summary>
        /// Called when the parent Barrack is destroyed. The soldier survives, stops expecting
        /// regeneration, and retains its original guardCenter and guardRadius permanently.
        /// </summary>
        public void NotifyBarrackDestroyed()
        {
            parentBarrackDestroyed = true;
        }

        /// <summary>
        /// Grants temporary damage reduction (e.g., from Sandguard Bastion's Buried/Reinforced Fortress).
        /// Strictly clamped <= 0.75f so soldiers never become invulnerable.
        /// </summary>
        public void ApplyTemporaryDamageProtection(float reductionFraction, float durationSeconds)
        {
            if (!IsAlive || durationSeconds <= 0f || reductionFraction <= 0f) return;
            float clamped = Mathf.Clamp(reductionFraction, 0f, 0.75f);
            if (!HasDamageProtection || clamped >= activeDamageProtectionFraction)
            {
                activeDamageProtectionFraction = clamped;
            }
            activeDamageProtectionRemaining = Mathf.Max(activeDamageProtectionRemaining, durationSeconds);
        }

        /// <summary>
        /// Applies incoming enemy damage to this soldier. Kills and removes the soldier at 0 HP.
        /// </summary>
        public float TakeDamage(float amount)
        {
            if (!IsAlive || amount <= 0f) return 0f;

            float effectiveDamage = HasDamageProtection
                ? amount * (1f - activeDamageProtectionFraction)
                : amount;
            if (effectiveDamage <= 0f) return 0f;

            float previous = currentHp;
            currentHp = Mathf.Max(0f, currentHp - effectiveDamage);
            float applied = previous - currentHp;
            if (applied <= 0f) return 0f;

            OnDamaged?.Invoke(this, applied);

            if (currentHp <= 0f)
            {
                Die();
                return applied;
            }

            if (isActiveAndEnabled)
            {
                TriggerHitFlash();
            }

            return applied;
        }

        private void Update()
        {
            if (!isInitialized || !IsAlive) return;

            if (PlayerBaseHealth.IsAnyBaseDefeated)
            {
                return;
            }

            if (attackCooldown > 0f)
            {
                attackCooldown = Mathf.Max(0f, attackCooldown - Time.deltaTime);
            }

            if (activeDamageProtectionRemaining > 0f)
            {
                activeDamageProtectionRemaining = Mathf.Max(0f, activeDamageProtectionRemaining - Time.deltaTime);
                if (activeDamageProtectionRemaining <= 0f)
                {
                    activeDamageProtectionFraction = 0f;
                }
            }

            // Validate existing target or acquire nearest valid living enemy inside guardRadius
            if (!IsTargetValidAndInGuardRadius(currentTarget))
            {
                currentTarget = FindNearestEnemyInGuardRadius();
            }

            if (currentTarget != null)
            {
                HandleCombatBehavior();
            }
            else
            {
                HandlePatrolBehavior();
            }
        }

        private void HandleCombatBehavior()
        {
            Vector3 myPos = transform.position;
            Vector3 targetPos = currentTarget.transform.position;
            Vector3 toTarget = new Vector3(targetPos.x - myPos.x, 0f, targetPos.z - myPos.z);
            float dist = toTarget.magnitude;

            if (dist > 0.001f)
            {
                FaceDirection(toTarget);
            }

            if (dist <= meleeRange)
            {
                state = SoldierBehaviorState.Attacking;

                if (attackCooldown <= 0f)
                {
                    EnemyBase victim = currentTarget;
                    victim.TakeDamage(meleeDamage);
                    attackCooldown = attackInterval;
                    OnAttackedEnemy?.Invoke(this, victim);

                    // Immediately search for another valid enemy inside guardRadius if this target just died
                    if (!IsTargetValidAndInGuardRadius(currentTarget))
                    {
                        currentTarget = FindNearestEnemyInGuardRadius();
                        if (currentTarget == null)
                        {
                            state = SoldierBehaviorState.Patrolling;
                        }
                    }
                }
            }
            else
            {
                state = SoldierBehaviorState.Chasing;
                Vector3 desiredDir = toTarget / dist;
                Vector3 separation = ComputeSiblingSeparation();
                Vector3 combined = desiredDir + separation * 0.45f;
                combined.y = 0f;
                if (combined.sqrMagnitude < 0.0001f) combined = desiredDir;

                float step = Mathf.Min(moveSpeed * Time.deltaTime, Mathf.Max(0f, dist - meleeRange * 0.85f));
                Vector3 nextPos = myPos + combined.normalized * step;
                transform.position = PushOutsideBuildings(ClampToGuardRadius(nextPos));
            }
        }

        private void HandlePatrolBehavior()
        {
            state = SoldierBehaviorState.Patrolling;

            if (patrolPauseTimer > 0f)
            {
                patrolPauseTimer -= Time.deltaTime;
                return;
            }

            Vector3 myPos = transform.position;
            Vector3 toPoint = new Vector3(patrolTarget.x - myPos.x, 0f, patrolTarget.z - myPos.z);
            float dist = toPoint.magnitude;

            if (dist <= 0.15f)
            {
                patrolPauseTimer = patrolPauseDuration;
                patrolTarget = PushOutsideBuildings(ComputeNextPatrolPoint());
                return;
            }

            Vector3 dir = toPoint / dist;
            FaceDirection(dir);
            float step = Mathf.Min(moveSpeed * 0.65f * Time.deltaTime, dist);
            transform.position = PushOutsideBuildings(ClampToGuardRadius(myPos + dir * step));
        }

        /// <summary>
        /// Ensures soldiers never clip, rally, or stand inside Barrack buildings or other solid tower structures.
        /// </summary>
        public Vector3 PushOutsideBuildings(Vector3 candidatePos)
        {
            Vector3 p = candidatePos;
            float soldierRadius = Mathf.Max(0.65f, blockRadius);

            // 1. Keep outside own Barrack building footprint at guardCenter
            Vector3 fromCenter = new Vector3(p.x - guardCenter.x, 0f, p.z - guardCenter.z);
            float minBarrackClearance = 2.05f;
            float distCenter = fromCenter.magnitude;
            if (distCenter < minBarrackClearance)
            {
                Vector3 dir = distCenter > 0.001f
                    ? fromCenter / distCenter
                    : Quaternion.Euler(0f, slotIndex * 120f + 30f, 0f) * Vector3.forward;
                p.x = guardCenter.x + dir.x * minBarrackClearance;
                p.z = guardCenter.z + dir.z * minBarrackClearance;
            }

            // 2. Keep outside any placed Tower / Building collider footprint
            TowerPlacementController placer = FindAnyObjectByType<TowerPlacementController>();
            if (placer != null && placer.PlacedTowers != null)
            {
                for (int i = 0; i < placer.PlacedTowers.Count; i++)
                {
                    TowerBase bldg = placer.PlacedTowers[i];
                    if (bldg == null) continue;
                    Vector3 bp = bldg.transform.position;
                    float buildingRadius = 1.45f;
                    Collider col = bldg.GetComponent<Collider>();
                    if (col != null)
                    {
                        Bounds b = col.bounds;
                        buildingRadius = Mathf.Max(buildingRadius, Mathf.Max(b.extents.x, b.extents.z));
                    }
                    float minDist = buildingRadius + soldierRadius;
                    Vector3 delta = new Vector3(p.x - bp.x, 0f, p.z - bp.z);
                    float d = delta.magnitude;
                    if (d < minDist)
                    {
                        Vector3 pushDir = d > 0.001f ? delta / d : Vector3.forward;
                        p.x = bp.x + pushDir.x * minDist;
                        p.z = bp.z + pushDir.z * minDist;
                    }
                }
            }

            return p;
        }

        private EnemyBase FindNearestEnemyInGuardRadius()
        {
            IReadOnlyList<EnemyBase> candidates = EnemyBase.ActiveEnemies;
            if (candidates == null || candidates.Count == 0) return null;

            float guardSqr = guardRadius * guardRadius;
            Vector3 myPos = transform.position;
            EnemyBase best = null;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                EnemyBase enemy = candidates[i];
                if (enemy == null || !enemy.IsAlive || enemy.IsInvulnerable) continue;

                Vector3 ePos = enemy.transform.position;
                float dxGuard = ePos.x - guardCenter.x;
                float dzGuard = ePos.z - guardCenter.z;
                if ((dxGuard * dxGuard + dzGuard * dzGuard) > guardSqr) continue;

                float dxMe = ePos.x - myPos.x;
                float dzMe = ePos.z - myPos.z;
                float distToMeSqr = dxMe * dxMe + dzMe * dzMe;
                if (distToMeSqr < bestDistSqr)
                {
                    best = enemy;
                    bestDistSqr = distToMeSqr;
                }
            }

            return best;
        }

        private bool IsTargetValidAndInGuardRadius(EnemyBase enemy)
        {
            if (enemy == null || !enemy.IsAlive) return false;
            Vector3 ePos = enemy.transform.position;
            float dx = ePos.x - guardCenter.x;
            float dz = ePos.z - guardCenter.z;
            return (dx * dx + dz * dz) <= (guardRadius * guardRadius);
        }

        private Vector3 ClampToGuardRadius(Vector3 worldPos)
        {
            Vector3 offset = new Vector3(worldPos.x - guardCenter.x, 0f, worldPos.z - guardCenter.z);
            float maxDist = Mathf.Max(0.1f, guardRadius - 0.01f);
            if (offset.sqrMagnitude > maxDist * maxDist)
            {
                offset = offset.normalized * maxDist;
            }
            return new Vector3(guardCenter.x + offset.x, 0f, guardCenter.z + offset.z);
        }

        private Vector3 ComputeNextPatrolPoint()
        {
            // Keep each soldier patrolling cleanly inside guardRadius with deterministic spread
            float baseAngleDeg = slotIndex * 120f + (patrolStep % 4) * 55f;
            patrolStep++;
            float rad = baseAngleDeg * Mathf.Deg2Rad;
            float radius = Mathf.Clamp(guardRadius * 0.45f, 0.85f, Mathf.Max(0.85f, guardRadius * 0.65f));
            Vector3 candidate = guardCenter + new Vector3(Mathf.Cos(rad) * radius, 0f, Mathf.Sin(rad) * radius);
            return ClampToGuardRadius(candidate);
        }

        private Vector3 ComputeSiblingSeparation()
        {
            Vector3 push = Vector3.zero;
            Vector3 myPos = transform.position;
            float sepSqr = separationRadius * separationRadius;

            for (int i = 0; i < activeSoldiers.Count; i++)
            {
                BarrackSoldier other = activeSoldiers[i];
                if (other == null || other == this || !other.IsAlive) continue;

                Vector3 diff = myPos - other.transform.position;
                diff.y = 0f;
                float distSqr = diff.sqrMagnitude;
                if (distSqr < sepSqr && distSqr > 0.0001f)
                {
                    float dist = Mathf.Sqrt(distSqr);
                    push += (diff / dist) * ((separationRadius - dist) / separationRadius);
                }
            }

            return push * separationStrength;
        }

        private void FaceDirection(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
        }

        private void Die()
        {
            if (!isAlive) return;
            isAlive = false;
            state = SoldierBehaviorState.Dead;
            currentTarget = null;

            activeSoldiers.Remove(this);
            PathObstructionRegistry.Unregister(this);

            Material popMat = (cachedRenderers != null && cachedRenderers.Length > 0 && cachedRenderers[0] != null)
                ? cachedRenderers[0].sharedMaterial
                : null;
            PlaceholderDeathPop.Spawn(transform.position, popMat);

            Debug.Log($"[BarrackSoldier] {name} defeated in combat.");
            OnDied?.Invoke(this);

            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void TriggerHitFlash()
        {
            if (cachedRenderers == null || cachedRenderers.Length == 0) return;
            if (hitFlashCoroutine != null) StopCoroutine(hitFlashCoroutine);
            hitFlashCoroutine = StartCoroutine(HitFlashRoutine());
        }

        private IEnumerator HitFlashRoutine()
        {
            hitFlashBlock ??= new MaterialPropertyBlock();
            hitFlashBlock.SetColor(BaseColorPropertyId, hitFlashColor);
            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                if (cachedRenderers[i] != null) cachedRenderers[i].SetPropertyBlock(hitFlashBlock);
            }

            yield return new WaitForSeconds(hitFlashDuration);

            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                if (cachedRenderers[i] != null) cachedRenderers[i].SetPropertyBlock(null);
            }
            hitFlashCoroutine = null;
        }
    }
}
