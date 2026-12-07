using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Waves
{
    /// <summary>
    /// Ordered collection of WaveDefinition assets for a scene or level.
    /// Keeps wave sequences data-driven and easily swappable without modifying WaveManager.
    /// </summary>
    [CreateAssetMenu(fileName = "WaveSequence_New", menuName = "CRYSTALFORGE/Waves/Wave Sequence Definition")]
    public class WaveSequenceDefinition : ScriptableObject
    {
        [Header("Sequence Identity")]
        [SerializeField] private string sequenceId = "proto_forest_waves";
        [SerializeField] private string displayName = "Prototype Forest Waves (TBD)";

        [Header("Prototype / TBD Status")]
        [Tooltip("Marks this wave sequence as temporary prototype test data, not final campaign design.")]
        [SerializeField] private bool isPrototypeTbd = true;

        [TextArea(2, 3)]
        [SerializeField] private string notes = "Temporary prototype wave sequence for CF_Prototype_Forest verification — NOT final campaign progression.";

        [Header("Ordered Waves")]
        [SerializeField] private List<WaveDefinition> waves = new List<WaveDefinition>();

        public string SequenceId => string.IsNullOrEmpty(sequenceId) ? name : sequenceId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? SequenceId : displayName;
        public bool IsPrototypeTbd => isPrototypeTbd;
        public string Notes => notes;
        public IReadOnlyList<WaveDefinition> Waves => waves;
        public int WaveCount => waves != null ? waves.Count : 0;

        public WaveDefinition GetWave(int index)
        {
            if (waves == null || index < 0 || index >= waves.Count) return null;
            return waves[index];
        }

        /// <summary>
        /// Configures ordered WaveDefinitions programmatically (for runtime setup or automated tests).
        /// </summary>
        public void SetWaves(List<WaveDefinition> waveList, string optionalSequenceId = null, string optionalDisplayName = null)
        {
            waves = waveList ?? new List<WaveDefinition>();
            if (optionalSequenceId != null) sequenceId = optionalSequenceId;
            if (optionalDisplayName != null) displayName = optionalDisplayName;
        }
    }
}
