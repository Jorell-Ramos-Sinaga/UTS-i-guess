using UnityEngine;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// Inspector-configurable UI copy, format strings, and swap-friendly placeholder visual slots
    /// for Main Menu, Map Selection, Pause, Settings, and In-Game HUD.
    /// Eliminates hardcoded UI text so localization or re-skinning requires zero C# edits.
    /// </summary>
    [CreateAssetMenu(fileName = "UILabelsConfig_New", menuName = "CRYSTALFORGE/UI/UI Labels & Visuals Config")]
    public class UILabelsConfig : ScriptableObject
    {
        [Header("Main Menu & Map Selection Labels")]
        public string gameTitle = "CRYSTALFORGE: SHARDS OF SURVIVAL";
        public string gameSubtitle = "Act I — Forest Defense (Placeholder UI)";
        public string playButtonLabel = "Play";
        public string mapSelectButtonLabel = "Select Map";
        public string settingsButtonLabel = "Settings";
        public string quitButtonLabel = "Quit";
        public string backButtonLabel = "Back";
        public string launchMapButtonLabel = "Play Map";
        public string mapSelectionTitle = "SELECT FOREST MAP";

        [Header("In-Game HUD Format Strings")]
        [Tooltip("{0} = current Coins balance")]
        public string coinsFormat = "COINS: {0}";
        [Tooltip("{0} = current wave number, {1} = total waves")]
        public string waveFormat = "WAVE: {0}/{1}";
        [Tooltip("{0} = current Base HP, {1} = max Base HP")]
        public string baseHpFormat = "BASE HP: {0}/{1}";
        [Tooltip("{0} = tower display name, {1} = purchase cost in Coins")]
        public string towerCostFormat = "{0} ({1}c)";
        [Tooltip("{0} = target level, {1} = upgrade cost in Coins")]
        public string upgradeButtonFormat = "Upgrade -> Lv{0} ({1}c)";
        public string maxLevelLabel = "MAX LEVEL";
        public string startWaveLabel = "Start Wave";

        [Header("Pause, Settings & End-State Labels")]
        public string pauseButtonLabel = "Pause";
        public string pausedTitle = "GAME PAUSED";
        public string resumeButtonLabel = "Resume";
        public string restartButtonLabel = "Restart Map";
        public string mainMenuButtonLabel = "Main Menu";
        public string mapSelectionButtonLabel = "Map Selection";
        public string upgradeShopButtonLabel = "Upgrade Shop";
        public string settingsTitle = "SETTINGS";
        public string victoryTitle = "VICTORY!";
        public string defeatTitle = "DEFEAT";

        [Header("Swap-Friendly Placeholder Visual Slots (Optional)")]
        [Tooltip("Optional placeholder background Sprite for UI panels.")]
        public Sprite panelBackgroundSprite;
        [Tooltip("Optional placeholder Sprite for UI buttons.")]
        public Sprite buttonSprite;
        [Tooltip("Optional placeholder Coin icon Sprite.")]
        public Sprite coinIconSprite;
        public Color primaryAccentColor = new Color(1.0f, 0.84f, 0.31f, 1f);
        public Color panelTintColor = new Color(0.08f, 0.11f, 0.14f, 0.88f);

        public string FormatCoins(int coins) => SafeFormat(coinsFormat, "COINS: {0}", coins);
        public string FormatWave(int current, int total) => SafeFormat(waveFormat, "WAVE: {0}/{1}", current, total);
        public string FormatBaseHp(int current, int max) => SafeFormat(baseHpFormat, "BASE HP: {0}/{1}", current, max);
        public string FormatTowerCost(string towerName, int cost) => SafeFormat(towerCostFormat, "{0} ({1}c)", towerName, cost);
        public string FormatUpgrade(int targetLevel, int cost) => SafeFormat(upgradeButtonFormat, "Upgrade -> Lv{0} ({1}c)", targetLevel, cost);

        private static string SafeFormat(string format, string fallback, params object[] args)
        {
            string fmt = string.IsNullOrEmpty(format) ? fallback : format;
            try
            {
                return string.Format(fmt, args);
            }
            catch
            {
                return string.Format(fallback, args);
            }
        }
    }
}
