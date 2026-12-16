using UnityEngine;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.Endless
{
    /// <summary>
    /// Diagnostic snapshot of an evaluated Endless wave weight budget.
    /// </summary>
    public readonly struct EndlessWaveBudgetSnapshot
    {
        public int WaveNumber { get; }
        public bool IsReliefWave { get; }
        public int BaseTrendWeight { get; }
        public int AfterReliefWeight { get; }
        public int ActiveBranchCount { get; }
        public float BranchWeightMultiplier { get; }
        public float AppliedDefeatReductionFraction { get; }
        public int EffectiveWeightBudget { get; }

        public EndlessWaveBudgetSnapshot(
            int waveNumber,
            bool isReliefWave,
            int baseTrendWeight,
            int afterReliefWeight,
            int activeBranchCount,
            float branchWeightMultiplier,
            float appliedDefeatReductionFraction,
            int effectiveWeightBudget)
        {
            WaveNumber = waveNumber;
            IsReliefWave = isReliefWave;
            BaseTrendWeight = baseTrendWeight;
            AfterReliefWeight = afterReliefWeight;
            ActiveBranchCount = activeBranchCount;
            BranchWeightMultiplier = branchWeightMultiplier;
            AppliedDefeatReductionFraction = appliedDefeatReductionFraction;
            EffectiveWeightBudget = effectiveWeightBudget;
        }
    }

    /// <summary>
    /// Inspector-editable ScriptableObject configuring the Endless Mode sawtooth wave-weight curve
    /// (rising overall trend with periodic relief/breathing dips), branch-count weight scaling,
    /// and multi-map rotation cadence.
    /// </summary>
    [CreateAssetMenu(fileName = "EndlessModeConfig_Default", menuName = "CRYSTALFORGE/Endless/Endless Mode Config")]
    public class EndlessModeConfig : ScriptableObject
    {
        [Header("Prototype / Balance Status")]
        [SerializeField] private bool isPrototypeTbd = true;

        [Header("Sawtooth Wave-Weight Curve (Rising with Periodic Relief Dips)")]
        [Min(5)] [SerializeField] private int baseWaveWeight = 18;
        [Min(1)] [SerializeField] private int weightIncreasePerWave = 5;
        [Tooltip("Every Nth wave (e.g., 4 -> Wave 4, 8, 12...) applies a temporary relief dip so players get a breathing wave.")]
        [Min(2)] [SerializeField] private int reliefDipEveryNWaves = 4;
        [Tooltip("Multiplier applied on relief waves (e.g., 0.78 = -22% temporary drop relative to the rising trend).")]
        [Range(0.55f, 0.95f)] [SerializeField] private float reliefDipMultiplier = 0.78f;

        [Header("Branch Count Weight Scaling (More Branches = Higher Wave Weight)")]
        [Min(1)] [SerializeField] private int minBranchCount = 1;
        [Range(1, 4)] [SerializeField] private int maxBranchCount = 4;
        [Tooltip("Additional weight multiplier per branch beyond 1 (e.g., 0.25 -> 1 branch=1.00x, 2=1.25x, 3=1.50x, 4=1.75x).")]
        [Range(0.05f, 0.60f)] [SerializeField] private float branchWeightBonusPerExtraBranch = 0.25f;

        [Header("Map Rotation Cadence")]
        [Tooltip("Rotates/regenerates the active map every N waves (e.g., every 3 or 5 waves).")]
        [Min(1)] [SerializeField] private int mapRotationEveryNWaves = 3;

        public bool IsPrototypeTbd => isPrototypeTbd;
        public int BaseWaveWeight => Mathf.Max(5, baseWaveWeight);
        public int WeightIncreasePerWave => Mathf.Max(1, weightIncreasePerWave);
        public int ReliefDipEveryNWaves => Mathf.Max(2, reliefDipEveryNWaves);
        public float ReliefDipMultiplier => Mathf.Clamp(reliefDipMultiplier, 0.55f, 0.95f);
        public int MinBranchCount => Mathf.Clamp(minBranchCount, 1, 4);
        public int MaxBranchCount => Mathf.Clamp(maxBranchCount, MinBranchCount, 4);
        public float BranchWeightBonusPerExtraBranch => Mathf.Clamp(branchWeightBonusPerExtraBranch, 0.05f, 0.60f);
        public int MapRotationEveryNWaves => Mathf.Max(1, mapRotationEveryNWaves);

        public bool IsReliefWave(int waveNumber)
        {
            return waveNumber >= ReliefDipEveryNWaves && (waveNumber % ReliefDipEveryNWaves == 0);
        }

        public bool ShouldRotateMapOnWave(int waveNumber)
        {
            return waveNumber > 1 && ((waveNumber - 1) % MapRotationEveryNWaves == 0);
        }

        public float GetBranchWeightMultiplier(int activeBranchCount)
        {
            int clamped = Mathf.Clamp(activeBranchCount, 1, 4);
            return 1f + (clamped - 1) * BranchWeightBonusPerExtraBranch;
        }

        /// <summary>
        /// Evaluates the wave weight budget for an Endless wave:
        /// 1. Rising linear trend: BaseWaveWeight + (waveNumber - 1) * WeightIncreasePerWave
        /// 2. Periodic relief dip every N waves (temporary breathing wave)
        /// 3. Branch-count scaling (more branches = higher wave weight)
        /// 4. Subtle defeat weight reduction (Task 37), clamped safely so waves stay playable.
        /// </summary>
        public EndlessWaveBudgetSnapshot EvaluateWaveBudget(
            int waveNumber,
            int activeBranchCount,
            float defeatReductionFraction = 0f,
            float minBudgetFloorRatio = 0.70f)
        {
            int safeWave = Mathf.Max(1, waveNumber);
            int safeBranches = Mathf.Clamp(activeBranchCount, 1, 4);

            int baseTrend = BaseWaveWeight + (safeWave - 1) * WeightIncreasePerWave;
            bool isRelief = IsReliefWave(safeWave);
            int afterRelief = isRelief
                ? Mathf.Max(BaseWaveWeight, Mathf.RoundToInt(baseTrend * ReliefDipMultiplier))
                : baseTrend;

            float branchMult = GetBranchWeightMultiplier(safeBranches);
            int afterBranches = Mathf.Max(1, Mathf.RoundToInt(afterRelief * branchMult));

            int effective = WeightedWaveGenerator.ComputeEffectiveBudget(
                afterBranches,
                defeatReductionFraction,
                minAffordableWeight: 1,
                minBudgetFloorRatio: minBudgetFloorRatio);

            return new EndlessWaveBudgetSnapshot(
                safeWave,
                isRelief,
                baseTrend,
                afterRelief,
                safeBranches,
                branchMult,
                Mathf.Clamp(defeatReductionFraction, 0f, 0.35f),
                effective);
        }

        public static EndlessModeConfig CreateRuntimeDefault()
        {
            EndlessModeConfig cfg = CreateInstance<EndlessModeConfig>();
            cfg.name = "EndlessModeConfig_RuntimeDefault";
            return cfg;
        }
    }
}
