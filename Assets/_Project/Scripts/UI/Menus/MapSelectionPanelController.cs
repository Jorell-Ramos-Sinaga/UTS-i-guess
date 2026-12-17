using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Progression;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// uGUI Scrollable World Map Selection panel powered by map_select.png and pixel-sliced sprites
    /// from map_ui.png. Displays 9 campaign levels ("Level 1".."Level 9") with single non-doubled stars,
    /// 4 Endless Mode portals ("Endless 1".."Endless 4"), Upgrade Shop access, concise slide prompt,
    /// Menu popup (Resume / Options / Main Menu), and case-insensitive "unlock" cheat keyword.
    /// </summary>
    public class MapSelectionPanelController : MonoBehaviour
    {
        [Serializable]
        public struct CampaignNodeBinding
        {
            public string levelId;
            public int levelNumber;
            public bool isBossLevel;
            public Button button;
            public Image medallionImage;
            public Text numberText;
            public Text labelText;
            public Image[] starImages;
        }

        [Serializable]
        public struct EndlessNodeBinding
        {
            public EndlessModeId modeId;
            public Button button;
            public Image medallionImage;
            public Text labelText;
        }

        [Header("Scrollable World Map")]
        [SerializeField] private ScrollRect mapScrollRect;
        [SerializeField] private Button scrollLeftButton;
        [SerializeField] private Button scrollRightButton;
        [SerializeField] [Range(0.05f, 0.5f)] private float scrollButtonStep = 0.28f;

        [Header("Top Bar: Menu, Counters & Upgrade Shop")]
        [SerializeField] private Button menuButton;
        [SerializeField] private Text menuButtonLabel;
        [SerializeField] private Text totalStarsText;
        [SerializeField] private Text availableGearText;
        [SerializeField] private Button upgradeShopButton;
        [SerializeField] private Text upgradeShopLabel;

        [Header("Bottom Slide Prompt")]
        [SerializeField] private Text statusFeedbackText;

        [Header("Map Menu Popup (Resume / Options / Main Menu)")]
        [SerializeField] private GameObject mapMenuPopup;
        [SerializeField] private Button popupResumeButton;
        [SerializeField] private Text popupResumeLabel;
        [SerializeField] private Button popupOptionsButton;
        [SerializeField] private Text popupOptionsLabel;
        [SerializeField] private Button popupMainMenuButton;
        [SerializeField] private Text popupMainMenuLabel;

        [Header("Sprites (from map_ui.png)")]
        [SerializeField] private Sprite nodeLockedSprite;
        [SerializeField] private Sprite nodeUnlockedSprite;
        [SerializeField] private Sprite nodeCompletedLaurelSprite;
        [SerializeField] private Sprite nodeBossDragonSprite;
        [SerializeField] private Sprite nodeEndlessPortalSprite;
        [SerializeField] private Sprite starEmptySprite;
        [SerializeField] private Sprite starFilledSprite;

        [Header("Campaign & Endless Node Bindings")]
        [SerializeField] private CampaignNodeBinding[] campaignNodes = new CampaignNodeBinding[9];
        [SerializeField] private EndlessNodeBinding[] endlessNodes = new EndlessNodeBinding[4];

        private MainMenuUIController ownerMenu;
        private float targetScrollNormalizedX = -1f;
        private string cheatBuffer = string.Empty;
        private string transientFeedback = string.Empty;
        private float transientFeedbackTimer;

        public ScrollRect MapScrollRect => mapScrollRect;
        public int CampaignNodeCount => campaignNodes != null ? campaignNodes.Length : 0;
        public int EndlessNodeCount => endlessNodes != null ? endlessNodes.Length : 0;
        public float HorizontalNormalizedPosition => mapScrollRect != null ? mapScrollRect.horizontalNormalizedPosition : 0f;
        public bool IsMapMenuPopupOpen => mapMenuPopup != null && mapMenuPopup.activeSelf;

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
            cheatBuffer = string.Empty;
            transientFeedback = string.Empty;
            transientFeedbackTimer = 0f;
            if (mapMenuPopup != null) mapMenuPopup.SetActive(false);

            GameSettingsService.OnSettingsChanged -= RefreshMapUi;
            GameSettingsService.OnSettingsChanged += RefreshMapUi;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                Keyboard.current.onTextInput -= OnKeyboardTextInput;
                Keyboard.current.onTextInput += OnKeyboardTextInput;
            }
