using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Progression
{
    [Serializable]
    public struct CampaignLevelProgressionEntry
    {
        public string levelId;
        public string displayName;
        public string sceneName;
        [Range(1, 3)] public int actIndex;
        [Range(1, 3)] public int levelIndexInAct;
    }

    [Serializable]
    public struct TowerUnlockProgressionEntry
    {
        public string towerId;
        public string displayName;
        [Range(1, 3)] public int actIndex;
        public bool unlockedByDefault;
        [Tooltip("Act index that must be completed before this tower can be unlocked with Gear (0 = none).")]
        [Range(0, 3)] public int requiredCompletedAct;
        [Min(1)] public int gearCost;
    }

    /// <summary>
    /// Inspector-editable ScriptableObject defining the GDD v4.0 Gear permanent progression tables,
    /// non-repeating star-tier Gear rewards, campaign level mappings, and 36-step upgrade caps.
    /// </summary>
    [CreateAssetMenu(fileName = "GearProgressionConfig_Default", menuName = "CRYSTALFORGE/Progression/Gear Progression Config")]
    public class GearProgressionConfig : ScriptableObject
    {
        [Header("Prototype / Balance Status")]
        [SerializeField] private bool isPrototypeTbd = true;
        [TextArea(2, 4)]
        [SerializeField] private string notes =
            "GDD v4.0 Gear permanent progression tables (max 36 Gear across 9 campaign levels: 6 Tower Unlocks + 18 Tower Mastery + 3 Max HP Base + 5 Starting Coins + 4 Global Starting Range).";

        [Header("Star Tier & Non-Repeating Gear Reward Rules")]
        [Min(1)] [SerializeField] private int star1GearReward = 1;
        [Min(1)] [SerializeField] private int star2MinBaseHp = 10;
        [Min(1)] [SerializeField] private int star2GearReward = 1;
        [Min(1)] [SerializeField] private int star3MinBaseHp = 20;
        [Min(1)] [SerializeField] private int star3GearReward = 2;

        [Header("General Purchase & Testing Controls")]
        [Min(1)] [SerializeField] private int defaultGearCostPerPurchase = 1;
        [Min(1)] [SerializeField] private int maxMasteryTierPerTower = 2;
        [Tooltip("If true, Act completion requires all configured levels in that Act to be completed. If false, completing the final level of that Act is sufficient.")]
        [SerializeField] private bool requireAllLevelsForActCompletion = true;
        [Tooltip("Optional Inspector testing toggle: bypasses Act I / Act II completion prerequisites when unlocking Act II / Act III towers.")]
        [SerializeField] private bool bypassActPrerequisitesForTesting = false;

        [Header("Max HP Base Tiers (0..3 -> 20, 24, 27, 30)")]
        [SerializeField] private int[] maxHpBaseTiers = { 20, 24, 27, 30 };

        [Header("Starting Coins Tiers (0..5 -> 150, 200, 250, 300, 350, 400)")]
        [SerializeField] private int[] startingCoinsTiers = { 150, 200, 250, 300, 350, 400 };

        [Header("Global Starting Range Bonus % Tiers (0..4 -> +0%, +4%, +7%, +10%, +12%)")]
        [SerializeField] private float[] globalRangeBonusPercents = { 0f, 4f, 7f, 10f, 12f };

        [Header("3-Weight Defeat Level Reduction (Subtle / Non-Drastic — Inspector-Editable)")]
        [Tooltip("Three subtle wave-weight reduction tiers applied progressively when a player loses a level (e.g., 5%, 8%, 12%).")]
        [SerializeField] private float[] defeatWeightReductionTiers = { 0.05f, 0.08f, 0.12f };
        [Tooltip("Minimum wave budget floor ratio so waves remain playable and never drop to 0.")]
        [Range(0.50f, 1.0f)] [SerializeField] private float minWaveBudgetFloorRatio = 0.70f;

        [Header("Campaign Levels (9 Levels Across 3 Acts)")]
        [SerializeField] private List<CampaignLevelProgressionEntry> campaignLevels = new List<CampaignLevelProgressionEntry>();

        [Header("Campaign Towers (9 Towers: 3 Act I Default + 3 Act II Unlock + 3 Act III Unlock)")]
        [SerializeField] private List<TowerUnlockProgressionEntry> towerEntries = new List<TowerUnlockProgressionEntry>();

        public bool IsPrototypeTbd => isPrototypeTbd;
        public string Notes => notes;
        public int Star1GearReward => Mathf.Max(0, star1GearReward);
        public int Star2MinBaseHp => Mathf.Max(1, star2MinBaseHp);
        public int Star2GearReward => Mathf.Max(0, star2GearReward);
        public int Star3MinBaseHp => Mathf.Max(Star2MinBaseHp, star3MinBaseHp);
        public int Star3GearReward => Mathf.Max(0, star3GearReward);
        public int MaxGearPerLevel => Star1GearReward + Star2GearReward + Star3GearReward;
        public int DefaultGearCostPerPurchase => Mathf.Max(1, defaultGearCostPerPurchase);
        public int MaxMasteryTierPerTower => Mathf.Max(1, maxMasteryTierPerTower);
        public bool RequireAllLevelsForActCompletion => requireAllLevelsForActCompletion;
        public bool BypassActPrerequisitesForTesting
        {
            get => bypassActPrerequisitesForTesting;
            set => bypassActPrerequisitesForTesting = value;
        }

        public int MaxHpBaseMaxTier => maxHpBaseTiers != null && maxHpBaseTiers.Length > 0 ? maxHpBaseTiers.Length - 1 : 0;
        public int StartingCoinsMaxTier => startingCoinsTiers != null && startingCoinsTiers.Length > 0 ? startingCoinsTiers.Length - 1 : 0;
        public int GlobalRangeMaxTier => globalRangeBonusPercents != null && globalRangeBonusPercents.Length > 0 ? globalRangeBonusPercents.Length - 1 : 0;

        public IReadOnlyList<int> MaxHpBaseTiers => maxHpBaseTiers;
        public IReadOnlyList<int> StartingCoinsTiers => startingCoinsTiers;
        public IReadOnlyList<float> GlobalRangeBonusPercents => globalRangeBonusPercents;
        public IReadOnlyList<float> DefeatWeightReductionTiers => defeatWeightReductionTiers;
        public int DefeatReductionTierCount => defeatWeightReductionTiers != null ? defeatWeightReductionTiers.Length : 0;
        public float MinWaveBudgetFloorRatio => Mathf.Clamp(minWaveBudgetFloorRatio, 0.50f, 1.0f);

        public float GetDefeatWeightReductionForTier(int tier)
        {
            if (tier <= 0 || defeatWeightReductionTiers == null || defeatWeightReductionTiers.Length == 0) return 0f;
            int idx = Mathf.Clamp(tier - 1, 0, defeatWeightReductionTiers.Length - 1);
            return Mathf.Clamp(defeatWeightReductionTiers[idx], 0f, 0.35f);
        }
        public IReadOnlyList<CampaignLevelProgressionEntry> CampaignLevels => campaignLevels;
        public IReadOnlyList<TowerUnlockProgressionEntry> TowerEntries => towerEntries;

        public int TotalUnlockableTowerPurchases
        {
            get
            {
                int count = 0;
                if (towerEntries != null)
                {
                    for (int i = 0; i < towerEntries.Count; i++)
                    {
                        if (!towerEntries[i].unlockedByDefault) count++;
                    }
                }
                return count;
            }
        }

        public int TotalMasteryPurchases => (towerEntries != null ? towerEntries.Count : 0) * MaxMasteryTierPerTower;

        public int TotalProgressionSteps =>
            TotalUnlockableTowerPurchases +
            TotalMasteryPurchases +
            MaxHpBaseMaxTier +
            StartingCoinsMaxTier +
            GlobalRangeMaxTier;

        public int MaxCampaignGear => (campaignLevels != null ? campaignLevels.Count : 0) * MaxGearPerLevel;

        public int EvaluateStarTier(int finalBaseHp)
        {
            if (finalBaseHp <= 0) return 0;
            if (finalBaseHp >= Star3MinBaseHp) return 3;
            if (finalBaseHp >= Star2MinBaseHp) return 2;
            return 1;
        }

        public int GetMaxHpBaseForTier(int tier)
        {
            if (maxHpBaseTiers == null || maxHpBaseTiers.Length == 0) return 20;
            int idx = Mathf.Clamp(tier, 0, maxHpBaseTiers.Length - 1);
            return Mathf.Max(1, maxHpBaseTiers[idx]);
        }

        public int GetStartingCoinsForTier(int tier)
        {
            if (startingCoinsTiers == null || startingCoinsTiers.Length == 0) return 150;
            int idx = Mathf.Clamp(tier, 0, startingCoinsTiers.Length - 1);
            return Mathf.Max(0, startingCoinsTiers[idx]);
        }

        public float GetGlobalRangeBonusPercentForTier(int tier)
        {
            if (globalRangeBonusPercents == null || globalRangeBonusPercents.Length == 0) return 0f;
            int idx = Mathf.Clamp(tier, 0, globalRangeBonusPercents.Length - 1);
            return Mathf.Max(0f, globalRangeBonusPercents[idx]);
        }

        public float GetGlobalRangeMultiplierForTier(int tier)
        {
            return 1f + (GetGlobalRangeBonusPercentForTier(tier) / 100f);
        }

        public bool TryGetTowerEntry(string towerId, out TowerUnlockProgressionEntry entry)
        {
            if (towerEntries != null && !string.IsNullOrEmpty(towerId))
            {
                for (int i = 0; i < towerEntries.Count; i++)
                {
                    if (string.Equals(towerEntries[i].towerId, towerId, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = towerEntries[i];
                        return true;
                    }
                }
            }

            entry = default;
            return false;
        }

        public bool TryResolveCampaignLevel(string levelIdOrSceneName, out CampaignLevelProgressionEntry entry)
        {
            if (campaignLevels != null && !string.IsNullOrEmpty(levelIdOrSceneName))
            {
                for (int i = 0; i < campaignLevels.Count; i++)
                {
                    if (string.Equals(campaignLevels[i].levelId, levelIdOrSceneName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(campaignLevels[i].sceneName, levelIdOrSceneName, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = campaignLevels[i];
                        return true;
                    }
                }
            }

            entry = default;
            return false;
        }

        /// <summary>
        /// Populates this config with the canonical GDD v4.0 36-Gear progression tables and 9 campaign levels/towers.
        /// </summary>
        public void PopulateGddV4Defaults()
        {
            isPrototypeTbd = true;
            star1GearReward = 1;
            star2MinBaseHp = 10;
            star2GearReward = 1;
            star3MinBaseHp = 20;
            star3GearReward = 2;
            defaultGearCostPerPurchase = 1;
            maxMasteryTierPerTower = 2;
            requireAllLevelsForActCompletion = true;
            bypassActPrerequisitesForTesting = false;

            maxHpBaseTiers = new[] { 20, 24, 27, 30 };
            startingCoinsTiers = new[] { 150, 200, 250, 300, 350, 400 };
            globalRangeBonusPercents = new[] { 0f, 4f, 7f, 10f, 12f };
            defeatWeightReductionTiers = new[] { 0.05f, 0.08f, 0.12f };
            minWaveBudgetFloorRatio = 0.70f;

            campaignLevels = new List<CampaignLevelProgressionEntry>
            {
                new CampaignLevelProgressionEntry { levelId = "act1_map_01", displayName = "Act I - Level 1 (Forest)", sceneName = "CF_Forest_Map_01", actIndex = 1, levelIndexInAct = 1 },
                new CampaignLevelProgressionEntry { levelId = "act1_map_02", displayName = "Act I - Level 2 (Forest)", sceneName = "CF_Forest_Map_02", actIndex = 1, levelIndexInAct = 2 },
                new CampaignLevelProgressionEntry { levelId = "act1_map_03", displayName = "Act I - Level 3 (Forest Boss)", sceneName = "CF_Forest_Map_03", actIndex = 1, levelIndexInAct = 3 },

                new CampaignLevelProgressionEntry { levelId = "act2_map_01", displayName = "Act II - Level 1 (Sunken Empire)", sceneName = "CF_SunkenEmpire_Map_01", actIndex = 2, levelIndexInAct = 1 },
                new CampaignLevelProgressionEntry { levelId = "act2_map_02", displayName = "Act II - Level 2 (Sunken Empire)", sceneName = "CF_SunkenEmpire_Map_02", actIndex = 2, levelIndexInAct = 2 },
                new CampaignLevelProgressionEntry { levelId = "act2_map_03", displayName = "Act II - Level 3 (Sunken Empire Boss)", sceneName = "CF_SunkenEmpire_Map_03", actIndex = 2, levelIndexInAct = 3 },

                new CampaignLevelProgressionEntry { levelId = "act3_map_01", displayName = "Act III - Level 1 (Shattered Realm)", sceneName = "CF_ShatteredRealm_Map_01", actIndex = 3, levelIndexInAct = 1 },
                new CampaignLevelProgressionEntry { levelId = "act3_map_02", displayName = "Act III - Level 2 (Shattered Realm)", sceneName = "CF_ShatteredRealm_Map_02", actIndex = 3, levelIndexInAct = 2 },
                new CampaignLevelProgressionEntry { levelId = "act3_map_03", displayName = "Act III - Level 3 (Shattered Realm Final Boss)", sceneName = "CF_ShatteredRealm_Map_03", actIndex = 3, levelIndexInAct = 3 }
            };

            towerEntries = new List<TowerUnlockProgressionEntry>
            {
                // Act I — unlocked by default
                new TowerUnlockProgressionEntry { towerId = "archer_tower_lv1", displayName = "Archer Tower", actIndex = 1, unlockedByDefault = true, requiredCompletedAct = 0, gearCost = 1 },
                new TowerUnlockProgressionEntry { towerId = "cannon_tower_lv1", displayName = "Cannon Tower", actIndex = 1, unlockedByDefault = true, requiredCompletedAct = 0, gearCost = 1 },
                new TowerUnlockProgressionEntry { towerId = "barrack_tower_lv1", displayName = "Barrack Tower", actIndex = 1, unlockedByDefault = true, requiredCompletedAct = 0, gearCost = 1 },

                // Act II — unlocked with Gear after Act I completion
                new TowerUnlockProgressionEntry { towerId = "sandguard_bastion_lv1", displayName = "Sandguard Bastion", actIndex = 2, unlockedByDefault = false, requiredCompletedAct = 1, gearCost = 1 },
                new TowerUnlockProgressionEntry { towerId = "crystal_drill_lv1", displayName = "Crystal Drill", actIndex = 2, unlockedByDefault = false, requiredCompletedAct = 1, gearCost = 1 },
                new TowerUnlockProgressionEntry { towerId = "sandbinder_tower_lv1", displayName = "Sandbinder Tower", actIndex = 2, unlockedByDefault = false, requiredCompletedAct = 1, gearCost = 1 },

                // Act III — unlocked with Gear after Act II completion
                new TowerUnlockProgressionEntry { towerId = "stormcaller_tower_lv1", displayName = "Stormcaller Tower", actIndex = 3, unlockedByDefault = false, requiredCompletedAct = 2, gearCost = 1 },
                new TowerUnlockProgressionEntry { towerId = "soul_siphon_tower_lv1", displayName = "Soul Siphon Tower", actIndex = 3, unlockedByDefault = false, requiredCompletedAct = 2, gearCost = 1 },
                new TowerUnlockProgressionEntry { towerId = "crystal_beacon_lv1", displayName = "Crystal Beacon", actIndex = 3, unlockedByDefault = false, requiredCompletedAct = 2, gearCost = 1 }
            };
        }

        public static GearProgressionConfig CreateRuntimeDefault()
        {
            GearProgressionConfig cfg = CreateInstance<GearProgressionConfig>();
            cfg.name = "GearProgressionConfig_RuntimeDefault";
            cfg.PopulateGddV4Defaults();
            return cfg;
        }

        private void OnValidate()
        {
            star1GearReward = Mathf.Max(0, star1GearReward);
            star2MinBaseHp = Mathf.Max(1, star2MinBaseHp);
            star2GearReward = Mathf.Max(0, star2GearReward);
            star3MinBaseHp = Mathf.Max(star2MinBaseHp, star3MinBaseHp);
            star3GearReward = Mathf.Max(0, star3GearReward);
            defaultGearCostPerPurchase = Mathf.Max(1, defaultGearCostPerPurchase);
            maxMasteryTierPerTower = Mathf.Max(1, maxMasteryTierPerTower);
        }
    }
}
