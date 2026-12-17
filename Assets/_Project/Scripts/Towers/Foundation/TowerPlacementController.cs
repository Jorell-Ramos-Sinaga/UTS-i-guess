using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Map;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Handles tower selection, camera-raycast placement preview, grid snapping,
    /// valid/invalid visual feedback, placement confirmation, and cancellation.
    /// Input handling is isolated inside this controller and reuses the active project input system.
    /// </summary>
    public class TowerPlacementController : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private ArenaPath arenaPath;
        [Tooltip("Optional multi-spawn MapPathTopology for protecting all 3 Spawns and Shared Base. Leave unassigned in single-path prototype scenes.")]
        [SerializeField] private MapPathTopology mapPathTopology;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Transform placedTowersContainer;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;
        [SerializeField] private CoinWallet coinWallet;

        [Header("Tower Selection")]
        [SerializeField] private TowerDefinition defaultTowerDefinition;
        [SerializeField] private TowerDefinition archerTowerDefinition;
        [SerializeField] private TowerDefinition cannonTowerDefinition;
        [SerializeField] private TowerDefinition barrackTowerDefinition;

        [Header("Preview Materials (Placeholder)")]
        [SerializeField] private Material validPreviewMaterial;
        [SerializeField] private Material invalidPreviewMaterial;

        [Header("Placement Behavior & Test Controls")]
        [Tooltip("Enable Play-Mode controls: B = Toggle placement mode, Left Click = Confirm placement, Right Click / Escape = Cancel.")]
        [SerializeField] private bool enableKeyboardAndMouseInput = true;
        [Tooltip("If true, stays in placement mode after placing a tower so multiple towers can be tested until cancelled.")]
        [SerializeField] private bool keepPlacementModeAfterPlace = true;

        private TowerDefinition selectedDefinition;
        private GameObject previewInstance;
        private Renderer[] previewRenderers;
        private bool isPlacing;
        private bool hasPreviewTarget;
        private Vector3 lastPreviewWorldPosition;
        [Header("Visual Scale")]
        [Min(0.5f)]
        [SerializeField] private float towerVisualScaleMultiplier = 1f;

        private PlacementValidationResult currentValidation;
        private int lastPlacementFrame = -1;
        private bool isExecutingPlacement;

        private readonly List<TowerBase> placedTowers = new List<TowerBase>();
        private PlayerBaseHealth subscribedBaseHealth;
        private CoinWallet subscribedWallet;
        private bool hasAttemptedWalletFallback;

        private bool IsBaseDefeated =>
            (playerBaseHealth != null && playerBaseHealth.IsDefeated) || PlayerBaseHealth.IsAnyBaseDefeated;

        private bool IsRunLocked =>
            IsBaseDefeated || LevelCompletionController.IsAnyLevelEnded;

        public CoinWallet Wallet => coinWallet;
        public MapPathTopology PathTopology => mapPathTopology;
        public bool IsPlacing => isPlacing;
        public TowerDefinition SelectedDefinition => selectedDefinition;
        public TowerDefinition DefaultTowerDefinition => defaultTowerDefinition;
        public TowerDefinition ArcherTowerDefinition => archerTowerDefinition;
        public TowerDefinition CannonTowerDefinition => cannonTowerDefinition;
        public TowerDefinition BarrackTowerDefinition => barrackTowerDefinition;
        public bool HasPreviewTarget => hasPreviewTarget;
        public PlacementValidationResult CurrentValidation => currentValidation;
        public bool CanAffordSelectedTower =>
            selectedDefinition != null &&
            TowerPlacementValidator.EvaluatePurchase(selectedDefinition, coinWallet) == PlacementRejectionReason.None;
        public GameObject PreviewInstance => previewInstance;
        public IReadOnlyList<TowerBase> PlacedTowers => placedTowers;
        public int PlacedTowerCount => placedTowers.Count;

        public event Action<TowerDefinition> OnPlacementStarted;
        public event Action OnPlacementCancelled;
        public event Action<TowerBase, GridCell> OnTowerPlaced;
        public event Action<PlacementRejectionReason> OnPlacementRejected;

        private void Awake()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }
        }

        private void OnEnable()
        {
            SubscribeToBaseHealth();
            SubscribeToWallet();
        }

        private void Start()
        {
            if (mapPathTopology == null)
            {
                mapPathTopology = FindAnyObjectByType<MapPathTopology>();
            }
            if (mapPathTopology == null && arenaPath == null)
            {
                arenaPath = FindAnyObjectByType<ArenaPath>();
            }
            SubscribeToBaseHealth();
            if (coinWallet == null && !hasAttemptedWalletFallback)
            {
                hasAttemptedWalletFallback = true;
                coinWallet = CoinWallet.Instance;
            }
            SubscribeToWallet();
        }

        /// <summary>
        /// Assigns or updates the ArenaGrid and optional MapPathTopology references at runtime.
        /// </summary>
        public void SetMapReferences(ArenaGrid grid, MapPathTopology topology, ArenaPath fallbackSinglePath = null)
        {
            arenaGrid = grid;
            mapPathTopology = topology;
            arenaPath = fallbackSinglePath;
            RefreshActivePreview();
        }

        private void OnDisable()
        {
            UnsubscribeFromBaseHealth();
            UnsubscribeFromWallet();
            DestroyPreview();
        }

        /// <summary>
        /// Assigns or clears the CoinWallet reference at runtime (for multi-map setup or testing)
        /// and refreshes active preview affordability immediately.
        /// </summary>
        public void SetCoinWallet(CoinWallet wallet)
        {
            UnsubscribeFromWallet();
            coinWallet = wallet;
            hasAttemptedWalletFallback = true;
            SubscribeToWallet();
            RefreshActivePreview();
        }

        private void Update()
        {
            if (IsRunLocked)
            {
                if (isPlacing || previewInstance != null)
                {
                    CancelPlacement();
                }
                return;
            }

            if (!enableKeyboardAndMouseInput) return;

            // Toggle Basic Placeholder Tower placement mode with B
            if (WasSelectTogglePressed())
            {
                if (isPlacing && selectedDefinition == defaultTowerDefinition)
                {
                    CancelPlacement();
                }
                else
                {
                    SelectDefaultTower();
                }
                return;
            }

            // Toggle Archer Tower Level 1 placement mode with A
            if (WasArcherSelectPressed())
            {
                if (isPlacing && selectedDefinition == archerTowerDefinition)
                {
                    CancelPlacement();
                }
                else
                {
                    SelectArcherTower();
                }
                return;
            }

            // Toggle Cannon Tower Level 1 placement mode with C
            if (WasCannonSelectPressed())
            {
                if (isPlacing && selectedDefinition == cannonTowerDefinition)
                {
                    CancelPlacement();
                }
                else
                {
                    SelectCannonTower();
                }
                return;
            }

            // Toggle Barrack Tower Level 1 placement mode with K
            if (WasBarrackSelectPressed())
            {
                if (isPlacing && selectedDefinition == barrackTowerDefinition)
                {
                    CancelPlacement();
                }
                else
                {
                    SelectBarrackTower();
                }
                return;
            }

            if (!isPlacing) return;

            // Cancel placement mode with Right Click or Escape
            if (WasCancelPressed())
            {
                CancelPlacement();
                return;
            }

            // Raycast from camera onto arena ground plane and snap preview to cell center
            if (TryRaycastArenaGround(GetMouseScreenPosition(), out Vector3 hitWorldPos))
            {
                UpdatePreviewAtWorldPosition(hitWorldPos);

                // Confirm placement on Left Click (single-frame guard prevents duplicate placement)
                if (WasConfirmPressed())
                {
                    TryConfirmPlacement();
                }
            }
            else
            {
                HidePreviewTemporarily();
            }
        }

        /// <summary>
        /// Enters placement mode with the configured default placeholder tower.
        /// </summary>
        [ContextMenu("Test: Select Placeholder Tower")]
        public void SelectDefaultTower()
        {
            if (defaultTowerDefinition == null)
            {
                Debug.LogError("[TowerPlacementController] Default TowerDefinition is not assigned.");
                return;
            }

            SelectTower(defaultTowerDefinition);
        }

        /// <summary>
        /// Enters placement mode with the configured Archer Tower Level 1 definition.
        /// </summary>
        [ContextMenu("Test: Select Archer Tower Lv1")]
        public void SelectArcherTower()
        {
            if (archerTowerDefinition == null)
            {
                Debug.LogError("[TowerPlacementController] Archer TowerDefinition is not assigned.");
                return;
            }

            SelectTower(archerTowerDefinition);
        }

        /// <summary>
        /// Enters placement mode with the configured Cannon Tower Level 1 definition.
        /// </summary>
        [ContextMenu("Test: Select Cannon Tower Lv1")]
        public void SelectCannonTower()
        {
            if (cannonTowerDefinition == null)
            {
                Debug.LogError("[TowerPlacementController] Cannon TowerDefinition is not assigned.");
                return;
            }

            SelectTower(cannonTowerDefinition);
        }

        /// <summary>
        /// Enters placement mode with the configured Barrack Tower Level 1 definition.
        /// </summary>
        [ContextMenu("Test: Select Barrack Tower Lv1")]
        public void SelectBarrackTower()
        {
            if (barrackTowerDefinition == null)
            {
                Debug.LogError("[TowerPlacementController] Barrack TowerDefinition is not assigned.");
                return;
            }

            SelectTower(barrackTowerDefinition);
        }

        /// <summary>
        /// Enters placement mode for the specified TowerDefinition and creates its snapped preview.
        /// </summary>
        public bool SelectTower(TowerDefinition definition)
        {
            if (IsRunLocked)
            {
                Debug.LogWarning("[TowerPlacementController] Cannot enter tower placement mode: Level run has ended.");
                return false;
            }

            if (definition == null || definition.Prefab == null)
            {
                Debug.LogError("[TowerPlacementController] Cannot select a null TowerDefinition or one without a prefab.");
                return false;
            }

            selectedDefinition = definition;
            isPlacing = true;
            hasPreviewTarget = false;

            CreatePreview(definition.Prefab);
            if (previewInstance != null)
            {
                previewInstance.SetActive(false);
            }

            Debug.Log($"[TowerPlacementController] Placement mode started: {definition.DisplayName}.");
            OnPlacementStarted?.Invoke(definition);
            return true;
        }

        /// <summary>
        /// Exits placement mode and removes the active preview without modifying any grid cells.
        /// </summary>
        [ContextMenu("Test: Cancel Placement Mode")]
        public void CancelPlacement()
        {
            if (!isPlacing && previewInstance == null) return;

            isPlacing = false;
            hasPreviewTarget = false;
            selectedDefinition = null;
            DestroyPreview();

            Debug.Log("[TowerPlacementController] Placement mode cancelled.");
            OnPlacementCancelled?.Invoke();
        }

        /// <summary>
        /// Updates preview position, snapping, and valid/invalid visual state (including affordability)
        /// for a world-space point.
        /// </summary>
        public PlacementValidationResult UpdatePreviewAtWorldPosition(Vector3 worldPosition)
        {
            lastPreviewWorldPosition = worldPosition;
            PlacementValidationResult gridValidation = TowerPlacementValidator.ValidateAtWorldPosition(
                arenaGrid,
                selectedDefinition,
                worldPosition,
                mapPathTopology,
                arenaPath);

            if (gridValidation.IsValid)
            {
                PlacementRejectionReason purchaseRejection = TowerPlacementValidator.EvaluatePurchase(selectedDefinition, coinWallet);
                currentValidation = purchaseRejection == PlacementRejectionReason.None
                    ? gridValidation
                    : new PlacementValidationResult(false, purchaseRejection, gridValidation.Cell, gridValidation.Coordinates, gridValidation.SnappedWorldPosition);
            }
            else
            {
                currentValidation = gridValidation;
            }

            hasPreviewTarget = true;

            if (previewInstance != null)
            {
                previewInstance.SetActive(true);
                Vector3 pos = currentValidation.SnappedWorldPosition;
                previewInstance.transform.position = pos;
                GroundObjectBottom(previewInstance, pos.y);
                ApplyPreviewMaterial(currentValidation.IsValid);
            }

            return currentValidation;
        }

        /// <summary>
        /// Attempts to place the selected tower at the currently previewed cell.
        /// Prevents duplicate placement within the same frame.
        /// </summary>
        public TowerBase TryConfirmPlacement()
        {
            if (!isPlacing || !hasPreviewTarget) return null;
            if (Time.frameCount == lastPlacementFrame) return null;

            return ExecutePlacement(currentValidation);
        }

        /// <summary>
        /// Attempts to validate and place the selected tower at the specified world position.
        /// </summary>
        public TowerBase TryPlaceAtWorldPosition(Vector3 worldPosition)
        {
            if (!isPlacing) return null;
            PlacementValidationResult validation = UpdatePreviewAtWorldPosition(worldPosition);
            return ExecutePlacement(validation);
        }

        /// <summary>
        /// Attempts to validate and place the selected tower at a specific grid coordinate.
        /// </summary>
        public TowerBase TryPlaceAtCoordinate(Vector2Int coord)
        {
            if (!isPlacing || arenaGrid == null) return null;
            Vector3 center = arenaGrid.GridToWorldCenter(coord);
            return TryPlaceAtWorldPosition(center);
        }

        /// <summary>
        /// Clears all placed towers and frees their occupied cells in ArenaGrid.
        /// </summary>
        [ContextMenu("Test: Clear Placed Towers")]
        public void ClearPlacedTowers()
        {
            for (int i = placedTowers.Count - 1; i >= 0; i--)
            {
                TowerBase tower = placedTowers[i];
                if (tower == null) continue;

                if (arenaGrid != null && tower.HasOccupiedCell)
                {
                    arenaGrid.SetCellOccupied(tower.OccupiedCoordinate, false);
                    TowerPedestalSlot.NotifyTowerRemoved(tower.OccupiedCoordinate);
                }

                Destroy(tower.gameObject);
            }

            placedTowers.Clear();
        }

        /// <summary>
        /// Removes a destroyed tower (e.g. a Barrack destroyed by enemies) from runtime tracking.
        /// </summary>
        public void UnregisterDestroyedTower(TowerBase tower)
        {
            if (tower != null)
            {
                placedTowers.Remove(tower);
                if (tower.HasOccupiedCell)
                {
                    TowerPedestalSlot.NotifyTowerRemoved(tower.OccupiedCoordinate);
                }
            }
        }

        /// <summary>
        /// Projects a screen-space ray from the camera onto the arena ground plane (Y = arenaGrid.GridOrigin.y).
        /// Works cleanly both inside and outside the grid bounds so out-of-grid invalid previews remain visible.
        /// </summary>
        public bool TryRaycastArenaGround(Vector2 screenPosition, out Vector3 worldPoint)
        {
            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null || arenaGrid == null)
            {
                worldPoint = Vector3.zero;
                return false;
            }

            Ray ray = cam.ScreenPointToRay(screenPosition);
            Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, arenaGrid.GridOrigin.y, 0f));

            if (groundPlane.Raycast(ray, out float distance) && distance >= 0f)
            {
                worldPoint = ray.GetPoint(distance);
                return true;
            }

            worldPoint = Vector3.zero;
            return false;
        }

        private TowerBase ExecutePlacement(PlacementValidationResult validation)
        {
            if (IsRunLocked)
            {
                CancelPlacement();
                return null;
            }

            // Re-entry and same-frame guard prevent double-clicking or repeated input from double-charging one tower.
            if (isExecutingPlacement || Time.frameCount == lastPlacementFrame)
            {
                return null;
            }

            if (selectedDefinition == null || selectedDefinition.Prefab == null)
            {
                Debug.LogError("[TowerPlacementController] Placement rejected: TowerDefinition or prefab is missing.");
                OnPlacementRejected?.Invoke(PlacementRejectionReason.MissingDefinition);
                return null;
            }

            if (!validation.IsValid || validation.Cell == null)
            {
                LogPurchaseRejectionIfApplicable(validation.RejectionReason, selectedDefinition);
                OnPlacementRejected?.Invoke(validation.RejectionReason);
                return null;
            }

            // Double-check live GridCell placement rules (handles both BuildableGround and Path-cell Barracks)
            PlacementValidationResult liveCheck = TowerPlacementValidator.ValidateAtCoordinate(
                arenaGrid,
                selectedDefinition,
                validation.Coordinates,
                mapPathTopology,
                arenaPath);
            GridCell liveCell = liveCheck.Cell;
            if (!liveCheck.IsValid || liveCell == null)
            {
                OnPlacementRejected?.Invoke(liveCheck.RejectionReason);
                return null;
            }

            // Validate tower purchase cost & wallet affordability before preparing placement
            PlacementRejectionReason purchaseCheck = TowerPlacementValidator.EvaluatePurchase(selectedDefinition, coinWallet);
            if (purchaseCheck != PlacementRejectionReason.None)
            {
                LogPurchaseRejectionIfApplicable(purchaseCheck, selectedDefinition);
                OnPlacementRejected?.Invoke(purchaseCheck);
                return null;
            }

            isExecutingPlacement = true;
            GameObject towerGo = null;
            TowerBase tower = null;
            bool cellMarkedOccupied = false;
            bool committed = false;
            int cost = selectedDefinition.PurchaseCost;
            string displayName = selectedDefinition.DisplayName;

            try
            {
                // Phase 1: Complete all potentially failing preparation & initialization BEFORE charging Coins.
                Transform parent = placedTowersContainer != null ? placedTowersContainer : null;
                towerGo = Instantiate(selectedDefinition.Prefab, liveCell.WorldPosition, Quaternion.identity, parent);
                if (towerGo == null)
                {
                    Debug.LogError($"[TowerPlacementController] Failed to instantiate tower prefab for '{displayName}'.");
                    OnPlacementRejected?.Invoke(PlacementRejectionReason.MissingDefinition);
                    return null;
                }

                ApplyTowerScaleAndGround(towerGo, liveCell.WorldPosition.y);

                towerGo.name = $"{selectedDefinition.Prefab.name}_{liveCell.Coordinates.x}_{liveCell.Coordinates.y}";

                tower = towerGo.GetComponent<TowerBase>();
                if (tower == null)
                {
                    tower = towerGo.AddComponent<TowerBase>();
                }

                tower.Initialize(selectedDefinition, liveCell.Coordinates);
                cellMarkedOccupied = arenaGrid.SetCellOccupied(liveCell.Coordinates, true);
                if (!cellMarkedOccupied)
                {
                    RollbackUncommittedPlacement(towerGo, liveCell.Coordinates, false);
                    Debug.LogError($"[TowerPlacementController] Failed to mark grid cell ({liveCell.Coordinates.x}, {liveCell.Coordinates.y}) as occupied; rolled back placement.");
                    OnPlacementRejected?.Invoke(PlacementRejectionReason.UnavailableCell);
                    return null;
                }

                string spendReason = cost > 0
                    ? $"Placed {displayName} at ({liveCell.Coordinates.x}, {liveCell.Coordinates.y})"
                    : null;

                // Phase 2: Atomic payment & immediate commit.
                // - Positive cost: deduct via CoinWallet; roll back cleanly if payment fails.
                // - Zero cost: free placement without invoking an invalid spend transaction.
                // Once TrySpendCoins returns true, no preparation remains and no rollback can occur.
                if (cost > 0)
                {
                    bool paid = coinWallet != null && coinWallet.TrySpendCoins(cost, spendReason);
                    if (!paid)
                    {
                        RollbackUncommittedPlacement(towerGo, liveCell.Coordinates, true);
                        Debug.LogWarning($"[TowerPlacementController] Payment failed for '{displayName}' (Cost: {cost} Coins); rolled back placement and restored cell ({liveCell.Coordinates.x}, {liveCell.Coordinates.y}).");
                        OnPlacementRejected?.Invoke(PlacementRejectionReason.InsufficientCoins);
                        return null;
                    }
                }

                placedTowers.Add(tower);
                lastPlacementFrame = Time.frameCount;
                committed = true;
            }
            catch (Exception ex)
            {
                if (!committed)
                {
                    RollbackUncommittedPlacement(towerGo, liveCell.Coordinates, cellMarkedOccupied);
                    Debug.LogError($"[TowerPlacementController] Unexpected error before payment commit; rolled back cleanly: {ex.Message}");
                    return null;
                }

                Debug.LogError($"[TowerPlacementController] Unexpected post-commit error (committed placement preserved): {ex.Message}");
            }
            finally
            {
                isExecutingPlacement = false;
            }

            // Phase 3: Post-commit initialization (e.g. Barrack garrison deployment, Sandguard Bastion), logging, events, and preview refresh.
            BarrackTower barrack = tower != null ? tower.GetComponent<BarrackTower>() : null;
            if (barrack != null)
            {
                barrack.InitializeFromPlacement(selectedDefinition, arenaGrid, this);
            }

            SandguardBastionTower sandguard = tower != null ? tower.GetComponent<SandguardBastionTower>() : null;
            if (sandguard != null)
            {
                sandguard.InitializeFromPlacement(selectedDefinition, arenaGrid, this);
            }

            CrystalDrillTower drill = tower != null ? tower.GetComponent<CrystalDrillTower>() : null;
            if (drill != null)
            {
                drill.InitializeFromPlacement(selectedDefinition, arenaGrid, this);
            }

            Debug.Log($"[TowerPlacementController] Placed {displayName} at cell ({liveCell.Coordinates.x}, {liveCell.Coordinates.y}) -> world {liveCell.WorldPosition} (Cost: {cost} Coins).");
            TowerPedestalSlot.NotifyTowerPlaced(liveCell.Coordinates, tower);
            InvokeTowerPlacedSafely(tower, liveCell);

            try
            {
                if (keepPlacementModeAfterPlace)
                {
                    // Immediately refresh preview on the same cell so it transitions to Invalid (AlreadyOccupied / InsufficientCoins)
                    UpdatePreviewAtWorldPosition(liveCell.WorldPosition);
                }
                else
                {
                    CancelPlacement();
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[TowerPlacementController] Exception while refreshing preview after committed placement: {ex.Message}");
            }

            return tower;
        }

        private void InvokeTowerPlacedSafely(TowerBase tower, GridCell cell)
        {
            Action<TowerBase, GridCell> handlers = OnTowerPlaced;
            if (handlers == null) return;

            foreach (Delegate d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<TowerBase, GridCell>)d).Invoke(tower, cell);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[TowerPlacementController] Exception in OnTowerPlaced subscriber '{d.Method.DeclaringType?.Name}.{d.Method.Name}' (committed placement preserved): {ex.Message}");
                }
            }
        }

        private void RollbackUncommittedPlacement(GameObject uncommittedTower, Vector2Int cellCoord, bool releaseOccupancy)
        {
            if (releaseOccupancy && arenaGrid != null)
            {
                arenaGrid.SetCellOccupied(cellCoord, false);
            }

            if (uncommittedTower != null)
            {
                uncommittedTower.SetActive(false);
                Destroy(uncommittedTower);
            }
        }

        private void LogPurchaseRejectionIfApplicable(PlacementRejectionReason reason, TowerDefinition def)
        {
            int cost = def != null ? def.PurchaseCost : 0;
            string nameLabel = def != null ? def.DisplayName : "Unknown Tower";

            switch (reason)
            {
                case PlacementRejectionReason.InsufficientCoins:
                    int bal = coinWallet != null ? coinWallet.CurrentCoins : 0;
                    Debug.LogWarning($"[TowerPlacementController] Cannot place '{nameLabel}': insufficient Coins (Cost: {cost}, Balance: {bal}).");
                    break;
                case PlacementRejectionReason.MissingWallet:
                    Debug.LogWarning($"[TowerPlacementController] Cannot place paid tower '{nameLabel}' (Cost: {cost}): CoinWallet reference is missing.");
                    break;
                case PlacementRejectionReason.MissingEconomyConfig:
                    Debug.LogWarning($"[TowerPlacementController] Cannot place paid tower '{nameLabel}' (Cost: {cost}): CoinWallet is missing its LevelEconomyConfig.");
                    break;
                case PlacementRejectionReason.InvalidCost:
                    Debug.LogWarning($"[TowerPlacementController] Cannot place '{nameLabel}': invalid negative purchase cost ({cost}).");
                    break;
                case PlacementRejectionReason.TowerLocked:
                    Debug.LogWarning($"[TowerPlacementController] Cannot place '{nameLabel}': tower is locked in Gear permanent progression.");
                    break;
            }
        }

        private void CreatePreview(GameObject sourcePrefab)
        {
            DestroyPreview();

            previewInstance = Instantiate(sourcePrefab);
            previewInstance.name = "PLACEHOLDER_PlacementPreview";
            ApplyTowerScaleAndGround(previewInstance, arenaGrid != null ? arenaGrid.GridOrigin.y : 0f);

            // Strip gameplay components, world labels, and colliders so preview is purely visual
            TowerCombatController combat = previewInstance.GetComponent<TowerCombatController>();
            if (combat != null) Destroy(combat);

            BarrackTower barrack = previewInstance.GetComponent<BarrackTower>();
            if (barrack != null) Destroy(barrack);

            SandguardBastionTower sandguard = previewInstance.GetComponent<SandguardBastionTower>();
            if (sandguard != null) Destroy(sandguard);

            CrystalDrillTower drill = previewInstance.GetComponent<CrystalDrillTower>();
            if (drill != null) Destroy(drill);

            SandbinderTowerController sandbinder = previewInstance.GetComponent<SandbinderTowerController>();
            if (sandbinder != null) Destroy(sandbinder);

            StormcallerTowerController stormcaller = previewInstance.GetComponent<StormcallerTowerController>();
            if (stormcaller != null) Destroy(stormcaller);

            SoulSiphonTowerController soulSiphon = previewInstance.GetComponent<SoulSiphonTowerController>();
            if (soulSiphon != null) Destroy(soulSiphon);

            CrystalBeaconController beacon = previewInstance.GetComponent<CrystalBeaconController>();
            if (beacon != null) Destroy(beacon);

            TowerBase tb = previewInstance.GetComponent<TowerBase>();
            if (tb != null) Destroy(tb);

            TextMesh[] labels = previewInstance.GetComponentsInChildren<TextMesh>(true);
            for (int i = 0; i < labels.Length; i++)
            {
                Destroy(labels[i].gameObject);
            }

            Collider[] colliders = previewInstance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Destroy(colliders[i]);
            }

            // Add thin cell-footprint highlight pad to preview only so the snapped grid cell is unmistakable
            float padSize = arenaGrid != null ? Mathf.Max(0.2f, arenaGrid.CellSize - 0.14f) : 1.86f;
            GameObject footprint = GameObject.CreatePrimitive(PrimitiveType.Cube);
            footprint.name = "PLACEHOLDER_CellFootprint";
            footprint.transform.SetParent(previewInstance.transform, false);
            footprint.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            footprint.transform.localScale = new Vector3(padSize, 0.03f, padSize);
            Collider footprintCol = footprint.GetComponent<Collider>();
            if (footprintCol != null) Destroy(footprintCol);

            previewRenderers = previewInstance.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < previewRenderers.Length; i++)
            {
                previewRenderers[i].shadowCastingMode = ShadowCastingMode.Off;
                previewRenderers[i].receiveShadows = false;
            }
        }

        private void ApplyPreviewMaterial(bool isValid)
        {
            if (previewRenderers == null) return;
            Material targetMat = isValid ? validPreviewMaterial : invalidPreviewMaterial;
            if (targetMat == null) return;

            for (int i = 0; i < previewRenderers.Length; i++)
            {
                if (previewRenderers[i] != null)
                {
                    previewRenderers[i].sharedMaterial = targetMat;
                }
            }
        }

        private void HidePreviewTemporarily()
        {
            hasPreviewTarget = false;
            if (previewInstance != null)
            {
                previewInstance.SetActive(false);
            }
        }

        public float TowerVisualScaleMultiplier => Mathf.Max(0.5f, towerVisualScaleMultiplier);

        private void ApplyTowerScaleAndGround(GameObject target, float groundY)
        {
            if (target == null) return;
            float mult = Mathf.Max(0.5f, towerVisualScaleMultiplier);
            target.transform.localScale *= mult;
            GroundObjectBottom(target, groundY);
        }

        private static void GroundObjectBottom(GameObject target, float groundY)
        {
            if (target == null) return;
            Renderer[] rends = target.GetComponentsInChildren<Renderer>(true);
            float minY = float.MaxValue;
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] == null || rends[i] is ParticleSystemRenderer) continue;
                if (rends[i].GetComponent<TMPro.TMP_Text>() != null || rends[i].GetComponent<TextMesh>() != null) continue;
                float bMin = rends[i].bounds.min.y;
                if (bMin < minY) minY = bMin;
            }
            if (minY < float.MaxValue * 0.5f)
            {
                float deltaY = groundY - minY;
                if (Mathf.Abs(deltaY) > 0.005f)
                {
                    target.transform.position += new Vector3(0f, deltaY, 0f);
                }
            }
        }

        private void DestroyPreview()
        {
            if (previewInstance != null)
            {
                Destroy(previewInstance);
                previewInstance = null;
            }
            previewRenderers = null;
        }

        private void HandleBaseDefeated()
        {
            CancelPlacement();
        }

        private void SubscribeToBaseHealth()
        {
            if (playerBaseHealth == null)
            {
                playerBaseHealth = PlayerBaseHealth.Instance;
            }

            if (playerBaseHealth != null && subscribedBaseHealth != playerBaseHealth)
            {
                UnsubscribeFromBaseHealth();
                subscribedBaseHealth = playerBaseHealth;
                subscribedBaseHealth.OnBaseDefeated += HandleBaseDefeated;
            }
        }

        private void UnsubscribeFromBaseHealth()
        {
            if (subscribedBaseHealth != null)
            {
                subscribedBaseHealth.OnBaseDefeated -= HandleBaseDefeated;
                subscribedBaseHealth = null;
            }
        }

        private void HandleCoinsBalanceChanged(int previousBalance, int newBalance)
        {
            RefreshActivePreview();
        }

        private void RefreshActivePreview()
        {
            if (isPlacing && hasPreviewTarget)
            {
                UpdatePreviewAtWorldPosition(lastPreviewWorldPosition);
            }
        }

        private void SubscribeToWallet()
        {
            if (coinWallet != null && subscribedWallet != coinWallet)
            {
                UnsubscribeFromWallet();
                subscribedWallet = coinWallet;
                subscribedWallet.OnBalanceChanged += HandleCoinsBalanceChanged;
            }
        }

        private void UnsubscribeFromWallet()
        {
            if (subscribedWallet != null)
            {
                subscribedWallet.OnBalanceChanged -= HandleCoinsBalanceChanged;
                subscribedWallet = null;
            }
        }

        private static Vector2 GetMouseScreenPosition()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
            return Input.mousePosition;
#endif
        }

        private static bool WasSelectTogglePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.B);
#endif
        }

        private static bool WasArcherSelectPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.aKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.A);
#endif
        }

        private static bool WasCannonSelectPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.C);
#endif
        }

        private static bool WasBarrackSelectPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.K);
#endif
        }

        private static bool WasConfirmPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }

        private static bool WasCancelPressed()
        {
#if ENABLE_INPUT_SYSTEM
            bool rightClick = Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
            bool escKey = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
            return rightClick || escKey;
#else
            return Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }
}
