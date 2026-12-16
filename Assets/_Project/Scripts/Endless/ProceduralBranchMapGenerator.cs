using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Endless
{
    /// <summary>
    /// A single procedurally generated branch route from its Spawn cell to the shared Base cell.
    /// </summary>
    public sealed class ProceduralBranchRoute
    {
        public int BranchIndex { get; }
        public Vector2Int SpawnCell { get; }
        public IReadOnlyList<Vector2Int> PathCells { get; }

        public ProceduralBranchRoute(int branchIndex, Vector2Int spawnCell, List<Vector2Int> pathCells)
        {
            BranchIndex = branchIndex;
            SpawnCell = spawnCell;
            PathCells = pathCells ?? new List<Vector2Int>();
        }
    }

    /// <summary>
    /// Complete constrained procedural branching map layout with validation metadata.
    /// </summary>
    public sealed class ProceduralBranchMapLayout
    {
        public int Width { get; }
        public int Height { get; }
        public Vector2Int BaseCell { get; }
        public int BranchCount => Branches.Count;
        public IReadOnlyList<ProceduralBranchRoute> Branches { get; }
        public IReadOnlyCollection<Vector2Int> AllPathCells { get; }
        public bool IsValid { get; }
        public IReadOnlyList<string> ValidationErrors { get; }

        public ProceduralBranchMapLayout(
            int width,
            int height,
            Vector2Int baseCell,
            List<ProceduralBranchRoute> branches,
            HashSet<Vector2Int> allPathCells,
            bool isValid,
            List<string> validationErrors)
        {
            Width = width;
            Height = height;
            BaseCell = baseCell;
            Branches = branches ?? new List<ProceduralBranchRoute>();
            AllPathCells = allPathCells ?? new HashSet<Vector2Int>();
            IsValid = isValid;
            ValidationErrors = validationErrors ?? new List<string>();
        }
    }

    /// <summary>
    /// Constrained procedural branching map generator for Endless modes.
    /// - Supports varied branch counts (1, 2, 3, or 4 branches — NOT forced to 3 lanes).
    /// - Scales branch count naturally across Endless wave progression while respecting grid bounds.
    /// - Uses constrained BFS/shortest-path routing to guarantee connected orthogonal Spawn -> Base paths
    ///   with zero illegal overlaps against Base, other Spawns, blocked cells, or existing towers.
    /// </summary>
    public static class ProceduralBranchMapGenerator
    {
        private static readonly Vector2Int[] CardinalDirs =
        {
            new Vector2Int(1, 0),
            new Vector2Int(-1, 0),
            new Vector2Int(0, 1),
            new Vector2Int(0, -1)
        };

        /// <summary>
        /// Computes a sensible maximum branch count for the given grid dimensions.
        /// </summary>
        public static int ComputeMaxBranchesForGrid(int width, int height, int configMaxBranches = 4)
        {
            int bySize = Mathf.Clamp(Mathf.Min(width, height) / 4, 1, 4);
            return Mathf.Clamp(bySize, 1, Mathf.Clamp(configMaxBranches, 1, 4));
        }

        /// <summary>
        /// Selects a varied branch count appropriate for an Endless wave (not forced to 3 lanes):
        /// Early waves use 1–2 branches; mid waves 2–3; high Endless waves scale up to 2–4 branches.
        /// </summary>
        public static int ChooseBranchCountForWave(int waveNumber, int minBranches = 1, int maxBranches = 4, int? seed = null)
        {
            int safeMin = Mathf.Clamp(minBranches, 1, 4);
            int safeMax = Mathf.Clamp(maxBranches, safeMin, 4);
            System.Random rng = seed.HasValue ? new System.Random(seed.Value) : new System.Random();

            int low, high;
            if (waveNumber <= 3)
            {
                low = safeMin;
                high = Mathf.Min(safeMax, 2);
            }
            else if (waveNumber <= 7)
            {
                low = Mathf.Clamp(2, safeMin, safeMax);
                high = Mathf.Min(safeMax, 3);
            }
            else
            {
                low = Mathf.Clamp(2, safeMin, safeMax);
                high = safeMax;
            }

            return rng.Next(low, high + 1);
        }

        /// <summary>
        /// Generates a constrained procedural branching map layout and validates every playability invariant.
        /// </summary>
        public static ProceduralBranchMapLayout Generate(
            int width,
            int height,
            int requestedBranchCount,
            HashSet<Vector2Int> existingTowerCells = null,
            HashSet<Vector2Int> blockedCells = null,
            int? seed = null)
        {
            int safeW = Mathf.Max(8, width);
            int safeH = Mathf.Max(8, height);
            int maxAllowedBranches = ComputeMaxBranchesForGrid(safeW, safeH, 4);
            int branchCount = Mathf.Clamp(requestedBranchCount, 1, maxAllowedBranches);

            System.Random rng = seed.HasValue ? new System.Random(seed.Value) : new System.Random();
            HashSet<Vector2Int> forbidden = new HashSet<Vector2Int>();
            if (existingTowerCells != null) foreach (var c in existingTowerCells) forbidden.Add(c);
            if (blockedCells != null) foreach (var c in blockedCells) forbidden.Add(c);

            // Pick a valid Base cell on the right side (keeping 1-cell border margin and avoiding forbidden cells)
            Vector2Int baseCell = FindValidCellNear(safeW - 2, safeH / 2, safeW, safeH, forbidden);

            // Pick distinct Spawn cells spread across the left/top/bottom edges with minimum distance from Base
            List<Vector2Int> spawnCells = SelectDistinctSpawns(branchCount, safeW, safeH, baseCell, forbidden, rng);

            var branches = new List<ProceduralBranchRoute>(branchCount);
            var allPathCells = new HashSet<Vector2Int>();

            for (int b = 0; b < spawnCells.Count; b++)
            {
                Vector2Int spawn = spawnCells[b];

                // Forbid other spawns so branches don't illegally run through another branch's spawn cell
                HashSet<Vector2Int> branchObstacles = new HashSet<Vector2Int>(forbidden);
                for (int other = 0; other < spawnCells.Count; other++)
                {
                    if (other != b) branchObstacles.Add(spawnCells[other]);
                }

                // Route through an optional varied mid-waypoint (while falling back cleanly to direct BFS if constrained)
                List<Vector2Int> path = FindConnectedPath(spawn, baseCell, safeW, safeH, branchObstacles, b, branchCount, rng);
                if (path != null && path.Count >= 2)
                {
                    branches.Add(new ProceduralBranchRoute(b, spawn, path));
                    for (int i = 0; i < path.Count; i++)
                    {
                        allPathCells.Add(path[i]);
                    }
                }
            }

            List<string> errors = ValidateLayout(safeW, safeH, baseCell, branches, existingTowerCells, blockedCells);
            return new ProceduralBranchMapLayout(
                safeW,
                safeH,
                baseCell,
                branches,
                allPathCells,
                errors.Count == 0 && branches.Count == branchCount,
                errors);
        }

        public static List<string> ValidateLayout(
            int width,
            int height,
            Vector2Int baseCell,
            IReadOnlyList<ProceduralBranchRoute> branches,
            HashSet<Vector2Int> existingTowerCells = null,
            HashSet<Vector2Int> blockedCells = null)
        {
            var errors = new List<string>();

            if (baseCell.x < 0 || baseCell.x >= width || baseCell.y < 0 || baseCell.y >= height)
            {
                errors.Add($"Base cell {baseCell} is outside grid bounds ({width}x{height}).");
            }

            if (branches == null || branches.Count == 0)
            {
                errors.Add("Layout contains 0 branches.");
                return errors;
            }

            var seenSpawns = new HashSet<Vector2Int>();
            for (int b = 0; b < branches.Count; b++)
            {
                var br = branches[b];
                if (!seenSpawns.Add(br.SpawnCell))
                {
                    errors.Add($"Duplicate spawn cell {br.SpawnCell} on branch {b}.");
                }
                if (br.SpawnCell == baseCell)
                {
                    errors.Add($"Branch {b} spawn overlaps Base cell {baseCell}.");
                }
                if (br.PathCells == null || br.PathCells.Count < 2)
                {
                    errors.Add($"Branch {b} has fewer than 2 path cells.");
                    continue;
                }
                if (br.PathCells[0] != br.SpawnCell)
                {
                    errors.Add($"Branch {b} does not start at its SpawnCell {br.SpawnCell}.");
                }
                if (br.PathCells[br.PathCells.Count - 1] != baseCell)
                {
                    errors.Add($"Branch {b} does not terminate at BaseCell {baseCell}.");
                }

                for (int i = 0; i < br.PathCells.Count; i++)
                {
                    Vector2Int c = br.PathCells[i];
                    if (c.x < 0 || c.x >= width || c.y < 0 || c.y >= height)
                    {
                        errors.Add($"Branch {b} cell {c} is out of bounds.");
                    }
                    if (existingTowerCells != null && existingTowerCells.Contains(c))
                    {
                        errors.Add($"Branch {b} cell {c} illegally overlaps an existing tower.");
                    }
                    if (blockedCells != null && blockedCells.Contains(c))
                    {
                        errors.Add($"Branch {b} cell {c} illegally overlaps a blocked cell.");
                    }
                    if (i > 0)
                    {
                        int manhattan = Mathf.Abs(c.x - br.PathCells[i - 1].x) + Mathf.Abs(c.y - br.PathCells[i - 1].y);
                        if (manhattan != 1)
                        {
                            errors.Add($"Branch {b} has disconnected jump from {br.PathCells[i - 1]} to {c}.");
                        }
                    }
                }
            }

            return errors;
        }

        private static Vector2Int FindValidCellNear(int prefX, int prefY, int w, int h, HashSet<Vector2Int> forbidden)
        {
            Vector2Int pref = new Vector2Int(Mathf.Clamp(prefX, 1, w - 2), Mathf.Clamp(prefY, 1, h - 2));
            if (!forbidden.Contains(pref)) return pref;

            for (int r = 1; r < Mathf.Max(w, h); r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        Vector2Int cand = new Vector2Int(pref.x + dx, pref.y + dy);
                        if (cand.x >= 1 && cand.x <= w - 2 && cand.y >= 1 && cand.y <= h - 2 && !forbidden.Contains(cand))
                        {
                            return cand;
                        }
                    }
                }
            }
            return pref;
        }

        private static List<Vector2Int> SelectDistinctSpawns(
            int branchCount,
            int w,
            int h,
            Vector2Int baseCell,
            HashSet<Vector2Int> forbidden,
            System.Random rng)
        {
            var spawns = new List<Vector2Int>(branchCount);
            var used = new HashSet<Vector2Int>(forbidden) { baseCell };

            for (int b = 0; b < branchCount; b++)
            {
                float t = branchCount == 1 ? 0.5f : (float)b / (branchCount - 1);
                int prefY = Mathf.Clamp(Mathf.RoundToInt(1 + t * (h - 3)), 1, h - 2);
                int prefX = (b % 2 == 0) ? 1 : Mathf.Clamp(1 + rng.Next(0, 3), 1, Mathf.Max(1, w / 3));

                Vector2Int chosen = FindValidCellNear(prefX, prefY, w, h, used);
                spawns.Add(chosen);
                used.Add(chosen);
            }

            return spawns;
        }

        private static List<Vector2Int> FindConnectedPath(
            Vector2Int start,
            Vector2Int goal,
            int w,
            int h,
            HashSet<Vector2Int> obstacles,
            int branchIndex,
            int totalBranches,
            System.Random rng)
        {
            // Try a varied mid-waypoint first for interesting branch bends; fall back to direct BFS if blocked
            int midX = Mathf.Clamp((start.x + goal.x) / 2 + rng.Next(-2, 3), 2, w - 3);
            int bandY = totalBranches == 1
                ? Mathf.Clamp(h / 2 + rng.Next(-2, 3), 2, h - 3)
                : Mathf.Clamp(Mathf.RoundToInt(2 + ((float)branchIndex / Mathf.Max(1, totalBranches - 1)) * (h - 5)), 2, h - 3);
            Vector2Int mid = new Vector2Int(midX, bandY);

            if (!obstacles.Contains(mid) && mid != start && mid != goal)
            {
                List<Vector2Int> leg1 = RunBfs(start, mid, w, h, obstacles);
                List<Vector2Int> leg2 = leg1 != null ? RunBfs(mid, goal, w, h, obstacles) : null;
                if (leg1 != null && leg2 != null)
                {
                    var combined = new List<Vector2Int>(leg1.Count + leg2.Count - 1);
                    combined.AddRange(leg1);
                    for (int i = 1; i < leg2.Count; i++) combined.Add(leg2[i]);
                    return combined;
                }
            }

            return RunBfs(start, goal, w, h, obstacles);
        }

        private static List<Vector2Int> RunBfs(Vector2Int start, Vector2Int goal, int w, int h, HashSet<Vector2Int> obstacles)
        {
            var queue = new Queue<Vector2Int>();
            var cameFrom = new Dictionary<Vector2Int, Vector2Int>();
            queue.Enqueue(start);
            cameFrom[start] = start;

            while (queue.Count > 0)
            {
                Vector2Int cur = queue.Dequeue();
                if (cur == goal) break;

                for (int d = 0; d < CardinalDirs.Length; d++)
                {
                    Vector2Int next = cur + CardinalDirs[d];
                    if (next.x < 0 || next.x >= w || next.y < 0 || next.y >= h) continue;
                    if (cameFrom.ContainsKey(next)) continue;
                    if (next != goal && obstacles.Contains(next)) continue;

                    cameFrom[next] = cur;
                    queue.Enqueue(next);
                }
            }

            if (!cameFrom.ContainsKey(goal)) return null;

            var path = new List<Vector2Int>();
            Vector2Int step = goal;
            while (step != start)
            {
                path.Add(step);
                step = cameFrom[step];
            }
            path.Add(start);
            path.Reverse();
            return path;
        }
    }
}
