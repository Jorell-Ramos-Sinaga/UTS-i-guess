using System.Collections.Generic;
using UnityEngine;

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

        public string WaveId => string.IsNullOrEmpty(waveId) ? name : waveId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? WaveId : displayName;
        public bool IsPrototypeTbd => isPrototypeTbd;
        public string Notes => notes;
        public IReadOnlyList<WaveSpawnGroup> SpawnGroups => spawnGroups;
        public int GroupCount => spawnGroups != null ? spawnGroups.Count : 0;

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
