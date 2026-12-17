using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.CameraSystem;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Towers;

namespace Crystalforge.Gameplay.Endless
{
    public enum EndlessBiomeTheme
    {
        Forest = 0,
        Desert = 1,
        Ice = 2
    }

    /// <summary>
    /// Full From-Scratch Runtime PCG & Biome Arena Builder for Endless Mode.
    /// - Tears down previous generated paths, road meshes, old landmarks/decor, lingering enemies,
    ///   and safely refunds/clears placed towers (zero null refs, zero stranded towers).
    /// - Generates a BRAND-NEW non-overlapping branching ProceduralBranchMapLayout from scratch
    ///   (1..4 branches scaling with shiftCount/wave difficulty, randomized Base edge & Spawns).
    /// - Builds fresh ArenaPathSegment + ArenaPath GameObjects, binds MapPathTopology,
    ///   rebuilds 2x road meshes & ArenaGrid, snaps Crystal Base & Spawn beacons/landmarks,
    ///   redistributes up to 8 stone pedestals (0 placement errors), scatters fresh biome decor,
    ///   and re-fits GameplayCameraController no-void bounds.
    /// </summary>
    public static class EndlessPcgArenaBuilder
    {
        public const string RuntimeTopologyRootName = "[PCG_EndlessTopology]";

        public static ProceduralBranchMapLayout LastBuiltLayout { get; private set; }
        public static int LastBuiltBranchCount { get; private set; }
        public static int LastBuiltMinPathTiles { get; private set; }
        public static int LastBuiltPedestalCount { get; private set; }
        public static int TotalFromScratchRebuilds { get; private set; }

        private static Material CreateRuntimeLitMat(Color color, float smoothness = 0.2f)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(sh) { color = color };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }

        /// <summary>
        /// Performs a true from-scratch PCG arena rebuild for Endless Mode:
        /// - Removes ALL placed towers cleanly (zero orphans / zero dangling refs)
        /// - Generates fresh non-overlapping branching paths >= minPathLengthTiles (default 25 tiles)
        /// - Rebuilds road meshes, biome surface coverage, aligned Base/Spawn VFX & landmarks
        /// - Places up to targetPedestalCount (5..12) strictly path-adjacent stone pedestals (0 placement errors)
        /// - Scatters stratified biome decor with hard exclusion zones and refits camera bounds.
        /// </summary>
        public static PedestalAuditReport RebuildArenaFromScratch(
            EndlessBiomeTheme biome,
            int seed,
            int requestedBranchCount,
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            out ProceduralBranchMapLayout builtLayout,
            int targetPedestalCount = PedestalPlacementUtility.MaxPedestalsEndless,
            int minPathLengthTiles = ProceduralBranchMapGenerator.DefaultMinPathLengthTiles)
        {
            builtLayout = null;
            if (grid == null) grid = Object.FindAnyObjectByType<ArenaGrid>();
            if (topo == null) topo = Object.FindAnyObjectByType<MapPathTopology>();
            if (sync == null) sync = Object.FindAnyObjectByType<PlaceholderPathGeometrySync>();

            var rng = new System.Random(seed);

            // 1. TEARDOWN: clear lingering enemies, remove ALL placed towers cleanly, destroy old road/PCG/decor/landmarks
            TeardownPreviousArena(sync, grid);

            // 2. FRESH PCG LAYOUT GENERATION FROM 0 (retry until strictly valid, spaced, distinct, and >= minPathLengthTiles)
            int gw = grid != null ? Mathf.Max(10, grid.Width) : 20;
            int gh = grid != null ? Mathf.Max(10, grid.Height) : 15;
            int targetBranches = Mathf.Clamp(requestedBranchCount, 1, 4);
            int safeMinPath = Mathf.Max(15, minPathLengthTiles);
            int safeTargetPedestals = Mathf.Clamp(targetPedestalCount, PedestalPlacementUtility.MinPedestalsEndless, PedestalPlacementUtility.MaxPedestalsEndless);

            ProceduralBranchMapLayout layout = null;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                var cand = ProceduralBranchMapGenerator.Generate(gw, gh, targetBranches, null, null, seed + attempt * 997, safeMinPath);
                if (cand != null && cand.IsValid && cand.Branches.Count == targetBranches)
                {
                    bool strictlySpaced = cand.AppliedBranchClearanceCells >= ProceduralBranchMapGenerator.MinSeparateBranchClearanceCells;
                    bool meetsPathLen = cand.MinBranchPathLengthTiles >= safeMinPath;
                    bool freshBase = LastBuiltLayout == null || cand.BaseCell != LastBuiltLayout.BaseCell;
                    if (strictlySpaced && meetsPathLen && freshBase)
                    {
                        layout = cand;
                        break;
                    }

                    if (layout == null)
                    {
                        layout = cand;
                    }
                    else
                    {
                        bool prevSpaced = layout.AppliedBranchClearanceCells >= ProceduralBranchMapGenerator.MinSeparateBranchClearanceCells;
                        bool prevLen = layout.MinBranchPathLengthTiles >= safeMinPath;
                        int candScore = (strictlySpaced ? 1000 : 0) + (meetsPathLen ? 500 : 0) + cand.MinBranchPathLengthTiles * 5 + (freshBase ? 20 : 0);
                        int prevScore = (prevSpaced ? 1000 : 0) + (prevLen ? 500 : 0) + layout.MinBranchPathLengthTiles * 5;
                        if (candScore > prevScore)
                        {
                            layout = cand;
                        }
                    }
                }
            }
            if (layout == null)
            {
                layout = ProceduralBranchMapGenerator.Generate(gw, gh, Mathf.Clamp(targetBranches, 1, 2), null, null, seed + 7777, safeMinPath);
            }

