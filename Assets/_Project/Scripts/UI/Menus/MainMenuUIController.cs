using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Crystalforge.Gameplay;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Progression;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.UI
{
    public enum MainMenuViewState
    {
        MainMenu = 0,
        MapSelection = 1,
        Settings = 2,
        TitleScreen = 3,
        SaveFiles = 4,
        Help = 5
    }

    public enum SaveFilesPanelMode
    {
        NewGame = 0,
        Continue = 1,
        LoadGame = 2
    }

    /// <summary>
    /// Placeholder, Inspector/ScriptableObject-driven Main Menu, Horizontal Map Selection,
    /// Gear Upgrade Shop, and Settings controller.
    /// - Preserves full MapCatalogDefinition & UILabelsConfig compatibility.
    /// - Provides a Candy-Crush style horizontal scrollable level progression track grouped by theme:
    ///   Area 1: The Verdant Kingdom (Forest, Levels 1–3)
    ///   Area 2: The Sunken Empire (Desert, Levels 4–6)
    ///   Area 3: The Shattered Realm (Ice, Levels 7–9)
    /// - Exposes an Upgrade Shop button & modal panel directly inside Map Selection synced with GearProgressionService.
    /// </summary>
    public class MainMenuUIController : MonoBehaviour
    {
        [Header("Configurable UI Data Assets")]
        [SerializeField] private MapCatalogDefinition mapCatalog;
        [SerializeField] private UILabelsConfig uiLabels;

        [Header("Horizontal Map Selection & Shop Settings")]
        [SerializeField] private GearUpgradeShopController upgradeShop;
        [SerializeField] private bool showPlaceholderGui = true;
        [SerializeField] private bool unlockAllLevelsForTesting = false;
        [Min(50f)] [SerializeField] private float horizontalScrollStep = 260f;
        [Min(100f)] [SerializeField] private float areaSectionWidth = 620f;

        [Header("Main Menu Viewport Framing (Inspector-Configurable)")]
        [Tooltip("Virtual reference resolution used to scale Main Menu & Map Selection cleanly across any viewport size.")]
        [Min(640f)] [SerializeField] private float referenceWidth = 1280f;
        [Min(360f)] [SerializeField] private float referenceHeight = 720f;
        [SerializeField] private Color menuBackdropColor = new Color(0.07f, 0.09f, 0.14f, 1f);

        [Header("Title Screen -> Main Menu Transition (uGUI Canvas)")]
        [SerializeField] private bool startOnTitleScreen = true;
        [Min(0.1f)] [SerializeField] private float titleTransitionDuration = 0.5f;
        [Min(0.5f)] [SerializeField] private float promptPulseSpeed = 2.6f;
        [SerializeField] private CanvasGroup blurredBgGroup;
        [SerializeField] private CanvasGroup dimOverlayGroup;
        [SerializeField] private RectTransform titleLogoRect;
        [SerializeField] private CanvasGroup titleLogoGroup;
        [SerializeField] private CanvasGroup pressAnyKeyGroup;
        [SerializeField] private CanvasGroup mainMenuButtonsGroup;
        [SerializeField] private Vector2 titleLogoCenterPos = new Vector2(0f, 125f);
        [SerializeField] private Vector3 titleLogoCenterScale = Vector3.one;
        [SerializeField] private Vector2 titleLogoHeaderPos = new Vector2(0f, 355f);
        [SerializeField] private Vector3 titleLogoHeaderScale = new Vector3(0.72f, 0.72f, 1f);

        [Header("uGUI Modal Panels (Built with ui_sheet & ui_sheet_2)")]
        [SerializeField] private SettingsPanelController settingsPanel;
        [SerializeField] private SaveFilesPanelController saveFilesPanel;
        [SerializeField] private HelpPanelController helpPanel;
        [SerializeField] private MapSelectionPanelController mapSelectionPanel;
        [SerializeField] private UpgradeShopPanelController upgradeShopPanel;

        [Header("Localized Canvas Button Labels (Optional)")]
        [SerializeField] private Text newGameButtonLabelText;
        [SerializeField] private Text continueButtonLabelText;
        [SerializeField] private Text loadGameButtonLabelText;
        [SerializeField] private Text optionsButtonLabelText;
        [SerializeField] private Text helpButtonLabelText;
        [SerializeField] private Text exitButtonLabelText;
        [SerializeField] private Text pressAnyKeyLabelText;

        private bool isTransitioningFromTitle;
        private float titleTransitionElapsed;
        private float titleTransitionProgress;
        private float promptPulseTimer;
        private SaveFilesPanelMode saveFilesMode = SaveFilesPanelMode.Continue;
        private int highlightedSaveSlotIndex = 0;
        private bool returnToMapSelectionAfterSettings;

        public float ReferenceWidth => referenceWidth;
        public float ReferenceHeight => referenceHeight;
        public float LastAppliedUiScale { get; private set; } = 1f;
        public Rect LastFramedPanelRect { get; private set; }
        public bool HasTitleCanvas => titleLogoRect != null && mainMenuButtonsGroup != null;
        public bool IsTransitioningFromTitle => isTransitioningFromTitle;
        public float TitleTransitionProgress => titleTransitionProgress;
        public SaveFilesPanelMode CurrentSaveFilesMode => saveFilesMode;
        public int HighlightedSaveSlotIndex => highlightedSaveSlotIndex;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private MainMenuViewState currentView = MainMenuViewState.MainMenu;
        [SerializeField] private int selectedMapIndex = 0;
        [SerializeField] private string lastMapSelectionFeedback = string.Empty;

        private static bool pendingReturnToMapSelection;
        private static bool pendingOpenUpgradeShop;
        private static int pendingScrollActIndex;

        private Vector2 mapScrollPosition = Vector2.zero;

        /// <summary>
        /// Requests that CF_MainMenu open directly into Map Selection (and optionally the Gear Upgrade Shop)
        /// upon loading after a level run.
        /// </summary>
        public static void RequestReturnToMapSelection(bool openUpgradeShop = false, int focusActIndex = 0)
        {
            pendingReturnToMapSelection = true;
            pendingOpenUpgradeShop = openUpgradeShop;
            pendingScrollActIndex = focusActIndex;
        }

        public static void ClearPendingNavigation()
        {
            pendingReturnToMapSelection = false;
            pendingOpenUpgradeShop = false;
            pendingScrollActIndex = 0;
        }

        public MapCatalogDefinition MapCatalog => mapCatalog;
        public UILabelsConfig Labels => uiLabels;
        public MainMenuViewState CurrentView => currentView;
        public int SelectedMapIndex => selectedMapIndex;
        public float HorizontalScrollX => mapScrollPosition.x;
        public string LastMapSelectionFeedback => lastMapSelectionFeedback;
        public bool UnlockAllLevelsForTesting
        {
            get => unlockAllLevelsForTesting;
            set => unlockAllLevelsForTesting = value;
        }

        public GearUpgradeShopController UpgradeShop
        {
            get
            {
                EnsureUpgradeShop();
                return upgradeShop;
            }
        }

        public bool IsUpgradeShopOpen => upgradeShop != null && upgradeShop.IsOpen;

        public event Action<MainMenuViewState> OnViewChanged;
        public event Action<MapCatalogEntry> OnMapLaunchRequested;
        public event Action<CampaignLevelNodeState> OnCampaignLevelClicked;

        private void Awake()
        {
            GameplaySpeedController.ResetToNormalSpeed();
            GameSettingsService.EnsureLoaded();
            EnsureUpgradeShop();

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = menuBackdropColor;
            }
        }

        private void Start()
        {
            // Refresh active save slot from persistent storage when returning from a gameplay level
            if (GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.ReloadActiveSlot();
            }

            if (pendingReturnToMapSelection)
            {
                bool openShop = pendingOpenUpgradeShop;
                int focusAct = pendingScrollActIndex;
                ClearPendingNavigation();

                CompleteTitleTransitionImmediate();
                ShowMapSelection();
                if (focusAct >= 1 && focusAct <= 3)
                {
                    ScrollToArea(focusAct);
                }
                if (openShop)
                {
                    OpenUpgradeShop();
                }
                return;
            }

            if (startOnTitleScreen && HasTitleCanvas)
            {
                EnterTitleScreenState();
            }
            else
            {
                CompleteTitleTransitionImmediate();
                ApplyCanvasVisibilityForCurrentView();
            }
        }

        private void Update()
        {
            if (!HasTitleCanvas) return;

            if (currentView == MainMenuViewState.TitleScreen && !isTransitioningFromTitle)
            {
                promptPulseTimer += Time.unscaledDeltaTime * promptPulseSpeed;
                if (pressAnyKeyGroup != null)
                {
                    float pulse = 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Sin(promptPulseTimer));
                    pressAnyKeyGroup.alpha = pulse;
                }

                if (WasAnyContinueInputPressed())
                {
                    TriggerTitleToMainMenuTransition();
                }
            }
            else if (isTransitioningFromTitle)
            {
                titleTransitionElapsed += Time.unscaledDeltaTime;
                float rawT = Mathf.Clamp01(titleTransitionElapsed / Mathf.Max(0.05f, titleTransitionDuration));
                titleTransitionProgress = Mathf.SmoothStep(0f, 1f, rawT);
                ApplyTitleTransitionVisuals(titleTransitionProgress);

                if (rawT >= 1f)
                {
                    isTransitioningFromTitle = false;
                    titleTransitionProgress = 1f;
                    SetView(MainMenuViewState.MainMenu);
                    ApplyCanvasVisibilityForCurrentView();
                }
            }
        }

        /// <summary>
        /// Begins the smooth 0.5s transition from Title Screen (Phase A) to Main Menu (Phase B).
        /// </summary>
        public void TriggerTitleToMainMenuTransition()
        {
            if (currentView != MainMenuViewState.TitleScreen || isTransitioningFromTitle) return;
            isTransitioningFromTitle = true;
            titleTransitionElapsed = 0f;
            titleTransitionProgress = 0f;
        }

        private void OnEnable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshLocalizedCanvasLabels;
            GameSettingsService.OnSettingsChanged += RefreshLocalizedCanvasLabels;
            RefreshLocalizedCanvasLabels();
        }

        private void OnDisable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshLocalizedCanvasLabels;
        }

        public void QuitGame()
        {
            GameSettingsService.Save();
            Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        public void OnQuickPlayClicked()
        {
            LaunchFirstPlayableMap();
        }

        public void ShowSaveFiles(SaveFilesPanelMode mode)
        {
            CloseUpgradeShop();
            CompleteTitleTransitionImmediate();
            saveFilesMode = mode;
            highlightedSaveSlotIndex = FindMostRecentActiveSlotIndex();
            if (saveFilesPanel != null)
            {
                saveFilesPanel.BindOwner(this);
                saveFilesPanel.OpenWithMode(saveFilesMode, highlightedSaveSlotIndex);
            }
            SetView(MainMenuViewState.SaveFiles);
        }

        public void OnNewGameClicked()
        {
            ShowSaveFiles(SaveFilesPanelMode.NewGame);
        }

        public void OnContinueClicked()
        {
            CloseUpgradeShop();
            CompleteTitleTransitionImmediate();
            highlightedSaveSlotIndex = FindMostRecentActiveSlotIndex();
            GearProgressionService.SelectSlot(highlightedSaveSlotIndex);
            GearProgressionService.SaveActiveSlot();
            ShowMapSelection();
        }

        public void OnLoadGameClicked()
        {
            ShowSaveFiles(SaveFilesPanelMode.LoadGame);
        }

        public void ShowHelp()
        {
            CloseUpgradeShop();
            CompleteTitleTransitionImmediate();
            SetView(MainMenuViewState.Help);
        }

        public void RefreshLocalizedCanvasLabels()
        {
            if (newGameButtonLabelText != null) newGameButtonLabelText.text = GameSettingsService.GetLocalized("NEW GAME", "PERMAINAN BARU");
            if (continueButtonLabelText != null) continueButtonLabelText.text = GameSettingsService.GetLocalized("CONTINUE", "LANJUTKAN");
            if (loadGameButtonLabelText != null) loadGameButtonLabelText.text = GameSettingsService.GetLocalized("LOAD GAME", "MUAT DATA");
            if (optionsButtonLabelText != null) optionsButtonLabelText.text = GameSettingsService.GetLocalized("OPTIONS", "PENGATURAN");
            if (helpButtonLabelText != null) helpButtonLabelText.text = GameSettingsService.GetLocalized("HELP", "BANTUAN");
            if (exitButtonLabelText != null) exitButtonLabelText.text = GameSettingsService.GetLocalized("EXIT", "KELUAR");
            if (pressAnyKeyLabelText != null) pressAnyKeyLabelText.text = GameSettingsService.GetLocalized("PRESS ANY KEY TO CONTINUE", "TEKAN TOMBOL APA SAJA UNTUK LANJUT");
        }

        private static int FindMostRecentActiveSlotIndex()
        {
            SaveSlotData[] slots = ProgressionSaveStorage.LoadAllSlots();
            int bestIdx = GearProgressionService.HasActiveSlot ? GearProgressionService.ActiveSlotIndex : 0;
            DateTime bestTime = DateTime.MinValue;

            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null || !slots[i].hasData) continue;
                if (DateTime.TryParse(slots[i].lastSavedUtc, out DateTime parsed))
                {
                    if (parsed > bestTime)
                    {
                        bestTime = parsed;
                        bestIdx = i;
                    }
                }
                else if (bestTime == DateTime.MinValue)
                {
                    bestIdx = i;
                }
            }

            return Mathf.Clamp(bestIdx, 0, ProgressionSaveStorage.SlotCount - 1);
        }

        private void EnterTitleScreenState()
        {
            isTransitioningFromTitle = false;
            titleTransitionElapsed = 0f;
            titleTransitionProgress = 0f;
            promptPulseTimer = 0f;
            currentView = MainMenuViewState.TitleScreen;
            ApplyTitleTransitionVisuals(0f);
            if (titleLogoGroup != null)
            {
                titleLogoGroup.gameObject.SetActive(true);
                titleLogoGroup.alpha = 1f;
            }
            if (pressAnyKeyGroup != null)
            {
                pressAnyKeyGroup.alpha = 1f;
                pressAnyKeyGroup.gameObject.SetActive(true);
            }
            if (mainMenuButtonsGroup != null)
            {
                mainMenuButtonsGroup.alpha = 0f;
                mainMenuButtonsGroup.interactable = false;
                mainMenuButtonsGroup.blocksRaycasts = false;
                mainMenuButtonsGroup.gameObject.SetActive(false);
            }
            if (settingsPanel != null) settingsPanel.gameObject.SetActive(false);
            if (saveFilesPanel != null) saveFilesPanel.gameObject.SetActive(false);
            if (helpPanel != null) helpPanel.gameObject.SetActive(false);
            if (mapSelectionPanel != null) mapSelectionPanel.gameObject.SetActive(false);
            if (upgradeShopPanel != null) upgradeShopPanel.gameObject.SetActive(false);
        }

        private void CompleteTitleTransitionImmediate()
        {
            isTransitioningFromTitle = false;
            titleTransitionElapsed = titleTransitionDuration;
            titleTransitionProgress = 1f;
            ApplyTitleTransitionVisuals(1f);
        }

        private void ApplyTitleTransitionVisuals(float t)
        {
            if (blurredBgGroup != null) blurredBgGroup.alpha = t;
            if (dimOverlayGroup != null) dimOverlayGroup.alpha = t;

            if (titleLogoRect != null)
            {
                titleLogoRect.anchoredPosition = Vector2.Lerp(titleLogoCenterPos, titleLogoHeaderPos, t);
                titleLogoRect.localScale = Vector3.Lerp(titleLogoCenterScale, titleLogoHeaderScale, t);
            }

            if (pressAnyKeyGroup != null)
            {
                float promptAlpha = Mathf.Clamp01(1f - t * 2.5f);
                pressAnyKeyGroup.alpha = promptAlpha;
                if (t >= 0.99f) pressAnyKeyGroup.gameObject.SetActive(false);
            }

            if (mainMenuButtonsGroup != null)
            {
                bool showBtns = t > 0.15f && (currentView == MainMenuViewState.MainMenu || isTransitioningFromTitle);
                if (showBtns && !mainMenuButtonsGroup.gameObject.activeSelf)
                {
                    mainMenuButtonsGroup.gameObject.SetActive(true);
                }
                float btnAlpha = Mathf.Clamp01((t - 0.25f) / 0.75f);
                mainMenuButtonsGroup.alpha = showBtns ? btnAlpha : 0f;
                bool interactive = showBtns && t >= 0.95f;
                mainMenuButtonsGroup.interactable = interactive;
                mainMenuButtonsGroup.blocksRaycasts = interactive;
            }
        }

        private void ApplyCanvasVisibilityForCurrentView()
        {
            if (!HasTitleCanvas) return;

            bool isTitle = currentView == MainMenuViewState.TitleScreen;
            bool isMain = currentView == MainMenuViewState.MainMenu;

            if (blurredBgGroup != null) blurredBgGroup.alpha = isTitle ? 0f : 1f;
            if (dimOverlayGroup != null) dimOverlayGroup.alpha = isTitle ? 0f : 1f;

            if (titleLogoGroup != null)
            {
                bool showTitleLogo = isTitle || isMain;
                titleLogoGroup.gameObject.SetActive(showTitleLogo);
                titleLogoGroup.alpha = showTitleLogo ? 1f : 0f;
            }

            if (pressAnyKeyGroup != null)
            {
                pressAnyKeyGroup.gameObject.SetActive(isTitle);
            }

            if (mainMenuButtonsGroup != null)
            {
                mainMenuButtonsGroup.gameObject.SetActive(isMain);
                mainMenuButtonsGroup.alpha = isMain ? 1f : 0f;
                mainMenuButtonsGroup.interactable = isMain;
                mainMenuButtonsGroup.blocksRaycasts = isMain;
            }

            if (settingsPanel != null)
            {
                bool showSettings = currentView == MainMenuViewState.Settings;
                settingsPanel.BindOwner(this);
                settingsPanel.gameObject.SetActive(showSettings);
                if (showSettings) settingsPanel.RefreshUiFromSettings();
            }

            if (saveFilesPanel != null)
            {
                bool showSaves = currentView == MainMenuViewState.SaveFiles;
                saveFilesPanel.BindOwner(this);
                saveFilesPanel.gameObject.SetActive(showSaves);
                if (showSaves) saveFilesPanel.OpenWithMode(saveFilesMode, highlightedSaveSlotIndex);
            }

            if (helpPanel != null)
            {
                bool showHelp = currentView == MainMenuViewState.Help;
                helpPanel.BindOwner(this);
                helpPanel.gameObject.SetActive(showHelp);
                if (showHelp) helpPanel.RefreshUiFromSettings();
            }

            if (mapSelectionPanel != null)
            {
                bool showMap = currentView == MainMenuViewState.MapSelection;
                mapSelectionPanel.BindOwner(this);
                mapSelectionPanel.gameObject.SetActive(showMap);
                if (showMap) mapSelectionPanel.RefreshMapUi();
            }

            if (upgradeShopPanel != null)
            {
                bool showShop = currentView == MainMenuViewState.MapSelection && IsUpgradeShopOpen;
                upgradeShopPanel.BindOwner(this);
                upgradeShopPanel.gameObject.SetActive(showShop);
                if (showShop) upgradeShopPanel.RefreshShopUi();
            }
        }

        private static bool WasAnyContinueInputPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.anyKey.wasPressedThisFrame) return true;
            Mouse mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)) return true;
            Touchscreen touch = Touchscreen.current;
            if (touch != null && touch.primaryTouch.press.wasPressedThisFrame) return true;
            return false;
