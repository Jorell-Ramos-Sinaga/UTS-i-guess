using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Enemies;

namespace Crystalforge.Gameplay.Economy
{
    [Serializable]
    public struct EnemyKillRewardEntry
    {
        public EnemyTypeId enemyType;
        [Min(0)] public int coins;
    }

    [Serializable]
    public struct WaveClearRewardEntry
    {
        [Tooltip("Zero-based wave index (0 = Wave 1, 1 = Wave 2, ...).")]
        [Min(0)] public int waveIndex;
        [Min(0)] public int coins;
    }

    /// <summary>
    /// Reusable per-map Coins economy configuration ScriptableObject.
    /// All numerical reward defaults are intentionally 0 (TBD) until finalized in the GDD.
    /// Each Forest map (or later Act map) can reference its own LevelEconomyConfig asset.
    /// </summary>
    [CreateAssetMenu(fileName = "EconomyConfig_New", menuName = "CRYSTALFORGE/Economy/Level Economy Config")]
    public class LevelEconomyConfig : ScriptableObject
    {
        [Header("Configuration Identity")]
        [SerializeField] private string configId = "proto_forest_economy";
        [SerializeField] private string displayName = "Prototype Forest Economy (TBD)";

        [Header("Prototype Placeholder Status")]
        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Marks these economy values as temporary pending final GDD balancing.")]
        [SerializeField] private bool valuesAreTbd = true;

        [TextArea(2, 4)]
        [SerializeField] private string tbdNotes =
            "PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Values are temporary prototype settings and subject to future GDD balancing.";

        [Header("Starting Coins (PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE)")]
        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Coins awarded once when a level run initializes.")]
        [Min(0)]
        [SerializeField] private int startingCoins = 0;

        [Header("Enemy Kill Rewards (PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE)")]
        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Default Coins awarded per eligible wave-owned enemy kill when no per-type override exists.")]
        [Min(0)]
        [SerializeField] private int defaultEnemyKillReward = 0;

        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Per-enemy-type kill reward overrides.")]
        [SerializeField] private List<EnemyKillRewardEntry> enemyKillRewardOverrides = new List<EnemyKillRewardEntry>();

        [Header("Wave Clear Rewards (PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE)")]
        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Default Coins awarded per genuinely completed wave when no per-wave override exists.")]
        [Min(0)]
        [SerializeField] private int defaultWaveClearReward = 0;

        [Tooltip("Optional per-wave-index clear reward overrides (leave empty unless a map needs custom wave rewards).")]
        [SerializeField] private List<WaveClearRewardEntry> waveClearRewardOverrides = new List<WaveClearRewardEntry>();

        public string ConfigId => string.IsNullOrEmpty(configId) ? name : configId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? ConfigId : displayName;
        public bool ValuesAreTbd => valuesAreTbd;
        public string TbdNotes => tbdNotes;
        public int StartingCoins => Mathf.Max(0, startingCoins);
        public int DefaultEnemyKillReward => Mathf.Max(0, defaultEnemyKillReward);
        public int DefaultWaveClearReward => Mathf.Max(0, defaultWaveClearReward);
        public IReadOnlyList<EnemyKillRewardEntry> EnemyKillRewardOverrides => enemyKillRewardOverrides;
        public IReadOnlyList<WaveClearRewardEntry> WaveClearRewardOverrides => waveClearRewardOverrides;

        private void OnValidate()
        {
            startingCoins = Mathf.Max(0, startingCoins);
            defaultEnemyKillReward = Mathf.Max(0, defaultEnemyKillReward);
            defaultWaveClearReward = Mathf.Max(0, defaultWaveClearReward);

            if (enemyKillRewardOverrides != null)
            {
                for (int i = 0; i < enemyKillRewardOverrides.Count; i++)
                {
                    EnemyKillRewardEntry entry = enemyKillRewardOverrides[i];
                    if (entry.coins < 0)
                    {
                        entry.coins = 0;
                        enemyKillRewardOverrides[i] = entry;
                    }
                }
            }

            if (waveClearRewardOverrides != null)
            {
                for (int i = 0; i < waveClearRewardOverrides.Count; i++)
                {
                    WaveClearRewardEntry entry = waveClearRewardOverrides[i];
                    bool changed = false;
                    if (entry.waveIndex < 0) { entry.waveIndex = 0; changed = true; }
                    if (entry.coins < 0) { entry.coins = 0; changed = true; }
                    if (changed) waveClearRewardOverrides[i] = entry;
                }
            }
        }

        /// <summary>
        /// Returns the configured Coins reward for killing an enemy of the given type.
        /// Falls back to DefaultEnemyKillReward (0 if TBD).
        /// </summary>
        public int GetEnemyKillReward(EnemyTypeId enemyType)
        {
            if (enemyKillRewardOverrides != null)
            {
                for (int i = 0; i < enemyKillRewardOverrides.Count; i++)
                {
                    if (enemyKillRewardOverrides[i].enemyType == enemyType)
                    {
                        return Mathf.Max(0, enemyKillRewardOverrides[i].coins);
                    }
                }
            }

            return Mathf.Max(0, defaultEnemyKillReward);
        }

        /// <summary>
        /// Returns the configured Coins reward for completing the specified zero-based wave index.
        /// Falls back to DefaultWaveClearReward (0 if TBD).
        /// </summary>
        public int GetWaveClearReward(int waveIndex)
        {
            if (waveIndex < 0) return 0;

            if (waveClearRewardOverrides != null)
            {
                for (int i = 0; i < waveClearRewardOverrides.Count; i++)
                {
                    if (waveClearRewardOverrides[i].waveIndex == waveIndex)
                    {
                        return Mathf.Max(0, waveClearRewardOverrides[i].coins);
                    }
                }
            }

            return Mathf.Max(0, defaultWaveClearReward);
        }

        /// <summary>
        /// Configures an in-memory instance for controlled runtime testing without modifying saved assets.
        /// </summary>
        public void ConfigureForRuntimeTest(int startCoins, int killCoins, int waveCoins)
        {
            startingCoins = Mathf.Max(0, startCoins);
            defaultEnemyKillReward = Mathf.Max(0, killCoins);
            defaultWaveClearReward = Mathf.Max(0, waveCoins);
            enemyKillRewardOverrides.Clear();
            waveClearRewardOverrides.Clear();
        }
    }
}