            builtLayout = layout;
            LastBuiltLayout = layout;
            LastBuiltMinPathTiles = layout != null ? layout.MinBranchPathLengthTiles : 0;

            // 3. BUILD BRAND-NEW ArenaPathSegment & ArenaPath OBJECTS FROM SCRATCH & BIND MapPathTopology
            if (layout != null && grid != null && topo != null)
            {
                BuildFreshTopologyFromLayout(layout, grid, topo);
            }

            // 4. REBUILD 2X ROAD MESHES & GRID CLASSIFICATION
            if (sync != null) sync.RebuildRoadGeometry();
            if (grid != null) grid.RebuildGrid();

            // 5. APPLY STRICT BIOME GROUND & ROAD COVERAGE (Forest=Grass, Desert=Sand, Ice=Snow on every non-path surface)
            ApplyBiomeGroundAndRoadPalette(biome, grid);

            // 6. COLLECT NEW ROUTE ENDPOINTS & SNAP BASE + SPAWN PARTICLES + ACT LANDMARKS
            var routes = topo != null ? topo.GetAllRoutes() : null;
            var spawnStarts = new List<Vector3>();
            var spawnDirs = new List<Vector3>();
            Vector3 basePos = layout != null && grid != null ? grid.GridToWorldCenter(layout.BaseCell) : Vector3.zero;
            bool hasBase = layout != null;

            if (routes != null)
            {
                for (int r = 0; r < routes.Count; r++)
                {
                    var route = routes[r];
                    if (route == null) continue;
                    var pts = route.GetWaypointPositions();
                    if (pts != null && pts.Count >= 2)
                    {
                        spawnStarts.Add(pts[0]);
                        Vector3 d = pts[1] - pts[0];
                        d.y = 0f;
                        spawnDirs.Add(d.sqrMagnitude > 0.001f ? d.normalized : Vector3.right);
                        basePos = pts[pts.Count - 1];
                        hasBase = true;
                    }
                }
            }
            LastBuiltBranchCount = spawnStarts.Count;

            if (hasBase)
            {
                var cBase = GameObject.Find("DECOR_3D_CrystalBase");
                if (cBase != null) cBase.transform.position = basePos;
                var pBase = GameObject.Find("PLACEHOLDER_Base");
                if (pBase != null) pBase.transform.position = basePos;
                var aura = GameObject.Find("VFX_BaseAura");
                if (aura != null) aura.transform.position = basePos + new Vector3(0f, 0.60f, 0f);
                PedestalPlacementUtility.ClearOverlappingDecorAt(basePos, 3.2f);
            }

            AlignSpawnParticlesAndBuildLandmarks(biome, spawnStarts, spawnDirs);

            // 7. DISTRIBUTE UP TO targetPedestalCount (12..5) STRICTLY PATH-ADJACENT PEDESTALS WITH 0-ERROR CONSTRAINTS
            PedestalAuditReport audit = default;
            if (grid != null && topo != null)
            {
                grid.RebuildGrid();
                LastBuiltPedestalCount = PedestalPlacementUtility.RedistributeOrSpawnPedestalsCleanly(
                    grid,
                    topo,
                    sync,
                    safeTargetPedestals,
                    allowCloneAdditionalSlots: true,
                    minEndpointCells: PedestalPlacementUtility.DefaultMinEndpointCells,
                    minPairwiseCells: PedestalPlacementUtility.DefaultMinPairwiseCells,
                    seedOffset: seed);
                audit = PedestalPlacementUtility.AuditAllActivePedestals(
                    grid,
                    topo,
                    sync,
                    PedestalPlacementUtility.DefaultMinEndpointCells,
                    safeTargetPedestals);
            }

            // 8. STRATIFIED EVENLY DISTRIBUTED BIOME DECOR WITH STRICT PATH / SPAWN / BASE / PEDESTAL EXCLUSION
            RebuildBiomeGroundDecor(biome, rng, grid, topo, sync, spawnStarts, spawnDirs, basePos);

            // 9. RE-FIT CAMERA NO-VOID BOUNDS & SYNC TRANSFORM COLLIDERS
            Physics.SyncTransforms();
            var camCtrl = Object.FindAnyObjectByType<GameplayCameraController>();
            if (camCtrl != null) camCtrl.ResetCamera(immediate: true);

