using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Progression
{
    public enum EndlessModeId
    {
        Endless1_Forest = 1,
        Endless2_Desert = 2,
        Endless3_Ice = 3,
        Endless4_Combined = 4
    }

    public enum GearPurchaseCategory
    {
        TowerUnlock = 0,
        TowerMastery = 1,
        MaxHpBase = 2,
        StartingCoins = 3,
        GlobalStartingRange = 4
    }

    public enum GearPurchaseFailureReason
    {
        None = 0,
        NoActiveSlot = 1,
        InvalidConfig = 2,
        InsufficientGear = 3,
        AlreadyMaxedOrUnlocked = 4,
        ActPrerequisiteNotMet = 5,
        TowerNotRegistered = 6,
        TowerLocked = 7
    }

    public readonly struct GearPurchaseResult
    {
        public bool Success { get; }
        public GearPurchaseFailureReason Reason { get; }
        public GearPurchaseCategory Category { get; }
        public int GearSpent { get; }
        public int AvailableGearAfter { get; }
        public int NewTierOrState { get; }

        public GearPurchaseResult(
            bool success,
            GearPurchaseFailureReason reason,
            GearPurchaseCategory category,
            int gearSpent,
            int availableGearAfter,
            int newTierOrState)
        {
            Success = success;
            Reason = reason;
            Category = category;
            GearSpent = gearSpent;
            AvailableGearAfter = availableGearAfter;
            NewTierOrState = newTierOrState;
        }
    }

    public readonly struct LevelVictoryRewardResult
    {
        public string LevelId { get; }
        public int FinalBaseHp { get; }
        public int EarnedStars { get; }
        public int PreviousBestStars { get; }
        public int NewBestStars { get; }
        public int NewlyClaimedGear { get; }
        public int NewlyClaimedStarMask { get; }
        public int ClaimedStarMaskAfter { get; }
        public int TotalLevelGearClaimed { get; }
        public int AvailableGearAfter { get; }
        public int TotalGearEarnedAfter { get; }

        public LevelVictoryRewardResult(
            string levelId,
            int finalBaseHp,
            int earnedStars,
            int previousBestStars,
            int newBestStars,
            int newlyClaimedGear,
            int newlyClaimedStarMask,
            int claimedStarMaskAfter,
            int totalLevelGearClaimed,
            int availableGearAfter,
            int totalGearEarnedAfter)
        {
            LevelId = levelId;
            FinalBaseHp = finalBaseHp;
            EarnedStars = earnedStars;
            PreviousBestStars = previousBestStars;
            NewBestStars = newBestStars;
            NewlyClaimedGear = newlyClaimedGear;
            NewlyClaimedStarMask = newlyClaimedStarMask;
            ClaimedStarMaskAfter = claimedStarMaskAfter;
            TotalLevelGearClaimed = totalLevelGearClaimed;
            AvailableGearAfter = availableGearAfter;
            TotalGearEarnedAfter = totalGearEarnedAfter;
        }
    }

    public readonly struct LevelDefeatReductionResult
    {
        public string LevelId { get; }
        public int DefeatCountAfter { get; }
        public int AppliedReductionTier { get; }
        public float AppliedReductionFraction { get; }

        public LevelDefeatReductionResult(
            string levelId,
            int defeatCountAfter,
            int appliedReductionTier,
            float appliedReductionFraction)
        {
            LevelId = levelId;
            DefeatCountAfter = defeatCountAfter;
            AppliedReductionTier = appliedReductionTier;
            AppliedReductionFraction = appliedReductionFraction;
        }
    }

    [Serializable]
    public class LevelProgressRecord
    {
        public const int Star1Bit = 1 << 0;
        public const int Star2Bit = 1 << 1;
        public const int Star3Bit = 1 << 2;

        public string levelId;
        public bool isCompleted;
        public int bestStars;
        public int bestRemainingHp;
        public int claimedStarMask;
        public int totalGearClaimed;
        public int defeatCount;
        public int lossStreak;
        public int winCount;
        public int winWeightBonus;
        public int appliedDefeatReductionTier;
        public float appliedDefeatReductionFraction;

        public bool IsStarTierClaimed(int starTier)
        {
            switch (starTier)
            {
                case 1: return (claimedStarMask & Star1Bit) != 0;
                case 2: return (claimedStarMask & Star2Bit) != 0;
                case 3: return (claimedStarMask & Star3Bit) != 0;
                default: return false;
            }
        }
    }

    [Serializable]
    public class TowerMasteryRecord
    {
        public string towerId;
        public int masteryTier;
    }

    [Serializable]
    public class EndlessModeProgressRecord
    {
        public int endlessModeId;
        public int bestWaveReached;
        public int runsPlayed;
        public int defeatCount;
        public int lossStreak;
        public int winCount;
        public int winWeightBonus;
        public int appliedDefeatReductionTier;
        public float appliedDefeatReductionFraction;
    }

    /// <summary>
    /// Serializable save-slot payload for the GDD v4.0 3-slot save model.
    /// Stores per-level best stars & non-repeating claimed star-reward bitmasks,
    /// available/spent Gear, and all 5 permanent Gear progression categories.
    /// </summary>
    [Serializable]
    public class SaveSlotData
    {
        public int schemaVersion = 1;
        public int slotIndex;
        public bool hasData;
        public string slotName = "Slot 1";
        public string lastSavedUtc = "";

        public int totalGearEarned;
        public int totalGearSpent;

        public List<LevelProgressRecord> levels = new List<LevelProgressRecord>();
        public List<string> unlockedTowerIds = new List<string>();
        public List<TowerMasteryRecord> towerMasteries = new List<TowerMasteryRecord>();
        public List<EndlessModeProgressRecord> endlessModes = new List<EndlessModeProgressRecord>();

        public int maxHpBaseTier;
        public int startingCoinsTier;
        public int globalRangeTier;

        public int AvailableGear => Mathf.Max(0, totalGearEarned - totalGearSpent);

        public static SaveSlotData CreateEmpty(int slotIndex)
        {
            int clamped = Mathf.Clamp(slotIndex, 0, ProgressionSaveStorage.SlotCount - 1);
            return new SaveSlotData
            {
                schemaVersion = 1,
                slotIndex = clamped,
                hasData = false,
                slotName = $"Slot {clamped + 1}",
                lastSavedUtc = string.Empty,
                totalGearEarned = 0,
                totalGearSpent = 0,
                levels = new List<LevelProgressRecord>(),
                unlockedTowerIds = new List<string>(),
                towerMasteries = new List<TowerMasteryRecord>(),
                endlessModes = new List<EndlessModeProgressRecord>(),
                maxHpBaseTier = 0,
                startingCoinsTier = 0,
                globalRangeTier = 0
            };
        }

        public LevelProgressRecord GetOrCreateLevelRecord(string levelId)
        {
            if (levels == null) levels = new List<LevelProgressRecord>();
            for (int i = 0; i < levels.Count; i++)
            {
                if (string.Equals(levels[i].levelId, levelId, StringComparison.OrdinalIgnoreCase))
                {
                    return levels[i];
                }
            }

            LevelProgressRecord created = new LevelProgressRecord
            {
                levelId = levelId,
                isCompleted = false,
                bestStars = 0,
                bestRemainingHp = 0,
                claimedStarMask = 0,
                totalGearClaimed = 0
            };
            levels.Add(created);
            return created;
        }

        public LevelProgressRecord FindLevelRecord(string levelId)
        {
            if (levels == null || string.IsNullOrEmpty(levelId)) return null;
            for (int i = 0; i < levels.Count; i++)
            {
                if (string.Equals(levels[i].levelId, levelId, StringComparison.OrdinalIgnoreCase))
                {
                    return levels[i];
                }
            }
            return null;
        }

        public bool HasPurchasedTowerUnlock(string towerId)
        {
            if (unlockedTowerIds == null || string.IsNullOrEmpty(towerId)) return false;
            for (int i = 0; i < unlockedTowerIds.Count; i++)
            {
                if (string.Equals(unlockedTowerIds[i], towerId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public int GetTowerMasteryTier(string towerId)
        {
            if (towerMasteries == null || string.IsNullOrEmpty(towerId)) return 0;
            for (int i = 0; i < towerMasteries.Count; i++)
            {
                if (string.Equals(towerMasteries[i].towerId, towerId, StringComparison.OrdinalIgnoreCase))
                {
                    return Mathf.Max(0, towerMasteries[i].masteryTier);
                }
            }
            return 0;
        }

        public void SetTowerMasteryTier(string towerId, int tier)
        {
            if (string.IsNullOrEmpty(towerId)) return;
            if (towerMasteries == null) towerMasteries = new List<TowerMasteryRecord>();
            int clamped = Mathf.Max(0, tier);
            for (int i = 0; i < towerMasteries.Count; i++)
            {
                if (string.Equals(towerMasteries[i].towerId, towerId, StringComparison.OrdinalIgnoreCase))
                {
                    towerMasteries[i].masteryTier = clamped;
                    return;
                }
            }
            towerMasteries.Add(new TowerMasteryRecord { towerId = towerId, masteryTier = clamped });
        }

        public int GetTotalStarsEarned()
        {
            if (levels == null) return 0;
            int total = 0;
            for (int i = 0; i < levels.Count; i++)
            {
                total += Mathf.Clamp(levels[i].bestStars, 0, 3);
            }
            return total;
        }

        public EndlessModeProgressRecord GetOrCreateEndlessRecord(EndlessModeId modeId)
        {
            if (endlessModes == null) endlessModes = new List<EndlessModeProgressRecord>();
            int id = (int)modeId;
            for (int i = 0; i < endlessModes.Count; i++)
            {
                if (endlessModes[i].endlessModeId == id) return endlessModes[i];
            }

            var created = new EndlessModeProgressRecord
            {
                endlessModeId = id,
                bestWaveReached = 0,
                runsPlayed = 0,
                defeatCount = 0,
                appliedDefeatReductionTier = 0,
                appliedDefeatReductionFraction = 0f
            };
            endlessModes.Add(created);
            return created;
        }

        public EndlessModeProgressRecord FindEndlessRecord(EndlessModeId modeId)
        {
            if (endlessModes == null) return null;
            int id = (int)modeId;
            for (int i = 0; i < endlessModes.Count; i++)
            {
                if (endlessModes[i].endlessModeId == id) return endlessModes[i];
            }
            return null;
        }
    }
}
