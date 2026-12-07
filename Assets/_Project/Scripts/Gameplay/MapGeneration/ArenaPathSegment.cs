using System;
using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Represents one physical, reusable, non-branching path segment stored as an ordered
    /// sequence of waypoint Transforms. Multiple ArenaPath instances can reference the same
    /// ArenaPathSegment (such as Shared Path 1) without duplicating physical path geometry.
    /// </summary>
    public class ArenaPathSegment : MonoBehaviour
    {
        private const float MinStepDistanceSqr = 0.0001f;

        [Header("Segment Identity")]
        [Tooltip("Optional human-readable label for diagnostics and Inspector clarity. Defaults to GameObject name when empty.")]
        [SerializeField] private string segmentLabel;

        [Header("Ordered Segment Waypoints")]
        [Tooltip("Ordered waypoint Transforms along this physical segment centerline. If left empty, child Transforms are collected automatically in sibling order.")]
        [SerializeField] private Transform[] waypoints;

        [Header("Scene View Gizmos")]
        [Tooltip("Draw ordered segment centerline, waypoints, and endpoint joints in the Scene View for visual editing.")]
        [SerializeField] private bool showSegmentGizmos = true;
        [SerializeField] private bool showSegmentLabel = false;
        [SerializeField] private float gizmoLiftY = 0.22f;
        [SerializeField] private Color segmentGizmoColor = new Color(0.25f, 0.90f, 0.95f, 0.95f);
        [SerializeField] private Color invalidGizmoColor = new Color(1.0f, 0.20f, 0.20f, 1.0f);

        public bool ShowSegmentGizmos
        {
            get => showSegmentGizmos;
            set => showSegmentGizmos = value;
        }

        public Color SegmentGizmoColor
        {
            get => segmentGizmoColor;
            set => segmentGizmoColor = value;
        }

        private readonly List<Vector3> cachedPositions = new List<Vector3>();
        private bool hasExplicitWaypointsOverride;

        public string SegmentLabel => string.IsNullOrWhiteSpace(segmentLabel) ? name : segmentLabel;

        public int WaypointCount
        {
            get
            {
                EnsureWaypointsPopulated();
                return waypoints != null ? waypoints.Length : 0;
            }
        }

        public IReadOnlyList<Transform> Waypoints
        {
            get
            {
                EnsureWaypointsPopulated();
                return waypoints ?? Array.Empty<Transform>();
            }
        }

        public Transform StartWaypoint
        {
            get
            {
                EnsureWaypointsPopulated();
                return (waypoints != null && waypoints.Length > 0) ? waypoints[0] : null;
            }
        }

        public Transform EndWaypoint
        {
            get
            {
                EnsureWaypointsPopulated();
                return (waypoints != null && waypoints.Length > 0) ? waypoints[waypoints.Length - 1] : null;
            }
        }

        public Vector3 StartPosition => StartWaypoint != null ? StartWaypoint.position : Vector3.zero;
        public Vector3 EndPosition => EndWaypoint != null ? EndWaypoint.position : Vector3.zero;

        public float TotalLength
        {
            get
            {
                if (!ValidateSegment(out _)) return 0f;

                float length = 0f;
                for (int i = 0; i < waypoints.Length - 1; i++)
                {
                    length += Vector3.Distance(waypoints[i].position, waypoints[i + 1].position);
                }
                return length;
            }
        }

        private void Awake()
        {
            EnsureWaypointsPopulated();
            RefreshPositionCache();
        }

        /// <summary>
        /// Assigns the ordered waypoint Transforms for this segment programmatically.
        /// </summary>
        public void SetWaypoints(Transform[] orderedWaypoints, string optionalLabel = null)
        {
            waypoints = orderedWaypoints;
            hasExplicitWaypointsOverride = true;
            if (optionalLabel != null)
            {
                segmentLabel = optionalLabel;
            }
            RefreshPositionCache();
        }

        /// <summary>
        /// Returns validated world-space waypoint positions along this segment, or an empty list if invalid.
        /// </summary>
        public IReadOnlyList<Vector3> GetWaypointPositions()
        {
            if (!ValidateSegment(out _))
            {
                cachedPositions.Clear();
                return cachedPositions;
            }

            RefreshPositionCache();
            return cachedPositions;
        }

        public Transform GetWaypointTransform(int index)
        {
            EnsureWaypointsPopulated();
            if (waypoints == null || index < 0 || index >= waypoints.Length)
            {
                return null;
            }
            return waypoints[index];
        }

        public Vector3 GetWaypointPosition(int index)
        {
            Transform wp = GetWaypointTransform(index);
            return wp != null ? wp.position : Vector3.zero;
        }

        public bool IsValidSegment()
        {
            return ValidateSegment(out _);
        }

        /// <summary>
        /// Validates that this segment contains at least two non-null, distinct, non-overlapping waypoints
        /// with no zero-length transitions or self-loops.
        /// </summary>
        public bool ValidateSegment(out string errorMessage)
        {
            EnsureWaypointsPopulated();

            if (waypoints == null || waypoints.Length < 2)
            {
                errorMessage = $"Segment '{SegmentLabel}' requires at least 2 waypoints (found {(waypoints != null ? waypoints.Length : 0)}).";
                return false;
            }

            HashSet<Transform> seenTransforms = new HashSet<Transform>();
            for (int i = 0; i < waypoints.Length; i++)
            {
                Transform current = waypoints[i];
                if (current == null)
                {
                    errorMessage = $"Segment '{SegmentLabel}' has a missing (null) waypoint Transform at index {i}.";
                    return false;
                }

                if (!seenTransforms.Add(current))
                {
                    errorMessage = $"Segment '{SegmentLabel}' repeats waypoint Transform '{current.name}' at index {i}.";
                    return false;
                }

                if (i > 0)
                {
                    Vector3 prevPos = waypoints[i - 1].position;
                    Vector3 stepVec = current.position - prevPos;
                    if (stepVec.sqrMagnitude < MinStepDistanceSqr)
                    {
                        errorMessage = $"Segment '{SegmentLabel}' has a zero-length transition between indices {i - 1} ('{waypoints[i - 1].name}') and {i} ('{current.name}').";
                        return false;
                    }

                    if (i > 1)
                    {
                        Vector3 prevStep = prevPos - waypoints[i - 2].position;
                        if (prevStep.sqrMagnitude >= MinStepDistanceSqr
                            && Vector3.Dot(prevStep.normalized, stepVec.normalized) < -0.999f)
                        {
                            errorMessage = $"Segment '{SegmentLabel}' reverses 180 degrees back over itself at index {i - 1} ('{waypoints[i - 1].name}').";
                            return false;
                        }
                    }
                }

                for (int j = 0; j < i - 1; j++)
                {
                    if (Vector3.SqrMagnitude(current.position - waypoints[j].position) < MinStepDistanceSqr)
                    {
                        errorMessage = $"Segment '{SegmentLabel}' self-intersects/repeats world position at indices {j} and {i}.";
                        return false;
                    }
                }
            }

            errorMessage = string.Empty;
            return true;
        }

        [ContextMenu("Validate Segment")]
        public void ContextValidateSegment()
        {
            if (ValidateSegment(out string err))
            {
                Debug.Log($"[ArenaPathSegment] '{SegmentLabel}' is valid ({WaypointCount} waypoints, length={TotalLength:F2}).");
            }
            else
            {
                Debug.LogError($"[ArenaPathSegment] '{SegmentLabel}' invalid: {err}");
            }
        }

        /// <summary>
        /// Opt-in Inspector helper: aligns every waypoint Transform in this segment to the specified ground Y height.
        /// Never runs automatically per frame so manual vertical offsets remain respected unless explicitly requested.
        /// </summary>
        [ContextMenu("Align Waypoints Y To Ground (0)")]
        public void AlignWaypointsYToGround()
        {
            AlignWaypointsY(0f);
        }

        public int AlignWaypointsY(float groundY)
        {
            EnsureWaypointsPopulated();
            if (waypoints == null || waypoints.Length == 0) return 0;

            int alignedCount = 0;
            for (int i = 0; i < waypoints.Length; i++)
            {
                Transform wp = waypoints[i];
                if (wp == null) continue;
                if (Mathf.Approximately(wp.position.y, groundY)) continue;

#if UNITY_EDITOR
                Undo.RecordObject(wp, "Align Waypoint Y To Ground");
#endif
                Vector3 pos = wp.position;
                pos.y = groundY;
                wp.position = pos;
                alignedCount++;
            }

            RefreshPositionCache();
            return alignedCount;
        }

        /// <summary>
        /// Opt-in Inspector helper: snaps every waypoint Transform in this segment to the nearest valid ArenaGrid cell center.
        /// </summary>
        [ContextMenu("Snap Waypoints To Nearest ArenaGrid Cell Centers")]
        public void ContextSnapWaypointsToGridCenters()
        {
            ArenaGrid grid = FindAnyObjectByType<ArenaGrid>();
            if (grid == null)
            {
                Debug.LogWarning($"[ArenaPathSegment] Cannot snap '{SegmentLabel}': no ArenaGrid found in scene.");
                return;
            }

            int snapped = SnapWaypointsToGridCenters(grid);
            Debug.Log($"[ArenaPathSegment] Snapped {snapped} waypoint(s) on '{SegmentLabel}' to ArenaGrid cell centers.");
        }

        public int SnapWaypointsToGridCenters(ArenaGrid grid, HashSet<Transform> alreadyProcessed = null)
        {
            if (grid == null) return 0;
            EnsureWaypointsPopulated();
            if (waypoints == null || waypoints.Length == 0) return 0;

            int snappedCount = 0;
            for (int i = 0; i < waypoints.Length; i++)
            {
                Transform wp = waypoints[i];
                if (wp == null) continue;
                if (alreadyProcessed != null && !alreadyProcessed.Add(wp)) continue;

                int x = Mathf.Clamp(Mathf.FloorToInt((wp.position.x - grid.GridOrigin.x) / grid.CellSize), 0, grid.Width - 1);
                int y = Mathf.Clamp(Mathf.FloorToInt((wp.position.z - grid.GridOrigin.z) / grid.CellSize), 0, grid.Height - 1);
                Vector3 snappedPos = grid.GridToWorldCenter(x, y);

                if (Vector3.SqrMagnitude(wp.position - snappedPos) > 0.000001f)
                {
#if UNITY_EDITOR
                    Undo.RecordObject(wp, "Snap Waypoint To Grid Center");
#endif
                    wp.position = snappedPos;
                    snappedCount++;
                }
            }

            RefreshPositionCache();
            return snappedCount;
        }

        /// <summary>
        /// Opt-in Inspector helper: refreshes the serialized waypoints array from this segment's direct child Transforms in sibling order.
        /// </summary>
        [ContextMenu("Refresh Waypoints From Children")]
        public void RefreshWaypointsFromChildren()
        {
#if UNITY_EDITOR
            Undo.RecordObject(this, "Refresh Segment Waypoints From Children");
#endif
            Transform[] childWaypoints = new Transform[transform.childCount];
            for (int i = 0; i < transform.childCount; i++)
            {
                childWaypoints[i] = transform.GetChild(i);
            }

            waypoints = childWaypoints;
            hasExplicitWaypointsOverride = false;
            RefreshPositionCache();
            Debug.Log($"[ArenaPathSegment] Refreshed '{SegmentLabel}' with {waypoints.Length} child waypoint(s).");
        }

        private void OnDrawGizmos()
        {
            if (!showSegmentGizmos) return;
            DrawSegmentGizmosInternal();
        }

        private void DrawSegmentGizmosInternal()
        {
            EnsureWaypointsPopulated();
            if (waypoints == null || waypoints.Length == 0) return;

            bool isValid = ValidateSegment(out _);
            Color lineCol = isValid ? segmentGizmoColor : invalidGizmoColor;
            Vector3 lift = Vector3.up * gizmoLiftY;

            for (int i = 0; i < waypoints.Length; i++)
            {
                if (waypoints[i] == null) continue;
                Vector3 current = waypoints[i].position + lift;

                Gizmos.color = lineCol;
                float radius = (i == 0 || i == waypoints.Length - 1) ? 0.24f : 0.17f;
                Gizmos.DrawSphere(current, radius);

                if (i < waypoints.Length - 1 && waypoints[i + 1] != null)
                {
                    Vector3 next = waypoints[i + 1].position + lift;
                    Gizmos.DrawLine(current, next);

                    Vector3 delta = next - current;
                    if (delta.sqrMagnitude > 0.01f)
                    {
                        Vector3 dir = delta.normalized;
                        Vector3 mid = (current + next) * 0.5f;
                        Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
                        Gizmos.DrawLine(mid + dir * 0.30f, mid - dir * 0.20f + right * 0.20f);
                        Gizmos.DrawLine(mid + dir * 0.30f, mid - dir * 0.20f - right * 0.20f);
                    }
                }
            }

#if UNITY_EDITOR
            if (showSegmentLabel && waypoints[0] != null)
            {
                Handles.Label(waypoints[0].position + lift + Vector3.up * 0.35f, SegmentLabel);
            }
#endif
        }

        private void EnsureWaypointsPopulated()
        {
            if (hasExplicitWaypointsOverride) return;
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
            if (waypoints == null) return;

            for (int i = 0; i < waypoints.Length; i++)
            {
                if (waypoints[i] != null)
                {
                    cachedPositions.Add(waypoints[i].position);
                }
            }
        }
    }
}
