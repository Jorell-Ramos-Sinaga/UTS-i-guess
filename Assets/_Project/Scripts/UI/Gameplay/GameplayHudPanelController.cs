using System;
using UnityEngine;
using UnityEngine.UI;
using Crystalforge.Gameplay;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.UI
{
    public enum GameplayConfirmAction
    {
        None = 0,
        Restart = 1,
        MapSelection = 2,
        MainMenu = 3
    }

    /// <summary>
    /// uGUI Gameplay HUD & Menu controller powered by sliced sprites from gameplay_ui.png
    /// (with best-fit frames/buttons from ui_sheet.png & ui_sheet_2.png).
    /// - Top-left: Dynamic Crystal Heart HP, Coin counter, Wave counter.
    /// - Top-right: MENU button + Game Speed toggle (1x -> 2x -> 3x -> 1x with icon swap) directly below MENU.
    /// - Bottom-center: Next Wave horn icon + "Press Space to Next Wave" prompt (clickable or Space key).
    /// - Gameplay Menu: Resume, Restart (with confirm), Settings, Map Selection (confirm + save), Main Menu (confirm + save).
    /// </summary>
    public class GameplayHudPanelController : MonoBehaviour
    {
        [Header("Top-Left Resource Readouts")]
        [SerializeField] private Image heartIconImage;
        [SerializeField] private Text hpValueText;
        [SerializeField] private Text coinValueText;
        [SerializeField] private Image waveIconImage;
        [SerializeField] private Text waveValueText;

        [Header("Top-Right Controls (MENU + Speed Toggle Below + Hide UI)")]
        [SerializeField] private Button menuButton;
        [SerializeField] private Text menuButtonLabel;
        [SerializeField] private Button speedToggleButton;
        [SerializeField] private Image speedIconImage;
        [SerializeField] private Text speedValueText;
        [SerializeField] private Button hideUiToggleButton;
        [SerializeField] private Text hideUiToggleLabel;
        [SerializeField] private GameObject[] hideableHudElements;

        [Header("Bottom-Center Next Wave Prompt")]
        [SerializeField] private GameObject nextWavePromptGroup;
        [SerializeField] private Button nextWaveButton;
        [SerializeField] private Text nextWavePromptText;

        [Header("Gameplay Menu Modal (5 Actions)")]
        [SerializeField] private GameObject menuModalRoot;
        [SerializeField] private Text menuModalTitleText;
        [SerializeField] private Button resumeButton;
        [SerializeField] private Text resumeButtonLabel;
        [SerializeField] private Button restartButton;
        [SerializeField] private Text restartButtonLabel;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Text settingsButtonLabel;
        [SerializeField] private Button mapSelectionButton;
        [SerializeField] private Text mapSelectionButtonLabel;
        [SerializeField] private Button mainMenuButton;
        [SerializeField] private Text mainMenuButtonLabel;

        [Header("Confirmation Modal (Restart / Map Selection / Main Menu)")]
        [SerializeField] private GameObject confirmModalRoot;
        [SerializeField] private Text confirmTitleText;
        [SerializeField] private Text confirmMessageText;
        [SerializeField] private Button confirmYesButton;
        [SerializeField] private Text confirmYesLabel;
        [SerializeField] private Button confirmNoButton;
        [SerializeField] private Text confirmNoLabel;

        [Header("In-Game Settings Modal")]
        [SerializeField] private GameObject settingsModalRoot;
        [SerializeField] private Text settingsHeaderText;
        [SerializeField] private Slider sfxSlider;
        [SerializeField] private Text sfxValueText;
        [SerializeField] private Slider musicSlider;
        [SerializeField] private Text musicValueText;
        [SerializeField] private Button languageCycleButton;
        [SerializeField] private Text languageValueText;
        [SerializeField] private Button settingsBackButton;
        [SerializeField] private Text settingsBackLabel;

        [Header("Sprites (from gameplay_ui.png)")]
        [SerializeField] private Sprite heartFullSprite;
        [SerializeField] private Sprite heartHalfSprite;
        [SerializeField] private Sprite heartCrackedSprite;
        [SerializeField] private Sprite waveBannerSprite;
        [SerializeField] private Sprite waveBossSprite;
        [SerializeField] private Sprite speed1xSprite;
        [SerializeField] private Sprite speed2xSprite;
        [SerializeField] private Sprite speed3xSprite;

        private static GameplayHudPanelController activeInstance;
        public static bool HasActiveInstance => activeInstance != null && activeInstance.isActiveAndEnabled;

        private GameplayHUDController ownerHud;
        private CoinWallet coinWallet;
        private WaveManager waveManager;
        private PlayerBaseHealth playerBaseHealth;
        private LevelCompletionController levelCompletion;
        private GameplayConfirmAction pendingConfirmAction = GameplayConfirmAction.None;
        private bool isRefreshingSettings;
        private bool isHudHidden;

        public bool IsMenuModalOpen => menuModalRoot != null && menuModalRoot.activeSelf;
        public bool IsConfirmModalOpen => confirmModalRoot != null && confirmModalRoot.activeSelf;
        public bool IsSettingsModalOpen => settingsModalRoot != null && settingsModalRoot.activeSelf;
        public bool IsNextWavePromptVisible => nextWavePromptGroup != null && nextWavePromptGroup.activeSelf;
        public bool IsHudHidden => isHudHidden;
        public GameplayConfirmAction PendingConfirmAction => pendingConfirmAction;
        public Sprite CurrentSpeedSprite => speedIconImage != null ? speedIconImage.sprite : null;

        public void BindOwner(GameplayHUDController hud)
        {
            ownerHud = hud;
            ResolveSceneDependencies();
        }

        private void Awake()
        {
            ResolveSceneDependencies();
            WireListeners();
            HideAllModals();
        }

        private void OnEnable()
        {
            activeInstance = this;
            GameSettingsService.OnSettingsChanged -= RefreshLocalizedAndSettings;
            GameSettingsService.OnSettingsChanged += RefreshLocalizedAndSettings;
            GameplaySpeedController.OnSpeedChanged -= OnSpeedChanged;
            GameplaySpeedController.OnSpeedChanged += OnSpeedChanged;
            RefreshAllHud();
        }

        private void OnDisable()
        {
            if (activeInstance == this) activeInstance = null;
            GameSettingsService.OnSettingsChanged -= RefreshLocalizedAndSettings;
            GameplaySpeedController.OnSpeedChanged -= OnSpeedChanged;
        }

        private void Update()
        {
            RefreshResourceReadouts();
            RefreshNextWavePrompt();

            if (!IsMenuModalOpen && !IsConfirmModalOpen && !IsSettingsModalOpen && IsNextWavePromptVisible)
            {
                if (WasSpacePressedThisFrame())
                {
                    TriggerNextWave();
                }
            }
        }

        private void ResolveSceneDependencies()
        {
            if (ownerHud == null) ownerHud = FindAnyObjectByType<GameplayHUDController>();
            if (coinWallet == null) coinWallet = FindAnyObjectByType<CoinWallet>();
            if (waveManager == null) waveManager = FindAnyObjectByType<WaveManager>();
            if (playerBaseHealth == null) playerBaseHealth = FindAnyObjectByType<PlayerBaseHealth>();
            if (levelCompletion == null) levelCompletion = FindAnyObjectByType<LevelCompletionController>();
        }

        private void WireListeners()
        {
            if (menuButton != null)
            {
                menuButton.onClick.RemoveAllListeners();
                menuButton.onClick.AddListener(OpenGameplayMenu);
            }

            if (speedToggleButton != null)
            {
                speedToggleButton.onClick.RemoveAllListeners();
                speedToggleButton.onClick.AddListener(CycleGameplaySpeed);
            }

            if (hideUiToggleButton != null)
            {
                hideUiToggleButton.onClick.RemoveAllListeners();
                hideUiToggleButton.onClick.AddListener(ToggleHudVisibility);
            }

            if (nextWaveButton != null)
            {
                nextWaveButton.onClick.RemoveAllListeners();
                nextWaveButton.onClick.AddListener(() => TriggerNextWave());
            }

            if (resumeButton != null)
            {
                resumeButton.onClick.RemoveAllListeners();
                resumeButton.onClick.AddListener(ResumeFromMenu);
            }

            if (restartButton != null)
            {
                restartButton.onClick.RemoveAllListeners();
                restartButton.onClick.AddListener(() => RequestConfirmation(GameplayConfirmAction.Restart));
            }

            if (settingsButton != null)
            {
                settingsButton.onClick.RemoveAllListeners();
                settingsButton.onClick.AddListener(OpenInGameSettings);
            }

            if (mapSelectionButton != null)
            {
                mapSelectionButton.onClick.RemoveAllListeners();
                mapSelectionButton.onClick.AddListener(() => RequestConfirmation(GameplayConfirmAction.MapSelection));
            }

            if (mainMenuButton != null)
            {
                mainMenuButton.onClick.RemoveAllListeners();
                mainMenuButton.onClick.AddListener(() => RequestConfirmation(GameplayConfirmAction.MainMenu));
            }

            if (confirmYesButton != null)
            {
                confirmYesButton.onClick.RemoveAllListeners();
                confirmYesButton.onClick.AddListener(ConfirmPendingAction);
            }

            if (confirmNoButton != null)
            {
                confirmNoButton.onClick.RemoveAllListeners();
                confirmNoButton.onClick.AddListener(CancelPendingAction);
            }

            if (sfxSlider != null)
            {
                sfxSlider.onValueChanged.RemoveAllListeners();
                sfxSlider.onValueChanged.AddListener(v =>
                {
                    if (!isRefreshingSettings) GameSettingsService.SfxVolume = v;
                });
            }

            if (musicSlider != null)
            {
                musicSlider.onValueChanged.RemoveAllListeners();
                musicSlider.onValueChanged.AddListener(v =>
                {
                    if (!isRefreshingSettings) GameSettingsService.MusicVolume = v;
                });
            }

            if (languageCycleButton != null)
            {
                languageCycleButton.onClick.RemoveAllListeners();
                languageCycleButton.onClick.AddListener(() =>
                {
                    GameSettingsService.Language = GameSettingsService.Language == GameLanguage.English
                        ? GameLanguage.Indonesian
                        : GameLanguage.English;
                });
            }

            if (settingsBackButton != null)
            {
                settingsBackButton.onClick.RemoveAllListeners();
                settingsBackButton.onClick.AddListener(CloseInGameSettings);
            }
        }

        public void OpenGameplayMenu()
        {
            ResolveSceneDependencies();
            if (ownerHud != null) ownerHud.PauseGame();
            else GameplaySpeedController.SetPaused(true);

            pendingConfirmAction = GameplayConfirmAction.None;
            if (confirmModalRoot != null) confirmModalRoot.SetActive(false);
            if (settingsModalRoot != null) settingsModalRoot.SetActive(false);
            if (menuModalRoot != null) menuModalRoot.SetActive(true);
            RefreshLocalizedAndSettings();
        }

        public void ResumeFromMenu()
        {
            HideAllModals();
            if (ownerHud != null) ownerHud.ResumeGame();
            else GameplaySpeedController.SetPaused(false);
        }

        public void OpenInGameSettings()
        {
            if (menuModalRoot != null) menuModalRoot.SetActive(false);
            if (confirmModalRoot != null) confirmModalRoot.SetActive(false);
            if (settingsModalRoot != null) settingsModalRoot.SetActive(true);
            RefreshLocalizedAndSettings();
        }

        public void CloseInGameSettings()
        {
            GameSettingsService.Save();
            if (settingsModalRoot != null) settingsModalRoot.SetActive(false);
            if (menuModalRoot != null) menuModalRoot.SetActive(true);
        }

        public void RequestConfirmation(GameplayConfirmAction action)
        {
            pendingConfirmAction = action;
            if (menuModalRoot != null) menuModalRoot.SetActive(false);
            if (confirmModalRoot != null) confirmModalRoot.SetActive(true);

            if (confirmTitleText != null)
            {
                confirmTitleText.text = action switch
                {
                    GameplayConfirmAction.Restart => GameSettingsService.GetLocalized("RESTART LEVEL?", "ULANGI LEVEL?"),
                    GameplayConfirmAction.MapSelection => GameSettingsService.GetLocalized("RETURN TO MAP SELECTION?", "KEMBALI KE PILIH PETA?"),
                    GameplayConfirmAction.MainMenu => GameSettingsService.GetLocalized("RETURN TO MAIN MENU?", "KEMBALI KE MENU UTAMA?"),
                    _ => "CONFIRM?"
                };
            }

            if (confirmMessageText != null)
            {
                confirmMessageText.text = action switch
                {
                    GameplayConfirmAction.Restart => GameSettingsService.GetLocalized(
                        "Restart the current level from Wave 1?",
                        "Ulangi level saat ini dari Wave 1?"),
                    GameplayConfirmAction.MapSelection => GameSettingsService.GetLocalized(
                        "Save your progress and return to the World Map?",
                        "Simpan progres dan kembali ke Peta Dunia?"),
                    GameplayConfirmAction.MainMenu => GameSettingsService.GetLocalized(
                        "Save your progress and return to the Main Menu?",
                        "Simpan progres dan kembali ke Menu Utama?"),
                    _ => string.Empty
                };
            }

            if (confirmYesLabel != null) confirmYesLabel.text = GameSettingsService.GetLocalized("CONFIRM", "KONFIRMASI");
            if (confirmNoLabel != null) confirmNoLabel.text = GameSettingsService.GetLocalized("CANCEL", "BATAL");
        }

        public void CancelPendingAction()
        {
            pendingConfirmAction = GameplayConfirmAction.None;
            if (confirmModalRoot != null) confirmModalRoot.SetActive(false);
            if (menuModalRoot != null) menuModalRoot.SetActive(true);
        }

        public void ConfirmPendingAction()
        {
            GameplayConfirmAction action = pendingConfirmAction;
            pendingConfirmAction = GameplayConfirmAction.None;
            HideAllModals();

            if (action == GameplayConfirmAction.Restart)
            {
                if (ownerHud != null) ownerHud.RestartCurrentScene();
            }
            else if (action == GameplayConfirmAction.MapSelection)
            {
                SaveCurrentSessionState();
                if (ownerHud != null) ownerHud.ReturnToMapSelection(openUpgradeShop: false);
            }
            else if (action == GameplayConfirmAction.MainMenu)
            {
                SaveCurrentSessionState();
                if (ownerHud != null) ownerHud.ReturnToMainMenu();
            }
        }

        private static void SaveCurrentSessionState()
        {
            GameSettingsService.Save();
            if (GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SaveActiveSlot();
            }
        }

        public void ToggleHudVisibility()
        {
            SetHudHidden(!isHudHidden);
        }

        public void SetHudHidden(bool hidden)
        {
            isHudHidden = hidden;

            if (hideableHudElements != null)
            {
                for (int i = 0; i < hideableHudElements.Length; i++)
                {
                    if (hideableHudElements[i] != null)
                    {
                        hideableHudElements[i].SetActive(!isHudHidden);
                    }
                }
            }

            if (isHudHidden)
            {
                HideAllModals();
                if (nextWavePromptGroup != null) nextWavePromptGroup.SetActive(false);
            }
            else
            {
                RefreshNextWavePrompt();
            }

            RefreshLocalizedAndSettings();
        }

        public void CycleGameplaySpeed()
        {
            GameplaySpeedController.CycleSpeed();
            RefreshSpeedButtonVisuals();
        }

        public bool TriggerNextWave()
        {
            ResolveSceneDependencies();
            if (waveManager == null || !waveManager.CanStartNextWave) return false;
            bool started = waveManager.TryStartNextWave();
            RefreshNextWavePrompt();
            return started;
        }

        private void OnSpeedChanged(float _)
        {
            RefreshSpeedButtonVisuals();
        }

        public void RefreshAllHud()
        {
            RefreshResourceReadouts();
            RefreshSpeedButtonVisuals();
            RefreshNextWavePrompt();
            RefreshLocalizedAndSettings();
        }

        private void RefreshResourceReadouts()
        {
            if (playerBaseHealth != null && hpValueText != null)
            {
                int cur = playerBaseHealth.CurrentHp;
                int max = Mathf.Max(1, playerBaseHealth.MaxHp);
                hpValueText.text = $"{cur} / {max}";
                if (heartIconImage != null)
                {
                    float ratio = (float)cur / max;
                    if (ratio > 0.50f && heartFullSprite != null) heartIconImage.sprite = heartFullSprite;
                    else if (ratio > 0.25f && heartHalfSprite != null) heartIconImage.sprite = heartHalfSprite;
                    else if (heartCrackedSprite != null) heartIconImage.sprite = heartCrackedSprite;
                }
            }

            if (coinWallet != null && coinValueText != null)
            {
                coinValueText.text = $"{coinWallet.CurrentCoins}";
            }

            if (waveManager != null && waveValueText != null)
            {
                int cur = waveManager.CurrentWaveNumber;
                int tot = waveManager.TotalWaves;
                waveValueText.text = $"{cur} / {tot}";
                if (waveIconImage != null)
                {
                    bool isFinalBossWave = tot > 0 && cur >= tot;
                    waveIconImage.sprite = isFinalBossWave && waveBossSprite != null ? waveBossSprite : waveBannerSprite;
                }
            }
        }

        public void RefreshSpeedButtonVisuals()
        {
            int idx = GameplaySpeedController.CurrentPresetIndex;
            if (speedIconImage != null)
            {
                if (idx == 0 && speed1xSprite != null) speedIconImage.sprite = speed1xSprite;
                else if (idx == 1 && speed2xSprite != null) speedIconImage.sprite = speed2xSprite;
                else if (idx >= 2 && speed3xSprite != null) speedIconImage.sprite = speed3xSprite;
            }
            if (speedValueText != null)
            {
                speedValueText.text = GameplaySpeedController.CurrentSpeedLabel;
            }
        }

        private void RefreshNextWavePrompt()
        {
            if (nextWavePromptGroup == null) return;
            if (isHudHidden)
            {
                if (nextWavePromptGroup.activeSelf) nextWavePromptGroup.SetActive(false);
                return;
            }
            bool ended = LevelCompletionController.IsAnyLevelEnded || (waveManager != null && waveManager.IsRunEnded);
            bool ready = !ended && waveManager != null && waveManager.CanStartNextWave;
            if (nextWavePromptGroup.activeSelf != ready)
            {
                nextWavePromptGroup.SetActive(ready);
            }
        }

        private void RefreshLocalizedAndSettings()
        {
            if (menuButtonLabel != null) menuButtonLabel.text = GameSettingsService.GetLocalized("MENU", "MENU");
            if (hideUiToggleLabel != null)
            {
                hideUiToggleLabel.text = isHudHidden
                    ? GameSettingsService.GetLocalized("SHOW UI", "TAMPILKAN")
                    : GameSettingsService.GetLocalized("HIDE UI", "SEMBUNYI");
            }
            if (nextWavePromptText != null)
            {
                nextWavePromptText.text = GameSettingsService.GetLocalized(
                    "Press Space to Next Wave",
                    "Tekan Spasi untuk Wave Berikutnya");
            }
            if (menuModalTitleText != null) menuModalTitleText.text = GameSettingsService.GetLocalized("GAMEPLAY MENU", "MENU PERMAINAN");
            if (resumeButtonLabel != null) resumeButtonLabel.text = GameSettingsService.GetLocalized("RESUME", "LANJUTKAN");
            if (restartButtonLabel != null) restartButtonLabel.text = GameSettingsService.GetLocalized("RESTART", "ULANGI");
            if (settingsButtonLabel != null) settingsButtonLabel.text = GameSettingsService.GetLocalized("SETTINGS", "PENGATURAN");
            if (mapSelectionButtonLabel != null) mapSelectionButtonLabel.text = GameSettingsService.GetLocalized("MAP SELECTION", "PILIH PETA");
            if (mainMenuButtonLabel != null) mainMenuButtonLabel.text = GameSettingsService.GetLocalized("MAIN MENU", "MENU UTAMA");

            isRefreshingSettings = true;
            try
            {
                if (settingsHeaderText != null) settingsHeaderText.text = GameSettingsService.GetLocalized("SETTINGS", "PENGATURAN");
                if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(GameSettingsService.SfxVolume);
                if (sfxValueText != null) sfxValueText.text = $"SFX: {Mathf.RoundToInt(GameSettingsService.SfxVolume * 100f)}%";
                if (musicSlider != null) musicSlider.SetValueWithoutNotify(GameSettingsService.MusicVolume);
                if (musicValueText != null) musicValueText.text = $"BGM: {Mathf.RoundToInt(GameSettingsService.MusicVolume * 100f)}%";
                if (languageValueText != null) languageValueText.text = GameSettingsService.Language == GameLanguage.Indonesian ? "Bahasa Indonesia" : "English";
                if (settingsBackLabel != null) settingsBackLabel.text = GameSettingsService.GetLocalized("BACK", "KEMBALI");
            }
            finally
            {
                isRefreshingSettings = false;
            }
        }

        private void HideAllModals()
        {
            if (menuModalRoot != null) menuModalRoot.SetActive(false);
            if (confirmModalRoot != null) confirmModalRoot.SetActive(false);
            if (settingsModalRoot != null) settingsModalRoot.SetActive(false);
        }

        private static bool WasSpacePressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Space);
#endif
        }
    }
}
