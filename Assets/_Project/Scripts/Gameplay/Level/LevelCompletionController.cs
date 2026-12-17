using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.Level
{
    public enum LevelState
    {
        NotStarted = 0,
        InProgress = 1,
        Victory = 2,
        Defeated = 3
    }

    /// <summary>
    /// Modular level state and completion controller reusable across all maps.
    /// Coordinates WaveManager, PlayerBaseHealth, and level-owned EnemyBase tracking so that:
    /// - Level starts in NotStarted and enters InProgress when Wave 1 starts.
    /// - Victory triggers only when all configured waves have finished spawning and been resolved,
    ///   zero living level-owned enemies remain, and the Player Base is still Active.
    /// - Base Defeat always takes priority over Victory, and Victory/Defeated are mutually exclusive
    ///   terminal states whose events fire at most once per run.
    /// </summary>
    public class LevelCompletionController : MonoBehaviour
    {
        public static LevelCompletionController Instance { get; private set; }

        /// <summary>
        /// True when the active level has reached a terminal state (Victory or Defeated).
        /// </summary>
        public static bool IsAnyLevelEnded => Instance != null && Instance.IsTerminalState;

        /// <summary>
        /// True when the active level has reached Victory.
        /// </summary>
        public static bool IsAnyLevelVictory => Instance != null && Instance.IsVictory;

        [Header("Required References")]
        [SerializeField] private WaveManager waveManager;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;

        [Header("Runtime Level Status (Read-Only)")]
        [SerializeField] private LevelState state = LevelState.NotStarted;
        [SerializeField] private int finalWaveNumber;
        [SerializeField] private int completedWavesCount;

        private WaveManager subscribedWaveManager;
        private PlayerBaseHealth subscribedBaseHealth;
        private bool hasTriggeredTerminalState;

        public WaveManager WaveManager => waveManager;
        public PlayerBaseHealth BaseHealth => playerBaseHealth;
        public LevelState State => state;
        public bool IsNotStarted => state == LevelState.NotStarted;
        public bool IsInProgress => state == LevelState.InProgress;
        public bool IsVictory => state == LevelState.Victory;
        public bool IsDefeated => state == LevelState.Defeated;
        public bool IsTerminalState => state == LevelState.Victory || state == LevelState.Defeated;
        public int FinalWaveNumber => finalWaveNumber;
        public int CompletedWavesCount => completedWavesCount;
        public int TotalWaves => waveManager != null ? waveManager.TotalWaves : 0;
        public bool HasRecordedVictoryReward { get; private set; }
        public LevelVictoryRewardResult LastVictoryReward { get; private set; }
        public bool HasRecordedDefeatReduction { get; private set; }
        public bool HasRegeneratedMapOnWin { get; private set; }
        public PedestalAuditReport LastWinRegenAudit { get; private set; }

        /// <summary>
        /// Triggers level Victory immediately (used for debugging/testing win-triggered map+path regeneration & weight boost).
        /// </summary>
        public void ForceTriggerVictoryForDebug()
        {
            TriggerVictory();
        }
        public LevelDefeatReductionResult LastDefeatReduction { get; private set; }

        /// <summary>
        /// Fired whenever LevelState transitions. Parameters: (previousState, newState).
        /// </summary>
        public event Action<LevelState, LevelState> OnStateChanged;

        /// <summary>
        /// Fired when the level transitions from NotStarted to InProgress.
        /// </summary>
        public event Action OnLevelStarted;

        /// <summary>
        /// Fired exactly once when the level reaches Victory. Parameter is the final wave number.
        /// </summary>
        public event Action<int> OnLevelVictory;

        /// <summary>
        /// Fired exactly once when the level reaches Defeated.
        /// </summary>
        public event Action OnLevelDefeated;

        /// <summary>
        /// Fired when an active (non-terminal) run is restarted back to NotStarted.
        /// </summary>
        public event Action OnLevelReset;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning($"[LevelCompletionController] Multiple instances detected; replacing active reference with '{name}'.");
            }
            Instance = this;

            state = LevelState.NotStarted;
            finalWaveNumber = 0;
            completedWavesCount = 0;
            hasTriggeredTerminalState = false;
        }

        private void OnEnable()
        {
            SubscribeToSystems();
        }

        private void Start()
        {
            SubscribeToSystems();
        }

        private void OnDisable()
        {
            UnsubscribeFromSystems();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Counts living enemies that belong to the level's waves (EnemyBase.BelongsToWave == true).
        /// Manual/test-spawned enemies (originWaveIndex == -1) are intentionally excluded.
        /// </summary>
        public static int CountLivingLevelOwnedEnemies()
        {
            IReadOnlyList<EnemyBase> active = EnemyBase.ActiveEnemies;
            int count = 0;
            for (int i = 0; i < active.Count; i++)
            {
                EnemyBase enemy = active[i];
                if (enemy != null && enemy.IsAlive && enemy.BelongsToWave)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Evaluates whether all level completion conditions are currently satisfied.
        /// Safe to call repeatedly; transitions to Victory at most once and never after Defeat.
        /// </summary>
        public bool EvaluateVictoryConditions()
        {
            if (hasTriggeredTerminalState || IsTerminalState) return false;

            // Base defeat always takes priority over Victory.
            if (IsBaseCurrentlyDefeated())
            {
                TriggerDefeated();
                return false;
            }

            if (waveManager == null || waveManager.TotalWaves <= 0) return false;
            if (waveManager.State != WaveManagerState.AllWavesCompleted) return false;
            if (waveManager.IsSpawningCurrentWave) return false;
            if (waveManager.HasMoreWaves) return false;
            if (waveManager.CurrentWaveActiveCount > 0) return false;
            if (CountLivingLevelOwnedEnemies() > 0) return false;

            TriggerVictory();
            return true;
        }

        private bool IsBaseCurrentlyDefeated()
        {
            if (playerBaseHealth != null)
            {
                return playerBaseHealth.IsDefeated || playerBaseHealth.CurrentHp <= 0;
            }

            return PlayerBaseHealth.IsAnyBaseDefeated;
        }

        private void HandleWaveStarted(int waveIndex, WaveDefinition wave)
        {
            if (hasTriggeredTerminalState || IsTerminalState) return;

            if (IsBaseCurrentlyDefeated())
            {
                TriggerDefeated();
                return;
            }

            if (state == LevelState.NotStarted)
            {
                LevelState previous = state;
                state = LevelState.InProgress;
                Debug.Log($"[LevelCompletionController] Level started (Wave {waveIndex + 1}/{TotalWaves}).");
                OnStateChanged?.Invoke(previous, state);
                OnLevelStarted?.Invoke();
            }
        }

        private void HandleWaveCompleted(int waveIndex, WaveDefinition wave)
        {
            if (hasTriggeredTerminalState || IsTerminalState) return;
            completedWavesCount = waveManager != null ? waveManager.CompletedWavesCount : waveIndex + 1;
        }

        private void HandleAllWavesCompleted()
        {
            if (waveManager != null)
            {
                completedWavesCount = waveManager.CompletedWavesCount;
            }

            EvaluateVictoryConditions();
        }

        private void HandleWaveSequenceRestarted()
        {
            // Completed or defeated runs are terminal and must never silently reset into an inconsistent state.
            if (hasTriggeredTerminalState || IsTerminalState)
            {
                Debug.LogWarning($"[LevelCompletionController] Ignored wave restart because level is in terminal state '{state}'.");
                return;
            }

            LevelState previous = state;
            state = LevelState.NotStarted;
            finalWaveNumber = 0;
            completedWavesCount = 0;

            Debug.Log("[LevelCompletionController] Active run restarted — level state reset to NotStarted.");
            if (previous != state)
            {
                OnStateChanged?.Invoke(previous, state);
            }
            OnLevelReset?.Invoke();
        }

        private void HandleBaseDefeated()
        {
            TriggerDefeated();
        }

        private void TriggerVictory()
        {
            if (hasTriggeredTerminalState || IsTerminalState) return;
            if (IsBaseCurrentlyDefeated())
            {
                TriggerDefeated();
                return;
            }

            // ENDLESS MODE: NEVER show a Victory screen or lock the run in a terminal Victory state.
            // Transition DIRECTLY into the next harder PCG arena (removing all towers, incrementing winCount,
            // applying progressive carryover gold remainingGold + 100 + 100 * 0.25 * winCount).
            if (EndlessModeSessionController.IsSessionActive)
            {
                if (state == LevelState.NotStarted)
                {
                    LevelState prev = state;
                    state = LevelState.InProgress;
                    OnStateChanged?.Invoke(prev, state);
                }

                HasRegeneratedMapOnWin = true;
                var spawner = waveManager != null ? waveManager.Spawner : FindAnyObjectByType<EnemySpawner>();
                EndlessModeSessionController.TriggerMapShiftWithOverlay(
                    spawner != null ? spawner.Database : null,
                    seed: null,
                    onCompleted: audit =>
                    {
                        LastWinRegenAudit = audit;
                    });

                Debug.Log($"[LevelCompletionController] Endless stage cleared — skipped Victory screen and shifted directly to next harder PCG stage (winCount -> {EndlessModeSessionController.EndlessWinCount + 1}).");
                return;
            }

            hasTriggeredTerminalState = true;
            LevelState previous = state;
            state = LevelState.Victory;
            finalWaveNumber = waveManager != null ? Mathf.Max(waveManager.CurrentWaveNumber, waveManager.TotalWaves) : 0;
            completedWavesCount = waveManager != null ? waveManager.CompletedWavesCount : completedWavesCount;

            HasRecordedVictoryReward = false;
            if (!GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SelectSlot(0, createIfMissing: true);
            }
            if (GearProgressionService.HasActiveSlot)
            {
                int finalHp = playerBaseHealth != null
                    ? playerBaseHealth.CurrentHp
                    : (PlayerBaseHealth.Instance != null ? PlayerBaseHealth.Instance.CurrentHp : 0);
                LastVictoryReward = GearProgressionService.RecordLevelVictory(gameObject.scene.name, finalHp);
                HasRecordedVictoryReward = true;
            }

            // Normal Campaign levels (Maps 1-9) preserve their designed layout untouched and show the Win UI cleanly.
            HasRegeneratedMapOnWin = false;

            Debug.Log($"[LevelCompletionController] LEVEL COMPLETED! Final Wave: {finalWaveNumber}/{TotalWaves} | CampaignLayoutPreserved=True.");
            OnStateChanged?.Invoke(previous, state);
            OnLevelVictory?.Invoke(finalWaveNumber);
        }

        private void TriggerDefeated()
        {
            if (hasTriggeredTerminalState || IsTerminalState) return;

            hasTriggeredTerminalState = true;
            LevelState previous = state;
            state = LevelState.Defeated;

            HasRecordedDefeatReduction = false;
            if (!GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SelectSlot(0, createIfMissing: true);
            }
            if (EndlessModeSessionController.IsSessionActive)
            {
                EndlessModeSessionController.EndSession(endedInDefeat: true);
            }
            else if (GearProgressionService.HasActiveSlot)
            {
                LastDefeatReduction = GearProgressionService.RecordLevelDefeat(gameObject.scene.name);
                HasRecordedDefeatReduction = true;
            }

            Debug.Log("[LevelCompletionController] LEVEL DEFEATED (Base reached 0 HP).");
            OnStateChanged?.Invoke(previous, state);
            OnLevelDefeated?.Invoke();
        }

        private void SubscribeToSystems()
        {
            if (playerBaseHealth == null)
            {
                playerBaseHealth = PlayerBaseHealth.Instance;
            }

            if (waveManager == null)
            {
                waveManager = FindAnyObjectByType<WaveManager>();
            }

            if (playerBaseHealth != null && subscribedBaseHealth != playerBaseHealth)
            {
                if (subscribedBaseHealth != null)
                {
                    subscribedBaseHealth.OnBaseDefeated -= HandleBaseDefeated;
                }
                subscribedBaseHealth = playerBaseHealth;
                subscribedBaseHealth.OnBaseDefeated += HandleBaseDefeated;
            }

            if (waveManager != null && subscribedWaveManager != waveManager)
            {
                if (subscribedWaveManager != null)
                {
                    subscribedWaveManager.OnWaveStarted -= HandleWaveStarted;
                    subscribedWaveManager.OnWaveCompleted -= HandleWaveCompleted;
                    subscribedWaveManager.OnAllWavesCompleted -= HandleAllWavesCompleted;
                    subscribedWaveManager.OnWaveSequenceRestarted -= HandleWaveSequenceRestarted;
                }

                subscribedWaveManager = waveManager;
                subscribedWaveManager.OnWaveStarted += HandleWaveStarted;
                subscribedWaveManager.OnWaveCompleted += HandleWaveCompleted;
                subscribedWaveManager.OnAllWavesCompleted += HandleAllWavesCompleted;
                subscribedWaveManager.OnWaveSequenceRestarted += HandleWaveSequenceRestarted;
            }

            // Reconcile if Base was already defeated before subscription
            if (IsBaseCurrentlyDefeated() && !hasTriggeredTerminalState)
            {
                TriggerDefeated();
            }
        }

        private void UnsubscribeFromSystems()
        {
            if (subscribedBaseHealth != null)
            {
                subscribedBaseHealth.OnBaseDefeated -= HandleBaseDefeated;
                subscribedBaseHealth = null;
            }

            if (subscribedWaveManager != null)
            {
                subscribedWaveManager.OnWaveStarted -= HandleWaveStarted;
                subscribedWaveManager.OnWaveCompleted -= HandleWaveCompleted;
                subscribedWaveManager.OnAllWavesCompleted -= HandleAllWavesCompleted;
                subscribedWaveManager.OnWaveSequenceRestarted -= HandleWaveSequenceRestarted;
                subscribedWaveManager = null;
            }
        }
    }
}