#else
            return Input.anyKeyDown || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
#endif
        }

        public void ShowMainMenu()
        {
            CloseUpgradeShop();
            CompleteTitleTransitionImmediate();
            SetView(MainMenuViewState.MainMenu);
        }

        public void ShowMapSelection()
        {
            EnsureActiveSaveSlot();
            CompleteTitleTransitionImmediate();
            lastMapSelectionFeedback = string.Empty;
            SetView(MainMenuViewState.MapSelection);
        }

        public void ShowSettings()
        {
            returnToMapSelectionAfterSettings = false;
            CloseUpgradeShop();
            CompleteTitleTransitionImmediate();
            SetView(MainMenuViewState.Settings);
        }

        public void ShowSettingsFromMapSelection()
        {
            returnToMapSelectionAfterSettings = true;
            CloseUpgradeShop();
            CompleteTitleTransitionImmediate();
            SetView(MainMenuViewState.Settings);
        }

        public void CloseSettingsAndReturn()
        {
            bool backToMap = returnToMapSelectionAfterSettings;
            returnToMapSelectionAfterSettings = false;
            if (backToMap) ShowMapSelection();
            else ShowMainMenu();
        }

        public void SelectSaveSlot(int slotIndex)
        {
            GearProgressionService.SelectSlot(slotIndex);
            lastMapSelectionFeedback = $"Active Save Slot: Slot {GearProgressionService.ActiveSlotIndex + 1} (Gear: {GearProgressionService.AvailableGear})";
        }

        public void OpenUpgradeShop()
        {
            EnsureActiveSaveSlot();
            EnsureUpgradeShop();
            if (currentView != MainMenuViewState.MapSelection)
            {
                SetView(MainMenuViewState.MapSelection);
            }
            upgradeShop.OpenShop();
            ApplyCanvasVisibilityForCurrentView();
        }

        public void CloseUpgradeShop()
        {
            if (upgradeShop != null)
            {
                upgradeShop.CloseShop();
            }
            ApplyCanvasVisibilityForCurrentView();
        }

        public void ToggleUpgradeShop()
        {
            if (IsUpgradeShopOpen) CloseUpgradeShop();
            else OpenUpgradeShop();
        }

        public void ScrollLeft(float stepOverride = -1f)
        {
            float step = stepOverride > 0f ? stepOverride : horizontalScrollStep;
            mapScrollPosition.x = Mathf.Max(0f, mapScrollPosition.x - step);
            if (mapSelectionPanel != null) mapSelectionPanel.ScrollBy(-0.28f);
        }

        public void ScrollRight(float stepOverride = -1f)
        {
            float step = stepOverride > 0f ? stepOverride : horizontalScrollStep;
            float maxScroll = Mathf.Max(0f, areaSectionWidth * 2.2f);
            mapScrollPosition.x = Mathf.Min(maxScroll, mapScrollPosition.x + step);
            if (mapSelectionPanel != null) mapSelectionPanel.ScrollBy(0.28f);
        }

        public void ScrollToArea(int actIndex)
        {
            int clamped = Mathf.Clamp(actIndex, 1, 3);
            mapScrollPosition.x = (clamped - 1) * areaSectionWidth;
            if (mapSelectionPanel != null) mapSelectionPanel.ScrollToAct(clamped);
        }

        public List<CampaignLevelNodeState> GetCampaignLevelNodes()
        {
            EnsureActiveSaveSlot();
            return CampaignMapSelectionBuilder.BuildLevelNodes(unlockAllLevelsForTesting);
        }

        public List<EndlessModeNodeState> GetEndlessModeNodes()
        {
            EnsureActiveSaveSlot();
            return CampaignMapSelectionBuilder.BuildEndlessModeNodes();
        }

        public bool TryLaunchEndlessMode(EndlessModeId modeId)
        {
            EnsureActiveSaveSlot();
            if (!GearProgressionService.IsEndlessModeUnlocked(modeId))
            {
                lastMapSelectionFeedback = $"{GearProgressionService.GetEndlessModeDisplayName(modeId)} is locked ({GearProgressionService.GetEndlessModeUnlockRequirementText(modeId)}).";
                return false;
            }

            if (!EndlessModeSessionController.StartSession(modeId))
            {
                return false;
            }

            string targetScene = EndlessModeSessionController.ActiveMapSceneName;
            lastMapSelectionFeedback = $"Launching {GearProgressionService.GetEndlessModeDisplayName(modeId)}...";
            Time.timeScale = 1f;
            return LoadSceneByNameSafe(targetScene);
        }

        public bool TryClickLevelButton(string levelIdOrSceneName)
        {
            if (string.IsNullOrEmpty(levelIdOrSceneName)) return false;
            if (EndlessModeSessionController.IsSessionActive) EndlessModeSessionController.EndSession(false);

            List<CampaignLevelNodeState> nodes = GetCampaignLevelNodes();
            for (int i = 0; i < nodes.Count; i++)
            {
                CampaignLevelNodeState node = nodes[i];
                if (string.Equals(node.LevelId, levelIdOrSceneName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(node.SceneName, levelIdOrSceneName, StringComparison.OrdinalIgnoreCase))
                {
                    return HandleLevelNodeClick(node);
                }
            }

            lastMapSelectionFeedback = $"Level '{levelIdOrSceneName}' not found.";
            return false;
        }

        public void SelectMapIndex(int index)
        {
            if (mapCatalog == null || mapCatalog.MapCount == 0) return;
            selectedMapIndex = Mathf.Clamp(index, 0, mapCatalog.MapCount - 1);
        }

        public bool LaunchFirstPlayableMap()
        {
            if (mapCatalog == null || !mapCatalog.TryGetFirstPlayableMap(out MapCatalogEntry entry))
            {
                Debug.LogWarning("[MainMenuUIController] No playable map configured in MapCatalogDefinition.");
                return false;
            }

            return LaunchMap(entry);
        }

        public bool LaunchMapById(string mapId)
        {
            if (mapCatalog == null || !mapCatalog.TryGetMapById(mapId, out MapCatalogEntry entry))
            {
                Debug.LogWarning($"[MainMenuUIController] Map '{mapId}' not found in MapCatalogDefinition.");
                return false;
            }

            return LaunchMap(entry);
        }

        public bool LaunchMap(MapCatalogEntry entry)
        {
            if (string.IsNullOrEmpty(entry.sceneName))
            {
                Debug.LogWarning($"[MainMenuUIController] Map '{entry.displayTitle}' has no sceneName configured.");
                return false;
            }

            Time.timeScale = 1f;
            OnMapLaunchRequested?.Invoke(entry);
            return LoadSceneByNameSafe(entry.sceneName);
        }

        private bool HandleLevelNodeClick(CampaignLevelNodeState node)
        {
            OnCampaignLevelClicked?.Invoke(node);

            if (!node.IsUnlocked)
            {
                lastMapSelectionFeedback = $"Level {node.LevelNumber} ({node.DisplayName}) is locked. Clear Level {Mathf.Max(1, node.LevelNumber - 1)} first.";
                return false;
            }

            if (!node.HasPlayableScene)
            {
                lastMapSelectionFeedback = $"Level {node.LevelNumber} ({node.DisplayName}) scene '{node.SceneName}' is not built yet.";
                return false;
            }

            Time.timeScale = 1f;
            lastMapSelectionFeedback = $"Launching Level {node.LevelNumber}: {node.DisplayName}...";

            if (mapCatalog != null && mapCatalog.Maps != null)
            {
                for (int i = 0; i < mapCatalog.Maps.Count; i++)
                {
                    if (string.Equals(mapCatalog.Maps[i].sceneName, node.SceneName, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedMapIndex = i;
                        OnMapLaunchRequested?.Invoke(mapCatalog.Maps[i]);
                        break;
                    }
                }
            }

            return LoadSceneByNameSafe(node.SceneName);
        }

        private static bool LoadSceneByNameSafe(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return false;

            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                SceneManager.LoadScene(sceneName);
                return true;
            }

#if UNITY_EDITOR
            string scenePath = $"Assets/_Project/Scenes/{sceneName}.unity";
            if (System.IO.File.Exists(scenePath))
            {
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    scenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
                return true;
            }
#endif

            Debug.LogWarning($"[MainMenuUIController] Scene '{sceneName}' is not in Build Settings.");
            return false;
        }

        private void EnsureUpgradeShop()
        {
            if (upgradeShop == null)
            {
                upgradeShop = GetComponent<GearUpgradeShopController>();
                if (upgradeShop == null)
                {
                    upgradeShop = gameObject.AddComponent<GearUpgradeShopController>();
                }
            }
        }

        private static void EnsureActiveSaveSlot()
        {
            if (!GearProgressionService.HasActiveSlot)
            {
                GearProgressionService.SelectSlot(0);
            }
        }

        private void SetView(MainMenuViewState view)
        {
            if (currentView == view)
            {
                ApplyCanvasVisibilityForCurrentView();
                return;
            }
            currentView = view;
            ApplyCanvasVisibilityForCurrentView();
            OnViewChanged?.Invoke(currentView);
        }

        private void OnGUI()
        {
            if (!showPlaceholderGui) return;

            // When the uGUI Canvas handles the active view, skip OnGUI fallback
            if (HasTitleCanvas && (currentView == MainMenuViewState.TitleScreen || currentView == MainMenuViewState.MainMenu))
            {
                return;
            }
            if (settingsPanel != null && currentView == MainMenuViewState.Settings)
            {
                return;
            }
            if (saveFilesPanel != null && currentView == MainMenuViewState.SaveFiles)
            {
                return;
            }
            if (helpPanel != null && currentView == MainMenuViewState.Help)
            {
                return;
            }
            if (mapSelectionPanel != null && currentView == MainMenuViewState.MapSelection && (!IsUpgradeShopOpen || upgradeShopPanel != null))
            {
                return;
            }

            string title = uiLabels != null ? uiLabels.gameTitle : "CRYSTALFORGE";
            string subtitle = uiLabels != null ? uiLabels.gameSubtitle : "Placeholder Menu";

            // Reference-resolution scaling keeps the Main Menu & Map Selection generously framed and readable at any resolution
            float refW = Mathf.Max(640f, referenceWidth);
            float refH = Mathf.Max(360f, referenceHeight);
            float scale = Mathf.Min(Screen.width / refW, Screen.height / refH);
            scale = Mathf.Clamp(scale, 0.5f, 3.0f);
            LastAppliedUiScale = scale;

            float virtualW = Screen.width / scale;
            float virtualH = Screen.height / scale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            try
            {
                bool wideLayout = currentView == MainMenuViewState.MapSelection;
                float panelW = wideLayout ? Mathf.Min(1160f, virtualW - 48f) : Mathf.Min(780f, virtualW - 64f);
                float panelH = wideLayout ? Mathf.Min(640f, virtualH - 40f) : Mathf.Min(540f, virtualH - 56f);
                Rect area = new Rect((virtualW - panelW) * 0.5f, (virtualH - panelH) * 0.5f, panelW, panelH);
                LastFramedPanelRect = area;

                if (wideLayout && IsUpgradeShopOpen)
                {
                    upgradeShop.DrawShopModal(area);
                    return;
                }

                GUI.Box(area, string.Empty);
                GUILayout.BeginArea(new Rect(area.x + 24f, area.y + 18f, area.width - 48f, area.height - 36f));

                GUIStyle titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold, richText = true };
                GUIStyle subStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };
                GUILayout.Label(title, titleStyle);
                GUILayout.Label(subtitle, subStyle);
                GUILayout.Space(12f);

                switch (currentView)
                {
                    case MainMenuViewState.MainMenu:
                        DrawMainMenuView();
                        break;
                    case MainMenuViewState.MapSelection:
                        DrawMapSelectionView();
                        break;
                    case MainMenuViewState.Settings:
                        DrawSettingsView();
                        break;
                    case MainMenuViewState.SaveFiles:
                        DrawSaveFilesView();
                        break;
                    case MainMenuViewState.Help:
                        DrawHelpView();
                        break;
                }

                GUILayout.EndArea();
            }
            finally
            {
                GUI.matrix = prevMatrix;
            }
        }

        private void DrawMainMenuView()
        {
            string playLbl = uiLabels != null ? uiLabels.playButtonLabel : "Play";
            string mapLbl = uiLabels != null ? uiLabels.mapSelectButtonLabel : "Select Map";
            string setLbl = uiLabels != null ? uiLabels.settingsButtonLabel : "Settings";
            string quitLbl = uiLabels != null ? uiLabels.quitButtonLabel : "Quit";

            if (GUILayout.Button(playLbl, GUILayout.Height(40f)))
            {
                LaunchFirstPlayableMap();
            }
            GUILayout.Space(8f);
            if (GUILayout.Button(mapLbl, GUILayout.Height(40f)))
            {
                ShowMapSelection();
            }
            GUILayout.Space(8f);
            if (GUILayout.Button(setLbl, GUILayout.Height(40f)))
            {
                ShowSettings();
            }
            GUILayout.Space(8f);
            if (GUILayout.Button(quitLbl, GUILayout.Height(36f)))
            {
                Application.Quit();
            }
        }

        private void DrawMapSelectionView()
        {
            EnsureActiveSaveSlot();
            string backLbl = uiLabels != null ? uiLabels.backButtonLabel : "Back";
            int availGear = GearProgressionService.AvailableGear;
            int totalStars = GearProgressionService.ActiveSlot != null ? GearProgressionService.ActiveSlot.GetTotalStarsEarned() : 0;

            // Top Action Row: Title, Save Slot Switcher, Total Stars, and Upgrade Shop Button
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>WORLD MAP PROGRESSION</b>   |   Stars: ★ {totalStars}/27   |   Gear: <b>{availGear}</b>");
            GUILayout.FlexibleSpace();

            for (int s = 0; s < ProgressionSaveStorage.SlotCount; s++)
            {
                bool active = GearProgressionService.ActiveSlotIndex == s;
                if (GUILayout.Button(active ? $"[Slot {s + 1}]" : $"Slot {s + 1}", GUILayout.Width(68f), GUILayout.Height(28f)))
                {
                    SelectSaveSlot(s);
                }
            }

            GUILayout.Space(10f);
            if (GUILayout.Button($"Upgrade Shop (Gear: {availGear})", GUILayout.Width(190f), GUILayout.Height(30f)))
            {
                OpenUpgradeShop();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Horizontal Scroll Controls & Area Quick-Jump Tabs
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀ Scroll Left", GUILayout.Width(110f), GUILayout.Height(26f)))
            {
                ScrollLeft();
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(CampaignMapSelectionBuilder.GetAreaShortLabel(1), GUILayout.Width(145f), GUILayout.Height(26f)))
                ScrollToArea(1);
            if (GUILayout.Button(CampaignMapSelectionBuilder.GetAreaShortLabel(2), GUILayout.Width(145f), GUILayout.Height(26f)))
                ScrollToArea(2);
            if (GUILayout.Button(CampaignMapSelectionBuilder.GetAreaShortLabel(3), GUILayout.Width(145f), GUILayout.Height(26f)))
                ScrollToArea(3);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Scroll Right ▶", GUILayout.Width(110f), GUILayout.Height(26f)))
            {
                ScrollRight();
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(lastMapSelectionFeedback))
            {
                GUILayout.Space(4f);
                GUILayout.Label($"<i>{lastMapSelectionFeedback}</i>");
            }

            GUILayout.Space(8f);

            // Horizontal Scrollable Campaign Track (Candy-Crush style left-to-right areas & level nodes)
            List<CampaignLevelNodeState> nodes = GetCampaignLevelNodes();
            mapScrollPosition = GUILayout.BeginScrollView(
                mapScrollPosition,
                alwaysShowHorizontal: true,
                alwaysShowVertical: false,
                GUILayout.Height(330f));

            GUILayout.BeginHorizontal();
            for (int act = 1; act <= 3; act++)
            {
                DrawAreaSection(act, nodes);
                if (act < 3)
                {
                    GUILayout.BeginVertical(GUILayout.Width(38f));
                    GUILayout.Space(125f);
                    GUILayout.Label(" ══► ");
                    GUILayout.EndVertical();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();

            GUILayout.Space(6f);

            // Endless Modes (1–4) Compact Bar inside Map Selection
            List<EndlessModeNodeState> endlessNodes = GetEndlessModeNodes();
            GUILayout.BeginHorizontal("box");
            for (int i = 0; i < endlessNodes.Count; i++)
            {
                EndlessModeNodeState em = endlessNodes[i];
                GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
                GUILayout.Label($"<b>{em.DisplayName}</b>");
                GUILayout.Label(em.IsUnlocked ? $"Best Wave: {em.BestWaveReached}" : $"Locked: {em.UnlockRequirement}");
                GUI.enabled = em.IsUnlocked;
                if (GUILayout.Button(em.IsUnlocked ? "Play Endless" : "LOCKED", GUILayout.Height(24f)))
                {
                    TryLaunchEndlessMode(em.ModeId);
                }
                GUI.enabled = true;
                GUILayout.EndVertical();
            }
            GUILayout.EndHorizontal();

            GUILayout.FlexibleSpace();

            // Footer Row
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(backLbl, GUILayout.Width(120f), GUILayout.Height(32f)))
            {
                ShowMainMenu();
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button($"Open Gear Upgrade Shop ({availGear} Gear)", GUILayout.Width(240f), GUILayout.Height(32f)))
            {
                OpenUpgradeShop();
            }
            GUILayout.EndHorizontal();
        }

        private void DrawAreaSection(int actIndex, List<CampaignLevelNodeState> allNodes)
        {
            Color prevColor = GUI.color;
            Color accent = CampaignMapSelectionBuilder.GetAreaAccentColor(actIndex);

            GUILayout.BeginVertical("box", GUILayout.Width(areaSectionWidth), GUILayout.Height(320f));

            GUI.color = accent;
            GUILayout.Label($"<b>AREA {actIndex}: {CampaignMapSelectionBuilder.GetAreaTitle(actIndex)}</b>");
            GUI.color = prevColor;
            GUILayout.Space(10f);

            GUILayout.BeginHorizontal();
            bool drewFirst = false;
            for (int i = 0; i < allNodes.Count; i++)
            {
                CampaignLevelNodeState node = allNodes[i];
                if (node.ActIndex != actIndex) continue;

                if (drewFirst)
                {
                    GUILayout.BeginVertical(GUILayout.Width(24f));
                    GUILayout.Space(95f);
                    GUILayout.Label("──►");
                    GUILayout.EndVertical();
                }

                DrawLevelNodeCard(node);
                drewFirst = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawLevelNodeCard(CampaignLevelNodeState node)
        {
            Color prevColor = GUI.color;
            GUI.color = node.IsUnlocked ? node.AreaAccentColor : new Color(0.65f, 0.65f, 0.65f, 1f);
            GUILayout.BeginVertical("box", GUILayout.Width(182f), GUILayout.Height(240f));
            GUI.color = prevColor;

            GUILayout.Label($"<b>LEVEL {node.LevelNumber}</b>");
            GUILayout.Label(node.DisplayName);
            GUILayout.Space(6f);
            GUILayout.Label($"Stars: <b>{CampaignMapSelectionBuilder.FormatStars(node.EarnedStars)}</b>");
            GUILayout.Label($"Gear Claimed: {node.ClaimedGear}/4");

            string statusText = !node.IsUnlocked
                ? "Status: LOCKED"
                : (node.HasPlayableScene
                    ? (node.IsCompleted ? "Status: CLEARED (Replay)" : "Status: UNLOCKED")
                    : "Status: UNLOCKED (Scene TBD)");
            GUILayout.Label(statusText);

            GUILayout.FlexibleSpace();

            GUI.enabled = node.CanLaunch;
            string btnLabel = !node.IsUnlocked
                ? "LOCKED"
                : (node.HasPlayableScene ? $"Play Lv {node.LevelNumber}" : "Coming Soon");
            if (GUILayout.Button(btnLabel, GUILayout.Height(34f)))
            {
                HandleLevelNodeClick(node);
            }
            GUI.enabled = true;

            GUILayout.EndVertical();
        }

        private void DrawSaveFilesView()
        {
            string modeTitle = saveFilesMode == SaveFilesPanelMode.NewGame
                ? GameSettingsService.GetLocalized("SAVE FILES — NEW GAME", "BERKAS SIMPAN — PERMAINAN BARU")
                : (saveFilesMode == SaveFilesPanelMode.Continue
                    ? GameSettingsService.GetLocalized("SAVE FILES — CONTINUE", "BERKAS SIMPAN — LANJUTKAN")
                    : GameSettingsService.GetLocalized("SAVE FILES — LOAD GAME", "BERKAS SIMPAN — MUAT DATA"));

            GUILayout.Label($"<b>{modeTitle}</b>");
            GUILayout.Space(8f);

            SaveSlotData[] slots = ProgressionSaveStorage.LoadAllSlots();
            for (int i = 0; i < slots.Length; i++)
            {
                SaveSlotData slot = slots[i];
                bool isHighlighted = i == highlightedSaveSlotIndex;
                string badge = isHighlighted ? " [RECENT]" : string.Empty;

                GUILayout.BeginHorizontal("box");
                GUILayout.BeginVertical();
                GUILayout.Label($"<b>Slot {i + 1}{badge}</b>");
                if (slot != null && slot.hasData)
                {
                    GUILayout.Label($"Stars: ★ {slot.GetTotalStarsEarned()}/27  |  Gear: {slot.AvailableGear} (Spent: {slot.totalGearSpent}/36)");
                }
                else
                {
                    GUILayout.Label(GameSettingsService.GetLocalized("Empty Save Slot", "Slot Kosong"));
                }
                GUILayout.EndVertical();

                GUILayout.FlexibleSpace();
                string actionLbl = saveFilesMode == SaveFilesPanelMode.NewGame
                    ? GameSettingsService.GetLocalized("Start New", "Mulai Baru")
                    : (saveFilesMode == SaveFilesPanelMode.Continue
                        ? GameSettingsService.GetLocalized("Continue", "Lanjutkan")
                        : GameSettingsService.GetLocalized("Load Slot", "Muat Slot"));

                if (GUILayout.Button(actionLbl, GUILayout.Width(135f), GUILayout.Height(36f)))
                {
                    if (saveFilesMode == SaveFilesPanelMode.NewGame)
                    {
                        GearProgressionService.ResetSlot(i);
                    }
                    GearProgressionService.SelectSlot(i);
                    GearProgressionService.SaveActiveSlot();
                    ShowMapSelection();
                }

                if (slot != null && slot.hasData)
                {
                    if (GUILayout.Button(GameSettingsService.GetLocalized("Delete", "Hapus"), GUILayout.Width(80f), GUILayout.Height(36f)))
                    {
                        GearProgressionService.ResetSlot(i);
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(GameSettingsService.GetLocalized("Back", "Kembali"), GUILayout.Height(34f)))
            {
                ShowMainMenu();
            }
        }

        private void DrawHelpView()
        {
            GUILayout.Label($"<b>{GameSettingsService.GetLocalized("HOW TO PLAY — CRYSTALFORGE", "CARA BERMAIN — CRYSTALFORGE")}</b>");
            GUILayout.Space(8f);

            GUILayout.BeginVertical("box");
            GUILayout.Label(GameSettingsService.GetLocalized(
                "<b>Controls:</b>\n" +
                "• Placement: B (Basic), A (Archer), C (Cannon), K (Barrack) — Left-Click to Place, Right-Click/Esc to Cancel.\n" +
                "• Waves & Speed: Space / N to start next wave; F or HUD Speed button to cycle 1x -> 1.5x -> 2x.\n" +
                "• Camera: Mouse Scroll or +/- to Zoom In/Out; Left/Right Arrows or Middle-Mouse Drag to Pan.\n" +
                "• Pause: Esc / P to pause or open in-game Options.",
                "<b>Kontrol:</b>\n" +
                "• Penempatan: B (Basic), A (Archer), C (Cannon), K (Barrack) — Klik Kiri untuk pasang, Klik Kanan/Esc batal.\n" +
                "• Gelombang & Kecepatan: Spasi / N mulai wave; F atau tombol Speed untuk 1x -> 1.5x -> 2x.\n" +
                "• Kamera: Scroll Mouse / +/- untuk Zoom; Panah Kiri/Kanan atau Drag Tengah untuk Geser.\n" +
                "• Jeda: Esc / P untuk jeda atau buka Pengaturan."));
            GUILayout.Space(6f);
            GUILayout.Label(GameSettingsService.GetLocalized(
                "<b>Campaign, Gear & Endless:</b>\n" +
                "• Earn 1–3 Stars per level (HP >= 10 for 2★, HP >= 20 for 3★) to claim up to 36 permanent Gear.\n" +
                "• Spend Gear in the Map Selection Upgrade Shop on Max HP Base, Starting Coins, Global Range, Tower Unlocks, and Mastery.\n" +
                "• Weighted Wave PCG adapts dynamically, and losing a level gently reduces wave weight (3 subtle tiers).\n" +
                "• Clear Act bosses (and 2★ all 9 maps for Endless 4) to unlock all 4 Endless Modes with map rotation!",
                "<b>Kampanye, Gear & Endless:</b>\n" +
                "• Raih 1–3 Bintang per level (HP >= 10 untuk 2★, HP >= 20 untuk 3★) hingga total 36 Gear permanen.\n" +
                "• Gunakan Gear di Upgrade Shop untuk Max HP Base, Koin Awal, Jangkauan Global, Buka Tower, dan Mastery.\n" +
                "• Wave PCG berbobot menyesuaikan otomatis; kalah di level menurunkan bobot wave secara halus (3 tingkat).\n" +
                "• Kalahkan bos tiap Act (dan minimal 2★ di semua 9 map untuk Endless 4) untuk membuka 4 Mode Endless!"));
            GUILayout.EndVertical();

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(GameSettingsService.GetLocalized("Back", "Kembali"), GUILayout.Height(34f)))
            {
                ShowMainMenu();
            }
        }

        private void DrawSettingsView()
        {
            string header = GameSettingsService.GetLocalized(
                uiLabels != null ? uiLabels.settingsTitle : "OPTIONS",
                "PENGATURAN");
            string backLbl = GameSettingsService.GetLocalized(
                uiLabels != null ? uiLabels.backButtonLabel : "Back",
                "Kembali");

            GUILayout.Label($"<b>{header}</b>");
            GUILayout.Space(6f);

            // Sound (SFX) Slider + Mute Toggle
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("Sound (SFX)", "Suara (SFX)")}: {(GameSettingsService.IsSfxMuted ? "MUTED" : $"{Mathf.RoundToInt(GameSettingsService.SfxVolume * 100f)}%")}", GUILayout.Width(210f));
            GameSettingsService.SfxVolume = GUILayout.HorizontalSlider(GameSettingsService.SfxVolume, 0f, 1f);
            if (GUILayout.Button(GameSettingsService.IsSfxMuted ? "Unmute" : "Mute", GUILayout.Width(80f)))
                GameSettingsService.IsSfxMuted = !GameSettingsService.IsSfxMuted;
            GUILayout.EndHorizontal();

            // Music (BGM) Slider + Mute Toggle
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("Music (BGM)", "Musik (BGM)")}: {(GameSettingsService.IsMusicMuted ? "MUTED" : $"{Mathf.RoundToInt(GameSettingsService.MusicVolume * 100f)}%")}", GUILayout.Width(210f));
            GameSettingsService.MusicVolume = GUILayout.HorizontalSlider(GameSettingsService.MusicVolume, 0f, 1f);
            if (GUILayout.Button(GameSettingsService.IsMusicMuted ? "Unmute" : "Mute", GUILayout.Width(80f)))
                GameSettingsService.IsMusicMuted = !GameSettingsService.IsMusicMuted;
            GUILayout.EndHorizontal();

            // Master Volume
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("Master Volume", "Volume Utama")}: {Mathf.RoundToInt(GameSettingsService.MasterVolume * 100f)}%", GUILayout.Width(210f));
            GameSettingsService.MasterVolume = GUILayout.HorizontalSlider(GameSettingsService.MasterVolume, 0f, 1f);
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            // Fullscreen & Visual Effects / Screen Shake
            GUILayout.BeginHorizontal();
            GameSettingsService.IsFullscreen = GUILayout.Toggle(GameSettingsService.IsFullscreen, GameSettingsService.GetLocalized(" Fullscreen Mode", " Mode Layar Penuh"));
            GameSettingsService.ScreenShakeEnabled = GUILayout.Toggle(GameSettingsService.ScreenShakeEnabled, GameSettingsService.GetLocalized(" Screen Shake / VFX", " Efek Getar / VFX"));
            GUILayout.EndHorizontal();

            // Language Selector (English / Bahasa Indonesia)
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("Language", "Bahasa")}:", GUILayout.Width(130f));
            if (GUILayout.Button(GameSettingsService.Language == GameLanguage.English ? "[English]" : "English", GUILayout.Height(26f)))
                GameSettingsService.Language = GameLanguage.English;
            if (GUILayout.Button(GameSettingsService.Language == GameLanguage.Indonesian ? "[Bahasa Indonesia]" : "Bahasa Indonesia", GUILayout.Height(26f)))
                GameSettingsService.Language = GameLanguage.Indonesian;
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Camera Sensitivity
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("Camera Sensitivity", "Sensitivitas Kamera")}: {GameSettingsService.CameraSensitivity:F2}x", GUILayout.Width(210f));
            GameSettingsService.CameraSensitivity = GUILayout.HorizontalSlider(GameSettingsService.CameraSensitivity, 0.5f, 2.0f);
            GUILayout.EndHorizontal();

            // Frame Rate Cap
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("FPS Cap", "Batas FPS")}:", GUILayout.Width(130f));
            foreach (int fps in GameSettingsService.FrameRatePresets)
            {
                string lbl = fps <= 0 ? "Unlimited" : $"{fps} FPS";
                bool active = GameSettingsService.TargetFrameRate == fps;
                if (GUILayout.Button(active ? $"[{lbl}]" : lbl, GUILayout.Height(24f)))
                    GameSettingsService.TargetFrameRate = fps;
            }
            GUILayout.EndHorizontal();

            // Preferred Game Speed & Debug Overlay
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{GameSettingsService.GetLocalized("Default Speed", "Kecepatan")}: {GameSettingsService.PreferredGameSpeed:F1}x", GUILayout.Width(150f));
            if (GUILayout.Button("1.0x")) GameSettingsService.PreferredGameSpeed = 1.0f;
            if (GUILayout.Button("1.5x")) GameSettingsService.PreferredGameSpeed = 1.5f;
            if (GUILayout.Button("2.0x")) GameSettingsService.PreferredGameSpeed = 2.0f;
            GUILayout.EndHorizontal();

            GameSettingsService.ShowDebugHudOverlay = GUILayout.Toggle(GameSettingsService.ShowDebugHudOverlay, GameSettingsService.GetLocalized(" Show Prototype Status Overlay", " Tampilkan Overlay Status"));

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(GameSettingsService.GetLocalized("Reset to Default", "Reset ke Default"), GUILayout.Height(30f)))
            {
                GameSettingsService.ResetToDefaults();
            }
            if (GUILayout.Button(backLbl, GUILayout.Height(30f)))
            {
                GameSettingsService.Save();
                ShowMainMenu();
            }
            GUILayout.EndHorizontal();
        }
    }
}
