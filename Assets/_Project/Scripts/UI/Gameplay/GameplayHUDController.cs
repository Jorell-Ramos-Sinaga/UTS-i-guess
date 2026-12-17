using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Crystalforge.Gameplay;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.CameraSystem;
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
    /// <summary>
    /// Modular, placeholder In-Game Gameplay HUD, Pause, Settings, and Tower Upgrade controller.
    /// - Reads all text formats and visual slots from UILabelsConfig & MapCatalogDefinition.
    /// - Dynamically reflects live CoinWallet balance, TowerDefinition costs, and TowerUpgradeTier costs.
    /// - Manages Pause / Resume cleanly (never leaves Time.timeScale = 0 stuck on scene exit/restart or post-game).
    /// </summary>
    public class GameplayHUDController : MonoBehaviour
    {
        [Header("Configurable UI Data Assets")]
        [SerializeField] private UILabelsConfig uiLabels;
        [SerializeField] private MapCatalogDefinition mapCatalog;

        [Header("Observed Gameplay Systems")]
        [SerializeField] private CoinWallet coinWallet;
        [SerializeField] private WaveManager waveManager;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;
        [SerializeField] private LevelCompletionController levelCompletion;
        [SerializeField] private TowerPlacementController placementController;
        [SerializeField] private PrototypeStatusDisplay prototypeStatusDisplay;

        [Header("uGUI Gameplay HUD Panel (Powered by gameplay_ui.png)")]
        [SerializeField] private GameplayHudPanelController hudPanel;

        [Header("Display Settings")]
        [SerializeField] private bool showHud = true;
        [SerializeField] private bool allowPauseHotkey = true;

        [Header("Runtime UI State (Read-Only)")]
        [SerializeField] private bool isPaused;
        [SerializeField] private bool isSettingsOpen;
        [SerializeField] private TowerBase selectedTower;

        private float prePauseTimeScale = 1f;

        public UILabelsConfig Labels => uiLabels;
        public MapCatalogDefinition MapCatalog => mapCatalog;
        public bool IsPaused => isPaused;
        public bool IsSettingsOpen => isSettingsOpen;
        public TowerBase SelectedTower => selectedTower;
        public float CurrentGameplaySpeed => GameplaySpeedController.CurrentSpeedMultiplier;
        public string CurrentGameplaySpeedLabel => GameplaySpeedController.CurrentSpeedLabel;

        public float CycleGameplaySpeed()
        {
            if (isPaused || IsLevelTerminal()) return GameplaySpeedController.CurrentSpeedMultiplier;
            return GameplaySpeedController.CycleSpeed();
        }

        public event Action<bool> OnPauseStateChanged;
        public event Action<TowerBase> OnSelectedTowerChanged;

        private void OnEnable()
        {
            ResolveReferences();
            GameSettingsService.EnsureLoaded();
            GameSettingsService.OnSettingsChanged += HandleSettingsChanged;
            ApplyOverlayVisibilitySetting();
        }

        private void Start()
        {
            ResolveReferences();
            ApplyOverlayVisibilitySetting();
        }

        private void OnDisable()
        {
            GameSettingsService.OnSettingsChanged -= HandleSettingsChanged;
            if (isPaused)
            {
                isPaused = false;
            }
            GameplaySpeedController.ResetToNormalSpeed();
        }

        private void OnDestroy()
        {
            GameplaySpeedController.ResetToNormalSpeed();
        }

        private void Update()
        {
            if (allowPauseHotkey && WasPauseKeyPressed())
            {
                TogglePause();
            }

            if (!isPaused && !IsLevelTerminal() && WasSpeedCycleKeyPressed())
            {
                CycleGameplaySpeed();
            }

            // Clear destroyed tower selection cleanly
            if (selectedTower == null)
            {
                selectedTower = null;
            }
        }

        public void PauseGame()
        {
            if (isPaused) return;
            if (IsLevelTerminal()) return;

            prePauseTimeScale = Time.timeScale > 0.01f ? Time.timeScale : GameSettingsService.PreferredGameSpeed;
            GameplaySpeedController.SetPaused(true);
            isPaused = true;
            isSettingsOpen = false;
            OnPauseStateChanged?.Invoke(true);
        }

        public void ResumeGame()
        {
            if (!isPaused) return;

            isPaused = false;
            isSettingsOpen = false;
            float targetSpeed = GameplaySpeedController.CurrentPresetIndex > 0
                ? GameplaySpeedController.CurrentSpeedMultiplier
                : (GameSettingsService.PreferredGameSpeed > 0.01f ? GameSettingsService.PreferredGameSpeed : prePauseTimeScale);
            GameplaySpeedController.SetPaused(false);
            Time.timeScale = Mathf.Clamp(targetSpeed, 0.5f, 3.0f);
            OnPauseStateChanged?.Invoke(false);
        }

        public void TogglePause()
        {
            if (isPaused) ResumeGame();
            else PauseGame();
        }

        public void OpenOptions()
        {
            OpenSettings();
        }

        public void OpenSettings()
        {
            if (!isPaused && !IsLevelTerminal())
            {
                PauseGame();
            }
            isSettingsOpen = true;
        }

        public void CloseSettings()
        {
            isSettingsOpen = false;
            GameSettingsService.Save();
        }

        public void SelectTower(TowerBase tower)
        {
            selectedTower = tower;
            OnSelectedTowerChanged?.Invoke(selectedTower);
        }

        public void RestartCurrentScene()
        {
            isPaused = false;
            isSettingsOpen = false;
            GameplaySpeedController.ResetToNormalSpeed();
            Scene active = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(active.name)) return;

            if (Application.CanStreamedLevelBeLoaded(active.name))
            {
                SceneManager.LoadScene(active.name);
                return;
            }

#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(active.path) && System.IO.File.Exists(active.path))
            {
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    active.path,
                    new LoadSceneParameters(LoadSceneMode.Single));
            }
