using UnityEngine;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.Endless
{
    /// <summary>
    /// Snapshot of the 4 combined Endless PCG difficulty dimensions for a given Endless mode & win/shift count:
    /// 1. Pedestals: 12 -> 11 -> 10 -> 9 -> 8 -> 7 -> 6 -> 5 (floor 5, +1 breather on every 4th win/shift)
    /// 2. Lanes/Branches: 1 -> 2 -> 3 -> 4 (max 4, -1 breather on every 4th win/shift)
    /// 3. Wave Weight Base Tier: 40 / 60 / 80 with uncapped upward scaling (slight relief dip on every 4th win/shift)
    /// 4. Minimum Path Length: >= 25 walkable grid tiles from Spawn to Base.
    /// </summary>
    public readonly struct EndlessDifficultyTierSnapshot
    {
        public EndlessModeId Mode { get; }
        public int WinCount { get; }
        public int EscalationStep { get; }
        public bool IsReliefShift { get; }
        public int ShiftsUntilNextRelief { get; }
        public int TargetPedestals { get; }
        public int TargetBranches { get; }
        public int BaseTierWeight { get; }
        public int MinPathLengthTiles { get; }

        public EndlessDifficultyTierSnapshot(
            EndlessModeId mode,
            int winCount,
            int escalationStep,
            bool isReliefShift,
            int shiftsUntilNextRelief,
            int targetPedestals,
            int targetBranches,
            int baseTierWeight,
            int minPathLengthTiles)
        {
            Mode = mode;
            WinCount = winCount;
            EscalationStep = escalationStep;
            IsReliefShift = isReliefShift;
            ShiftsUntilNextRelief = shiftsUntilNextRelief;
            TargetPedestals = targetPedestals;
            TargetBranches = targetBranches;
            BaseTierWeight = baseTierWeight;
            MinPathLengthTiles = minPathLengthTiles;
        }
    }

    /// <summary>
    /// Diagnostic snapshot of an evaluated Endless wave weight budget.
    /// </summary>
    public readonly struct EndlessWaveBudgetSnapshot
    {
        public int WaveNumber { get; }
        public bool IsReliefWave { get; }
        public bool IsReliefShift { get; }
        public int BaseTrendWeight { get; }
        public int ShiftWeightBonus { get; }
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
            int effectiveWeightBudget,
            int shiftWeightBonus = 0,
            bool isReliefShift = false)
        {
            WaveNumber = waveNumber;
            IsReliefWave = isReliefWave;
            IsReliefShift = isReliefShift;
            BaseTrendWeight = baseTrendWeight;
            ShiftWeightBonus = shiftWeightBonus;
            AfterReliefWeight = afterReliefWeight;
            ActiveBranchCount = activeBranchCount;
            BranchWeightMultiplier = branchWeightMultiplier;
            AppliedDefeatReductionFraction = appliedDefeatReductionFraction;
            EffectiveWeightBudget = effectiveWeightBudget;
        }
    }

    /// <summary>
    /// Inspector-editable ScriptableObject configuring the Endless Mode 4-dimension difficulty tiers,
    /// uncapped rising wave-weight curve (40 / 60 / 80 base tiers), periodic relief dips every 4th win/shift,
    /// pedestal count scaling (12..5), branch scaling (1..4), >=25-tile minimum path length, and map-shift cadence.
    /// </summary>
    [CreateAssetMenu(fileName = "EndlessModeConfig_Default", menuName = "CRYSTALFORGE/Endless/Endless Mode Config")]
    public class EndlessModeConfig : ScriptableObject
    {
        [Header("Prototype / Balance Status")]
        [SerializeField] private bool isPrototypeTbd = false;

        [Header("Endless Wave-Weight Tiers (40 / 60 / 80 — Uncapped Upward Scaling)")]
        [Min(10)] [SerializeField] private int baseWaveWeight = 40;
        [Min(10)] [SerializeField] private int endlessTier1BaseWeight = 40;
        [Min(10)] [SerializeField] private int endlessTier2BaseWeight = 60;
        [Min(10)] [SerializeField] private int endlessTier3BaseWeight = 80;
        [Min(1)] [SerializeField] private int weightIncreasePerWave = 6;
        [Tooltip("Every Nth wave applies a gentle temporary breathing dip.")]
        [Min(2)] [SerializeField] private int reliefDipEveryNWaves = 4;
        [Tooltip("Multiplier applied on relief waves (e.g., 0.80 = -20% temporary drop).")]
        [Range(0.55f, 0.95f)] [SerializeField] private float reliefDipMultiplier = 0.80f;

        [Header("4-Dimension Endless Tier Scaling & Every-4th-Win Relief Dip")]
        [Tooltip("Starting stone pedestals on Endless win 0 (steps down 12 -> 11 -> ... -> 5).")]
        [Range(5, 12)] [SerializeField] private int startingPedestalCount = PedestalPlacementUtility.MaxPedestalsEndless;
        [Tooltip("Minimum stone pedestals floor in Endless Mode (5).")]
        [Range(5, 12)] [SerializeField] private int minPedestalCount = PedestalPlacementUtility.MinPedestalsEndless;
        [Tooltip("Every Nth Endless win/shift (default 4) applies a slight breathing dip across pedestals, branches, and weight.")]
        [Min(2)] [SerializeField] private int reliefDipEveryNShifts = 4;
        [Tooltip("Weight multiplier applied during every 4th win/shift relief stage.")]
        [Range(0.65f, 0.95f)] [SerializeField] private float shiftReliefWeightMultiplier = 0.82f;
        [Tooltip("Minimum walkable grid tiles from Spawn to Base in Endless PCG layouts.")]
        [Min(15)] [SerializeField] private int minPathLengthTiles = ProceduralBranchMapGenerator.DefaultMinPathLengthTiles;

        [Header("Branch Count Weight Scaling (1 -> 2 -> 3 -> 4, Max 4)")]
        [Min(1)] [SerializeField] private int minBranchCount = 1;
        [Range(1, 4)] [SerializeField] private int maxBranchCount = 4;
        [Tooltip("Additional weight multiplier per branch beyond 1 (e.g., 0.22 -> 1=1.00x, 2=1.22x, 3=1.44x, 4=1.66x).")]
        [Range(0.05f, 0.60f)] [SerializeField] private float branchWeightBonusPerExtraBranch = 0.22f;

        [Header("Map Shift Cadence (Random 10-20 Waves Per Shift)")]
        [Tooltip("Minimum waves between full PCG/biome map shifts.")]
        [Min(2)] [SerializeField] private int minMapShiftWaves = 10;
        [Tooltip("Maximum waves between full PCG/biome map shifts.")]
        [Min(2)] [SerializeField] private int maxMapShiftWaves = 20;
        [Tooltip("Permanent uncapped base weight bonus added per Endless win/shift.")]
        [Min(0)] [SerializeField] private int shiftWeightBonusPerShift = 15;
        [Tooltip("Legacy fallback rotation interval (superseded by random 10-20 wave shift).")]
        [Min(1)] [SerializeField] private int mapRotationEveryNWaves = 10;

        public bool IsPrototypeTbd => isPrototypeTbd;
        public int BaseWaveWeight => Mathf.Max(10, baseWaveWeight);
        public int EndlessTier1BaseWeight => Mathf.Max(10, endlessTier1BaseWeight);
        public int EndlessTier2BaseWeight => Mathf.Max(10, endlessTier2BaseWeight);
        public int EndlessTier3BaseWeight => Mathf.Max(10, endlessTier3BaseWeight);
        public int WeightIncreasePerWave => Mathf.Max(1, weightIncreasePerWave);
        public int ReliefDipEveryNWaves => Mathf.Max(2, reliefDipEveryNWaves);
        public float ReliefDipMultiplier => Mathf.Clamp(reliefDipMultiplier, 0.55f, 0.95f);
        public int StartingPedestalCount => Mathf.Clamp(startingPedestalCount, PedestalPlacementUtility.MinPedestalsEndless, PedestalPlacementUtility.MaxPedestalsEndless);
        public int MinPedestalCount => Mathf.Clamp(minPedestalCount, PedestalPlacementUtility.MinPedestalsEndless, StartingPedestalCount);
        public int ReliefDipEveryNShifts => Mathf.Max(2, reliefDipEveryNShifts);
        public float ShiftReliefWeightMultiplier => Mathf.Clamp(shiftReliefWeightMultiplier, 0.65f, 0.95f);
        public int MinPathLengthTiles => Mathf.Max(15, minPathLengthTiles);
        public int MinBranchCount => Mathf.Clamp(minBranchCount, 1, 4);
        public int MaxBranchCount => Mathf.Clamp(maxBranchCount, MinBranchCount, 4);
        public float BranchWeightBonusPerExtraBranch => Mathf.Clamp(branchWeightBonusPerExtraBranch, 0.05f, 0.60f);
        public int MinMapShiftWaves => Mathf.Clamp(minMapShiftWaves, 2, 50);
        public int MaxMapShiftWaves => Mathf.Clamp(maxMapShiftWaves, MinMapShiftWaves, 50);
        public int ShiftWeightBonusPerShift => Mathf.Max(0, shiftWeightBonusPerShift);
        public int MapRotationEveryNWaves => Mathf.Max(1, mapRotationEveryNWaves);

        /// <summary>
        /// Campaign Act wave weight formula:
        /// - Act I (Forest): 30 + 5 * (w - 1)
        /// - Act II (Desert): 40 + 6 * (w - 1)
        /// - Act III (Ice): 50 + 7 * (w - 1)
        /// </summary>
        public static int EvaluateActWaveBudget(EnemyAct act, int waveNumber)
        {
            int w = Mathf.Max(1, waveNumber);
            return act switch
            {
                EnemyAct.ActI_Verdant => 30 + 5 * (w - 1),
                EnemyAct.ActII_Sunken => 40 + 6 * (w - 1),
                EnemyAct.ActIII_Shattered => 50 + 7 * (w - 1),
                _ => 30 + 5 * (w - 1)
            };
        }

        /// <summary>
        /// Maps each Endless Mode to its base starting wave weight tier: 40 (Endless 1), 60 (Endless 2), 80 (Endless 3 & 4).
        /// </summary>
        public int GetBaseTierWeightForMode(EndlessModeId mode)
        {
            return mode switch
            {
                EndlessModeId.Endless1_Forest => EndlessTier1BaseWeight,
                EndlessModeId.Endless2_Desert => EndlessTier2BaseWeight,
                EndlessModeId.Endless3_Ice => EndlessTier3BaseWeight,
                EndlessModeId.Endless4_Combined => EndlessTier3BaseWeight,
                _ => EndlessTier1BaseWeight
            };
        }

        /// <summary>
        /// Evaluates all 4 combined Endless difficulty dimensions for the given Endless mode and win/shift count,
        /// applying a gentle breathing dip on every 4th win/shift (winCount = 4, 8, 12, ...).
        /// </summary>
        public EndlessDifficultyTierSnapshot EvaluateDifficultyTier(EndlessModeId mode, int winCount)
        {
            int safeWins = Mathf.Max(0, winCount);
            int reliefCadence = ReliefDipEveryNShifts;
            bool isReliefShift = safeWins > 0 && (safeWins % reliefCadence == 0);
            int escalationStep = safeWins - (safeWins / reliefCadence);
            int rem = safeWins % reliefCadence;
            int shiftsUntilNextRelief = rem == 0 ? reliefCadence : (reliefCadence - rem);

            // Dimension 1: Pedestals step 12 -> 11 -> 10 -> 9 -> (10 relief) -> 8 -> 7 -> 6 -> (7 relief) -> 5 (floor 5; +1 breather on every 4th win)
            int basePedestals = Mathf.Clamp(StartingPedestalCount - escalationStep, MinPedestalCount, StartingPedestalCount);
            int targetPedestals = isReliefShift
                ? Mathf.Clamp(basePedestals + 1, MinPedestalCount, StartingPedestalCount)
                : basePedestals;

            // Dimension 2: Lanes/Branches scale 1 -> 2 -> 3 -> 4 (max 4; -1 breather on every 4th win: 4 -> 3)
            int baseBranches = Mathf.Clamp(MinBranchCount + escalationStep, MinBranchCount, MaxBranchCount);
            int targetBranches = isReliefShift
                ? Mathf.Clamp(baseBranches - 1, MinBranchCount, MaxBranchCount)
                : baseBranches;

            // Dimension 3: Base wave weight tier (40 / 60 / 80) — uncapped upward scaling
            int baseTierWeight = GetBaseTierWeightForMode(mode);

            // Dimension 4: Minimum path length >= 25 walkable grid tiles from Spawn to Base
            int minPathTiles = MinPathLengthTiles;

            return new EndlessDifficultyTierSnapshot(
                mode,
                safeWins,
                escalationStep,
                isReliefShift,
                shiftsUntilNextRelief,
                targetPedestals,
                targetBranches,
                baseTierWeight,
                minPathTiles);
        }

        public int RollNextMapShiftInterval(System.Random rng)
        {
            int minW = MinMapShiftWaves;
            int maxW = MaxMapShiftWaves;
            if (rng == null) return UnityEngine.Random.Range(minW, maxW + 1);
            return rng.Next(minW, maxW + 1);
        }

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
        /// Evaluates the uncapped Endless wave weight budget:
        /// 1. Base tier weight (40 / 60 / 80) + linear wave climb + permanent shift bonus (NO upper cap!)
        /// 2. Relief dip on every 4th win/shift (or periodic relief wave), keeping a safe playable floor
        /// 3. Branch-count multiplier (1..4 lanes)
        /// 4. Loss-streak DDA weight reduction, clamped safely so waves stay playable.
        /// </summary>
        public EndlessWaveBudgetSnapshot EvaluateWaveBudget(
            int waveNumber,
            int activeBranchCount,
            float defeatReductionFraction = 0f,
            float minBudgetFloorRatio = 0.70f,
            int mapShiftCount = 0,
            int baseWeightOverride = 0,
            bool isReliefShift = false)
        {
            int safeWave = Mathf.Max(1, waveNumber);
            int safeBranches = Mathf.Clamp(activeBranchCount, 1, 4);
            int effectiveBase = baseWeightOverride > 0 ? baseWeightOverride : BaseWaveWeight;
            int safeShifts = Mathf.Max(0, mapShiftCount);
            int escalationStep = safeShifts - (safeShifts / ReliefDipEveryNShifts);
            int shiftBonus = escalationStep * ShiftWeightBonusPerShift;

            // Uncapped upward trend (no max ceiling!)
            int baseTrend = effectiveBase + (safeWave - 1) * WeightIncreasePerWave + shiftBonus;
            bool isReliefWave = IsReliefWave(safeWave);

            // Apply at most one relief multiplier (every-4th-shift relief OR periodic relief wave) so dips stay crisp & playable
            float reliefMult = 1f;
            if (isReliefShift) reliefMult = ShiftReliefWeightMultiplier;
            else if (isReliefWave) reliefMult = ReliefDipMultiplier;

            int safeReliefFloor = Mathf.Max(20, Mathf.RoundToInt(effectiveBase * 0.75f));
            int afterRelief = reliefMult < 0.999f
                ? Mathf.Max(safeReliefFloor, Mathf.RoundToInt(baseTrend * reliefMult))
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
                isReliefWave,
                baseTrend,
                afterRelief,
                safeBranches,
                branchMult,
                Mathf.Clamp(defeatReductionFraction, 0f, 0.35f),
                effective,
                shiftBonus,
                isReliefShift);
        }

        public static EndlessModeConfig CreateRuntimeDefault()
        {
            EndlessModeConfig cfg = CreateInstance<EndlessModeConfig>();
            cfg.name = "EndlessModeConfig_RuntimeDefault";
            return cfg;
        }
    }
}
