using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Towers;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.Waves
{
    public enum WaveManagerState
    {
        NotStarted = 0,
        InProgress = 1,
        WaveCompleted = 2,
        AllWavesCompleted = 3,
        Defeated = 4
    }

    /// <summary>
    /// Modular wave progression and completion controller.
    /// Executes WaveDefinition spawn groups through the existing EnemySpawner, tracks wave-owned
    /// enemies via lifecycle events (zero per-frame polling), and requires explicit player/test input
    /// to start each wave.
    /// </summary>
    public class WaveManager : MonoBehaviour
    {
        [Header("Required References")]
        [SerializeField] private WaveSequenceDefinition waveSequence;
        [SerializeField] private EnemySpawner enemySpawner;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;

        [Header("Prototype Test Controls (Temporary — Non-Conflicting)")]
        [Tooltip("Enable Play-Mode hotkeys: Space / N = Start first or next wave, R = Restart wave sequence.")]
        [SerializeField] private bool enableKeyboardTestHotkeys = true;

        [Header("Runtime Debug Status (Read-Only)")]
        [SerializeField] private WaveManagerState state = WaveManagerState.NotStarted;
        [SerializeField] private int currentWaveIndex = -1;
        [SerializeField] private bool isSpawningCurrentWave;
        [SerializeField] private int currentWaveExpectedCount;
        [SerializeField] private int currentWaveSpawnedCount;
        [SerializeField] private int currentWaveActiveCount;
        [SerializeField] private int currentWaveResolvedCount;
        [SerializeField] private int currentWaveKilledCount;
        [SerializeField] private int currentWaveLeakedCount;
        [SerializeField] private int completedWavesCount;
        [SerializeField] private int activeSpawningGroupCount;

        private readonly HashSet<EnemyBase> trackedWaveEnemies = new HashSet<EnemyBase>();
        private readonly List<Coroutine> activeGroupCoroutines = new List<Coroutine>();
        private readonly HashSet<int> completedWaveIndicesThisRun = new HashSet<int>();
        private Coroutine activeWaveCoroutine;
        private WaveDefinition activeWaveDefinition;
        private IReadOnlyList<WaveSpawnGroup> activeWaveGroups;
        private WeightedWaveGenerationResult lastGeneratedWaveResult;
        private PlayerBaseHealth subscribedBaseHealth;

        public WeightedWaveGenerationResult LastGeneratedWaveResult => lastGeneratedWaveResult;

        public WaveSequenceDefinition WaveSequence => waveSequence;
        public EnemySpawner Spawner => enemySpawner;
        public PlayerBaseHealth BaseHealth => playerBaseHealth;
        public WaveManagerState State => state;
        public bool IsBaseDefeated =>
            state == WaveManagerState.Defeated ||
            (playerBaseHealth != null && playerBaseHealth.IsDefeated) ||
            PlayerBaseHealth.IsAnyBaseDefeated;
        public bool IsLevelCompleted =>
            state == WaveManagerState.AllWavesCompleted ||
            LevelCompletionController.IsAnyLevelVictory;
        public bool IsRunEnded =>
            IsBaseDefeated ||
            IsLevelCompleted ||
            LevelCompletionController.IsAnyLevelEnded;
        public int CurrentWaveIndex => currentWaveIndex;
        public int CurrentWaveNumber => currentWaveIndex >= 0 ? currentWaveIndex + 1 : 0;
        public int TotalWaves => waveSequence != null ? waveSequence.WaveCount : 0;
        public bool IsWaveActive => state == WaveManagerState.InProgress;
        public bool IsSpawningCurrentWave => isSpawningCurrentWave || activeSpawningGroupCount > 0;
        public int ActiveSpawningGroupCount => activeSpawningGroupCount;
        public int CurrentWaveExpectedCount => currentWaveExpectedCount;
        public int CurrentWaveSpawnedCount => currentWaveSpawnedCount;
        public int CurrentWaveActiveCount => trackedWaveEnemies.Count;
        public int CurrentWaveResolvedCount => currentWaveResolvedCount;
        public int CurrentWaveKilledCount => currentWaveKilledCount;
        public int CurrentWaveLeakedCount => currentWaveLeakedCount;
        public int CompletedWavesCount => completedWavesCount;
        public bool IsEndlessSessionActive => EndlessModeSessionController.IsSessionActive;
        public bool HasMoreWaves => IsEndlessSessionActive || (waveSequence != null && (currentWaveIndex + 1) < waveSequence.WaveCount);

        public static EnemyAct GetActiveActForScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return EnemyAct.ActI_Verdant;
            if (sceneName.IndexOf("Sunken", StringComparison.OrdinalIgnoreCase) >= 0 || sceneName.IndexOf("Desert", StringComparison.OrdinalIgnoreCase) >= 0)
                return EnemyAct.ActII_Sunken;
            if (sceneName.IndexOf("Shattered", StringComparison.OrdinalIgnoreCase) >= 0 || sceneName.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0)
                return EnemyAct.ActIII_Shattered;
            return EnemyAct.ActI_Verdant;
        }

        public int GetPreviewWaveBudget()
        {
            int nextWaveNum = Mathf.Max(1, CurrentWaveNumber > 0 ? CurrentWaveNumber : 1);
            if (IsEndlessSessionActive) return EndlessModeSessionController.LastBudgetSnapshot.EffectiveWeightBudget;
            int actBase = EndlessModeConfig.EvaluateActWaveBudget(GetActiveActForScene(gameObject.scene.name), nextWaveNum);
            int winBonus = GearProgressionService.GetLevelWinWeightBonus(gameObject.scene.name);
            return actBase + winBonus;
        }
        public bool CanStartNextWave =>
            !IsRunEnded &&
            (state == WaveManagerState.NotStarted || state == WaveManagerState.WaveCompleted) &&
            HasMoreWaves;

        public event Action<int, WaveDefinition> OnWaveStarted;
        public event Action<int, WaveDefinition> OnWaveSpawningCompleted;
        public event Action<int, WaveDefinition> OnWaveCompleted;
        public event Action OnAllWavesCompleted;
        public event Action OnWaveSequenceRestarted;

        private void OnEnable()
        {
            SubscribeToBaseHealth();
        }

        private void Start()
        {
            SubscribeToBaseHealth();
            if (EndlessModeSessionController.IsSessionActive)
            {
                var grid = FindAnyObjectByType<ArenaGrid>();
                var topo = FindAnyObjectByType<MapPathTopology>();
                var sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
                lastGeneratedWaveResult = EndlessModeSessionController.AutoInitializeEndlessScene(grid, topo, sync, enemySpawner);
            }
        }

        private void OnDisable()
        {
            UnsubscribeFromBaseHealth();
            UnsubscribeAllTrackedEnemies();
        }

        private void Update()
        {
            if (!enableKeyboardTestHotkeys) return;
            if (IsRunEnded) return;

            if (WasStartNextWaveKeyPressed())
            {
                TryStartNextWave();
            }
            else if (WasRestartKeyPressed())
            {
                RestartWaveSequence();
            }
        }

        /// <summary>
        /// Configures WaveManager references programmatically for level builders or automated testing.
        /// </summary>
        public void ConfigureForRuntime(
            WaveSequenceDefinition sequence,
            EnemySpawner spawner,
            PlayerBaseHealth baseHealth = null)
        {
            UnsubscribeFromBaseHealth();
            waveSequence = sequence;
            enemySpawner = spawner;
            playerBaseHealth = baseHealth;
            SubscribeToBaseHealth();
        }

        /// <summary>
        /// Explicitly starts the first wave (when NotStarted) or the next wave (when WaveCompleted).
        /// Refuses to start if a wave is currently InProgress or if all waves have already completed.
        /// </summary>
        public bool TryStartNextWave()
        {
            if (IsBaseDefeated)
            {
                Debug.LogWarning("[WaveManager] Cannot start wave: Player Base is defeated.");
                return false;
            }

            if (IsLevelCompleted || LevelCompletionController.IsAnyLevelEnded)
            {
                Debug.LogWarning("[WaveManager] Cannot start wave: Level has already completed.");
                return false;
            }

            if (!IsEndlessSessionActive && (waveSequence == null || waveSequence.WaveCount == 0))
            {
                Debug.LogError("[WaveManager] Cannot start wave: WaveSequenceDefinition is missing or empty.");
                return false;
            }

            if (enemySpawner == null)
            {
                Debug.LogError("[WaveManager] Cannot start wave: EnemySpawner reference is missing.");
                return false;
            }

            if (state == WaveManagerState.InProgress)
            {
                Debug.LogWarning($"[WaveManager] Cannot start next wave while Wave {CurrentWaveNumber} is still in progress.");
                return false;
            }

            if (!HasMoreWaves || state == WaveManagerState.AllWavesCompleted)
            {
                Debug.LogWarning("[WaveManager] All configured waves have already completed. Restart sequence to run again.");
                return false;
            }

            int nextIndex = currentWaveIndex + 1;
            WaveDefinition wave = null;

            if (IsEndlessSessionActive && enemySpawner != null && enemySpawner.Database != null)
            {
                // If an Endless 10-20 wave shift is due, run the brief freeze/loading overlay from-scratch rebuild first, then resume wave start cleanly!
                if (EndlessModeSessionController.IsShiftDueForNextWave)
                {
                    var runner = EndlessShiftTransitionRunner.Instance;
                    if (runner != null && runner.IsTransitionActive) return false;
                    EndlessModeSessionController.TriggerMapShiftWithOverlay(
                        enemySpawner.Database,
                        seed: null,
                        onCompleted: _ => TryStartNextWave());
                    return true;
                }

                var grid = FindAnyObjectByType<ArenaGrid>();
                var topo = FindAnyObjectByType<MapPathTopology>();
                int branches = topo != null ? Mathf.Clamp(topo.GetAllRoutes().Count, 1, 4) : 1;
                int gw = grid != null ? grid.Width : 20;
                int gh = grid != null ? grid.Height : 15;

                lastGeneratedWaveResult = EndlessModeSessionController.PrepareNextEndlessWave(
                    enemySpawner.Database, gw, gh, forcedBranchCount: branches);
                activeWaveGroups = lastGeneratedWaveResult != null ? lastGeneratedWaveResult.GeneratedGroups : null;
                currentWaveExpectedCount = lastGeneratedWaveResult != null ? lastGeneratedWaveResult.TotalEnemyCount : 0;

                if (waveSequence != null && waveSequence.WaveCount > 0)
                    wave = waveSequence.GetWave(Mathf.Min(nextIndex, waveSequence.WaveCount - 1));

                currentWaveIndex = nextIndex;
                activeWaveDefinition = wave;
                state = WaveManagerState.InProgress;
                isSpawningCurrentWave = true;
            }
            else
            {
                wave = waveSequence.GetWave(nextIndex);
                if (wave == null)
                {
                    Debug.LogError($"[WaveManager] Wave definition at index {nextIndex} is null.");
                    return false;
                }

                currentWaveIndex = nextIndex;
                activeWaveDefinition = wave;
                state = WaveManagerState.InProgress;
                isSpawningCurrentWave = true;

                if (wave.UseWeightedPcg && enemySpawner != null && enemySpawner.Database != null)
                {
                    float reduction = GearProgressionService.GetLevelDefeatWeightReductionFraction(gameObject.scene.name);
                    float floorRatio = GearProgressionService.Config.MinWaveBudgetFloorRatio;
                    int actBudget = EndlessModeConfig.EvaluateActWaveBudget(GetActiveActForScene(gameObject.scene.name), nextIndex + 1);
                    int winBonus = GearProgressionService.GetLevelWinWeightBonus(gameObject.scene.name);
                    int targetBudget = Mathf.Max(actBudget, wave.WaveWeightBudget) + winBonus;
                    lastGeneratedWaveResult = WeightedWaveGenerator.GenerateWaveGroups(
                        enemySpawner.Database,
                        targetBudget,
                        wave.AllowedEnemyTypes,
                        wave.AllowedSpawnIds,
                        reduction,
                        wave.PcgSpawnInterval,
                        floorRatio);
                    activeWaveGroups = lastGeneratedWaveResult.GeneratedGroups;
                    currentWaveExpectedCount = lastGeneratedWaveResult.TotalEnemyCount;
                }
                else
                {
                    lastGeneratedWaveResult = null;
                    activeWaveGroups = wave.SpawnGroups;
                    currentWaveExpectedCount = wave.TotalEnemyCount;
                }
            }

            currentWaveSpawnedCount = 0;
            currentWaveResolvedCount = 0;
            currentWaveKilledCount = 0;
            currentWaveLeakedCount = 0;
            currentWaveActiveCount = 0;

            UnsubscribeAllTrackedEnemies();

            int groupCount = activeWaveGroups != null ? activeWaveGroups.Count : 0;
            string waveTitle = wave != null ? wave.DisplayName : $"Endless Wave {CurrentWaveNumber}";
            string totalStr = IsEndlessSessionActive ? "∞" : TotalWaves.ToString();
            Debug.Log($"[WaveManager] Starting Wave {CurrentWaveNumber}/{totalStr}: {waveTitle} ({groupCount} groups, {currentWaveExpectedCount} enemies).");
            OnWaveStarted?.Invoke(currentWaveIndex, wave);

            activeWaveCoroutine = StartCoroutine(RunWaveRoutine(wave, currentWaveIndex));
            return true;
        }

        /// <summary>
        /// Stops any active wave, despawns enemies belonging to the current wave (leaving manual test
        /// enemies and placed towers untouched), and resets the wave sequence back to NotStarted.
        /// </summary>
        [ContextMenu("Test: Restart Wave Sequence")]
        public void RestartWaveSequence()
        {
            if (IsBaseDefeated)
            {
                Debug.LogWarning("[WaveManager] Cannot restart wave sequence after Base defeat (restart does not restore a defeated Base).");
                return;
            }

            if (IsLevelCompleted || LevelCompletionController.IsAnyLevelEnded)
            {
                Debug.LogWarning("[WaveManager] Cannot restart wave sequence after level completion (Victory is a terminal state for this run).");
                return;
            }

            StopAllWaveCoroutines();

            // Copy before despawning because Despawn triggers OnDespawning
            List<EnemyBase> toDespawn = new List<EnemyBase>(trackedWaveEnemies);
            UnsubscribeAllTrackedEnemies();

            for (int i = 0; i < toDespawn.Count; i++)
            {
                if (toDespawn[i] != null)
                {
                    toDespawn[i].Despawn();
                }
            }

            if (RootObstacleManager.Instance != null)
            {
                RootObstacleManager.Instance.ClearAllRoots();
            }

            state = WaveManagerState.NotStarted;
            currentWaveIndex = -1;
            activeWaveDefinition = null;
            isSpawningCurrentWave = false;
            activeSpawningGroupCount = 0;
            completedWaveIndicesThisRun.Clear();
            currentWaveExpectedCount = 0;
            currentWaveSpawnedCount = 0;
            currentWaveActiveCount = 0;
            currentWaveResolvedCount = 0;
            currentWaveKilledCount = 0;
            currentWaveLeakedCount = 0;
            completedWavesCount = 0;

            Debug.Log("[WaveManager] Prototype wave sequence restarted (ready for Wave 1).");
            OnWaveSequenceRestarted?.Invoke();
        }

        /// <summary>
        /// Cleans up active wave spawning state when Endless Mode transitions directly into the next harder PCG stage
        /// so the player can place towers on the fresh pedestals and start the next wave immediately.
        /// </summary>
        public void PrepareForEndlessStageShift()
        {
            if (IsBaseDefeated) return;
            StopAllWaveCoroutines();
            UnsubscribeAllTrackedEnemies();
            currentWaveExpectedCount = 0;
            currentWaveSpawnedCount = 0;
            currentWaveActiveCount = 0;
            currentWaveResolvedCount = 0;
            state = currentWaveIndex >= 0 ? WaveManagerState.WaveCompleted : WaveManagerState.NotStarted;
        }

        [ContextMenu("Test: Start Next Wave")]
        public void ContextStartNextWave()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[WaveManager] Enter Play Mode to start a wave.");
                return;
            }

            TryStartNextWave();
        }

        private IEnumerator RunWaveRoutine(WaveDefinition wave, int waveIndex)
        {
            IReadOnlyList<WaveSpawnGroup> groups = activeWaveGroups ?? wave.SpawnGroups;
            activeGroupCoroutines.Clear();
            activeSpawningGroupCount = 0;

            if (groups != null)
            {
                for (int g = 0; g < groups.Count; g++)
                {
                    if (IsBaseDefeated)
                    {
                        StopAllWaveCoroutines();
                        yield break;
                    }

                    WaveSpawnGroup group = groups[g];
                    if (group == null || group.Count <= 0) continue;

                    if (!enemySpawner.TryResolveSpawnRoute(group.SpawnId, out _, out string routeDiag))
                    {
                        Debug.LogError(
                            $"[WaveManager] Wave {waveIndex + 1} group '{group.GroupLabel}' failed route validation for SpawnId '{group.SpawnId}': {routeDiag}");
                        currentWaveExpectedCount = Mathf.Max(0, currentWaveExpectedCount - group.Count);
                        continue;
                    }

                    bool hasNextGroup = g < groups.Count - 1;
                    bool runConcurrently = hasNextGroup && group.SpawnConcurrentlyWithNextGroup;

                    activeSpawningGroupCount++;
                    Coroutine groupRoutine = StartCoroutine(RunSingleGroupRoutine(group, waveIndex));
                    activeGroupCoroutines.Add(groupRoutine);

                    if (!runConcurrently)
                    {
                        yield return groupRoutine;
                    }

                    if (IsBaseDefeated)
                    {
                        StopAllWaveCoroutines();
                        yield break;
                    }

                    if (hasNextGroup && group.DelayBeforeNextGroup > 0f)
                    {
                        yield return new WaitForSeconds(group.DelayBeforeNextGroup);
                    }
                }
            }

            // Wait until all concurrent group spawning routines have finished before marking wave spawning complete.
            while (activeSpawningGroupCount > 0)
            {
                if (IsBaseDefeated)
                {
                    StopAllWaveCoroutines();
                    yield break;
                }
                yield return null;
            }

            if (IsBaseDefeated)
            {
                StopAllWaveCoroutines();
                yield break;
            }

            isSpawningCurrentWave = false;
            activeWaveCoroutine = null;
            activeGroupCoroutines.Clear();

            Debug.Log($"[WaveManager] Wave {CurrentWaveNumber} finished spawning ({currentWaveSpawnedCount} spawned, {trackedWaveEnemies.Count} still active).");
            OnWaveSpawningCompleted?.Invoke(waveIndex, wave);

            // Handle the case where all enemies were already resolved before the final spawn wait ended (or wave had 0 enemies)
            EvaluateWaveCompletion();
        }

        private IEnumerator RunSingleGroupRoutine(WaveSpawnGroup group, int waveIndex)
        {
            try
            {
                for (int i = 0; i < group.Count; i++)
                {
                    if (IsBaseDefeated || state != WaveManagerState.InProgress)
                    {
                        yield break;
                    }

                    EnemyBase spawned = enemySpawner.SpawnEnemy(group.EnemyType, group.SpawnId, waveIndex);
                    if (spawned != null)
                    {
                        TrackWaveEnemy(spawned);
                        currentWaveSpawnedCount++;
                    }
                    else
                    {
                        // Keep expected count accurate if a misconfigured spawn failed so the wave cannot soft-lock
                        currentWaveExpectedCount = Mathf.Max(0, currentWaveExpectedCount - 1);
                    }

                    if (i < group.Count - 1 && group.SpawnInterval > 0f)
                    {
                        yield return new WaitForSeconds(group.SpawnInterval);
                    }
                }
            }
            finally
            {
                activeSpawningGroupCount = Mathf.Max(0, activeSpawningGroupCount - 1);
            }
        }

        private void StopAllWaveCoroutines()
        {
            if (activeWaveCoroutine != null)
            {
                StopCoroutine(activeWaveCoroutine);
                activeWaveCoroutine = null;
            }

            for (int i = 0; i < activeGroupCoroutines.Count; i++)
            {
                if (activeGroupCoroutines[i] != null)
                {
                    StopCoroutine(activeGroupCoroutines[i]);
                }
            }

            activeGroupCoroutines.Clear();
            activeSpawningGroupCount = 0;
            isSpawningCurrentWave = false;
        }

        /// <summary>
        /// Registers a Boss-summoned enemy into the active wave's tracked lifecycle so the wave
        /// cannot complete prematurely while summoned enemies remain alive, while rejecting invalid
        /// or already-destroyed enemies so the wave can never soft-lock.
        /// </summary>
        public bool RegisterSummonedWaveEnemy(EnemyBase summonedEnemy)
        {
            if (summonedEnemy == null || !summonedEnemy.IsAlive || summonedEnemy.HasCompletedLifecycle)
            {
                return false;
            }

            if (IsBaseDefeated || state != WaveManagerState.InProgress)
            {
                return false;
            }

            if (!trackedWaveEnemies.Contains(summonedEnemy))
            {
                TrackWaveEnemy(summonedEnemy);
                currentWaveExpectedCount++;
                currentWaveSpawnedCount++;
            }

            return true;
        }

        private void TrackWaveEnemy(EnemyBase enemy)
        {
            if (enemy == null || !trackedWaveEnemies.Add(enemy)) return;

            currentWaveActiveCount = trackedWaveEnemies.Count;
            enemy.OnDied += HandleTrackedEnemyDied;
            enemy.OnReachedBase += HandleTrackedEnemyReachedBase;
            enemy.OnDespawning += HandleTrackedEnemyDespawning;
        }

        private void HandleTrackedEnemyDied(EnemyBase enemy)
        {
            ResolveTrackedEnemy(enemy, wasKilled: true, reachedBase: false);
        }

        private void HandleTrackedEnemyReachedBase(EnemyBase enemy, int leakDamage)
        {
            ResolveTrackedEnemy(enemy, wasKilled: false, reachedBase: true);
        }

        private void HandleTrackedEnemyDespawning(EnemyBase enemy)
        {
            // Fallback in case a wave enemy is manually despawned (e.g., ClearActiveEnemies); counted once only
            ResolveTrackedEnemy(enemy, wasKilled: false, reachedBase: false);
        }

        private void ResolveTrackedEnemy(EnemyBase enemy, bool wasKilled, bool reachedBase)
        {
            if (enemy == null) return;

            // HashSet.Remove guarantees every wave enemy is resolved and counted EXACTLY ONCE
            if (!trackedWaveEnemies.Remove(enemy)) return;

            enemy.OnDied -= HandleTrackedEnemyDied;
            enemy.OnReachedBase -= HandleTrackedEnemyReachedBase;
            enemy.OnDespawning -= HandleTrackedEnemyDespawning;

            currentWaveActiveCount = trackedWaveEnemies.Count;
            currentWaveResolvedCount++;
            if (wasKilled) currentWaveKilledCount++;
            if (reachedBase) currentWaveLeakedCount++;

            EvaluateWaveCompletion();
        }

        private void EvaluateWaveCompletion()
        {
            if (IsBaseDefeated || state != WaveManagerState.InProgress) return;
            if (isSpawningCurrentWave || activeSpawningGroupCount > 0) return;

            // Defensively prune any destroyed or already-completed references so invalid entries never stall wave completion.
            if (trackedWaveEnemies.Count > 0)
            {
                trackedWaveEnemies.RemoveWhere(e => e == null || e.HasCompletedLifecycle || !e.IsAlive);
                currentWaveActiveCount = trackedWaveEnemies.Count;
            }

            if (trackedWaveEnemies.Count > 0) return;

            // Authoritative guard preventing duplicate wave completion or duplicate wave rewards for the same wave index.
            if (!completedWaveIndicesThisRun.Add(currentWaveIndex)) return;

            completedWavesCount++;
            WaveDefinition completedWave = activeWaveDefinition;
            int completedIndex = currentWaveIndex;

            bool finishedAll = !HasMoreWaves;
            state = finishedAll ? WaveManagerState.AllWavesCompleted : WaveManagerState.WaveCompleted;

            Debug.Log($"[WaveManager] Wave {completedIndex + 1}/{(IsEndlessSessionActive ? "∞" : TotalWaves.ToString())} COMPLETED! (Spawned={currentWaveSpawnedCount}, Resolved={currentWaveResolvedCount}, Killed={currentWaveKilledCount}, Leaked={currentWaveLeakedCount}).");
            OnWaveCompleted?.Invoke(completedIndex, completedWave);

            // In Endless Mode, when the stage's final wave before a shift completes, shift DIRECTLY into the next harder map
            // (no Victory popup — removes towers, applies carryover gold, rebuilds PCG arena cleanly).
            if (IsEndlessSessionActive && EndlessModeSessionController.IsShiftDueForNextWave)
            {
                var runner = EndlessShiftTransitionRunner.Instance;
                if (runner == null || !runner.IsTransitionActive)
                {
                    EndlessModeSessionController.TriggerMapShiftWithOverlay(
                        enemySpawner != null ? enemySpawner.Database : null,
                        seed: null);
                }
                return;
            }

            if (finishedAll)
            {
                Debug.Log("[WaveManager] All prototype waves completed.");
                OnAllWavesCompleted?.Invoke();
            }
        }

        private void UnsubscribeAllTrackedEnemies()
        {
            foreach (EnemyBase enemy in trackedWaveEnemies)
            {
                if (enemy == null) continue;
                enemy.OnDied -= HandleTrackedEnemyDied;
                enemy.OnReachedBase -= HandleTrackedEnemyReachedBase;
                enemy.OnDespawning -= HandleTrackedEnemyDespawning;
            }

            trackedWaveEnemies.Clear();
            currentWaveActiveCount = 0;
        }

        private void HandleBaseDefeated()
        {
            StopAllWaveCoroutines();
            state = WaveManagerState.Defeated;

            Debug.Log("[WaveManager] Base defeated — wave spawning and progression halted. Active enemies preserved for inspection.");
        }

        private void SubscribeToBaseHealth()
        {
            if (playerBaseHealth == null)
            {
                playerBaseHealth = PlayerBaseHealth.Instance;
            }

            if (playerBaseHealth != null && subscribedBaseHealth != playerBaseHealth)
            {
                UnsubscribeFromBaseHealth();
                subscribedBaseHealth = playerBaseHealth;
                subscribedBaseHealth.OnBaseDefeated += HandleBaseDefeated;
            }

            if (subscribedBaseHealth != null && subscribedBaseHealth.IsDefeated && state != WaveManagerState.Defeated)
            {
                HandleBaseDefeated();
            }
        }

        private void UnsubscribeFromBaseHealth()
        {
            if (subscribedBaseHealth != null)
            {
                subscribedBaseHealth.OnBaseDefeated -= HandleBaseDefeated;
                subscribedBaseHealth = null;
            }
        }

        private static bool WasStartNextWaveKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.spaceKey.wasPressedThisFrame || kb.nKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.N);
#endif
        }

        private static bool WasRestartKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.R);
#endif
        }
    }
}
