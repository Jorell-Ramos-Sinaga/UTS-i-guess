using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Crystalforge.Gameplay;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.UI
{
    public enum MainMenuViewState
    {
        MainMenu = 0,
        MapSelection = 1,
        Settings = 2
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

        public float ReferenceWidth => referenceWidth;
        public float ReferenceHeight => referenceHeight;
        public float LastAppliedUiScale { get; private set; } = 1f;
        public Rect LastFramedPanelRect { get; private set; }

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

                ShowMapSelection();
                if (focusAct >= 1 && focusAct <= 3)
                {
                    ScrollToArea(focusAct);
                }
                if (openShop)
                {
                    OpenUpgradeShop();
                }
            }
        }

        public void ShowMainMenu()
        {
            CloseUpgradeShop();
            SetView(MainMenuViewState.MainMenu);
        }

        public void ShowMapSelection()
        {
            EnsureActiveSaveSlot();
            lastMapSelectionFeedback = string.Empty;
            SetView(MainMenuViewState.MapSelection);
        }

        public void ShowSettings()
        {
            CloseUpgradeShop();
            SetView(MainMenuViewState.Settings);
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
        }

        public void CloseUpgradeShop()
        {
            if (upgradeShop != null)
            {
                upgradeShop.CloseShop();
            }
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
        }

        public void ScrollRight(float stepOverride = -1f)
        {
            float step = stepOverride > 0f ? stepOverride : horizontalScrollStep;
            float maxScroll = Mathf.Max(0f, areaSectionWidth * 2.2f);
            mapScrollPosition.x = Mathf.Min(maxScroll, mapScrollPosition.x + step);
        }

        public void ScrollToArea(int actIndex)
        {
            int clamped = Mathf.Clamp(actIndex, 1, 3);
            mapScrollPosition.x = (clamped - 1) * areaSectionWidth;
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
            if (currentView == view) return;
            currentView = view;
            OnViewChanged?.Invoke(currentView);
        }

        private void OnGUI()
        {
            if (!showPlaceholderGui) return;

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

        private void DrawSettingsView()
        {
            string header = uiLabels != null ? uiLabels.settingsTitle : "SETTINGS";
            string backLbl = uiLabels != null ? uiLabels.backButtonLabel : "Back";

            GUILayout.Label($"<b>{header}</b>");
            GUILayout.Space(8f);

            GUILayout.Label($"Master Volume: {Mathf.RoundToInt(GameSettingsService.MasterVolume * 100f)}%");
            GameSettingsService.MasterVolume = GUILayout.HorizontalSlider(GameSettingsService.MasterVolume, 0f, 1f);

            GUILayout.Label($"Music Volume: {Mathf.RoundToInt(GameSettingsService.MusicVolume * 100f)}%");
            GameSettingsService.MusicVolume = GUILayout.HorizontalSlider(GameSettingsService.MusicVolume, 0f, 1f);

            GUILayout.Label($"SFX Volume: {Mathf.RoundToInt(GameSettingsService.SfxVolume * 100f)}%");
            GameSettingsService.SfxVolume = GUILayout.HorizontalSlider(GameSettingsService.SfxVolume, 0f, 1f);

            GUILayout.Space(6f);
            GUILayout.Label($"Preferred Game Speed: {GameSettingsService.PreferredGameSpeed:F1}x");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1.0x")) GameSettingsService.PreferredGameSpeed = 1.0f;
            if (GUILayout.Button("1.5x")) GameSettingsService.PreferredGameSpeed = 1.5f;
            if (GUILayout.Button("2.0x")) GameSettingsService.PreferredGameSpeed = 2.0f;
            GUILayout.EndHorizontal();

            GameSettingsService.ShowDebugHudOverlay = GUILayout.Toggle(GameSettingsService.ShowDebugHudOverlay, "Show Prototype Status Overlay");

            GUILayout.Space(10f);
            if (GUILayout.Button("Reset Settings to Defaults", GUILayout.Height(28f)))
            {
                GameSettingsService.ResetToDefaults();
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(backLbl, GUILayout.Height(32f)))
            {
                GameSettingsService.Save();
                ShowMainMenu();
            }
        }
    }
}
