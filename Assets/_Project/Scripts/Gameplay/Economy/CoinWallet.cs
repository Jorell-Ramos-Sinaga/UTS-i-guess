using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.Economy
{
    /// <summary>
    /// Modular, event-driven in-level Coins wallet and reward coordinator.
    /// Reusable across all Forest (and future Act) maps via LevelEconomyConfig.
    /// - Initializes starting Coins once per run.
    /// - Awards Coins on eligible wave-owned enemy kills (EnemyBase.OnAnyEnemyDied) at most once per enemy.
    /// - Awards Coins on genuinely completed waves (WaveManager.OnWaveCompleted) at most once per wave.
    /// - Prevents duplicate rewards across WaveManager restarts without silently resetting Coins.
    /// - Stops accepting gameplay rewards once the level reaches a terminal state (Victory or Defeated).
    /// - Exposes atomic CanAfford / TrySpendCoins / AddCoins API for future tower purchasing & upgrades.
    /// </summary>
    public class CoinWallet : MonoBehaviour
    {
        public static CoinWallet Instance { get; private set; }

        [Header("Economy Configuration")]
        [SerializeField] private LevelEconomyConfig economyConfig;

        [Header("Observed Gameplay Systems")]
        [SerializeField] private WaveManager waveManager;
        [SerializeField] private LevelCompletionController levelCompletion;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;

        [Header("Runtime Wallet Status (Read-Only)")]
        [SerializeField] private int currentCoins;
        [SerializeField] private int totalCoinsEarned;
        [SerializeField] private int totalCoinsSpent;
        [SerializeField] private bool hasInitializedStartingCoins;
        [SerializeField] private int rewardedEnemyKillCount;
        [SerializeField] private int rewardedWaveCount;

        private readonly HashSet<EntityId> rewardedEnemyIds = new HashSet<EntityId>();
        private readonly HashSet<int> rewardedWaveIndices = new HashSet<int>();
        private readonly HashSet<int> startedWaveIndices = new HashSet<int>();
        private readonly HashSet<int> lockedRestartedWaveIndices = new HashSet<int>();

        private WaveManager subscribedWaveManager;

        public LevelEconomyConfig EconomyConfig => economyConfig;
        public int CurrentCoins => currentCoins;
        public int LastAppliedDdaBonusCoins { get; private set; }
        public int TotalCoinsEarned => totalCoinsEarned;
        public int TotalCoinsSpent => totalCoinsSpent;
        public bool HasInitializedStartingCoins => hasInitializedStartingCoins;
        public int RewardedEnemyKillCount => rewardedEnemyKillCount;
        public int RewardedWaveCount => rewardedWaveCount;
        public bool IsGameplayRewardLocked => IsLevelTerminal();

        /// <summary>
        /// Fired whenever CurrentCoins changes. Parameters: (previousBalance, newBalance).
        /// </summary>
        public event Action<int, int> OnBalanceChanged;

        /// <summary>
        /// Fired whenever an atomic CoinTransaction is recorded (includes delta, balances, source, and reason).
        /// </summary>
        public event Action<CoinTransaction> OnTransactionRecorded;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }
            else if (Instance != this)
            {
                Debug.LogWarning($"[CoinWallet] Multiple instances detected; keeping primary active instance '{Instance.name}' (secondary: '{name}').");
            }

            currentCoins = 0;
            totalCoinsEarned = 0;
            totalCoinsSpent = 0;
            hasInitializedStartingCoins = false;
            rewardedEnemyKillCount = 0;
            rewardedWaveCount = 0;
            rewardedEnemyIds.Clear();
            rewardedWaveIndices.Clear();
            startedWaveIndices.Clear();
            lockedRestartedWaveIndices.Clear();
        }

        private void OnEnable()
        {
            SubscribeToSystems();
        }

        private void Start()
        {
            SubscribeToSystems();

            if (!hasInitializedStartingCoins)
            {
                if (!GearProgressionService.HasActiveSlot) GearProgressionService.SelectSlot(0, createIfMissing: true);
                int configuredStart = economyConfig != null ? economyConfig.StartingCoins : 0;
                int effectiveStart = GearProgressionService.GetEffectiveStartingCoins(configuredStart);
                EndlessModeId? activeEndless = EndlessModeSessionController.IsSessionActive
                    ? (EndlessModeId?)EndlessModeSessionController.ActiveMode
                    : null;
                int ddaBonus = GearProgressionService.GetActiveDdaBonusStartingCoins(gameObject.scene.name, activeEndless);
                LastAppliedDdaBonusCoins = ddaBonus;
                InitializeStartingBalance(effectiveStart + ddaBonus);
            }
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
        /// Initializes the starting Coins balance exactly once per level run.
        /// Rejects negative amounts or duplicate initialization attempts.
        /// </summary>
        public bool InitializeStartingBalance(int startingAmount)
        {
            if (hasInitializedStartingCoins)
            {
                Debug.LogWarning("[CoinWallet] Ignored duplicate InitializeStartingBalance call (starting Coins are awarded once per run).");
                return false;
            }

            if (startingAmount < 0)
            {
                Debug.LogWarning($"[CoinWallet] Rejected invalid negative starting Coins amount ({startingAmount}).");
                return false;
            }

            hasInitializedStartingCoins = true;

            if (startingAmount == 0)
            {
                // Keep balance at 0 (safe TBD default) and record no spurious positive delta.
                Debug.Log("[CoinWallet] Initialized starting balance: 0 Coins (TBD default).");
                return true;
            }

            int previous = currentCoins;
            currentCoins += startingAmount;
            totalCoinsEarned += startingAmount;

            RecordAndNotify(startingAmount, previous, currentCoins, CoinSource.StartingCoins, "Starting Coins");
            return true;
        }

        /// <summary>
        /// Assigns a LevelEconomyConfig at runtime (e.g., per-map setup or controlled testing).
        /// Does not re-award starting Coins if already initialized.
        /// </summary>
        public void SetEconomyConfig(LevelEconomyConfig config)
        {
            economyConfig = config;
        }

        /// <summary>
        /// Returns true if amount is strictly positive and CurrentCoins is at least amount.
        /// </summary>
        public bool CanAfford(int amount)
        {
            return amount > 0 && currentCoins >= amount;
        }

        /// <summary>
        /// Atomically adds Coins from the specified CoinSource.
        /// Rejects zero/negative amounts and blocks gameplay rewards after a terminal level state.
        /// </summary>
        public bool AddCoins(int amount, CoinSource source, string reason = null)
        {
            if (amount <= 0)
            {
                Debug.LogWarning($"[CoinWallet] Rejected invalid AddCoins amount ({amount}) from source '{source}'.");
                return false;
            }

            if (source == CoinSource.Spend)
            {
                Debug.LogWarning("[CoinWallet] Rejected AddCoins with CoinSource.Spend; use TrySpendCoins instead.");
                return false;
            }

            if (IsGameplayRewardSource(source) && IsLevelTerminal())
            {
                Debug.LogWarning($"[CoinWallet] Blocked gameplay reward ({amount} from {source}) because level has reached a terminal state.");
                return false;
            }

            int previous = currentCoins;
            currentCoins += amount;
            totalCoinsEarned += amount;

            RecordAndNotify(amount, previous, currentCoins, source, reason ?? source.ToString());
            return true;
        }

        /// <summary>
        /// Atomically deducts Coins if amount is positive and CurrentCoins >= amount.
        /// Rejects zero, negative, or unaffordable amounts; balance can never become negative.
        /// </summary>
        public bool TrySpendCoins(int amount, string reason = null)
        {
            if (amount <= 0)
            {
                Debug.LogWarning($"[CoinWallet] Rejected invalid TrySpendCoins amount ({amount}).");
                return false;
            }

            if (!CanAfford(amount))
            {
                Debug.LogWarning($"[CoinWallet] Insufficient Coins: tried to spend {amount}, current balance is {currentCoins}.");
                return false;
            }

            int previous = currentCoins;
            currentCoins -= amount;
            totalCoinsSpent += amount;

            RecordAndNotify(-amount, previous, currentCoins, CoinSource.Spend, reason ?? "Spend");
            return true;
        }

        /// <summary>
        /// Sets the wallet balance directly for an Endless Mode stage/win transition
        /// (e.g., remainingGold + 100 + 100 * 0.25 * winCount) and notifies HUD/listeners immediately.
        /// </summary>
        public int SetBalanceForEndlessTransition(int newBalance, string reason = "Endless Stage Carryover Gold")
        {
            int safeBalance = Mathf.Max(0, newBalance);
            int previous = currentCoins;
            int delta = safeBalance - previous;
            currentCoins = safeBalance;
            if (delta > 0)
            {
                totalCoinsEarned += delta;
            }
            hasInitializedStartingCoins = true;

            RecordAndNotify(delta, previous, currentCoins, CoinSource.StartingCoins, reason ?? "Endless Stage Carryover Gold");
            return currentCoins;
        }

        private void HandleEnemyDied(EnemyBase enemy)
        {
            if (enemy == null) return;
            if (IsLevelTerminal()) return;

            // Only level/wave-owned enemies are eligible for kill rewards; manual/test spawns (originWaveIndex == -1) are excluded.
            if (!enemy.BelongsToWave) return;

            // Boss-summoned enemies (e.g., Forest Guardian's Call of the Trunks) grant 0 Coins to prevent farming exploits.
            if (enemy.IsSummonedByBoss) return;

            // Authoritative per-enemy identity deduplication: each EnemyBase instance can grant a kill reward at most once.
            EntityId enemyId = enemy.GetEntityId();
            if (!rewardedEnemyIds.Add(enemyId)) return;

            int waveIndex = enemy.OriginWaveIndex;

            // Prevent wave-restart farming without imposing a count cap on legitimate enemies (e.g., future boss summons):
            // if a wave index was already completed OR already started prior to a WaveManager restart, do not grant replayed kill rewards.
            if (rewardedWaveIndices.Contains(waveIndex) || lockedRestartedWaveIndices.Contains(waveIndex))
            {
                return;
            }

            rewardedEnemyKillCount++;

            if (economyConfig == null) return;
            int reward = economyConfig.GetEnemyKillReward(enemy.TypeId);
            if (reward <= 0) return;

            string enemyLabel = enemy.Definition != null ? enemy.Definition.DisplayName : enemy.name;
            AddCoins(reward, CoinSource.EnemyKill, $"Killed {enemyLabel} (Wave {waveIndex + 1})");
        }

        private void HandleWaveStarted(int waveIndex, WaveDefinition wave)
        {
            if (waveIndex >= 0)
            {
                startedWaveIndices.Add(waveIndex);
            }
        }

        private void HandleWaveSequenceRestarted()
        {
            // Permanently lock any wave indices already started before this sequence restart
            // so restarting mid-wave or post-wave cannot be exploited to farm Coins.
            foreach (int waveIndex in startedWaveIndices)
            {
                lockedRestartedWaveIndices.Add(waveIndex);
            }
        }

        private void HandleWaveCompleted(int waveIndex, WaveDefinition wave)
        {
            if (waveIndex < 0) return;
            if (IsLevelTerminal()) return;

            // Verify this event represents a genuinely completed wave with all wave-owned enemies resolved.
            if (waveManager != null)
            {
                if (waveManager.IsBaseDefeated) return;
                if (waveManager.IsSpawningCurrentWave) return;
                if (waveManager.CurrentWaveActiveCount > 0) return;
            }

            // Guarantee each wave index grants its clear reward at most once (including across active restarts).
            if (!rewardedWaveIndices.Add(waveIndex))
            {
                Debug.LogWarning($"[CoinWallet] Ignored duplicate wave clear reward for Wave {waveIndex + 1}.");
                return;
            }

            rewardedWaveCount++;

            if (economyConfig == null) return;
            int reward = economyConfig.GetWaveClearReward(waveIndex);
            if (reward <= 0) return;

            string waveLabel = wave != null ? wave.DisplayName : $"Wave {waveIndex + 1}";
            AddCoins(reward, CoinSource.WaveClear, $"Cleared {waveLabel}");
        }

        private bool IsLevelTerminal()
        {
            if (playerBaseHealth != null && playerBaseHealth.IsDefeated) return true;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return true;
            if (levelCompletion != null && levelCompletion.IsTerminalState) return true;
            if (LevelCompletionController.IsAnyLevelEnded) return true;
            return false;
        }

        private static bool IsGameplayRewardSource(CoinSource source)
        {
            return source == CoinSource.EnemyKill || source == CoinSource.WaveClear;
        }

        private void RecordAndNotify(int delta, int previousBalance, int newBalance, CoinSource source, string reason)
        {
            CoinTransaction tx = new CoinTransaction(delta, previousBalance, newBalance, source, reason);
            string sign = delta >= 0 ? "+" : string.Empty;
            Debug.Log($"[CoinWallet] {sign}{delta} Coins ({source}: {reason}) -> Balance: {newBalance}");

            InvokeBalanceChangedSafely(previousBalance, newBalance);
            InvokeTransactionRecordedSafely(tx);
        }

        private void InvokeBalanceChangedSafely(int previousBalance, int newBalance)
        {
            Action<int, int> handlers = OnBalanceChanged;
            if (handlers == null) return;

            foreach (Delegate d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<int, int>)d).Invoke(previousBalance, newBalance);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[CoinWallet] Exception in OnBalanceChanged subscriber '{d.Method.DeclaringType?.Name}.{d.Method.Name}': {ex.Message}");
                }
            }
        }

        private void InvokeTransactionRecordedSafely(CoinTransaction tx)
        {
            Action<CoinTransaction> handlers = OnTransactionRecorded;
            if (handlers == null) return;

            foreach (Delegate d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<CoinTransaction>)d).Invoke(tx);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[CoinWallet] Exception in OnTransactionRecorded subscriber '{d.Method.DeclaringType?.Name}.{d.Method.Name}': {ex.Message}");
                }
            }
        }

        private void SubscribeToSystems()
        {
            if (playerBaseHealth == null)
            {
                playerBaseHealth = PlayerBaseHealth.Instance;
            }

            if (levelCompletion == null)
            {
                levelCompletion = LevelCompletionController.Instance;
            }

            if (waveManager == null)
            {
                waveManager = FindAnyObjectByType<WaveManager>();
            }

            EnemyBase.OnAnyEnemyDied -= HandleEnemyDied;
            EnemyBase.OnAnyEnemyDied += HandleEnemyDied;

            if (waveManager != null && subscribedWaveManager != waveManager)
            {
                if (subscribedWaveManager != null)
                {
                    subscribedWaveManager.OnWaveStarted -= HandleWaveStarted;
                    subscribedWaveManager.OnWaveCompleted -= HandleWaveCompleted;
                    subscribedWaveManager.OnWaveSequenceRestarted -= HandleWaveSequenceRestarted;
                }

                subscribedWaveManager = waveManager;
                subscribedWaveManager.OnWaveStarted += HandleWaveStarted;
                subscribedWaveManager.OnWaveCompleted += HandleWaveCompleted;
                subscribedWaveManager.OnWaveSequenceRestarted += HandleWaveSequenceRestarted;
            }
        }

        private void UnsubscribeFromSystems()
        {
            EnemyBase.OnAnyEnemyDied -= HandleEnemyDied;

            if (subscribedWaveManager != null)
            {
                subscribedWaveManager.OnWaveStarted -= HandleWaveStarted;
                subscribedWaveManager.OnWaveCompleted -= HandleWaveCompleted;
                subscribedWaveManager.OnWaveSequenceRestarted -= HandleWaveSequenceRestarted;
                subscribedWaveManager = null;
            }
        }
    }
}
