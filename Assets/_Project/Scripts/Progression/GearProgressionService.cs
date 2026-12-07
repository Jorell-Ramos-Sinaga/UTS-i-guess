using System;
using UnityEngine;

namespace Crystalforge.Gameplay.Progression
{
    /// <summary>
    /// Central runtime coordinator for the GDD v4.0 Gear permanent progression system,
    /// non-repeating star-tier Gear rewards, and 3-slot persistent save integration.
    /// Designed so existing scenes and regression tests remain unaffected when no save slot is active,
    /// while cleanly applying saved Gear bonuses whenever a save slot is active.
    /// </summary>
    public static class GearProgressionService
    {
        private static GearProgressionConfig activeConfig;
        private static SaveSlotData activeSlot;
        private static int activeSlotIndex = -1;

        /// <summary>
        /// When true, TowerPlacementValidator / TowerPlacementController enforce Act II / Act III
        /// Gear Tower Unlock requirements. Defaults to false to preserve existing sandbox/prototype tests.
        /// </summary>
        public static bool EnforceTowerUnlockInPlacement { get; set; } = false;

        /// <summary>
        /// When true, TowerBase skill upgrades require the corresponding Gear Tower Mastery tier.
        /// Defaults to false to preserve existing sandbox/prototype skill tests.
        /// </summary>
        public static bool EnforceMasteryForTowerSkills { get; set; } = false;

        /// <summary>
        /// When true and StartingCoinsTier == 0, CoinWallet uses the Gear Tier 0 base starting coins (150)
        /// instead of a scene's legacy LevelEconomyConfig.StartingCoins.
        /// When StartingCoinsTier > 0, the upgraded Gear tier (200..400) is always applied.
        /// </summary>
        public static bool UseGearBaseStartingCoinsAtTierZero { get; set; } = false;

        /// <summary>
        /// Optional runtime testing override to bypass Act I / Act II completion checks for Tower Unlock purchases.
        /// </summary>
        public static bool BypassActPrerequisitesForTesting { get; set; } = false;

        public static GearProgressionConfig Config
        {
            get
            {
                if (activeConfig == null)
                {
                    activeConfig = Resources.Load<GearProgressionConfig>("GearProgressionConfig_Default");
                    if (activeConfig == null)
                    {
                        activeConfig = GearProgressionConfig.CreateRuntimeDefault();
                    }
                }
                return activeConfig;
            }
        }

        public static bool HasActiveSlot => activeSlot != null && activeSlotIndex >= 0;
        public static int ActiveSlotIndex => activeSlotIndex;
        public static SaveSlotData ActiveSlot => activeSlot;

        public static int AvailableGear => HasActiveSlot ? activeSlot.AvailableGear : 0;
        public static int TotalGearEarned => HasActiveSlot ? activeSlot.totalGearEarned : 0;
        public static int TotalGearSpent => HasActiveSlot ? activeSlot.totalGearSpent : 0;
        public static int MaxHpBaseTier => HasActiveSlot ? Mathf.Clamp(activeSlot.maxHpBaseTier, 0, Config.MaxHpBaseMaxTier) : 0;
        public static int StartingCoinsTier => HasActiveSlot ? Mathf.Clamp(activeSlot.startingCoinsTier, 0, Config.StartingCoinsMaxTier) : 0;
        public static int GlobalRangeTier => HasActiveSlot ? Mathf.Clamp(activeSlot.globalRangeTier, 0, Config.GlobalRangeMaxTier) : 0;

        public static event Action<SaveSlotData> OnActiveSlotChanged;
        public static event Action<LevelVictoryRewardResult> OnLevelVictoryRecorded;
        public static event Action<GearPurchaseResult> OnGearUpgradePurchased;

        public static void SetConfig(GearProgressionConfig config)
        {
            activeConfig = config != null ? config : GearProgressionConfig.CreateRuntimeDefault();
        }

        public static SaveSlotData SelectSlot(int slotIndex, bool createIfMissing = true)
        {
            if (!ProgressionSaveStorage.IsValidSlotIndex(slotIndex))
            {
                Debug.LogWarning($"[GearProgressionService] Invalid slot index {slotIndex}.");
                return null;
            }

            activeSlotIndex = slotIndex;
            activeSlot = ProgressionSaveStorage.LoadSlot(slotIndex);
            if (createIfMissing && !activeSlot.hasData)
            {
                activeSlot.slotName = $"Slot {slotIndex + 1}";
            }

            OnActiveSlotChanged?.Invoke(activeSlot);
            return activeSlot;
        }

