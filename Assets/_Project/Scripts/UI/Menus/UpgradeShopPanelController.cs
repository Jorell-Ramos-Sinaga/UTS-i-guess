using System;
using UnityEngine;
using UnityEngine.UI;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// uGUI Upgrade Progression panel built with sliced sprites from ui_sheet.png, ui_sheet_2.png,
    /// and map_ui.png. Delegates purchases to GearUpgradeShopController / GearProgressionService
    /// across Core Stats (Max HP Base, Starting Coins, Global Starting Range), Tower Unlocks,
    /// and Tower Mastery.
    /// </summary>
    public class UpgradeShopPanelController : MonoBehaviour
    {
        [Serializable]
        public struct UpgradeRowBinding
        {
            public GameObject rowRoot;
            public Image iconImage;
            public Text titleText;
            public Text detailText;
            public Button buyButton;
            public Text buyButtonLabel;
            public Image statusCheckIcon;
        }

        [Header("Header, Gear Counter & Feedback")]
        [SerializeField] private Text headerText;
        [SerializeField] private Text gearCounterText;
        [SerializeField] private Text feedbackText;

        [Header("Category Tabs")]
        [SerializeField] private Button coreStatsTabButton;
        [SerializeField] private Text coreStatsTabLabel;
        [SerializeField] private Button towerUnlocksTabButton;
        [SerializeField] private Text towerUnlocksTabLabel;
        [SerializeField] private Button towerMasteryTabButton;
        [SerializeField] private Text towerMasteryTabLabel;

        [Header("Reusable Upgrade Rows (up to 9)")]
        [SerializeField] private UpgradeRowBinding[] rows = new UpgradeRowBinding[9];

        [Header("Footer")]
        [SerializeField] private Button backButton;
        [SerializeField] private Text backButtonLabel;

        [Header("Icons (from ui_sheet & map_ui)")]
        [SerializeField] private Sprite hpIconSprite;
        [SerializeField] private Sprite coinsIconSprite;
        [SerializeField] private Sprite rangeIconSprite;
        [SerializeField] private Sprite towerIconSprite;
        [SerializeField] private Sprite masteryIconSprite;
        [SerializeField] private Sprite checkCrestSprite;

        private MainMenuUIController ownerMenu;
        private GearShopTab activeTab = GearShopTab.CoreStats;
        private readonly Action[] rowActions = new Action[9];

        public GearShopTab ActiveTab => activeTab;

        public void BindOwner(MainMenuUIController menu)
        {
            ownerMenu = menu;
        }

        private void Awake()
        {
            WireListeners();
        }

        private void OnEnable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshShopUi;
            GameSettingsService.OnSettingsChanged += RefreshShopUi;
            RefreshShopUi();
        }

        private void OnDisable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshShopUi;
        }

        private void WireListeners()
        {
            if (coreStatsTabButton != null)
            {
                coreStatsTabButton.onClick.RemoveAllListeners();
                coreStatsTabButton.onClick.AddListener(() => SelectTab(GearShopTab.CoreStats));
            }

            if (towerUnlocksTabButton != null)
            {
                towerUnlocksTabButton.onClick.RemoveAllListeners();
                towerUnlocksTabButton.onClick.AddListener(() => SelectTab(GearShopTab.TowerUnlocks));
            }

            if (towerMasteryTabButton != null)
            {
                towerMasteryTabButton.onClick.RemoveAllListeners();
                towerMasteryTabButton.onClick.AddListener(() => SelectTab(GearShopTab.TowerMastery));
            }

            if (rows != null)
            {
                for (int i = 0; i < rows.Length && i < rowActions.Length; i++)
                {
                    int idx = i;
                    if (rows[idx].buyButton != null)
                    {
                        rows[idx].buyButton.onClick.RemoveAllListeners();
                        rows[idx].buyButton.onClick.AddListener(() =>
                        {
                            rowActions[idx]?.Invoke();
                            RefreshShopUi();
                        });
                    }
                }
            }

            if (backButton != null)
            {
                backButton.onClick.RemoveAllListeners();
                backButton.onClick.AddListener(() =>
                {
                    if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
                    if (ownerMenu != null) ownerMenu.CloseUpgradeShop();
                });
            }
        }

        public void SelectTab(GearShopTab tab)
        {
            activeTab = tab;
            if (ownerMenu != null && ownerMenu.UpgradeShop != null)
            {
                ownerMenu.UpgradeShop.SelectTab(tab);
            }
            RefreshShopUi();
        }

        public void RefreshShopUi()
        {
            if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
            GearUpgradeShopController shop = ownerMenu != null ? ownerMenu.UpgradeShop : null;
            if (!GearProgressionService.HasActiveSlot) GearProgressionService.SelectSlot(0);

            if (headerText != null) headerText.text = GameSettingsService.GetLocalized("UPGRADE PROGRESSION", "PROGRESI UPGRADE");
            if (coreStatsTabLabel != null) coreStatsTabLabel.text = GameSettingsService.GetLocalized("CORE STATS", "STAT DASAR");
            if (towerUnlocksTabLabel != null) towerUnlocksTabLabel.text = GameSettingsService.GetLocalized("TOWER UNLOCKS", "BUKA MENARA");
            if (towerMasteryTabLabel != null) towerMasteryTabLabel.text = GameSettingsService.GetLocalized("TOWER MASTERY", "MASTERY MENARA");
            if (backButtonLabel != null) backButtonLabel.text = GameSettingsService.GetLocalized("BACK", "KEMBALI");

            if (gearCounterText != null)
            {
                gearCounterText.text = $"{GearProgressionService.AvailableGear}";
            }

            if (feedbackText != null)
            {
                string fb = shop != null ? shop.LastFeedbackMessage : string.Empty;
                feedbackText.text = !string.IsNullOrEmpty(fb)
                    ? fb
                    : GameSettingsService.GetLocalized("Spend Gear (1 Gear per step) for permanent upgrades", "Gunakan Gear (1 Gear per tahap) untuk upgrade permanen");
            }

            HideAllRows();
            if (rows == null || rows.Length == 0) return;

            GearProgressionConfig cfg = GearProgressionService.Config;
            int availGear = GearProgressionService.AvailableGear;

            if (activeTab == GearShopTab.CoreStats)
            {
                // Row 0 (Item 1 — swapped with 3): Global Starting Range
                int rngTier = GearProgressionService.GlobalRangeTier;
                int rngMax = cfg.GlobalRangeMaxTier;
                bool rngMaxed = rngTier >= rngMax;
                SetRow(0, rangeIconSprite,
                    GameSettingsService.GetLocalized("Global Starting Range", "Jangkauan Awal Global"),
                    $"Tier {rngTier}/{rngMax}  •  +{GearProgressionService.GetGlobalRangeBonusPercent():0}%",
                    rngMaxed, availGear > 0 && !rngMaxed,
                    () => shop?.PurchaseGlobalRange());

                // Row 1 (Item 2): Starting Coins
                int coinTier = GearProgressionService.StartingCoinsTier;
                int coinMax = cfg.StartingCoinsMaxTier;
                bool coinMaxed = coinTier >= coinMax;
                SetRow(1, coinsIconSprite,
                    GameSettingsService.GetLocalized("Starting Coins", "Koin Awal"),
                    $"Tier {coinTier}/{coinMax}  •  {GearProgressionService.GetConfiguredStartingCoins()} Coins",
                    coinMaxed, availGear > 0 && !coinMaxed,
                    () => shop?.PurchaseStartingCoins());

                // Row 2 (Item 3 — swapped with 1): Max HP Base
                int hpTier = GearProgressionService.MaxHpBaseTier;
                int hpMax = cfg.MaxHpBaseMaxTier;
                bool hpMaxed = hpTier >= hpMax;
                SetRow(2, hpIconSprite,
                    GameSettingsService.GetLocalized("Max HP Base", "HP Maks Markas"),
                    $"Tier {hpTier}/{hpMax}  •  {GearProgressionService.GetConfiguredMaxHpBase()} HP",
                    hpMaxed, availGear > 0 && !hpMaxed,
                    () => shop?.PurchaseMaxHpBase());
            }
            else if (activeTab == GearShopTab.TowerUnlocks)
            {
                var towers = cfg.TowerEntries;
                if (towers == null) return;
                int rowIdx = 0;
                for (int i = 0; i < towers.Count && rowIdx < rows.Length; i++)
                {
                    var t = towers[i];
                    if (t.unlockedByDefault) continue;
                    bool unlocked = GearProgressionService.IsTowerUnlocked(t.towerId);
                    bool actMet = GearProgressionService.BypassActPrerequisitesForTesting ||
                                  cfg.BypassActPrerequisitesForTesting ||
                                  t.requiredCompletedAct <= 0 ||
                                  GearProgressionService.IsActCompleted(t.requiredCompletedAct);
                    string reqText = unlocked
                        ? GameSettingsService.GetLocalized("Unlocked", "Terbuka")
                        : (actMet
                            ? GameSettingsService.GetLocalized($"Act {t.actIndex} Tower • Ready (1 Gear)", $"Menara Act {t.actIndex} • Siap (1 Gear)")
                            : GameSettingsService.GetLocalized($"Requires Act {t.requiredCompletedAct} Clear", $"Perlu Selesai Act {t.requiredCompletedAct}"));
                    string tid = t.towerId;
                    SetRow(rowIdx, towerIconSprite, t.displayName, reqText, unlocked, !unlocked && actMet && availGear > 0, () => shop?.PurchaseTowerUnlock(tid));
                    rowIdx++;
                }
            }
            else if (activeTab == GearShopTab.TowerMastery)
            {
                var towers = cfg.TowerEntries;
                if (towers == null) return;
                for (int i = 0; i < towers.Count && i < rows.Length; i++)
                {
                    var t = towers[i];
                    bool unlocked = GearProgressionService.IsTowerUnlocked(t.towerId);
                    int tier = GearProgressionService.GetTowerMasteryTier(t.towerId);
                    bool maxed = tier >= cfg.MaxMasteryTierPerTower;
                    string detail = !unlocked
                        ? GameSettingsService.GetLocalized("Unlock Tower First", "Buka Menara Dulu")
                        : $"Mastery Tier {tier}/{cfg.MaxMasteryTierPerTower}";
                    string tid = t.towerId;
                    SetRow(i, masteryIconSprite, t.displayName, detail, maxed, unlocked && !maxed && availGear > 0, () => shop?.PurchaseTowerMastery(tid));
                }
            }
        }

        private void HideAllRows()
        {
            if (rows == null) return;
            for (int i = 0; i < rows.Length; i++)
            {
                rowActions[i] = null;
                if (rows[i].rowRoot != null) rows[i].rowRoot.SetActive(false);
            }
        }

        private void SetRow(int index, Sprite icon, string title, string detail, bool isMaxed, bool canBuy, Action onBuy)
        {
            if (rows == null || index < 0 || index >= rows.Length) return;
            var r = rows[index];
            if (r.rowRoot != null) r.rowRoot.SetActive(true);
            if (r.iconImage != null && icon != null) r.iconImage.sprite = icon;
            if (r.titleText != null) r.titleText.text = title;
            if (r.detailText != null) r.detailText.text = detail;
            if (r.buyButton != null)
            {
                r.buyButton.gameObject.SetActive(!isMaxed);
                r.buyButton.interactable = canBuy;
            }
            if (r.buyButtonLabel != null)
            {
                r.buyButtonLabel.text = GameSettingsService.GetLocalized("UPGRADE (1)", "UPGRADE (1)");
            }
            if (r.statusCheckIcon != null)
            {
                r.statusCheckIcon.gameObject.SetActive(isMaxed);
                if (isMaxed && checkCrestSprite != null) r.statusCheckIcon.sprite = checkCrestSprite;
            }
            rowActions[index] = onBuy;
        }
    }
}