#endif
        }

        public bool ReturnToMainMenu()
        {
            MainMenuUIController.ClearPendingNavigation();
            return LoadMainMenuSceneInternal();
        }

        /// <summary>
        /// Returns from gameplay directly to the horizontal Map Selection view (and optionally opens the Gear Upgrade Shop).
        /// </summary>
        public bool ReturnToMapSelection(bool openUpgradeShop = false)
        {
            int focusAct = 0;
            Scene active = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(active.name) &&
                GearProgressionService.Config.TryResolveCampaignLevel(active.name, out CampaignLevelProgressionEntry entry))
            {
                focusAct = entry.actIndex;
            }

            MainMenuUIController.RequestReturnToMapSelection(openUpgradeShop, focusAct);
            return LoadMainMenuSceneInternal();
        }

        private bool LoadMainMenuSceneInternal()
        {
            isPaused = false;
            isSettingsOpen = false;
            GameplaySpeedController.ResetToNormalSpeed();
            string menuScene = mapCatalog != null ? mapCatalog.MainMenuSceneName : "CF_MainMenu";
            if (Application.CanStreamedLevelBeLoaded(menuScene))
            {
                SceneManager.LoadScene(menuScene);
                return true;
            }

#if UNITY_EDITOR
            string menuPath = mapCatalog != null ? mapCatalog.MainMenuScenePath : $"Assets/_Project/Scenes/{menuScene}.unity";
            if (!string.IsNullOrEmpty(menuPath) && System.IO.File.Exists(menuPath))
            {
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    menuPath,
                    new LoadSceneParameters(LoadSceneMode.Single));
                return true;
            }
