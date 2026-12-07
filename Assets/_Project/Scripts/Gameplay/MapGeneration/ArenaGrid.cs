using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Reusable functional 2D grid data system mapped onto a 3D arena (XZ plane).
    /// Classifies cells as Buildable, Path, or Blocked using the scene's existing
    /// path geometry as the source of truth plus optional explicit blocked overrides.
    /// </summary>
    public class ArenaGrid : MonoBehaviour
    {
        [Header("Grid Dimensions")]
        [SerializeField] private int width = 12;
        [SerializeField] private int height = 8;
        [SerializeField] private float cellSize = 2f;

        [Tooltip("World-space bottom-left corner of cell (0, 0) on the ground surface.")]
        [SerializeField] private Vector3 gridOrigin = new Vector3(-12f, 0f, -8f);

        [Header("Cell Classification Sources")]
        [Tooltip("Parent Transform containing the visual path segment renderers. Cells whose center falls inside any child renderer XZ bounds are marked Path.")]
        [SerializeField] private Transform pathGeometryRoot;

        [Tooltip("Optional grid coordinates explicitly marked as Blocked (e.g., future rocks, obstacles, or hazards).")]
        [SerializeField] private List<Vector2Int> blockedCells = new List<Vector2Int>();

        private GridCell[,] cells;

        public int Width => width;
        public int Height => height;
        public int TotalCellCount => width * height;
        public float CellSize => cellSize;
        public Vector3 GridOrigin => gridOrigin;
        public Transform PathGeometryRoot => pathGeometryRoot;
        public IReadOnlyList<Vector2Int> BlockedCells => blockedCells;
        public bool IsInitialized => cells != null && cells.GetLength(0) == width && cells.GetLength(1) == height;

        private void Awake()
        {
            RebuildGrid();
        }

        /// <summary>
        /// Ensures the grid is built before queries, allowing safe use in Edit Mode and Play Mode.
        /// </summary>
        public void EnsureInitialized()
        {
            if (!IsInitialized)
            {
                RebuildGrid();
            }
        }

        /// <summary>
        /// Validates serialized grid dimensions, cell size, and explicit blocked-cell coordinates,
        /// outputting actionable Editor error messages when invalid.
        /// </summary>
        public bool ValidateGridConfiguration(out List<string> errors)
        {
            errors = new List<string>();

            if (width <= 0)
            {
                errors.Add($"ArenaGrid '{name}' has invalid width ({width}); width must be >= 1.");
            }

            if (height <= 0)
            {
                errors.Add($"ArenaGrid '{name}' has invalid height ({height}); height must be >= 1.");
            }

            if (cellSize <= 0f || float.IsNaN(cellSize) || float.IsInfinity(cellSize))
            {
                errors.Add($"ArenaGrid '{name}' has invalid cellSize ({cellSize}); cellSize must be > 0.");
            }

            if (errors.Count > 0)
            {
                return false;
            }

            if (blockedCells != null && blockedCells.Count > 0)
            {
                List<Bounds> pathBounds = CollectPathBounds();
                HashSet<Vector2Int> seenBlocked = new HashSet<Vector2Int>();
                for (int i = 0; i < blockedCells.Count; i++)
                {
                    Vector2Int coord = blockedCells[i];
                    if (!IsValidCoordinate(coord))
                    {
                        errors.Add($"ArenaGrid '{name}' blockedCells[{i}] {coord} lies outside grid bounds ({width}x{height}).");
                        continue;
                    }

                    if (!seenBlocked.Add(coord))
                    {
                        errors.Add($"ArenaGrid '{name}' blockedCells contains duplicate cell coordinate {coord}.");
                    }

                    Vector3 center = GridToWorldCenter(coord);
                    if (IsInsideAnyBoundsXZ(center, pathBounds))
                    {
                        errors.Add($"ArenaGrid '{name}' cell {coord} is configured in blockedCells but overlaps physical path geometry.");
                    }
                }
            }

            return errors.Count == 0;
        }

        [ContextMenu("Validate Grid Configuration")]
        public void ContextValidateGridConfiguration()
        {
            if (ValidateGridConfiguration(out List<string> errors))
            {
                Debug.Log($"[ArenaGrid] '{name}' configuration is valid ({width}x{height}, cellSize={cellSize}).");
            }
            else
            {
                Debug.LogError($"[ArenaGrid] '{name}' validation failed:\n - " + string.Join("\n - ", errors));
            }
        }

        [ContextMenu("Center Grid Origin Around (0, 0)")]
        public void CenterGridOriginAroundWorldZero()
        {
            if (width <= 0 || height <= 0 || cellSize <= 0f)
            {
                Debug.LogError($"[ArenaGrid] Cannot center grid origin: invalid dimensions {width}x{height}, cellSize={cellSize}.");
                return;
            }

#if UNITY_EDITOR
            UnityEditor.Undo.RecordObject(this, "Center ArenaGrid Origin");
#endif
            gridOrigin = new Vector3(-width * cellSize * 0.5f, gridOrigin.y, -height * cellSize * 0.5f);
            RebuildGrid();
            Debug.Log($"[ArenaGrid] Centered '{name}' origin to {gridOrigin} ({width}x{height}, cellSize={cellSize}).");
        }

        /// <summary>
        /// Builds or rebuilds all grid cells and classifies them from scene path geometry and blocked overrides.
        /// </summary>
        [ContextMenu("Rebuild Grid")]
        public void RebuildGrid()
        {
            if (width <= 0 || height <= 0 || cellSize <= 0f)
            {
                Debug.LogError($"[ArenaGrid] Invalid grid configuration: {width}x{height}, cellSize={cellSize}.");
                return;
            }

            cells = new GridCell[width, height];

            // Collect XZ bounds of all visual path segment renderers so existing scene geometry is the single source of truth.
            List<Bounds> pathBounds = CollectPathBounds();
            HashSet<Vector2Int> blockedSet = new HashSet<Vector2Int>(blockedCells);

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    Vector2Int coord = new Vector2Int(x, y);
                    Vector3 center = GridToWorldCenter(x, y);

                    GridCellType type = GridCellType.Buildable;
                    if (IsInsideAnyBoundsXZ(center, pathBounds))
                    {
                        type = GridCellType.Path;
                    }
                    else if (blockedSet.Contains(coord))
                    {
                        type = GridCellType.Blocked;
                    }

                    cells[x, y] = new GridCell(coord, center, type);
                }
            }
        }

        public bool IsValidCoordinate(Vector2Int coord) => IsValidCoordinate(coord.x, coord.y);

        public bool IsValidCoordinate(int x, int y)
        {
            return x >= 0 && x < width && y >= 0 && y < height;
        }

        /// <summary>
        /// Returns the world-space center of cell (x, y) on the ground surface (gridOrigin.y).
        /// </summary>
        public Vector3 GridToWorldCenter(Vector2Int coord) => GridToWorldCenter(coord.x, coord.y);

        public Vector3 GridToWorldCenter(int x, int y)
        {
            float worldX = gridOrigin.x + (x + 0.5f) * cellSize;
            float worldZ = gridOrigin.z + (y + 0.5f) * cellSize;
            return new Vector3(worldX, gridOrigin.y, worldZ);
        }

        /// <summary>
        /// Converts a world-space position (XZ) into a grid coordinate.
        /// Returns false if the position lies outside the arena bounds.
        /// </summary>
        public bool TryWorldToGrid(Vector3 worldPosition, out Vector2Int coord)
        {
            int x = Mathf.FloorToInt((worldPosition.x - gridOrigin.x) / cellSize);
            int y = Mathf.FloorToInt((worldPosition.z - gridOrigin.z) / cellSize);
            coord = new Vector2Int(x, y);
            return IsValidCoordinate(x, y);
        }

        public GridCell GetCell(Vector2Int coord) => GetCell(coord.x, coord.y);

        public GridCell GetCell(int x, int y)
        {
            EnsureInitialized();
            if (!IsValidCoordinate(x, y)) return null;
            return cells[x, y];
        }

        public bool TryGetCellAtWorldPosition(Vector3 worldPosition, out GridCell cell)
        {
            EnsureInitialized();
            if (TryWorldToGrid(worldPosition, out Vector2Int coord))
            {
                cell = cells[coord.x, coord.y];
                return cell != null;
            }

            cell = null;
            return false;
        }

        /// <summary>
        /// Checks whether a cell at the given grid coordinate is Buildable and unoccupied.
        /// </summary>
        public bool IsCellAvailableForPlacement(Vector2Int coord)
        {
            GridCell cell = GetCell(coord);
            return cell != null && cell.IsAvailableForPlacement;
        }

        /// <summary>
        /// Checks whether the cell containing the given world position is Buildable and unoccupied.
        /// </summary>
        public bool IsWorldPositionAvailableForPlacement(Vector3 worldPosition)
        {
            return TryGetCellAtWorldPosition(worldPosition, out GridCell cell) && cell.IsAvailableForPlacement;
        }

        /// <summary>
        /// Updates a cell's classification at runtime (for example, marking a cell Blocked due to a map hazard).
        /// </summary>
        public bool SetCellType(Vector2Int coord, GridCellType newType)
        {
            GridCell cell = GetCell(coord);
            if (cell == null) return false;
            cell.CellType = newType;
            return true;
        }

        /// <summary>
        /// Marks a cell as occupied or unoccupied for future placement systems.
        /// </summary>
        public bool SetCellOccupied(Vector2Int coord, bool occupied)
        {
            GridCell cell = GetCell(coord);
            if (cell == null) return false;
            cell.IsOccupied = occupied;
            return true;
        }

        public void GetCellCounts(out int buildableCount, out int pathCount, out int blockedCount)
        {
            EnsureInitialized();
            buildableCount = 0;
            pathCount = 0;
            blockedCount = 0;

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    switch (cells[x, y].CellType)
                    {
                        case GridCellType.Buildable: buildableCount++; break;
                        case GridCellType.Path: pathCount++; break;
                        case GridCellType.Blocked: blockedCount++; break;
                    }
                }
            }
        }

        public IEnumerable<GridCell> GetAllCells()
        {
            EnsureInitialized();
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    yield return cells[x, y];
                }
            }
        }

        private List<Bounds> CollectPathBounds()
        {
            List<Bounds> result = new List<Bounds>();
            if (pathGeometryRoot == null) return result;

            Renderer[] renderers = pathGeometryRoot.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    result.Add(renderers[i].bounds);
                }
            }

            return result;
        }

        private static bool IsInsideAnyBoundsXZ(Vector3 point, List<Bounds> boundsList)
        {
            for (int i = 0; i < boundsList.Count; i++)
            {
                Bounds b = boundsList[i];
                if (point.x >= b.min.x && point.x <= b.max.x &&
                    point.z >= b.min.z && point.z <= b.max.z)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
