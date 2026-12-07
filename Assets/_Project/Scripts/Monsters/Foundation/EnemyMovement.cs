using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Combat;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Moves an enemy strictly along an ArenaPath waypoint sequence from Spawn (index 0)
    /// to Base (final index) without cutting corners or skipping waypoints.
    /// Independent from enemy-specific abilities.
    /// </summary>
    public class EnemyMovement : MonoBehaviour
    {
        [Header("Movement Settings")]
        [SerializeField] private float moveSpeed = 3f;
        [SerializeField] private float rotationSpeed = 12f;
        [SerializeField] private float waypointArrivalEpsilon = 0.001f;

        [Header("Obstruction Combat (Provisional Prototype Defaults — NOT Final Balance)")]
        [Tooltip("Damage dealt per attack against a valid Barrack or Soldier target.")]
        [Min(0.1f)]
        [SerializeField] private float obstructionAttackDamage = 4f;
        [Tooltip("Seconds between melee attacks against a valid Barrack or Soldier target.")]
        [Min(0.05f)]
        [SerializeField] private float obstructionAttackInterval = 1.0f;
        [Tooltip("Extra forward detection padding beyond combined physical radii to stop for a physical blocker.")]
        [Min(0.1f)]
        [SerializeField] private float obstructionEngagePadding = 0.55f;
        [Tooltip("Maximum horizontal XZ surface-to-surface attack range against Barracks and Soldiers (independent of path blocking).")]
        [Min(0.2f)]
        [SerializeField] private float enemyAttackRange = 1.5f;
        [Tooltip("Provisional horizontal XZ physical radius of the enemy (prototype default — NOT final per-archetype dimension).")]
        [Min(0f)]
        [SerializeField] private float physicalRadius = 0.45f;

        private EnemyBase enemyBase;
        private IReadOnlyList<Vector3> waypoints;
        private int targetWaypointIndex;
        private bool isMoving;
        private bool hasReachedBase;
        private float distanceTraveled;
        private float totalRouteLength;
        private bool isBlockedByObstruction;
        private IPathObstruction currentObstruction;
        private IPathObstruction currentAttackTarget;
        private float obstructionAttackCooldown;
        private int maxBarrackPhasesPerJourney;
        private int remainingBarrackPhases;
        private int usedBarrackPhasesThisJourney;
        private float barrackPhaseRechargeCooldown;
        private float barrackPhaseRechargeTimer;
        private IPathObstruction activePhasedBarrack;
        private float activeSlowFraction;
        private float activeSlowRemaining;
        private float activeSpeedBoostMultiplier = 1f;
        private float activeSpeedBoostRemaining;

        public float MoveSpeed => moveSpeed;
        public float ActiveSlowFraction => activeSlowRemaining > 0f ? activeSlowFraction : 0f;
        public float ActiveSpeedBoostMultiplier => activeSpeedBoostRemaining > 0f ? activeSpeedBoostMultiplier : 1f;
        public float EffectiveMoveSpeed => Mathf.Max(0.1f, moveSpeed * (1f - ActiveSlowFraction) * ActiveSpeedBoostMultiplier);
        public bool IsSlowed => activeSlowRemaining > 0f && activeSlowFraction > 0.0001f;
        public bool IsSpeedBoosted => activeSpeedBoostRemaining > 0f && activeSpeedBoostMultiplier > 1.0001f;
        public int CurrentWaypointIndex => targetWaypointIndex;
        public int WaypointCount => waypoints != null ? waypoints.Count : 0;
        public bool IsMoving => isMoving;
        public bool HasReachedBase => hasReachedBase;
        public float PathProgressDistance => distanceTraveled;
        public float TotalRouteLength => totalRouteLength;
        public bool IsBlockedByObstruction => isBlockedByObstruction;
        public IPathObstruction CurrentObstruction => currentObstruction;
        public IPathObstruction CurrentAttackTarget => currentAttackTarget;
        public float ObstructionAttackDamage => obstructionAttackDamage;
        public float ObstructionAttackInterval => obstructionAttackInterval;
        public float ObstructionEngagePadding => obstructionEngagePadding;
        public float EnemyAttackRange => enemyAttackRange;
        public float PhysicalRadius => Mathf.Max(0f, physicalRadius);
        public int MaxBarrackPhasesPerJourney => maxBarrackPhasesPerJourney;
        public int RemainingBarrackPhases => remainingBarrackPhases;
        public int UsedBarrackPhasesThisJourney => usedBarrackPhasesThisJourney;
        public IPathObstruction ActivePhasedBarrack => activePhasedBarrack;

        public event Action<IPathObstruction> OnPhasedThroughBarrack;

        private void OnValidate()
        {
            moveSpeed = Mathf.Max(0.1f, moveSpeed);
            obstructionAttackDamage = Mathf.Max(0.1f, obstructionAttackDamage);
            obstructionAttackInterval = Mathf.Max(0.05f, obstructionAttackInterval);
            obstructionEngagePadding = Mathf.Max(0.1f, obstructionEngagePadding);
            enemyAttackRange = Mathf.Max(0.2f, enemyAttackRange);
            physicalRadius = Mathf.Max(0f, physicalRadius);
        }

        private void Awake()
        {
            enemyBase = GetComponent<EnemyBase>();
            physicalRadius = Mathf.Max(0f, physicalRadius);
        }

        /// <summary>
        /// Fired once when the enemy reaches the final waypoint (Base).
        /// </summary>
        public event Action OnReachedBase;

        /// <summary>
        /// Configures this enemy to follow the given ArenaPath starting at waypoint 0 (Spawn).
        /// </summary>
        public void Initialize(ArenaPath arenaPath, float speed)
        {
            InitializeAtPathDistance(arenaPath, speed, 0f);
        }

        /// <summary>
        /// Configures this enemy to follow ArenaPath starting at a clamped distance along the path centerline
        /// (0 = Spawn; > 0 = mid-path summon near a Boss while staying strictly on valid path segments).
        /// </summary>
        public void InitializeAtPathDistance(ArenaPath arenaPath, float speed, float startDistanceAlongPath)
        {
            moveSpeed = Mathf.Max(0.1f, speed);
            hasReachedBase = false;
            isMoving = false;
            distanceTraveled = 0f;
            totalRouteLength = 0f;
            isBlockedByObstruction = false;
            currentObstruction = null;
            currentAttackTarget = null;
            obstructionAttackCooldown = 0f;
            activeSlowFraction = 0f;
            activeSlowRemaining = 0f;
            activeSpeedBoostMultiplier = 1f;
            activeSpeedBoostRemaining = 0f;
            ResetPhaseJourneyState();

            if (arenaPath == null || !arenaPath.IsValidRoute())
            {
                Debug.LogError($"[EnemyMovement] {name}: cannot initialize with a null or invalid ArenaPath.");
                waypoints = null;
                return;
            }

            totalRouteLength = arenaPath.TotalLength;

            IReadOnlyList<Vector3> source = arenaPath.GetWaypointPositions();
            Vector3[] routeCopy = new Vector3[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                routeCopy[i] = source[i];
            }

            waypoints = routeCopy;

            if (startDistanceAlongPath > 0.0001f
                && arenaPath.TryEvaluateAtDistance(startDistanceAlongPath, out Vector3 midPos, out int nextWp, out float clampedDist))
            {
                transform.position = midPos;
                targetWaypointIndex = Mathf.Clamp(nextWp, 1, waypoints.Count - 1);
                distanceTraveled = clampedDist;
            }
            else
            {
                transform.position = waypoints[0];
                targetWaypointIndex = 1;
                distanceTraveled = 0f;
            }

            if (waypoints.Count > 1 && targetWaypointIndex < waypoints.Count)
            {
                Vector3 initialDir = waypoints[targetWaypointIndex] - transform.position;
                if (initialDir.sqrMagnitude < 0.0001f && targetWaypointIndex + 1 < waypoints.Count)
                {
                    initialDir = waypoints[targetWaypointIndex + 1] - transform.position;
                }
                FaceDirection(initialDir, instant: true);
                isMoving = !PlayerBaseHealth.IsAnyBaseDefeated;
            }
            else
            {
                if (!PlayerBaseHealth.IsAnyBaseDefeated)
                {
                    CompleteJourney();
                }
            }
        }

        /// <summary>
        /// Configures and resets per-journey BarrackTower phase-through charges (1 for Wraith, 0 for others).
        /// Optional rechargeCooldownSeconds > 0 enables SandWraith repeatable phase-through after cooldown.
        /// </summary>
        public void ConfigureBarrackPhaseThrough(int maxBarrackPhases, float rechargeCooldownSeconds = 0f)
        {
            maxBarrackPhasesPerJourney = Mathf.Max(0, maxBarrackPhases);
            barrackPhaseRechargeCooldown = Mathf.Max(0f, rechargeCooldownSeconds);
            ResetPhaseJourneyState();
        }

        private void ResetPhaseJourneyState()
        {
            remainingBarrackPhases = maxBarrackPhasesPerJourney;
            usedBarrackPhasesThisJourney = 0;
            barrackPhaseRechargeTimer = 0f;
            activePhasedBarrack = null;
        }

        public void SetObstructionAttackDamage(float newDamage)
        {
            obstructionAttackDamage = Mathf.Max(0.1f, newDamage);
        }

        public void SetMoveSpeed(float speed)
        {
            moveSpeed = Mathf.Max(0.1f, speed);
        }

        /// <summary>
        /// Applies a temporary movement slow along the path without teleporting or shoving the enemy.
        /// Respects maxSlowCap (default 0.50 = 50% max slow).
        /// </summary>
        public void ApplyTemporarySlow(float slowFraction, float durationSeconds, float maxSlowCap = 0.50f)
        {
            if (durationSeconds <= 0f || slowFraction <= 0f) return;
            float safeCap = Mathf.Clamp(maxSlowCap, 0.05f, 0.75f);
            float clamped = Mathf.Clamp(slowFraction, 0f, safeCap);
            if (activeSlowRemaining <= 0f || clamped >= activeSlowFraction)
            {
                activeSlowFraction = Mathf.Min(clamped, safeCap);
            }
            activeSlowRemaining = Mathf.Max(activeSlowRemaining, durationSeconds);
        }

        /// <summary>
        /// Applies a temporary movement speed boost along the path (e.g., CrystalAnchor ahead aura or CorruptedKing support).
        /// </summary>
        public void ApplyTemporarySpeedBoost(float boostMultiplier, float durationSeconds)
        {
            if (durationSeconds <= 0f || boostMultiplier <= 1.0001f) return;
            float clamped = Mathf.Clamp(boostMultiplier, 1.0f, 2.0f);
            if (activeSpeedBoostRemaining <= 0f || clamped >= activeSpeedBoostMultiplier)
            {
                activeSpeedBoostMultiplier = clamped;
            }
            activeSpeedBoostRemaining = Mathf.Max(activeSpeedBoostRemaining, durationSeconds);
        }

        /// <summary>
        /// Moves/teleports this enemy cleanly to a clamped distance along its AssignedPath (e.g., Afterimage death pull).
        /// </summary>
        public bool TeleportToPathDistance(float targetPathDistance)
        {
            if (hasReachedBase || enemyBase == null || enemyBase.AssignedPath == null) return false;
            ArenaPath path = enemyBase.AssignedPath;
            if (!path.IsValidRoute() || waypoints == null || waypoints.Count < 2) return false;

            float maxAllowed = Mathf.Max(0f, path.TotalLength - 0.5f);
            float clampedTarget = Mathf.Clamp(targetPathDistance, 0f, maxAllowed);
            if (!path.TryEvaluateAtDistance(clampedTarget, out Vector3 newPos, out int nextWp, out float evaluatedDist))
            {
                return false;
            }

            transform.position = newPos;
            targetWaypointIndex = Mathf.Clamp(nextWp, 1, waypoints.Count - 1);
            distanceTraveled = evaluatedDist;
            return true;
        }

        public void StopMovement()
        {
            isMoving = false;
        }

        public void ResumeMovement()
        {
            if (hasReachedBase || PlayerBaseHealth.IsAnyBaseDefeated) return;
            if (waypoints != null && targetWaypointIndex < waypoints.Count)
            {
                isMoving = true;
            }
        }

        /// <summary>
        /// Advances this enemy forward along its AssignedPath by forwardDistance (e.g., IceWraith single blink),
        /// clamped safely before the Base so it never leaves the valid route.
        /// </summary>
        public bool BlinkForwardAlongPath(float forwardDistance)
        {
            if (hasReachedBase || forwardDistance <= 0f || enemyBase == null || enemyBase.AssignedPath == null) return false;
            ArenaPath path = enemyBase.AssignedPath;
            if (!path.IsValidRoute() || waypoints == null || waypoints.Count < 2) return false;

            float maxAllowed = Mathf.Max(distanceTraveled, path.TotalLength - 0.5f);
            float targetDist = Mathf.Clamp(distanceTraveled + forwardDistance, distanceTraveled, maxAllowed);
            if (!path.TryEvaluateAtDistance(targetDist, out Vector3 newPos, out int nextWp, out float clampedDist))
            {
                return false;
            }

            transform.position = newPos;
            targetWaypointIndex = Mathf.Clamp(nextWp, 1, waypoints.Count - 1);
            distanceTraveled = clampedDist;
            return true;
        }

        private void Update()
        {
            if (hasReachedBase) return;
            if (enemyBase != null && !enemyBase.IsAlive)
            {
                isBlockedByObstruction = false;
                currentObstruction = null;
                currentAttackTarget = null;
                return;
            }

            if (PlayerBaseHealth.IsAnyBaseDefeated)
            {
                StopMovement();
                isBlockedByObstruction = false;
                currentObstruction = null;
                currentAttackTarget = null;
                return;
            }

            if (obstructionAttackCooldown > 0f)
            {
                obstructionAttackCooldown = Mathf.Max(0f, obstructionAttackCooldown - Time.deltaTime);
            }

            if (activeSlowRemaining > 0f)
            {
                activeSlowRemaining = Mathf.Max(0f, activeSlowRemaining - Time.deltaTime);
                if (activeSlowRemaining <= 0f)
                {
                    activeSlowFraction = 0f;
                }
            }

            if (activeSpeedBoostRemaining > 0f)
            {
                activeSpeedBoostRemaining = Mathf.Max(0f, activeSpeedBoostRemaining - Time.deltaTime);
                if (activeSpeedBoostRemaining <= 0f)
                {
                    activeSpeedBoostMultiplier = 1f;
                }
            }

            if (barrackPhaseRechargeCooldown > 0f
                && remainingBarrackPhases < maxBarrackPhasesPerJourney
                && activePhasedBarrack == null)
            {
                barrackPhaseRechargeTimer += Time.deltaTime;
                if (barrackPhaseRechargeTimer >= barrackPhaseRechargeCooldown)
                {
                    barrackPhaseRechargeTimer = 0f;
                    remainingBarrackPhases = Mathf.Min(maxBarrackPhasesPerJourney, remainingBarrackPhases + 1);
                }
            }

            // 1. Physical forward-path obstruction check (only while moving along a valid path).
            // Detection depends strictly on physical path geometry (independent of enemyAttackRange).
            float safePhysicalRadius = PhysicalRadius;
            IPathObstruction outOfRangeBlocker = null;
            float maxAdvanceBeforeBlocker = float.PositiveInfinity;

            if (isMoving && waypoints != null && targetWaypointIndex < waypoints.Count)
            {
                Vector3 forwardDir = GetForwardPathDirection();

                if (activePhasedBarrack != null
                    && HasClearedPhasedBarrack(transform.position, forwardDir, safePhysicalRadius, activePhasedBarrack))
                {
                    activePhasedBarrack = null;
                }

                IPathObstruction nearestBlocker = PathObstructionRegistry.FindNearestBlockingObstruction(
                    transform.position,
                    forwardDir,
                    obstructionEngagePadding,
                    safePhysicalRadius,
                    activePhasedBarrack);

                // Wraith Phase Through: consume at most once per journey ONLY against a BarrackTower (never BarrackSoldier).
                if (nearestBlocker != null
                    && nearestBlocker.Kind == ObstructionKind.Barrack
                    && remainingBarrackPhases > 0
                    && activePhasedBarrack == null)
                {
                    remainingBarrackPhases--;
                    usedBarrackPhasesThisJourney++;
                    activePhasedBarrack = nearestBlocker;
                    OnPhasedThroughBarrack?.Invoke(nearestBlocker);

                    nearestBlocker = PathObstructionRegistry.FindNearestBlockingObstruction(
                        transform.position,
                        forwardDir,
                        obstructionEngagePadding,
                        safePhysicalRadius,
                        activePhasedBarrack);
                }

                if (nearestBlocker != null)
                {
                    if (PathObstructionRegistry.IsWithinAttackRange(
                        transform.position,
                        safePhysicalRadius,
                        nearestBlocker,
                        enemyAttackRange))
                    {
                        isBlockedByObstruction = true;
                        currentObstruction = nearestBlocker;
                        currentAttackTarget = nearestBlocker;
                        FaceDirection(nearestBlocker.Position - transform.position, instant: false);

                        TryAttackObstruction(nearestBlocker);
                        return;
                    }

                    // Physical blocker detected outside surface enemyAttackRange:
                    // Advance toward it clamped so the enemy center never penetrates (target.BlockRadius + physicalRadius).
                    // If already flush against the combined boundary, halt without penetrating and still check other in-range targets.
                    maxAdvanceBeforeBlocker = ComputeMaxAdvanceBeforeBlockerSurface(
                        transform.position,
                        forwardDir,
                        safePhysicalRadius,
                        nearestBlocker);

                    if (maxAdvanceBeforeBlocker <= waypointArrivalEpsilon)
                    {
                        isBlockedByObstruction = true;
                        currentObstruction = nearestBlocker;
                        FaceDirection(nearestBlocker.Position - transform.position, instant: false);

                        IPathObstruction altTarget = PathObstructionRegistry.FindNearestInAttackRange(
                            transform.position,
                            safePhysicalRadius,
                            enemyAttackRange,
                            activePhasedBarrack);
                        currentAttackTarget = altTarget;
                        if (altTarget != null)
                        {
                            TryAttackObstruction(altTarget);
                        }
                        return;
                    }

                    outOfRangeBlocker = nearestBlocker;
                }
            }

            isBlockedByObstruction = false;
            currentObstruction = outOfRangeBlocker;

            // 2. Independent surface-to-surface enemy attack-range check
            // (applies while moving unblocked, closing on an out-of-range blocker, or stationary).
            IPathObstruction rangeTarget = PathObstructionRegistry.FindNearestInAttackRange(
                transform.position,
                safePhysicalRadius,
                enemyAttackRange,
                activePhasedBarrack);
            currentAttackTarget = rangeTarget;

            if (rangeTarget != null)
            {
                if (!isMoving)
                {
                    FaceDirection(rangeTarget.Position - transform.position, instant: false);
                }
                TryAttackObstruction(rangeTarget);
            }

            // 3. Path traversal (skipped cleanly when stationary; clamped against target.BlockRadius + physicalRadius).
            if (!isMoving || waypoints == null) return;

            float remainingDistance = Mathf.Min(EffectiveMoveSpeed * Time.deltaTime, maxAdvanceBeforeBlocker);

            // Consume exact distance along consecutive segments so fast enemies never cut corners or skip waypoints.
            while (remainingDistance > 0f && targetWaypointIndex < waypoints.Count)
            {
                Vector3 currentPos = transform.position;
                Vector3 targetPos = waypoints[targetWaypointIndex];
                Vector3 toTarget = targetPos - currentPos;
                float distToTarget = toTarget.magnitude;

                if (distToTarget <= remainingDistance + waypointArrivalEpsilon)
                {
                    transform.position = targetPos;
                    distanceTraveled += distToTarget;
                    remainingDistance = Mathf.Max(0f, remainingDistance - distToTarget);
                    targetWaypointIndex++;

                    if (targetWaypointIndex >= waypoints.Count)
                    {
                        CompleteJourney();
                        return;
                    }
                }
                else
                {
                    Vector3 dir = toTarget / distToTarget;
                    transform.position = currentPos + dir * remainingDistance;
                    distanceTraveled += remainingDistance;
                    FaceDirection(dir, instant: false);
                    remainingDistance = 0f;
                }
            }
        }

        private Vector3 GetForwardPathDirection()
        {
            if (waypoints != null && targetWaypointIndex < waypoints.Count)
            {
                Vector3 toCurrent = waypoints[targetWaypointIndex] - transform.position;
                toCurrent.y = 0f;
                if (toCurrent.sqrMagnitude > 0.0001f)
                {
                    return toCurrent.normalized;
                }

                if (targetWaypointIndex + 1 < waypoints.Count)
                {
                    Vector3 toNext = waypoints[targetWaypointIndex + 1] - transform.position;
                    toNext.y = 0f;
                    if (toNext.sqrMagnitude > 0.0001f)
                    {
                        return toNext.normalized;
                    }
                }
            }

            Vector3 fwd = transform.forward;
            fwd.y = 0f;
            return fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
        }

        private bool HasClearedPhasedBarrack(
            Vector3 currentPos,
            Vector3 forwardDir,
            float enemyPhysicalRadius,
            IPathObstruction phasedBarrack)
        {
            if (phasedBarrack == null || !phasedBarrack.IsAlive) return true;

            float dx = phasedBarrack.Position.x - currentPos.x;
            float dz = phasedBarrack.Position.z - currentPos.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            float combinedRadius = Mathf.Max(0f, phasedBarrack.BlockRadius) + Mathf.Max(0f, enemyPhysicalRadius);

            // Cleared once the Barrack lies behind the enemy outside combined physical contact,
            // or completely outside the physical blocking engage envelope.
            float forwardProj = dx * forwardDir.x + dz * forwardDir.z;
            if (forwardProj < -0.05f && dist > combinedRadius + 0.05f)
            {
                return true;
            }

            if (dist > combinedRadius + Mathf.Max(0f, obstructionEngagePadding) + 0.15f)
            {
                return true;
            }

            return false;
        }

        public float GetSurfaceDistanceTo(IPathObstruction target)
        {
            return PathObstructionRegistry.CalculateSurfaceDistance(transform.position, PhysicalRadius, target);
        }

        private static float ComputeMaxAdvanceBeforeBlockerSurface(
            Vector3 currentPos,
            Vector3 forwardDir,
            float enemyPhysicalRadius,
            IPathObstruction blocker)
        {
            if (blocker == null) return float.PositiveInfinity;

            float safeEnemyRadius = Mathf.Max(0f, enemyPhysicalRadius);
            float safeTargetRadius = Mathf.Max(0f, blocker.BlockRadius);
            float combinedRadius = Mathf.Max(0.05f, safeTargetRadius + safeEnemyRadius);

            float dx = blocker.Position.x - currentPos.x;
            float dz = blocker.Position.z - currentPos.z;
            float flatDistSqr = dx * dx + dz * dz;

            if (flatDistSqr <= combinedRadius * combinedRadius)
            {
                return 0f;
            }

            float forwardProj = dx * forwardDir.x + dz * forwardDir.z;
            if (forwardProj <= 0f)
            {
                return float.PositiveInfinity;
            }

            float lateralDist = Mathf.Abs(dx * (-forwardDir.z) + dz * forwardDir.x);
            if (lateralDist >= combinedRadius)
            {
                return float.PositiveInfinity;
            }

            float hitOffset = Mathf.Sqrt(Mathf.Max(0f, combinedRadius * combinedRadius - lateralDist * lateralDist));
            return Mathf.Max(0f, forwardProj - hitOffset);
        }

        private void TryAttackObstruction(IPathObstruction target)
        {
            if (target == null || !target.IsAlive) return;
            if (!PathObstructionRegistry.IsWithinAttackRange(transform.position, PhysicalRadius, target, enemyAttackRange)) return;
            if (obstructionAttackCooldown > 0f) return;

            target.TakeDamage(obstructionAttackDamage);
            obstructionAttackCooldown = obstructionAttackInterval;
        }

        private void FaceDirection(Vector3 direction, bool instant)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;

            Quaternion targetRot = Quaternion.LookRotation(direction.normalized, Vector3.up);
            transform.rotation = instant
                ? targetRot
                : Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
        }

        private void CompleteJourney()
        {
            isMoving = false;
            hasReachedBase = true;
            OnReachedBase?.Invoke();
        }
    }
}
