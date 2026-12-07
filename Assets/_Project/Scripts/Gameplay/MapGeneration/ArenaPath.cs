using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Reusable functional path system storing an ordered sequence of world-space waypoints
    /// following the arena path centerline from Spawn (index 0) to Base (final index).
    /// Supports both direct single-path waypoint arrays and multi-segment ArenaPathSegment composition.
    /// Independent of ArenaGrid.
    /// </summary>
    public class ArenaPath : MonoBehaviour
    {
        private const float MinStepDistanceSqr = 0.0001f;

        [Header("Ordered Waypoints (Spawn -> Base)")]
        [Tooltip("Ordered waypoint transforms along the path centerline. If left empty, child Transforms are collected automatically in sibling order.")]
        [SerializeField] private Transform[] waypoints;

        [Header("Optional Endpoint References (Validation Only)")]
        [SerializeField] private Transform spawnMarker;
        [SerializeField] private Transform baseMarker;

        [Header("Optional Segment Composition (Multi-Route Topology)")]
        [Tooltip("Optional ordered physical ArenaPathSegments composed from Spawn to Base (e.g., [PrefixA, SharedPath1]). Leave empty to use the direct 'waypoints' array above.")]
        [SerializeField] private ArenaPathSegment[] pathSegments;

        [Tooltip("Logical path identity for multi-path topologies (Path1 for Shared Path 1 routes; Path2 for independent Path 2).")]
        [SerializeField] private LogicalPathId logicalPathId = LogicalPathId.Path1;

        private readonly List<Transform> resolvedWaypoints = new List<Transform>();
        private readonly List<Vector3> cachedPositions = new List<Vector3>();
        private bool forceSegmentCompositionMode;
        private bool hasExplicitDirectWaypointsOverride;

        public bool UsesSegmentComposition =>
            forceSegmentCompositionMode || (pathSegments != null && pathSegments.Length > 0);

        public LogicalPathId LogicalPathId
        {
            get => logicalPathId;
            set => logicalPathId = value;
        }

        public IReadOnlyList<ArenaPathSegment> PathSegments =>
            pathSegments ?? Array.Empty<ArenaPathSegment>();

        public int WaypointCount
        {
            get
            {
                if (UsesSegmentComposition)
                {
                    return TryBuildComposedWaypoints(out _) ? resolvedWaypoints.Count : 0;
                }

                EnsureWaypointsPopulated();
                return waypoints != null ? waypoints.Length : 0;
            }
        }

        public IReadOnlyList<Transform> Waypoints
        {
            get
            {
                if (UsesSegmentComposition)
                {
                    if (!TryBuildComposedWaypoints(out _))
                    {
                        return Array.Empty<Transform>();
                    }
                    return resolvedWaypoints;
                }

                EnsureWaypointsPopulated();
                return waypoints ?? Array.Empty<Transform>();
            }
        }

        public Transform SpawnWaypointTransform
        {
            get
            {
                IReadOnlyList<Transform> list = Waypoints;
                return list != null && list.Count > 0 ? list[0] : null;
            }
        }

        public Transform BaseWaypointTransform
        {
            get
            {
                IReadOnlyList<Transform> list = Waypoints;
                return list != null && list.Count > 0 ? list[list.Count - 1] : null;
            }
        }

        public Vector3 SpawnPosition => GetWaypointPosition(0);
        public Vector3 BasePosition => GetWaypointPosition(WaypointCount - 1);

        public float TotalLength
        {
            get
            {
                IReadOnlyList<Transform> list = GetActiveWaypointTransforms(out bool validStructure);
                if (!validStructure || list == null || list.Count < 2) return 0f;

                float length = 0f;
                for (int i = 0; i < list.Count - 1; i++)
                {
                    if (list[i] == null || list[i + 1] == null) continue;
                    length += Vector3.Distance(list[i].position, list[i + 1].position);
                }
                return length;
            }
        }

        private void Awake()
        {
            if (!UsesSegmentComposition)
            {
                EnsureWaypointsPopulated();
            }
            RefreshPositionCache();
        }

        /// <summary>
        /// Configures this ArenaPath in direct single-path waypoint mode programmatically.
        /// </summary>
        public void SetDirectWaypoints(
            Transform[] orderedWaypoints,
            Transform optionalSpawnMarker = null,
            Transform optionalBaseMarker = null)
        {
            forceSegmentCompositionMode = false;
            pathSegments = null;
            waypoints = orderedWaypoints;
            hasExplicitDirectWaypointsOverride = true;
            spawnMarker = optionalSpawnMarker;
            baseMarker = optionalBaseMarker;
            RefreshPositionCache();
        }

        /// <summary>
        /// Configures this ArenaPath to compose one or more ordered ArenaPathSegments from Spawn to Base,
        /// deduplicating shared joint Transforms between consecutive segments.
        /// </summary>
        public void ConfigureFromSegments(
            ArenaPathSegment[] orderedSegments,
            LogicalPathId assignedLogicalPathId = LogicalPathId.Path1,
            Transform optionalSpawnMarker = null,
            Transform optionalBaseMarker = null)
        {
            forceSegmentCompositionMode = true;
            pathSegments = orderedSegments;
            logicalPathId = assignedLogicalPathId;
            spawnMarker = optionalSpawnMarker;
            baseMarker = optionalBaseMarker;
            RefreshPositionCache();
        }

        /// <summary>
        /// Returns true if this ArenaPath uses segment composition and references the specified segment.
        /// </summary>
        public bool ContainsSegment(ArenaPathSegment segment)
        {
            if (segment == null || pathSegments == null) return false;
            for (int i = 0; i < pathSegments.Length; i++)
            {
                if (ReferenceEquals(pathSegments[i], segment))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Returns an ordered read-only list of world-space waypoint positions from Spawn to Base.
        /// </summary>
        public IReadOnlyList<Vector3> GetWaypointPositions()
        {
            RefreshPositionCache();
            return cachedPositions;
        }

        public Vector3 GetWaypointPosition(int index)
        {
            IReadOnlyList<Transform> list = GetActiveWaypointTransforms(out bool validStructure);
            if (!validStructure || list == null || index < 0 || index >= list.Count || list[index] == null)
            {
                return Vector3.zero;
            }

            return list[index].position;
        }

        /// <summary>
        /// Checks that the route has at least two valid waypoints with non-zero consecutive segments,
        /// valid segment composition (when enabled), and matching optional Spawn/Base markers.
        /// </summary>
        public bool IsValidRoute(float endpointTolerance = 0.05f)
        {
            return ValidateRoute(out _, endpointTolerance);
        }

        [ContextMenu("Validate Route")]
        public void ContextValidateRoute()
        {
            if (ValidateRoute(out string err))
            {
                Debug.Log($"[ArenaPath] '{name}' is valid (UsesSegments={UsesSegmentComposition}, LogicalPath={logicalPathId}, Waypoints={WaypointCount}, Length={TotalLength:F2}).");
            }
            else
            {
                Debug.LogError($"[ArenaPath] '{name}' validation failed: {err}");
            }
        }

        /// <summary>
        /// Validates the route and outputs a detailed diagnostic message when invalid.
        /// </summary>
        public bool ValidateRoute(out string errorMessage, float endpointTolerance = 0.05f)
        {
            IReadOnlyList<Transform> list;

            if (UsesSegmentComposition)
            {
                if (!TryBuildComposedWaypoints(out errorMessage))
                {
                    return false;
                }
                list = resolvedWaypoints;
            }
            else
            {
                EnsureWaypointsPopulated();
                if (waypoints == null || waypoints.Length < 2)
                {
                    errorMessage = $"ArenaPath '{name}' requires at least 2 waypoints.";
                    return false;
                }
                list = waypoints;
            }

            if (!ValidateWaypointSequence(list, out errorMessage))
            {
                return false;
            }

            if (spawnMarker != null && Vector3.Distance(list[0].position, spawnMarker.position) > endpointTolerance)
            {
                errorMessage = $"ArenaPath '{name}' start waypoint '{list[0].name}' does not match spawnMarker '{spawnMarker.name}'.";
                return false;
            }

            if (baseMarker != null && Vector3.Distance(list[list.Count - 1].position, baseMarker.position) > endpointTolerance)
            {
                errorMessage = $"ArenaPath '{name}' final waypoint '{list[list.Count - 1].name}' does not match baseMarker '{baseMarker.name}'.";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }

        /// <summary>
        /// Evaluates a clamped distance along the path centerline (from 0 at Spawn toward TotalLength at Base),
        /// returning the exact world-space position on the active path segment and the next waypoint index.
        /// Guarantees summoned enemies always spawn on valid path geometry.
        /// </summary>
        public bool TryEvaluateAtDistance(
            float distanceAlongPath,
            out Vector3 worldPosition,
            out int nextWaypointIndex,
            out float clampedDistance,
            float endSafetyMargin = 0.25f)
        {
            worldPosition = Vector3.zero;
            nextWaypointIndex = 1;
            clampedDistance = 0f;

            if (!ValidateRoute(out _)) return false;

            IReadOnlyList<Transform> list = UsesSegmentComposition ? (IReadOnlyList<Transform>)resolvedWaypoints : waypoints;
            float totalLen = TotalLength;
            float maxDist = Mathf.Max(0f, totalLen - Mathf.Max(0.05f, endSafetyMargin));
            clampedDistance = Mathf.Clamp(distanceAlongPath, 0f, maxDist);

            float remaining = clampedDistance;
            for (int i = 0; i < list.Count - 1; i++)
            {
                Vector3 a = list[i].position;
                Vector3 b = list[i + 1].position;
                float segLen = Vector3.Distance(a, b);
                if (segLen <= 0.0001f) continue;

                if (remaining <= segLen || i == list.Count - 2)
                {
                    float t = Mathf.Clamp01(remaining / segLen);
                    worldPosition = Vector3.Lerp(a, b, t);
                    nextWaypointIndex = i + 1;
                    return true;
                }

                remaining -= segLen;
            }

            worldPosition = list[0].position;
            nextWaypointIndex = 1;
            clampedDistance = 0f;
            return true;
        }

        private IReadOnlyList<Transform> GetActiveWaypointTransforms(out bool validStructure)
        {
            if (UsesSegmentComposition)
            {
                validStructure = TryBuildComposedWaypoints(out _);
                return validStructure ? resolvedWaypoints : Array.Empty<Transform>();
            }

            EnsureWaypointsPopulated();
            validStructure = waypoints != null && waypoints.Length > 0;
            return validStructure ? waypoints : Array.Empty<Transform>();
        }

        private bool TryBuildComposedWaypoints(out string errorMessage)
        {
            resolvedWaypoints.Clear();

            if (pathSegments == null || pathSegments.Length == 0)
            {
                errorMessage = $"ArenaPath '{name}' is configured for segment composition, but pathSegments is empty.";
                return false;
            }

            HashSet<ArenaPathSegment> seenSegments = new HashSet<ArenaPathSegment>();
            for (int s = 0; s < pathSegments.Length; s++)
            {
                ArenaPathSegment seg = pathSegments[s];
                if (seg == null)
                {
                    resolvedWaypoints.Clear();
                    errorMessage = $"ArenaPath '{name}' has a missing (null) ArenaPathSegment at index {s}.";
                    return false;
                }

                if (!seenSegments.Add(seg))
                {
                    resolvedWaypoints.Clear();
                    errorMessage = $"ArenaPath '{name}' references segment '{seg.SegmentLabel}' multiple times.";
                    return false;
                }

                if (!seg.ValidateSegment(out string segError))
                {
                    resolvedWaypoints.Clear();
                    errorMessage = $"ArenaPath '{name}' contains invalid segment at index {s}: {segError}";
                    return false;
                }

                IReadOnlyList<Transform> segWaypoints = seg.Waypoints;
                int startIndex = 0;

                if (s > 0)
                {
                    Transform previousEnd = resolvedWaypoints[resolvedWaypoints.Count - 1];
                    Transform nextStart = segWaypoints[0];

                    // Consecutive segments must share the exact boundary joint Transform in forward Spawn -> Base order,
                    // which is then deduplicated so zero-length transitions can never occur at segment boundaries.
                    if (!ReferenceEquals(previousEnd, nextStart))
                    {
                        resolvedWaypoints.Clear();
                        errorMessage =
                            $"ArenaPath '{name}' has invalid segment ordering/connection between '{pathSegments[s - 1].SegmentLabel}' " +
                            $"(ends at '{previousEnd.name}') and '{seg.SegmentLabel}' (starts at '{nextStart.name}'). " +
                            "Consecutive segments must share the exact boundary joint Transform.";
                        return false;
                    }

                    startIndex = 1;
                }

                for (int i = startIndex; i < segWaypoints.Count; i++)
                {
                    resolvedWaypoints.Add(segWaypoints[i]);
                }
            }

            errorMessage = string.Empty;
            return true;
        }

        private bool ValidateWaypointSequence(IReadOnlyList<Transform> list, out string errorMessage)
        {
            if (list == null || list.Count < 2)
            {
                errorMessage = $"ArenaPath '{name}' requires at least 2 resolved waypoints.";
                return false;
            }

            HashSet<Transform> seenTransforms = new HashSet<Transform>();
            for (int i = 0; i < list.Count; i++)
            {
                Transform current = list[i];
                if (current == null)
                {
                    errorMessage = $"ArenaPath '{name}' has a missing (null) waypoint Transform at index {i}.";
                    return false;
                }

                if (!seenTransforms.Add(current))
                {
                    errorMessage = $"ArenaPath '{name}' repeats waypoint Transform '{current.name}' at index {i}.";
                    return false;
                }

                if (i > 0)
                {
                    Vector3 stepVec = current.position - list[i - 1].position;
                    if (stepVec.sqrMagnitude < MinStepDistanceSqr)
                    {
                        errorMessage = $"ArenaPath '{name}' has a zero-length segment between waypoint indices {i - 1} and {i}.";
                        return false;
                    }

                    if (i > 1)
                    {
                        Vector3 prevStep = list[i - 1].position - list[i - 2].position;
                        if (prevStep.sqrMagnitude >= MinStepDistanceSqr
                            && Vector3.Dot(prevStep.normalized, stepVec.normalized) < -0.999f)
                        {
                            errorMessage = $"ArenaPath '{name}' reverses 180 degrees back onto the previous segment at waypoint index {i - 1} ('{list[i - 1].name}').";
                            return false;
                        }
                    }
                }

                for (int j = 0; j < i - 1; j++)
                {
                    if (Vector3.SqrMagnitude(current.position - list[j].position) < MinStepDistanceSqr)
                    {
                        errorMessage = $"ArenaPath '{name}' repeats/intersects waypoint world position at indices {j} and {i}.";
                        return false;
                    }
                }
            }

            errorMessage = string.Empty;
            return true;
        }

        private void EnsureWaypointsPopulated()
        {
            if (hasExplicitDirectWaypointsOverride) return;
            if (waypoints != null && waypoints.Length > 0) return;
            if (transform.childCount == 0) return;

            waypoints = new Transform[transform.childCount];
            for (int i = 0; i < transform.childCount; i++)
            {
                waypoints[i] = transform.GetChild(i);
            }
        }

        private void RefreshPositionCache()
        {
            cachedPositions.Clear();

            IReadOnlyList<Transform> list = GetActiveWaypointTransforms(out bool validStructure);
            if (!validStructure || list == null) return;

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null)
                {
                    cachedPositions.Add(list[i].position);
                }
            }
        }
    }
}
