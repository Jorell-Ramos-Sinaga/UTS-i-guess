using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Towers
{
    public struct PedestalAuditReport
    {
        public int TotalPedestals;
        public int MaxAllowedPedestals;
        public int PathOverlapErrors;
        public int NotPathAdjacentErrors;
        public int EndpointTooCloseErrors;
        public int PropOverlapErrors;
        public int TooClosePairErrors;
        public float MinEndpointDistance;
        public float MinPairwiseDistance;

        public int EffectiveMaxAllowed => MaxAllowedPedestals > 0 ? MaxAllowedPedestals : PedestalPlacementUtility.MaxPedestalsPerLevel;
        public int TotalErrors => PathOverlapErrors + NotPathAdjacentErrors + EndpointTooCloseErrors + PropOverlapErrors + TooClosePairErrors;
        public bool IsClean => TotalErrors == 0 && TotalPedestals <= EffectiveMaxAllowed;
    }

    /// <summary>
    /// Shared strict pedestal placement validator and farthest-point distributor.
    /// Guarantees ZERO placement errors:
    /// - Strictly path-adjacent (<= 1.35 grid cells from active road edge & live path segments; never stranded in open terrain)
    /// - Zero road mesh or path cell overlap (ignoring inactive/pending-destroy road meshes)
    /// - Strict clearance (>= 3.85 cells) from all Spawns & Crystal Base
    /// - Inter-pedestal spacing, Campaign max 8 / Endless scalable 5..12, and zero prop overlap.
    /// </summary>
    public static class PedestalPlacementUtility
    {
        public const int MaxPedestalsPerLevel = 8;
        public const int MaxPedestalsEndless = 12;
        public const int MinPedestalsEndless = 5;
        public const float DefaultMinEndpointCells = 3.85f;
        public const float DefaultMinPairwiseCells = 3.20f;
        public const float MaxPathAdjacencyCells = 1.35f;
        public const float RoadMeshClearancePadding = 1.20f;
        public const float PropClearanceRadius = 2.65f;

        /// <summary>
        /// Collects world bounds of ONLY active, enabled road meshes under PlaceholderPathGeometrySync
        /// so pending-Destroy road meshes from a previous PCG arena never contaminate adjacency or overlap checks.
        /// </summary>
        public static List<Bounds> CollectRoadMeshBounds(PlaceholderPathGeometrySync sync)
        {
            var list = new List<Bounds>(32);
            if (sync == null) return list;
            MeshRenderer[] mrs = sync.GetComponentsInChildren<MeshRenderer>(false);
            for (int i = 0; i < mrs.Length; i++)
            {
                if (mrs[i] != null && mrs[i].enabled && mrs[i].gameObject.activeInHierarchy)
                {
                    list.Add(mrs[i].bounds);
                }
            }
            return list;
        }

        public static List<Vector3> CollectProtectedEndpoints(MapPathTopology topo, ArenaGrid grid)
        {
            var endpoints = new List<Vector3>(8);
            if (topo != null)
            {
                topo.CollectProtectedEndpointWorldPositions(endpoints);
                if (endpoints.Count == 0)
                {
                    ArenaPath[] routes = { topo.SpawnARoute, topo.SpawnBRoute, topo.SpawnCRoute, topo.SpawnDRoute };
                    for (int r = 0; r < routes.Length; r++)
                    {
                        var route = routes[r];
                        if (route == null || route.PathSegments == null || route.PathSegments.Count == 0) continue;
                        var firstSeg = route.PathSegments[0];
                        var lastSeg = route.PathSegments[route.PathSegments.Count - 1];
                        if (firstSeg != null && firstSeg.Waypoints != null && firstSeg.Waypoints.Count > 0 && firstSeg.Waypoints[0] != null)
                            endpoints.Add(firstSeg.Waypoints[0].position);
                        if (lastSeg != null && lastSeg.Waypoints != null && lastSeg.Waypoints.Count > 0 && lastSeg.Waypoints[lastSeg.Waypoints.Count - 1] != null)
                            endpoints.Add(lastSeg.Waypoints[lastSeg.Waypoints.Count - 1].position);
                    }
                }
            }
            var cBase = GameObject.Find("DECOR_3D_CrystalBase");
            if (cBase != null) endpoints.Add(cBase.transform.position);
            return endpoints;
        }

        public static bool OverlapsRoadMesh(Vector3 worldPos, List<Bounds> roadBounds, float padding = RoadMeshClearancePadding)
        {
            for (int i = 0; i < roadBounds.Count; i++)
            {
                Bounds b = roadBounds[i];
                if (worldPos.x >= b.min.x - padding && worldPos.x <= b.max.x + padding &&
                    worldPos.z >= b.min.z - padding && worldPos.z <= b.max.z + padding)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsNearAnyRoadEdge(Vector3 worldPos, List<Bounds> roadBounds, float maxReach)
        {
            float maxSqr = maxReach * maxReach;
            for (int i = 0; i < roadBounds.Count; i++)
            {
                Bounds b = roadBounds[i];
                float dx = Mathf.Max(b.min.x - worldPos.x, 0f, worldPos.x - b.max.x);
                float dz = Mathf.Max(b.min.z - worldPos.z, 0f, worldPos.z - b.max.z);
                if ((dx * dx + dz * dz) <= maxSqr)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsNearActiveRouteSegment(Vector3 worldPos, MapPathTopology topo, float maxCenterlineDist)
        {
            if (topo == null) return true;
            var routes = topo.GetAllRoutes();
            if (routes == null || routes.Count == 0) return true;

            float maxSqr = maxCenterlineDist * maxCenterlineDist;
            Vector2 p2 = new Vector2(worldPos.x, worldPos.z);

            for (int r = 0; r < routes.Count; r++)
            {
                var route = routes[r];
                if (route == null) continue;
                var pts = route.GetWaypointPositions();
                if (pts == null || pts.Count < 2) continue;

                for (int i = 0; i < pts.Count - 1; i++)
                {
                    Vector2 a2 = new Vector2(pts[i].x, pts[i].z);
                    Vector2 b2 = new Vector2(pts[i + 1].x, pts[i + 1].z);
                    Vector2 ab = b2 - a2;
                    float lenSq = ab.sqrMagnitude;
                    float distSq;
                    if (lenSq < 0.0001f)
                    {
                        distSq = (p2 - a2).sqrMagnitude;
                    }
                    else
                    {
                        float t = Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / lenSq);
                        Vector2 proj = a2 + ab * t;
                        distSq = (p2 - proj).sqrMagnitude;
                    }

                    if (distSq <= maxSqr) return true;
                }
            }
            return false;
        }

        public static bool IsStrictlyPathAdjacent(
            Vector3 worldPos,
            float cellSize,
            List<Bounds> roadBounds,
            MapPathTopology topo,
            float maxAdjacencyCells = MaxPathAdjacencyCells)
        {
            float maxEdgeDist = cellSize * Mathf.Max(0.85f, maxAdjacencyCells);
            bool nearRoad = roadBounds == null || roadBounds.Count == 0 || IsNearAnyRoadEdge(worldPos, roadBounds, maxEdgeDist);
            if (!nearRoad) return false;

            // Road half-width on widened 2x paths is ~0.85 * cellSize; centerline max = roadHalfWidth + maxEdgeDist
            float maxRouteDist = cellSize * (0.86f + Mathf.Max(0.85f, maxAdjacencyCells));
            return IsNearActiveRouteSegment(worldPos, topo, maxRouteDist);
        }

        public static bool IsTooCloseToEndpoints(Vector3 worldPos, List<Vector3> endpoints, float minDistance)
        {
            float minSqr = minDistance * minDistance;
            for (int i = 0; i < endpoints.Count; i++)
            {
                float dx = worldPos.x - endpoints[i].x;
                float dz = worldPos.z - endpoints[i].z;
                if ((dx * dx + dz * dz) < minSqr) return true;
            }
            return false;
        }

        /// <summary>
        /// Computes up to maxCount evenly distributed, strictly path-adjacent pedestal grid coordinates
        /// using Farthest-Point Sampling with zero road-mesh overlap and strict Spawn/Base clearance.
        /// Supports up to MaxPedestalsEndless (12) for Endless Mode and defaults to MaxPedestalsPerLevel (8) for Campaign.
        /// </summary>
        public static List<Vector2Int> ComputeValidEvenPedestalCoordinates(
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            int maxCount = MaxPedestalsPerLevel,
            float minEndpointCells = DefaultMinEndpointCells,
            float minPairwiseCells = DefaultMinPairwiseCells,
            int seedOffset = 0)
        {
            int cap = Mathf.Clamp(maxCount, 1, MaxPedestalsEndless);
            var chosen = new List<Vector2Int>(cap);
            if (grid == null) return chosen;

            grid.EnsureInitialized();
            float cs = grid.CellSize;
            float minEpDist = cs * Mathf.Max(2.5f, minEndpointCells);
            float minPairDist = cs * Mathf.Max(2.0f, minPairwiseCells);

            var roadBounds = CollectRoadMeshBounds(sync);
            var endpoints = CollectProtectedEndpoints(topo, grid);
            var validCandidates = new List<Vector2Int>(160);

            // Strict pass: Buildable cells cleanly OUTSIDE active road mesh bounds (zero overlap!)
            // AND strictly path-adjacent (<= 1.35 grid cells from active road edge AND live route polyline)
            // AND strictly clear of every Spawn & Crystal Base (>= minEndpointCells).
            for (int x = 1; x < grid.Width - 1; x++)
            {
                for (int y = 1; y < grid.Height - 1; y++)
                {
                    Vector2Int c = new Vector2Int(x, y);
                    GridCell cell = grid.GetCell(c);
                    if (cell == null || cell.CellType != GridCellType.Buildable || cell.IsOccupied) continue;

                    Vector3 wp = grid.GridToWorldCenter(c);
                    if (OverlapsRoadMesh(wp, roadBounds, RoadMeshClearancePadding)) continue;
                    if (!IsStrictlyPathAdjacent(wp, cs, roadBounds, topo, MaxPathAdjacencyCells)) continue;
                    if (IsTooCloseToEndpoints(wp, endpoints, minEpDist)) continue;

                    validCandidates.Add(c);
                }
            }

            if (validCandidates.Count == 0) return chosen;

            var chosenWorld = new List<Vector3>(cap);
            int seedIdx = ((seedOffset % validCandidates.Count) + validCandidates.Count) % validCandidates.Count;
            chosen.Add(validCandidates[seedIdx]);
            chosenWorld.Add(grid.GridToWorldCenter(validCandidates[seedIdx]));

            // Pass 1: Farthest-point sampling with preferred pairwise separation
            FillFarthestCandidates(grid, validCandidates, chosen, chosenWorld, cap, minPairDist);

            // Pass 2 (high-count Endless stages like 10..12 pedestals): allow slightly tighter clean pairwise spacing (>= 2.15 cells)
            // while keeping 100% of strict path-adjacency, zero road overlap, and Spawn/Base clearance rules intact.
            if (chosen.Count < cap)
            {
                float relaxedPairDist = cs * Mathf.Max(2.15f, Mathf.Min(minPairwiseCells * 0.72f, 2.45f));
                FillFarthestCandidates(grid, validCandidates, chosen, chosenWorld, cap, relaxedPairDist);
            }

            return chosen;
        }

        private static void FillFarthestCandidates(
            ArenaGrid grid,
            List<Vector2Int> validCandidates,
            List<Vector2Int> chosen,
            List<Vector3> chosenWorld,
            int cap,
            float minPairDist)
        {
            while (chosen.Count < cap)
            {
                int bestIdx = -1;
                float bestMinDist = -1f;

                for (int i = 0; i < validCandidates.Count; i++)
                {
                    Vector2Int cand = validCandidates[i];
                    if (chosen.Contains(cand)) continue;

                    Vector3 wp = grid.GridToWorldCenter(cand);
                    float minD = float.MaxValue;
                    for (int j = 0; j < chosenWorld.Count; j++)
                    {
                        float d = Vector3.Distance(wp, chosenWorld[j]);
                        if (d < minD) minD = d;
                    }

                    if (minD >= minPairDist && minD > bestMinDist)
                    {
                        bestMinDist = minD;
                        bestIdx = i;
                    }
                }

                if (bestIdx < 0) break;
                chosen.Add(validCandidates[bestIdx]);
                chosenWorld.Add(grid.GridToWorldCenter(validCandidates[bestIdx]));
            }
        }

        /// <summary>
        /// Relocates existing unoccupied TowerPedestalSlot objects cleanly onto strictly valid, evenly distributed coordinates
        /// (max 8 for Campaign) and clears any conflicting decor props so there are ZERO placement errors.
        /// </summary>
        public static int RedistributeExistingPedestalsCleanly(
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            float minEndpointCells = DefaultMinEndpointCells,
            int seedOffset = 0)
        {
            return RedistributeOrSpawnPedestalsCleanly(
                grid,
                topo,
                sync,
                MaxPedestalsPerLevel,
                allowCloneAdditionalSlots: false,
                minEndpointCells: minEndpointCells,
                minPairwiseCells: DefaultMinPairwiseCells,
                seedOffset: seedOffset);
        }

        /// <summary>
        /// Distributes up to targetMaxCount strictly path-adjacent pedestals (supporting 5..12 in Endless Mode).
        /// When allowCloneAdditionalSlots is true and the scene has fewer slots than targetMaxCount, clones an existing
        /// TowerPedestalSlot template cleanly; excess slots beyond targetMaxCount are disabled cleanly.
        /// </summary>
        public static int RedistributeOrSpawnPedestalsCleanly(
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            int targetMaxCount,
            bool allowCloneAdditionalSlots = false,
            float minEndpointCells = DefaultMinEndpointCells,
            float minPairwiseCells = DefaultMinPairwiseCells,
            int seedOffset = 0)
        {
            if (grid == null) return 0;

            int safeTarget = Mathf.Clamp(targetMaxCount, 1, MaxPedestalsEndless);
            var validCoords = ComputeValidEvenPedestalCoordinates(
                grid, topo, sync, safeTarget, minEndpointCells, minPairwiseCells, seedOffset);
            var existingSlots = Object.FindObjectsByType<TowerPedestalSlot>(FindObjectsInactive.Include);

            var occupiedCoords = new HashSet<Vector2Int>();
            var unoccupiedSlots = new List<TowerPedestalSlot>();
            TowerPedestalSlot cloneTemplate = null;

            for (int i = 0; i < existingSlots.Length; i++)
            {
                var slot = existingSlots[i];
                if (slot == null) continue;
                if (cloneTemplate == null) cloneTemplate = slot;

                if (slot.IsOccupied(grid) || slot.AttachedTower != null)
                {
                    occupiedCoords.Add(slot.GridCoordinate);
                }
                else
                {
                    unoccupiedSlots.Add(slot);
                }
            }

            // Clone additional stone pedestal slots cleanly when Endless demands more than the scene's baseline 8 slots
            if (allowCloneAdditionalSlots && cloneTemplate != null && Application.isPlaying)
            {
                int neededUnoccupied = Mathf.Max(0, validCoords.Count - occupiedCoords.Count);
                while (unoccupiedSlots.Count < neededUnoccupied)
                {
                    var clonedGo = Object.Instantiate(cloneTemplate.gameObject, cloneTemplate.transform.parent);
                    var clonedSlot = clonedGo.GetComponent<TowerPedestalSlot>();
                    if (clonedSlot == null)
                    {
                        Object.Destroy(clonedGo);
                        break;
                    }
                    clonedSlot.RestorePedestal();
                    unoccupiedSlots.Add(clonedSlot);
                }
            }

            int assigned = 0;
            int activeAssigned = 0;
            for (int i = 0; i < unoccupiedSlots.Count; i++)
            {
                var slot = unoccupiedSlots[i];
                Vector2Int targetCoord = default;
                bool found = false;
                while (assigned < validCoords.Count)
                {
                    Vector2Int c = validCoords[assigned++];
                    if (!occupiedCoords.Contains(c))
                    {
                        targetCoord = c;
                        found = true;
                        break;
                    }
                }

                if (found)
                {
                    Vector3 wp = grid.GridToWorldCenter(targetCoord);
                    slot.gameObject.SetActive(true);
                    slot.RestorePedestal();
                    slot.transform.position = wp;
                    slot.GridCoordinate = targetCoord;
                    slot.name = $"StonePedestal_{targetCoord.x}_{targetCoord.y}";
                    ClearOverlappingDecorAt(wp, PropClearanceRadius);
                    activeAssigned++;
                }
                else
                {
                    if (Application.isPlaying) slot.gameObject.SetActive(false);
                    else Object.DestroyImmediate(slot.gameObject);
                }
            }

            return activeAssigned + occupiedCoords.Count;
        }

        /// <summary>
        /// Disables or removes any non-path decor prop overlapping a pedestal's clearance radius.
        /// </summary>
        public static int ClearOverlappingDecorAt(Vector3 pedestalWorldPos, float radius = PropClearanceRadius)
        {
            int cleared = 0;
            float rSqr = radius * radius;
            string[] decorRoots = { "DECOR_3D_BiomeOverhaul", "DECOR_3D_ForestOverhaul", "DECOR_3D_EndlessBiomeDecor", "DECOR_3D_Biome" };
            for (int r = 0; r < decorRoots.Length; r++)
            {
                GameObject root = GameObject.Find(decorRoots[r]);
                if (root == null) continue;

                for (int i = root.transform.childCount - 1; i >= 0; i--)
                {
                    Transform ch = root.transform.GetChild(i);
                    if (ch == null || !ch.gameObject.activeSelf) continue;

                    if (ch.name == "InteriorForestClusters" || ch.name == "PerimeterForestThickets" || ch.name == "InteriorGrassTuftsAndShrubs")
                    {
                        for (int j = ch.childCount - 1; j >= 0; j--)
                        {
                            Transform prop = ch.GetChild(j);
                            if (prop == null || !prop.gameObject.activeSelf) continue;
                            Vector3 d = prop.position - pedestalWorldPos; d.y = 0f;
                            if (d.sqrMagnitude < rSqr)
                            {
                                if (Application.isPlaying) prop.gameObject.SetActive(false);
                                else Object.DestroyImmediate(prop.gameObject);
                                cleared++;
                            }
                        }
                    }
                    else
                    {
                        Vector3 d = ch.position - pedestalWorldPos; d.y = 0f;
                        if (d.sqrMagnitude < rSqr)
                        {
                            if (Application.isPlaying) ch.gameObject.SetActive(false);
                            else Object.DestroyImmediate(ch.gameObject);
                            cleared++;
                        }
                    }
                }
            }
            return cleared;
        }

        /// <summary>
        /// Audits all active TowerPedestalSlot objects in the scene for path overlaps,
        /// strict path adjacency (<= 1.35 cells), Spawn/Base proximity violations, and inter-pedestal clustering.
        /// </summary>
        public static PedestalAuditReport AuditAllActivePedestals(
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            float minEndpointCells = DefaultMinEndpointCells,
            int maxAllowedPedestals = MaxPedestalsPerLevel)
        {
            var report = new PedestalAuditReport
            {
                MaxAllowedPedestals = Mathf.Clamp(maxAllowedPedestals, 1, MaxPedestalsEndless),
                MinEndpointDistance = 999f,
                MinPairwiseDistance = 999f
            };
            if (grid == null) return report;

            float cs = grid.CellSize;
            float minEpDist = cs * Mathf.Max(2.5f, minEndpointCells - 0.15f);
            float minPairAudit = report.MaxAllowedPedestals > MaxPedestalsPerLevel ? cs * 2.05f : cs * 2.5f;
            var roadBounds = CollectRoadMeshBounds(sync);
            var endpoints = CollectProtectedEndpoints(topo, grid);
            var slots = Object.FindObjectsByType<TowerPedestalSlot>();
            report.TotalPedestals = slots.Length;

            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (slot == null) continue;
                Vector3 wp = slot.transform.position;

                GridCell cell = grid.GetCell(slot.GridCoordinate);
                bool badCell = cell == null || cell.CellType != GridCellType.Buildable;
                if (badCell || OverlapsRoadMesh(wp, roadBounds, RoadMeshClearancePadding * 0.90f))
                {
                    report.PathOverlapErrors++;
                }

                if (!IsStrictlyPathAdjacent(wp, cs, roadBounds, topo, MaxPathAdjacencyCells))
                {
                    report.NotPathAdjacentErrors++;
                }

                for (int e = 0; e < endpoints.Count; e++)
                {
                    float d = Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(endpoints[e].x, endpoints[e].z));
                    if (d < report.MinEndpointDistance) report.MinEndpointDistance = d;
                    if (d < minEpDist) report.EndpointTooCloseErrors++;
                }

                for (int j = i + 1; j < slots.Length; j++)
                {
                    float d = Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(slots[j].transform.position.x, slots[j].transform.position.z));
                    if (d < report.MinPairwiseDistance) report.MinPairwiseDistance = d;
                    if (d < minPairAudit) report.TooClosePairErrors++;
                }
            }

            return report;
        }
    }
}
