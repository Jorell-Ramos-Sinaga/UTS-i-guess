using System;
using UnityEngine;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Waves
{
    /// <summary>
    /// Configurable spawn group inside a WaveDefinition.
    /// Spawns Count enemies of EnemyType at SpawnId separated by SpawnInterval.
    /// Supports both sequential waiting (default) and concurrent execution alongside subsequent groups.
    /// </summary>
    [Serializable]
    public class WaveSpawnGroup
    {
        [Tooltip("Optional label describing this spawn group (for Inspector clarity).")]
        [SerializeField] private string groupLabel;

        [Tooltip("Enemy archetype registered in EnemyDatabase.")]
        [SerializeField] private EnemyTypeId enemyType = EnemyTypeId.Slime;

        [Tooltip("Spawn entry point used by this group (SpawnA, SpawnB, or SpawnC). Defaults to SpawnA for single-path compatibility.")]
        [SerializeField] private SpawnId spawnId = SpawnId.SpawnA;

        [Tooltip("Number of enemies to spawn in this group.")]
        [Min(1)]
        [SerializeField] private int count = 1;

        [Tooltip("Delay in seconds between consecutive enemy spawns within this group.")]
        [Min(0f)]
        [SerializeField] private float spawnInterval = 0.6f;

        [Tooltip("When false (default), WaveManager waits for this group to finish all spawns, then waits delayBeforeNextGroup. When true, WaveManager launches this group concurrently and starts the next group after delayBeforeNextGroup.")]
        [SerializeField] private bool spawnConcurrentlyWithNextGroup = false;

        [Tooltip("Delay in seconds before the next group begins (measured after this group finishes when sequential, or from this group's start when concurrent).")]
        [Min(0f)]
        [SerializeField] private float delayBeforeNextGroup = 1.5f;

        public string GroupLabel => string.IsNullOrEmpty(groupLabel) ? $"{spawnId}: {enemyType} x{count}" : groupLabel;
        public EnemyTypeId EnemyType => enemyType;
        public SpawnId SpawnId => spawnId;
        public int Count => Mathf.Max(0, count);
        public float SpawnInterval => Mathf.Max(0f, spawnInterval);
        public bool SpawnConcurrentlyWithNextGroup => spawnConcurrentlyWithNextGroup;
        public float DelayBeforeNextGroup => Mathf.Max(0f, delayBeforeNextGroup);

        /// <summary>
        /// Configures this spawn group programmatically (for runtime wave builders or automated verification).
        /// </summary>
        public void Configure(
            EnemyTypeId type,
            int enemyCount,
            float intervalSeconds,
            SpawnId targetSpawnId = SpawnId.SpawnA,
            bool concurrentWithNext = false,
            float nextGroupDelay = 0f,
            string optionalLabel = null)
        {
            enemyType = type;
            count = enemyCount;
            spawnInterval = Mathf.Max(0f, intervalSeconds);
            spawnId = targetSpawnId;
            spawnConcurrentlyWithNextGroup = concurrentWithNext;
            delayBeforeNextGroup = Mathf.Max(0f, nextGroupDelay);
            if (optionalLabel != null)
            {
                groupLabel = optionalLabel;
            }
        }
    }
}