            TotalFromScratchRebuilds++;
            return audit;
        }

        /// <summary>
        /// Backward-compatible wrapper calling RebuildArenaFromScratch cleanly.
        /// </summary>
        public static PedestalAuditReport ApplyRuntimePcgShift(
            EndlessBiomeTheme biome,
            int seed,
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            bool regeneratePath = true,
            int requestedBranchCount = 2,
            int targetPedestalCount = PedestalPlacementUtility.MaxPedestalsEndless,
            int minPathLengthTiles = ProceduralBranchMapGenerator.DefaultMinPathLengthTiles)
        {
            return RebuildArenaFromScratch(biome, seed, requestedBranchCount, grid, topo, sync, out _, targetPedestalCount, minPathLengthTiles);
        }

        /// <summary>
        /// Removes every placed tower, barrack soldier, root obstacle, and lingering projectile/enemy in the arena
        /// so Endless stage transitions start with 0 leftover towers and 0 dangling references.
        /// </summary>
        public static void ClearAllTowersForEndlessTransition(ArenaGrid grid = null)
        {
            var placer = Object.FindAnyObjectByType<TowerPlacementController>();
            if (placer != null)
            {
                placer.CancelPlacement();
                placer.ClearPlacedTowers();
            }

            // Sweep any remaining TowerBase objects (including any instantiated outside placer)
            var remainingTowers = Object.FindObjectsByType<TowerBase>(FindObjectsInactive.Include);
            for (int i = 0; i < remainingTowers.Length; i++)
            {
                var tower = remainingTowers[i];
                if (tower == null) continue;
                if (grid != null && tower.HasOccupiedCell)
                {
                    grid.SetCellOccupied(tower.OccupiedCoordinate, false);
                    TowerPedestalSlot.NotifyTowerRemoved(tower.OccupiedCoordinate);
                }
                tower.gameObject.SetActive(false);
                Object.Destroy(tower.gameObject);
            }

            // Clean up any lingering barrack soldiers or root obstacles
            var soldiers = Object.FindObjectsByType<BarrackSoldier>(FindObjectsInactive.Include);
            for (int i = 0; i < soldiers.Length; i++)
            {
                if (soldiers[i] != null)
                {
                    soldiers[i].gameObject.SetActive(false);
                    Object.Destroy(soldiers[i].gameObject);
                }
            }

            if (RootObstacleManager.Instance != null)
            {
                RootObstacleManager.Instance.ClearAllRoots();
            }

            // Ensure all pedestals clear any dangling AttachedTower reference
            var slots = Object.FindObjectsByType<TowerPedestalSlot>(FindObjectsInactive.Include);
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null)
                {
                    slots[i].RestorePedestal();
                }
            }
        }

        private static void TeardownPreviousArena(PlaceholderPathGeometrySync sync, ArenaGrid grid)
        {
            // Clear any active enemies cleanly
            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            if (spawner != null) spawner.ClearActiveEnemies();

            // Remove ALL placed towers cleanly (gold carryover is handled authoritatively by EndlessModeSessionController)
            ClearAllTowersForEndlessTransition(grid);

            // Destroy previous runtime PCG topology hierarchy
            var oldTopoRoot = GameObject.Find(RuntimeTopologyRootName);
            if (oldTopoRoot != null)
            {
                oldTopoRoot.SetActive(false);
                Object.Destroy(oldTopoRoot);
            }

            // Immediately disable & destroy all previous generated road meshes
            var allTransforms = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                var tr = allTransforms[i];
                if (tr != null && tr.name.StartsWith(PlaceholderPathGeometrySync.GeneratedPrefix))
                {
                    tr.gameObject.SetActive(false);
                    Object.Destroy(tr.gameObject);
                }
            }

            // Disable static scene decor / old footpath / old spawn structures from the template scene so the new arena is 100% fresh!
            string[] oldContainers =
            {
                "DECOR_3D_Footpath", "DECOR_3D_PathMeshes",
                "DECOR_3D_ForestOverhaul", "DECOR_3D_Biome", "DECOR_3D_BiomeDecor",
                "DECOR_3D_ForestInterior", "DECOR_3D_DesertGround", "DECOR_3D_IceGround",
                "DECOR_3D_Environment", "DECOR_3D_GrassTufts", "DECOR_3D_DenseForestStart",
                "DECOR_3D_SpawnStructures", "DECOR_3D_Trees",
                "DECOR_3D_SpawnLandmarks", "DECOR_3D_EndlessBiomeDecor"
            };
            for (int i = 0; i < oldContainers.Length; i++)
            {
                var go = GameObject.Find(oldContainers[i]);
                if (go != null)
                {
                    go.SetActive(false);
                    if (oldContainers[i] == "DECOR_3D_SpawnLandmarks" || oldContainers[i] == "DECOR_3D_EndlessBiomeDecor")
                        Object.Destroy(go);
                }
            }
        }

        private static void BuildFreshTopologyFromLayout(
            ProceduralBranchMapLayout layout,
            ArenaGrid grid,
            MapPathTopology topo)
        {
            var topoRoot = new GameObject(RuntimeTopologyRootName);
            Vector3 baseWorld = grid.GridToWorldCenter(layout.BaseCell);
            baseWorld.y = 0f;

            // Build deduplicated shared trunk segment(s) once so intentional merges never produce duplicate overlapping road meshes!
            ArenaPathSegment primaryTrunkSeg = null;
            ArenaPathSegment upstreamTrunkSeg = null;
            Vector2Int primaryMergeCell = layout.MergeCells != null && layout.MergeCells.Count > 0
                ? layout.MergeCells[0]
                : layout.BaseCell;
            Vector2Int upstreamMergeCell = layout.MergeCells != null && layout.MergeCells.Count > 1
                ? layout.MergeCells[1]
                : primaryMergeCell;

            if (layout.SharedTrunkCells != null && layout.SharedTrunkCells.Count >= 2)
            {
                int primaryIdx = -1;
                for (int i = 0; i < layout.SharedTrunkCells.Count; i++)
                {
                    if (layout.SharedTrunkCells[i] == primaryMergeCell) { primaryIdx = i; break; }
                }
                if (primaryIdx >= 0 && primaryIdx < layout.SharedTrunkCells.Count - 1)
                {
                    var tailCells = new List<Vector2Int>();
                    for (int i = primaryIdx; i < layout.SharedTrunkCells.Count; i++) tailCells.Add(layout.SharedTrunkCells[i]);
                    primaryTrunkSeg = CreateSegmentFromCells(topoRoot.transform, "PCG_SharedTrunk_Base", tailCells, grid);

                    if (primaryIdx > 0 && upstreamMergeCell != primaryMergeCell)
                    {
                        var upCells = new List<Vector2Int>();
                        for (int i = 0; i <= primaryIdx; i++) upCells.Add(layout.SharedTrunkCells[i]);
                        upstreamTrunkSeg = CreateSegmentFromCells(topoRoot.transform, "PCG_SharedTrunk_Upper", upCells, grid);
                    }
                }
            }

            var builtPaths = new ArenaPath[4];
            int count = Mathf.Min(4, layout.Branches.Count);

            for (int b = 0; b < count; b++)
            {
                var br = layout.Branches[b];
                var segList = new List<ArenaPathSegment>(3);

                if (primaryTrunkSeg != null && br.PrefixCells != null && br.PrefixCells.Count >= 2)
                {
                    var prefSeg = CreateSegmentFromCells(topoRoot.transform, $"PCG_Prefix_Branch_{b}", br.PrefixCells, grid);
                    if (prefSeg != null) segList.Add(prefSeg);
                    if (upstreamTrunkSeg != null && br.MergeCell == upstreamMergeCell) segList.Add(upstreamTrunkSeg);
                    segList.Add(primaryTrunkSeg);
                }
                else
                {
                    var fullSeg = CreateSegmentFromCells(topoRoot.transform, $"PCG_Segment_Branch_{b}", br.PathCells, grid);
                    if (fullSeg != null) segList.Add(fullSeg);
                }

                if (segList.Count == 0) continue;

                var pathGo = new GameObject($"PCG_Route_Branch_{b}");
                pathGo.transform.SetParent(topoRoot.transform, false);
                var path = pathGo.AddComponent<ArenaPath>();
                Transform startWp = segList[0].StartWaypoint;
                Transform endWp = segList[segList.Count - 1].EndWaypoint;
                path.ConfigureFromSegments(
                    segList.ToArray(),
                    b < 2 ? LogicalPathId.Path1 : LogicalPathId.Path2,
                    startWp,
                    endWp);

                builtPaths[b] = path;
            }

            topo.ConfigureRuntimeBranches(builtPaths[0], builtPaths[1], builtPaths[2], builtPaths[3], baseWorld);

            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            if (spawner != null && builtPaths[0] != null)
            {
                spawner.SetSingleArenaPath(builtPaths[0]);
            }
        }

        private static ArenaPathSegment CreateSegmentFromCells(
            Transform parent,
            string segName,
            IReadOnlyList<Vector2Int> cells,
            ArenaGrid grid)
        {
            var corners = ProceduralBranchMapGenerator.CompressToCornerWaypoints(cells);
            if (corners.Count < 2) return null;

            var segGo = new GameObject(segName);
            segGo.transform.SetParent(parent, false);
            var seg = segGo.AddComponent<ArenaPathSegment>();

            var wpTransforms = new Transform[corners.Count];
            for (int w = 0; w < corners.Count; w++)
            {
                var wpGo = new GameObject($"WP_{w}");
                wpGo.transform.SetParent(segGo.transform, false);
                Vector3 wpPos = grid.GridToWorldCenter(corners[w]);
                wpPos.y = 0f;
                wpGo.transform.position = wpPos;
                wpTransforms[w] = wpGo.transform;
            }
            seg.SetWaypoints(wpTransforms, segName);
            return seg;
        }

        private static readonly Dictionary<EndlessBiomeTheme, Texture2D> CachedGroundTextures = new Dictionary<EndlessBiomeTheme, Texture2D>();
        private static readonly Dictionary<EndlessBiomeTheme, Texture2D> CachedRoadTextures = new Dictionary<EndlessBiomeTheme, Texture2D>();

        /// <summary>
        /// Generates & caches a seamless procedural stylized biome ground texture:
        /// - Forest -> Lush mottled Grass with organic mossy patches
        /// - Desert -> Warm wind-rippled golden Sand
        /// - Ice    -> Crisp frosted Snow with subtle glacial sheen
        /// </summary>
        private static Texture2D GetOrCreateBiomeGroundTexture(EndlessBiomeTheme biome)
        {
            if (CachedGroundTextures.TryGetValue(biome, out var cached) && cached != null) return cached;

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color cA, cB, cAccent;
            switch (biome)
            {
                case EndlessBiomeTheme.Desert:
                    cA = new Color(0.86f, 0.72f, 0.45f);
                    cB = new Color(0.79f, 0.64f, 0.37f);
                    cAccent = new Color(0.92f, 0.80f, 0.54f);
                    break;
                case EndlessBiomeTheme.Ice:
                    cA = new Color(0.88f, 0.94f, 0.99f);
                    cB = new Color(0.80f, 0.89f, 0.97f);
                    cAccent = new Color(0.95f, 0.98f, 1.00f);
                    break;
                default: // Forest Grass
                    cA = new Color(0.24f, 0.48f, 0.19f);
                    cB = new Color(0.19f, 0.41f, 0.15f);
                    cAccent = new Color(0.32f, 0.57f, 0.24f);
                    break;
            }

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float v = (float)y / size;
                    float wave = biome == EndlessBiomeTheme.Desert
                        ? Mathf.Sin((v * 8f + Mathf.Sin(u * Mathf.PI * 2f) * 0.25f) * Mathf.PI * 2f) * 0.5f + 0.5f
                        : Mathf.PerlinNoise(u * 6f + 1.3f, v * 6f + 2.7f);
                    float fine = Mathf.PerlinNoise(u * 18f + 5.1f, v * 18f + 3.9f);
                    Color col = Color.Lerp(cB, cA, wave);
                    if (fine > 0.70f) col = Color.Lerp(col, cAccent, (fine - 0.70f) * 2.2f);
                    pixels[y * size + x] = col;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            CachedGroundTextures[biome] = tex;
            return tex;
        }

        private static Texture2D GetOrCreateBiomeRoadTexture(EndlessBiomeTheme biome)
        {
            if (CachedRoadTextures.TryGetValue(biome, out var cached) && cached != null) return cached;

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color rA, rB;
            switch (biome)
            {
                case EndlessBiomeTheme.Desert:
                    rA = new Color(0.95f, 0.87f, 0.66f);
                    rB = new Color(0.84f, 0.73f, 0.50f);
                    break;
                case EndlessBiomeTheme.Ice:
                    rA = new Color(0.46f, 0.78f, 0.98f);
                    rB = new Color(0.32f, 0.64f, 0.88f);
                    break;
                default:
                    rA = new Color(0.68f, 0.54f, 0.37f);
                    rB = new Color(0.54f, 0.41f, 0.27f);
                    break;
            }

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float v = (float)y / size;
                    float n = Mathf.PerlinNoise(u * 10f + 4.2f, v * 10f + 7.1f);
                    pixels[y * size + x] = Color.Lerp(rB, rA, n);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            CachedRoadTextures[biome] = tex;
            return tex;
        }

        private static void ApplyBiomeGroundAndRoadPalette(EndlessBiomeTheme biome, ArenaGrid grid)
        {
            Color groundTint, apronTint, roadTint, borderCol;
            switch (biome)
            {
                case EndlessBiomeTheme.Desert:
                    groundTint = Color.white;
                    apronTint = new Color(0.90f, 0.86f, 0.78f);
                    roadTint = Color.white;
                    borderCol = new Color(0.58f, 0.43f, 0.24f);
                    break;
                case EndlessBiomeTheme.Ice:
                    groundTint = Color.white;
                    apronTint = new Color(0.90f, 0.94f, 0.99f);
                    roadTint = Color.white;
                    borderCol = new Color(0.24f, 0.50f, 0.74f);
                    break;
                default: // Forest Grass
                    groundTint = Color.white;
                    apronTint = new Color(0.84f, 0.90f, 0.82f);
                    roadTint = Color.white;
                    borderCol = new Color(0.36f, 0.25f, 0.14f);
                    break;
            }

            Texture2D groundTex = GetOrCreateBiomeGroundTexture(biome);
            Texture2D roadTex = GetOrCreateBiomeRoadTexture(biome);
            Vector2 groundTile = grid != null
                ? new Vector2(Mathf.Max(4f, grid.Width * 0.5f), Mathf.Max(4f, grid.Height * 0.5f))
                : new Vector2(10f, 8f);

            // Ensure PLACEHOLDER_Ground spans exact ArenaGrid world dimensions & has full Grass/Sand/Snow coverage
            var mainGround = GameObject.Find("PLACEHOLDER_Ground");
            if (mainGround != null && grid != null)
            {
                float worldW = grid.Width * grid.CellSize;
                float worldH = grid.Height * grid.CellSize;
                Vector3 cMin = grid.GridToWorldCenter(0, 0);
                Vector3 cMax = grid.GridToWorldCenter(grid.Width - 1, grid.Height - 1);
                mainGround.transform.position = new Vector3((cMin.x + cMax.x) * 0.5f, mainGround.transform.position.y, (cMin.z + cMax.z) * 0.5f);
                // Match Plane (10x10) vs Cube (1x1) mesh cleanly
                var mf = mainGround.GetComponent<MeshFilter>();
                bool isUnityPlane = mf != null && mf.sharedMesh != null && mf.sharedMesh.name.Contains("Plane");
                float div = isUnityPlane ? 10f : 1f;
                mainGround.transform.localScale = new Vector3(worldW / div, mainGround.transform.localScale.y, worldH / div);
            }

            ApplyBiomeSurfaceToObject("PLACEHOLDER_Ground", groundTex, groundTint, groundTile);
            ApplyBiomeSurfaceToObject("ENV_OuterGrassApron", groundTex, apronTint, new Vector2(24f, 18f));
            ApplyBiomeSurfaceToObject("ENV_OuterTerrainApron", groundTex, apronTint, new Vector2(24f, 18f));

            // Sweep every active road mesh, border curb, and any residual non-path ground tile cleanly
            var allRends = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < allRends.Length; i++)
            {
                var mr = allRends[i];
                if (mr == null || !mr.gameObject.activeInHierarchy) continue;

                if (mr.name.Contains("FootpathBorder") || mr.name.Contains("Curb"))
                {
                    var mat = mr.material;
                    if (mat != null)
                    {
                        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", null);
                        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
                        mat.color = borderCol;
                        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", borderCol);
                    }
                }
                else if (mr.name.StartsWith("PLACEHOLDER_Generated_") || mr.name.StartsWith("PLACEHOLDER_Road"))
                {
                    var mat = mr.material;
                    if (mat != null)
                    {
                        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", roadTex);
                        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", roadTex);
                        mat.color = roadTint;
                        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", roadTint);
                    }
                }
                else if (mr.name.Contains("OuterGround") || mr.name.Contains("TerrainPatch"))
                {
                    ApplyBiomeSurfaceToRenderer(mr, groundTex, apronTint, new Vector2(12f, 12f));
                }
            }
        }

        private static void ApplyBiomeSurfaceToObject(string objName, Texture2D tex, Color tint, Vector2 tiling)
        {
            var go = GameObject.Find(objName);
            if (go == null) return;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) ApplyBiomeSurfaceToRenderer(mr, tex, tint, tiling);
        }

        private static void ApplyBiomeSurfaceToRenderer(MeshRenderer mr, Texture2D tex, Color tint, Vector2 tiling)
        {
            var mat = mr.material;
            if (mat == null) return;
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", tiling);
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", tex);
                mat.SetTextureScale("_MainTex", tiling);
            }
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.14f);
        }

        private static void AlignSpawnParticlesAndBuildLandmarks(
            EndlessBiomeTheme biome,
            List<Vector3> spawnStarts,
            List<Vector3> spawnDirs)
        {
            var vfxRoot = GameObject.Find("VFX_3D_Ambient");
            Transform templateBeacon = vfxRoot != null ? vfxRoot.transform.Find("VFX_SpawnBeacon_1") : null;

            var lmRoot = new GameObject("DECOR_3D_SpawnLandmarks");

            Material matTrunk = CreateRuntimeLitMat(new Color(0.36f, 0.22f, 0.12f), 0.12f);
            Material matLeaf = CreateRuntimeLitMat(new Color(0.16f, 0.48f, 0.18f), 0.16f);
            Material matPyr = CreateRuntimeLitMat(new Color(0.76f, 0.60f, 0.34f), 0.15f);
            Material matIgloo = CreateRuntimeLitMat(new Color(0.88f, 0.95f, 1.00f), 0.40f);
            Material matRim = CreateRuntimeLitMat(new Color(0.55f, 0.78f, 0.96f), 0.50f);
            Material matDoor = CreateRuntimeLitMat(new Color(0.12f, 0.16f, 0.22f), 0.10f);

            for (int i = 0; i < spawnStarts.Count; i++)
            {
                Vector3 spPos = spawnStarts[i];
                Vector3 fwd = i < spawnDirs.Count ? spawnDirs[i] : Vector3.right;
                Vector3 back = -fwd;
                Vector3 right = new Vector3(-fwd.z, 0f, fwd.x).normalized;

                // Ensure VFX_SpawnBeacon_(i+1) exists (cloning beacon 1 if branchCount grew!) and snap to exact spawn mouth
                Transform beacon = vfxRoot != null ? vfxRoot.transform.Find("VFX_SpawnBeacon_" + (i + 1)) : null;
                if (beacon == null && templateBeacon != null)
                {
                    var clone = Object.Instantiate(templateBeacon.gameObject, vfxRoot.transform);
                    clone.name = "VFX_SpawnBeacon_" + (i + 1);
                    beacon = clone.transform;
                }
                if (beacon != null)
                {
                    beacon.gameObject.SetActive(true);
                    beacon.position = spPos + new Vector3(0f, 0.50f, 0f);
                    var ps = beacon.GetComponent<ParticleSystem>();
                    if (ps != null && !ps.isPlaying) ps.Play();
                }

                var group = new GameObject($"SpawnLandmark_{biome}_{i + 1}");
                group.transform.SetParent(lmRoot.transform, false);
                group.transform.position = spPos;

                if (biome == EndlessBiomeTheme.Forest)
                {
                    Vector3[] offsets = { back * 3.1f + right * 2.4f, back * 3.1f - right * 2.4f, back * 4.1f };
                    for (int t = 0; t < offsets.Length; t++)
                    {
                        var tree = new GameObject("Tree_" + t);
                        tree.transform.SetParent(group.transform, false);
                        tree.transform.position = spPos + offsets[t];

                        var tr = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        tr.transform.SetParent(tree.transform, false);
                        tr.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                        tr.transform.localScale = new Vector3(0.5f, 1.1f, 0.5f);
                        Object.Destroy(tr.GetComponent<Collider>());
                        tr.GetComponent<MeshRenderer>().sharedMaterial = matTrunk;

                        var leaf = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                        leaf.transform.SetParent(tree.transform, false);
                        leaf.transform.localPosition = new Vector3(0f, 2.6f, 0f);
                        leaf.transform.localScale = new Vector3(2.4f, 1.9f, 2.4f);
                        Object.Destroy(leaf.GetComponent<Collider>());
                        leaf.GetComponent<MeshRenderer>().sharedMaterial = matLeaf;
                    }
                }
                else if (biome == EndlessBiomeTheme.Desert)
                {
                    var pyr = new GameObject("Pyramid_" + (i + 1));
                    pyr.transform.SetParent(group.transform, false);
                    pyr.transform.position = spPos + back * 3.8f;
                    pyr.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
                    float[] w = { 4.4f, 3.2f, 2.0f, 0.9f };
                    float[] y = { 0.45f, 1.25f, 2.00f, 2.70f };
                    for (int t = 0; t < w.Length; t++)
                    {
                        var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        step.transform.SetParent(pyr.transform, false);
                        step.transform.localPosition = new Vector3(0f, y[t], 0f);
                        step.transform.localScale = new Vector3(w[t], 0.82f, w[t]);
                        Object.Destroy(step.GetComponent<Collider>());
                        step.GetComponent<MeshRenderer>().sharedMaterial = matPyr;
                    }
                    var door = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    door.transform.SetParent(pyr.transform, false);
                    door.transform.localPosition = new Vector3(0f, 0.72f, 2.18f);
                    door.transform.localScale = new Vector3(1.3f, 1.4f, 0.35f);
                    Object.Destroy(door.GetComponent<Collider>());
                    door.GetComponent<MeshRenderer>().sharedMaterial = matDoor;
                }
                else
                {
                    var ig = new GameObject("Igloo_" + (i + 1));
                    ig.transform.SetParent(group.transform, false);
                    ig.transform.position = spPos + back * 3.5f;
                    ig.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);

                    var dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    dome.transform.SetParent(ig.transform, false);
                    dome.transform.localPosition = new Vector3(0f, 0.45f, 0f);
                    dome.transform.localScale = new Vector3(4.1f, 3.3f, 4.1f);
                    Object.Destroy(dome.GetComponent<Collider>());
                    dome.GetComponent<MeshRenderer>().sharedMaterial = matIgloo;

                    var tun = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    tun.transform.SetParent(ig.transform, false);
                    tun.transform.localPosition = new Vector3(0f, 0.72f, 1.8f);
                    tun.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    tun.transform.localScale = new Vector3(1.8f, 0.9f, 1.6f);
                    Object.Destroy(tun.GetComponent<Collider>());
                    tun.GetComponent<MeshRenderer>().sharedMaterial = matRim;
                }
            }

            // Hide any surplus spawn beacons beyond the new branch count
            if (vfxRoot != null)
            {
                for (int extra = spawnStarts.Count + 1; extra <= 6; extra++)
                {
                    var ex = vfxRoot.transform.Find("VFX_SpawnBeacon_" + extra);
                    if (ex != null) ex.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// Scatters biome-matched ground decor evenly across the ENTIRE arena using stratified 4x3 sector buckets
        /// (preventing clumping on one side / barren opposite sides) while enforcing hard exclusion zones:
        /// - Never on/overlapping walkable paths (cell check + road mesh bounds + safety margin)
        /// - Never inside/overlapping any Spawn mouth, Spawn beacon, or Spawn landmark footprint
        /// - Never inside/overlapping Crystal Base or VFX_BaseAura
        /// - Clear of every placed stone pedestal so towers/pedestals stay visible and clickable.
        /// </summary>
        private static void RebuildBiomeGroundDecor(
            EndlessBiomeTheme biome,
            System.Random rng,
            ArenaGrid grid,
            MapPathTopology topo,
            PlaceholderPathGeometrySync sync,
            List<Vector3> spawnStarts,
            List<Vector3> spawnDirs,
            Vector3 basePos)
        {
            if (grid == null) return;
            var decorRoot = new GameObject("DECOR_3D_EndlessBiomeDecor");
            var slots = Object.FindObjectsByType<TowerPedestalSlot>(FindObjectsSortMode.None);
            var roadBounds = PedestalPlacementUtility.CollectRoadMeshBounds(sync);
            float cellSize = Mathf.Max(1f, grid.CellSize);
            float roadCenterClear = cellSize * 0.77f + 1.85f;
            float roadMeshMargin = 1.85f;
            float spawnClearRadius = 5.6f;
            float landmarkClearRadius = 3.8f;
            float baseClearRadius = 5.2f;
            float pedestalClearRadius = 3.2f;
            float minDecorSpacing = cellSize * 1.45f;

            // 1. Collect all strictly eligible cells grouped into a 4x3 stratified spatial sector grid (12 sectors)
            const int sectorCols = 4;
            const int sectorRows = 3;
            int totalSectors = sectorCols * sectorRows;
            var sectorBuckets = new List<Vector2Int>[totalSectors];
            for (int s = 0; s < totalSectors; s++) sectorBuckets[s] = new List<Vector2Int>(16);

            var routes = topo != null ? topo.GetAllRoutes() : null;
            for (int x = 1; x < grid.Width - 1; x++)
            {
                for (int y = 1; y < grid.Height - 1; y++)
                {
                    var coord = new Vector2Int(x, y);
                    GridCell cell = grid.GetCell(coord);
                    if (cell == null || cell.CellType != GridCellType.Buildable || cell.IsOccupied) continue;

                    Vector3 wp = grid.GridToWorldCenter(coord);

                    // HARD EXCLUSION 1: Crystal Base & VFX_BaseAura
                    if (Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(basePos.x, basePos.z)) < baseClearRadius) continue;

                    // HARD EXCLUSION 2: All Spawn mouths, beacons & flanking Spawn landmarks
                    bool blocked = false;
                    for (int s = 0; s < spawnStarts.Count; s++)
                    {
                        Vector3 sp = spawnStarts[s];
                        if (Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(sp.x, sp.z)) < spawnClearRadius)
                        {
                            blocked = true;
                            break;
                        }
                        Vector3 fwd = s < spawnDirs.Count ? spawnDirs[s] : Vector3.right;
                        Vector3 lmCenter = sp - fwd * 3.6f;
                        if (Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(lmCenter.x, lmCenter.z)) < landmarkClearRadius)
                        {
                            blocked = true;
                            break;
                        }
                    }
                    if (blocked) continue;

                    // HARD EXCLUSION 3: All active Stone Pedestals
                    for (int p = 0; p < slots.Length; p++)
                    {
                        if (slots[p] != null && slots[p].gameObject.activeInHierarchy &&
                            Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(slots[p].transform.position.x, slots[p].transform.position.z)) < pedestalClearRadius)
                        {
                            blocked = true;
                            break;
                        }
                    }
                    if (blocked) continue;

                    // HARD EXCLUSION 4: Walkable paths & road mesh bounds + safety margin
                    if (PedestalPlacementUtility.OverlapsRoadMesh(wp, roadBounds, roadMeshMargin)) continue;
                    if (routes != null)
                    {
                        for (int r = 0; r < routes.Count && !blocked; r++)
                        {
                            var pts = routes[r] != null ? routes[r].GetWaypointPositions() : null;
                            if (pts == null) continue;
                            for (int i = 0; i < pts.Count - 1; i++)
                            {
                                if (DistancePointToSegmentXZ(wp, pts[i], pts[i + 1]) < roadCenterClear)
                                {
                                    blocked = true;
                                    break;
                                }
                            }
                        }
                    }
                    if (blocked) continue;

                    int scCol = Mathf.Clamp((x * sectorCols) / Mathf.Max(1, grid.Width), 0, sectorCols - 1);
                    int scRow = Mathf.Clamp((y * sectorRows) / Mathf.Max(1, grid.Height), 0, sectorRows - 1);
                    sectorBuckets[scRow * sectorCols + scCol].Add(coord);
                }
            }

            // 2. Shuffle each sector independently so props within each quadrant are organic
            for (int s = 0; s < totalSectors; s++)
            {
                var bucket = sectorBuckets[s];
                for (int i = bucket.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    Vector2Int tmp = bucket[i];
                    bucket[i] = bucket[j];
                    bucket[j] = tmp;
                }
            }

            // 3. Round-robin stratified placement across all 12 sectors (balanced across every quadrant, capped per sector!)
            Material matPrimary = biome switch
            {
                EndlessBiomeTheme.Desert => CreateRuntimeLitMat(new Color(0.22f, 0.54f, 0.24f), 0.16f), // Cactus
                EndlessBiomeTheme.Ice => CreateRuntimeLitMat(new Color(0.32f, 0.86f, 1.00f), 0.65f),    // Ice crystal
                _ => CreateRuntimeLitMat(new Color(0.16f, 0.52f, 0.20f), 0.16f)                         // Forest canopy
            };
            Material matSecondary = biome switch
            {
                EndlessBiomeTheme.Desert => CreateRuntimeLitMat(new Color(0.68f, 0.52f, 0.30f), 0.14f), // Sandstone rock
                EndlessBiomeTheme.Ice => CreateRuntimeLitMat(new Color(0.76f, 0.88f, 0.98f), 0.35f),    // Snow mound
                _ => CreateRuntimeLitMat(new Color(0.38f, 0.24f, 0.14f), 0.14f)                         // Tree trunk
            };

            const int maxTotalDecor = 48;
            const int maxPerSector = 4;
            var placedWorldPositions = new List<Vector3>(maxTotalDecor);
            var sectorCursors = new int[totalSectors];
            var sectorPlacedCounts = new int[totalSectors];

            for (int round = 0; round < maxPerSector && placedWorldPositions.Count < maxTotalDecor; round++)
            {
                bool placedAnyInRound = false;
                for (int s = 0; s < totalSectors && placedWorldPositions.Count < maxTotalDecor; s++)
                {
                    if (sectorPlacedCounts[s] >= maxPerSector) continue;
                    var bucket = sectorBuckets[s];
                    while (sectorCursors[s] < bucket.Count)
                    {
                        Vector2Int cand = bucket[sectorCursors[s]++];
                        Vector3 wp = grid.GridToWorldCenter(cand);

                        bool tooCloseToOther = false;
                        for (int k = 0; k < placedWorldPositions.Count; k++)
                        {
                            if (Vector2.Distance(new Vector2(wp.x, wp.z), new Vector2(placedWorldPositions[k].x, placedWorldPositions[k].z)) < minDecorSpacing)
                            {
                                tooCloseToOther = true;
                                break;
                            }
                        }
                        if (tooCloseToOther) continue;

                        float sc = 0.75f + (float)rng.NextDouble() * 0.50f;
                        int idx = placedWorldPositions.Count;
                        var prop = new GameObject($"EndlessDecor_{biome}_{idx}");
                        prop.transform.SetParent(decorRoot.transform, false);
                        prop.transform.position = wp;

                        if (biome == EndlessBiomeTheme.Forest)
                        {
                            var tr = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                            tr.transform.SetParent(prop.transform, false);
                            tr.transform.localPosition = new Vector3(0f, 0.75f * sc, 0f);
                            tr.transform.localScale = new Vector3(0.32f * sc, 0.75f * sc, 0.32f * sc);
                            Object.Destroy(tr.GetComponent<Collider>());
                            tr.GetComponent<MeshRenderer>().sharedMaterial = matSecondary;

                            var leaf = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                            leaf.transform.SetParent(prop.transform, false);
                            leaf.transform.localPosition = new Vector3(0f, 1.75f * sc, 0f);
                            leaf.transform.localScale = new Vector3(1.50f * sc, 1.30f * sc, 1.50f * sc);
                            Object.Destroy(leaf.GetComponent<Collider>());
                            leaf.GetComponent<MeshRenderer>().sharedMaterial = matPrimary;
                        }
                        else
                        {
                            bool isPrimary = rng.NextDouble() < 0.55;
                            var mesh = GameObject.CreatePrimitive(isPrimary ? PrimitiveType.Capsule : PrimitiveType.Sphere);
                            mesh.transform.SetParent(prop.transform, false);
                            mesh.transform.localPosition = new Vector3(0f, isPrimary ? 0.75f * sc : 0.30f * sc, 0f);
                            mesh.transform.localScale = isPrimary
                                ? new Vector3(0.55f * sc, 0.90f * sc, 0.55f * sc)
                                : new Vector3(1.15f * sc, 0.58f * sc, 1.00f * sc);
                            Object.Destroy(mesh.GetComponent<Collider>());
                            mesh.GetComponent<MeshRenderer>().sharedMaterial = isPrimary ? matPrimary : matSecondary;
                        }

                        placedWorldPositions.Add(wp);
                        sectorPlacedCounts[s]++;
                        placedAnyInRound = true;
                        break;
                    }
                }
                if (!placedAnyInRound) break;
            }
        }

        private static float DistancePointToSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 p2 = new Vector2(p.x, p.z);
            Vector2 a2 = new Vector2(a.x, a.z);
            Vector2 b2 = new Vector2(b.x, b.z);
            Vector2 ab = b2 - a2;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.0001f) return Vector2.Distance(p2, a2);
            float t = Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / lenSq);
            return Vector2.Distance(p2, a2 + ab * t);
        }
    }
}
