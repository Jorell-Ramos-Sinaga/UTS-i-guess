using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Automatically generates and synchronizes grid-aligned placeholder road geometry
    /// under Environment/PLACEHOLDER_Path from the scene's serialized MapPathTopology segments.
    /// - Deduplicates shared physical segments (e.g., Shared_Path_1 is generated exactly once).
    /// - Updates automatically in Edit Mode when any waypoint Transform or grid setting changes.
    /// - Skips regeneration when the topology/grid signature hash has not changed.
    /// - Keeps ArenaGrid path-cell classification synchronized after every rebuild.
    /// </summary>
    [ExecuteAlways]
    public class PlaceholderPathGeometrySync : MonoBehaviour
    {
        public const string GeneratedPrefix = "PLACEHOLDER_Generated_";
        public const string CustomVisualSlotPrefix = "PLACEHOLDER_CustomVisual_";

        [Header("Scene References")]
        [SerializeField] private MapPathTopology mapPathTopology;
        [SerializeField] private ArenaGrid arenaGrid;

        [Header("Swap-Friendly Placeholder Visual Slots — Road")]
        [Tooltip("Material applied to generated placeholder road geometry.")]
        [SerializeField] private Material pathMaterial;
        [Tooltip("Optional custom placeholder prefab instantiated for each road leg/cell (defaults to Unity Cube primitive when unassigned).")]
        [SerializeField] private GameObject roadSegmentPrefab;

        [Header("Swap-Friendly Placeholder Visual Slots — Arena & Markers")]
        [Tooltip("Optional ground plane Transform whose Renderer receives groundMaterial when visual slots are applied.")]
        [SerializeField] private Transform groundVisualTarget;
        [SerializeField] private Material groundMaterial;

        [Tooltip("Optional parent Transform containing placeholder grid line renderers.")]
        [SerializeField] private Transform gridVisualRoot;
        [SerializeField] private Material gridLineMaterial;

        [Tooltip("Optional parent Transform containing Spawn_A, Spawn_B, Spawn_C marker GameObjects.")]
        [SerializeField] private Transform spawnPointsRoot;
        [SerializeField] private Material spawnMarkerMaterial;
        [Tooltip("Optional custom placeholder prefab instantiated under each Spawn marker when visual slots are applied (defaults to existing primitives when unassigned).")]
        [SerializeField] private GameObject spawnMarkerPrefab;

        [Tooltip("Optional shared Base root Transform containing placeholder Base pad/crystal visuals.")]
        [SerializeField] private Transform baseVisualRoot;
        [SerializeField] private Material basePadMaterial;
        [SerializeField] private Material baseCrystalMaterial;
        [Tooltip("Optional custom placeholder prefab instantiated under the Base root when visual slots are applied (defaults to existing primitives when unassigned).")]
        [SerializeField] private GameObject baseMarkerPrefab;

        [Header("Placeholder Road Geometry Settings")]
        [Tooltip("When true, road width automatically matches ArenaGrid.CellSize (falls back to fallbackRoadWidth if ArenaGrid is unassigned).")]
        [SerializeField] private bool matchGridCellSize = true;
        [Min(0.5f)]
        [SerializeField] private float roadWidthMultiplier = 1f;
        [SerializeField] private bool generateFootpathBorder = false;
        [SerializeField] private Material footpathBorderMaterial;
        [Min(0.2f)]
        [SerializeField] private float fallbackRoadWidth = 2f;
        [SerializeField] private float roadSurfaceY = 0.03f;
        [Min(0.01f)]
        [SerializeField] private float roadThickness = 0.06f;
        [Tooltip("Automatically refresh road geometry in Edit Mode whenever waypoints or grid parameters change.")]
        [SerializeField] private bool autoSyncInEditMode = true;

        [Header("Grid & Ground Dimension Sync")]
        [Tooltip("When true, PLACEHOLDER_Grid lines automatically regenerate when ArenaGrid dimensions, cellSize, or gridOrigin change.")]
        [SerializeField] private bool syncGridLinesWithArenaGrid = true;
        [Tooltip("When true, PLACEHOLDER_Ground XZ position and scale automatically match ArenaGrid world bounds during grid sync.")]
        [SerializeField] private bool syncGroundBoundsWithArenaGrid = true;
        [SerializeField] private float gridLineY = 0.01f;
        [Min(0.01f)]
        [SerializeField] private float gridLineThickness = 0.06f;

        [SerializeField, HideInInspector] private int lastBuiltSignatureHash;
        [SerializeField, HideInInspector] private int lastBuiltGridSignatureHash;

        private int rebuildCount;
        private readonly List<ArenaPathSegment> uniqueSegmentsBuffer = new List<ArenaPathSegment>(8);

        public MapPathTopology Topology => mapPathTopology;
        public ArenaGrid Grid => arenaGrid;
        public Material PathMaterial => pathMaterial;
        public GameObject RoadSegmentPrefab => roadSegmentPrefab;
        public Material GroundMaterial => groundMaterial;
        public Material GridLineMaterial => gridLineMaterial;
        public Material SpawnMarkerMaterial => spawnMarkerMaterial;
        public GameObject SpawnMarkerPrefab => spawnMarkerPrefab;
        public Material BasePadMaterial => basePadMaterial;
        public Material BaseCrystalMaterial => baseCrystalMaterial;
        public GameObject BaseMarkerPrefab => baseMarkerPrefab;
        public int RebuildCount => rebuildCount;
        public int LastBuiltSignatureHash => lastBuiltSignatureHash;

        private void OnEnable()
        {
            if (!Application.isPlaying && autoSyncInEditMode)
            {
                RefreshIfChanged();
            }
        }

        private void Update()
        {
            if (Application.isPlaying || !autoSyncInEditMode) return;
            RefreshIfChanged();
        }

        /// <summary>
        /// Checks whether any waypoint position, segment list, material, or grid dimension has changed
        /// since the last build. Rebuilds placeholder road geometry and ArenaGrid only when changed.
        /// Returns true if a rebuild occurred, false if geometry was already up to date.
        /// </summary>
        public bool RefreshIfChanged()
        {
            if (mapPathTopology == null) return false;

            int currentHash = ComputeSignatureHash();
            bool hasGeneratedChildren = CountGeneratedSegmentContainers() > 0;
            if (hasGeneratedChildren && currentHash == lastBuiltSignatureHash)
            {
                return false;
            }

            return RebuildRoadGeometry();
        }

        /// <summary>
        /// Forces a clean rebuild of all generated placeholder road meshes from unique ArenaPathSegments
        /// and refreshes ArenaGrid path-cell classification.
        /// </summary>
        [ContextMenu("Rebuild Placeholder Road Geometry")]
        public bool RebuildRoadGeometry()
        {
            if (mapPathTopology == null)
            {
                Debug.LogWarning($"[PlaceholderPathGeometrySync] '{name}' has no MapPathTopology assigned.");
                return false;
            }

            CollectUniqueSegments(uniqueSegmentsBuffer);
            ClearGeneratedChildren();

            float roadWidth = GetEffectiveRoadWidth();
            for (int s = 0; s < uniqueSegmentsBuffer.Count; s++)
            {
                ArenaPathSegment seg = uniqueSegmentsBuffer[s];
                if (seg == null) continue;

                GameObject segContainer = new GameObject($"{GeneratedPrefix}{seg.SegmentLabel}");
                segContainer.transform.SetParent(transform, false);

                IReadOnlyList<Transform> wps = seg.Waypoints;
                if (wps == null || wps.Count < 2) continue;

                int pieceIndex = 1;
                for (int i = 0; i < wps.Count - 1; i++)
                {
                    if (wps[i] == null || wps[i + 1] == null) continue;
                    Vector3 a = wps[i].position;
                    Vector3 b = wps[i + 1].position;
                    Vector3 delta = new Vector3(b.x - a.x, 0f, b.z - a.z);
                    float dist = delta.magnitude;
                    if (dist <= 0.001f) continue;

                    bool isOrthogonal = Mathf.Abs(delta.x) <= 0.05f || Mathf.Abs(delta.z) <= 0.05f;
                    if (isOrthogonal || arenaGrid == null)
                    {
                        float spanX = Mathf.Abs(delta.x) + roadWidth;
                        float spanZ = Mathf.Abs(delta.z) + roadWidth;
                        Vector3 center = new Vector3((a.x + b.x) * 0.5f, roadSurfaceY, (a.z + b.z) * 0.5f);
                        CreateRoadCube(
                            segContainer.transform,
                            $"{GeneratedPrefix}{seg.SegmentLabel}_Leg_{pieceIndex:D2}",
                            center,
                            new Vector3(spanX, roadThickness, spanZ));
                        pieceIndex++;
                    }
                    else
                    {
                        // For diagonal/non-orthogonal edits, generate grid-aligned tiles along the centerline
                        // so Renderer.bounds stay exact for ArenaGrid path-cell classification.
                        float step = Mathf.Max(0.15f, roadWidth * 0.2f);
                        int samples = Mathf.Max(2, Mathf.CeilToInt(dist / step));
                        HashSet<Vector2Int> emittedCells = new HashSet<Vector2Int>();
                        for (int k = 0; k <= samples; k++)
                        {
                            Vector3 samplePos = Vector3.Lerp(a, b, (float)k / samples);
                            if (arenaGrid.TryWorldToGrid(samplePos, out Vector2Int coord) && emittedCells.Add(coord))
                            {
                                Vector3 cellCenter = arenaGrid.GridToWorldCenter(coord);
                                CreateRoadCube(
                                    segContainer.transform,
                                    $"{GeneratedPrefix}{seg.SegmentLabel}_Cell_{coord.x}_{coord.y}",
                                    new Vector3(cellCenter.x, roadSurfaceY, cellCenter.z),
                                    new Vector3(roadWidth, roadThickness, roadWidth));
                                pieceIndex++;
                            }
                        }
                    }
                }
            }

            lastBuiltSignatureHash = ComputeSignatureHash();
            rebuildCount++;

            if (arenaGrid != null)
            {
                arenaGrid.RebuildGrid();
                if (syncGridLinesWithArenaGrid && gridVisualRoot != null)
                {
                    int currentGridHash = ComputeGridSignatureHash();
                    int expectedLines = (arenaGrid.Width + 1) + (arenaGrid.Height + 1);
                    if (currentGridHash != lastBuiltGridSignatureHash || gridVisualRoot.childCount != expectedLines)
                    {
                        RebuildPlaceholderGridLines();
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Rebuilds placeholder grid lines under gridVisualRoot and aligns groundVisualTarget XZ bounds
        /// to match ArenaGrid's current width, height, cellSize, and gridOrigin.
        /// </summary>
        [ContextMenu("Rebuild Placeholder Grid Lines")]
        public bool RebuildPlaceholderGridLines()
        {
            if (arenaGrid == null || gridVisualRoot == null)
            {
                return false;
            }

            if (arenaGrid.Width <= 0 || arenaGrid.Height <= 0 || arenaGrid.CellSize <= 0f)
            {
                Debug.LogWarning($"[PlaceholderPathGeometrySync] Cannot rebuild grid lines: invalid ArenaGrid dimensions ({arenaGrid.Width}x{arenaGrid.Height}, cellSize={arenaGrid.CellSize}).");
                return false;
            }

            float cellSize = arenaGrid.CellSize;
            float totalWidth = arenaGrid.Width * cellSize;
            float totalHeight = arenaGrid.Height * cellSize;
            Vector3 origin = arenaGrid.GridOrigin;
            float centerX = origin.x + totalWidth * 0.5f;
            float centerZ = origin.z + totalHeight * 0.5f;

            // Remove existing placeholder grid line children cleanly
            for (int i = gridVisualRoot.childCount - 1; i >= 0; i--)
            {
                Transform child = gridVisualRoot.GetChild(i);
                if (child == null) continue;
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }

            // Vertical lines along Z (Width + 1)
            for (int x = 0; x <= arenaGrid.Width; x++)
            {
                float worldX = origin.x + x * cellSize;
                CreateGridLineCube(
                    gridVisualRoot,
                    $"PLACEHOLDER_GridLine_X_{x:D2}",
                    new Vector3(worldX, origin.y + gridLineY, centerZ),
                    new Vector3(gridLineThickness, 0.02f, totalHeight));
            }

            // Horizontal lines along X (Height + 1)
            for (int z = 0; z <= arenaGrid.Height; z++)
            {
                float worldZ = origin.z + z * cellSize;
                CreateGridLineCube(
                    gridVisualRoot,
                    $"PLACEHOLDER_GridLine_Z_{z:D2}",
                    new Vector3(centerX, origin.y + gridLineY, worldZ),
                    new Vector3(totalWidth, 0.02f, gridLineThickness));
            }

            if (syncGroundBoundsWithArenaGrid && groundVisualTarget != null)
            {
                Vector3 gPos = groundVisualTarget.position;
                Vector3 gScale = groundVisualTarget.localScale;
                groundVisualTarget.position = new Vector3(centerX, gPos.y, centerZ);
                groundVisualTarget.localScale = new Vector3(totalWidth, gScale.y, totalHeight);
            }

            lastBuiltGridSignatureHash = ComputeGridSignatureHash();
            return true;
        }

        private void CreateGridLineCube(Transform parent, string lineName, Vector3 worldPos, Vector3 scale)
        {
            GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
            line.name = lineName;
            line.transform.SetParent(parent, false);
            line.transform.position = worldPos;
            line.transform.localScale = scale;

            Collider col = line.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            Renderer rend = line.GetComponent<Renderer>();
            if (rend != null && gridLineMaterial != null)
            {
                rend.sharedMaterial = gridLineMaterial;
            }
        }

        private int ComputeGridSignatureHash()
        {
            if (arenaGrid == null) return 0;
            unchecked
            {
                int hash = 23;
                hash = hash * 31 + arenaGrid.Width;
                hash = hash * 31 + arenaGrid.Height;
                hash = hash * 31 + Mathf.RoundToInt(arenaGrid.CellSize * 1000f);
                hash = hash * 31 + Mathf.RoundToInt(arenaGrid.GridOrigin.x * 1000f);
                hash = hash * 31 + Mathf.RoundToInt(arenaGrid.GridOrigin.z * 1000f);
                hash = hash * 31 + Mathf.RoundToInt(gridLineY * 1000f);
                hash = hash * 31 + Mathf.RoundToInt(gridLineThickness * 1000f);
                hash = hash * 31 + DeterministicStringHash(gridLineMaterial != null ? gridLineMaterial.name : string.Empty);
                return hash;
            }
        }

        /// <summary>
        /// Returns the number of top-level generated segment containers currently under this object.
        /// </summary>
        public int CountGeneratedSegmentContainers()
        {
            int count = 0;
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                if (child != null && child.name.StartsWith(GeneratedPrefix, StringComparison.Ordinal))
                {
                    count++;
                }
            }
            return count;
        }

        public float RoadWidthMultiplier => Mathf.Max(0.5f, roadWidthMultiplier);

        private float GetEffectiveRoadWidth()
        {
            float baseWidth = (matchGridCellSize && arenaGrid != null && arenaGrid.CellSize > 0.05f)
                ? arenaGrid.CellSize
                : Mathf.Max(0.2f, fallbackRoadWidth);
            return baseWidth * Mathf.Max(0.5f, roadWidthMultiplier);
        }

        private void CollectUniqueSegments(List<ArenaPathSegment> output)
        {
            output.Clear();
            if (mapPathTopology == null) return;

            HashSet<ArenaPathSegment> seen = new HashSet<ArenaPathSegment>();
            ArenaPath[] routes =
            {
                mapPathTopology.SpawnARoute,
                mapPathTopology.SpawnBRoute,
                mapPathTopology.SpawnCRoute,
                mapPathTopology.SpawnDRoute
            };

            for (int r = 0; r < routes.Length; r++)
            {
                ArenaPath route = routes[r];
                if (route == null || !route.UsesSegmentComposition) continue;

                IReadOnlyList<ArenaPathSegment> segs = route.PathSegments;
                for (int s = 0; s < segs.Count; s++)
                {
                    ArenaPathSegment seg = segs[s];
                    if (seg != null && seen.Add(seg))
                    {
                        output.Add(seg);
                    }
                }
            }
        }

        private void ClearGeneratedChildren()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (child == null) continue;
                if (!child.name.StartsWith(GeneratedPrefix, StringComparison.Ordinal)) continue;

                if (Application.isPlaying)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
                else
                {
                    DestroyImmediate(child.gameObject);
                }
            }
        }

        /// <summary>
        /// Applies all configured swap-friendly placeholder visual slots (materials and optional prefab overrides)
        /// for Road, Ground, Grid, Spawn markers, and Base markers without modifying gameplay logic.
        /// </summary>
        [ContextMenu("Apply Placeholder Visual Slots")]
        public int ApplyPlaceholderVisualSlots()
        {
            int updatedCount = 0;

            // 1. Road material / prefab
            if (RebuildRoadGeometry())
            {
                updatedCount++;
            }

            // 2. Ground material
            if (groundVisualTarget != null && groundMaterial != null)
            {
                Renderer groundRend = groundVisualTarget.GetComponent<Renderer>();
                if (groundRend != null)
                {
                    groundRend.sharedMaterial = groundMaterial;
                    updatedCount++;
                }
            }

            // 3. Grid lines (rebuild to match ArenaGrid dimensions & apply gridLineMaterial)
            if (gridVisualRoot != null)
            {
                if (syncGridLinesWithArenaGrid && arenaGrid != null)
                {
                    if (RebuildPlaceholderGridLines())
                    {
                        updatedCount += gridVisualRoot.childCount;
                    }
                }
                else if (gridLineMaterial != null)
                {
                    Renderer[] gridRenderers = gridVisualRoot.GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < gridRenderers.Length; i++)
                    {
                        if (gridRenderers[i] != null)
                        {
                            gridRenderers[i].sharedMaterial = gridLineMaterial;
                            updatedCount++;
                        }
                    }
                }
            }

            // 4. Spawn marker visual slot (material + optional custom placeholder prefab)
            if (spawnPointsRoot != null)
            {
                for (int i = 0; i < spawnPointsRoot.childCount; i++)
                {
                    Transform spawnMarker = spawnPointsRoot.GetChild(i);
                    if (spawnMarker == null) continue;

                    ClearCustomVisualChildren(spawnMarker);
                    if (spawnMarkerPrefab != null)
                    {
                        GameObject custom = InstantiateVisualSlotPrefab(spawnMarkerPrefab, spawnMarker, $"{CustomVisualSlotPrefix}Spawn_{spawnMarker.name}");
                        if (custom != null && spawnMarkerMaterial != null)
                        {
                            ApplyMaterialToNonTextRenderers(custom.transform, spawnMarkerMaterial);
                        }
                        updatedCount++;
                    }
                    else if (spawnMarkerMaterial != null)
                    {
                        updatedCount += ApplyMaterialToNonTextRenderers(spawnMarker, spawnMarkerMaterial);
                    }
                }
            }

            // 5. Base visual slot (pad/crystal materials + optional custom placeholder prefab)
            if (baseVisualRoot != null)
            {
                ClearCustomVisualChildren(baseVisualRoot);
                if (baseMarkerPrefab != null)
                {
                    GameObject customBase = InstantiateVisualSlotPrefab(baseMarkerPrefab, baseVisualRoot, $"{CustomVisualSlotPrefix}Base");
                    if (customBase != null && basePadMaterial != null)
                    {
                        ApplyMaterialToNonTextRenderers(customBase.transform, basePadMaterial);
                    }
                    updatedCount++;
                }
                else
                {
                    for (int i = 0; i < baseVisualRoot.childCount; i++)
                    {
                        Transform child = baseVisualRoot.GetChild(i);
                        if (child == null) continue;
                        Renderer rend = child.GetComponent<Renderer>();
                        if (rend == null || rend is MeshRenderer && child.GetComponent<TMPro.TMP_Text>() != null) continue;

                        if (child.name.IndexOf("Crystal", StringComparison.OrdinalIgnoreCase) >= 0 && baseCrystalMaterial != null)
                        {
                            rend.sharedMaterial = baseCrystalMaterial;
                            updatedCount++;
                        }
                        else if (child.name.IndexOf("Pad", StringComparison.OrdinalIgnoreCase) >= 0 && basePadMaterial != null)
                        {
                            rend.sharedMaterial = basePadMaterial;
                            updatedCount++;
                        }
                    }
                }
            }

            return updatedCount;
        }

        private void CreateRoadCube(Transform parent, string cubeName, Vector3 worldCenter, Vector3 scale)
        {
            GameObject piece;
            if (roadSegmentPrefab != null)
            {
                piece = Instantiate(roadSegmentPrefab, parent, false);
                piece.name = cubeName;
                piece.transform.position = worldCenter;
                piece.transform.localScale = scale;
            }
            else
            {
                piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                piece.name = cubeName;
                piece.transform.SetParent(parent, false);
                piece.transform.position = worldCenter;
                piece.transform.localScale = scale;
            }

            Collider[] cols = piece.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null) continue;
                if (Application.isPlaying) Destroy(cols[i]);
                else DestroyImmediate(cols[i]);
            }

            if (pathMaterial != null)
            {
                ApplyMaterialToNonTextRenderers(piece.transform, pathMaterial);
            }

            if (generateFootpathBorder && footpathBorderMaterial != null)
            {
                GameObject border = GameObject.CreatePrimitive(PrimitiveType.Cube);
                border.name = $"{piece.name}_FootpathBorder";
                border.transform.SetParent(parent, false);
                border.transform.position = new Vector3(worldCenter.x, worldCenter.y - 0.016f, worldCenter.z);
                border.transform.localScale = new Vector3(scale.x + 0.44f, Mathf.Max(0.02f, scale.y * 0.85f), scale.z + 0.44f);
                Collider bCol = border.GetComponent<Collider>();
                if (bCol != null)
                {
                    if (Application.isPlaying) Destroy(bCol);
                    else DestroyImmediate(bCol);
                }
                Renderer bRend = border.GetComponent<Renderer>();
                if (bRend != null) bRend.sharedMaterial = footpathBorderMaterial;
            }
        }

        private static GameObject InstantiateVisualSlotPrefab(GameObject prefab, Transform parent, string instanceName)
        {
            if (prefab == null || parent == null) return null;
            GameObject instance = Instantiate(prefab, parent, false);
            instance.name = instanceName;
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            return instance;
        }

        private static void ClearCustomVisualChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null || !child.name.StartsWith(CustomVisualSlotPrefix, StringComparison.Ordinal)) continue;
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
        }

        private static int ApplyMaterialToNonTextRenderers(Transform root, Material material)
        {
            if (root == null || material == null) return 0;
            int count = 0;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer rend = renderers[i];
                if (rend == null) continue;
                if (rend.GetComponent<TMPro.TMP_Text>() != null || rend.GetComponent<TextMesh>() != null) continue;
                rend.sharedMaterial = material;
                count++;
            }
            return count;
        }

        private int ComputeSignatureHash()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + Mathf.RoundToInt(GetEffectiveRoadWidth() * 1000f);
                hash = hash * 31 + (generateFootpathBorder ? 1 : 0);
                hash = hash * 31 + DeterministicStringHash(footpathBorderMaterial != null ? footpathBorderMaterial.name : string.Empty);
                hash = hash * 31 + Mathf.RoundToInt(roadSurfaceY * 1000f);
                hash = hash * 31 + Mathf.RoundToInt(roadThickness * 1000f);
                hash = hash * 31 + DeterministicStringHash(pathMaterial != null ? pathMaterial.name : string.Empty);
                hash = hash * 31 + DeterministicStringHash(roadSegmentPrefab != null ? roadSegmentPrefab.name : string.Empty);

                if (arenaGrid != null)
                {
                    hash = hash * 31 + arenaGrid.Width;
                    hash = hash * 31 + arenaGrid.Height;
                    hash = hash * 31 + Mathf.RoundToInt(arenaGrid.CellSize * 1000f);
                    hash = hash * 31 + Mathf.RoundToInt(arenaGrid.GridOrigin.x * 1000f);
                    hash = hash * 31 + Mathf.RoundToInt(arenaGrid.GridOrigin.z * 1000f);
                }

                List<ArenaPathSegment> segs = new List<ArenaPathSegment>(8);
                CollectUniqueSegments(segs);
                hash = hash * 31 + segs.Count;

                for (int s = 0; s < segs.Count; s++)
                {
                    ArenaPathSegment seg = segs[s];
                    IReadOnlyList<Transform> wps = seg.Waypoints;
                    hash = hash * 31 + DeterministicStringHash(seg.SegmentLabel);
                    hash = hash * 31 + (wps != null ? wps.Count : 0);
                    if (wps == null) continue;

                    for (int i = 0; i < wps.Count; i++)
                    {
                        if (wps[i] == null)
                        {
                            hash = hash * 31;
                            continue;
                        }
                        Vector3 p = wps[i].position;
                        hash = hash * 31 + Mathf.RoundToInt(p.x * 1000f);
                        hash = hash * 31 + Mathf.RoundToInt(p.y * 1000f);
                        hash = hash * 31 + Mathf.RoundToInt(p.z * 1000f);
                    }
                }

                return hash;
            }
        }

        private static int DeterministicStringHash(string value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            unchecked
            {
                int h = (int)2166136261;
                for (int i = 0; i < value.Length; i++)
                {
                    h ^= value[i];
                    h *= 16777619;
                }
                return h;
            }
        }
    }
}
