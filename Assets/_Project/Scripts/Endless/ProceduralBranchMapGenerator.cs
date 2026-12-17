using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Endless
{
    /// <summary>
    /// A single procedurally generated branch route from its Spawn cell to the shared Base cell,
    /// cleanly separated into its independent prefix cells and its intentional merge junction index.
    /// </summary>
    public sealed class ProceduralBranchRoute
    {
        public int BranchIndex { get; }
        public Vector2Int SpawnCell { get; }
        public IReadOnlyList<Vector2Int> PathCells { get; }
        public IReadOnlyList<Vector2Int> PrefixCells { get; }
        public Vector2Int MergeCell { get; }

        public ProceduralBranchRoute(
            int branchIndex,
            Vector2Int spawnCell,
            List<Vector2Int> pathCells,
            List<Vector2Int> prefixCells = null,
            Vector2Int? mergeCell = null)
        {
            BranchIndex = branchIndex;
            SpawnCell = spawnCell;
            PathCells = pathCells ?? new List<Vector2Int>();
            PrefixCells = prefixCells ?? PathCells;
            MergeCell = mergeCell ?? (PathCells.Count > 0 ? PathCells[PathCells.Count - 1] : spawnCell);
        }
    }

    /// <summary>
    /// Complete constrained procedural branching map layout with explicit intentional merge metadata
    /// and strict Base-endpoint & separate-branch clearance validation.
    /// </summary>
    public sealed class ProceduralBranchMapLayout
    {
        public int Width { get; }
        public int Height { get; }
        public Vector2Int BaseCell { get; }
        public Vector2Int BaseEntryCell { get; }
        public IReadOnlyList<Vector2Int> MergeCells { get; }
        public IReadOnlyList<Vector2Int> SharedTrunkCells { get; }
        public int BranchCount => Branches.Count;
        public IReadOnlyList<ProceduralBranchRoute> Branches { get; }
        public IReadOnlyCollection<Vector2Int> AllPathCells { get; }
        public int AppliedBranchClearanceCells { get; }
        public int MinBranchPathLengthTiles { get; }
        public int MaxBranchPathLengthTiles { get; }
        public bool IsValid { get; }
        public IReadOnlyList<string> ValidationErrors { get; }

        public ProceduralBranchMapLayout(
            int width,
            int height,
            Vector2Int baseCell,
            List<ProceduralBranchRoute> branches,
            HashSet<Vector2Int> allPathCells,
            bool isValid,
            List<string> validationErrors,
            Vector2Int? baseEntryCell = null,
            List<Vector2Int> mergeCells = null,
            List<Vector2Int> sharedTrunkCells = null,
            int appliedBranchClearanceCells = 2)
        {
            Width = width;
            Height = height;
            BaseCell = baseCell;
            BaseEntryCell = baseEntryCell ?? baseCell;
            MergeCells = mergeCells ?? new List<Vector2Int>();
            SharedTrunkCells = sharedTrunkCells ?? new List<Vector2Int>();
            Branches = branches ?? new List<ProceduralBranchRoute>();
            AllPathCells = allPathCells ?? new HashSet<Vector2Int>();
            AppliedBranchClearanceCells = appliedBranchClearanceCells;
            int minLen = int.MaxValue;
            int maxLen = 0;
            for (int i = 0; i < Branches.Count; i++)
            {
                int len = Branches[i]?.PathCells != null ? Branches[i].PathCells.Count : 0;
                if (len < minLen) minLen = len;
                if (len > maxLen) maxLen = len;
            }
            MinBranchPathLengthTiles = Branches.Count > 0 ? minLen : 0;
            MaxBranchPathLengthTiles = maxLen;
            IsValid = isValid;
            ValidationErrors = validationErrors ?? new List<string>();
        }
    }

    /// <summary>
    /// Constrained procedural branching map generator for Endless modes.
    /// Enforces two strict spatial invariants:
    /// 1. Base Terminal Separation: BaseCell sits strictly at the terminal end of a dedicated approach trunk
    ///    (BaseEntryCell -> BaseCell). No intermediate path segment may enter, cut through, or hug adjacent to BaseCell.
    /// 2. Minimum Path-to-Path Clearance (>= 2 grid cells): Separate branches maintain a minimum clearance halo
    ///    from one another and from the shared trunk everywhere EXCEPT at explicit intentional merge junctions.
    /// </summary>
    public static class ProceduralBranchMapGenerator
    {
        /// <summary>
        /// Minimum empty grid cells between separate non-merging paths (2 empty cells = center-to-center Chebyshev distance >= 3).
        /// </summary>
        public const int MinSeparateBranchClearanceCells = 2;

        /// <summary>
        /// Minimum protective Chebyshev radius around BaseCell forbidden to all non-terminal path segments.
        /// </summary>
        public const int BaseTerminalProtectionRadius = 2;

        /// <summary>
        /// Minimum walkable grid tile length from Spawn to Base enforced for Endless Mode arenas.
        /// </summary>
        public const int DefaultMinPathLengthTiles = 25;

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
        /// Selects a varied branch count appropriate for an Endless wave:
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
        /// Generates a constrained procedural branching map layout from scratch enforcing:
        /// - Terminal Base endpoint separation (never mid-path, never hugged by non-terminal segments)
        /// - Minimum >= 2 grid-cell clearance between separate branches (allowing only intentional merge junctions)
        /// - Connected orthogonal non-self-intersecting routes.
        /// </summary>
        public static ProceduralBranchMapLayout Generate(
            int width,
            int height,
            int requestedBranchCount,
            HashSet<Vector2Int> existingTowerCells = null,
            HashSet<Vector2Int> blockedCells = null,
            int? seed = null,
            int minPathLengthTiles = DefaultMinPathLengthTiles)
        {
            int safeW = Mathf.Max(10, width);
            int safeH = Mathf.Max(10, height);
            int maxAllowedBranches = ComputeMaxBranchesForGrid(safeW, safeH, 4);
            int branchCount = Mathf.Clamp(requestedBranchCount, 1, maxAllowedBranches);
            int targetMinPathTiles = Mathf.Max(0, minPathLengthTiles);

            System.Random rng = seed.HasValue ? new System.Random(seed.Value) : new System.Random();
            HashSet<Vector2Int> baseForbidden = new HashSet<Vector2Int>();
            if (existingTowerCells != null) foreach (var c in existingTowerCells) baseForbidden.Add(c);
            if (blockedCells != null) foreach (var c in blockedCells) baseForbidden.Add(c);

            // 1. Randomize Base anchor edge (0=Right, 1=Left, 2=Top, 3=Bottom) & inward approach direction.
            //    When minPathLengthTiles >= 25 on wide arenas (e.g. 30x20), weight long-axis edges higher so routes hit >= 25 tiles cleanly.
            int baseEdge;
            if (targetMinPathTiles >= 22 && safeW >= safeH + 6)
            {
                int roll = rng.Next(0, 10);
                baseEdge = roll < 4 ? 0 : (roll < 8 ? 1 : (roll == 8 ? 2 : 3));
            }
            else if (targetMinPathTiles >= 22 && safeH >= safeW + 6)
            {
                int roll = rng.Next(0, 10);
                baseEdge = roll < 4 ? 2 : (roll < 8 ? 3 : (roll == 8 ? 0 : 1));
            }
            else
            {
                baseEdge = rng.Next(0, 4);
            }
            Vector2Int inwardDir;
            Vector2Int perpDir;
            Vector2Int prefBase;

            switch (baseEdge)
            {
                case 1: // Base on Left edge -> inward Right
                    inwardDir = new Vector2Int(1, 0);
                    perpDir = new Vector2Int(0, 1);
                    prefBase = new Vector2Int(1, Mathf.Clamp(safeH / 2 + rng.Next(-2, 3), 3, safeH - 4));
                    break;
                case 2: // Base on Top edge -> inward Down
                    inwardDir = new Vector2Int(0, -1);
                    perpDir = new Vector2Int(1, 0);
                    prefBase = new Vector2Int(Mathf.Clamp(safeW / 2 + rng.Next(-3, 4), 3, safeW - 4), safeH - 2);
                    break;
                case 3: // Base on Bottom edge -> inward Up
                    inwardDir = new Vector2Int(0, 1);
                    perpDir = new Vector2Int(1, 0);
                    prefBase = new Vector2Int(Mathf.Clamp(safeW / 2 + rng.Next(-3, 4), 3, safeW - 4), 1);
                    break;
                default: // Base on Right edge -> inward Left
                    inwardDir = new Vector2Int(-1, 0);
                    perpDir = new Vector2Int(0, 1);
                    prefBase = new Vector2Int(safeW - 2, Mathf.Clamp(safeH / 2 + rng.Next(-2, 3), 3, safeH - 4));
                    break;
            }

            Vector2Int baseCell = FindValidCellNear(prefBase.x, prefBase.y, safeW, safeH, baseForbidden);
            Vector2Int baseEntryCell = ClampInterior(baseCell + inwardDir, safeW, safeH);

            // 2. Build dedicated terminal shared trunk leading exclusively into BaseEntryCell -> BaseCell
            //    Primary intentional merge junction sits 3 cells inward from BaseCell (strictly outside Base halo).
            //    When branchCount == 4, add a secondary upstream merge junction 3 cells further inward so all 4
            //    branches enter cleanly via distinct cardinal sides with zero crowding.
            int axisSpan = inwardDir.x != 0 ? safeW : safeH;
            int trunk1Len = Mathf.Clamp(3, 2, Mathf.Max(2, axisSpan / 4));
            Vector2Int mergeCell1 = ClampInterior(baseCell + inwardDir * trunk1Len, safeW, safeH);

            bool useSecondaryMerge = branchCount >= 4 && axisSpan >= 14;
            int trunk2Len = useSecondaryMerge ? Mathf.Min(trunk1Len + 3, axisSpan - 5) : trunk1Len;
            Vector2Int mergeCell2 = useSecondaryMerge
                ? ClampInterior(baseCell + inwardDir * trunk2Len, safeW, safeH)
                : mergeCell1;

            // Ordered shared trunk from furthest merge junction -> ... -> mergeCell1 -> ... -> baseEntryCell -> baseCell
            var sharedTrunkCells = new List<Vector2Int>();
            var sharedTrunkSet = new HashSet<Vector2Int>();
            Vector2Int walk = mergeCell2;
            Vector2Int stepToBase = -inwardDir;
            int trunkGuard = 0;
            while (walk != baseCell && trunkGuard++ < axisSpan + 2)
            {
                if (!baseForbidden.Contains(walk))
                {
                    sharedTrunkCells.Add(walk);
                    sharedTrunkSet.Add(walk);
                }
                walk += stepToBase;
            }
            sharedTrunkCells.Add(baseCell);
            sharedTrunkSet.Add(baseCell);

            // Ensure baseEntryCell is the exact predecessor of baseCell on the trunk
            if (sharedTrunkCells.Count >= 2)
            {
                baseEntryCell = sharedTrunkCells[sharedTrunkCells.Count - 2];
            }

            var mergeCells = new List<Vector2Int> { mergeCell1 };
            if (useSecondaryMerge && mergeCell2 != mergeCell1) mergeCells.Add(mergeCell2);

            // 3. Assign each branch an explicit intentional merge junction + distinct cardinal entry side
            var branchJunctions = new Vector2Int[branchCount];
            var branchEntryDirs = new Vector2Int[branchCount];
            if (branchCount == 1)
            {
                branchJunctions[0] = mergeCell1;
                branchEntryDirs[0] = inwardDir;
            }
            else if (branchCount == 2)
            {
                branchJunctions[0] = mergeCell1; branchEntryDirs[0] = perpDir;
                branchJunctions[1] = mergeCell1; branchEntryDirs[1] = -perpDir;
            }
            else if (branchCount == 3)
            {
                branchJunctions[0] = mergeCell1; branchEntryDirs[0] = perpDir;
                branchJunctions[1] = mergeCell1; branchEntryDirs[1] = inwardDir;
                branchJunctions[2] = mergeCell1; branchEntryDirs[2] = -perpDir;
            }
            else // 4 branches: outer flanks merge at mergeCell1, inner flanks merge upstream at mergeCell2 (zero lane crossings!)
            {
                branchJunctions[0] = mergeCell1; branchEntryDirs[0] = perpDir;
                branchJunctions[1] = mergeCell2; branchEntryDirs[1] = perpDir;
                branchJunctions[2] = mergeCell2; branchEntryDirs[2] = useSecondaryMerge ? -perpDir : inwardDir;
                branchJunctions[3] = mergeCell1; branchEntryDirs[3] = -perpDir;
            }

            // 4. Select well-separated distinct Spawn cells (minimum >= 3 cells apart, away from Base & trunk)
            List<Vector2Int> spawnCells = SelectWellSeparatedSpawns(
                branchCount, safeW, safeH, baseCell, baseEdge, inwardDir, perpDir, baseForbidden, sharedTrunkSet, rng);

            // 5. Route each branch prefix with STRICT >= 2-cell clearance from other branches, trunk, and Base halo!
            var branches = new List<ProceduralBranchRoute>(branchCount);
            var allPathCells = new HashSet<Vector2Int>(sharedTrunkSet);
            var committedPrefixCells = new HashSet<Vector2Int>();
            int minAchievedClearance = MinSeparateBranchClearanceCells;

            for (int b = 0; b < spawnCells.Count; b++)
            {
                Vector2Int spawn = spawnCells[b];
                Vector2Int junction = branchJunctions[b];
                Vector2Int entryDir = branchEntryDirs[b];

                // Build a clean 2-cell intentional approach funnel into the junction so merging lanes converge cleanly at 90 deg
                Vector2Int funnel1 = ClampInterior(junction + entryDir, safeW, safeH);
                Vector2Int funnel2 = ClampInterior(junction + entryDir * 2, safeW, safeH);
                bool canUseFunnel2 = IsInsidePlayableMargin(funnel2, safeW, safeH)
                    && funnel2 != spawn
                    && funnel2 != funnel1
                    && !baseForbidden.Contains(funnel2)
                    && !sharedTrunkSet.Contains(funnel2)
                    && !committedPrefixCells.Contains(funnel2)
                    && !IsWithinChebyshev(funnel2, baseCell, BaseTerminalProtectionRadius);

                Vector2Int prefixTarget = canUseFunnel2 ? funnel2 : funnel1;
                // Only reopen prefixTarget (keep junction & funnel1 blocked during BFS so the prefix enters cleanly from outside!)
                var allowedMergeZone = new HashSet<Vector2Int> { prefixTarget };

                List<Vector2Int> prefixToTarget = null;
                int usedClearance = MinSeparateBranchClearanceCells;

                // Compute how many prefix tiles are needed so the complete Spawn -> Base route meets targetMinPathTiles (>= 25 tiles)
                int trunkIdxPreview = sharedTrunkCells.IndexOf(junction);
                int trunkTailCount = trunkIdxPreview >= 0 ? (sharedTrunkCells.Count - trunkIdxPreview - 1) : 3;
                int funnelExtra = canUseFunnel2 ? 2 : 1;
                int minPrefixTiles = targetMinPathTiles > 0
                    ? Mathf.Max(4, targetMinPathTiles - trunkTailCount - funnelExtra)
                    : 0;

                // Try strict clearance = 2 cells (2 empty cells between separate paths) first; degrade to 1 only if grid is ultra-tight
                for (int clearance = MinSeparateBranchClearanceCells; clearance >= 1; clearance--)
                {
                    HashSet<Vector2Int> obstacles = BuildBranchRoutingObstacles(
                        safeW, safeH, baseCell, baseForbidden, sharedTrunkSet, committedPrefixCells,
                        spawnCells, b, spawn, prefixTarget, allowedMergeZone, clearance);

                    prefixToTarget = FindCleanNonClumpingPath(
                        spawn, prefixTarget, safeW, safeH, obstacles, b, branchCount, inwardDir, perpDir, clearance, minPrefixTiles, rng);

                    if (prefixToTarget != null && prefixToTarget.Count >= 2)
                    {
                        usedClearance = clearance;
                        break;
                    }
                }

                // Final safety fallback (clearance 0 against other branches, still strictly respecting Base terminal halo!)
                if (prefixToTarget == null || prefixToTarget.Count < 2)
                {
                    usedClearance = 0;
                    HashSet<Vector2Int> minObstacles = BuildBranchRoutingObstacles(
                        safeW, safeH, baseCell, baseForbidden, sharedTrunkSet, committedPrefixCells,
                        spawnCells, b, spawn, prefixTarget, allowedMergeZone, clearanceRadius: 0);
                    prefixToTarget = RunBfs(spawn, prefixTarget, safeW, safeH, minObstacles);
                }

                if (usedClearance < minAchievedClearance) minAchievedClearance = usedClearance;

                if (prefixToTarget != null && prefixToTarget.Count >= 1)
                {
                    // Assemble Prefix: spawn -> ... -> funnel2 -> funnel1 -> junction
                    var prefixFull = new List<Vector2Int>(prefixToTarget.Count + 2);
                    prefixFull.AddRange(prefixToTarget);
                    if (canUseFunnel2 && prefixFull[prefixFull.Count - 1] != funnel1) prefixFull.Add(funnel1);
                    if (prefixFull[prefixFull.Count - 1] != junction) prefixFull.Add(junction);

                    // Assemble Complete Route: prefixFull + shared trunk tail (junction -> ... -> baseEntryCell -> baseCell)
                    var fullRoute = new List<Vector2Int>(prefixFull.Count + sharedTrunkCells.Count);
                    fullRoute.AddRange(prefixFull);
                    int trunkIdx = sharedTrunkCells.IndexOf(junction);
                    if (trunkIdx >= 0)
                    {
                        for (int t = trunkIdx + 1; t < sharedTrunkCells.Count; t++)
                        {
                            fullRoute.Add(sharedTrunkCells[t]);
                        }
                    }
                    else
                    {
                        // Safety fallback if junction wasn't found in trunk list
                        var tail = RunBfs(junction, baseCell, safeW, safeH, baseForbidden);
                        if (tail != null)
                        {
                            for (int t = 1; t < tail.Count; t++) fullRoute.Add(tail[t]);
                        }
                    }

                    branches.Add(new ProceduralBranchRoute(b, spawn, fullRoute, prefixFull, junction));

                    // Commit prefix cells (excluding the intentional merge cell) so subsequent branches stay >= 2 cells away
                    for (int i = 0; i < prefixFull.Count - 1; i++)
                    {
                        committedPrefixCells.Add(prefixFull[i]);
                    }
                    for (int i = 0; i < fullRoute.Count; i++)
                    {
                        allPathCells.Add(fullRoute[i]);
                    }
                }
            }

            List<string> errors = ValidateLayout(
                safeW, safeH, baseCell, branches, existingTowerCells, blockedCells, sharedTrunkSet, mergeCells);

            return new ProceduralBranchMapLayout(
                safeW,
                safeH,
                baseCell,
                branches,
                allPathCells,
                errors.Count == 0 && branches.Count == branchCount,
                errors,
                baseEntryCell,
                mergeCells,
                sharedTrunkCells,
                minAchievedClearance);
        }

        /// <summary>
        /// Compresses a cell-by-cell orthogonal path into its exact corner waypoints
        /// (Start, every 90-degree turn, and End) so ArenaPathSegment has zero redundant collinear points.
        /// </summary>
        public static List<Vector2Int> CompressToCornerWaypoints(IReadOnlyList<Vector2Int> pathCells)
        {
            var corners = new List<Vector2Int>();
            if (pathCells == null || pathCells.Count == 0) return corners;
            corners.Add(pathCells[0]);
            if (pathCells.Count == 1) return corners;

            Vector2Int prevDir = pathCells[1] - pathCells[0];
            for (int i = 1; i < pathCells.Count - 1; i++)
            {
                Vector2Int nextDir = pathCells[i + 1] - pathCells[i];
                if (nextDir != prevDir)
                {
                    corners.Add(pathCells[i]);
                    prevDir = nextDir;
                }
            }
            corners.Add(pathCells[pathCells.Count - 1]);
            return corners;
        }

        public static List<string> ValidateLayout(
            int width,
            int height,
            Vector2Int baseCell,
            IReadOnlyList<ProceduralBranchRoute> branches,
            HashSet<Vector2Int> existingTowerCells = null,
            HashSet<Vector2Int> blockedCells = null,
            HashSet<Vector2Int> sharedTrunkSet = null,
            List<Vector2Int> mergeCells = null)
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
                    errors.Add($"Duplicate spawn cell {br.SpawnCell} on branch {b}.");
                if (br.SpawnCell == baseCell)
                    errors.Add($"Branch {b} spawn overlaps Base cell {baseCell}.");
                if (br.PathCells == null || br.PathCells.Count < 2)
                {
                    errors.Add($"Branch {b} has fewer than 2 path cells.");
                    continue;
                }
                if (br.PathCells[0] != br.SpawnCell)
                    errors.Add($"Branch {b} does not start at its SpawnCell {br.SpawnCell}.");
                if (br.PathCells[br.PathCells.Count - 1] != baseCell)
                    errors.Add($"Branch {b} does not terminate at BaseCell {baseCell}.");

                var seenInBranch = new HashSet<Vector2Int>();
                for (int i = 0; i < br.PathCells.Count; i++)
                {
                    Vector2Int c = br.PathCells[i];
                    if (c.x < 0 || c.x >= width || c.y < 0 || c.y >= height)
                        errors.Add($"Branch {b} cell {c} is out of bounds.");
                    if (!seenInBranch.Add(c))
                        errors.Add($"Branch {b} self-intersects at cell {c}.");

                    // STRICT INVARIANT 1: BaseCell must NEVER appear mid-path, and non-terminal cells must NOT hug adjacent to BaseCell!
                    if (i < br.PathCells.Count - 1 && c == baseCell)
                        errors.Add($"Branch {b} passes through BaseCell {baseCell} mid-path at index {i}.");
                    if (i <= br.PathCells.Count - 3 && IsWithinChebyshev(c, baseCell, 1))
                        errors.Add($"Branch {b} crowds adjacent to BaseCell {baseCell} at non-terminal index {i} ({c}).");

                    if (existingTowerCells != null && existingTowerCells.Contains(c))
                        errors.Add($"Branch {b} overlaps existing tower at {c}.");
                    if (blockedCells != null && blockedCells.Contains(c))
                        errors.Add($"Branch {b} overlaps blocked cell at {c}.");

                    if (i > 0)
                    {
                        int manhattan = Mathf.Abs(c.x - br.PathCells[i - 1].x) + Mathf.Abs(c.y - br.PathCells[i - 1].y);
                        if (manhattan != 1)
                            errors.Add($"Branch {b} has disconnected jump from {br.PathCells[i - 1]} to {c}.");
                    }
                }
            }

            // STRICT INVARIANT 2: Verify separate branch prefixes do NOT accidentally collide/clump outside intentional merge junctions!
            var mergeZoneCells = new HashSet<Vector2Int>();
            if (mergeCells != null)
            {
                for (int m = 0; m < mergeCells.Count; m++)
                {
                    AddHalo(mergeZoneCells, mergeCells[m], 2, width, height);
                }
            }

            for (int a = 0; a < branches.Count; a++)
            {
                var prefA = branches[a].PrefixCells;
                if (prefA == null) continue;
                for (int b = a + 1; b < branches.Count; b++)
                {
                    var prefB = branches[b].PrefixCells;
                    if (prefB == null) continue;

                    for (int i = 0; i < prefA.Count - 1; i++)
                    {
                        Vector2Int ca = prefA[i];
                        if (mergeZoneCells.Contains(ca)) continue;
                        if (sharedTrunkSet != null && sharedTrunkSet.Contains(ca)) continue;

                        for (int j = 0; j < prefB.Count - 1; j++)
                        {
                            Vector2Int cb = prefB[j];
                            if (mergeZoneCells.Contains(cb)) continue;
                            if (sharedTrunkSet != null && sharedTrunkSet.Contains(cb)) continue;

                            int cheb = Mathf.Max(Mathf.Abs(ca.x - cb.x), Mathf.Abs(ca.y - cb.y));
                            if (cheb <= 1)
                            {
                                errors.Add($"Separate branches {a} ({ca}) and {b} ({cb}) overlap or clump adjacently outside an intentional merge junction.");
                                break;
                            }
                        }
                    }
                }
            }

            return errors;
        }

        private static HashSet<Vector2Int> BuildBranchRoutingObstacles(
            int w,
            int h,
            Vector2Int baseCell,
            HashSet<Vector2Int> baseForbidden,
            HashSet<Vector2Int> sharedTrunkSet,
            HashSet<Vector2Int> committedPrefixCells,
            List<Vector2Int> allSpawns,
            int currentBranchIdx,
            Vector2Int currentSpawn,
            Vector2Int prefixTarget,
            HashSet<Vector2Int> allowedMergeZone,
            int clearanceRadius)
        {
            var obs = new HashSet<Vector2Int>(baseForbidden);

            // 1. Protect Base terminal endpoint with strict halo so no non-terminal path ever passes near BaseCell
            AddHalo(obs, baseCell, BaseTerminalProtectionRadius, w, h);

            // 2. Forbid other spawns + their clearance halo
            for (int s = 0; s < allSpawns.Count; s++)
            {
                if (s == currentBranchIdx) continue;
                AddHalo(obs, allSpawns[s], Mathf.Max(1, clearanceRadius), w, h);
            }

            // 3. Forbid shared trunk + clearance halo (except inside this branch's explicit intentional merge zone)
            foreach (var tc in sharedTrunkSet)
            {
                AddHalo(obs, tc, clearanceRadius, w, h);
            }

            // 4. Forbid ALL previously committed separate branch prefix cells + clearance halo (>= 2 empty cells between lanes!)
            foreach (var pc in committedPrefixCells)
            {
                AddHalo(obs, pc, clearanceRadius, w, h);
            }

            // Re-open this branch's own spawn and its intentional merge approach target (never reopening BaseCell itself!)
            obs.Remove(currentSpawn);
            if (prefixTarget != baseCell) obs.Remove(prefixTarget);
            foreach (var mz in allowedMergeZone)
            {
                if (mz != baseCell && !IsWithinChebyshev(mz, baseCell, 1))
                    obs.Remove(mz);
            }

            return obs;
        }

        private static List<Vector2Int> FindCleanNonClumpingPath(
            Vector2Int start,
            Vector2Int goal,
            int w,
            int h,
            HashSet<Vector2Int> obstacles,
            int branchIndex,
            int totalBranches,
            Vector2Int inwardDir,
            Vector2Int perpDir,
            int clearanceRadius,
            int minPrefixTiles,
            System.Random rng)
        {
            List<Vector2Int> bestPath = null;
            int haloRadius = Mathf.Max(1, clearanceRadius);

            // Phase A: Try 2-waypoint S-curve / lateral-meander routes for 1-2 branch maps (full arena freedom)
            // For 3-4 branch maps, keep detours strictly inside each branch's own corridor band so earlier branches never wall off later branches!
            if (minPrefixTiles >= 14 && totalBranches <= 2)
            {
                for (int attempt = 0; attempt < 14; attempt++)
                {
                    int sideSign = ((attempt + branchIndex) % 2 == 0) ? 1 : -1;
                    float lateralSpan = (perpDir.x != 0 ? w : h) * (totalBranches == 1 ? 0.32f : 0.20f) + (float)rng.NextDouble() * (totalBranches == 1 ? 4f : 2f);
                    Vector2Int mid1Base = new Vector2Int(
                        Mathf.RoundToInt(Mathf.Lerp(start.x, goal.x, 0.30f + (float)rng.NextDouble() * 0.12f)),
                        Mathf.RoundToInt(Mathf.Lerp(start.y, goal.y, 0.30f + (float)rng.NextDouble() * 0.12f)));
                    Vector2Int mid2Base = new Vector2Int(
                        Mathf.RoundToInt(Mathf.Lerp(start.x, goal.x, 0.65f + (float)rng.NextDouble() * 0.12f)),
                        Mathf.RoundToInt(Mathf.Lerp(start.y, goal.y, 0.65f + (float)rng.NextDouble() * 0.12f)));

                    int off1 = Mathf.RoundToInt(lateralSpan) * sideSign;
                    int off2 = Mathf.RoundToInt(lateralSpan * (0.75f + (float)rng.NextDouble() * 0.35f)) * (-sideSign);
                    Vector2Int mid1 = new Vector2Int(
                        Mathf.Clamp(mid1Base.x + perpDir.x * off1 + rng.Next(-1, 2), 2, w - 3),
                        Mathf.Clamp(mid1Base.y + perpDir.y * off1 + rng.Next(-1, 2), 2, h - 3));
                    Vector2Int mid2 = new Vector2Int(
                        Mathf.Clamp(mid2Base.x + perpDir.x * off2 + rng.Next(-1, 2), 2, w - 3),
                        Mathf.Clamp(mid2Base.y + perpDir.y * off2 + rng.Next(-1, 2), 2, h - 3));

                    if (obstacles.Contains(mid1) || obstacles.Contains(mid2)) continue;
                    if (mid1 == start || mid1 == goal || mid2 == start || mid2 == goal || mid1 == mid2) continue;
                    if (Mathf.Abs(mid1.x - mid2.x) + Mathf.Abs(mid1.y - mid2.y) < 4) continue;

                    List<Vector2Int> leg1 = RunBfs(start, mid1, w, h, obstacles);
                    if (leg1 == null || leg1.Count < 3) continue;

                    var leg2Obs = new HashSet<Vector2Int>(obstacles);
                    for (int i = 0; i < leg1.Count - 2; i++) AddHalo(leg2Obs, leg1[i], haloRadius, w, h);
                    leg2Obs.Add(leg1[leg1.Count - 2]);
                    leg2Obs.Remove(mid1);
                    leg2Obs.Remove(mid2);

                    List<Vector2Int> leg2 = RunBfs(mid1, mid2, w, h, leg2Obs);
                    if (leg2 == null || leg2.Count < 3) continue;

                    var leg3Obs = new HashSet<Vector2Int>(leg2Obs);
                    for (int i = 0; i < leg2.Count - 2; i++) AddHalo(leg3Obs, leg2[i], haloRadius, w, h);
                    leg3Obs.Add(leg2[leg2.Count - 2]);
                    leg3Obs.Remove(mid2);
                    leg3Obs.Remove(goal);

                    List<Vector2Int> leg3 = RunBfs(mid2, goal, w, h, leg3Obs);
                    if (leg3 == null || leg3.Count < 2) continue;

                    var combined = new List<Vector2Int>(leg1.Count + leg2.Count + leg3.Count - 2);
                    combined.AddRange(leg1);
                    for (int i = 1; i < leg2.Count; i++) combined.Add(leg2[i]);
                    for (int i = 1; i < leg3.Count; i++) combined.Add(leg3[i]);

                    if (bestPath == null || combined.Count > bestPath.Count) bestPath = combined;
                    if (combined.Count >= minPrefixTiles) return combined;
                }
            }

            // Phase B: Corridor-safe 1-waypoint bends (keeps 3-4 branch lanes cleanly within their own sector!)
            int corridorJitter = totalBranches >= 3 ? 2 : 4;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                int lateralPush;
                if (totalBranches >= 3)
                {
                    // Stay close to this branch's spawn-to-goal corridor so we never block sibling branches
                    lateralPush = rng.Next(-corridorJitter, corridorJitter + 1);
                }
                else
                {
                    int sideSign = ((attempt + branchIndex) % 2 == 0) ? 1 : -1;
                    lateralPush = attempt < 6 ? Mathf.RoundToInt((perpDir.x != 0 ? w : h) * (0.24f + (float)rng.NextDouble() * 0.22f)) * sideSign : rng.Next(-3, 4);
                }

                float lerpT = totalBranches >= 3
                    ? (0.40f + (float)rng.NextDouble() * 0.25f)
                    : (0.32f + (float)rng.NextDouble() * 0.36f);
                // Anchor perpendicular coordinate closer to start's own flank on 3-4 branch maps so parallel lanes stay well separated!
                float perpLerpT = totalBranches >= 3 ? 0.15f : lerpT;
                int baseMidX = perpDir.x != 0
                    ? Mathf.RoundToInt(Mathf.Lerp(start.x, goal.x, perpLerpT))
                    : Mathf.RoundToInt(Mathf.Lerp(start.x, goal.x, lerpT));
                int baseMidY = perpDir.y != 0
                    ? Mathf.RoundToInt(Mathf.Lerp(start.y, goal.y, perpLerpT))
                    : Mathf.RoundToInt(Mathf.Lerp(start.y, goal.y, lerpT));

                int midX = Mathf.Clamp(baseMidX + perpDir.x * lateralPush + rng.Next(-1, 2), 2, w - 3);
                int midY = Mathf.Clamp(baseMidY + perpDir.y * lateralPush + rng.Next(-1, 2), 2, h - 3);
                Vector2Int mid = new Vector2Int(midX, midY);

                if (obstacles.Contains(mid) || mid == start || mid == goal) continue;
                if (Mathf.Abs(mid.x - start.x) + Mathf.Abs(mid.y - start.y) < 3) continue;
                if (Mathf.Abs(mid.x - goal.x) + Mathf.Abs(mid.y - goal.y) < 3) continue;

                List<Vector2Int> leg1 = RunBfs(start, mid, w, h, obstacles);
                if (leg1 == null || leg1.Count < 3) continue;

                var leg2Obs = new HashSet<Vector2Int>(obstacles);
                for (int i = 0; i < leg1.Count - 2; i++)
                {
                    AddHalo(leg2Obs, leg1[i], haloRadius, w, h);
                }
                leg2Obs.Add(leg1[leg1.Count - 2]);
                leg2Obs.Remove(mid);
                leg2Obs.Remove(goal);

                List<Vector2Int> leg2 = RunBfs(mid, goal, w, h, leg2Obs);
                if (leg2 != null && leg2.Count >= 2)
                {
                    var combined = new List<Vector2Int>(leg1.Count + leg2.Count - 1);
                    combined.AddRange(leg1);
                    for (int i = 1; i < leg2.Count; i++) combined.Add(leg2[i]);

                    if (bestPath == null || combined.Count > bestPath.Count) bestPath = combined;
                    if (minPrefixTiles <= 0 || combined.Count >= minPrefixTiles) return combined;
                }
            }

            if (bestPath != null && bestPath.Count >= 2) return bestPath;

            // Clean direct BFS fallback respecting all branch/Base/trunk clearance obstacles
            return RunBfs(start, goal, w, h, obstacles);
        }

        private static List<Vector2Int> SelectWellSeparatedSpawns(
            int branchCount,
            int w,
            int h,
            Vector2Int baseCell,
            int baseEdge,
            Vector2Int inwardDir,
            Vector2Int perpDir,
            HashSet<Vector2Int> forbidden,
            HashSet<Vector2Int> sharedTrunkSet,
            System.Random rng)
        {
            var spawns = new List<Vector2Int>(branchCount);
            var used = new HashSet<Vector2Int>(forbidden);
            AddHalo(used, baseCell, BaseTerminalProtectionRadius + 2, w, h);
            foreach (var tc in sharedTrunkSet) AddHalo(used, tc, 2, w, h);

            for (int b = 0; b < branchCount; b++)
            {
                float t = branchCount == 1 ? 0.5f : (float)b / (branchCount - 1);
                // Order branches across the opposite edge so top-sector branch routes to +perpDir and bottom-sector to -perpDir without crossing!
                // Note: branchEntryDirs for 2 branches has [0]=+perpDir, [1]=-perpDir, so t=1 -> +perp side for b=0 and t=0 -> -perp side for last branch.
                float sectorT = 1f - t;
                int prefX, prefY;
                if (baseEdge == 0) // Base Right -> Spawns on Left edge
                {
                    prefX = 1;
                    prefY = Mathf.Clamp(Mathf.RoundToInt(1 + sectorT * (h - 3)), 1, h - 2);
                }
                else if (baseEdge == 1) // Base Left -> Spawns on Right edge
                {
                    prefX = w - 2;
                    prefY = Mathf.Clamp(Mathf.RoundToInt(1 + sectorT * (h - 3)), 1, h - 2);
                }
                else if (baseEdge == 2) // Base Top -> Spawns on Bottom edge
                {
                    prefY = 1;
                    prefX = Mathf.Clamp(Mathf.RoundToInt(1 + sectorT * (w - 3)), 1, w - 2);
                }
                else // Base Bottom -> Spawns on Top edge
                {
                    prefY = h - 2;
                    prefX = Mathf.Clamp(Mathf.RoundToInt(1 + sectorT * (w - 3)), 1, w - 2);
                }

                Vector2Int chosen = FindValidCellNear(prefX, prefY, w, h, used);
                spawns.Add(chosen);
                // Keep >= 3-cell separation between distinct spawns (>= 2 open cells between starting lanes)
                AddHalo(used, chosen, MinSeparateBranchClearanceCells, w, h);
            }

            return spawns;
        }

        private static void AddHalo(HashSet<Vector2Int> set, Vector2Int center, int radius, int w, int h)
        {
            if (radius <= 0)
            {
                set.Add(center);
                return;
            }
            for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = center.x + dx;
                if (nx < 0 || nx >= w) continue;
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int ny = center.y + dy;
                    if (ny < 0 || ny >= h) continue;
                    set.Add(new Vector2Int(nx, ny));
                }
            }
        }

        private static bool IsWithinChebyshev(Vector2Int a, Vector2Int b, int radius)
        {
            return Mathf.Abs(a.x - b.x) <= radius && Mathf.Abs(a.y - b.y) <= radius;
        }

        private static bool IsInsidePlayableMargin(Vector2Int c, int w, int h)
        {
            return c.x >= 1 && c.x <= w - 2 && c.y >= 1 && c.y <= h - 2;
        }

        private static Vector2Int ClampInterior(Vector2Int c, int w, int h)
        {
            return new Vector2Int(Mathf.Clamp(c.x, 1, w - 2), Mathf.Clamp(c.y, 1, h - 2));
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
                    if (next.x < 1 || next.x >= w - 1 || next.y < 1 || next.y >= h - 1) continue;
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
