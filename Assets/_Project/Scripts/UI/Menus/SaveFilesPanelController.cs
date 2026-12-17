using UnityEngine;
using UnityEngine.UI;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// uGUI Save Files panel controller built with sprites from ui_sheet.png & ui_sheet_2.png.
    /// - Load Game: hides/disables delete controls so players cannot accidentally delete saves while loading.
    /// - New Game: prompts for explicit overwrite confirmation before overwriting an occupied save slot.
    /// - Continue: handled directly by MainMenuUIController jumping to the latest saved slot (or usable here as fallback).
    /// </summary>
    public class SaveFilesPanelController : MonoBehaviour
    {
        [Header("Header & Footer")]
        [SerializeField] private Text headerText;
        [SerializeField] private Button backButton;
        [SerializeField] private Text backButtonLabel;

        [Header("3 Save Slot Cards")]
        [SerializeField] private Text[] slotTitleTexts = new Text[3];
        [SerializeField] private Text[] slotSummaryTexts = new Text[3];
        [SerializeField] private Button[] slotActionButtons = new Button[3];
        [SerializeField] private Text[] slotActionLabels = new Text[3];
        [SerializeField] private Button[] slotDeleteButtons = new Button[3];
        [SerializeField] private GameObject[] slotConfirmGroups = new GameObject[3];
        [SerializeField] private Button[] slotConfirmYesButtons = new Button[3];
        [SerializeField] private Button[] slotConfirmNoButtons = new Button[3];

        [Header("New Game Overwrite Confirmation Modal")]
        [SerializeField] private GameObject overwriteConfirmModal;
        [SerializeField] private Text overwriteConfirmTitleText;
        [SerializeField] private Text overwriteConfirmMessageText;
        [SerializeField] private Button overwriteConfirmYesButton;
        [SerializeField] private Text overwriteConfirmYesLabel;
        [SerializeField] private Button overwriteConfirmNoButton;
        [SerializeField] private Text overwriteConfirmNoLabel;

        private MainMenuUIController ownerMenu;
        private SaveFilesPanelMode currentMode = SaveFilesPanelMode.Continue;
        private int highlightedSlotIndex = 0;
        private int pendingDeleteSlotIndex = -1;
        private int pendingOverwriteSlotIndex = -1;

        public SaveFilesPanelMode CurrentMode => currentMode;
        public int HighlightedSlotIndex => highlightedSlotIndex;
        public int PendingDeleteSlotIndex => pendingDeleteSlotIndex;
        public int PendingOverwriteSlotIndex => pendingOverwriteSlotIndex;
        public bool IsOverwriteConfirmOpen => overwriteConfirmModal != null && overwriteConfirmModal.activeSelf;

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
            GameSettingsService.OnSettingsChanged -= RefreshSlotsUi;
            GameSettingsService.OnSettingsChanged += RefreshSlotsUi;
            RefreshSlotsUi();
        }

        private void OnDisable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshSlotsUi;
            pendingDeleteSlotIndex = -1;
            pendingOverwriteSlotIndex = -1;
            if (overwriteConfirmModal != null) overwriteConfirmModal.SetActive(false);
        }

        public void OpenWithMode(SaveFilesPanelMode mode, int recentSlotIndex)
        {
            currentMode = mode;
            highlightedSlotIndex = Mathf.Clamp(recentSlotIndex, 0, ProgressionSaveStorage.SlotCount - 1);
            pendingDeleteSlotIndex = -1;
            pendingOverwriteSlotIndex = -1;
            if (overwriteConfirmModal != null) overwriteConfirmModal.SetActive(false);
            RefreshSlotsUi();
        }

        private void WireListeners()
        {
            for (int i = 0; i < 3; i++)
            {
                int slotIdx = i;
                if (slotActionButtons != null && i < slotActionButtons.Length && slotActionButtons[i] != null)
                {
                    slotActionButtons[i].onClick.RemoveAllListeners();
                    slotActionButtons[i].onClick.AddListener(() => OnSlotActionClicked(slotIdx));
                }

                if (slotDeleteButtons != null && i < slotDeleteButtons.Length && slotDeleteButtons[i] != null)
                {
                    slotDeleteButtons[i].onClick.RemoveAllListeners();
                    slotDeleteButtons[i].onClick.AddListener(() =>
                    {
                        if (currentMode == SaveFilesPanelMode.LoadGame) return;
                        pendingDeleteSlotIndex = slotIdx;
                        RefreshSlotsUi();
                    });
                }

                if (slotConfirmYesButtons != null && i < slotConfirmYesButtons.Length && slotConfirmYesButtons[i] != null)
                {
                    slotConfirmYesButtons[i].onClick.RemoveAllListeners();
                    slotConfirmYesButtons[i].onClick.AddListener(() =>
                    {
                        if (currentMode == SaveFilesPanelMode.LoadGame) return;
                        GearProgressionService.ResetSlot(slotIdx);
                        pendingDeleteSlotIndex = -1;
                        RefreshSlotsUi();
                    });
                }

                if (slotConfirmNoButtons != null && i < slotConfirmNoButtons.Length && slotConfirmNoButtons[i] != null)
                {
                    slotConfirmNoButtons[i].onClick.RemoveAllListeners();
                    slotConfirmNoButtons[i].onClick.AddListener(() =>
                    {
                        pendingDeleteSlotIndex = -1;
                        RefreshSlotsUi();
                    });
                }
            }

            if (overwriteConfirmYesButton != null)
            {
                overwriteConfirmYesButton.onClick.RemoveAllListeners();
                overwriteConfirmYesButton.onClick.AddListener(ConfirmPendingOverwrite);
            }

            if (overwriteConfirmNoButton != null)
            {
                overwriteConfirmNoButton.onClick.RemoveAllListeners();
                overwriteConfirmNoButton.onClick.AddListener(CancelPendingOverwrite);
            }

            if (backButton != null)
            {
                backButton.onClick.RemoveAllListeners();
                backButton.onClick.AddListener(() =>
                {
                    pendingDeleteSlotIndex = -1;
                    pendingOverwriteSlotIndex = -1;
                    if (overwriteConfirmModal != null) overwriteConfirmModal.SetActive(false);
                    if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
                    if (ownerMenu != null) ownerMenu.ShowMainMenu();
                });
            }
        }

        public void OnSlotActionClicked(int slotIndex)
        {
            if (currentMode == SaveFilesPanelMode.NewGame)
            {
                SaveSlotData existing = ProgressionSaveStorage.LoadSlot(slotIndex);
                if (existing != null && existing.hasData && overwriteConfirmModal != null)
                {
                    pendingOverwriteSlotIndex = slotIndex;
                    RefreshSlotsUi();
                    return;
                }

                GearProgressionService.ResetSlot(slotIndex);
            }

            EnterSelectedSlot(slotIndex);
        }

        public void ConfirmPendingOverwrite()
        {
            if (pendingOverwriteSlotIndex < 0) return;
            int idx = pendingOverwriteSlotIndex;
            pendingOverwriteSlotIndex = -1;
            if (overwriteConfirmModal != null) overwriteConfirmModal.SetActive(false);

            GearProgressionService.ResetSlot(idx);
            EnterSelectedSlot(idx);
        }

        public void CancelPendingOverwrite()
        {
            pendingOverwriteSlotIndex = -1;
            if (overwriteConfirmModal != null) overwriteConfirmModal.SetActive(false);
            RefreshSlotsUi();
        }

        private void EnterSelectedSlot(int slotIndex)
        {
            GearProgressionService.SelectSlot(slotIndex);
            GearProgressionService.SaveActiveSlot();

            if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
            if (ownerMenu != null) ownerMenu.ShowMapSelection();
        }

        public void RefreshSlotsUi()
        {
            if (headerText != null)
            {
                headerText.text = currentMode == SaveFilesPanelMode.NewGame
                    ? GameSettingsService.GetLocalized("SAVE FILES — NEW GAME", "BERKAS SIMPAN — BARU")
                    : (currentMode == SaveFilesPanelMode.Continue
                        ? GameSettingsService.GetLocalized("SAVE FILES — CONTINUE", "BERKAS SIMPAN — LANJUT")
                        : GameSettingsService.GetLocalized("SAVE FILES — LOAD GAME", "BERKAS SIMPAN — MUAT"));
            }

            if (backButtonLabel != null)
            {
                backButtonLabel.text = GameSettingsService.GetLocalized("BACK", "KEMBALI");
            }

            bool allowDeleteControls = currentMode != SaveFilesPanelMode.LoadGame;
            SaveSlotData[] slots = ProgressionSaveStorage.LoadAllSlots();
            string actionLbl = currentMode == SaveFilesPanelMode.NewGame
                ? GameSettingsService.GetLocalized("NEW", "BARU")
                : (currentMode == SaveFilesPanelMode.Continue
                    ? GameSettingsService.GetLocalized("PLAY", "MAIN")
                    : GameSettingsService.GetLocalized("LOAD", "MUAT"));

            for (int i = 0; i < 3; i++)
            {
                SaveSlotData slot = i < slots.Length ? slots[i] : null;
                bool hasData = slot != null && slot.hasData;
                bool isRecent = i == highlightedSlotIndex && hasData;
                bool isConfirmingDelete = allowDeleteControls && pendingDeleteSlotIndex == i;

                if (slotTitleTexts != null && i < slotTitleTexts.Length && slotTitleTexts[i] != null)
                {
                    slotTitleTexts[i].text = isRecent
                        ? $"SLOT {i + 1}  ★"
                        : $"SLOT {i + 1}";
                }

                if (slotSummaryTexts != null && i < slotSummaryTexts.Length && slotSummaryTexts[i] != null)
                {
                    slotSummaryTexts[i].text = hasData
                        ? $"Stars: {slot.GetTotalStarsEarned()}/27\nGear: {slot.AvailableGear} (Spent {slot.totalGearSpent}/36)"
                        : GameSettingsService.GetLocalized("Empty Slot\nReady for a new journey", "Slot Kosong\nSiap untuk petualangan baru");
                }

                if (slotActionLabels != null && i < slotActionLabels.Length && slotActionLabels[i] != null)
                {
                    slotActionLabels[i].text = actionLbl;
                }

                if (slotDeleteButtons != null && i < slotDeleteButtons.Length && slotDeleteButtons[i] != null)
                {
                    slotDeleteButtons[i].gameObject.SetActive(allowDeleteControls && hasData && !isConfirmingDelete);
                }

                if (slotConfirmGroups != null && i < slotConfirmGroups.Length && slotConfirmGroups[i] != null)
                {
                    slotConfirmGroups[i].SetActive(allowDeleteControls && hasData && isConfirmingDelete);
                }
            }

            if (overwriteConfirmModal != null)
            {
                bool showOverwrite = pendingOverwriteSlotIndex >= 0;
                overwriteConfirmModal.SetActive(showOverwrite);
                if (showOverwrite)
                {
                    int slotNum = pendingOverwriteSlotIndex + 1;
                    if (overwriteConfirmTitleText != null)
                    {
                        overwriteConfirmTitleText.text = GameSettingsService.GetLocalized(
                            $"OVERWRITE SLOT {slotNum}?",
                            $"TIMPA SLOT {slotNum}?"
                        );
                    }
                    if (overwriteConfirmMessageText != null)
                    {
                        overwriteConfirmMessageText.text = GameSettingsService.GetLocalized(
                            $"Slot {slotNum} already has saved progress.\nDo you really want to delete and overwrite it with a New Game?",
                            $"Slot {slotNum} sudah memiliki progres tersimpan.\nYakin ingin menghapus dan menimpanya dengan Permainan Baru?"
                        );
                    }
                    if (overwriteConfirmYesLabel != null)
                    {
                        overwriteConfirmYesLabel.text = GameSettingsService.GetLocalized("OVERWRITE", "TIMPA");
                    }
                    if (overwriteConfirmNoLabel != null)
                    {
                        overwriteConfirmNoLabel.text = GameSettingsService.GetLocalized("CANCEL", "BATAL");
                    }
                }
            }
        }
    }
}