#endif

            Debug.LogWarning($"[GameplayHUDController] Main menu scene '{menuScene}' is not in Build Settings.");
            return false;
        }

        // Dynamic formatted readouts (always synced to live CoinWallet / ScriptableObject values)
        public string GetFormattedCoinsText()
        {
            int coins = coinWallet != null ? coinWallet.CurrentCoins : 0;
            return uiLabels != null ? uiLabels.FormatCoins(coins) : $"COINS: {coins}";
        }

        public string GetFormattedWaveText()
        {
            int cur = waveManager != null ? waveManager.CurrentWaveNumber : 0;
            int tot = waveManager != null ? waveManager.TotalWaves : 0;
            return uiLabels != null ? uiLabels.FormatWave(cur, tot) : $"WAVE: {cur}/{tot}";
        }

        public string GetFormattedBaseHpText()
        {
            int cur = playerBaseHealth != null ? playerBaseHealth.CurrentHp : 0;
            int max = playerBaseHealth != null ? playerBaseHealth.MaxHp : 0;
            return uiLabels != null ? uiLabels.FormatBaseHp(cur, max) : $"BASE HP: {cur}/{max}";
        }

        public string GetFormattedTowerCostText(TowerDefinition def)
        {
            if (def == null) return string.Empty;
            return uiLabels != null
                ? uiLabels.FormatTowerCost(def.DisplayName, def.PurchaseCost)
                : $"{def.DisplayName} ({def.PurchaseCost}c)";
        }

        public string GetFormattedSelectedUpgradeText()
        {
            if (selectedTower == null || selectedTower.Definition == null) return string.Empty;
            if (selectedTower.IsMaxLevel)
            {
                return uiLabels != null ? uiLabels.maxLevelLabel : "MAX LEVEL";
            }

            if (selectedTower.Definition.TryGetUpgradeTierForLevel(selectedTower.CurrentLevel + 1, out TowerUpgradeTier nextTier))
            {
                return uiLabels != null
                    ? uiLabels.FormatUpgrade(nextTier.targetLevel, nextTier.upgradeCost)
                    : $"Upgrade -> Lv{nextTier.targetLevel} ({nextTier.upgradeCost}c)";
            }

            return string.Empty;
        }

        private void HandleSettingsChanged()
        {
            ApplyOverlayVisibilitySetting();
            if (!isPaused && !IsLevelTerminal())
            {
                Time.timeScale = GameSettingsService.PreferredGameSpeed;
            }
        }

        private void ApplyOverlayVisibilitySetting()
        {
            if (prototypeStatusDisplay != null)
            {
                prototypeStatusDisplay.ShowOverlay = GameSettingsService.ShowDebugHudOverlay;
            }
        }

        private bool IsLevelTerminal()
        {
            return PlayerBaseHealth.IsAnyBaseDefeated
                || LevelCompletionController.IsAnyLevelEnded
                || (levelCompletion != null && levelCompletion.IsTerminalState);
        }

        private void ResolveReferences()
        {
            if (coinWallet == null) coinWallet = CoinWallet.Instance != null ? CoinWallet.Instance : FindAnyObjectByType<CoinWallet>();
            if (waveManager == null) waveManager = FindAnyObjectByType<WaveManager>();
            if (playerBaseHealth == null) playerBaseHealth = PlayerBaseHealth.Instance != null ? PlayerBaseHealth.Instance : FindAnyObjectByType<PlayerBaseHealth>();
            if (levelCompletion == null) levelCompletion = LevelCompletionController.Instance != null ? LevelCompletionController.Instance : FindAnyObjectByType<LevelCompletionController>();
            if (placementController == null) placementController = FindAnyObjectByType<TowerPlacementController>();
            if (prototypeStatusDisplay == null) prototypeStatusDisplay = FindAnyObjectByType<PrototypeStatusDisplay>();
        }

        private void OnGUI()
        {
            if (!showHud) return;
            ResolveReferences();

            if (hudPanel != null)
            {
                if (hudPanel.IsHudHidden) return;
                if (selectedTower != null && !isPaused && !IsLevelTerminal())
                {
                    DrawSelectedTowerPanel();
                }
                if (IsLevelTerminal())
                {
                    DrawEndStateActions();
                }
                return;
            }

            // Legacy OnGUI fallback when no uGUI GameplayHudPanelController is assigned
            float barW = 315f;
            Rect topRight = new Rect(Screen.width - barW - 12f, 12f, barW, 166f);
            GUI.Box(topRight, string.Empty);
            GUILayout.BeginArea(new Rect(topRight.x + 10f, topRight.y + 8f, topRight.width - 20f, topRight.height - 16f));
            GUILayout.Label($"<b>{GetFormattedCoinsText()}</b>   |   {GetFormattedBaseHpText()}");
            GUILayout.Label($"{GetFormattedWaveText()}   |   Speed: <b>{GameplaySpeedController.CurrentSpeedLabel}</b>");

            GUILayout.BeginHorizontal();
            if (waveManager != null && waveManager.CanStartNextWave && !isPaused)
            {
                string startLbl = uiLabels != null ? uiLabels.startWaveLabel : "Start Wave";
                if (GUILayout.Button(startLbl, GUILayout.Height(26f)))
                {
                    waveManager.TryStartNextWave();
                }
            }
            if (!isPaused && !IsLevelTerminal() && GUILayout.Button($"Speed {GameplaySpeedController.CurrentSpeedLabel}", GUILayout.Height(26f)))
            {
                CycleGameplaySpeed();
            }
            string pauseLbl = isPaused
                ? (uiLabels != null ? uiLabels.resumeButtonLabel : "Resume")
                : (uiLabels != null ? uiLabels.pauseButtonLabel : "Pause");
            if (!IsLevelTerminal() && GUILayout.Button(pauseLbl, GUILayout.Height(26f)))
            {
                TogglePause();
            }
            string setLbl = uiLabels != null ? uiLabels.settingsButtonLabel : "Settings";
            if (GUILayout.Button(setLbl, GUILayout.Height(26f)))
            {
                OpenSettings();
            }
            GUILayout.EndHorizontal();

            // Camera Pan & Zoom quick controls
            GameplayCameraController camCtrl = GameplayCameraController.Instance;
            if (camCtrl != null && !isPaused)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("◀ Pan", GUILayout.Height(22f))) camCtrl.PanLeft();
                if (GUILayout.Button("Pan ▶", GUILayout.Height(22f))) camCtrl.PanRight();
                if (GUILayout.Button("Zoom -", GUILayout.Height(22f))) camCtrl.ZoomOut();
                if (GUILayout.Button("Zoom +", GUILayout.Height(22f))) camCtrl.ZoomIn();
                if (GUILayout.Button("Reset", GUILayout.Height(22f))) camCtrl.ResetCamera();
                GUILayout.EndHorizontal();
            }

            // Dynamic Tower Build Bar (reads live costs from TowerDefinition)
            if (placementController != null && !isPaused && !IsLevelTerminal())
            {
                GUILayout.BeginHorizontal();
                if (placementController.ArcherTowerDefinition != null && GUILayout.Button(GetFormattedTowerCostText(placementController.ArcherTowerDefinition)))
                {
                    placementController.SelectArcherTower();
                }
                if (placementController.CannonTowerDefinition != null && GUILayout.Button(GetFormattedTowerCostText(placementController.CannonTowerDefinition)))
                {
                    placementController.SelectCannonTower();
                }
                if (placementController.BarrackTowerDefinition != null && GUILayout.Button(GetFormattedTowerCostText(placementController.BarrackTowerDefinition)))
                {
                    placementController.SelectBarrackTower();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndArea();

            // Optional Selected Tower Upgrade Panel
            if (selectedTower != null && !isPaused && !IsLevelTerminal())
            {
                DrawSelectedTowerPanel();
            }

            // Pause / Settings Modal
            if (isPaused || isSettingsOpen)
            {
                DrawPauseOrSettingsModal();
            }
            else if (IsLevelTerminal())
            {
                DrawEndStateActions();
            }
        }

        private void DrawSelectedTowerPanel()
        {
            Rect r = new Rect(Screen.width - 302f, 150f, 290f, 105f);
            GUI.Box(r, string.Empty);
            GUILayout.BeginArea(new Rect(r.x + 10f, r.y + 8f, r.width - 20f, r.height - 16f));
            string tName = selectedTower.Definition != null ? selectedTower.Definition.DisplayName : selectedTower.name;
            GUILayout.Label($"<b>{tName} (Lv{selectedTower.CurrentLevel}/{selectedTower.MaxLevel})</b>");
            if (!selectedTower.IsMaxLevel)
            {
                if (GUILayout.Button(GetFormattedSelectedUpgradeText(), GUILayout.Height(26f)))
                {
                    selectedTower.TryUpgrade(out _);
                }
            }
            else
            {
                GUILayout.Label(uiLabels != null ? uiLabels.maxLevelLabel : "MAX LEVEL");
            }
            if (selectedTower.IsCannonBlastUnlocked && !selectedTower.IsCannonBlastUpgraded)
            {
                int cost = selectedTower.Definition.CannonBlastConfig.skillUpgradeCost;
                if (GUILayout.Button($"Upgrade Cannon Blast ({cost}c)", GUILayout.Height(24f)))
                {
                    selectedTower.TryUpgradeCannonBlastSkill(out _);
                }
            }
            else if (selectedTower.IsArcherSkillUnlocked && !selectedTower.IsArcherSkillUpgraded)
            {
                int cost = selectedTower.Definition.ArcherEnhancementConfig.skillUpgradeCost;
                if (GUILayout.Button($"Upgrade {selectedTower.Definition.ArcherEnhancementConfig.skillMode} ({cost}c)", GUILayout.Height(24f)))
                {
                    selectedTower.TryUpgradeArcherSkill(out _);
                }
            }
            GUILayout.EndArea();
        }

        private void DrawPauseOrSettingsModal()
        {
            float w = 360f, h = isSettingsOpen ? 310f : 210f;
            Rect modal = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            GUI.Box(modal, string.Empty);
            GUILayout.BeginArea(new Rect(modal.x + 18f, modal.y + 14f, modal.width - 36f, modal.height - 28f));

            if (isSettingsOpen)
            {
                GUILayout.Label($"<b>{(uiLabels != null ? uiLabels.settingsTitle : "SETTINGS")}</b>");
                GUILayout.Label($"Master Volume: {Mathf.RoundToInt(GameSettingsService.MasterVolume * 100f)}%");
                GameSettingsService.MasterVolume = GUILayout.HorizontalSlider(GameSettingsService.MasterVolume, 0f, 1f);
                GUILayout.Label($"Music Volume: {Mathf.RoundToInt(GameSettingsService.MusicVolume * 100f)}%");
                GameSettingsService.MusicVolume = GUILayout.HorizontalSlider(GameSettingsService.MusicVolume, 0f, 1f);
                GUILayout.Label($"SFX Volume: {Mathf.RoundToInt(GameSettingsService.SfxVolume * 100f)}%");
                GameSettingsService.SfxVolume = GUILayout.HorizontalSlider(GameSettingsService.SfxVolume, 0f, 1f);

                GUILayout.Label($"Game Speed: {GameSettingsService.PreferredGameSpeed:F1}x");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("1.0x")) GameSettingsService.PreferredGameSpeed = 1.0f;
                if (GUILayout.Button("1.5x")) GameSettingsService.PreferredGameSpeed = 1.5f;
                if (GUILayout.Button("2.0x")) GameSettingsService.PreferredGameSpeed = 2.0f;
                GUILayout.EndHorizontal();

                GameSettingsService.ShowDebugHudOverlay = GUILayout.Toggle(GameSettingsService.ShowDebugHudOverlay, "Show Prototype Status Overlay");

                GUILayout.FlexibleSpace();
                if (GUILayout.Button(uiLabels != null ? uiLabels.backButtonLabel : "Back", GUILayout.Height(30f)))
                {
                    CloseSettings();
                }
            }
            else
            {
                GUILayout.Label($"<b>{(uiLabels != null ? uiLabels.pausedTitle : GameSettingsService.GetLocalized("GAME PAUSED", "PERMAINAN DIJEDA"))}</b>");
                GUILayout.Space(8f);
                if (GUILayout.Button(GameSettingsService.GetLocalized("Resume", "Lanjutkan"), GUILayout.Height(32f)))
                {
                    ResumeGame();
                }
                if (GUILayout.Button(GameSettingsService.GetLocalized("Options", "Pengaturan"), GUILayout.Height(30f)))
                {
                    OpenOptions();
                }
                if (GUILayout.Button(uiLabels != null ? uiLabels.restartButtonLabel : GameSettingsService.GetLocalized("Restart Map", "Ulangi Peta"), GUILayout.Height(30f)))
                {
                    RestartCurrentScene();
                }
                if (GUILayout.Button(GameSettingsService.GetLocalized("Main Menu", "Menu Utama"), GUILayout.Height(30f)))
                {
                    ReturnToMainMenu();
                }
            }

            GUILayout.EndArea();
        }

        private void DrawEndStateActions()
        {
            bool isVictory = levelCompletion != null && levelCompletion.IsVictory;
            bool hasReward = isVictory && levelCompletion.HasRecordedVictoryReward;

            float w = 340f;
            float h = hasReward ? 210f : 165f;
            Rect r = new Rect((Screen.width - w) * 0.5f, Screen.height - h - 48f, w, h);
            GUI.Box(r, string.Empty);
            GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 10f, r.width - 28f, r.height - 20f));

            string title = isVictory
                ? (uiLabels != null ? uiLabels.victoryTitle : "VICTORY!")
                : (uiLabels != null ? uiLabels.defeatTitle : "DEFEAT");
            GUILayout.Label($"<b>{title}</b>");

            if (hasReward)
            {
                LevelVictoryRewardResult rew = levelCompletion.LastVictoryReward;
                string starsStr = CampaignMapSelectionBuilder.FormatStars(rew.EarnedStars);
                GUILayout.Label($"Stars Earned: <b>{starsStr}</b>   (Best: {rew.NewBestStars}/3)");
                string gearNote = rew.NewlyClaimedGear > 0
                    ? $"+{rew.NewlyClaimedGear} Gear Claimed!"
                    : "+0 Gear (Tier already claimed)";
                GUILayout.Label($"{gearNote}   |   Available Gear: <b>{rew.AvailableGearAfter}</b>");
                GUILayout.Space(4f);
            }

            string mapSelLbl = uiLabels != null && !string.IsNullOrEmpty(uiLabels.mapSelectionButtonLabel)
                ? uiLabels.mapSelectionButtonLabel
                : "Map Selection";
            string shopLbl = uiLabels != null && !string.IsNullOrEmpty(uiLabels.upgradeShopButtonLabel)
                ? uiLabels.upgradeShopButtonLabel
                : "Upgrade Shop";

            if (GUILayout.Button(mapSelLbl, GUILayout.Height(28f)))
            {
                ReturnToMapSelection(openUpgradeShop: false);
            }
            if (GearProgressionService.HasActiveSlot &&
                GUILayout.Button($"{shopLbl} (Gear: {GearProgressionService.AvailableGear})", GUILayout.Height(28f)))
            {
                ReturnToMapSelection(openUpgradeShop: true);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(uiLabels != null ? uiLabels.restartButtonLabel : "Restart Map", GUILayout.Height(28f)))
            {
                RestartCurrentScene();
            }
            if (GUILayout.Button(uiLabels != null ? uiLabels.mainMenuButtonLabel : "Main Menu", GUILayout.Height(28f)))
            {
                ReturnToMainMenu();
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private static bool WasPauseKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P);
#endif
        }

        private static bool WasSpeedCycleKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && kb.fKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F);
#endif
        }
    }
}
