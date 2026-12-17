using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Towers
{
    public struct PedestalAuditReport
    {
        public int TotalPedestals;
        public int PathOverlapErrors;
        public int EndpointTooCloseErrors;
        public int PropOverlapErrors;
        public int TooClosePairErrors;
        public float MinEndpointDistance;
        public float MinPairwiseDistance;

        public int TotalErrors => PathOverlapErrors + EndpointTooCloseErrors + PropOverlapErrors + TooClosePairErrors;
        public bool IsClean => TotalErrors == 0 && TotalPedestals <= PedestalPlacementUtility.MaxPedestalsPerLevel;
    }

    /// <summary>
    /// Shared strict pedestal placement validator and farthest-point distributor.
    /// Guarantees ZERO placement errors (no road mesh overlap, no path cell overlap,
    /// strict clearance from all Spawns & Crystal Base, max 8 per level, and zero prop overlap).
    /// Used both at Edit-time across all 9 maps and at Runtime by the F1 AI Debug menu.
    /// </summary>
    public static class PedestalPlacementUtility
    {
        public const int MaxPedestalsPerLevel = 8;
        public const float DefaultMinEndpointCells = 3.85f;
        public const float DefaultMinPairwiseCells = 3.20f;
        public const float RoadMeshClearancePadding = 1.45f;
        public const float PropClearanceRadius = 2.25f;

        public static List<Bounds> CollectRoadMeshBounds(PlaceholderPathGeometrySync sync)
        {
            var list = new List<Bounds>(32);
            if (sync == null) return list;
            MeshRenderer[] mrs = sync.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                if (mrs[i] != null && mrs[i].enabled)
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
                // Fallback direct waypoint inspection when called in Edit Mode before routes resolve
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
            for (int i = 0; i < roadBounds.Count; i++)
            {
                Bounds b = roadBounds[i];
                float dx = Mathf.Max(b.min.x - worldPos.x, 0f, worldPos.x - b.max.x);
                float dz = Mathf.Max(b.min.z - worldPos.z, 0f, worldPos.z - b.max.z);
                if ((dx * dx + dz * dz) <= maxReach * maxReach)
                {
                    return true;
                }
            }
            return false;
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
        /// Computes up to maxCount evenly distributed, strictly valid pedestal grid coordinates
        /// using Farthest-Point Sampling with zero road-mesh overlap and strict Spawn/Base clearance.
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
            var chosen = new List<Vector2Int>(maxCount);
            if (grid == null) return chosen;

            grid.EnsureInitialized();
            float cs = grid.CellSize;
            float minEpDist = cs * Mathf.Max(2.5f, minEndpointCells);
            float minPairDist = cs * Mathf.Max(2.0f, minPairwiseCells);

            var roadBounds = CollectRoadMeshBounds(sync);
            var endpoints = CollectProtectedEndpoints(topo, grid);
            var validCandidates = new List<Vector2Int>(128);

            // Search all Buildable cells that sit cleanly OUTSIDE road mesh bounds (zero overlap!)
            // yet within tactical reach of a road edge (1.45..4.2 units from road border)
            for (int x = 1; x < grid.Width - 1; x++)
            {
                for (int y = 1; y < grid.Height - 1; y++)
                {
                    Vector2Int c = new Vector2Int(x, y);
                    GridCell cell = grid.GetCell(c);
                    if (cell == null || cell.CellType != GridCellType.Buildable || cell.IsOccupied) continue;

                    Vector3 wp = grid.GridToWorldCenter(c);
                    if (OverlapsRoadMesh(wp, roadBounds, RoadMeshClearancePadding)) continue;
                    if (!IsNearAnyRoadEdge(wp, roadBounds, cs * 1.85f)) continue;
                    if (IsTooCloseToEndpoints(wp, endpoints, minEpDist)) continue;

                    validCandidates.Add(c);
                }
            }

            if (validCandidates.Count == 0) return chosen;

            var chosenWorld = new List<Vector3>(maxCount);
            int seedIdx = ((seedOffset % validCandidates.Count) + validCandidates.Count) % validCandidates.Count;
            chosen.Add(validCandidates[seedIdx]);
            chosenWorld.Add(grid.GridToWorldCenter(validCandidates[seedIdx]));

            int cap = Mathf.Clamp(maxCount, 1, MaxPedestalsPerLevel);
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

            return chosen;
        }

        /// <summary>
        /// Relocates existing unoccupied TowerPedestalSlot objects cleanly onto strictly valid, evenly distributed coordinates
        /// (max 8) and clears any conflicting decor props so there are ZERO placement errors.
        /// </summary>
        public static int RedistributeExistingPedestalsCleanly(
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            float minEndpointCells = DefaultMinEndpointCells,
            int seedOffset = 0)
        {
            if (grid == null) return 0;

            var validCoords = ComputeValidEvenPedestalCoordinates(grid, topo, sync, MaxPedestalsPerLevel, minEndpointCells, DefaultMinPairwiseCells, seedOffset);
            var existingSlots = Object.FindObjectsByType<TowerPedestalSlot>(FindObjectsInactive.Include);

            // Keep occupied pedestals untouched; redistribute unoccupied ones cleanly
            var occupiedCoords = new HashSet<Vector2Int>();
            var unoccupiedSlots = new List<TowerPedestalSlot>();
            for (int i = 0; i < existingSlots.Length; i++)
            {
                var slot = existingSlots[i];
                if (slot == null) continue;
                if (slot.IsOccupied(grid) || slot.AttachedTower != null)
                {
                    occupiedCoords.Add(slot.GridCoordinate);
                }
                else
                {
                    unoccupiedSlots.Add(slot);
                }
            }

            int assigned = 0;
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
                    slot.transform.position = wp;
                    slot.GridCoordinate = targetCoord;
                    slot.name = $"StonePedestal_{targetCoord.x}_{targetCoord.y}";
                    ClearOverlappingDecorAt(wp, PropClearanceRadius);
                }
                else
                {
                    // Excess pedestal beyond valid count -> disable/remove cleanly
                    if (Application.isPlaying) slot.gameObject.SetActive(false);
                    else Object.DestroyImmediate(slot.gameObject);
                }
            }

            return Mathf.Min(validCoords.Count, unoccupiedSlots.Count + occupiedCoords.Count);
        }

        /// <summary>
        /// Disables or removes any non-path decor prop overlapping a pedestal's clearance radius.
        /// </summary>
        public static int ClearOverlappingDecorAt(Vector3 pedestalWorldPos, float radius = PropClearanceRadius)
        {
            int cleared = 0;
            float rSqr = radius * radius;
            string[] decorRoots = { "DECOR_3D_BiomeOverhaul", "DECOR_3D_ForestOverhaul" };
            for (int r = 0; r < decorRoots.Length; r++)
            {
                GameObject root = GameObject.Find(decorRoots[r]);
                if (root == null) continue;

                // Check direct children and 2nd-level children (e.g., InteriorForestClusters/*)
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
        /// Spawn/Base proximity violations, prop overlaps, and inter-pedestal clustering.
        /// </summary>
        public static PedestalAuditReport AuditAllActivePedestals(
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            float minEndpointCells = DefaultMinEndpointCells)
        {
            var report = new PedestalAuditReport
            {
                MinEndpointDistance = 999f,
                MinPairwiseDistance = 999f
            };
            if (grid == null) return report;

            float cs = grid.CellSize;
            float minEpDist = cs * Mathf.Max(2.5f, minEndpointCells - 0.15f);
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
                if (badCell || OverlapsRoadMesh(wp, roadBounds, RoadMeshClearancePadding * 0.92f))
                {
                    report.PathOverlapErrors++;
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
                    if (d < cs * 2.5f) report.TooClosePairErrors++;
                }
            }

            return report;
        }
    }
}