#endif
            RefreshMapUi();
        }

        private void OnDisable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshMapUi;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                Keyboard.current.onTextInput -= OnKeyboardTextInput;
            }
#endif
            targetScrollNormalizedX = -1f;
            if (mapMenuPopup != null) mapMenuPopup.SetActive(false);
        }

        private void Update()
        {
            if (mapScrollRect != null && targetScrollNormalizedX >= 0f)
            {
                float cur = mapScrollRect.horizontalNormalizedPosition;
                float next = Mathf.MoveTowards(cur, targetScrollNormalizedX, Time.unscaledDeltaTime * 2.8f);
                mapScrollRect.horizontalNormalizedPosition = next;
                if (Mathf.Abs(next - targetScrollNormalizedX) < 0.002f)
                {
                    mapScrollRect.horizontalNormalizedPosition = targetScrollNormalizedX;
                    targetScrollNormalizedX = -1f;
                }
            }

            if (transientFeedbackTimer > 0f)
            {
                transientFeedbackTimer -= Time.unscaledDeltaTime;
                if (transientFeedbackTimer <= 0f)
                {
                    transientFeedback = string.Empty;
                    RefreshStatusFeedback();
                }
            }

#if !ENABLE_INPUT_SYSTEM
            if (!string.IsNullOrEmpty(Input.inputString))
            {
                ProcessCheatInput(Input.inputString);
            }
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private void OnKeyboardTextInput(char c)
        {
            if (!gameObject.activeInHierarchy) return;
            ProcessCheatInput(c.ToString());
        }
#endif

        /// <summary>
        /// Feeds typed characters into the rolling case-insensitive cheat buffer.
        /// Typing "unlock" (any casing) unlocks all levels with 2 stars and grants matching Gear.
        /// </summary>
        public bool ProcessCheatInput(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (char.IsLetter(ch))
                {
                    cheatBuffer += char.ToLowerInvariant(ch);
                    if (cheatBuffer.Length > 16)
                    {
                        cheatBuffer = cheatBuffer.Substring(cheatBuffer.Length - 16);
                    }
                    if (cheatBuffer.EndsWith("unlock", StringComparison.Ordinal))
                    {
                        cheatBuffer = string.Empty;
                        TriggerUnlockAllCheat();
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Unlocks all campaign levels with 2 stars each and grants corresponding non-repeating Gear.
        /// </summary>
        public void TriggerUnlockAllCheat()
        {
            if (!GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SelectSlot(0);
            }

            GearProgressionConfig cfg = GearProgressionService.Config;
            int newlyClaimedTotal = 0;
            if (cfg != null && cfg.CampaignLevels != null)
            {
                for (int i = 0; i < cfg.CampaignLevels.Count; i++)
                {
                    // Final Base HP = 15 (>= 10 and < 20) awards 2 stars and +2 non-repeating Gear per level
                    LevelVictoryRewardResult res = GearProgressionService.RecordLevelVictory(cfg.CampaignLevels[i].levelId, 15);
                    newlyClaimedTotal += res.NewlyClaimedGear;
                }
            }

            GearProgressionService.SaveActiveSlot();
            transientFeedback = GameSettingsService.GetLocalized(
                $"Cheat activated: All levels unlocked (2★ each, +{newlyClaimedTotal} Gear)",
                $"Cheat aktif: Semua level terbuka (2★ tiap level, +{newlyClaimedTotal} Gear)"
            );
            transientFeedbackTimer = 4.5f;
            RefreshMapUi();
        }

        private void WireListeners()
        {
            if (menuButton != null)
            {
                menuButton.onClick.RemoveAllListeners();
                menuButton.onClick.AddListener(ToggleMapMenuPopup);
            }

            if (popupResumeButton != null)
            {
                popupResumeButton.onClick.RemoveAllListeners();
                popupResumeButton.onClick.AddListener(CloseMapMenuPopup);
            }

            if (popupOptionsButton != null)
            {
                popupOptionsButton.onClick.RemoveAllListeners();
                popupOptionsButton.onClick.AddListener(() =>
                {
                    CloseMapMenuPopup();
                    EnsureOwner();
                    if (ownerMenu != null) ownerMenu.ShowSettingsFromMapSelection();
                });
            }

            if (popupMainMenuButton != null)
            {
                popupMainMenuButton.onClick.RemoveAllListeners();
                popupMainMenuButton.onClick.AddListener(() =>
                {
                    CloseMapMenuPopup();
                    EnsureOwner();
                    if (ownerMenu != null) ownerMenu.ShowMainMenu();
                });
            }

            if (upgradeShopButton != null)
            {
                upgradeShopButton.onClick.RemoveAllListeners();
                upgradeShopButton.onClick.AddListener(() =>
                {
                    CloseMapMenuPopup();
                    EnsureOwner();
                    if (ownerMenu != null) ownerMenu.OpenUpgradeShop();
                });
            }

            if (scrollLeftButton != null)
            {
                scrollLeftButton.onClick.RemoveAllListeners();
                scrollLeftButton.onClick.AddListener(() => ScrollBy(-scrollButtonStep));
            }

            if (scrollRightButton != null)
            {
                scrollRightButton.onClick.RemoveAllListeners();
                scrollRightButton.onClick.AddListener(() => ScrollBy(scrollButtonStep));
            }

            if (campaignNodes != null)
            {
                for (int i = 0; i < campaignNodes.Length; i++)
                {
                    int idx = i;
                    if (campaignNodes[idx].button != null)
                    {
                        campaignNodes[idx].button.onClick.RemoveAllListeners();
                        campaignNodes[idx].button.onClick.AddListener(() => OnCampaignNodeClicked(idx));
                    }
                }
            }

            if (endlessNodes != null)
            {
                for (int i = 0; i < endlessNodes.Length; i++)
                {
                    int idx = i;
                    if (endlessNodes[idx].button != null)
                    {
                        endlessNodes[idx].button.onClick.RemoveAllListeners();
                        endlessNodes[idx].button.onClick.AddListener(() => OnEndlessNodeClicked(idx));
                    }
                }
            }
        }

        public void OpenMapMenuPopup()
        {
            if (mapMenuPopup != null) mapMenuPopup.SetActive(true);
        }

        public void CloseMapMenuPopup()
        {
            if (mapMenuPopup != null) mapMenuPopup.SetActive(false);
        }

        public void ToggleMapMenuPopup()
        {
            if (mapMenuPopup != null) mapMenuPopup.SetActive(!mapMenuPopup.activeSelf);
        }

        public void ScrollBy(float deltaNormalized)
        {
            if (mapScrollRect == null) return;
            float baseX = targetScrollNormalizedX >= 0f ? targetScrollNormalizedX : mapScrollRect.horizontalNormalizedPosition;
            targetScrollNormalizedX = Mathf.Clamp01(baseX + deltaNormalized);
            mapScrollRect.horizontalNormalizedPosition = Mathf.Clamp01(mapScrollRect.horizontalNormalizedPosition + deltaNormalized * 0.25f);
        }

        public void ScrollToNormalized(float normalizedX, bool immediate = false)
        {
            if (mapScrollRect == null) return;
            float clamped = Mathf.Clamp01(normalizedX);
            if (immediate)
            {
                targetScrollNormalizedX = -1f;
                mapScrollRect.horizontalNormalizedPosition = clamped;
            }
            else
            {
                targetScrollNormalizedX = clamped;
            }
        }

        public void ScrollToAct(int actIndex, bool immediate = false)
        {
            float target = actIndex <= 1 ? 0f : (actIndex == 2 ? 0.45f : 0.86f);
            ScrollToNormalized(target, immediate);
        }

        private void OnCampaignNodeClicked(int index)
        {
            EnsureOwner();
            if (ownerMenu == null || campaignNodes == null || index < 0 || index >= campaignNodes.Length) return;
            CampaignNodeBinding binding = campaignNodes[index];
            string targetId = binding.levelId;
            if (TryFindState(ownerMenu.GetCampaignLevelNodes(), binding.levelId, binding.levelNumber, out CampaignLevelNodeState state))
            {
                targetId = state.LevelId;
            }
            bool launched = ownerMenu.TryClickLevelButton(targetId);
            if (!launched && !string.IsNullOrEmpty(ownerMenu.LastMapSelectionFeedback))
            {
                transientFeedback = ownerMenu.LastMapSelectionFeedback;
                transientFeedbackTimer = 3.5f;
            }
            RefreshStatusFeedback();
        }

        private void OnEndlessNodeClicked(int index)
        {
            EnsureOwner();
            if (ownerMenu == null || endlessNodes == null || index < 0 || index >= endlessNodes.Length) return;
            EndlessModeId modeId = endlessNodes[index].modeId;
            bool launched = ownerMenu.TryLaunchEndlessMode(modeId);
            if (!launched && !string.IsNullOrEmpty(ownerMenu.LastMapSelectionFeedback))
            {
                transientFeedback = ownerMenu.LastMapSelectionFeedback;
                transientFeedbackTimer = 3.5f;
            }
            RefreshStatusFeedback();
        }

        public void RefreshMapUi()
        {
            EnsureOwner();
            if (!GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SelectSlot(0);
            }

            if (menuButtonLabel != null) menuButtonLabel.text = GameSettingsService.GetLocalized("MENU", "MENU");
            if (upgradeShopLabel != null) upgradeShopLabel.text = GameSettingsService.GetLocalized("UPGRADES", "UPGRADE");
            if (popupResumeLabel != null) popupResumeLabel.text = GameSettingsService.GetLocalized("RESUME", "LANJUTKAN");
            if (popupOptionsLabel != null) popupOptionsLabel.text = GameSettingsService.GetLocalized("OPTIONS", "PENGATURAN");
            if (popupMainMenuLabel != null) popupMainMenuLabel.text = GameSettingsService.GetLocalized("MAIN MENU", "MENU UTAMA");

            int totalStars = GearProgressionService.ActiveSlot != null ? GearProgressionService.ActiveSlot.GetTotalStarsEarned() : 0;
            if (totalStarsText != null) totalStarsText.text = $"{totalStars} / 27";
            if (availableGearText != null) availableGearText.text = $"{GearProgressionService.AvailableGear}";

            List<CampaignLevelNodeState> levelStates = ownerMenu != null
                ? ownerMenu.GetCampaignLevelNodes()
                : CampaignMapSelectionBuilder.BuildLevelNodes(false);

            if (campaignNodes != null)
            {
                for (int i = 0; i < campaignNodes.Length; i++)
                {
                    CampaignNodeBinding binding = campaignNodes[i];
                    bool found = TryFindState(levelStates, binding.levelId, binding.levelNumber, out CampaignLevelNodeState state);

                    bool unlocked = found && state.IsUnlocked;
                    int stars = found ? Mathf.Clamp(state.EarnedStars, 0, 3) : 0;

                    if (binding.medallionImage != null)
                    {
                        if (!unlocked)
                        {
                            binding.medallionImage.sprite = nodeLockedSprite;
                        }
                        else if (binding.isBossLevel && nodeBossDragonSprite != null)
                        {
                            binding.medallionImage.sprite = nodeBossDragonSprite;
                        }
                        else if (stars >= 3 && nodeCompletedLaurelSprite != null)
                        {
                            binding.medallionImage.sprite = nodeCompletedLaurelSprite;
                        }
                        else
                        {
                            binding.medallionImage.sprite = nodeUnlockedSprite;
                        }
                        binding.medallionImage.color = unlocked ? Color.white : new Color(0.82f, 0.84f, 0.90f, 0.96f);
                    }

                    if (binding.numberText != null)
                    {
                        binding.numberText.text = unlocked ? binding.levelNumber.ToString() : string.Empty;
                    }

                    // Clean, concise label: "Level 1".."Level 9"
                    if (binding.labelText != null)
                    {
                        binding.labelText.text = $"Level {binding.levelNumber}";
                    }

                    // Single non-doubled star display: light up only earned golden stars over the medallion's 3 sockets
                    if (binding.starImages != null)
                    {
                        for (int s = 0; s < binding.starImages.Length; s++)
                        {
                            if (binding.starImages[s] == null) continue;
                            bool showFilledStar = unlocked && s < stars;
                            binding.starImages[s].gameObject.SetActive(showFilledStar);
                            if (showFilledStar && starFilledSprite != null)
                            {
                                binding.starImages[s].sprite = starFilledSprite;
                            }
                        }
                    }
                }
            }

            List<EndlessModeNodeState> endlessStates = ownerMenu != null
                ? ownerMenu.GetEndlessModeNodes()
                : CampaignMapSelectionBuilder.BuildEndlessModeNodes();

            if (endlessNodes != null)
            {
                for (int i = 0; i < endlessNodes.Length; i++)
                {
                    EndlessNodeBinding binding = endlessNodes[i];
                    bool found = TryFindEndlessState(endlessStates, binding.modeId, out EndlessModeNodeState state);
                    bool unlocked = found && state.IsUnlocked;

                    if (binding.medallionImage != null)
                    {
                        binding.medallionImage.sprite = unlocked && nodeEndlessPortalSprite != null
                            ? nodeEndlessPortalSprite
                            : nodeLockedSprite;
                        binding.medallionImage.color = unlocked ? Color.white : new Color(0.76f, 0.80f, 0.88f, 0.94f);
                    }

                    // Clean, concise label: "Endless 1".."Endless 4"
                    if (binding.labelText != null)
                    {
                        binding.labelText.text = $"Endless {(int)binding.modeId}";
                    }
                }
            }

            RefreshStatusFeedback();
        }

        private void RefreshStatusFeedback()
        {
            if (statusFeedbackText == null) return;
            if (!string.IsNullOrEmpty(transientFeedback))
            {
                statusFeedbackText.text = transientFeedback;
            }
            else
            {
                statusFeedbackText.text = GameSettingsService.GetLocalized("Slide to explore", "Geser untuk menjelajah");
            }
        }

        private void EnsureOwner()
        {
            if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
        }

        private static bool TryFindState(List<CampaignLevelNodeState> states, string levelId, int levelNum, out CampaignLevelNodeState result)
        {
            result = default;
            if (states == null) return false;
            for (int i = 0; i < states.Count; i++)
            {
                if (!string.IsNullOrEmpty(levelId) && string.Equals(states[i].LevelId, levelId, StringComparison.OrdinalIgnoreCase))
                {
                    result = states[i];
                    return true;
                }
                if (states[i].LevelNumber == levelNum)
                {
                    result = states[i];
                    return true;
                }
            }
            return false;
        }

        private static bool TryFindEndlessState(List<EndlessModeNodeState> states, EndlessModeId id, out EndlessModeNodeState result)
        {
            result = default;
            if (states == null) return false;
            for (int i = 0; i < states.Count; i++)
            {
                if (states[i].ModeId == id)
                {
                    result = states[i];
                    return true;
                }
            }
            return false;
        }
    }
}
