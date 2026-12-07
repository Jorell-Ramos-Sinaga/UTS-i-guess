using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Optional, non-destructive debug visualizer for ArenaGrid and ArenaPath.
    /// Uses Gizmos (and optional Editor Handles labels) so existing arena materials
    /// are never modified and the scene looks completely unchanged when disabled.
    /// </summary>
    public class ArenaDebugVisualizer : MonoBehaviour
    {
        [Header("Master Toggle")]
        [Tooltip("Enable or disable all grid and path debug overlays without altering scene materials.")]
        [SerializeField] private bool showDebugVisualization = false;

        [Header("References")]
        [SerializeField] private ArenaGrid arenaGrid;
        [SerializeField] private ArenaPath arenaPath;
        [Tooltip("Optional multi-spawn MapPathTopology. When assigned, draws all resolved topology routes; leave unassigned for single-path scenes.")]
        [SerializeField] private MapPathTopology mapPathTopology;

        [Header("Grid Visualization")]
        [SerializeField] private bool showGridCells = true;
        [SerializeField] private bool showCellCoordinates = false;
        [SerializeField] private float cellOverlayY = 0.08f;
        [SerializeField] private float cellOverlayPadding = 0.12f;

        [SerializeField] private Color buildableColor = new Color(0.18f, 0.85f, 0.28f, 0.40f);
        [SerializeField] private Color pathColor = new Color(0.55f, 0.30f, 0.10f, 0.55f);
        [SerializeField] private Color blockedColor = new Color(0.85f, 0.20f, 0.20f, 0.55f);

        [Header("Path Visualization")]
        [SerializeField] private bool showPathRoute = true;
        [SerializeField] private float pathOverlayY = 0.25f;
        [SerializeField] private Color pathLineColor = new Color(1.0f, 0.85f, 0.15f, 1.0f);
        [SerializeField] private Color waypointSphereColor = new Color(0.15f, 0.90f, 1.0f, 1.0f);

        public bool ShowDebugVisualization
        {
            get => showDebugVisualization;
            set => showDebugVisualization = value;
        }

        private void OnDrawGizmos()
        {
            if (!showDebugVisualization) return;

            if (showGridCells && arenaGrid != null)
            {
                DrawGridGizmos();
            }

            if (showPathRoute)
            {
                if (mapPathTopology != null)
                {
                    IReadOnlyList<ArenaPath> routes = mapPathTopology.GetAllRoutes();
                    for (int i = 0; i < routes.Count; i++)
                    {
                        if (routes[i] != null)
                        {
                            DrawSinglePathGizmos(routes[i]);
                        }
                    }
                }
                else if (arenaPath != null)
                {
                    DrawSinglePathGizmos(arenaPath);
                }
            }
        }

        private void DrawGridGizmos()
        {
            arenaGrid.EnsureInitialized();

            float drawSize = Mathf.Max(0.1f, arenaGrid.CellSize - cellOverlayPadding);
            Vector3 fillScale = new Vector3(drawSize, 0.02f, drawSize);

            foreach (GridCell cell in arenaGrid.GetAllCells())
            {
                Color color = GetColorForCellType(cell.CellType);
                Vector3 pos = cell.WorldPosition + Vector3.up * cellOverlayY;

                Gizmos.color = color;
                Gizmos.DrawCube(pos, fillScale);

                Gizmos.color = new Color(color.r, color.g, color.b, 0.9f);
                Gizmos.DrawWireCube(pos, fillScale);

#if UNITY_EDITOR
                if (showCellCoordinates)
                {
                    Handles.Label(pos + Vector3.up * 0.05f, $"({cell.Coordinates.x},{cell.Coordinates.y})");
                }
#endif
            }
        }

        private void DrawSinglePathGizmos(ArenaPath targetPath)
        {
            if (targetPath == null) return;
            IReadOnlyList<Vector3> points = targetPath.GetWaypointPositions();
            if (points == null || points.Count == 0) return;

            Vector3 lift = Vector3.up * pathOverlayY;

            for (int i = 0; i < points.Count; i++)
            {
                Vector3 current = points[i] + lift;

                // Waypoint node marker (green = spawn, blue = base, cyan = intermediate)
                if (i == 0) Gizmos.color = Color.red;
                else if (i == points.Count - 1) Gizmos.color = Color.blue;
                else Gizmos.color = waypointSphereColor;

                Gizmos.DrawSphere(current, 0.25f);

                // Directed segment to next waypoint
                if (i < points.Count - 1)
                {
                    Vector3 next = points[i + 1] + lift;
                    Gizmos.color = pathLineColor;
                    Gizmos.DrawLine(current, next);

                    // Midpoint directional arrowhead showing Spawn -> Base direction
                    Vector3 dir = (next - current).normalized;
                    Vector3 mid = (current + next) * 0.5f;
                    Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;

                    Vector3 arrowTip = mid + dir * 0.35f;
                    Vector3 arrowBack = mid - dir * 0.25f;
                    Gizmos.DrawLine(arrowTip, arrowBack + right * 0.25f);
                    Gizmos.DrawLine(arrowTip, arrowBack - right * 0.25f);
                }
            }
        }

        private Color GetColorForCellType(GridCellType type)
        {
            switch (type)
            {
                case GridCellType.Buildable: return buildableColor;
                case GridCellType.Path: return pathColor;
                case GridCellType.Blocked: return blockedColor;
                default: return Color.gray;
            }
        }
    }
}
