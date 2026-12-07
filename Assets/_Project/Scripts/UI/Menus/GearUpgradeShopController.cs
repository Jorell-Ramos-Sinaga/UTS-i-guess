using System;
using UnityEngine;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.UI
{
    public enum GearShopTab
    {
        CoreStats = 0,
        TowerUnlocks = 1,
        TowerMastery = 2
    }

    /// <summary>
    /// Modular Gear Upgrade Shop panel & controller accessible directly from Map Selection.
    /// Displays remaining Gear and supports purchasing upgrades (1 Gear/step) across:
    /// - Max HP Base (20 -> 24 -> 27 -> 30)
    /// - Starting Coins (150 -> 200 -> 250 -> 300 -> 350 -> 400)
    /// - Global Starting Range (+0% -> +4% -> +7% -> +10% -> +12%)
    /// - Tower Unlock (Act II after Act I, Act III after Act II)
    /// - Sequential Tower Mastery (9 towers x 2 tiers, skill access without base combat stat changes)
    /// All purchases persist immediately to the active save slot via GearProgressionService.
    /// </summary>
    public class GearUpgradeShopController : MonoBehaviour
    {
        [Header("Runtime State (Read-Only)")]
        [SerializeField] private bool isOpen;
        [SerializeField] private GearShopTab activeTab = GearShopTab.CoreStats;
        [SerializeField] private string lastFeedbackMessage = string.Empty;

        private Vector2 shopScrollPos;

        public bool IsOpen => isOpen;
        public GearShopTab ActiveTab => activeTab;
        public string LastFeedbackMessage => lastFeedbackMessage;

        public event Action<bool> OnShopVisibilityChanged;
        public event Action<GearPurchaseResult> OnShopPurchaseAttempted;

        public void OpenShop()
        {
            if (isOpen) return;
            EnsureSlotReady();
            isOpen = true;
            lastFeedbackMessage = string.Empty;
            shopScrollPos = Vector2.zero;
            OnShopVisibilityChanged?.Invoke(true);
        }

        public void CloseShop()
        {
            if (!isOpen) return;
            isOpen = false;
            OnShopVisibilityChanged?.Invoke(false);
        }

        public void ToggleShop()
        {
            if (isOpen) CloseShop();
            else OpenShop();
        }

        public void SelectTab(GearShopTab tab)
        {
            activeTab = tab;
            shopScrollPos = Vector2.zero;
        }

        public GearPurchaseResult PurchaseMaxHpBase()
        {
            EnsureSlotReady();
            GearPurchaseResult res = GearProgressionService.TryPurchaseMaxHpBaseUpgrade();
            RecordFeedback("Max HP Base", res, $"{GearProgressionService.GetConfiguredMaxHpBase()} HP");
            return res;
        }

        public GearPurchaseResult PurchaseStartingCoins()
        {
            EnsureSlotReady();
            GearPurchaseResult res = GearProgressionService.TryPurchaseStartingCoinsUpgrade();
            RecordFeedback("Starting Coins", res, $"{GearProgressionService.GetConfiguredStartingCoins()} Coins");
            return res;
        }

        public GearPurchaseResult PurchaseGlobalRange()
        {
            EnsureSlotReady();
            GearPurchaseResult res = GearProgressionService.TryPurchaseGlobalRangeUpgrade();
            RecordFeedback("Global Starting Range", res, $"+{GearProgressionService.GetGlobalRangeBonusPercent():0}%");
            return res;
        }

        public GearPurchaseResult PurchaseTowerUnlock(string towerId)
        {
            EnsureSlotReady();
            GearPurchaseResult res = GearProgressionService.TryPurchaseTowerUnlock(towerId);
            string label = GearProgressionService.Config.TryGetTowerEntry(towerId, out var entry) ? entry.displayName : towerId;
            RecordFeedback($"Unlock {label}", res, "Unlocked");
            return res;
        }

        public GearPurchaseResult PurchaseTowerMastery(string towerId)
        {
            EnsureSlotReady();
            GearPurchaseResult res = GearProgressionService.TryPurchaseTowerMastery(towerId);
            string label = GearProgressionService.Config.TryGetTowerEntry(towerId, out var entry) ? entry.displayName : towerId;
            RecordFeedback($"{label} Mastery", res, $"Tier {res.NewTierOrState}/2");
            return res;
        }

        private void RecordFeedback(string itemName, GearPurchaseResult res, string newStateText)
        {
            if (res.Success)
            {
                lastFeedbackMessage = $"Purchased {itemName} -> {newStateText} (-{res.GearSpent} Gear, Remaining: {res.AvailableGearAfter})";
            }
            else
            {
                lastFeedbackMessage = $"{itemName}: {FormatFailureReason(res.Reason)}";
            }

            OnShopPurchaseAttempted?.Invoke(res);
        }

        private static string FormatFailureReason(GearPurchaseFailureReason reason)
        {
            switch (reason)
            {
                case GearPurchaseFailureReason.InsufficientGear: return "Not enough Gear (requires 1 Gear).";
                case GearPurchaseFailureReason.AlreadyMaxedOrUnlocked: return "Already maxed or unlocked.";
                case GearPurchaseFailureReason.ActPrerequisiteNotMet: return "Complete the previous Act first.";
                case GearPurchaseFailureReason.TowerLocked: return "Unlock this tower before purchasing Mastery.";
                case GearPurchaseFailureReason.NoActiveSlot: return "No active save slot selected.";
                default: return reason.ToString();
            }
        }

        private static void EnsureSlotReady()
        {
            if (!GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SelectSlot(0);
            }
        }

        /// <summary>
        /// Renders the Gear Upgrade Shop modal inside the given screen rectangle.
        /// Called by MainMenuUIController while in Map Selection with IsOpen == true.
        /// </summary>
        public void DrawShopModal(Rect area)
        {
            if (!isOpen) return;
            EnsureSlotReady();

            GearProgressionConfig cfg = GearProgressionService.Config;
            int avail = GearProgressionService.AvailableGear;
            int spent = GearProgressionService.TotalGearSpent;
            int earned = GearProgressionService.TotalGearEarned;

            GUI.Box(area, string.Empty);
            GUILayout.BeginArea(new Rect(area.x + 16f, area.y + 14f, area.width - 32f, area.height - 28f));

            // Header Row
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>GEAR UPGRADE SHOP</b>   |   Slot {GearProgressionService.ActiveSlotIndex + 1}   |   <b>Available Gear: {avail}</b>  (Spent: {spent}/{cfg.TotalProgressionSteps}, Earned: {earned}/{cfg.MaxCampaignGear})");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close Shop", GUILayout.Width(110f), GUILayout.Height(28f)))
            {
                CloseShop();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Category Tabs
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(activeTab == GearShopTab.CoreStats ? "[Core Stats (12)]" : "Core Stats (12)", GUILayout.Height(28f)))
                SelectTab(GearShopTab.CoreStats);
            if (GUILayout.Button(activeTab == GearShopTab.TowerUnlocks ? "[Tower Unlocks (6)]" : "Tower Unlocks (6)", GUILayout.Height(28f)))
                SelectTab(GearShopTab.TowerUnlocks);
            if (GUILayout.Button(activeTab == GearShopTab.TowerMastery ? "[Tower Mastery (18)]" : "Tower Mastery (18)", GUILayout.Height(28f)))
                SelectTab(GearShopTab.TowerMastery);
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(lastFeedbackMessage))
            {
                GUILayout.Space(4f);
                GUILayout.Label($"<i>{lastFeedbackMessage}</i>");
            }

            GUILayout.Space(6f);
            shopScrollPos = GUILayout.BeginScrollView(shopScrollPos, GUILayout.ExpandHeight(true));

            switch (activeTab)
            {
                case GearShopTab.CoreStats:
                    DrawCoreStatsTab(cfg, avail);
                    break;
                case GearShopTab.TowerUnlocks:
                    DrawTowerUnlocksTab(cfg, avail);
                    break;
                case GearShopTab.TowerMastery:
                    DrawTowerMasteryTab(cfg, avail);
                    break;
            }

            GUILayout.EndScrollView();

            GUILayout.Space(6f);
            if (GUILayout.Button("Return to Map Selection", GUILayout.Height(30f)))
            {
                CloseShop();
            }

            GUILayout.EndArea();
        }

        private void DrawCoreStatsTab(GearProgressionConfig cfg, int avail)
        {
            // 1. Max HP Base
            int hpTier = GearProgressionService.MaxHpBaseTier;
            int hpMax = cfg.MaxHpBaseMaxTier;
            int curHp = cfg.GetMaxHpBaseForTier(hpTier);
            int nextHp = cfg.GetMaxHpBaseForTier(Mathf.Min(hpTier + 1, hpMax));
            DrawStatUpgradeRow(
                "Max HP Base",
                $"Tier {hpTier}/{hpMax}  |  Current: {curHp} HP" + (hpTier < hpMax ? $"  ->  Next: {nextHp} HP" : "  (MAXED)"),
                hpTier >= hpMax,
                avail >= cfg.DefaultGearCostPerPurchase,
                cfg.DefaultGearCostPerPurchase,
                () => PurchaseMaxHpBase());

            // 2. Starting Coins
            int coinTier = GearProgressionService.StartingCoinsTier;
            int coinMax = cfg.StartingCoinsMaxTier;
            int curCoins = cfg.GetStartingCoinsForTier(coinTier);
            int nextCoins = cfg.GetStartingCoinsForTier(Mathf.Min(coinTier + 1, coinMax));
            DrawStatUpgradeRow(
                "Starting Coins",
                $"Tier {coinTier}/{coinMax}  |  Current: {curCoins} Coins" + (coinTier < coinMax ? $"  ->  Next: {nextCoins} Coins" : "  (MAXED)"),
                coinTier >= coinMax,
                avail >= cfg.DefaultGearCostPerPurchase,
                cfg.DefaultGearCostPerPurchase,
                () => PurchaseStartingCoins());

            // 3. Global Starting Range
            int rngTier = GearProgressionService.GlobalRangeTier;
            int rngMax = cfg.GlobalRangeMaxTier;
            float curRng = cfg.GetGlobalRangeBonusPercentForTier(rngTier);
            float nextRng = cfg.GetGlobalRangeBonusPercentForTier(Mathf.Min(rngTier + 1, rngMax));
            DrawStatUpgradeRow(
                "Global Starting Range",
                $"Tier {rngTier}/{rngMax}  |  Current: +{curRng:0}%" + (rngTier < rngMax ? $"  ->  Next: +{nextRng:0}%" : "  (MAXED)"),
                rngTier >= rngMax,
                avail >= cfg.DefaultGearCostPerPurchase,
                cfg.DefaultGearCostPerPurchase,
                () => PurchaseGlobalRange());
        }

        private void DrawTowerUnlocksTab(GearProgressionConfig cfg, int avail)
        {
            var towers = cfg.TowerEntries;
            if (towers == null) return;

            for (int i = 0; i < towers.Count; i++)
            {
                TowerUnlockProgressionEntry entry = towers[i];
                if (entry.unlockedByDefault) continue;

                bool unlocked = GearProgressionService.IsTowerUnlocked(entry.towerId);
                bool prereqMet = GearProgressionService.BypassActPrerequisitesForTesting ||
                                 cfg.BypassActPrerequisitesForTesting ||
                                 entry.requiredCompletedAct <= 0 ||
                                 GearProgressionService.IsActCompleted(entry.requiredCompletedAct);
                int cost = entry.gearCost > 0 ? entry.gearCost : cfg.DefaultGearCostPerPurchase;

                GUILayout.BeginHorizontal("box");
                GUILayout.BeginVertical();
                GUILayout.Label($"<b>{entry.displayName}</b>  (Act {entry.actIndex})");
                string status = unlocked
                    ? "Status: UNLOCKED"
                    : (prereqMet ? $"Status: Ready to Unlock ({cost} Gear)" : $"Status: Locked — Complete Act {entry.requiredCompletedAct} first");
                GUILayout.Label(status);
                GUILayout.EndVertical();

                GUILayout.FlexibleSpace();
                GUI.enabled = !unlocked && prereqMet && avail >= cost;
                string btnLbl = unlocked ? "Unlocked" : (prereqMet ? $"Unlock ({cost}G)" : $"Act {entry.requiredCompletedAct} Req.");
                if (GUILayout.Button(btnLbl, GUILayout.Width(130f), GUILayout.Height(36f)))
                {
                    PurchaseTowerUnlock(entry.towerId);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                GUILayout.Space(4f);
            }
        }

        private void DrawTowerMasteryTab(GearProgressionConfig cfg, int avail)
        {
            GUILayout.Label("<i>Sequential Mastery (Tier 1 -> Tier 2) unlocks tower skill access without altering base combat stats.</i>");
            GUILayout.Space(4f);

            var towers = cfg.TowerEntries;
            if (towers == null) return;

            int maxTier = cfg.MaxMasteryTierPerTower;
            int cost = cfg.DefaultGearCostPerPurchase;

            for (int i = 0; i < towers.Count; i++)
            {
                TowerUnlockProgressionEntry entry = towers[i];
                bool unlocked = GearProgressionService.IsTowerUnlocked(entry.towerId) ||
                                GearProgressionService.BypassActPrerequisitesForTesting ||
                                cfg.BypassActPrerequisitesForTesting;
                int tier = GearProgressionService.GetTowerMasteryTier(entry.towerId);
                bool maxed = tier >= maxTier;

                GUILayout.BeginHorizontal("box");
                GUILayout.BeginVertical();
                GUILayout.Label($"<b>{entry.displayName}</b>  (Act {entry.actIndex}) — Mastery Tier {tier}/{maxTier}");
                string detail = !unlocked
                    ? "Unlock this tower first to purchase Mastery."
                    : (maxed ? "All Mastery Skill Tiers Unlocked." : $"Next: Mastery Tier {tier + 1} ({cost} Gear)");
                GUILayout.Label(detail);
                GUILayout.EndVertical();

                GUILayout.FlexibleSpace();
                GUI.enabled = unlocked && !maxed && avail >= cost;
                string btnLbl = !unlocked ? "Locked" : (maxed ? "MAXED" : $"Tier {tier + 1} ({cost}G)");
                if (GUILayout.Button(btnLbl, GUILayout.Width(120f), GUILayout.Height(36f)))
                {
                    PurchaseTowerMastery(entry.towerId);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                GUILayout.Space(3f);
            }
        }

        private static void DrawStatUpgradeRow(string title, string detail, bool isMaxed, bool canAfford, int cost, Action onBuy)
        {
            GUILayout.BeginHorizontal("box");
            GUILayout.BeginVertical();
            GUILayout.Label($"<b>{title}</b>");
            GUILayout.Label(detail);
            GUILayout.EndVertical();

            GUILayout.FlexibleSpace();
            GUI.enabled = !isMaxed && canAfford;
            string btnLbl = isMaxed ? "MAXED" : $"Upgrade ({cost}G)";
            if (GUILayout.Button(btnLbl, GUILayout.Width(130f), GUILayout.Height(36f)))
            {
                onBuy?.Invoke();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
        }
    }
}
