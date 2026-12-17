using System;
using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Snapshot of visual topology elements rendered by MapPathTopology Scene View Gizmos.
    /// Exposed publicly so Scene View visualization and automated verification inspect the exact same source of truth.
    /// </summary>
    public readonly struct SegmentBoundaryGizmoLink
    {
        public string FromSegmentLabel { get; }
        public string ToSegmentLabel { get; }
        public Vector3 FromPosition { get; }
        public Vector3 ToPosition { get; }
        public bool IsConnectedSharedJoint { get; }

        public SegmentBoundaryGizmoLink(
            string fromLabel,
            string toLabel,
            Vector3 fromPos,
            Vector3 toPos,
            bool connected)
        {
            FromSegmentLabel = fromLabel;
            ToSegmentLabel = toLabel;
            FromPosition = fromPos;
            ToPosition = toPos;
            IsConnectedSharedJoint = connected;
        }
    }

    public sealed class TopologyGizmoSnapshot
    {
        public bool IsTopologyValid { get; set; }
        public List<Vector3> SpawnPositions { get; } = new List<Vector3>();
        public bool HasSharedBase { get; set; }
        public Vector3 SharedBasePosition { get; set; }
        public List<IReadOnlyList<Vector3>> SegmentPolylines { get; } = new List<IReadOnlyList<Vector3>>();
        public List<Vector3> UniqueWaypointPositions { get; } = new List<Vector3>();
        public List<SegmentBoundaryGizmoLink> BoundaryLinks { get; } = new List<SegmentBoundaryGizmoLink>();
    }

    /// <summary>
    /// Resolves and validates the approved 3-Spawn -> 2-Path -> 1-Shared-Base topology:
    /// - SpawnA and SpawnB start on distinct prefix segments and merge into Shared Path 1 (LogicalPathId.Path1).
    /// - SpawnC follows an independent Path 2 (LogicalPathId.Path2).
    /// - Path 1 and Path 2 share zero intermediate waypoints, segments, or physical path cells before the shared Base.
    /// - All three resolved routes terminate at the single shared Base.
    /// - Provides Scene View Gizmos and Inspector validation so maps remain 100% editable in the Unity Editor.
    /// </summary>
    public class MapPathTopology : MonoBehaviour
    {
        [Header("Resolved Spawn Routes")]
        [SerializeField] private ArenaPath spawnARoute;
        [SerializeField] private ArenaPath spawnBRoute;
        [SerializeField] private ArenaPath spawnCRoute;
        [Tooltip("Optional 4th branch route for Very Hard / Extreme 4-branch maps.")]
        [SerializeField] private ArenaPath spawnDRoute;

        [Header("Topology Mode")]
        [Tooltip("When true, allows flexible 1-, 2-, 3-, or 4-branch sawtooth topologies (any valid assigned routes terminating at the shared Base) and maps wave SpawnIds cleanly onto active branches.")]
        [SerializeField] private bool allowFlexibleBranchTopology = false;

        [Header("Optional Shared Base & Grid Validation References")]
        [Tooltip("Optional explicit Shared Base Transform. When assigned, all three routes must terminate at this position.")]
        [SerializeField] private Transform sharedBaseTransform;

        [Tooltip("Optional ArenaGrid reference used to verify grid validity, blocked-cell conflicts, and Path 1 / Path 2 cell separation.")]
        [SerializeField] private ArenaGrid arenaGrid;

        [Header("Validation Tolerances")]
        [Min(0.001f)]
        [SerializeField] private float endpointMatchTolerance = 0.05f;

        [Min(0.001f)]
        [SerializeField] private float intermediateClearanceEpsilon = 0.10f;

        [Header("Scene View Gizmos (Editable Map Aids)")]
        [SerializeField] private bool showTopologyGizmos = true;
        [SerializeField] private bool showSceneLabels = true;
        [SerializeField] private float gizmoLiftY = 0.30f;
        [SerializeField] private Color spawnGizmoColor = new Color(1.0f, 0.45f, 0.15f, 1.0f);
        [SerializeField] private Color baseGizmoColor = new Color(0.20f, 0.55f, 1.0f, 1.0f);
        [SerializeField] private Color path1GizmoColor = new Color(0.25f, 0.95f, 0.45f, 1.0f);
        [SerializeField] private Color path2GizmoColor = new Color(0.95f, 0.80f, 0.20f, 1.0f);
        [SerializeField] private Color connectedJointColor = new Color(0.15f, 1.0f, 0.95f, 1.0f);
        [SerializeField] private Color invalidGizmoColor = new Color(1.0f, 0.15f, 0.20f, 1.0f);

        private readonly List<Vector3> cachedSpawnPositions = new List<Vector3>(4);
        private readonly List<ArenaPath> cachedAllRoutes = new List<ArenaPath>(4);
        private int flexibleSpawnDRotator;

        public ArenaPath SpawnARoute => spawnARoute;
        public ArenaPath SpawnBRoute => spawnBRoute;
        public ArenaPath SpawnCRoute => spawnCRoute;
        public ArenaPath SpawnDRoute => spawnDRoute;

        public void SyncSharedBaseTransformToRouteEnd()
        {
            if (sharedBaseTransform == null) return;
            ArenaPath primaryRoute = spawnARoute ?? spawnBRoute ?? spawnCRoute ?? spawnDRoute;
            if (primaryRoute != null && primaryRoute.PathSegments != null && primaryRoute.PathSegments.Count > 0)
            {
                var lastSeg = primaryRoute.PathSegments[primaryRoute.PathSegments.Count - 1];
                if (lastSeg != null && lastSeg.Waypoints != null && lastSeg.Waypoints.Count > 0)
                {
                    var endWp = lastSeg.Waypoints[lastSeg.Waypoints.Count - 1];
                    if (endWp != null) sharedBaseTransform.position = endWp.position;
                }
            }
        }

        /// <summary>
        /// Replaces the active runtime routes on this topology with newly generated PCG branches
        /// (used by Endless Mode from-scratch map shifts; never touches Campaign scenes).
        /// </summary>
        public void ConfigureRuntimeBranches(
            ArenaPath routeA,
            ArenaPath routeB,
            ArenaPath routeC,
            ArenaPath routeD,
            Vector3 newBaseWorldPosition)
        {
            allowFlexibleBranchTopology = true;
            spawnARoute = routeA;
            spawnBRoute = routeB;
            spawnCRoute = routeC;
            spawnDRoute = routeD;
            if (sharedBaseTransform != null)
            {
                sharedBaseTransform.position = newBaseWorldPosition;
            }
            cachedAllRoutes.Clear();
            cachedSpawnPositions.Clear();
        }
        public bool AllowFlexibleBranchTopology
        {
            get => allowFlexibleBranchTopology;
            set => allowFlexibleBranchTopology = value;
        }
        public int ActiveBranchCount
        {
            get
            {
                int count = 0;
                if (spawnARoute != null) count++;
                if (spawnBRoute != null) count++;
                if (spawnCRoute != null) count++;
                if (spawnDRoute != null) count++;
                return count;
            }
        }
        public Transform SharedBaseTransform => sharedBaseTransform;
        public ArenaGrid Grid => arenaGrid;

        public bool ShowTopologyGizmos
        {
            get => showTopologyGizmos;
            set => showTopologyGizmos = value;
        }

        /// <summary>
        /// Returns the single shared Base world position when the topology is valid, or Vector3.zero otherwise.
        /// </summary>
        public Vector3 SharedBasePosition
        {
            get
            {
                if (sharedBaseTransform != null)
                {
                    return sharedBaseTransform.position;
                }
                return spawnARoute != null && spawnARoute.IsValidRoute(endpointMatchTolerance)
                    ? spawnARoute.BasePosition
                    : Vector3.zero;
            }
        }

        /// <summary>
        /// Configures the topology references programmatically for scene builders or automated tests.
        /// </summary>
        public void ConfigureTopology(
            ArenaPath routeA,
            ArenaPath routeB,
            ArenaPath routeC,
            Transform optionalSharedBase = null,
            ArenaGrid optionalArenaGrid = null)
        {
            spawnARoute = routeA;
            spawnBRoute = routeB;
            spawnCRoute = routeC;
            sharedBaseTransform = optionalSharedBase;
            arenaGrid = optionalArenaGrid;
        }

        /// <summary>
        /// Retrieves the validated ArenaPath for the given SpawnId. Returns false if SpawnId or topology is invalid.
        /// </summary>
        public bool TryGetRoute(SpawnId spawnId, out ArenaPath route)
        {
            route = null;
            if (!Enum.IsDefined(typeof(SpawnId), spawnId))
            {
                return false;
            }

            if (!IsValidTopology())
            {
                return false;
            }

            if (allowFlexibleBranchTopology)
            {
                route = ResolveFlexibleRoute(spawnId);
                return route != null;
            }

            route = GetRawRouteReference(spawnId);
            return route != null;
        }

        private ArenaPath ResolveFlexibleRoute(SpawnId spawnId)
        {
            var active = new List<ArenaPath>(4);
            if (spawnARoute != null) active.Add(spawnARoute);
            if (spawnBRoute != null) active.Add(spawnBRoute);
            if (spawnCRoute != null) active.Add(spawnCRoute);
            if (spawnDRoute != null) active.Add(spawnDRoute);
            if (active.Count == 0) return null;

            // On 4-branch maps, alternate SpawnC requests between SpawnC and SpawnD so all 4 branches receive enemies
            if (spawnId == SpawnId.SpawnC && spawnCRoute != null && spawnDRoute != null)
            {
                flexibleSpawnDRotator = (flexibleSpawnDRotator + 1) & 1;
                return flexibleSpawnDRotator == 0 ? spawnCRoute : spawnDRoute;
            }

            ArenaPath direct = GetRawRouteReference(spawnId);
            if (direct != null) return direct;

            int idx = Mathf.Abs((int)spawnId) % active.Count;
            return active[idx];
        }

        /// <summary>
        /// Retrieves the validated ArenaPath for the given SpawnId, or null if invalid.
        /// </summary>
        public ArenaPath GetRoute(SpawnId spawnId)
        {
            return TryGetRoute(spawnId, out ArenaPath route) ? route : null;
        }

        /// <summary>
        /// Retrieves the world-space Spawn position for the requested SpawnId when the topology is valid.
        /// </summary>
        public bool TryGetSpawnPosition(SpawnId spawnId, out Vector3 spawnPosition)
        {
            if (TryGetRoute(spawnId, out ArenaPath route))
            {
                spawnPosition = route.SpawnPosition;
                return true;
            }

            spawnPosition = Vector3.zero;
            return false;
        }

        /// <summary>
        /// Returns the three unique Spawn positions in [SpawnA, SpawnB, SpawnC] order when valid, or an empty list if invalid.
        /// </summary>
        public IReadOnlyList<Vector3> GetSpawnPositions()
        {
            cachedSpawnPositions.Clear();
            if (!IsValidTopology())
            {
                return cachedSpawnPositions;
            }

            if (spawnARoute != null) cachedSpawnPositions.Add(spawnARoute.SpawnPosition);
            if (spawnBRoute != null) cachedSpawnPositions.Add(spawnBRoute.SpawnPosition);
            if (spawnCRoute != null) cachedSpawnPositions.Add(spawnCRoute.SpawnPosition);
            if (spawnDRoute != null) cachedSpawnPositions.Add(spawnDRoute.SpawnPosition);
            return cachedSpawnPositions;
        }

        /// <summary>
        /// Returns all resolved ArenaPath instances when valid, or an empty list if invalid.
        /// </summary>
        public IReadOnlyList<ArenaPath> GetAllRoutes()
        {
            cachedAllRoutes.Clear();
            if (!IsValidTopology())
            {
                return cachedAllRoutes;
            }

            if (spawnARoute != null) cachedAllRoutes.Add(spawnARoute);
            if (spawnBRoute != null) cachedAllRoutes.Add(spawnBRoute);
            if (spawnCRoute != null) cachedAllRoutes.Add(spawnCRoute);
            if (spawnDRoute != null) cachedAllRoutes.Add(spawnDRoute);
            return cachedAllRoutes;
        }

        /// <summary>
        /// Appends all configured Spawn and Base endpoint world positions (even if only partially configured)
        /// for multi-endpoint placement and root buffer protection.
        /// </summary>
        public void CollectProtectedEndpointWorldPositions(List<Vector3> results)
        {
            if (results == null) return;
            results.Clear();

            AddRouteEndpointsIfPresent(spawnARoute, results);
            AddRouteEndpointsIfPresent(spawnBRoute, results);
            AddRouteEndpointsIfPresent(spawnCRoute, results);
            AddRouteEndpointsIfPresent(spawnDRoute, results);

            if (sharedBaseTransform != null)
            {
                AddUniquePosition(results, sharedBaseTransform.position, endpointMatchTolerance);
            }
        }

        /// <summary>
        /// Evaluates whether a Path GridCell belongs strictly to the requested LogicalPathId (Path1 vs Path2),
        /// excluding the opposite logical path and the shared terminal Base convergence cell.
        /// </summary>
        public bool IsCellOnLogicalPath(ArenaGrid grid, Vector2Int coord, LogicalPathId targetLogicalPath)
        {
            if (grid == null || !grid.IsValidCoordinate(coord)) return false;
            if (!IsValidTopology()) return false;

            if (grid.TryWorldToGrid(SharedBasePosition, out Vector2Int baseCell) && coord == baseCell)
            {
                return false;
            }

            HashSet<Vector2Int> path1Cells = new HashSet<Vector2Int>();
            CollectRasterizedRouteCells(grid, spawnARoute.Waypoints, "SpawnA", true, baseCell, path1Cells, null);
            CollectRasterizedRouteCells(grid, spawnBRoute.Waypoints, "SpawnB", true, baseCell, path1Cells, null);

            HashSet<Vector2Int> path2Cells = new HashSet<Vector2Int>();
            CollectRasterizedRouteCells(grid, spawnCRoute.Waypoints, "SpawnC", true, baseCell, path2Cells, null);

            if (targetLogicalPath == LogicalPathId.Path1)
            {
                if (path2Cells.Contains(coord)) return false;
                if (path1Cells.Contains(coord)) return true;

                Vector3 center = grid.GridToWorldCenter(coord);
                float d1 = Mathf.Min(
                    MinDistancePointToPolylineXZ(center, spawnARoute.GetWaypointPositions()),
                    MinDistancePointToPolylineXZ(center, spawnBRoute.GetWaypointPositions()));
                float d2 = MinDistancePointToPolylineXZ(center, spawnCRoute.GetWaypointPositions());
                return d1 <= grid.CellSize * 0.6f && d1 < d2;
            }
            else
            {
                if (path1Cells.Contains(coord)) return false;
                if (path2Cells.Contains(coord)) return true;

                Vector3 center = grid.GridToWorldCenter(coord);
                float d1 = Mathf.Min(
                    MinDistancePointToPolylineXZ(center, spawnARoute.GetWaypointPositions()),
                    MinDistancePointToPolylineXZ(center, spawnBRoute.GetWaypointPositions()));
                float d2 = MinDistancePointToPolylineXZ(center, spawnCRoute.GetWaypointPositions());
                return d2 <= grid.CellSize * 0.6f && d2 < d1;
            }
        }

        public bool IsValidTopology()
        {
            return ValidateTopology(arenaGrid, out _);
        }

        public bool ValidateTopology(out string errorSummary)
        {
            bool valid = ValidateTopology(arenaGrid, out List<string> errors);
            errorSummary = valid ? string.Empty : string.Join(" | ", errors);
            return valid;
        }

        public bool ValidateTopology(out List<string> errors)
        {
            return ValidateTopology(arenaGrid, out errors);
        }

        [ContextMenu("Validate Map Topology")]
        public void ContextValidateTopology()
        {
            if (ValidateTopology(arenaGrid, out List<string> errors))
            {
                Debug.Log($"[MapPathTopology] '{name}' is VALID (3 Spawns -> 2 Logical Paths -> 1 Shared Base at {SharedBasePosition}).");
            }
            else
            {
                Debug.LogError($"[MapPathTopology] '{name}' validation FAILED ({errors.Count} issue(s)):\n - " + string.Join("\n - ", errors));
            }
        }

        [ContextMenu("Sync Road Geometry & Rebuild Grid")]
        public void ContextSyncRoadGeometryAndRebuildGrid()
        {
            PlaceholderPathGeometrySync sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
            if (sync != null)
            {
                sync.RebuildRoadGeometry();
            }
            else if (arenaGrid != null)
            {
                arenaGrid.RebuildGrid();
            }

            ContextValidateTopology();
        }

        [ContextMenu("Snap All Unique Segment Waypoints To Grid Centers")]
        public void ContextSnapAllWaypointsToGridCenters()
        {
            ArenaGrid targetGrid = arenaGrid != null ? arenaGrid : FindAnyObjectByType<ArenaGrid>();
            if (targetGrid == null)
            {
                Debug.LogWarning($"[MapPathTopology] Cannot snap waypoints on '{name}': no ArenaGrid assigned or found.");
                return;
            }

            HashSet<ArenaPathSegment> uniqueSegments = new HashSet<ArenaPathSegment>();
            HashSet<Transform> processedWaypoints = new HashSet<Transform>();
            int snappedCount = 0;

            ArenaPath[] routes = { spawnARoute, spawnBRoute, spawnCRoute };
            for (int r = 0; r < routes.Length; r++)
            {
                ArenaPath route = routes[r];
                if (route == null || !route.UsesSegmentComposition) continue;

                IReadOnlyList<ArenaPathSegment> segs = route.PathSegments;
                for (int s = 0; s < segs.Count; s++)
                {
                    ArenaPathSegment seg = segs[s];
                    if (seg != null && uniqueSegments.Add(seg))
                    {
                        snappedCount += seg.SnapWaypointsToGridCenters(targetGrid, processedWaypoints);
                    }
                }
            }

            PlaceholderPathGeometrySync sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
            if (sync != null)
            {
                sync.RebuildRoadGeometry();
            }
            else
            {
                targetGrid.RebuildGrid();
            }

            Debug.Log($"[MapPathTopology] Snapped {snappedCount} unique waypoint(s) across {uniqueSegments.Count} segment(s) to ArenaGrid cell centers.");
        }

        /// <summary>
        /// Performs comprehensive structural and spatial validation of the 3-Spawn -> 2-Path -> 1-Base topology,
        /// returning every actionable Editor configuration error rather than silently accepting invalid setups.
        /// </summary>
        public bool ValidateTopology(ArenaGrid gridOverride, out List<string> errors)
        {
            errors = new List<string>();
            float endpointTol = Mathf.Max(0.001f, endpointMatchTolerance);
            float clearanceTol = Mathf.Max(0.001f, intermediateClearanceEpsilon);

            // 0. Optional ArenaGrid structural validation (dimensions, cellSize, blockedCells)
            if (gridOverride != null)
            {
                if (!gridOverride.ValidateGridConfiguration(out List<string> gridErrors))
                {
                    errors.AddRange(gridErrors);
                    return false;
                }
            }

            // Flexible 1..4 branch sawtooth topology validation
            if (allowFlexibleBranchTopology)
            {
                return ValidateFlexibleTopology(endpointTol, errors);
            }

            // 1. Non-null and distinct ArenaPath component references
            if (spawnARoute == null) errors.Add("SpawnA route reference is missing (assign SpawnA ArenaPath in Inspector).");
            if (spawnBRoute == null) errors.Add("SpawnB route reference is missing (assign SpawnB ArenaPath in Inspector).");
            if (spawnCRoute == null) errors.Add("SpawnC route reference is missing (assign SpawnC ArenaPath in Inspector).");
            if (errors.Count > 0) return false;

            if (ReferenceEquals(spawnARoute, spawnBRoute))
                errors.Add("SpawnA and SpawnB cannot reference the exact same ArenaPath instance.");
            if (ReferenceEquals(spawnARoute, spawnCRoute))
                errors.Add("SpawnA and SpawnC cannot reference the exact same ArenaPath instance.");
            if (ReferenceEquals(spawnBRoute, spawnCRoute))
                errors.Add("SpawnB and SpawnC cannot reference the exact same ArenaPath instance.");

            // 2. Individual ArenaPath validity (segments, disconnected boundaries, waypoints, markers)
            if (!spawnARoute.ValidateRoute(out string errA, endpointTol))
                errors.Add($"SpawnA route invalid: {errA}");
            if (!spawnBRoute.ValidateRoute(out string errB, endpointTol))
                errors.Add($"SpawnB route invalid: {errB}");
            if (!spawnCRoute.ValidateRoute(out string errC, endpointTol))
                errors.Add($"SpawnC route invalid: {errC}");

            if (errors.Count > 0) return false;

            // 3. LogicalPathId assignments (SpawnA & SpawnB -> Path1; SpawnC -> Path2)
            if (spawnARoute.LogicalPathId != LogicalPathId.Path1)
            {
                errors.Add($"SpawnA route '{spawnARoute.name}' must resolve to LogicalPathId.Path1, but is set to {spawnARoute.LogicalPathId}.");
            }
            if (spawnBRoute.LogicalPathId != LogicalPathId.Path1)
            {
                errors.Add($"SpawnB route '{spawnBRoute.name}' must resolve to LogicalPathId.Path1, but is set to {spawnBRoute.LogicalPathId}.");
            }
            if (spawnCRoute.LogicalPathId != LogicalPathId.Path2)
            {
                errors.Add($"SpawnC route '{spawnCRoute.name}' must resolve to LogicalPathId.Path2, but is set to {spawnCRoute.LogicalPathId}.");
            }

            // 4. Segment composition & Shared Path 1 merge rules for SpawnA and SpawnB
            ValidatePath1MergeComposition(errors);

            // 5. Unique Spawn positions (no duplicate Spawns and no Spawn coinciding with Base)
            Vector3 spawnPosA = spawnARoute.SpawnPosition;
            Vector3 spawnPosB = spawnBRoute.SpawnPosition;
            Vector3 spawnPosC = spawnCRoute.SpawnPosition;

            if (ReferenceEquals(spawnARoute.SpawnWaypointTransform, spawnBRoute.SpawnWaypointTransform)
                || Vector3.Distance(spawnPosA, spawnPosB) <= endpointTol)
            {
                errors.Add("Duplicate Spawn position detected between SpawnA and SpawnB.");
            }
            if (ReferenceEquals(spawnARoute.SpawnWaypointTransform, spawnCRoute.SpawnWaypointTransform)
                || Vector3.Distance(spawnPosA, spawnPosC) <= endpointTol)
            {
                errors.Add("Duplicate Spawn position detected between SpawnA and SpawnC.");
            }
            if (ReferenceEquals(spawnBRoute.SpawnWaypointTransform, spawnCRoute.SpawnWaypointTransform)
                || Vector3.Distance(spawnPosB, spawnPosC) <= endpointTol)
            {
                errors.Add("Duplicate Spawn position detected between SpawnB and SpawnC.");
            }

            // 6. Single shared Base termination across all 3 routes
            Vector3 basePosA = spawnARoute.BasePosition;
            Vector3 basePosB = spawnBRoute.BasePosition;
            Vector3 basePosC = spawnCRoute.BasePosition;

            if (Vector3.Distance(basePosA, basePosB) > endpointTol)
            {
                errors.Add($"SpawnA Base ({basePosA}) and SpawnB Base ({basePosB}) do not terminate at the same Base.");
            }
            if (Vector3.Distance(basePosA, basePosC) > endpointTol)
            {
                errors.Add($"Path 1 Base ({basePosA}) and Path 2 Base ({basePosC}) do not terminate at the same shared Base.");
            }
            if (sharedBaseTransform != null)
            {
                Vector3 expectedBase = sharedBaseTransform.position;
                if (Vector3.Distance(basePosA, expectedBase) > endpointTol
                    || Vector3.Distance(basePosB, expectedBase) > endpointTol
                    || Vector3.Distance(basePosC, expectedBase) > endpointTol)
                {
                    errors.Add($"All routes must terminate at sharedBaseTransform '{sharedBaseTransform.name}' ({expectedBase}).");
                }
            }

            if (Vector3.Distance(spawnPosA, basePosA) <= endpointTol
                || Vector3.Distance(spawnPosB, basePosB) <= endpointTol
                || Vector3.Distance(spawnPosC, basePosC) <= endpointTol)
            {
                errors.Add("A Spawn position cannot coincide with the shared Base position.");
            }

            // 7. Strict separation of Path 1 (SpawnA/SpawnB) and Path 2 (SpawnC) before the Base + Grid checks
            ValidatePath1AndPath2Separation(clearanceTol, gridOverride, errors);

            return errors.Count == 0;
        }

        /// <summary>
        /// Builds the exact visual topology representation rendered by Scene View Gizmos:
        /// Spawn markers, Shared Base marker, unique physical segments, waypoints, and segment boundary joints.
        /// </summary>
        public TopologyGizmoSnapshot BuildGizmoSnapshot()
        {
            TopologyGizmoSnapshot snap = new TopologyGizmoSnapshot
            {
                IsTopologyValid = IsValidTopology()
            };

            ArenaPath[] routes = { spawnARoute, spawnBRoute, spawnCRoute };
            HashSet<ArenaPathSegment> seenSegments = new HashSet<ArenaPathSegment>();
            HashSet<Transform> seenWaypointTransforms = new HashSet<Transform>();

            for (int r = 0; r < routes.Length; r++)
            {
                ArenaPath route = routes[r];
                if (route == null) continue;

                if (route.SpawnWaypointTransform != null)
                {
                    AddUniquePosition(snap.SpawnPositions, route.SpawnWaypointTransform.position, endpointMatchTolerance);
                }
                else if (route.UsesSegmentComposition && route.PathSegments.Count > 0 && route.PathSegments[0] != null && route.PathSegments[0].StartWaypoint != null)
                {
                    AddUniquePosition(snap.SpawnPositions, route.PathSegments[0].StartPosition, endpointMatchTolerance);
                }

                if (route.UsesSegmentComposition && route.PathSegments.Count > 0)
                {
                    IReadOnlyList<ArenaPathSegment> segs = route.PathSegments;
                    for (int s = 0; s < segs.Count; s++)
                    {
                        ArenaPathSegment seg = segs[s];
                        if (seg == null) continue;

                        if (seenSegments.Add(seg))
                        {
                            IReadOnlyList<Vector3> pts = seg.GetWaypointPositions();
                            if (pts != null && pts.Count >= 2)
                            {
                                snap.SegmentPolylines.Add(new List<Vector3>(pts));
                            }

                            IReadOnlyList<Transform> wps = seg.Waypoints;
                            for (int w = 0; w < wps.Count; w++)
                            {
                                if (wps[w] != null && seenWaypointTransforms.Add(wps[w]))
                                {
                                    snap.UniqueWaypointPositions.Add(wps[w].position);
                                }
                            }
                        }

                        if (s > 0 && segs[s - 1] != null)
                        {
                            Transform prevEnd = segs[s - 1].EndWaypoint;
                            Transform nextStart = seg.StartWaypoint;
                            if (prevEnd != null && nextStart != null)
                            {
                                bool connected = ReferenceEquals(prevEnd, nextStart);
                                snap.BoundaryLinks.Add(new SegmentBoundaryGizmoLink(
                                    segs[s - 1].SegmentLabel,
                                    seg.SegmentLabel,
                                    prevEnd.position,
                                    nextStart.position,
                                    connected));
                            }
                        }
                    }
                }
                else
                {
                    IReadOnlyList<Vector3> pts = route.GetWaypointPositions();
                    if (pts != null && pts.Count >= 2)
                    {
                        snap.SegmentPolylines.Add(new List<Vector3>(pts));
                    }

                    IReadOnlyList<Transform> wps = route.Waypoints;
                    for (int w = 0; w < wps.Count; w++)
                    {
                        if (wps[w] != null && seenWaypointTransforms.Add(wps[w]))
                        {
                            snap.UniqueWaypointPositions.Add(wps[w].position);
                        }
                    }
                }
            }

            if (sharedBaseTransform != null)
            {
                snap.HasSharedBase = true;
                snap.SharedBasePosition = sharedBaseTransform.position;
            }
            else if (spawnARoute != null && spawnARoute.BaseWaypointTransform != null)
            {
                snap.HasSharedBase = true;
                snap.SharedBasePosition = spawnARoute.BasePosition;
            }

            return snap;
        }

        private void OnDrawGizmos()
        {
            if (!showTopologyGizmos) return;

            TopologyGizmoSnapshot snap = BuildGizmoSnapshot();
            Vector3 lift = Vector3.up * gizmoLiftY;

            // 1. Draw route/segment polylines colored by logical path
            DrawRoutePolylineGizmos(spawnARoute, path1GizmoColor, snap.IsTopologyValid, lift);
            DrawRoutePolylineGizmos(spawnBRoute, path1GizmoColor, snap.IsTopologyValid, lift);
            DrawRoutePolylineGizmos(spawnCRoute, path2GizmoColor, snap.IsTopologyValid, lift);

            // 2. Draw all unique waypoint handles/spheres
            Gizmos.color = snap.IsTopologyValid ? Color.white : invalidGizmoColor;
            for (int i = 0; i < snap.UniqueWaypointPositions.Count; i++)
            {
                Gizmos.DrawWireSphere(snap.UniqueWaypointPositions[i] + lift, 0.18f);
            }

            // 3. Draw segment boundary connection indicators (cyan wire cube when connected, red bridge when disconnected)
            for (int i = 0; i < snap.BoundaryLinks.Count; i++)
            {
                SegmentBoundaryGizmoLink link = snap.BoundaryLinks[i];
                if (link.IsConnectedSharedJoint)
                {
                    Gizmos.color = connectedJointColor;
                    Gizmos.DrawWireCube(link.FromPosition + lift, new Vector3(0.55f, 0.25f, 0.55f));
                }
                else
                {
                    Gizmos.color = invalidGizmoColor;
                    Gizmos.DrawLine(link.FromPosition + lift, link.ToPosition + lift);
                    Gizmos.DrawSphere(link.FromPosition + lift, 0.28f);
                    Gizmos.DrawSphere(link.ToPosition + lift, 0.28f);
                }
            }

            // 4. Draw Spawn markers
            DrawSpawnGizmo(spawnARoute, "Spawn A", lift);
            DrawSpawnGizmo(spawnBRoute, "Spawn B", lift);
            DrawSpawnGizmo(spawnCRoute, "Spawn C", lift);

            // 5. Draw Shared Base marker
            if (snap.HasSharedBase)
            {
                Vector3 basePos = snap.SharedBasePosition + lift;
                Gizmos.color = baseGizmoColor;
                Gizmos.DrawSphere(basePos, 0.38f);
                Gizmos.DrawWireCube(basePos, new Vector3(0.85f, 0.45f, 0.85f));
#if UNITY_EDITOR
                if (showSceneLabels)
                {
                    Handles.Label(basePos + Vector3.up * 0.45f, "Shared Base");
                }
#endif
            }
        }

        private void DrawRoutePolylineGizmos(ArenaPath route, Color validColor, bool topologyValid, Vector3 lift)
        {
            if (route == null) return;
            IReadOnlyList<Vector3> pts = route.GetWaypointPositions();
            if (pts == null || pts.Count < 2) return;

            Gizmos.color = (topologyValid && route.IsValidRoute(endpointMatchTolerance)) ? validColor : invalidGizmoColor;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 a = pts[i] + lift;
                Vector3 b = pts[i + 1] + lift;
                Gizmos.DrawLine(a, b);
            }
        }

        private void DrawSpawnGizmo(ArenaPath route, string label, Vector3 lift)
        {
            if (route == null || route.SpawnWaypointTransform == null) return;
            Vector3 pos = route.SpawnWaypointTransform.position + lift;
            Gizmos.color = spawnGizmoColor;
            Gizmos.DrawSphere(pos, 0.34f);
#if UNITY_EDITOR
            if (showSceneLabels)
            {
                Handles.Label(pos + Vector3.up * 0.42f, label);
            }
#endif
        }

        private void ValidatePath1MergeComposition(List<string> errors)
        {
            if (!spawnARoute.UsesSegmentComposition || spawnARoute.PathSegments.Count < 2)
            {
                errors.Add($"SpawnA route '{spawnARoute.name}' must compose at least 2 ArenaPathSegments ([PrefixA, SharedPath1]).");
                return;
            }

            if (!spawnBRoute.UsesSegmentComposition || spawnBRoute.PathSegments.Count < 2)
            {
                errors.Add($"SpawnB route '{spawnBRoute.name}' must compose at least 2 ArenaPathSegments ([PrefixB, SharedPath1]).");
                return;
            }

            IReadOnlyList<ArenaPathSegment> segsA = spawnARoute.PathSegments;
            IReadOnlyList<ArenaPathSegment> segsB = spawnBRoute.PathSegments;

            if (ReferenceEquals(segsA[0], segsB[0]))
            {
                errors.Add("SpawnA and SpawnB must begin with separate prefix ArenaPathSegments before merging into Shared Path 1.");
            }

            int sharedTrailingCount = 0;
            int ia = segsA.Count - 1;
            int ib = segsB.Count - 1;
            while (ia >= 0 && ib >= 0 && ReferenceEquals(segsA[ia], segsB[ib]))
            {
                sharedTrailingCount++;
                ia--;
                ib--;
            }

            if (sharedTrailingCount == 0)
            {
                errors.Add("SpawnA and SpawnB do not share a common trailing Shared Path 1 ArenaPathSegment.");
                return;
            }

            HashSet<ArenaPathSegment> prefixSegmentsA = new HashSet<ArenaPathSegment>();
            for (int i = 0; i <= ia; i++)
            {
                prefixSegmentsA.Add(segsA[i]);
            }
            for (int j = 0; j <= ib; j++)
            {
                if (prefixSegmentsA.Contains(segsB[j]))
                {
                    errors.Add($"SpawnA and SpawnB share segment '{segsB[j].SegmentLabel}' before diverging again; prefixes must merge cleanly into Shared Path 1.");
                }
            }

            Transform mergeTransform = segsA[ia + 1].StartWaypoint;
            HashSet<Transform> prefixWaypointsA = new HashSet<Transform>();
            for (int i = 0; i <= ia; i++)
            {
                IReadOnlyList<Transform> wps = segsA[i].Waypoints;
                for (int w = 0; w < wps.Count; w++)
                {
                    if (wps[w] != null && !ReferenceEquals(wps[w], mergeTransform))
                    {
                        prefixWaypointsA.Add(wps[w]);
                    }
                }
            }
            for (int j = 0; j <= ib; j++)
            {
                IReadOnlyList<Transform> wps = segsB[j].Waypoints;
                for (int w = 0; w < wps.Count; w++)
                {
                    if (wps[w] != null && !ReferenceEquals(wps[w], mergeTransform) && prefixWaypointsA.Contains(wps[w]))
                    {
                        errors.Add($"SpawnA and SpawnB share pre-merge waypoint '{wps[w].name}' before Shared Path 1.");
                    }
                }
            }

            if (spawnCRoute.UsesSegmentComposition)
            {
                IReadOnlyList<ArenaPathSegment> segsC = spawnCRoute.PathSegments;
                for (int c = 0; c < segsC.Count; c++)
                {
                    ArenaPathSegment segC = segsC[c];
                    if (spawnARoute.ContainsSegment(segC) || spawnBRoute.ContainsSegment(segC))
                    {
                        errors.Add($"SpawnC (Path 2) cannot share ArenaPathSegment '{segC.SegmentLabel}' with Path 1.");
                    }
                }
            }
        }

        private void ValidatePath1AndPath2Separation(float clearanceTol, ArenaGrid grid, List<string> errors)
        {
            IReadOnlyList<Transform> wpsA = spawnARoute.Waypoints;
            IReadOnlyList<Transform> wpsB = spawnBRoute.Waypoints;
            IReadOnlyList<Transform> wpsC = spawnCRoute.Waypoints;

            CheckNoSharedNonBaseWaypoints(wpsA, "SpawnA (Path 1)", wpsC, clearanceTol, errors);
            CheckNoSharedNonBaseWaypoints(wpsB, "SpawnB (Path 1)", wpsC, clearanceTol, errors);

            CheckNoPolylineCrossingOrPreBaseMerge(wpsA, "SpawnA (Path 1)", wpsC, clearanceTol, errors);
            CheckNoPolylineCrossingOrPreBaseMerge(wpsB, "SpawnB (Path 1)", wpsC, clearanceTol, errors);

            if (grid != null)
            {
                grid.EnsureInitialized();

                if (grid.TryWorldToGrid(spawnARoute.SpawnPosition, out Vector2Int cellSpawnA)
                    && grid.TryWorldToGrid(spawnBRoute.SpawnPosition, out Vector2Int cellSpawnB)
                    && cellSpawnA == cellSpawnB)
                {
                    errors.Add($"SpawnA and SpawnB occupy the same grid cell {cellSpawnA}.");
                }

                if (grid.TryWorldToGrid(spawnARoute.SpawnPosition, out Vector2Int cellSpawnA2)
                    && grid.TryWorldToGrid(spawnCRoute.SpawnPosition, out Vector2Int cellSpawnC1)
                    && cellSpawnA2 == cellSpawnC1)
                {
                    errors.Add($"SpawnA and SpawnC occupy the same grid cell {cellSpawnA2}.");
                }

                if (grid.TryWorldToGrid(spawnBRoute.SpawnPosition, out Vector2Int cellSpawnB2)
                    && grid.TryWorldToGrid(spawnCRoute.SpawnPosition, out Vector2Int cellSpawnC2)
                    && cellSpawnB2 == cellSpawnC2)
                {
                    errors.Add($"SpawnB and SpawnC occupy the same grid cell {cellSpawnB2}.");
                }

                bool hasBaseCell = grid.TryWorldToGrid(spawnARoute.BasePosition, out Vector2Int baseCell);
                HashSet<Vector2Int> path1Cells = new HashSet<Vector2Int>();
                CollectRasterizedRouteCells(grid, wpsA, "SpawnA", hasBaseCell, baseCell, path1Cells, errors);
                CollectRasterizedRouteCells(grid, wpsB, "SpawnB", hasBaseCell, baseCell, path1Cells, errors);

                HashSet<Vector2Int> path2Cells = new HashSet<Vector2Int>();
                CollectRasterizedRouteCells(grid, wpsC, "SpawnC", hasBaseCell, baseCell, path2Cells, errors);

                foreach (Vector2Int cell in path2Cells)
                {
                    if (path1Cells.Contains(cell))
                    {
                        errors.Add($"Path 1 and Path 2 share physical intermediate grid cell {cell} before the Base cell.");
                        break;
                    }
                }

                // Also detect routes traversing explicitly Blocked cells
                foreach (Vector2Int cell in path1Cells)
                {
                    GridCell gc = grid.GetCell(cell);
                    if (gc != null && gc.CellType == GridCellType.Blocked)
                    {
                        errors.Add($"Path 1 traverses a Blocked grid cell at {cell}.");
                        break;
                    }
                }
                foreach (Vector2Int cell in path2Cells)
                {
                    GridCell gc = grid.GetCell(cell);
                    if (gc != null && gc.CellType == GridCellType.Blocked)
                    {
                        errors.Add($"Path 2 traverses a Blocked grid cell at {cell}.");
                        break;
                    }
                }
            }
        }

        private static void AddRouteEndpointsIfPresent(ArenaPath route, List<Vector3> results)
        {
            if (route == null || route.WaypointCount < 2) return;
            AddUniquePosition(results, route.SpawnPosition, 0.05f);
            AddUniquePosition(results, route.BasePosition, 0.05f);
        }

        private static void AddUniquePosition(List<Vector3> list, Vector3 candidate, float tol)
        {
            float tolSqr = tol * tol;
            for (int i = 0; i < list.Count; i++)
            {
                if ((list[i] - candidate).sqrMagnitude <= tolSqr) return;
            }
            list.Add(candidate);
        }

        private static void CheckNoSharedNonBaseWaypoints(
            IReadOnlyList<Transform> path1Wps,
            string path1Label,
            IReadOnlyList<Transform> path2Wps,
            float clearanceTol,
            List<string> errors)
        {
            if (path1Wps == null || path2Wps == null) return;

            for (int i = 0; i < path1Wps.Count - 1; i++)
            {
                Transform wp1 = path1Wps[i];
                if (wp1 == null) continue;

                for (int j = 0; j < path2Wps.Count - 1; j++)
                {
                    Transform wp2 = path2Wps[j];
                    if (wp2 == null) continue;

                    if (ReferenceEquals(wp1, wp2))
                    {
                        errors.Add($"{path1Label} and SpawnC (Path 2) share intermediate waypoint Transform '{wp1.name}' before the Base.");
                        return;
                    }

                    Vector2 p1 = new Vector2(wp1.position.x, wp1.position.z);
                    Vector2 p2 = new Vector2(wp2.position.x, wp2.position.z);
                    if (Vector2.Distance(p1, p2) <= clearanceTol)
                    {
                        errors.Add($"{path1Label} waypoint '{wp1.name}' and SpawnC (Path 2) waypoint '{wp2.name}' occupy the same intermediate position before the Base.");
                        return;
                    }
                }
            }
        }

        private static void CheckNoPolylineCrossingOrPreBaseMerge(
            IReadOnlyList<Transform> path1Wps,
            string path1Label,
            IReadOnlyList<Transform> path2Wps,
            float clearanceTol,
            List<string> errors)
        {
            if (path1Wps == null || path2Wps == null || path1Wps.Count < 2 || path2Wps.Count < 2) return;

            int lastSeg1 = path1Wps.Count - 2;
            int lastSeg2 = path2Wps.Count - 2;

            for (int i = 0; i <= lastSeg1; i++)
            {
                Vector2 a0 = ToXZ(path1Wps[i].position);
                Vector2 a1 = ToXZ(path1Wps[i + 1].position);

                for (int j = 0; j <= lastSeg2; j++)
                {
                    Vector2 b0 = ToXZ(path2Wps[j].position);
                    Vector2 b1 = ToXZ(path2Wps[j + 1].position);

                    bool bothTerminalAtBase = (i == lastSeg1 && j == lastSeg2);
                    if (bothTerminalAtBase)
                    {
                        Vector2 fromBase1 = a0 - a1;
                        Vector2 fromBase2 = b0 - b1;
                        if (fromBase1.sqrMagnitude > 0.0001f && fromBase2.sqrMagnitude > 0.0001f)
                        {
                            float cosAngle = Vector2.Dot(fromBase1.normalized, fromBase2.normalized);
                            if (cosAngle > 0.999f)
                            {
                                errors.Add($"{path1Label} and SpawnC (Path 2) merge onto the same collinear final segment before reaching the Base.");
                                return;
                            }
                        }
                        continue;
                    }

                    float dist = SegmentToSegmentDistanceXZ(a0, a1, b0, b1);
                    if (dist <= clearanceTol)
                    {
                        errors.Add($"{path1Label} (segment {i}) and SpawnC / Path 2 (segment {j}) cross or overlap before reaching the Base.");
                        return;
                    }
                }
            }
        }

        private static void CollectRasterizedRouteCells(
            ArenaGrid grid,
            IReadOnlyList<Transform> waypoints,
            string routeLabel,
            bool excludeBaseCell,
            Vector2Int baseCell,
            HashSet<Vector2Int> targetSet,
            List<string> errors)
        {
            if (grid == null || waypoints == null || waypoints.Count < 2) return;

            float step = Mathf.Max(0.1f, grid.CellSize * 0.25f);
            for (int i = 0; i < waypoints.Count - 1; i++)
            {
                Vector3 start = waypoints[i].position;
                Vector3 end = waypoints[i + 1].position;
                float segLen = Vector3.Distance(start, end);
                int samples = Mathf.Max(1, Mathf.CeilToInt(segLen / step));

                for (int s = 0; s <= samples; s++)
                {
                    Vector3 pos = Vector3.Lerp(start, end, (float)s / samples);
                    if (!grid.TryWorldToGrid(pos, out Vector2Int coord))
                    {
                        errors?.Add($"{routeLabel} leaves ArenaGrid bounds at world position {pos}.");
                        return;
                    }

                    if (excludeBaseCell && coord == baseCell)
                    {
                        continue;
                    }

                    targetSet.Add(coord);
                }
            }
        }

        private static float MinDistancePointToPolylineXZ(Vector3 point, IReadOnlyList<Vector3> polyline)
        {
            if (polyline == null || polyline.Count < 2) return float.MaxValue;
            Vector2 p = ToXZ(point);
            float best = float.MaxValue;
            for (int i = 0; i < polyline.Count - 1; i++)
            {
                float d = PointToSegmentDistanceXZ(p, ToXZ(polyline[i]), ToXZ(polyline[i + 1]));
                if (d < best) best = d;
            }
            return best;
        }

        private bool ValidateFlexibleTopology(float endpointTol, List<string> errors)
        {
            var active = new List<(string label, ArenaPath route)>(4);
            if (spawnARoute != null) active.Add(("SpawnA", spawnARoute));
            if (spawnBRoute != null) active.Add(("SpawnB", spawnBRoute));
            if (spawnCRoute != null) active.Add(("SpawnC", spawnCRoute));
            if (spawnDRoute != null) active.Add(("SpawnD", spawnDRoute));

            if (active.Count == 0)
            {
                errors.Add("Flexible topology requires at least one assigned route (SpawnA).");
                return false;
            }

            Vector3 targetBase = sharedBaseTransform != null
                ? sharedBaseTransform.position
                : active[0].route.BasePosition;

            for (int i = 0; i < active.Count; i++)
            {
                var (label, route) = active[i];
                if (!route.ValidateRoute(out string routeErr, endpointTol))
                {
                    errors.Add($"{label} route invalid: {routeErr}");
                    continue;
                }

                float baseDist = Vector2.Distance(ToXZ(route.BasePosition), ToXZ(targetBase));
                if (baseDist > endpointTol)
                {
                    errors.Add($"{label} route does not terminate at shared Base (distance={baseDist:F3}).");
                }
            }

            return errors.Count == 0;
        }

        private ArenaPath GetRawRouteReference(SpawnId spawnId)
        {
            switch (spawnId)
            {
                case SpawnId.SpawnA: return spawnARoute;
                case SpawnId.SpawnB: return spawnBRoute;
                case SpawnId.SpawnC: return spawnCRoute;
                default: return null;
            }
        }

        private static Vector2 ToXZ(Vector3 v) => new Vector2(v.x, v.z);

        private static float SegmentToSegmentDistanceXZ(Vector2 p1, Vector2 q1, Vector2 p2, Vector2 q2)
        {
            if (SegmentsIntersectXZ(p1, q1, p2, q2))
            {
                return 0f;
            }

            float d1 = PointToSegmentDistanceXZ(p1, p2, q2);
            float d2 = PointToSegmentDistanceXZ(q1, p2, q2);
            float d3 = PointToSegmentDistanceXZ(p2, p1, q1);
            float d4 = PointToSegmentDistanceXZ(q2, p1, q1);
            return Mathf.Min(Mathf.Min(d1, d2), Mathf.Min(d3, d4));
        }

        private static float PointToSegmentDistanceXZ(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSqr = ab.sqrMagnitude;
            if (lenSqr <= 0.000001f)
            {
                return Vector2.Distance(p, a);
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSqr);
            Vector2 proj = a + ab * t;
            return Vector2.Distance(p, proj);
        }

        private static bool SegmentsIntersectXZ(Vector2 p1, Vector2 q1, Vector2 p2, Vector2 q2)
        {
            float o1 = Cross2D(q1 - p1, p2 - p1);
            float o2 = Cross2D(q1 - p1, q2 - p1);
            float o3 = Cross2D(q2 - p2, p1 - p2);
            float o4 = Cross2D(q2 - p2, q1 - p2);

            if (((o1 > 0f && o2 < 0f) || (o1 < 0f && o2 > 0f))
                && ((o3 > 0f && o4 < 0f) || (o3 < 0f && o4 > 0f)))
            {
                return true;
            }

            const float eps = 0.0001f;
            if (Mathf.Abs(o1) <= eps && OnSegmentXZ(p1, p2, q1)) return true;
            if (Mathf.Abs(o2) <= eps && OnSegmentXZ(p1, q2, q1)) return true;
            if (Mathf.Abs(o3) <= eps && OnSegmentXZ(p2, p1, q2)) return true;
            if (Mathf.Abs(o4) <= eps && OnSegmentXZ(p2, q1, q2)) return true;
            return false;
        }

        private static float Cross2D(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static bool OnSegmentXZ(Vector2 p, Vector2 r, Vector2 q)
        {
            return r.x <= Mathf.Max(p.x, q.x) + 0.0001f && r.x >= Mathf.Min(p.x, q.x) - 0.0001f
                && r.y <= Mathf.Max(p.y, q.y) + 0.0001f && r.y >= Mathf.Min(p.y, q.y) - 0.0001f;
        }
    }
}
