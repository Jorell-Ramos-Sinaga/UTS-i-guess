using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.Endless
{
    [Serializable]
    public struct PreservedTowerSnapshot
    {
        public string towerId;
        public Vector2Int coordinate;
        public int level;
    }

    /// <summary>
    /// Runtime coordinator for an active Endless 1–4 session.
    /// - Evaluates the sawtooth wave-weight curve (rising with periodic relief dips) + branch-count scaling.
    /// - Rotates/generates the active map every N waves while preserving active towers cleanly.
    /// - Produces valid WeightedWaveGenerationResult waves using the Endless mode's allowed enemy pool
    ///   and Task 37's persisted defeat reduction.
    /// </summary>
    public static class EndlessModeSessionController
    {
        private static EndlessModeConfig activeConfig;
        private static bool isSessionActive;
        private static EndlessModeId activeMode = EndlessModeId.Endless1_Forest;
        private static int currentWaveNumber;
        private static int mapRotationCount;
        private static int activeMapPoolIndex;
        private static string activeMapSceneName = string.Empty;
        private static ProceduralBranchMapLayout currentLayout;
        private static EndlessWaveBudgetSnapshot lastBudgetSnapshot;
        private static WeightedWaveGenerationResult lastWaveResult;
        private static readonly List<PreservedTowerSnapshot> preservedTowers = new List<PreservedTowerSnapshot>();

        public static EndlessModeConfig Config
        {
            get
            {
                if (activeConfig == null)
                {
                    activeConfig = Resources.Load<EndlessModeConfig>("EndlessModeConfig_Default");
                    if (activeConfig == null)
                    {
                        activeConfig = EndlessModeConfig.CreateRuntimeDefault();
                    }
                }
                return activeConfig;
            }
        }

        public static bool IsSessionActive => isSessionActive;
        public static EndlessModeId ActiveMode => activeMode;
        public static int CurrentWaveNumber => currentWaveNumber;
        public static int MapRotationCount => mapRotationCount;
        public static string ActiveMapSceneName => activeMapSceneName;
        public static ProceduralBranchMapLayout CurrentLayout => currentLayout;
        public static EndlessWaveBudgetSnapshot LastBudgetSnapshot => lastBudgetSnapshot;
        public static WeightedWaveGenerationResult LastWaveResult => lastWaveResult;
        public static IReadOnlyList<PreservedTowerSnapshot> PreservedTowers => preservedTowers;

        public static event Action<EndlessModeId, int, string, ProceduralBranchMapLayout> OnMapRotated;
        public static event Action<EndlessModeId, EndlessWaveBudgetSnapshot, WeightedWaveGenerationResult> OnEndlessWavePrepared;

        public static void SetConfig(EndlessModeConfig config)
        {
            activeConfig = config != null ? config : EndlessModeConfig.CreateRuntimeDefault();
        }

        /// <summary>
        /// Starts a new Endless session for the specified unlocked Endless mode.
        /// </summary>
        public static bool StartSession(
            EndlessModeId modeId,
            int gridWidth = 20,
            int gridHeight = 15,
            bool bypassUnlockCheckForTesting = false,
            int? seed = null)
        {
            if (!bypassUnlockCheckForTesting && !GearProgressionService.IsEndlessModeUnlocked(modeId))
            {
                Debug.LogWarning($"[EndlessModeSessionController] Cannot start {modeId}: mode is locked.");
                return false;
            }

            List<string> mapPool = GearProgressionService.GetEndlessMapPool(modeId);
            activeMode = modeId;
            isSessionActive = true;
            currentWaveNumber = 0;
            mapRotationCount = 0;
            activeMapPoolIndex = 0;
            activeMapSceneName = mapPool.Count > 0 ? mapPool[0] : "CF_Forest_Map_01";
            preservedTowers.Clear();

            int initialBranches = ProceduralBranchMapGenerator.ChooseBranchCountForWave(1, Config.MinBranchCount, Config.MaxBranchCount, seed);
            currentLayout = ProceduralBranchMapGenerator.Generate(gridWidth, gridHeight, initialBranches, null, null, seed);
            return true;
        }

        public static void EndSession(bool endedInDefeat = false)
        {
            if (isSessionActive && GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.RecordEndlessRunResult(activeMode, currentWaveNumber, endedInDefeat);
            }

            isSessionActive = false;
            currentWaveNumber = 0;
            mapRotationCount = 0;
            activeMapPoolIndex = 0;
            activeMapSceneName = string.Empty;
            currentLayout = null;
            preservedTowers.Clear();
        }

        /// <summary>
        /// Captures currently placed towers so map rotations respect existing tower coordinates and carry state cleanly.
        /// </summary>
        public static void CaptureActiveTowers(IReadOnlyList<TowerBase> activeTowers)
        {
            preservedTowers.Clear();
            if (activeTowers == null) return;

            for (int i = 0; i < activeTowers.Count; i++)
            {
                TowerBase t = activeTowers[i];
                if (t == null || t.Definition == null || !t.HasOccupiedCell) continue;
                preservedTowers.Add(new PreservedTowerSnapshot
                {
                    towerId = t.Definition.TowerId,
                    coordinate = t.OccupiedCoordinate,
                    level = t.CurrentLevel
                });
            }
        }

        /// <summary>
        /// Advances the Endless run to the next wave:
        /// - Rotates map & regenerates a constrained branching layout every N waves while preserving towers.
        /// - Evaluates the sawtooth + branch-scaled wave budget (with Task 37 defeat reduction).
        /// - Generates the procedural wave composition from the mode's enemy pool.
        /// </summary>
        public static WeightedWaveGenerationResult PrepareNextEndlessWave(
            EnemyDatabase database,
            int gridWidth = 20,
            int gridHeight = 15,
            int? forcedBranchCount = null,
            int? seed = null)
        {
            if (!isSessionActive) return null;

            currentWaveNumber++;
            EndlessModeConfig cfg = Config;

            if (cfg.ShouldRotateMapOnWave(currentWaveNumber))
            {
                RotateMapForCurrentWave(gridWidth, gridHeight, forcedBranchCount, seed);
            }
            else if (forcedBranchCount.HasValue && (currentLayout == null || currentLayout.BranchCount != forcedBranchCount.Value))
            {
                HashSet<Vector2Int> towerCells = CollectPreservedTowerCells();
                currentLayout = ProceduralBranchMapGenerator.Generate(gridWidth, gridHeight, forcedBranchCount.Value, towerCells, null, seed);
            }

            int activeBranches = currentLayout != null ? Mathf.Max(1, currentLayout.BranchCount) : 1;
            float defeatRed = GearProgressionService.GetEndlessDefeatWeightReductionFraction(activeMode);
            float floorRatio = GearProgressionService.Config.MinWaveBudgetFloorRatio;

            lastBudgetSnapshot = cfg.EvaluateWaveBudget(currentWaveNumber, activeBranches, defeatRed, floorRatio);

            List<EnemyTypeId> enemyPool = GearProgressionService.GetEndlessEnemyPool(activeMode);
            var spawns = new List<SpawnId> { SpawnId.SpawnA };
            if (activeBranches >= 2) spawns.Add(SpawnId.SpawnB);
            if (activeBranches >= 3) spawns.Add(SpawnId.SpawnC);

            lastWaveResult = WeightedWaveGenerator.GenerateWaveGroups(
                database,
                lastBudgetSnapshot.EffectiveWeightBudget,
                enemyPool,
                spawns,
                defeatReductionFraction: 0f, // already applied inside EvaluateWaveBudget
                spawnInterval: 0.55f,
                minBudgetFloorRatio: floorRatio,
                seed: seed);

            OnEndlessWavePrepared?.Invoke(activeMode, lastBudgetSnapshot, lastWaveResult);
            return lastWaveResult;
        }

        private static void RotateMapForCurrentWave(int gridWidth, int gridHeight, int? forcedBranchCount, int? seed)
        {
            List<string> mapPool = GearProgressionService.GetEndlessMapPool(activeMode);
            if (mapPool.Count > 0)
            {
                activeMapPoolIndex = (activeMapPoolIndex + 1) % mapPool.Count;
                activeMapSceneName = mapPool[activeMapPoolIndex];
            }

            int branches = forcedBranchCount ?? ProceduralBranchMapGenerator.ChooseBranchCountForWave(
                currentWaveNumber, Config.MinBranchCount, Config.MaxBranchCount, seed);

            HashSet<Vector2Int> towerCells = CollectPreservedTowerCells();
            currentLayout = ProceduralBranchMapGenerator.Generate(gridWidth, gridHeight, branches, towerCells, null, seed);
            mapRotationCount++;

            OnMapRotated?.Invoke(activeMode, currentWaveNumber, activeMapSceneName, currentLayout);
        }

        private static HashSet<Vector2Int> CollectPreservedTowerCells()
        {
            var set = new HashSet<Vector2Int>();
            for (int i = 0; i < preservedTowers.Count; i++)
            {
                set.Add(preservedTowers[i].coordinate);
            }
            return set;
        }
    }
}
