using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Waves
{
    /// <summary>
    /// Output summary of a weight-budget procedural wave composition generation.
    /// </summary>
    public sealed class WeightedWaveGenerationResult
    {
        public int OriginalBudget { get; }
        public int EffectiveBudget { get; }
        public int TotalWeightSpent { get; }
        public int TotalEnemyCount { get; }
        public float AppliedReductionFraction { get; }
        public IReadOnlyList<WaveSpawnGroup> GeneratedGroups { get; }
        public IReadOnlyDictionary<EnemyTypeId, int> CountsByType { get; }

        public WeightedWaveGenerationResult(
            int originalBudget,
            int effectiveBudget,
            int totalWeightSpent,
            int totalEnemyCount,
            float appliedReductionFraction,
            List<WaveSpawnGroup> generatedGroups,
            Dictionary<EnemyTypeId, int> countsByType)
        {
            OriginalBudget = originalBudget;
            EffectiveBudget = effectiveBudget;
            TotalWeightSpent = totalWeightSpent;
            TotalEnemyCount = totalEnemyCount;
            AppliedReductionFraction = appliedReductionFraction;
            GeneratedGroups = generatedGroups ?? new List<WaveSpawnGroup>();
            CountsByType = countsByType ?? new Dictionary<EnemyTypeId, int>();
        }
    }

    /// <summary>
    /// Weight-based procedural wave composition generator (PCG).
    /// Given a wave weight budget, an EnemyDatabase with per-enemy SpawnWeightCost,
    /// an allowed enemy roster, and an optional subtle defeat-reduction fraction,
    /// generates valid WaveSpawnGroup combinations strictly within budget and never dropping to 0 enemies.
    /// </summary>
    public static class WeightedWaveGenerator
    {
        /// <summary>
        /// Computes the effective wave weight budget after applying a subtle defeat reduction fraction,
        /// clamped safely so the budget never drops below the floor ratio or the cheapest enemy weight.
        /// </summary>
        public static int ComputeEffectiveBudget(
            int baseBudget,
            float reductionFraction,
            int minAffordableWeight = 1,
            float minBudgetFloorRatio = 0.70f)
        {
            int safeBase = Mathf.Max(1, baseBudget);
            int safeMinWeight = Mathf.Max(1, minAffordableWeight);
            float clampedReduction = Mathf.Clamp(reductionFraction, 0f, 0.35f);
            float scale = Mathf.Max(Mathf.Clamp(minBudgetFloorRatio, 0.50f, 1.0f), 1f - clampedReduction);
            int reduced = Mathf.RoundToInt(safeBase * scale);
            return Mathf.Max(safeMinWeight, reduced);
        }

        /// <summary>
        /// Generates a valid list of WaveSpawnGroups from EnemyDatabase weights and allowed enemy types.
        /// Example: budget 20 with Slime (weight 1) and Goblin (weight 2) produces valid sets whose
        /// total weight is <= 20 (and fills cleanly down to < cheapest unit weight).
        /// </summary>
        public static WeightedWaveGenerationResult GenerateWaveGroups(
            EnemyDatabase database,
            int baseWeightBudget,
            IReadOnlyList<EnemyTypeId> allowedTypes,
            IReadOnlyList<SpawnId> allowedSpawns = null,
            float defeatReductionFraction = 0f,
            float spawnInterval = 0.65f,
            float minBudgetFloorRatio = 0.70f,
            int? seed = null)
        {
            int safeBaseBudget = Mathf.Max(1, baseWeightBudget);
            var candidates = new List<(EnemyTypeId type, int weight)>();
            int cheapestWeight = int.MaxValue;

            if (database != null && allowedTypes != null)
            {
                var seen = new HashSet<EnemyTypeId>();
                for (int i = 0; i < allowedTypes.Count; i++)
                {
                    EnemyTypeId t = allowedTypes[i];
                    if (!seen.Add(t)) continue;
                    if (database.TryGetDefinition(t, out EnemyDefinition def) && def != null)
                    {
                        int w = Mathf.Max(1, def.SpawnWeightCost);
                        candidates.Add((t, w));
                        if (w < cheapestWeight) cheapestWeight = w;
                    }
                }
            }

            if (candidates.Count == 0)
            {
                return new WeightedWaveGenerationResult(
                    safeBaseBudget, 0, 0, 0, defeatReductionFraction,
                    new List<WaveSpawnGroup>(), new Dictionary<EnemyTypeId, int>());
            }

            int effectiveBudget = ComputeEffectiveBudget(
                safeBaseBudget,
                defeatReductionFraction,
                cheapestWeight,
                minBudgetFloorRatio);

            System.Random rng = seed.HasValue ? new System.Random(seed.Value) : new System.Random();

            int remaining = effectiveBudget;
            int totalSpent = 0;
            int totalEnemies = 0;
            var countsByType = new Dictionary<EnemyTypeId, int>();
            var affordable = new List<(EnemyTypeId type, int weight)>(candidates.Count);

            // Spend budget iteratively picking valid affordable enemies until remaining < cheapestWeight (uncapped for Endless Mode)
            int safetyGuard = 0;
            int maxIterations = Mathf.Max(2000, effectiveBudget);
            while (remaining >= cheapestWeight && safetyGuard++ < maxIterations)
            {
                affordable.Clear();
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].weight <= remaining)
                    {
                        affordable.Add(candidates[i]);
                    }
                }

                if (affordable.Count == 0) break;

                var chosen = affordable[rng.Next(affordable.Count)];
                remaining -= chosen.weight;
                totalSpent += chosen.weight;
                totalEnemies++;

                if (countsByType.TryGetValue(chosen.type, out int existing))
                {
                    countsByType[chosen.type] = existing + 1;
                }
                else
                {
                    countsByType[chosen.type] = 1;
                }
            }

            // Build clean WaveSpawnGroups distributed across allowedSpawns
            var spawnPool = new List<SpawnId>();
            if (allowedSpawns != null && allowedSpawns.Count > 0)
            {
                for (int i = 0; i < allowedSpawns.Count; i++) spawnPool.Add(allowedSpawns[i]);
            }
            else
            {
                spawnPool.Add(SpawnId.SpawnA);
            }

            var groups = new List<WaveSpawnGroup>();
            int spawnCursor = 0;
            float clampedInterval = Mathf.Max(0.05f, spawnInterval);

            foreach (var kv in countsByType)
            {
                if (kv.Value <= 0) continue;
                SpawnId sp = spawnPool[spawnCursor % spawnPool.Count];
                spawnCursor++;

                var grp = new WaveSpawnGroup();
                grp.Configure(
                    type: kv.Key,
                    enemyCount: kv.Value,
                    intervalSeconds: clampedInterval,
                    targetSpawnId: sp,
                    concurrentWithNext: groups.Count > 0 && spawnPool.Count > 1,
                    nextGroupDelay: 0.6f,
                    optionalLabel: $"PCG {sp}: {kv.Key} x{kv.Value}");
                groups.Add(grp);
            }

            return new WeightedWaveGenerationResult(
                safeBaseBudget,
                effectiveBudget,
                totalSpent,
                totalEnemies,
                Mathf.Clamp(defeatReductionFraction, 0f, 0.35f),
                groups,
                countsByType);
        }
    }
}
