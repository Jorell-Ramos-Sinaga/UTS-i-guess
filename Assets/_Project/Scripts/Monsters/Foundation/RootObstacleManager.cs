using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Combat;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Towers;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Individual temporary root obstacle spawned on a valid Path GridCell by Forest Guardian's Root Emergence.
    /// - Temporarily marks its Path cell occupied so new BarrackTowers cannot be placed there.
    /// - NEVER registers in PathObstructionRegistry.
    /// - Does NOT block monsters, does NOT block BarrackSoldier movement/patrol, and is NOT attacked by monsters.
    /// - Releases cell occupancy on expiration/eviction/destruction ONLY if this exact root still owns the cell.
    /// </summary>
    public class RootObstacle : MonoBehaviour
    {
        private RootObstacleManager ownerManager;
        private Vector2Int cellCoordinate;
        private float duration = 8f;
        private float elapsedTime;
        private int spawnOrderId;
        private bool ownsCell;
        private bool isActive;

        public Vector2Int CellCoordinate => cellCoordinate;
        public Vector3 WorldPosition => transform.position;
        public float Duration => duration;
        public float ElapsedTime => elapsedTime;
        public float RemainingTime => Mathf.Max(0f, duration - elapsedTime);
        public int SpawnOrderId => spawnOrderId;
        public bool OwnsCell => ownsCell;
        public bool IsActive => isActive;

        internal void Initialize(
            RootObstacleManager manager,
            Vector2Int coord,
            float lifetimeSeconds,
            int orderId,
            bool claimedCell)
        {
            ownerManager = manager;
            cellCoordinate = coord;
            duration = Mathf.Max(0.1f, lifetimeSeconds);
            elapsedTime = 0f;
            spawnOrderId = orderId;
            ownsCell = claimedCell;
            isActive = true;
        }

        internal void ClearOwnershipFlag()
        {
            ownsCell = false;
            isActive = false;
        }

        private void Update()
        {
            if (!isActive) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            elapsedTime += Time.deltaTime;
            if (elapsedTime >= duration)
            {
                if (ownerManager != null)
                {
                    ownerManager.NotifyRootExpired(this);
                }
                else
                {
                    isActive = false;
                    Destroy(gameObject);
                }
            }
        }

        private void OnDestroy()
        {
            if (ownerManager != null)
            {
                ownerManager.EnsureRootCleanedUp(this);
            }
        }
    }

    /// <summary>
    /// Isolated manager for Forest Guardian's Root Emergence obstacles.
    /// Tracks active roots in strict FIFO order, enforces the maximum active root cap by evicting the oldest
    /// roots first, deals immediate burst damage when a root hits a BarrackTower or BarrackSoldier without
    /// creating a persistent obstacle, and guarantees existing Barrack/system cell occupancy is never overwritten or cleared.
    /// </summary>
    public class RootObstacleManager : MonoBehaviour
    {
        public static RootObstacleManager Instance { get; private set; }

        private readonly List<RootObstacle> activeRoots = new List<RootObstacle>();
        private readonly Dictionary<Vector2Int, RootObstacle> ownedCells = new Dictionary<Vector2Int, RootObstacle>();

        private ArenaGrid cachedGrid;
        private TowerPlacementController cachedPlacement;
        private Material cachedRootMaterial;
        private int nextSpawnOrderId;
        private int totalActivations;
        private int totalRootsSpawned;
        private int totalImmediateUnitHits;
        private int totalObstaclesCreated;
        private int totalEvictedByCap;
        private int totalExpiredNaturally;

        public IReadOnlyList<RootObstacle> ActiveRoots => activeRoots;
        public int ActiveRootCount
        {
            get
            {
                PruneInvalidRoots();
                return activeRoots.Count;
            }
        }

        public int TotalActivations => totalActivations;
        public int TotalRootsSpawned => totalRootsSpawned;
        public int TotalImmediateUnitHits => totalImmediateUnitHits;
        public int TotalObstaclesCreated => totalObstaclesCreated;
        public int TotalEvictedByCap => totalEvictedByCap;
        public int TotalExpiredNaturally => totalExpiredNaturally;

        public event Action<RootObstacle> OnRootObstacleCreated;
        public event Action<RootObstacle, bool> OnRootObstacleRemoved; // bool: true = evicted by cap, false = expired/cleared
        public event Action<Vector2Int, IPathObstruction, float> OnRootHitPlayerUnit;

        public static RootObstacleManager EnsureInstance()
        {
            if (Instance != null) return Instance;

            RootObstacleManager existing = FindAnyObjectByType<RootObstacleManager>();
            if (existing != null)
            {
                Instance = existing;
                return Instance;
            }

            GameObject systems = GameObject.Find("GameplaySystems");
            GameObject go = new GameObject("RootObstacleManager");
            if (systems != null)
            {
                go.transform.SetParent(systems.transform, false);
            }

            Instance = go.AddComponent<RootObstacleManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }
            else if (Instance != this)
            {
                Destroy(gameObject);
                return;
            }
        }

        private void OnDestroy()
        {
            ClearAllRoots();
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public bool OwnsCell(Vector2Int coord)
        {
            return ownedCells.TryGetValue(coord, out RootObstacle owner) && owner != null && owner.IsActive && owner.OwnsCell;
        }

        /// <summary>
        /// Executes one Root Emergence activation centered around originWorldPos on valid Path cells
        /// (legacy single-path overload preserved for backward compatibility).
        /// </summary>
        public int ActivateRootEmergence(
            Vector3 originWorldPos,
            ArenaGrid grid,
            ArenaPath arenaPath,
            int rootCount,
            float rootDamage,
            float rootDuration,
            int maxActiveRoots,
            int endpointBufferCells = 1)
        {
            return ActivateRootEmergence(
                originWorldPos,
                grid,
                arenaPath,
                topology: null,
                rootCount,
                rootDamage,
                rootDuration,
                maxActiveRoots,
                endpointBufferCells);
        }

        /// <summary>
        /// Executes one Root Emergence activation centered around originWorldPos, restricting eligible Path cells
        /// strictly to the Guardian's own LogicalPathId when MapPathTopology is provided and protecting all Spawn/Base endpoints.
        /// Returns the number of roots processed (immediate hits + persistent obstacles).
        /// </summary>
        public int ActivateRootEmergence(
            Vector3 originWorldPos,
            ArenaGrid grid,
            ArenaPath arenaPath,
            MapPathTopology topology,
            int rootCount,
            float rootDamage,
            float rootDuration,
            int maxActiveRoots,
            int endpointBufferCells = 1)
        {
            if (grid == null) grid = ResolveGrid();
            if (grid == null) return 0;

            cachedGrid = grid;
            PruneInvalidRoots();

            int safeCount = Mathf.Max(1, rootCount);
            float safeDamage = Mathf.Max(0f, rootDamage);
            float safeDuration = Mathf.Max(0.5f, rootDuration);
            int safeMaxActive = Mathf.Max(1, maxActiveRoots);

            List<GridCell> targetCells = SelectTargetPathCells(
                originWorldPos,
                grid,
                arenaPath,
                topology,
                safeCount,
                endpointBufferCells);
            if (targetCells.Count == 0) return 0;

            totalActivations++;
            int processed = 0;

            for (int i = 0; i < targetCells.Count; i++)
            {
                GridCell cell = targetCells[i];
                if (cell == null || cell.CellType != GridCellType.Path) continue;

                Vector2Int coord = cell.Coordinates;
                totalRootsSpawned++;
                processed++;

                // 1. Check if a BarrackTower or BarrackSoldier occupies this Path cell.
                IPathObstruction hitUnit = FindPlayerUnitOnCell(grid, coord);
                if (hitUnit != null && hitUnit.IsAlive)
                {
                    if (safeDamage > 0f)
                    {
                        hitUnit.TakeDamage(safeDamage);
                    }

                    PlaceholderDeathPop.Spawn(cell.WorldPosition + Vector3.up * 0.35f, GetOrCreateRootMaterial());
                    totalImmediateUnitHits++;
                    OnRootHitPlayerUnit?.Invoke(coord, hitUnit, safeDamage);
                    continue;
                }

                // 2. Never overwrite a cell already occupied by a BarrackTower or another system.
                if (cell.IsOccupied || IsCellOccupiedByPlacedTower(coord))
                {
                    continue;
                }

                // 3. Enforce maximum active root cap by removing the oldest active roots first.
                while (activeRoots.Count >= safeMaxActive)
                {
                    EvictOldestActiveRoot();
                }

                // 4. Re-check occupancy right after eviction, then claim cell and spawn persistent root obstacle.
                if (cell.IsOccupied || ownedCells.ContainsKey(coord))
                {
                    continue;
                }

                nextSpawnOrderId++;
                RootObstacle root = CreatePlaceholderRootVisual(cell.WorldPosition, coord, nextSpawnOrderId);
                grid.SetCellOccupied(coord, true);
                ownedCells[coord] = root;
                root.Initialize(this, coord, safeDuration, nextSpawnOrderId, claimedCell: true);
                activeRoots.Add(root);
                totalObstaclesCreated++;

                OnRootObstacleCreated?.Invoke(root);
            }

            return processed;
        }

        /// <summary>
        /// Removes all active root obstacles and safely restores only cells owned by those roots.
        /// </summary>
        public void ClearAllRoots()
        {
            for (int i = activeRoots.Count - 1; i >= 0; i--)
            {
                RootObstacle root = activeRoots[i];
                if (root != null)
                {
                    ReleaseCellIfOwnedBy(root);
                    Destroy(root.gameObject);
                }
            }

            activeRoots.Clear();
            ownedCells.Clear();
        }

        internal void NotifyRootExpired(RootObstacle root)
        {
            if (root == null) return;
            bool removed = activeRoots.Remove(root);
            ReleaseCellIfOwnedBy(root);
            if (removed)
            {
                totalExpiredNaturally++;
                OnRootObstacleRemoved?.Invoke(root, false);
            }
            if (root != null)
            {
                Destroy(root.gameObject);
            }
        }

        internal void EnsureRootCleanedUp(RootObstacle root)
        {
            if (root == null) return;
            activeRoots.Remove(root);
            ReleaseCellIfOwnedBy(root);
        }

        private void EvictOldestActiveRoot()
        {
            PruneInvalidRoots();
            if (activeRoots.Count == 0) return;

            RootObstacle oldest = activeRoots[0];
            activeRoots.RemoveAt(0);
            if (oldest == null) return;

            ReleaseCellIfOwnedBy(oldest);
            totalEvictedByCap++;
            OnRootObstacleRemoved?.Invoke(oldest, true);
            Destroy(oldest.gameObject);
        }

        private void ReleaseCellIfOwnedBy(RootObstacle root)
        {
            if (root == null) return;

            Vector2Int coord = root.CellCoordinate;
            bool wasOwner = root.OwnsCell
                            && ownedCells.TryGetValue(coord, out RootObstacle recordedOwner)
                            && ReferenceEquals(recordedOwner, root);

            root.ClearOwnershipFlag();

            if (!wasOwner) return;

            ownedCells.Remove(coord);

            ArenaGrid grid = cachedGrid != null ? cachedGrid : ResolveGrid();
            if (grid == null) return;

            // Extra defensive check: never clear cell occupancy if a placed tower occupies this coordinate.
            if (IsCellOccupiedByPlacedTower(coord))
            {
                return;
            }

            grid.SetCellOccupied(coord, false);
        }

        private void PruneInvalidRoots()
        {
            for (int i = activeRoots.Count - 1; i >= 0; i--)
            {
                if (activeRoots[i] == null || !activeRoots[i].IsActive)
                {
                    activeRoots.RemoveAt(i);
                }
            }
        }

        private List<GridCell> SelectTargetPathCells(
            Vector3 originWorldPos,
            ArenaGrid grid,
            ArenaPath arenaPath,
            MapPathTopology topology,
            int count,
            int endpointBuffer)
        {
            List<GridCell> preferred = new List<GridCell>();
            List<GridCell> fallbackEndpoints = new List<GridCell>();

            if (topology != null)
            {
                if (arenaPath == null || !arenaPath.IsValidRoute() || !topology.IsValidTopology())
                {
                    Debug.LogError("[RootObstacleManager] Cannot select Root Emergence cells: Guardian AssignedPath or MapPathTopology is missing/invalid.");
                    return new List<GridCell>();
                }
            }

            List<Vector2Int> protectedEndpointCells = CollectProtectedEndpointCells(grid, arenaPath, topology);
            LogicalPathId targetLogicalPath = arenaPath != null ? arenaPath.LogicalPathId : LogicalPathId.Path1;

            foreach (GridCell cell in grid.GetAllCells())
            {
                if (cell == null || cell.CellType != GridCellType.Path) continue;

                // When MapPathTopology is active, strictly restrict eligible cells to the Guardian's own LogicalPathId
                // (Path 1 Guardians can NEVER place roots on Path 2, and Path 2 Guardians can NEVER place roots on Path 1).
                if (topology != null && !topology.IsCellOnLogicalPath(grid, cell.Coordinates, targetLogicalPath))
                {
                    continue;
                }

                // Avoid stacking onto a cell that already holds a live persistent root from an earlier cast
                if (OwnsCell(cell.Coordinates)) continue;

                bool nearEndpoint = IsCellNearAnyEndpoint(cell.Coordinates, protectedEndpointCells, endpointBuffer);

                if (nearEndpoint)
                {
                    fallbackEndpoints.Add(cell);
                }
                else
                {
                    preferred.Add(cell);
                }
            }

            Comparison<GridCell> byDistance = (a, b) =>
            {
                float da = (new Vector2(a.WorldPosition.x - originWorldPos.x, a.WorldPosition.z - originWorldPos.z)).sqrMagnitude;
                float db = (new Vector2(b.WorldPosition.x - originWorldPos.x, b.WorldPosition.z - originWorldPos.z)).sqrMagnitude;
                int cmp = da.CompareTo(db);
                if (cmp != 0) return cmp;
                cmp = a.Coordinates.x.CompareTo(b.Coordinates.x);
                return cmp != 0 ? cmp : a.Coordinates.y.CompareTo(b.Coordinates.y);
            };

            preferred.Sort(byDistance);
            fallbackEndpoints.Sort(byDistance);

            List<GridCell> result = new List<GridCell>(count);
            for (int i = 0; i < preferred.Count && result.Count < count; i++)
            {
                result.Add(preferred[i]);
            }
            for (int i = 0; i < fallbackEndpoints.Count && result.Count < count; i++)
            {
                result.Add(fallbackEndpoints[i]);
            }

            return result;
        }

        private static List<Vector2Int> CollectProtectedEndpointCells(
            ArenaGrid grid,
            ArenaPath arenaPath,
            MapPathTopology topology)
        {
            List<Vector2Int> endpointCells = new List<Vector2Int>(4);
            if (grid == null) return endpointCells;

            if (topology != null)
            {
                List<Vector3> worldEndpoints = new List<Vector3>(4);
                topology.CollectProtectedEndpointWorldPositions(worldEndpoints);
                for (int i = 0; i < worldEndpoints.Count; i++)
                {
                    if (grid.TryWorldToGrid(worldEndpoints[i], out Vector2Int coord) && !endpointCells.Contains(coord))
                    {
                        endpointCells.Add(coord);
                    }
                }
                return endpointCells;
            }

            if (arenaPath != null && arenaPath.WaypointCount >= 2)
            {
                if (grid.TryWorldToGrid(arenaPath.SpawnPosition, out Vector2Int spawnCoord) && !endpointCells.Contains(spawnCoord))
                {
                    endpointCells.Add(spawnCoord);
                }
                if (grid.TryWorldToGrid(arenaPath.BasePosition, out Vector2Int baseCoord) && !endpointCells.Contains(baseCoord))
                {
                    endpointCells.Add(baseCoord);
                }
            }

            return endpointCells;
        }

        private static bool IsCellNearAnyEndpoint(Vector2Int coord, List<Vector2Int> endpointCells, int buffer)
        {
            if (endpointCells == null) return false;
            for (int i = 0; i < endpointCells.Count; i++)
            {
                int chebyshev = Mathf.Max(
                    Mathf.Abs(coord.x - endpointCells[i].x),
                    Mathf.Abs(coord.y - endpointCells[i].y));
                if (chebyshev <= buffer)
                {
                    return true;
                }
            }
            return false;
        }

        private static IPathObstruction FindPlayerUnitOnCell(ArenaGrid grid, Vector2Int coord)
        {
            IReadOnlyList<IPathObstruction> obstructions = PathObstructionRegistry.ActiveObstructions;
            if (obstructions == null || obstructions.Count == 0) return null;

            IPathObstruction nearestSoldier = null;
            float nearestSoldierDistSqr = float.MaxValue;
            Vector3 cellCenter = grid.GridToWorldCenter(coord);

            for (int i = 0; i < obstructions.Count; i++)
            {
                IPathObstruction obs = obstructions[i];
                if (obs == null || !obs.IsAlive) continue;

                if (!grid.TryWorldToGrid(obs.Position, out Vector2Int obsCoord) || obsCoord != coord)
                {
                    continue;
                }

                if (obs.Kind == ObstructionKind.Barrack)
                {
                    return obs;
                }

                float dx = obs.Position.x - cellCenter.x;
                float dz = obs.Position.z - cellCenter.z;
                float dSqr = dx * dx + dz * dz;
                if (dSqr < nearestSoldierDistSqr)
                {
                    nearestSoldier = obs;
                    nearestSoldierDistSqr = dSqr;
                }
            }

            return nearestSoldier;
        }

        private bool IsCellOccupiedByPlacedTower(Vector2Int coord)
        {
            if (cachedPlacement == null)
            {
                cachedPlacement = FindAnyObjectByType<TowerPlacementController>();
            }
            if (cachedPlacement == null) return false;

            IReadOnlyList<TowerBase> towers = cachedPlacement.PlacedTowers;
            if (towers == null) return false;

            for (int i = 0; i < towers.Count; i++)
            {
                TowerBase tb = towers[i];
                if (tb != null && tb.HasOccupiedCell && tb.OccupiedCoordinate == coord)
                {
                    return true;
                }
            }
            return false;
        }

        private ArenaGrid ResolveGrid()
        {
            if (cachedGrid == null)
            {
                cachedGrid = FindAnyObjectByType<ArenaGrid>();
            }
            return cachedGrid;
        }

        private RootObstacle CreatePlaceholderRootVisual(Vector3 worldCenter, Vector2Int coord, int orderId)
        {
            GameObject rootGo = new GameObject($"PLACEHOLDER_RootObstacle_{coord.x}_{coord.y}_{orderId:D2}");
            rootGo.transform.SetParent(transform, false);
            rootGo.transform.position = worldCenter;

            Material mat = GetOrCreateRootMaterial();
            SpawnSpikePart(rootGo.transform, "PLACEHOLDER_RootCenter", new Vector3(0f, 0.35f, 0f), new Vector3(6f, 0f, -5f), new Vector3(0.30f, 0.36f, 0.30f), mat);
            SpawnSpikePart(rootGo.transform, "PLACEHOLDER_RootWest", new Vector3(-0.42f, 0.24f, 0.18f), new Vector3(-14f, 20f, 18f), new Vector3(0.22f, 0.25f, 0.22f), mat);
            SpawnSpikePart(rootGo.transform, "PLACEHOLDER_RootEast", new Vector3(0.40f, 0.26f, -0.20f), new Vector3(16f, -25f, -16f), new Vector3(0.22f, 0.27f, 0.22f), mat);

            return rootGo.AddComponent<RootObstacle>();
        }

        private static void SpawnSpikePart(Transform parent, string partName, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            part.name = partName;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localEulerAngles = localEuler;
            part.transform.localScale = localScale;

            Collider col = part.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            Renderer rend = part.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
        }

        private Material GetOrCreateRootMaterial()
        {
            if (cachedRootMaterial != null) return cachedRootMaterial;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");

            cachedRootMaterial = new Material(shader)
            {
                name = "PLACEHOLDER_RuntimeRootMat"
            };
            Color barkColor = new Color(0.36f, 0.23f, 0.11f, 1f);
            if (cachedRootMaterial.HasProperty("_BaseColor"))
            {
                cachedRootMaterial.SetColor("_BaseColor", barkColor);
            }
            cachedRootMaterial.color = barkColor;
            return cachedRootMaterial;
        }
    }
}
