using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Combat
{
    public enum ObstructionKind
    {
        Barrack = 0,
        Soldier = 1
    }

    /// <summary>
    /// Shared contract for destructible path obstructions (Barrack Towers and Barrack Soldiers)
    /// that physically block enemy movement along ArenaPath and can be attacked directly by enemies.
    /// </summary>
    public interface IPathObstruction
    {
        bool IsAlive { get; }
        ObstructionKind Kind { get; }
        Vector3 Position { get; }
        float BlockRadius { get; }
        float TakeDamage(float amount);
    }

    /// <summary>
    /// Lightweight zero-allocation registry of all living path obstructions for enemy obstruction checks.
    /// </summary>
    public static class PathObstructionRegistry
    {
        private static readonly List<IPathObstruction> activeObstructions = new List<IPathObstruction>();

        public static IReadOnlyList<IPathObstruction> ActiveObstructions => activeObstructions;

        public static void Register(IPathObstruction obstruction)
        {
            if (obstruction == null) return;
            if (!activeObstructions.Contains(obstruction))
            {
                activeObstructions.Add(obstruction);
            }
        }

        public static void Unregister(IPathObstruction obstruction)
        {
            if (obstruction == null) return;
            activeObstructions.Remove(obstruction);
        }

        /// <summary>
        /// Finds the nearest living obstruction that physically blocks observerPos along its forward XZ path direction.
        /// Physical blocking depends strictly on forward path direction, candidate position, combined physical radii
        /// (candidate.BlockRadius + observerPhysicalRadius), engagePadding, and forward-corridor geometry
        /// (completely independent of enemyAttackRange).
        /// </summary>
        public static IPathObstruction FindNearestBlockingObstruction(
            Vector3 observerPos,
            Vector3 moveDirection,
            float engagePadding,
            float observerPhysicalRadius = 0f,
            IPathObstruction ignoredObstruction = null)
        {
            int count = activeObstructions.Count;
            if (count == 0) return null;

            Vector2 forward = new Vector2(moveDirection.x, moveDirection.z);
            float forwardMag = forward.magnitude;
            if (forwardMag < 0.0001f) return null;
            forward /= forwardMag;

            float safeObserverRadius = Mathf.Max(0f, observerPhysicalRadius);
            float safePadding = Mathf.Max(0f, engagePadding);
            IPathObstruction nearest = null;
            float nearestDistSqr = float.MaxValue;

            for (int i = count - 1; i >= 0; i--)
            {
                IPathObstruction candidate = activeObstructions[i];
                if (candidate == null || !candidate.IsAlive)
                {
                    activeObstructions.RemoveAt(i);
                    continue;
                }

                if (ignoredObstruction != null && ReferenceEquals(candidate, ignoredObstruction))
                {
                    continue;
                }

                float dx = candidate.Position.x - observerPos.x;
                float dz = candidate.Position.z - observerPos.z;
                float flatDistSqr = dx * dx + dz * dz;

                float safeTargetRadius = Mathf.Max(0f, candidate.BlockRadius);
                float combinedRadius = safeTargetRadius + safeObserverRadius;
                float blockEngageDist = combinedRadius + safePadding;
                if (flatDistSqr > blockEngageDist * blockEngageDist) continue;

                // Physical forward-corridor check: must overlap combined physical boundary OR lie ahead within combinedRadius of path ray.
                float overlapRadius = Mathf.Max(0.05f, combinedRadius * 0.45f);
                bool directlyOverlapping = flatDistSqr <= overlapRadius * overlapRadius;
                if (!directlyOverlapping)
                {
                    float forwardProj = dx * forward.x + dz * forward.y;
                    if (forwardProj < 0f) continue;

                    float lateralDist = Mathf.Abs(dx * (-forward.y) + dz * forward.x);
                    if (lateralDist > combinedRadius) continue;
                }

                if (flatDistSqr < nearestDistSqr)
                {
                    nearest = candidate;
                    nearestDistSqr = flatDistSqr;
                }
            }

            return nearest;
        }

        /// <summary>
        /// Computes horizontal XZ surface-to-surface distance between an observer and a target obstruction:
        /// surfaceDistance = max(0, centerDistance - max(0, observerPhysicalRadius) - max(0, target.BlockRadius)).
        /// </summary>
        public static float CalculateSurfaceDistance(
            Vector3 observerPos,
            float observerPhysicalRadius,
            IPathObstruction target)
        {
            if (target == null) return float.PositiveInfinity;

            float safeObserverRadius = Mathf.Max(0f, observerPhysicalRadius);
            float safeTargetRadius = Mathf.Max(0f, target.BlockRadius);
            Vector2 observerXZ = new Vector2(observerPos.x, observerPos.z);
            Vector2 targetXZ = new Vector2(target.Position.x, target.Position.z);
            float centerDistance = Vector2.Distance(observerXZ, targetXZ);
            return Mathf.Max(0f, centerDistance - safeObserverRadius - safeTargetRadius);
        }

        /// <summary>
        /// Returns true if the target obstruction is alive and its horizontal XZ surface-to-surface distance
        /// from the observer is <= attackRange.
        /// </summary>
        public static bool IsWithinAttackRange(
            Vector3 observerPos,
            float observerPhysicalRadius,
            IPathObstruction target,
            float attackRange)
        {
            if (target == null || !target.IsAlive || attackRange < 0f) return false;
            float surfaceDistance = CalculateSurfaceDistance(observerPos, observerPhysicalRadius, target);
            return surfaceDistance <= attackRange;
        }

        /// <summary>
        /// Finds the nearest living Barrack or Soldier whose horizontal XZ surface-to-surface distance
        /// is within attackRange, regardless of whether it physically blocks the observer's forward path.
        /// </summary>
        public static IPathObstruction FindNearestInAttackRange(
            Vector3 observerPos,
            float observerPhysicalRadius,
            float attackRange,
            IPathObstruction ignoredObstruction = null)
        {
            int count = activeObstructions.Count;
            if (count == 0 || attackRange < 0f) return null;

            float safeObserverRadius = Mathf.Max(0f, observerPhysicalRadius);
            Vector2 observerXZ = new Vector2(observerPos.x, observerPos.z);

            IPathObstruction nearest = null;
            float nearestSurfaceDist = float.MaxValue;
            float nearestCenterDist = float.MaxValue;

            for (int i = count - 1; i >= 0; i--)
            {
                IPathObstruction candidate = activeObstructions[i];
                if (candidate == null || !candidate.IsAlive)
                {
                    activeObstructions.RemoveAt(i);
                    continue;
                }

                if (ignoredObstruction != null && ReferenceEquals(candidate, ignoredObstruction))
                {
                    continue;
                }

                float safeTargetRadius = Mathf.Max(0f, candidate.BlockRadius);
                Vector2 targetXZ = new Vector2(candidate.Position.x, candidate.Position.z);
                float centerDist = Vector2.Distance(observerXZ, targetXZ);
                float surfaceDist = Mathf.Max(0f, centerDist - safeObserverRadius - safeTargetRadius);
                if (surfaceDist > attackRange) continue;

                if (surfaceDist < nearestSurfaceDist - 0.0001f
                    || (Mathf.Abs(surfaceDist - nearestSurfaceDist) <= 0.0001f && centerDist < nearestCenterDist))
                {
                    nearest = candidate;
                    nearestSurfaceDist = surfaceDist;
                    nearestCenterDist = centerDist;
                }
            }

            return nearest;
        }
    }
}
