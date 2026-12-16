using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.UI
{
    public enum CampaignAreaTheme
    {
        Forest = 1,
        Desert = 2,
        Ice = 3
    }

    /// <summary>
    /// Runtime snapshot of a single themed level button on the horizontal Map Selection track.
    /// </summary>
    public readonly struct CampaignLevelNodeState
    {
        public int LevelNumber { get; }
        public string LevelId { get; }
        public string DisplayName { get; }
        public string SceneName { get; }
        public int ActIndex { get; }
        public CampaignAreaTheme Theme { get; }
        public string AreaTitle { get; }
        public Color AreaAccentColor { get; }
        public int EarnedStars { get; }
        public int ClaimedGear { get; }
        public bool IsCompleted { get; }
        public bool IsUnlocked { get; }
        public bool HasPlayableScene { get; }
        public bool CanLaunch => IsUnlocked && HasPlayableScene;

        public CampaignLevelNodeState(
            int levelNumber,
            string levelId,
            string displayName,
            string sceneName,
            int actIndex,
            CampaignAreaTheme theme,
            string areaTitle,
            Color areaAccentColor,
            int earnedStars,
            int claimedGear,
            bool isCompleted,
            bool isUnlocked,
            bool hasPlayableScene)
        {
            LevelNumber = levelNumber;
            LevelId = levelId;
            DisplayName = displayName;
            SceneName = sceneName;
            ActIndex = actIndex;
            Theme = theme;
            AreaTitle = areaTitle;
            AreaAccentColor = areaAccentColor;
            EarnedStars = earnedStars;
            ClaimedGear = claimedGear;
            IsCompleted = isCompleted;
            IsUnlocked = isUnlocked;
            HasPlayableScene = hasPlayableScene;
        }
    }

    /// <summary>
    /// Builds the ordered 9-level themed campaign progression model (Forest 1–3, Desert 4–6, Ice 7–9)
    /// from GearProgressionConfig and the active save slot.
    /// </summary>
    public static class CampaignMapSelectionBuilder
    {
        public static string GetAreaTitle(int actIndex)
        {
            switch (actIndex)
            {
                case 1: return "THE VERDANT KINGDOM (FOREST)";
                case 2: return "THE SUNKEN EMPIRE (DESERT)";
                case 3: return "THE SHATTERED REALM (ICE)";
                default: return $"ACT {actIndex}";
            }
        }

        public static string GetAreaShortLabel(int actIndex)
        {
            switch (actIndex)
            {
                case 1: return "Forest (Lv 1–3)";
                case 2: return "Desert (Lv 4–6)";
                case 3: return "Ice (Lv 7–9)";
                default: return $"Act {actIndex}";
            }
        }

        public static Color GetAreaAccentColor(int actIndex)
        {
            switch (actIndex)
            {
                case 1: return new Color(0.28f, 0.72f, 0.36f, 1f); // Verdant Forest green
                case 2: return new Color(0.88f, 0.66f, 0.25f, 1f); // Sunken Empire sandstone gold
                case 3: return new Color(0.36f, 0.78f, 0.96f, 1f); // Shattered Realm glacial cyan
                default: return Color.white;
            }
        }

        public static bool IsScenePlayable(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return false;
            if (Application.CanStreamedLevelBeLoaded(sceneName)) return true;

#if UNITY_EDITOR
            string path = $"Assets/_Project/Scenes/{sceneName}.unity";
            if (System.IO.File.Exists(path)) return true;
#endif
            return false;
        }

        public static List<CampaignLevelNodeState> BuildLevelNodes(bool unlockAllForTesting = false)
        {
            GearProgressionConfig cfg = GearProgressionService.Config;
            SaveSlotData slot = GearProgressionService.ActiveSlot;
            var levels = cfg.CampaignLevels;
            var nodes = new List<CampaignLevelNodeState>(levels != null ? levels.Count : 0);

            if (levels == null) return nodes;

            bool previousLevelCompleted = true; // Level 1 is always unlocked by default

            for (int i = 0; i < levels.Count; i++)
            {
                CampaignLevelProgressionEntry entry = levels[i];
                LevelProgressRecord rec = slot != null ? slot.FindLevelRecord(entry.levelId) : null;

                bool isCompleted = rec != null && rec.isCompleted;
                int earnedStars = rec != null ? Mathf.Clamp(rec.bestStars, 0, 3) : 0;
                int claimedGear = rec != null ? Mathf.Clamp(rec.totalGearClaimed, 0, cfg.MaxGearPerLevel) : 0;
                bool isUnlocked = unlockAllForTesting || i == 0 || previousLevelCompleted || isCompleted;
                bool hasPlayableScene = IsScenePlayable(entry.sceneName);

                CampaignAreaTheme theme = entry.actIndex == 2
                    ? CampaignAreaTheme.Desert
                    : (entry.actIndex == 3 ? CampaignAreaTheme.Ice : CampaignAreaTheme.Forest);

                nodes.Add(new CampaignLevelNodeState(
                    levelNumber: i + 1,
                    levelId: entry.levelId,
                    displayName: entry.displayName,
                    sceneName: entry.sceneName,
                    actIndex: entry.actIndex,
                    theme: theme,
                    areaTitle: GetAreaTitle(entry.actIndex),
                    areaAccentColor: GetAreaAccentColor(entry.actIndex),
                    earnedStars: earnedStars,
                    claimedGear: claimedGear,
                    isCompleted: isCompleted,
                    isUnlocked: isUnlocked,
                    hasPlayableScene: hasPlayableScene));

                previousLevelCompleted = isCompleted;
            }

            return nodes;
        }

        public static string FormatStars(int earnedStars)
        {
            int clamped = Mathf.Clamp(earnedStars, 0, 3);
            switch (clamped)
            {
                case 3: return "★★★ (3/3)";
                case 2: return "★★☆ (2/3)";
                case 1: return "★☆☆ (1/3)";
                default: return "☆☆☆ (0/3)";
            }
        }

        public static List<EndlessModeNodeState> BuildEndlessModeNodes()
        {
            var modes = new[]
            {
                EndlessModeId.Endless1_Forest,
                EndlessModeId.Endless2_Desert,
                EndlessModeId.Endless3_Ice,
                EndlessModeId.Endless4_Combined
            };

            var list = new List<EndlessModeNodeState>(modes.Length);
            for (int i = 0; i < modes.Length; i++)
            {
                EndlessModeId m = modes[i];
                bool unlocked = GearProgressionService.IsEndlessModeUnlocked(m);
                int bestWave = GearProgressionService.GetEndlessBestWave(m);
                var mapPool = GearProgressionService.GetEndlessMapPool(m);
                string firstScene = mapPool.Count > 0 ? mapPool[0] : string.Empty;
                list.Add(new EndlessModeNodeState(
                    m,
                    GearProgressionService.GetEndlessModeDisplayName(m),
                    GearProgressionService.GetEndlessModeUnlockRequirementText(m),
                    unlocked,
                    bestWave,
                    firstScene));
            }
            return list;
        }
    }

    public readonly struct EndlessModeNodeState
    {
        public EndlessModeId ModeId { get; }
        public string DisplayName { get; }
        public string UnlockRequirement { get; }
        public bool IsUnlocked { get; }
        public int BestWaveReached { get; }
        public string StartingSceneName { get; }

        public EndlessModeNodeState(
            EndlessModeId modeId,
            string displayName,
            string unlockRequirement,
            bool isUnlocked,
            int bestWaveReached,
            string startingSceneName)
        {
            ModeId = modeId;
            DisplayName = displayName;
            UnlockRequirement = unlockRequirement;
            IsUnlocked = isUnlocked;
            BestWaveReached = bestWaveReached;
            StartingSceneName = startingSceneName;
        }
    }
}