        public static void ClearActiveSlot()
        {
            activeSlotIndex = -1;
            activeSlot = null;
            OnActiveSlotChanged?.Invoke(null);
        }

        public static bool SaveActiveSlot()
        {
            if (!HasActiveSlot) return false;
            return ProgressionSaveStorage.SaveSlot(activeSlot);
        }

        public static SaveSlotData ReloadActiveSlot()
        {
            if (activeSlotIndex < 0) return null;
            activeSlot = ProgressionSaveStorage.LoadSlot(activeSlotIndex);
            OnActiveSlotChanged?.Invoke(activeSlot);
            return activeSlot;
        }

        public static bool ResetSlot(int slotIndex)
        {
            if (!ProgressionSaveStorage.IsValidSlotIndex(slotIndex)) return false;
            ProgressionSaveStorage.DeleteSlot(slotIndex);
            if (activeSlotIndex == slotIndex)
            {
                activeSlot = SaveSlotData.CreateEmpty(slotIndex);
                OnActiveSlotChanged?.Invoke(activeSlot);
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Star Tier & Non-Repeating Gear Rewards
        // ------------------------------------------------------------------

        public static int EvaluateStarTier(int finalBaseHp)
        {
            return Config.EvaluateStarTier(finalBaseHp);
        }

        /// <summary>
        /// Records a level victory for the active save slot, computes star tier (1..3),
        /// awards ONLY previously unclaimed star-tier Gear (+1 / +1 / +2, max 4 per level),
        /// and persists the updated slot immediately.
        /// </summary>
        public static LevelVictoryRewardResult RecordLevelVictory(string levelIdOrSceneName, int finalBaseHp, bool persistImmediately = true)
        {
            GearProgressionConfig cfg = Config;
            string resolvedId = levelIdOrSceneName;
            if (cfg.TryResolveCampaignLevel(levelIdOrSceneName, out CampaignLevelProgressionEntry levelEntry))
            {
                resolvedId = levelEntry.levelId;
            }

            int earnedStars = cfg.EvaluateStarTier(finalBaseHp);

            if (!HasActiveSlot || string.IsNullOrEmpty(resolvedId) || earnedStars <= 0)
            {
                return new LevelVictoryRewardResult(
                    resolvedId ?? string.Empty,
                    finalBaseHp,
                    earnedStars,
                    0,
                    0,
                    0,
                    0,
                    0,
                    0,
                    AvailableGear,
                    TotalGearEarned);
            }

            LevelProgressRecord record = activeSlot.GetOrCreateLevelRecord(resolvedId);
            int previousBestStars = record.bestStars;
            record.isCompleted = true;
            if (earnedStars > record.bestStars)
            {
                record.bestStars = earnedStars;
            }
            if (finalBaseHp > record.bestRemainingHp)
            {
                record.bestRemainingHp = finalBaseHp;
            }

            int newlyClaimedGear = 0;
            int newlyClaimedMask = 0;

            if (earnedStars >= 1 && (record.claimedStarMask & LevelProgressRecord.Star1Bit) == 0)
            {
                record.claimedStarMask |= LevelProgressRecord.Star1Bit;
                newlyClaimedMask |= LevelProgressRecord.Star1Bit;
                newlyClaimedGear += cfg.Star1GearReward;
            }

            if (earnedStars >= 2 && (record.claimedStarMask & LevelProgressRecord.Star2Bit) == 0)
            {
                record.claimedStarMask |= LevelProgressRecord.Star2Bit;
                newlyClaimedMask |= LevelProgressRecord.Star2Bit;
                newlyClaimedGear += cfg.Star2GearReward;
            }

            if (earnedStars >= 3 && (record.claimedStarMask & LevelProgressRecord.Star3Bit) == 0)
            {
                record.claimedStarMask |= LevelProgressRecord.Star3Bit;
                newlyClaimedMask |= LevelProgressRecord.Star3Bit;
                newlyClaimedGear += cfg.Star3GearReward;
            }

            if (newlyClaimedGear > 0)
            {
                record.totalGearClaimed += newlyClaimedGear;
                activeSlot.totalGearEarned += newlyClaimedGear;
            }

            if (persistImmediately)
            {
                SaveActiveSlot();
            }

            LevelVictoryRewardResult result = new LevelVictoryRewardResult(
                resolvedId,
                finalBaseHp,
                earnedStars,
                previousBestStars,
                record.bestStars,
                newlyClaimedGear,
                newlyClaimedMask,
                record.claimedStarMask,
                record.totalGearClaimed,
                activeSlot.AvailableGear,
                activeSlot.totalGearEarned);

            Debug.Log(
                $"[GearProgressionService] Victory recorded for '{resolvedId}': HP={finalBaseHp}, Stars={earnedStars} (Best={record.bestStars}), " +
                $"NewGear=+{newlyClaimedGear} (LevelTotal={record.totalGearClaimed}/{cfg.MaxGearPerLevel}, AvailableGear={activeSlot.AvailableGear}).");

            OnLevelVictoryRecorded?.Invoke(result);
            return result;
        }

        // ------------------------------------------------------------------
        // Act Completion & Tower Unlock / Mastery Queries
        // ------------------------------------------------------------------

        public static bool IsLevelCompleted(string levelIdOrSceneName)
        {
            if (!HasActiveSlot || string.IsNullOrEmpty(levelIdOrSceneName)) return false;

            string resolvedId = levelIdOrSceneName;
            if (Config.TryResolveCampaignLevel(levelIdOrSceneName, out CampaignLevelProgressionEntry entry))
            {
                resolvedId = entry.levelId;
            }

            LevelProgressRecord rec = activeSlot.FindLevelRecord(resolvedId);
            return rec != null && rec.isCompleted;
        }

        public static bool IsActCompleted(int actIndex)
        {
            if (actIndex <= 0) return true;
            if (!HasActiveSlot) return false;

            GearProgressionConfig cfg = Config;
            var levels = cfg.CampaignLevels;
            if (levels == null || levels.Count == 0) return false;

            bool foundAny = false;
            int highestLevelIndex = 0;
            string highestLevelId = null;

            for (int i = 0; i < levels.Count; i++)
            {
                if (levels[i].actIndex != actIndex) continue;
                foundAny = true;

                if (cfg.RequireAllLevelsForActCompletion)
                {
                    LevelProgressRecord rec = activeSlot.FindLevelRecord(levels[i].levelId);
                    if (rec == null || !rec.isCompleted)
                    {
                        return false;
                    }
                }
                else
                {
                    if (levels[i].levelIndexInAct >= highestLevelIndex)
                    {
                        highestLevelIndex = levels[i].levelIndexInAct;
                        highestLevelId = levels[i].levelId;
                    }
                }
            }

            if (!foundAny) return false;

            if (!cfg.RequireAllLevelsForActCompletion)
            {
                LevelProgressRecord bossRec = activeSlot.FindLevelRecord(highestLevelId);
                return bossRec != null && bossRec.isCompleted;
            }

            return true;
        }

        public static bool IsTowerUnlocked(string towerId)
        {
            if (string.IsNullOrEmpty(towerId)) return false;

            // Prototype placeholder helper tower is always unlocked.
            if (string.Equals(towerId, "placeholder_basic_tower", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!Config.TryGetTowerEntry(towerId, out TowerUnlockProgressionEntry entry))
            {
                return true;
            }

            if (entry.unlockedByDefault) return true;
            if (!HasActiveSlot) return false;

            return activeSlot.HasPurchasedTowerUnlock(entry.towerId);
        }

        public static int GetTowerMasteryTier(string towerId)
        {
            if (!HasActiveSlot || string.IsNullOrEmpty(towerId)) return 0;
            return Mathf.Clamp(activeSlot.GetTowerMasteryTier(towerId), 0, Config.MaxMasteryTierPerTower);
        }

        public static bool IsTowerSkillMasteryUnlocked(string towerId, int requiredSkillTier)
        {
            if (requiredSkillTier <= 0) return true;
            if (!EnforceMasteryForTowerSkills) return true;
            return GetTowerMasteryTier(towerId) >= requiredSkillTier;
        }

        // ------------------------------------------------------------------
        // Gameplay Stat Queries (Max HP Base, Starting Coins, Global Range)
        // ------------------------------------------------------------------

        public static int GetConfiguredMaxHpBase()
        {
            return Config.GetMaxHpBaseForTier(MaxHpBaseTier);
        }

        public static int GetEffectiveMaxBaseHp(int sceneDefaultMaxHp)
        {
            if (!HasActiveSlot || MaxHpBaseTier <= 0)
            {
                return sceneDefaultMaxHp;
            }

            return Config.GetMaxHpBaseForTier(MaxHpBaseTier);
        }

        public static int GetConfiguredStartingCoins()
        {
            return Config.GetStartingCoinsForTier(StartingCoinsTier);
        }

        public static int GetEffectiveStartingCoins(int sceneDefaultStartingCoins)
        {
            if (!HasActiveSlot)
            {
                return sceneDefaultStartingCoins;
            }

            if (StartingCoinsTier > 0 || UseGearBaseStartingCoinsAtTierZero)
            {
                return Config.GetStartingCoinsForTier(StartingCoinsTier);
            }

            return sceneDefaultStartingCoins;
        }

        public static float GetGlobalRangeBonusPercent()
        {
            return HasActiveSlot ? Config.GetGlobalRangeBonusPercentForTier(GlobalRangeTier) : 0f;
        }

        public static float GetGlobalRangeMultiplier()
        {
            return HasActiveSlot ? Config.GetGlobalRangeMultiplierForTier(GlobalRangeTier) : 1f;
        }

        // ------------------------------------------------------------------
        // 5 Gear Permanent Progression Purchases (1 Gear per purchase)
        // ------------------------------------------------------------------

        public static GearPurchaseResult TryPurchaseTowerUnlock(string towerId, bool persistImmediately = true)
        {
            if (!HasActiveSlot)
            {
                return Fail(GearPurchaseFailureReason.NoActiveSlot, GearPurchaseCategory.TowerUnlock);
            }

            GearProgressionConfig cfg = Config;
            if (!cfg.TryGetTowerEntry(towerId, out TowerUnlockProgressionEntry entry))
            {
                return Fail(GearPurchaseFailureReason.TowerNotRegistered, GearPurchaseCategory.TowerUnlock);
            }

            if (entry.unlockedByDefault || activeSlot.HasPurchasedTowerUnlock(entry.towerId))
            {
                return Fail(GearPurchaseFailureReason.AlreadyMaxedOrUnlocked, GearPurchaseCategory.TowerUnlock);
            }

            bool bypassActs = BypassActPrerequisitesForTesting || cfg.BypassActPrerequisitesForTesting;
            if (!bypassActs && entry.requiredCompletedAct > 0 && !IsActCompleted(entry.requiredCompletedAct))
            {
                return Fail(GearPurchaseFailureReason.ActPrerequisiteNotMet, GearPurchaseCategory.TowerUnlock);
            }

            int cost = entry.gearCost > 0 ? entry.gearCost : cfg.DefaultGearCostPerPurchase;
            if (activeSlot.AvailableGear < cost)
            {
                return Fail(GearPurchaseFailureReason.InsufficientGear, GearPurchaseCategory.TowerUnlock);
            }

            activeSlot.totalGearSpent += cost;
            activeSlot.unlockedTowerIds.Add(entry.towerId);
            if (persistImmediately) SaveActiveSlot();

            GearPurchaseResult res = new GearPurchaseResult(
                true, GearPurchaseFailureReason.None, GearPurchaseCategory.TowerUnlock,
                cost, activeSlot.AvailableGear, 1);
            OnGearUpgradePurchased?.Invoke(res);
            return res;
        }

        public static GearPurchaseResult TryPurchaseTowerMastery(string towerId, bool persistImmediately = true)
        {
            if (!HasActiveSlot)
            {
                return Fail(GearPurchaseFailureReason.NoActiveSlot, GearPurchaseCategory.TowerMastery);
            }

            GearProgressionConfig cfg = Config;
            if (!cfg.TryGetTowerEntry(towerId, out TowerUnlockProgressionEntry entry))
            {
                return Fail(GearPurchaseFailureReason.TowerNotRegistered, GearPurchaseCategory.TowerMastery);
            }

            bool bypassActs = BypassActPrerequisitesForTesting || cfg.BypassActPrerequisitesForTesting;
            if (!bypassActs && !IsTowerUnlocked(entry.towerId))
            {
                return Fail(GearPurchaseFailureReason.TowerLocked, GearPurchaseCategory.TowerMastery);
            }

            int currentTier = activeSlot.GetTowerMasteryTier(entry.towerId);
            if (currentTier >= cfg.MaxMasteryTierPerTower)
            {
                return Fail(GearPurchaseFailureReason.AlreadyMaxedOrUnlocked, GearPurchaseCategory.TowerMastery);
            }

            int cost = cfg.DefaultGearCostPerPurchase;
            if (activeSlot.AvailableGear < cost)
            {
                return Fail(GearPurchaseFailureReason.InsufficientGear, GearPurchaseCategory.TowerMastery);
            }

            int nextTier = currentTier + 1;
            activeSlot.totalGearSpent += cost;
            activeSlot.SetTowerMasteryTier(entry.towerId, nextTier);
            if (persistImmediately) SaveActiveSlot();

            GearPurchaseResult res = new GearPurchaseResult(
                true, GearPurchaseFailureReason.None, GearPurchaseCategory.TowerMastery,
                cost, activeSlot.AvailableGear, nextTier);
            OnGearUpgradePurchased?.Invoke(res);
            return res;
        }

        public static GearPurchaseResult TryPurchaseMaxHpBaseUpgrade(bool persistImmediately = true)
        {
            if (!HasActiveSlot)
            {
                return Fail(GearPurchaseFailureReason.NoActiveSlot, GearPurchaseCategory.MaxHpBase);
            }

            GearProgressionConfig cfg = Config;
            if (activeSlot.maxHpBaseTier >= cfg.MaxHpBaseMaxTier)
            {
                return Fail(GearPurchaseFailureReason.AlreadyMaxedOrUnlocked, GearPurchaseCategory.MaxHpBase);
            }

            int cost = cfg.DefaultGearCostPerPurchase;
            if (activeSlot.AvailableGear < cost)
            {
                return Fail(GearPurchaseFailureReason.InsufficientGear, GearPurchaseCategory.MaxHpBase);
            }

            activeSlot.totalGearSpent += cost;
            activeSlot.maxHpBaseTier++;
            if (persistImmediately) SaveActiveSlot();

            GearPurchaseResult res = new GearPurchaseResult(
                true, GearPurchaseFailureReason.None, GearPurchaseCategory.MaxHpBase,
                cost, activeSlot.AvailableGear, activeSlot.maxHpBaseTier);
            OnGearUpgradePurchased?.Invoke(res);
            return res;
        }

        public static GearPurchaseResult TryPurchaseStartingCoinsUpgrade(bool persistImmediately = true)
        {
            if (!HasActiveSlot)
            {
                return Fail(GearPurchaseFailureReason.NoActiveSlot, GearPurchaseCategory.StartingCoins);
            }

            GearProgressionConfig cfg = Config;
            if (activeSlot.startingCoinsTier >= cfg.StartingCoinsMaxTier)
            {
                return Fail(GearPurchaseFailureReason.AlreadyMaxedOrUnlocked, GearPurchaseCategory.StartingCoins);
            }

            int cost = cfg.DefaultGearCostPerPurchase;
            if (activeSlot.AvailableGear < cost)
            {
                return Fail(GearPurchaseFailureReason.InsufficientGear, GearPurchaseCategory.StartingCoins);
            }

            activeSlot.totalGearSpent += cost;
            activeSlot.startingCoinsTier++;
            if (persistImmediately) SaveActiveSlot();

            GearPurchaseResult res = new GearPurchaseResult(
                true, GearPurchaseFailureReason.None, GearPurchaseCategory.StartingCoins,
                cost, activeSlot.AvailableGear, activeSlot.startingCoinsTier);
            OnGearUpgradePurchased?.Invoke(res);
            return res;
        }

        public static GearPurchaseResult TryPurchaseGlobalRangeUpgrade(bool persistImmediately = true)
        {
            if (!HasActiveSlot)
            {
                return Fail(GearPurchaseFailureReason.NoActiveSlot, GearPurchaseCategory.GlobalStartingRange);
            }

            GearProgressionConfig cfg = Config;
            if (activeSlot.globalRangeTier >= cfg.GlobalRangeMaxTier)
            {
                return Fail(GearPurchaseFailureReason.AlreadyMaxedOrUnlocked, GearPurchaseCategory.GlobalStartingRange);
            }

            int cost = cfg.DefaultGearCostPerPurchase;
            if (activeSlot.AvailableGear < cost)
            {
                return Fail(GearPurchaseFailureReason.InsufficientGear, GearPurchaseCategory.GlobalStartingRange);
            }

            activeSlot.totalGearSpent += cost;
            activeSlot.globalRangeTier++;
            if (persistImmediately) SaveActiveSlot();

            GearPurchaseResult res = new GearPurchaseResult(
                true, GearPurchaseFailureReason.None, GearPurchaseCategory.GlobalStartingRange,
                cost, activeSlot.AvailableGear, activeSlot.globalRangeTier);
            OnGearUpgradePurchased?.Invoke(res);
            return res;
        }

        private static GearPurchaseResult Fail(GearPurchaseFailureReason reason, GearPurchaseCategory category)
        {
            return new GearPurchaseResult(false, reason, category, 0, AvailableGear, 0);
        }
    }
}
