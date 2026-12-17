using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.Towers
{
    public enum PlacementRejectionReason
    {
        None = 0,
        MissingGrid = 1,
        MissingDefinition = 2,
        OutsideGrid = 3,
        PathCell = 4,
        BlockedCell = 5,
        AlreadyOccupied = 6,
        UnavailableCell = 7,
        InsufficientCoins = 8,
        MissingWallet = 9,
        InvalidCost = 10,
        MissingEconomyConfig = 11,
        NotPathCell = 12,
        TooCloseToEndpoint = 13,
        TowerLocked = 14
    }

    public readonly struct PlacementValidationResult
    {
        public bool IsValid { get; }
        public PlacementRejectionReason RejectionReason { get; }
        public GridCell Cell { get; }
        public Vector2Int Coordinates { get; }
        public Vector3 SnappedWorldPosition { get; }

        public PlacementValidationResult(
            bool isValid,
            PlacementRejectionReason rejectionReason,
            GridCell cell,
            Vector2Int coordinates,
            Vector3 snappedWorldPosition)
        {
            IsValid = isValid;
            RejectionReason = rejectionReason;
            Cell = cell;
            Coordinates = coordinates;
            SnappedWorldPosition = snappedWorldPosition;
        }
    }

    /// <summary>
    /// Evaluates whether a tower can be placed at a given world position or grid coordinate
    /// by delegating directly to the existing ArenaGrid and GridCell occupancy rules.
    /// </summary>
    public static class TowerPlacementValidator
    {
        private static readonly List<Vector3> scratchEndpoints = new List<Vector3>(6);

        public static PlacementValidationResult ValidateAtWorldPosition(
            ArenaGrid grid,
            TowerDefinition definition,
            Vector3 worldPosition,
            ArenaPath arenaPath = null)
        {
            return ValidateAtWorldPosition(grid, definition, worldPosition, mapPathTopology: null, fallbackArenaPath: arenaPath);
        }

        public static PlacementValidationResult ValidateAtWorldPosition(
            ArenaGrid grid,
            TowerDefinition definition,
            Vector3 worldPosition,
            MapPathTopology mapPathTopology,
            ArenaPath fallbackArenaPath = null)
        {
            if (grid == null)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.MissingGrid, null, Vector2Int.zero, worldPosition);
            }

            if (definition == null || definition.Prefab == null)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.MissingDefinition, null, Vector2Int.zero, worldPosition);
            }

            bool insideGrid = grid.TryWorldToGrid(worldPosition, out Vector2Int coord);
            Vector3 snappedCenter = grid.GridToWorldCenter(coord);

            if (!insideGrid)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.OutsideGrid, null, coord, snappedCenter);
            }

            return ValidateAtCoordinate(grid, definition, coord, mapPathTopology, fallbackArenaPath);
        }

        public static PlacementValidationResult ValidateAtCoordinate(
            ArenaGrid grid,
            TowerDefinition definition,
            Vector2Int coord,
            ArenaPath arenaPath = null)
        {
            return ValidateAtCoordinate(grid, definition, coord, mapPathTopology: null, fallbackArenaPath: arenaPath);
        }

        public static PlacementValidationResult ValidateAtCoordinate(
            ArenaGrid grid,
            TowerDefinition definition,
            Vector2Int coord,
            MapPathTopology mapPathTopology,
            ArenaPath fallbackArenaPath = null)
        {
            if (grid == null)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.MissingGrid, null, coord, Vector3.zero);
            }

            Vector3 snappedCenter = grid.GridToWorldCenter(coord);

            if (definition == null || definition.Prefab == null)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.MissingDefinition, null, coord, snappedCenter);
            }

            if (!grid.IsValidCoordinate(coord))
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.OutsideGrid, null, coord, snappedCenter);
            }

            GridCell cell = grid.GetCell(coord);
            if (cell == null)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.OutsideGrid, null, coord, snappedCenter);
            }

            if (cell.CellType == GridCellType.Blocked)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.BlockedCell, cell, coord, cell.WorldPosition);
            }

            if (cell.IsOccupied)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.AlreadyOccupied, cell, coord, cell.WorldPosition);
            }

            if (definition.PlacementSurface == TowerPlacementSurface.Path)
            {
                if (cell.CellType != GridCellType.Path)
                {
                    return new PlacementValidationResult(false, PlacementRejectionReason.NotPathCell, cell, coord, cell.WorldPosition);
                }

                int effectiveBuffer = Mathf.Max(1, definition.EndpointBufferCells);
                if (IsWithinEndpointBuffer(grid, mapPathTopology, fallbackArenaPath, coord, effectiveBuffer))
                {
                    return new PlacementValidationResult(false, PlacementRejectionReason.TooCloseToEndpoint, cell, coord, cell.WorldPosition);
                }

                return new PlacementValidationResult(true, PlacementRejectionReason.None, cell, coord, cell.WorldPosition);
            }

            // Standard BuildableGround towers (Basic, Archer, Cannon)
            if (cell.CellType == GridCellType.Path)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.PathCell, cell, coord, cell.WorldPosition);
            }

            if (!cell.IsAvailableForPlacement)
            {
                return new PlacementValidationResult(false, PlacementRejectionReason.UnavailableCell, cell, coord, cell.WorldPosition);
            }

            return new PlacementValidationResult(true, PlacementRejectionReason.None, cell, coord, cell.WorldPosition);
        }

        private static bool IsWithinEndpointBuffer(
            ArenaGrid grid,
            MapPathTopology mapPathTopology,
            ArenaPath fallbackArenaPath,
            Vector2Int coord,
            int bufferCells)
        {
            if (grid == null) return false;

            if (mapPathTopology != null)
            {
                mapPathTopology.CollectProtectedEndpointWorldPositions(scratchEndpoints);
                for (int i = 0; i < scratchEndpoints.Count; i++)
                {
                    if (grid.TryWorldToGrid(scratchEndpoints[i], out Vector2Int epCoord))
                    {
                        int chebyshev = Mathf.Max(Mathf.Abs(coord.x - epCoord.x), Mathf.Abs(coord.y - epCoord.y));
                        if (chebyshev <= bufferCells)
                        {
                            return true;
                        }
                    }
                }
                return false;
            }

            if (fallbackArenaPath == null || fallbackArenaPath.WaypointCount < 2) return false;

            if (grid.TryWorldToGrid(fallbackArenaPath.SpawnPosition, out Vector2Int spawnCoord))
            {
                int chebyshevSpawn = Mathf.Max(Mathf.Abs(coord.x - spawnCoord.x), Mathf.Abs(coord.y - spawnCoord.y));
                if (chebyshevSpawn <= bufferCells) return true;
            }

            if (grid.TryWorldToGrid(fallbackArenaPath.BasePosition, out Vector2Int baseCoord))
            {
                int chebyshevBase = Mathf.Max(Mathf.Abs(coord.x - baseCoord.x), Mathf.Abs(coord.y - baseCoord.y));
                if (chebyshevBase <= bufferCells) return true;
            }

            return false;
        }

        /// <summary>
        /// Evaluates whether the specified TowerDefinition can be purchased using the provided CoinWallet.
        /// - Negative cost: rejected defensively (InvalidCost).
        /// - Zero cost: free placement allowed without requiring a wallet or spend call.
        /// - Positive cost: requires a valid CoinWallet with an EconomyConfig and sufficient Coins.
        /// </summary>
        public static PlacementRejectionReason EvaluatePurchase(TowerDefinition definition, CoinWallet wallet)
        {
            if (definition == null || definition.Prefab == null)
            {
                return PlacementRejectionReason.MissingDefinition;
            }

            if (GearProgressionService.EnforceTowerUnlockInPlacement &&
                !GearProgressionService.IsTowerUnlocked(definition.TowerId))
            {
                return PlacementRejectionReason.TowerLocked;
            }

            int cost = definition.PurchaseCost;
            if (cost < 0)
            {
                return PlacementRejectionReason.InvalidCost;
            }

            if (cost == 0)
            {
                return PlacementRejectionReason.None;
            }

            if (wallet == null)
            {
                return PlacementRejectionReason.MissingWallet;
            }

            if (wallet.EconomyConfig == null)
            {
                return PlacementRejectionReason.MissingEconomyConfig;
            }

            if (!wallet.CanAfford(cost))
            {
                return PlacementRejectionReason.InsufficientCoins;
            }

            return PlacementRejectionReason.None;
        }
    }
}
