using UnityEngine;

namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Represents a single cell in the arena grid with its grid coordinates,
    /// world-space center position, classification, and placement availability.
    /// </summary>
    public sealed class GridCell
    {
        public Vector2Int Coordinates { get; }
        public Vector3 WorldPosition { get; }
        public GridCellType CellType { get; internal set; }
        public bool IsOccupied { get; internal set; }

        public bool IsBuildable => CellType == GridCellType.Buildable;
        public bool IsAvailableForPlacement => IsBuildable && !IsOccupied;

        public GridCell(Vector2Int coordinates, Vector3 worldPosition, GridCellType cellType)
        {
            Coordinates = coordinates;
            WorldPosition = worldPosition;
            CellType = cellType;
            IsOccupied = false;
        }
    }
}
