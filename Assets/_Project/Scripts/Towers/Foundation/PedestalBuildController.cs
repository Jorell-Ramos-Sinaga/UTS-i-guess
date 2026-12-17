using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using Crystalforge.Gameplay.CameraSystem;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.Towers
{
    public enum BuildMenuMode
    {
        None = 0,
        PedestalSideTower = 1,
        PathTower = 2,
        PlacedTower = 3
    }

    public readonly struct BuildMenuOptionState
    {
        public string TowerId { get; }
        public string DisplayName { get; }
        public TowerDefinition Definition { get; }
        public bool IsUnlocked { get; }
        public int Cost { get; }
        public bool CanAfford { get; }
        public bool IsPathTower { get; }

        public BuildMenuOptionState(string towerId, string displayName, TowerDefinition definition, bool isUnlocked, int cost, bool canAfford, bool isPathTower)
        {
            TowerId = towerId;
            DisplayName = displayName;
            Definition = definition;
            IsUnlocked = isUnlocked;
            Cost = cost;
            CanAfford = canAfford;
            IsPathTower = isPathTower;
        }
    }

    /// <summary>
    /// Handles clicking 3D Stone Pedestals (Side Towers), valid Path tiles (Path Towers like Barrack),
    /// and placed towers (Tower Inspection UI: Live Stats, 3-Choice Stat Upgrade Popup, Level+Gear Gated
    /// Unlock/Upgrade Skill, and Demolish):
    /// - Uses sliced icon sprites from upgrade_ui and gameplay_ui.
    /// - Automatically engages 0.05x slow-motion time scale while Build OR Tower Upgrade UI is open,
    ///   and restores normal/selected gameplay speed cleanly on close.
    /// </summary>
    public class PedestalBuildController : MonoBehaviour
    {
        [Header("Scene References (Auto-Resolved if Unassigned)")]
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private MapPathTopology mapPathTopology;
        [SerializeField] private TowerPlacementController placementController;
        [SerializeField] private CoinWallet coinWallet;
        [SerializeField] private Camera targetCamera;

        [Header("Tower Catalog (Side & Path)")]
        [SerializeField] private List<TowerDefinition> sideTowerDefinitions = new List<TowerDefinition>();
        [SerializeField] private List<TowerDefinition> pathTowerDefinitions = new List<TowerDefinition>();

        [Header("UI Icon Sprites (upgrade_ui & gameplay_ui)")]
        [SerializeField] private Sprite iconRange;
        [SerializeField] private Sprite iconDamage;
        [SerializeField] private Sprite iconAttackSpeed;
        [SerializeField] private Sprite iconDefenseHp;
        [SerializeField] private Sprite iconDuration;
        [SerializeField] private Sprite iconUpgradeArrows;
        [SerializeField] private Sprite iconSkillBook;
        [SerializeField] private Sprite iconCoins;
        [SerializeField] private Sprite iconDemolish;

        [Header("Slow-Motion Settings")]
        [SerializeField] private bool enableSlowMotionOnMenuOpen = true;
        [Range(0.02f, 1.0f)]
        [SerializeField] private float buildMenuTimeScale = 0.05f;

        private BuildMenuMode currentMode = BuildMenuMode.None;
        private Vector2Int selectedCoord;
        private TowerPedestalSlot selectedPedestal;
        private TowerBase selectedTower;
        private string lastFeedback = string.Empty;
        private float feedbackTimer;
        private readonly List<BuildMenuOptionState> currentOptions = new List<BuildMenuOptionState>();

        // Runtime uGUI Scrollable Build / Inspection Panel, Info Popup & 3-Choice Upgrade Popup
        private Canvas buildUiCanvas;
        private GameObject buildPanelRoot;
        private TMP_Text panelTitleText;
        private TMP_Text slowMoBadgeText;
        private ScrollRect optionsScrollRect;
        private Transform optionsContentRoot;

        private GameObject infoPopupRoot;
        private Image infoPreviewImage;
        private TMP_Text infoTitleText;
        private TMP_Text infoSubtitleText;
        private TMP_Text infoBodyText;

        private GameObject upgradeChoicePopupRoot;
        private Transform upgradeChoicesContainer;
        private TMP_Text upgradeChoiceHeaderText;

        private GameObject feedbackToastRoot;
        private TMP_Text feedbackToastText;
        private bool isInfoPanelOpen;
        private bool isUpgradeChoicePopupOpen;

        private static readonly Dictionary<string, Sprite> PreviewSpriteCache = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        public BuildMenuMode CurrentMode => currentMode;
        public bool IsBuildMenuOpen => currentMode != BuildMenuMode.None;
        public bool IsInfoPanelOpen => isInfoPanelOpen;
        public bool IsUpgradeChoicePopupOpen => isUpgradeChoicePopupOpen;
        public Vector2Int SelectedCoordinate => selectedCoord;
        public TowerBase SelectedTower => selectedTower;
        public string LastFeedback => lastFeedback;
        public IReadOnlyList<BuildMenuOptionState> CurrentOptions => currentOptions;
        public ScrollRect OptionsScrollRect => optionsScrollRect;
        public GameObject BuildPanelRoot => buildPanelRoot;
        public GameObject InfoPopupRoot => infoPopupRoot;
        public GameObject UpgradeChoicePopupRoot => upgradeChoicePopupRoot;

        private void Awake()
        {
            ResolveDependencies();
            EnsureIconsLoaded();
            EnsureBuildUiCreated();
        }

        private void Start()
        {
            ResolveDependencies();
            EnsureIconsLoaded();
            EnsureBuildUiCreated();
        }

        private void OnDisable()
        {
            if (IsBuildMenuOpen)
            {
                GameplaySpeedController.SetBuildMenuSlowMo(false);
            }
        }

        private void OnDestroy()
        {
            GameplaySpeedController.SetBuildMenuSlowMo(false);
            if (buildUiCanvas != null)
            {
                Destroy(buildUiCanvas.gameObject);
            }
        }

        private void ResolveDependencies()
        {
            if (arenaGrid == null) arenaGrid = FindAnyObjectByType<ArenaGrid>();
            if (mapPathTopology == null) mapPathTopology = FindAnyObjectByType<MapPathTopology>();
            if (placementController == null) placementController = FindAnyObjectByType<TowerPlacementController>();
            if (coinWallet == null) coinWallet = FindAnyObjectByType<CoinWallet>();
            if (targetCamera == null) targetCamera = Camera.main;

            if (sideTowerDefinitions.Count == 0 && placementController != null)
            {
                if (placementController.ArcherTowerDefinition != null) sideTowerDefinitions.Add(placementController.ArcherTowerDefinition);
                if (placementController.CannonTowerDefinition != null) sideTowerDefinitions.Add(placementController.CannonTowerDefinition);
            }
            if (pathTowerDefinitions.Count == 0 && placementController != null)
            {
                if (placementController.BarrackTowerDefinition != null) pathTowerDefinitions.Add(placementController.BarrackTowerDefinition);
            }
        }

        private void EnsureIconsLoaded()
        {
#if UNITY_EDITOR
            const string upgDir = "Assets/_Project/Textures/UI/SlicedUpgradeUI/";
            if (iconRange == null) iconRange = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_range.png");
            if (iconDamage == null) iconDamage = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_damage.png");
            if (iconAttackSpeed == null) iconAttackSpeed = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_attack_speed.png");
            if (iconDefenseHp == null) iconDefenseHp = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_defense_hp.png");
            if (iconDuration == null) iconDuration = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_duration.png");
            if (iconUpgradeArrows == null) iconUpgradeArrows = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_upgrade_arrows.png");
            if (iconSkillBook == null) iconSkillBook = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_skill_book.png");
            if (iconCoins == null) iconCoins = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_coins.png");
            if (iconDemolish == null) iconDemolish = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(upgDir + "icon_forge.png");
#endif
        }

        private Sprite GetIconByKey(string key)
        {
            EnsureIconsLoaded();
            switch (key)
            {
                case "icon_range": return iconRange;
                case "icon_damage": return iconDamage;
                case "icon_attack_speed": return iconAttackSpeed;
                case "icon_defense_hp": return iconDefenseHp;
                case "icon_duration": return iconDuration;
                case "icon_upgrade_arrows": return iconUpgradeArrows;
                case "icon_skill_book": return iconSkillBook;
                case "icon_coins": return iconCoins;
                case "icon_forge": return iconDemolish;
                default: return iconUpgradeArrows;
            }
        }

        private void Update()
        {
            if (feedbackTimer > 0f)
            {
                feedbackTimer -= Time.unscaledDeltaTime;
                if (feedbackTimer <= 0f)
                {
                    lastFeedback = string.Empty;
                    if (feedbackToastRoot != null) feedbackToastRoot.SetActive(false);
                }
            }

            if (GameplaySpeedController.IsPaused) return;

            if (WasRightClickOrEscapePressed() && IsBuildMenuOpen)
            {
                if (isUpgradeChoicePopupOpen) CloseUpgradeChoicePopup();
                else if (isInfoPanelOpen) CloseInfoPanel();
                else CloseBuildMenu();
                return;
            }

            if (WasLeftClickPressed() && !IsPointerOverUi() && !GameplayCameraController.IsDraggingCamera)
            {
                HandleWorldClick();
            }
        }

        private void HandleWorldClick()
        {
            ResolveDependencies();
            if (targetCamera == null || arenaGrid == null) return;

            Vector2 screenPos = GetPointerScreenPosition();
            Ray ray = targetCamera.ScreenPointToRay(screenPos);

            // 1. Check direct hit on a placed TowerBase (Tower Inspection UI) or 3D TowerPedestalSlot first
            if (Physics.Raycast(ray, out RaycastHit hit, 350f))
            {
                TowerBase existingTower = hit.collider.GetComponentInParent<TowerBase>();
                if (existingTower != null)
                {
                    OpenTowerMenu(existingTower);
                    return;
                }

                TowerPedestalSlot pedestal = hit.collider.GetComponentInParent<TowerPedestalSlot>();
                if (pedestal != null)
                {
                    OpenPedestalMenu(pedestal);
                    return;
                }
            }

            // 2. Intersect ground plane (Y = 0) to check clickable Path tiles (e.g., Barrack)
            Plane ground = new Plane(Vector3.up, Vector3.zero);
            if (ground.Raycast(ray, out float enter))
            {
                Vector3 worldPos = ray.GetPoint(enter);
                if (arenaGrid.TryWorldToGrid(worldPos, out Vector2Int coord))
                {
                    GridCell cell = arenaGrid.GetCell(coord);
                    if (cell != null && cell.CellType == GridCellType.Path)
                    {
                        OpenPathMenu(coord);
                        return;
                    }
                }
            }

            CloseBuildMenu();
        }

        public bool OpenPedestalMenu(TowerPedestalSlot pedestal)
        {
            ResolveDependencies();
            EnsureBuildUiCreated();
            if (pedestal == null || arenaGrid == null) return false;
            if (pedestal.IsOccupied(arenaGrid))
            {
                if (pedestal.AttachedTower != null)
                {
                    return OpenTowerMenu(pedestal.AttachedTower);
                }
                SetFeedback("Pedestal already has a tower.");
                return false;
            }

            selectedPedestal = pedestal;
            selectedTower = null;
            selectedCoord = pedestal.GridCoordinate;
            currentMode = BuildMenuMode.PedestalSideTower;
            isInfoPanelOpen = false;
            isUpgradeChoicePopupOpen = false;
            RebuildOptions(sideTowerDefinitions, isSideMenu: true);
            EngageSlowMotionIfEnabled();
            RefreshBuildUi();
            return true;
        }

        public bool OpenPathMenu(Vector2Int coord)
        {
            ResolveDependencies();
            EnsureBuildUiCreated();
            if (arenaGrid == null) return false;

            GridCell cell = arenaGrid.GetCell(coord);
            if (cell == null || cell.CellType != GridCellType.Path) return false;

            if (cell.IsOccupied)
            {
                SetFeedback("Path tile is already occupied.");
                return false;
            }

            if (IsTooCloseToStartOrBase(coord, minDistance: 2))
            {
                SetFeedback("Cannot build on path within 2 tiles of Start or Base.");
                CloseBuildMenu();
                return false;
            }

            selectedPedestal = null;
            selectedTower = null;
            selectedCoord = coord;
            currentMode = BuildMenuMode.PathTower;
            isInfoPanelOpen = false;
            isUpgradeChoicePopupOpen = false;
            RebuildOptions(pathTowerDefinitions, isSideMenu: false);
            EngageSlowMotionIfEnabled();
            RefreshBuildUi();
            return true;
        }

        public bool OpenTowerMenu(TowerBase tower)
        {
            ResolveDependencies();
            EnsureBuildUiCreated();
            if (tower == null) return false;
            currentMode = BuildMenuMode.PlacedTower;
            selectedTower = tower;
            selectedPedestal = null;
            selectedCoord = tower.OccupiedCoordinate;
            isInfoPanelOpen = false;
            isUpgradeChoicePopupOpen = false;
            currentOptions.Clear();
            EngageSlowMotionIfEnabled();
            RefreshBuildUi();
            return true;
        }

        public bool IsTooCloseToStartOrBase(Vector2Int coord, int minDistance = 2)
        {
            if (arenaGrid == null) return false;
            int threshold = Mathf.Max(1, minDistance);

            var endpoints = new List<Vector3>(8);
            if (mapPathTopology != null)
            {
                mapPathTopology.CollectProtectedEndpointWorldPositions(endpoints);
            }

            for (int i = 0; i < endpoints.Count; i++)
            {
                if (arenaGrid.TryWorldToGrid(endpoints[i], out Vector2Int ep))
                {
                    int chebyshev = Mathf.Max(Mathf.Abs(coord.x - ep.x), Mathf.Abs(coord.y - ep.y));
                    if (chebyshev < threshold) return true;
                }
            }

            return false;
        }

        public bool TryBuildOption(int optionIndex)
        {
            ResolveDependencies();
            if (!IsBuildMenuOpen || optionIndex < 0 || optionIndex >= currentOptions.Count) return false;
            BuildMenuOptionState opt = currentOptions[optionIndex];

            if (!opt.IsUnlocked || opt.Definition == null)
            {
                SetFeedback($"{opt.DisplayName} is LOCKED (unlock in Upgrade Shop).");
                return false;
            }

            if (currentMode == BuildMenuMode.PathTower && IsTooCloseToStartOrBase(selectedCoord, minDistance: 2))
            {
                SetFeedback("Cannot build on path within 2 tiles of Start or Base.");
                return false;
            }

            if (placementController == null) return false;
            if (!placementController.SelectTower(opt.Definition))
            {
                SetFeedback($"Cannot select {opt.DisplayName}.");
                return false;
            }

            Vector3 worldPos = arenaGrid.GridToWorldCenter(selectedCoord);
            PlacementValidationResult validation = placementController.UpdatePreviewAtWorldPosition(worldPos);
            TowerBase placedTower = validation.IsValid ? placementController.TryPlaceAtWorldPosition(worldPos) : null;
            placementController.CancelPlacement();

            if (placedTower != null)
            {
                if (selectedPedestal != null) selectedPedestal.HideForTower(placedTower);
                SetFeedback($"Built {opt.DisplayName}!");
                CloseBuildMenu();
                return true;
            }

            PlacementRejectionReason reason = validation.RejectionReason;
            SetFeedback(reason == PlacementRejectionReason.InsufficientCoins
                ? $"Not enough coins for {opt.DisplayName} ({opt.Cost}c)."
                : $"Cannot build {opt.DisplayName}: {reason}");
            return false;
        }

        public bool OpenUpgradeChoicePopup()
        {
            if (currentMode != BuildMenuMode.PlacedTower || selectedTower == null) return false;
            EnsureBuildUiCreated();
            isUpgradeChoicePopupOpen = true;
            RefreshUpgradeChoicePopup();
            if (upgradeChoicePopupRoot != null) upgradeChoicePopupRoot.SetActive(true);
            return true;
        }

        public void CloseUpgradeChoicePopup()
        {
            isUpgradeChoicePopupOpen = false;
            if (upgradeChoicePopupRoot != null) upgradeChoicePopupRoot.SetActive(false);
        }

        public bool TryPurchaseStatChoice(int choiceIndex)
        {
            if (currentMode != BuildMenuMode.PlacedTower || selectedTower == null) return false;
            var choices = selectedTower.GetThreeStatUpgradeChoices();
            if (choiceIndex < 0 || choiceIndex >= choices.Length) return false;

            if (selectedTower.TryPurchaseStatUpgradeChoice(choiceIndex, coinWallet))
            {
                SetFeedback($"Upgraded: {choices[choiceIndex].Title}!");
                CloseUpgradeChoicePopup();
                RefreshBuildUi();
                return true;
            }

            SetFeedback($"Not enough coins ({choices[choiceIndex].Cost}c needed).");
            return false;
        }

        public bool TryPurchaseSelectedTowerSkill()
        {
            if (currentMode != BuildMenuMode.PlacedTower || selectedTower == null) return false;
            selectedTower.GetSkillGateState(out string title, out string lockReason, out int cost, out bool canPurchase, out _, out bool isMaxed);
            if (isMaxed)
            {
                SetFeedback("Skill is already at maximum tier.");
                return false;
            }
            if (!canPurchase)
            {
                SetFeedback(lockReason);
                return false;
            }

            if (selectedTower.TryPurchaseTowerSkill(coinWallet))
            {
                SetFeedback($"{title} Complete!");
                RefreshBuildUi();
                return true;
            }

            SetFeedback($"Not enough coins for {title} ({cost}c).");
            return false;
        }

        public bool TrySellSelectedTower()
        {
            if (currentMode != BuildMenuMode.PlacedTower || selectedTower == null) return false;
            string nameLabel = selectedTower.Definition != null ? selectedTower.Definition.DisplayName : selectedTower.name;
            bool sold = selectedTower.TrySellTower(0.7f, coinWallet, placementController, arenaGrid);
            if (sold)
            {
                SetFeedback($"Demolished {nameLabel}!");
                CloseBuildMenu();
            }
            return sold;
        }

        public bool OpenInfoForOption(int optionIndex)
        {
            if (optionIndex < 0 || optionIndex >= currentOptions.Count) return false;
            EnsureBuildUiCreated();
            isInfoPanelOpen = true;
            BuildMenuOptionState opt = currentOptions[optionIndex];

            if (infoPreviewImage != null) infoPreviewImage.sprite = GetOrCreatePreviewSprite(opt.TowerId, opt.IsPathTower);
            if (infoTitleText != null) infoTitleText.text = opt.DisplayName.ToUpperInvariant();
            string role = opt.IsPathTower ? "PATH TOWER" : "SIDE TOWER";
            string status = opt.IsUnlocked ? $"Cost: {opt.Cost} Coins" : "STATUS: LOCKED (Unlock in Upgrade Shop)";
            if (infoSubtitleText != null) infoSubtitleText.text = $"{role}  |  {status}";
            if (infoBodyText != null) infoBodyText.text = BuildTowerExplanation(opt);
            if (infoPopupRoot != null) infoPopupRoot.SetActive(true);
            return true;
        }

        public void CloseInfoPanel()
        {
            isInfoPanelOpen = false;
            if (infoPopupRoot != null) infoPopupRoot.SetActive(false);
        }

        public void CloseBuildMenu()
        {
            currentMode = BuildMenuMode.None;
            selectedPedestal = null;
            selectedTower = null;
            isInfoPanelOpen = false;
            isUpgradeChoicePopupOpen = false;
            currentOptions.Clear();

            if (buildPanelRoot != null) buildPanelRoot.SetActive(false);
            if (infoPopupRoot != null) infoPopupRoot.SetActive(false);
            if (upgradeChoicePopupRoot != null) upgradeChoicePopupRoot.SetActive(false);
            GameplaySpeedController.SetBuildMenuSlowMo(false);
        }

        private void EngageSlowMotionIfEnabled()
        {
            if (enableSlowMotionOnMenuOpen)
            {
                GameplaySpeedController.SetBuildMenuSlowMo(true, buildMenuTimeScale);
            }
        }

        private void RebuildOptions(List<TowerDefinition> defs, bool isSideMenu)
        {
            currentOptions.Clear();
            int coins = coinWallet != null ? coinWallet.CurrentCoins : 0;

            var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (defs != null)
            {
                for (int i = 0; i < defs.Count; i++)
                {
                    TowerDefinition def = defs[i];
                    if (def == null) continue;
                    string id = string.IsNullOrEmpty(def.TowerId) ? def.name : def.TowerId;
                    addedIds.Add(id);
                    bool unlocked = GearProgressionService.IsTowerUnlocked(id);
                    int cost = def.PurchaseCost;
                    bool isPath = def.PlacementSurface == TowerPlacementSurface.Path;
                    currentOptions.Add(new BuildMenuOptionState(id, def.DisplayName, def, unlocked, cost, coins >= cost, isPath));
                }
            }

            GearProgressionConfig cfg = GearProgressionService.Config;
            if (cfg != null && cfg.TowerEntries != null)
            {
                for (int i = 0; i < cfg.TowerEntries.Count; i++)
                {
                    var entry = cfg.TowerEntries[i];
                    if (addedIds.Contains(entry.towerId)) continue;
                    bool isPathTower = entry.towerId.IndexOf("barrack", StringComparison.OrdinalIgnoreCase) >= 0
                        || entry.towerId.IndexOf("bastion", StringComparison.OrdinalIgnoreCase) >= 0
                        || entry.towerId.IndexOf("drill", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isSideMenu == isPathTower) continue;

                    bool unlocked = GearProgressionService.IsTowerUnlocked(entry.towerId);
                    currentOptions.Add(new BuildMenuOptionState(entry.towerId, entry.displayName, null, unlocked, 0, false, isPathTower));
                }
            }
        }

        private void SetFeedback(string msg)
        {
            lastFeedback = msg;
            feedbackTimer = 2.8f;
            EnsureBuildUiCreated();
            if (feedbackToastRoot != null && feedbackToastText != null)
            {
                feedbackToastText.text = msg;
                feedbackToastRoot.SetActive(!string.IsNullOrEmpty(msg));
            }
        }

        // =========================================================================
        // SCROLLABLE uGUI BUILD / TOWER INSPECTION PANEL, INFO POPUP & 3-CHOICE UPGRADE POPUP
        // =========================================================================
        private void EnsureBuildUiCreated()
        {
            if (buildUiCanvas != null) return;

            var canvasGo = new GameObject("PedestalBuildUI_Canvas");
            buildUiCanvas = canvasGo.AddComponent<Canvas>();
            buildUiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            buildUiCanvas.sortingOrder = 45;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // 1. Feedback Toast Banner
            feedbackToastRoot = CreatePanel(canvasGo.transform, "FeedbackToast", new Vector2(560f, 50f), new Color(0.08f, 0.12f, 0.16f, 0.94f));
            var toastRt = feedbackToastRoot.GetComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 1f);
            toastRt.anchorMax = new Vector2(0.5f, 1f);
            toastRt.pivot = new Vector2(0.5f, 1f);
            toastRt.anchoredPosition = new Vector2(0f, -108f);
            AddOutline(feedbackToastRoot, new Color(0.84f, 0.68f, 0.28f, 0.9f), 2f);
            feedbackToastText = CreateLabel(feedbackToastRoot.transform, "ToastLabel", "", 22f, Color.white, TextAlignmentOptions.Center);
            Stretch(feedbackToastText.rectTransform, 14f, 6f);
            feedbackToastRoot.SetActive(false);

            // 2. Main Right-Side Panel (Scrollable Pedestal Build OR Tower Inspection Panel)
            buildPanelRoot = CreatePanel(canvasGo.transform, "ScrollableBuildPanel", new Vector2(490f, 650f), new Color(0.08f, 0.11f, 0.15f, 0.96f));
            var panelRt = buildPanelRoot.GetComponent<RectTransform>();
            panelRt.anchorMin = new Vector2(1f, 0.5f);
            panelRt.anchorMax = new Vector2(1f, 0.5f);
            panelRt.pivot = new Vector2(1f, 0.5f);
            panelRt.anchoredPosition = new Vector2(-30f, -10f);
            AddOutline(buildPanelRoot, new Color(0.84f, 0.68f, 0.28f, 0.95f), 3f);

            var headerGo = CreatePanel(buildPanelRoot.transform, "HeaderBar", new Vector2(490f, 68f), new Color(0.12f, 0.17f, 0.24f, 1f));
            var hRt = headerGo.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0f, 1f);
            hRt.anchorMax = new Vector2(1f, 1f);
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.anchoredPosition = Vector2.zero;
            hRt.sizeDelta = new Vector2(0f, 68f);

            panelTitleText = CreateLabel(headerGo.transform, "PanelTitle", "BUILD ON PEDESTAL", 23f, new Color(0.98f, 0.88f, 0.54f), TextAlignmentOptions.MidlineLeft);
            panelTitleText.fontStyle = FontStyles.Bold;
            panelTitleText.enableAutoSizing = true;
            panelTitleText.fontSizeMin = 16f;
            panelTitleText.fontSizeMax = 23f;
            panelTitleText.rectTransform.anchorMin = new Vector2(0f, 0f);
            panelTitleText.rectTransform.anchorMax = new Vector2(0.64f, 1f);
            panelTitleText.rectTransform.offsetMin = new Vector2(18f, 6f);
            panelTitleText.rectTransform.offsetMax = new Vector2(-4f, -6f);

            slowMoBadgeText = CreateLabel(headerGo.transform, "SlowMoBadge", "0.05x SLOW", 16f, new Color(0.36f, 0.92f, 1f), TextAlignmentOptions.MidlineRight);
            slowMoBadgeText.fontStyle = FontStyles.Bold;
            slowMoBadgeText.rectTransform.anchorMin = new Vector2(0.58f, 0f);
            slowMoBadgeText.rectTransform.anchorMax = new Vector2(0.86f, 1f);
            slowMoBadgeText.rectTransform.offsetMin = Vector2.zero;
            slowMoBadgeText.rectTransform.offsetMax = new Vector2(-8f, 0f);

            var closeBtn = CreateButton(headerGo.transform, "Btn_CloseBuild", "X", new Vector2(44f, 44f), new Color(0.58f, 0.18f, 0.18f, 1f), 22f);
            var cbRt = closeBtn.GetComponent<RectTransform>();
            cbRt.anchorMin = new Vector2(1f, 0.5f);
            cbRt.anchorMax = new Vector2(1f, 0.5f);
            cbRt.pivot = new Vector2(1f, 0.5f);
            cbRt.anchoredPosition = new Vector2(-12f, 0f);
            closeBtn.onClick.AddListener(CloseBuildMenu);

            var scrollGo = new GameObject("TowerScrollRect", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            scrollGo.transform.SetParent(buildPanelRoot.transform, false);
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0f, 0f);
            scrollRt.anchorMax = new Vector2(1f, 1f);
            scrollRt.offsetMin = new Vector2(14f, 16f);
            scrollRt.offsetMax = new Vector2(-14f, -78f);
            scrollGo.GetComponent<Image>().color = new Color(0.05f, 0.08f, 0.11f, 0.85f);

            optionsScrollRect = scrollGo.GetComponent<ScrollRect>();
            optionsScrollRect.horizontal = false;
            optionsScrollRect.vertical = true;
            optionsScrollRect.movementType = ScrollRect.MovementType.Clamped;
            optionsScrollRect.scrollSensitivity = 36f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var vpRt = viewportGo.GetComponent<RectTransform>();
            Stretch(vpRt, 4f, 4f);
            viewportGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.005f);

            var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(viewportGo.transform, false);
            var cRt = contentGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = Vector2.zero;

            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 10f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = contentGo.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            optionsScrollRect.viewport = vpRt;
            optionsScrollRect.content = cRt;
            optionsContentRoot = contentGo.transform;
            buildPanelRoot.SetActive(false);

            // 3. Tower Info ('i') Explanation Popup Modal
            infoPopupRoot = CreatePanel(canvasGo.transform, "TowerInfoPopupModal", new Vector2(560f, 470f), new Color(0.07f, 0.10f, 0.15f, 0.97f));
            var iRt = infoPopupRoot.GetComponent<RectTransform>();
            iRt.anchorMin = new Vector2(0.5f, 0.5f);
            iRt.anchorMax = new Vector2(0.5f, 0.5f);
            iRt.pivot = new Vector2(0.5f, 0.5f);
            iRt.anchoredPosition = new Vector2(-120f, 0f);
            AddOutline(infoPopupRoot, new Color(0.32f, 0.88f, 0.98f, 0.95f), 3f);

            var infoHeader = CreatePanel(infoPopupRoot.transform, "InfoHeader", new Vector2(560f, 96f), new Color(0.11f, 0.17f, 0.24f, 1f));
            var ihRt = infoHeader.GetComponent<RectTransform>();
            ihRt.anchorMin = new Vector2(0f, 1f);
            ihRt.anchorMax = new Vector2(1f, 1f);
            ihRt.pivot = new Vector2(0.5f, 1f);
            ihRt.anchoredPosition = Vector2.zero;
            ihRt.sizeDelta = new Vector2(0f, 96f);

            var iconGo = new GameObject("InfoPreviewIcon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(infoHeader.transform, false);
            var icRt = iconGo.GetComponent<RectTransform>();
            icRt.anchorMin = new Vector2(0f, 0.5f);
            icRt.anchorMax = new Vector2(0f, 0.5f);
            icRt.pivot = new Vector2(0f, 0.5f);
            icRt.sizeDelta = new Vector2(72f, 72f);
            icRt.anchoredPosition = new Vector2(16f, 0f);
            infoPreviewImage = iconGo.GetComponent<Image>();
            infoPreviewImage.preserveAspect = true;

            infoTitleText = CreateLabel(infoHeader.transform, "InfoTitle", "TOWER NAME", 25f, new Color(0.98f, 0.88f, 0.54f), TextAlignmentOptions.MidlineLeft);
            infoTitleText.fontStyle = FontStyles.Bold;
            infoTitleText.rectTransform.anchorMin = new Vector2(0f, 0.48f);
            infoTitleText.rectTransform.anchorMax = new Vector2(1f, 0.95f);
            infoTitleText.rectTransform.offsetMin = new Vector2(102f, 0f);
            infoTitleText.rectTransform.offsetMax = new Vector2(-16f, 0f);

            infoSubtitleText = CreateLabel(infoHeader.transform, "InfoSubtitle", "", 18f, new Color(0.68f, 0.90f, 0.98f), TextAlignmentOptions.MidlineLeft);
            infoSubtitleText.rectTransform.anchorMin = new Vector2(0f, 0.08f);
            infoSubtitleText.rectTransform.anchorMax = new Vector2(1f, 0.50f);
            infoSubtitleText.rectTransform.offsetMin = new Vector2(102f, 0f);
            infoSubtitleText.rectTransform.offsetMax = new Vector2(-16f, 0f);

            infoBodyText = CreateLabel(infoPopupRoot.transform, "InfoBody", "", 20f, new Color(0.92f, 0.95f, 0.98f), TextAlignmentOptions.TopLeft);
            infoBodyText.textWrappingMode = TextWrappingModes.Normal;
            infoBodyText.rectTransform.anchorMin = new Vector2(0f, 0f);
            infoBodyText.rectTransform.anchorMax = new Vector2(1f, 1f);
            infoBodyText.rectTransform.offsetMin = new Vector2(24f, 82f);
            infoBodyText.rectTransform.offsetMax = new Vector2(-24f, -112f);

            var closeInfoBtn = CreateButton(infoPopupRoot.transform, "Btn_CloseInfo", "CLOSE", new Vector2(180f, 52f), new Color(0.22f, 0.44f, 0.58f, 1f), 22f);
            var ciRt = closeInfoBtn.GetComponent<RectTransform>();
            ciRt.anchorMin = new Vector2(0.5f, 0f);
            ciRt.anchorMax = new Vector2(0.5f, 0f);
            ciRt.pivot = new Vector2(0.5f, 0f);
            ciRt.anchoredPosition = new Vector2(0f, 18f);
            closeInfoBtn.onClick.AddListener(CloseInfoPanel);
            infoPopupRoot.SetActive(false);

            // 4. 3-Choice Stat Upgrade Popup Modal
            upgradeChoicePopupRoot = CreatePanel(canvasGo.transform, "Upgrade3ChoicePopup", new Vector2(760f, 440f), new Color(0.07f, 0.10f, 0.15f, 0.97f));
            var uRt = upgradeChoicePopupRoot.GetComponent<RectTransform>();
            uRt.anchorMin = new Vector2(0.5f, 0.5f);
            uRt.anchorMax = new Vector2(0.5f, 0.5f);
            uRt.pivot = new Vector2(0.5f, 0.5f);
            uRt.anchoredPosition = new Vector2(-140f, 0f);
            AddOutline(upgradeChoicePopupRoot, new Color(0.92f, 0.76f, 0.30f, 0.95f), 3f);

            var uHeader = CreatePanel(upgradeChoicePopupRoot.transform, "UpgradePopupHeader", new Vector2(760f, 68f), new Color(0.12f, 0.18f, 0.26f, 1f));
            var uhRt = uHeader.GetComponent<RectTransform>();
            uhRt.anchorMin = new Vector2(0f, 1f);
            uhRt.anchorMax = new Vector2(1f, 1f);
            uhRt.pivot = new Vector2(0.5f, 1f);
            uhRt.anchoredPosition = Vector2.zero;
            uhRt.sizeDelta = new Vector2(0f, 68f);

            upgradeChoiceHeaderText = CreateLabel(uHeader.transform, "HeaderTitle", "CHOOSE AN UPGRADE", 25f, new Color(0.98f, 0.88f, 0.54f), TextAlignmentOptions.Center);
            upgradeChoiceHeaderText.fontStyle = FontStyles.Bold;
            Stretch(upgradeChoiceHeaderText.rectTransform, 16f, 6f);

            var choicesRow = new GameObject("ChoicesRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            choicesRow.transform.SetParent(upgradeChoicePopupRoot.transform, false);
            var crRt = choicesRow.GetComponent<RectTransform>();
            crRt.anchorMin = new Vector2(0f, 0f);
            crRt.anchorMax = new Vector2(1f, 1f);
            crRt.offsetMin = new Vector2(20f, 84f);
            crRt.offsetMax = new Vector2(-20f, -84f);
            var hlg = choicesRow.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 16f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            upgradeChoicesContainer = choicesRow.transform;

            var cancelUpgBtn = CreateButton(upgradeChoicePopupRoot.transform, "Btn_CloseUpgradePopup", "BACK", new Vector2(180f, 48f), new Color(0.45f, 0.22f, 0.22f, 1f), 20f);
            var cuRt = cancelUpgBtn.GetComponent<RectTransform>();
            cuRt.anchorMin = new Vector2(0.5f, 0f);
            cuRt.anchorMax = new Vector2(0.5f, 0f);
            cuRt.pivot = new Vector2(0.5f, 0f);
            cuRt.anchoredPosition = new Vector2(0f, 18f);
            cancelUpgBtn.onClick.AddListener(CloseUpgradeChoicePopup);

            upgradeChoicePopupRoot.SetActive(false);
        }

        private void RefreshBuildUi()
        {
            EnsureBuildUiCreated();
            EnsureIconsLoaded();
            if (optionsContentRoot == null) return;

            for (int i = optionsContentRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(optionsContentRoot.GetChild(i).gameObject);
            }

            if (slowMoBadgeText != null)
            {
                slowMoBadgeText.text = enableSlowMotionOnMenuOpen ? $"{buildMenuTimeScale:0.00}x SLOW" : "";
            }

            if (currentMode == BuildMenuMode.PlacedTower && selectedTower != null)
            {
                BuildTowerInspectionContents();
            }
            else
            {
                BuildPedestalOrPathOptionContents();
            }

            if (buildPanelRoot != null) buildPanelRoot.SetActive(true);
            if (infoPopupRoot != null) infoPopupRoot.SetActive(isInfoPanelOpen);
            if (upgradeChoicePopupRoot != null) upgradeChoicePopupRoot.SetActive(isUpgradeChoicePopupOpen);
            Canvas.ForceUpdateCanvases();
            if (optionsScrollRect != null) optionsScrollRect.verticalNormalizedPosition = 1f;
        }

        private void BuildTowerInspectionContents()
        {
            string towerName = selectedTower.Definition != null ? selectedTower.Definition.DisplayName : selectedTower.name;
            if (panelTitleText != null) panelTitleText.text = $"{towerName.ToUpperInvariant()} (LV.{selectedTower.CurrentLevel})";

            // 1. Live Current Tower Statistics Section (with upgrade_ui icons)
            var statsHeader = CreateLabel(optionsContentRoot, "StatsHeader", "CURRENT STATISTICS", 18f, new Color(0.68f, 0.90f, 0.98f), TextAlignmentOptions.MidlineLeft);
            statsHeader.fontStyle = FontStyles.Bold;
            statsHeader.rectTransform.sizeDelta = new Vector2(0f, 28f);

            TowerCombatController combat = selectedTower.GetComponent<TowerCombatController>();
            BarrackTower barrack = selectedTower.GetComponent<BarrackTower>();
            if (barrack != null)
            {
                CreateStatRow(optionsContentRoot, iconDefenseHp, "Building HP", $"{barrack.CurrentHp:0} / {barrack.MaxHp:0}");
                CreateStatRow(optionsContentRoot, iconDuration, "Garrison", $"{barrack.ActiveSoldierCount} / {barrack.MaxActiveSoldiers} Soldiers");
                CreateStatRow(optionsContentRoot, iconRange, "Guard Radius", $"{barrack.GuardRadius:0.#}");
            }
            else if (combat != null)
            {
                CreateStatRow(optionsContentRoot, iconRange, "Attack Range", $"{combat.EffectiveAttackRange:0.##}");
                CreateStatRow(optionsContentRoot, iconDamage, "Attack Damage", $"{combat.EffectiveAttackDamage:0.#}");
                CreateStatRow(optionsContentRoot, iconAttackSpeed, "Attack Speed", $"{(1f / Mathf.Max(0.05f, combat.AttackInterval)):0.##} / sec ({combat.AttackInterval:0.##}s)");
            }

            // 2. UPGRADE Button (opens 3-Choice Stat Upgrade Popup)
            var upgBtn = CreateActionRowButton(
                optionsContentRoot,
                "Btn_TowerUpgrade",
                iconUpgradeArrows,
                "UPGRADE TOWER",
                "Choose 1 of 3 stat upgrades",
                new Color(0.15f, 0.44f, 0.30f, 1f),
                interactable: true);
            upgBtn.onClick.AddListener(() => OpenUpgradeChoicePopup());

            // 3. UNLOCK SKILL -> UPGRADE SKILL Button (strict Level & Gear Mastery gates!)
            selectedTower.GetSkillGateState(out string skillTitle, out string lockReason, out int skillCost, out bool canPurchaseSkill, out _, out bool isSkillMaxed);
            int coins = coinWallet != null ? coinWallet.CurrentCoins : 0;
            bool skillClickable = canPurchaseSkill && coins >= skillCost;
            string skillSub = isSkillMaxed
                ? "Maximum skill tier unlocked"
                : (!canPurchaseSkill ? lockReason : $"Cost: {skillCost} Coins");
            Color skillBg = isSkillMaxed
                ? new Color(0.22f, 0.30f, 0.36f, 1f)
                : (!canPurchaseSkill
                    ? new Color(0.24f, 0.18f, 0.20f, 0.95f)
                    : (skillClickable ? new Color(0.18f, 0.36f, 0.60f, 1f) : new Color(0.28f, 0.24f, 0.24f, 1f)));
            string displaySkillTitle = !canPurchaseSkill && !isSkillMaxed ? $"{skillTitle} [LOCKED]" : skillTitle;

            var skillBtn = CreateActionRowButton(
                optionsContentRoot,
                "Btn_TowerSkill",
                iconSkillBook,
                displaySkillTitle,
                skillSub,
                skillBg,
                interactable: skillClickable);
            skillBtn.onClick.AddListener(() => TryPurchaseSelectedTowerSkill());

            // 4. DEMOLISH Button (refunds coins & restores 3D Stone Pedestal)
            int refund = Mathf.RoundToInt(selectedTower.TotalCoinsInvested * 0.7f);
            var demolishBtn = CreateActionRowButton(
                optionsContentRoot,
                "Btn_TowerDemolish",
                iconDemolish,
                "DEMOLISH TOWER",
                $"Refund +{refund} Coins & restore pedestal",
                new Color(0.58f, 0.19f, 0.18f, 1f),
                interactable: true);
            demolishBtn.onClick.AddListener(() => TrySellSelectedTower());
        }

        private void RefreshUpgradeChoicePopup()
        {
            if (upgradeChoicesContainer == null || selectedTower == null) return;
            EnsureIconsLoaded();
            for (int i = upgradeChoicesContainer.childCount - 1; i >= 0; i--)
            {
                Destroy(upgradeChoicesContainer.GetChild(i).gameObject);
            }

            string tName = selectedTower.Definition != null ? selectedTower.Definition.DisplayName : selectedTower.name;
            if (upgradeChoiceHeaderText != null) upgradeChoiceHeaderText.text = $"UPGRADE {tName.ToUpperInvariant()} (LV.{selectedTower.CurrentLevel} -> {selectedTower.CurrentLevel + 1})";

            var choices = selectedTower.GetThreeStatUpgradeChoices();
            int coins = coinWallet != null ? coinWallet.CurrentCoins : 0;

            for (int i = 0; i < choices.Length; i++)
            {
                int idx = i;
                var ch = choices[i];
                bool canAfford = coins >= ch.Cost;

                var card = CreatePanel(upgradeChoicesContainer, $"UpgradeChoice_{i}", Vector2.zero,
                    canAfford ? new Color(0.11f, 0.18f, 0.25f, 1f) : new Color(0.16f, 0.14f, 0.16f, 0.95f));
                AddOutline(card, canAfford ? new Color(0.34f, 0.86f, 0.98f, 0.85f) : new Color(0.45f, 0.34f, 0.34f, 0.75f), 2f);

                // Stat Icon (from upgrade_ui)
                var icGo = new GameObject("ChoiceIcon", typeof(RectTransform), typeof(Image));
                icGo.transform.SetParent(card.transform, false);
                var icRt = icGo.GetComponent<RectTransform>();
                icRt.anchorMin = new Vector2(0.5f, 1f);
                icRt.anchorMax = new Vector2(0.5f, 1f);
                icRt.pivot = new Vector2(0.5f, 1f);
                icRt.sizeDelta = new Vector2(88f, 88f);
                icRt.anchoredPosition = new Vector2(0f, -14f);
                var icImg = icGo.GetComponent<Image>();
                icImg.sprite = GetIconByKey(ch.IconKey);
                icImg.preserveAspect = true;

                // Title
                var titleLbl = CreateLabel(card.transform, "ChoiceTitle", ch.Title, 19f, new Color(0.98f, 0.88f, 0.54f), TextAlignmentOptions.Center);
                titleLbl.fontStyle = FontStyles.Bold;
                titleLbl.rectTransform.anchorMin = new Vector2(0f, 0.44f);
                titleLbl.rectTransform.anchorMax = new Vector2(1f, 0.62f);
                titleLbl.rectTransform.offsetMin = new Vector2(8f, 0f);
                titleLbl.rectTransform.offsetMax = new Vector2(-8f, 0f);

                // Description
                var descLbl = CreateLabel(card.transform, "ChoiceDesc", ch.Description, 16f, Color.white, TextAlignmentOptions.Center);
                descLbl.textWrappingMode = TextWrappingModes.Normal;
                descLbl.rectTransform.anchorMin = new Vector2(0f, 0.22f);
                descLbl.rectTransform.anchorMax = new Vector2(1f, 0.44f);
                descLbl.rectTransform.offsetMin = new Vector2(10f, 0f);
                descLbl.rectTransform.offsetMax = new Vector2(-10f, 0f);

                // Buy Button with coin price
                var buyBtn = CreateButton(card.transform, "Btn_BuyChoice", $"{ch.Cost} Coins", new Vector2(170f, 44f),
                    canAfford ? new Color(0.18f, 0.58f, 0.32f, 1f) : new Color(0.32f, 0.26f, 0.26f, 1f), 18f);
                var bbRt = buyBtn.GetComponent<RectTransform>();
                bbRt.anchorMin = new Vector2(0.5f, 0f);
                bbRt.anchorMax = new Vector2(0.5f, 0f);
                bbRt.pivot = new Vector2(0.5f, 0f);
                bbRt.anchoredPosition = new Vector2(0f, 14f);
                buyBtn.interactable = canAfford;
                buyBtn.onClick.AddListener(() => TryPurchaseStatChoice(idx));
            }
        }

        private void BuildPedestalOrPathOptionContents()
        {
            if (panelTitleText != null)
            {
                panelTitleText.text = currentMode == BuildMenuMode.PedestalSideTower ? "BUILD ON PEDESTAL" : "BUILD ON PATH";
            }

            for (int i = 0; i < currentOptions.Count; i++)
            {
                int idx = i;
                BuildMenuOptionState opt = currentOptions[i];

                Color cardBg = !opt.IsUnlocked
                    ? new Color(0.11f, 0.11f, 0.14f, 0.92f)
                    : (opt.CanAfford ? new Color(0.13f, 0.21f, 0.28f, 0.98f) : new Color(0.16f, 0.14f, 0.16f, 0.95f));
                var card = CreatePanel(optionsContentRoot, $"TowerOption_{i}", new Vector2(0f, 96f), cardBg);
                AddOutline(card, opt.IsUnlocked ? new Color(0.32f, 0.80f, 0.92f, 0.75f) : new Color(0.42f, 0.36f, 0.30f, 0.65f), 2f);

                var previewGo = new GameObject("PreviewImage", typeof(RectTransform), typeof(Image));
                previewGo.transform.SetParent(card.transform, false);
                var pRt = previewGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(0f, 0.5f);
                pRt.anchorMax = new Vector2(0f, 0.5f);
                pRt.pivot = new Vector2(0f, 0.5f);
                pRt.sizeDelta = new Vector2(72f, 72f);
                pRt.anchoredPosition = new Vector2(12f, 0f);
                var pImg = previewGo.GetComponent<Image>();
                pImg.sprite = GetOrCreatePreviewSprite(opt.TowerId, opt.IsPathTower);
                pImg.preserveAspect = true;
                pImg.color = opt.IsUnlocked ? Color.white : new Color(0.55f, 0.55f, 0.58f, 0.85f);

                var nameLbl = CreateLabel(card.transform, "TowerName", opt.DisplayName, 21f,
                    opt.IsUnlocked ? Color.white : new Color(0.72f, 0.72f, 0.75f), TextAlignmentOptions.MidlineLeft);
                nameLbl.fontStyle = FontStyles.Bold;
                nameLbl.enableAutoSizing = true;
                nameLbl.fontSizeMin = 15f;
                nameLbl.fontSizeMax = 21f;
                nameLbl.rectTransform.anchorMin = new Vector2(0f, 0.48f);
                nameLbl.rectTransform.anchorMax = new Vector2(1f, 0.92f);
                nameLbl.rectTransform.offsetMin = new Vector2(94f, 0f);
                nameLbl.rectTransform.offsetMax = new Vector2(-148f, 0f);

                string costStr = !opt.IsUnlocked ? "LOCKED" : $"{opt.Cost} Coins";
                Color costCol = !opt.IsUnlocked
                    ? new Color(0.96f, 0.46f, 0.38f)
                    : (opt.CanAfford ? new Color(0.98f, 0.86f, 0.36f) : new Color(0.92f, 0.52f, 0.42f));
                var costLbl = CreateLabel(card.transform, "TowerCost", costStr, 18f, costCol, TextAlignmentOptions.MidlineLeft);
                costLbl.fontStyle = FontStyles.Bold;
                costLbl.rectTransform.anchorMin = new Vector2(0f, 0.08f);
                costLbl.rectTransform.anchorMax = new Vector2(1f, 0.48f);
                costLbl.rectTransform.offsetMin = new Vector2(94f, 0f);
                costLbl.rectTransform.offsetMax = new Vector2(-148f, 0f);

                var buildBtn = CreateButton(card.transform, "Btn_Build", opt.IsUnlocked ? "BUILD" : "LOCK",
                    new Vector2(80f, 44f),
                    (opt.IsUnlocked && opt.CanAfford) ? new Color(0.18f, 0.56f, 0.30f, 1f) : new Color(0.28f, 0.28f, 0.32f, 1f),
                    16f);
                var bbRt = buildBtn.GetComponent<RectTransform>();
                bbRt.anchorMin = new Vector2(1f, 0.5f);
                bbRt.anchorMax = new Vector2(1f, 0.5f);
                bbRt.pivot = new Vector2(1f, 0.5f);
                bbRt.anchoredPosition = new Vector2(-60f, 0f);
                buildBtn.interactable = opt.IsUnlocked && opt.Definition != null && opt.CanAfford;
                buildBtn.onClick.AddListener(() => TryBuildOption(idx));

                var infoBtn = CreateButton(card.transform, "Btn_Info", "i", new Vector2(40f, 44f), new Color(0.18f, 0.46f, 0.68f, 1f), 20f);
                var ibRt = infoBtn.GetComponent<RectTransform>();
                ibRt.anchorMin = new Vector2(1f, 0.5f);
                ibRt.anchorMax = new Vector2(1f, 0.5f);
                ibRt.pivot = new Vector2(1f, 0.5f);
                ibRt.anchoredPosition = new Vector2(-12f, 0f);
                infoBtn.onClick.AddListener(() => OpenInfoForOption(idx));
            }
        }

        private void CreateStatRow(Transform parent, Sprite icon, string label, string value)
        {
            var row = CreatePanel(parent, "StatRow_" + label, new Vector2(0f, 54f), new Color(0.10f, 0.15f, 0.21f, 0.96f));
            AddOutline(row, new Color(0.25f, 0.45f, 0.56f, 0.65f), 1.5f);

            var icGo = new GameObject("StatIcon", typeof(RectTransform), typeof(Image));
            icGo.transform.SetParent(row.transform, false);
            var icRt = icGo.GetComponent<RectTransform>();
            icRt.anchorMin = new Vector2(0f, 0.5f);
            icRt.anchorMax = new Vector2(0f, 0.5f);
            icRt.pivot = new Vector2(0f, 0.5f);
            icRt.sizeDelta = new Vector2(40f, 40f);
            icRt.anchoredPosition = new Vector2(10f, 0f);
            var icImg = icGo.GetComponent<Image>();
            icImg.sprite = icon;
            icImg.preserveAspect = true;

            var lbl = CreateLabel(row.transform, "StatLabel", label, 18f, new Color(0.84f, 0.92f, 0.98f), TextAlignmentOptions.MidlineLeft);
            lbl.rectTransform.anchorMin = new Vector2(0f, 0f);
            lbl.rectTransform.anchorMax = new Vector2(0.55f, 1f);
            lbl.rectTransform.offsetMin = new Vector2(60f, 0f);
            lbl.rectTransform.offsetMax = Vector2.zero;

            var val = CreateLabel(row.transform, "StatValue", value, 19f, new Color(0.98f, 0.88f, 0.48f), TextAlignmentOptions.MidlineRight);
            val.fontStyle = FontStyles.Bold;
            val.rectTransform.anchorMin = new Vector2(0.48f, 0f);
            val.rectTransform.anchorMax = new Vector2(1f, 1f);
            val.rectTransform.offsetMin = Vector2.zero;
            val.rectTransform.offsetMax = new Vector2(-14f, 0f);
        }

        private Button CreateActionRowButton(Transform parent, string name, Sprite icon, string title, string subtitle, Color bgColor, bool interactable)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 76f);
            var img = go.GetComponent<Image>();
            img.color = bgColor;
            AddOutline(go, new Color(0.84f, 0.68f, 0.28f, 0.78f), 2f);

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.interactable = interactable;

            var icGo = new GameObject("ActionIcon", typeof(RectTransform), typeof(Image));
            icGo.transform.SetParent(go.transform, false);
            var icRt = icGo.GetComponent<RectTransform>();
            icRt.anchorMin = new Vector2(0f, 0.5f);
            icRt.anchorMax = new Vector2(0f, 0.5f);
            icRt.pivot = new Vector2(0f, 0.5f);
            icRt.sizeDelta = new Vector2(56f, 56f);
            icRt.anchoredPosition = new Vector2(12f, 0f);
            var icImg = icGo.GetComponent<Image>();
            icImg.sprite = icon;
            icImg.preserveAspect = true;

            var titleLbl = CreateLabel(go.transform, "ActionTitle", title, 20f, Color.white, TextAlignmentOptions.MidlineLeft);
            titleLbl.fontStyle = FontStyles.Bold;
            titleLbl.enableAutoSizing = true;
            titleLbl.fontSizeMin = 15f;
            titleLbl.fontSizeMax = 20f;
            titleLbl.rectTransform.anchorMin = new Vector2(0f, 0.48f);
            titleLbl.rectTransform.anchorMax = new Vector2(1f, 0.94f);
            titleLbl.rectTransform.offsetMin = new Vector2(78f, 0f);
            titleLbl.rectTransform.offsetMax = new Vector2(-14f, 0f);

            var subLbl = CreateLabel(go.transform, "ActionSub", subtitle, 15f, new Color(0.90f, 0.94f, 0.98f), TextAlignmentOptions.MidlineLeft);
            subLbl.enableAutoSizing = true;
            subLbl.fontSizeMin = 12f;
            subLbl.fontSizeMax = 15f;
            subLbl.rectTransform.anchorMin = new Vector2(0f, 0.06f);
            subLbl.rectTransform.anchorMax = new Vector2(1f, 0.48f);
            subLbl.rectTransform.offsetMin = new Vector2(78f, 0f);
            subLbl.rectTransform.offsetMax = new Vector2(-14f, 0f);

            return btn;
        }

        private static string BuildTowerExplanation(BuildMenuOptionState opt)
        {
            string id = (opt.TowerId ?? string.Empty).ToLowerInvariant();
            string roleDesc;
            if (id.Contains("archer"))
                roleDesc = "Fast, reliable single-target ranged tower. Great for picking off fast swarms and evasive foes; upgrades unlock multi-shot or piercing enhancements.";
            else if (id.Contains("cannon"))
                roleDesc = "Heavy artillery tower firing explosive shells that deal splash AoE damage to clustered enemies and armored foes.";
            else if (id.Contains("barrack"))
                roleDesc = "Path garrison that deploys melee soldiers onto the lane to block, stall, and fight enemies directly along the trail.";
            else if (id.Contains("sandguard") || id.Contains("bastion"))
                roleDesc = "Act II Path fortress that raises slowing sand barriers and grants temporary damage protection to nearby Barrack soldiers.";
            else if (id.Contains("drill"))
                roleDesc = "Act II Path close-range rotary drill with rapid hits, Ground Breaker line waves, and Overdrive burst speed.";
            else if (id.Contains("sandbinder"))
                roleDesc = "Act II Side mage tower firing slowing Sand Bolts, creating damaging Quicksand zones, and detonating Sandbursts.";
            else if (id.Contains("stormcaller"))
                roleDesc = "Act III Side tower unleashing Chain Lightning arcs, Storm Marks, and periodic Overload electric bursts.";
            else if (id.Contains("soul"))
                roleDesc = "Act III Side tower harvesting soul energy from nearby fallen enemies to empower bolts and share damage buffs.";
            else if (id.Contains("beacon"))
                roleDesc = "Act III Side support crystal boosting nearby Side towers' Range, Attack Speed, and periodic Prismatic Surge damage.";
            else
                roleDesc = "Tactical defense tower that guards the crystal lanes.";

            if (opt.Definition != null)
            {
                TowerDefinition d = opt.Definition;
                if (d.IsBarrackTower)
                {
                    var b = d.BarrackSettings;
                    return $"{roleDesc}\n\n<b>Base Stats (Lv.{d.TowerLevel})</b>\n• Building HP: {b.barrackMaxHp:0}\n• Max Soldiers: {b.maxActiveSoldiers} (HP {b.soldierMaxHp:0}, DMG {b.soldierMeleeDamage:0.#})\n• Guard Radius: {b.guardRadius:0.#}";
                }
                return $"{roleDesc}\n\n<b>Base Stats (Lv.{d.TowerLevel})</b>\n• Attack Damage: {d.AttackDamage:0.#}\n• Attack Range: {d.AttackRange:0.#}\n• Attack Interval: {d.AttackInterval:0.##}s\n• Targeting: {d.TargetingPriority}";
            }

            return $"{roleDesc}\n\n<i>Unlock this tower in the Upgrade Shop using Campaign Gears to deploy it in battle.</i>";
        }

        private static Sprite GetOrCreatePreviewSprite(string towerId, bool isPath)
        {
            string key = string.IsNullOrEmpty(towerId) ? (isPath ? "path_default" : "side_default") : towerId.ToLowerInvariant();
            if (PreviewSpriteCache.TryGetValue(key, out Sprite cached) && cached != null) return cached;

            const int sz = 64;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;

            Color bg = isPath ? new Color(0.24f, 0.18f, 0.12f, 1f) : new Color(0.11f, 0.20f, 0.28f, 1f);
            Color primary = new Color(0.32f, 0.84f, 0.96f, 1f);
            Color accent = new Color(0.95f, 0.80f, 0.32f, 1f);

            if (key.Contains("archer")) { primary = new Color(0.34f, 0.82f, 0.42f, 1f); accent = new Color(0.94f, 0.84f, 0.46f, 1f); }
            else if (key.Contains("cannon")) { primary = new Color(0.88f, 0.42f, 0.24f, 1f); accent = new Color(0.98f, 0.78f, 0.26f, 1f); }
            else if (key.Contains("barrack")) { primary = new Color(0.34f, 0.62f, 0.94f, 1f); accent = new Color(0.92f, 0.82f, 0.42f, 1f); }
            else if (key.Contains("sand") || key.Contains("bastion")) { primary = new Color(0.90f, 0.72f, 0.34f, 1f); accent = new Color(0.66f, 0.46f, 0.22f, 1f); }
            else if (key.Contains("drill")) { primary = new Color(0.82f, 0.56f, 0.28f, 1f); accent = new Color(0.36f, 0.92f, 0.98f, 1f); }
            else if (key.Contains("storm")) { primary = new Color(0.46f, 0.78f, 1.0f, 1f); accent = new Color(0.96f, 0.96f, 0.42f, 1f); }
            else if (key.Contains("soul")) { primary = new Color(0.72f, 0.40f, 0.96f, 1f); accent = new Color(0.42f, 0.95f, 0.84f, 1f); }
            else if (key.Contains("beacon")) { primary = new Color(0.30f, 0.94f, 1.0f, 1f); accent = new Color(0.96f, 0.92f, 0.64f, 1f); }

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    bool border = x < 3 || y < 3 || x >= sz - 3 || y >= sz - 3;
                    if (border) { tex.SetPixel(x, y, accent); continue; }

                    float nx = (x - sz * 0.5f) / (sz * 0.5f);
                    float ny = (y - sz * 0.5f) / (sz * 0.5f);
                    bool plinth = ny < -0.38f && Mathf.Abs(nx) < 0.68f;
                    bool body = ny >= -0.38f && ny < 0.28f && Mathf.Abs(nx) < 0.42f;
                    bool crest = (nx * nx + (ny - 0.42f) * (ny - 0.42f)) < 0.14f;

                    if (crest) tex.SetPixel(x, y, accent);
                    else if (body) tex.SetPixel(x, y, primary);
                    else if (plinth) tex.SetPixel(x, y, new Color(0.56f, 0.58f, 0.60f, 1f));
                    else tex.SetPixel(x, y, bg);
                }
            }
            tex.Apply();
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 100f);
            PreviewSpriteCache[key] = sp;
            return sp;
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = size;
            go.GetComponent<Image>().color = color;
            return go;
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string text, float fontSize, Color color, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Button CreateButton(Transform parent, string name, string label, Vector2 size, Color bgColor, float fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = bgColor;
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var txt = CreateLabel(go.transform, "Label", label, fontSize, Color.white, TextAlignmentOptions.Center);
            txt.fontStyle = FontStyles.Bold;
            Stretch(txt.rectTransform, 4f, 2f);
            return btn;
        }

        private static void AddOutline(GameObject go, Color col, float thickness)
        {
            var ol = go.AddComponent<Outline>();
            ol.effectColor = col;
            ol.effectDistance = new Vector2(thickness, -thickness);
        }

        private static void Stretch(RectTransform rt, float padX, float padY)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }

        private static bool IsPointerOverUi()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private static bool WasLeftClickPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }

        private static bool WasRightClickOrEscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
                || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame);
#else
            return Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        private static Vector2 GetPointerScreenPosition()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
            return Input.mousePosition;
#endif
        }
    }
}
