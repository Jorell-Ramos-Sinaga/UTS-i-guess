using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Interactive 3D ornate stone pedestal placed on a valid Buildable cell.
    /// Clicking this pedestal opens the Side Tower build menu (showing unlocked towers and LOCKED towers).
    /// When a tower is built on this spot, the stone pedestal hides so the tower replaces it naturally.
    /// When the tower is sold or destroyed, the stone pedestal becomes visible again.
    /// </summary>
    public class TowerPedestalSlot : MonoBehaviour
    {
        private static readonly Dictionary<Vector2Int, TowerPedestalSlot> ActiveSlotsByCoord = new Dictionary<Vector2Int, TowerPedestalSlot>();

        [SerializeField] private Vector2Int gridCoordinate;
        [SerializeField] private GameObject highlightRing;
        [SerializeField] private GameObject visualRoot;
        [SerializeField] private Collider pedestalCollider;
        [SerializeField] private Transform crystalBeacon;
        [SerializeField] private float pulseSpeed = 2.4f;
        [SerializeField] private float pulseAmplitude = 0.08f;

        private TowerBase attachedTower;
        private ArenaGrid cachedGrid;
        private Vector3 beaconBaseLocalPos;
        private Vector3 beaconBaseLocalScale;
        private bool beaconCached;
        private float phaseOffset;

        public Vector2Int GridCoordinate
        {
            get => gridCoordinate;
            set
            {
                UnregisterSlot();
                gridCoordinate = value;
                RegisterSlot();
            }
        }

        public GameObject VisualRoot => visualRoot != null ? visualRoot : ResolveVisualRoot();
        public TowerBase AttachedTower => attachedTower;
        public bool IsPedestalVisible
        {
            get
            {
                GameObject vis = VisualRoot;
                return vis != null ? vis.activeSelf : gameObject.activeSelf;
            }
        }

        private void OnEnable()
        {
            if (pedestalCollider == null) pedestalCollider = GetComponent<Collider>();
            phaseOffset = (gridCoordinate.x * 0.73f + gridCoordinate.y * 1.19f);
            CacheBeaconTransform();
            RegisterSlot();
        }

        private void OnDisable()
        {
            UnregisterSlot();
        }

        private void Update()
        {
            if (!IsPedestalVisible) return;
            if (!beaconCached) CacheBeaconTransform();
            if (crystalBeacon != null && crystalBeacon.gameObject.activeInHierarchy)
            {
                float t = Time.unscaledTime * pulseSpeed + phaseOffset;
                float s = Mathf.Sin(t);
                crystalBeacon.localPosition = beaconBaseLocalPos + new Vector3(0f, s * pulseAmplitude, 0f);
                crystalBeacon.Rotate(0f, 38f * Time.unscaledDeltaTime, 0f, Space.Self);
                float pulse = 1.0f + s * 0.08f;
                crystalBeacon.localScale = beaconBaseLocalScale * pulse;
            }
        }

        private void CacheBeaconTransform()
        {
            if (crystalBeacon == null && VisualRoot != null)
            {
                Transform f = VisualRoot.transform.Find("FloatingBuildCrystal");
                if (f != null) crystalBeacon = f;
            }
            if (crystalBeacon != null)
            {
                beaconBaseLocalPos = crystalBeacon.localPosition;
                beaconBaseLocalScale = crystalBeacon.localScale;
                beaconCached = true;
            }
        }

        private void LateUpdate()
        {
            // Automatic fallback: if our attached tower was destroyed externally, restore the stone pedestal.
            if (attachedTower == null && !IsPedestalVisible)
            {
                if (cachedGrid == null) cachedGrid = FindAnyObjectByType<ArenaGrid>();
                if (!IsOccupied(cachedGrid))
                {
                    RestorePedestal();
                }
            }
        }

        public void Configure(Vector2Int coord, GameObject ring = null, GameObject visuals = null, Transform beacon = null)
        {
            UnregisterSlot();
            gridCoordinate = coord;
            highlightRing = ring;
            if (visuals != null) visualRoot = visuals;
            if (beacon != null) crystalBeacon = beacon;
            beaconCached = false;
            if (pedestalCollider == null) pedestalCollider = GetComponent<Collider>();
            CacheBeaconTransform();
            RegisterSlot();
        }

        public bool IsOccupied(ArenaGrid grid)
        {
            if (grid == null) return false;
            GridCell cell = grid.GetCell(gridCoordinate);
            return cell != null && cell.IsOccupied;
        }

        public void SetHighlightVisible(bool visible)
        {
            if (highlightRing != null)
            {
                highlightRing.SetActive(visible);
            }
        }

        /// <summary>
        /// Hides the 3D stone pedestal visuals and collider so the placed tower replaces it naturally.
        /// </summary>
        public void HideForTower(TowerBase tower)
        {
            attachedTower = tower;
            SetHighlightVisible(false);
            GameObject vis = VisualRoot;
            if (vis != null && vis != gameObject)
            {
                vis.SetActive(false);
            }
            else
            {
                SetChildRenderersEnabled(false);
            }

            if (pedestalCollider == null) pedestalCollider = GetComponent<Collider>();
            if (pedestalCollider != null) pedestalCollider.enabled = false;
        }

        /// <summary>
        /// Restores the visible 3D stone pedestal when a tower is sold or removed from this spot.
        /// </summary>
        public void RestorePedestal()
        {
            attachedTower = null;
            GameObject vis = VisualRoot;
            if (vis != null && vis != gameObject)
            {
                vis.SetActive(true);
            }
            else
            {
                SetChildRenderersEnabled(true);
            }

            if (pedestalCollider == null) pedestalCollider = GetComponent<Collider>();
            if (pedestalCollider != null) pedestalCollider.enabled = true;
            SetHighlightVisible(true);
        }

        public static bool TryGetByCoordinate(Vector2Int coord, out TowerPedestalSlot slot)
        {
            return ActiveSlotsByCoord.TryGetValue(coord, out slot) && slot != null;
        }

        public static void NotifyTowerPlaced(Vector2Int coord, TowerBase tower)
        {
            if (TryGetByCoordinate(coord, out TowerPedestalSlot slot))
            {
                slot.HideForTower(tower);
            }
        }

        public static void NotifyTowerRemoved(Vector2Int coord)
        {
            if (TryGetByCoordinate(coord, out TowerPedestalSlot slot))
            {
                slot.RestorePedestal();
            }
        }

        private void RegisterSlot()
        {
            if (isActiveAndEnabled)
            {
                ActiveSlotsByCoord[gridCoordinate] = this;
            }
        }

        private void UnregisterSlot()
        {
            if (ActiveSlotsByCoord.TryGetValue(gridCoordinate, out TowerPedestalSlot existing) && existing == this)
            {
                ActiveSlotsByCoord.Remove(gridCoordinate);
            }
        }

        private GameObject ResolveVisualRoot()
        {
            Transform t = transform.Find("PedestalVisuals");
            if (t != null)
            {
                visualRoot = t.gameObject;
                return visualRoot;
            }
            return null;
        }

        private void SetChildRenderersEnabled(bool enabledState)
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null) renderers[i].enabled = enabledState;
            }
        }
    }
}
