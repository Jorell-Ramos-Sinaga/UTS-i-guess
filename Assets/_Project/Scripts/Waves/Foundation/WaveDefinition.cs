using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Waves
{
    /// <summary>
    /// Configurable ScriptableObject defining a single wave as an ordered list of WaveSpawnGroups.
    /// </summary>
    [CreateAssetMenu(fileName = "WaveDef_New", menuName = "CRYSTALFORGE/Waves/Wave Definition")]
    public class WaveDefinition : ScriptableObject
    {
        [Header("Wave Identity")]
        [SerializeField] private string waveId = "proto_wave";
        [SerializeField] private string displayName = "Prototype Wave (TBD)";

        [Header("Prototype / TBD Status")]
        [Tooltip("Marks this wave composition as temporary prototype test data, not final campaign design.")]
        [SerializeField] private bool isPrototypeTbd = true;

        [TextArea(2, 3)]
        [SerializeField] private string notes = "Temporary prototype wave for testing — NOT final campaign composition.";

        [Header("Ordered Spawn Groups")]
        [SerializeField] private List<WaveSpawnGroup> spawnGroups = new List<WaveSpawnGroup>();

        [Header("Weighted Wave PCG (Optional — Inspector-Editable)")]
        [Tooltip("When true, WaveManager generates this wave's enemy composition procedurally from WaveWeightBudget and AllowedEnemyTypes.")]
        [SerializeField] private bool useWeightedPcg = false;
        [Min(1)] [SerializeField] private int waveWeightBudget = 20;
        [SerializeField] private List<EnemyTypeId> allowedEnemyTypes = new List<EnemyTypeId>();
        [SerializeField] private List<SpawnId> allowedSpawnIds = new List<SpawnId>();
        [Min(0.05f)] [SerializeField] private float pcgSpawnInterval = 0.65f;

        public string WaveId => string.IsNullOrEmpty(waveId) ? name : waveId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? WaveId : displayName;
        public bool IsPrototypeTbd => isPrototypeTbd;
        public string Notes => notes;
        public IReadOnlyList<WaveSpawnGroup> SpawnGroups => spawnGroups;
        public int GroupCount => spawnGroups != null ? spawnGroups.Count : 0;
        public bool UseWeightedPcg => useWeightedPcg;
        public int WaveWeightBudget => Mathf.Max(1, waveWeightBudget);
        public IReadOnlyList<EnemyTypeId> AllowedEnemyTypes => allowedEnemyTypes;
        public IReadOnlyList<SpawnId> AllowedSpawnIds => allowedSpawnIds;
        public float PcgSpawnInterval => Mathf.Max(0.05f, pcgSpawnInterval);

        /// <summary>
        /// Configures this wave to use weight-budget procedural wave composition.
        /// </summary>
        public void ConfigureWeightedPcg(
            int weightBudget,
            List<EnemyTypeId> allowedTypes,
            List<SpawnId> spawns = null,
            float spawnInterval = 0.65f,
            string optionalWaveId = null,
            string optionalDisplayName = null)
        {
            useWeightedPcg = true;
            waveWeightBudget = Mathf.Max(1, weightBudget);
            allowedEnemyTypes = allowedTypes ?? new List<EnemyTypeId>();
            allowedSpawnIds = spawns ?? new List<SpawnId> { SpawnId.SpawnA };
            pcgSpawnInterval = Mathf.Max(0.05f, spawnInterval);
            if (optionalWaveId != null) waveId = optionalWaveId;
            if (optionalDisplayName != null) displayName = optionalDisplayName;
        }

        /// <summary>
        /// Configures ordered spawn groups programmatically (for runtime wave construction or automated tests).
        /// </summary>
        public void SetSpawnGroups(List<WaveSpawnGroup> groups, string optionalWaveId = null, string optionalDisplayName = null)
        {
            spawnGroups = groups ?? new List<WaveSpawnGroup>();
            if (optionalWaveId != null) waveId = optionalWaveId;
            if (optionalDisplayName != null) displayName = optionalDisplayName;
        }

        public int TotalEnemyCount
        {
            get
            {
                if (spawnGroups == null) return 0;
                int total = 0;
                for (int i = 0; i < spawnGroups.Count; i++)
                {
                    if (spawnGroups[i] != null)
                    {
                        total += spawnGroups[i].Count;
                    }
                }
                return total;
            }
        }
    }
}
