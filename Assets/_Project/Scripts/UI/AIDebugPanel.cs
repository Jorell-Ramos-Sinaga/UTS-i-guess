using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Crystalforge.Gameplay;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.CameraSystem;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Endless;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Progression;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.UI;
using Crystalforge.Gameplay.Waves;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Final Polished AI Debug & PCG Control Center (F1):
/// - Solid non-transparent dark UI background (alpha = 1.0) with crisp borders & high contrast over all biomes.
/// - 6 organized tabs: [Visuals] [PCG] [Waves & Spawn] [AI States] [Economy] [Sim]
/// - Runtime Game-View Show Path overlay & Tower Attack Range Rings.
/// - Live AI State (FSM / behavior state) monitor for EVERY active enemy, tower, soldier & Wave/Endless PCG system,
///   plus click-to-inspect in 3D world.
/// - All-Biome Enemy Spawner (all 23 enemies across Act I Forest, Act II Desert, Act III Ice) on any active map.
/// </summary>
public class AIDebugPanel : MonoBehaviour
{
    public static AIDebugPanel Instance { get; private set; }

    [Header("Debug Settings")]
    [SerializeField] private bool debugModeActive = false;
    [SerializeField] private KeyCode toggleKey = KeyCode.F1;

    private static readonly string[] TabNames = { "Visuals", "PCG", "Waves & Spawn", "AI States", "Economy", "Sim" };
    private static readonly string[] BiomeFilterNames = { "All (23)", "Act I Forest", "Act II Desert", "Act III Ice" };

    // Control state
    private int activeTab = 0;
    private int spawnerBiomeFilter = 0; // 0=All, 1=Forest, 2=Desert, 3=Ice
    private int spawnerBatchCount = 1;
    private int spawnerRouteIndex = 0;
    private int pcgSeed = 1001;
    private float pcgDecorDensity = 1.0f;
    private float pcgMinEndpointCells = PedestalPlacementUtility.DefaultMinEndpointCells;
    private bool showPathOverlay = false;
    private bool showTowerRangesOverlay = false;
    private bool pedestalsHiddenDebug = false;
    private bool hideHealthBarsDebug = false;
    private bool baseGodMode = false;
    private float enemySpeedMultiplier = 1.0f;
    private string statusMessage = "Press F1 to toggle AI Debug & PCG Control Center.";
    private Vector2 scrollPos;
    private PedestalAuditReport lastAudit;
    private bool hasAudit;

    // Runtime Game-View Visualizers
    private GameObject pathOverlayRoot;
    private GameObject rangeRingsRoot;
    private Material overlayLineMat;

    // Click-to-inspect selection
    private GameObject selectedEntity;

    // Solid opaque textures & GUIStyles (alpha = 1.0 for crisp readability over any terrain)
    private Texture2D solidBgTex;
    private Texture2D solidBorderTex;
    private Texture2D solidCardTex;
    private Texture2D solidBtnTex;
    private Texture2D solidBtnHoverTex;
    private Texture2D solidTabActiveTex;
    private Texture2D solidToggleOnTex;
    private Texture2D solidToggleOffTex;
    private GUIStyle panelBoxStyle;
    private GUIStyle cardBoxStyle;
    private GUIStyle headerStyle;
    private GUIStyle subHeaderStyle;
    private GUIStyle labelStyle;
    private GUIStyle smallLabelStyle;
    private GUIStyle buttonStyle;
    private GUIStyle activeTabStyle;
    private GUIStyle toggleBtnStyle;
    private Rect panelRect;
    private Rect toggleBtnRect;

    public bool IsDebugMode => debugModeActive;
    public bool IsShowPathEnabled => showPathOverlay;
    public bool IsTowerRangesEnabled => showTowerRangesOverlay;
    public bool IsBaseGodMode => baseGodMode;
    public bool IsOpaqueBackgroundReady => solidBgTex != null;
    public Rect PanelRect => panelRect;
    public Rect ToggleBtnRect => toggleBtnRect;
    public int ActiveTab => activeTab;
    public int PcgSeed => pcgSeed;
    public float PcgDecorDensity => pcgDecorDensity;
    public bool HasSelectedNPC => selectedEntity != null;
    public bool WasNpcClickedThisFrame { get; private set; }
    public string StatusMessage => statusMessage;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoInitialize()
    {
        if (Instance == null && FindFirstObjectByType<AIDebugPanel>() == null)
        {
            GameObject go = new GameObject("[AIDebugManager]");
            go.AddComponent<AIDebugPanel>();
            DontDestroyOnLoad(go);
        }
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
        overlayLineMat = new Material(Shader.Find("Sprites/Default"));
        EnsureSolidTextures();
    }

    private void Update()
    {
        WasNpcClickedThisFrame = false;

        if (!IsOnGameplayScene())
        {
            if (debugModeActive) debugModeActive = false;
            if (pathOverlayRoot != null) Destroy(pathOverlayRoot);
            if (rangeRingsRoot != null) Destroy(rangeRingsRoot);
            return;
        }

        if (WasToggleKeyPressed())
        {
            SetDebugMode(!debugModeActive);
        }

        if (debugModeActive)
        {
            HandleDebugEntityClickSelection();
        }

        if (baseGodMode)
        {
            var baseHp = FindAnyObjectByType<PlayerBaseHealth>();
            if (baseHp != null && baseHp.CurrentHp < baseHp.MaxHp)
            {
                baseHp.HealBase(baseHp.MaxHp);
            }
        }

        if (showTowerRangesOverlay)
        {
            RefreshTowerRangeRings();
        }
    }

    public void SetDebugMode(bool active)
    {
        debugModeActive = active;
        if (debugModeActive) RunPedestalAudit();
        else Deselect();
    }

    public void SelectTab(int tabIndex)
    {
        activeTab = Mathf.Clamp(tabIndex, 0, TabNames.Length - 1);
    }

    public void Deselect()
    {
        selectedEntity = null;
    }

    private void HandleDebugEntityClickSelection()
    {
        bool clicked = false;
        Vector2 screenPos = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            clicked = true;
            screenPos = Mouse.current.position.ReadValue();
        }
#else
        if (Input.GetMouseButtonDown(0))
        {
            clicked = true;
            screenPos = Input.mousePosition;
        }
#endif
        if (!clicked) return;

        // Ignore clicks inside the debug panel or toggle button
        Vector2 guiPos = new Vector2(screenPos.x, Screen.height - screenPos.y);
        if (panelRect.Contains(guiPos) || toggleBtnRect.Contains(guiPos)) return;

        Camera cam = Camera.main;
        if (cam == null) return;
        Ray ray = cam.ScreenPointToRay(screenPos);
        if (Physics.Raycast(ray, out RaycastHit hit, 300f))
        {
            var enemy = hit.collider.GetComponentInParent<EnemyBase>();
            if (enemy != null) { selectedEntity = enemy.gameObject; WasNpcClickedThisFrame = true; return; }
            var soldier = hit.collider.GetComponentInParent<BarrackSoldier>();
            if (soldier != null) { selectedEntity = soldier.gameObject; WasNpcClickedThisFrame = true; return; }
            var tower = hit.collider.GetComponentInParent<TowerBase>();
            if (tower != null) { selectedEntity = tower.gameObject; WasNpcClickedThisFrame = true; return; }
        }
    }

    // =========================================================================
    // LIVE AI STATE COMPUTATION (ENEMIES, TOWERS, SOLDIERS, SYSTEM)
    // =========================================================================

    public static string GetEnemyAIState(EnemyBase enemy)
    {
        if (enemy == null) return "NULL";
        if (!enemy.IsAlive) return "DEAD";
        var mv = enemy.Movement;
        var st = enemy.Stats;

        string primary;
        var act3 = enemy.GetComponent<ActIIIEnemyAbilityController>();
        if (act3 != null && act3.IsIceBombTargetingOffPathTower && act3.IceBombLockedTower != null)
            primary = $"TARGETING_OFFPATH_TOWER -> {act3.IceBombLockedTower.name}";
        else if (mv != null && mv.HasReachedBase) primary = "REACHED_BASE";
        else if (mv != null && mv.CurrentAttackTarget != null) primary = "ATTACKING_BLOCKER";
        else if (mv != null && mv.IsBlockedByObstruction) primary = "BLOCKED";
        else if (mv != null && mv.IsMoving) primary = $"MOVING (WP {mv.CurrentWaypointIndex}/{mv.WaypointCount})";
        else primary = "SPAWNED / IDLE";

        var mods = new List<string>(4);
        if (mv != null && mv.IsSlowed) mods.Add($"SLOW {Mathf.RoundToInt(mv.ActiveSlowFraction * 100f)}%");
        if (mv != null && mv.IsSpeedBoosted) mods.Add($"HASTE {mv.ActiveSpeedBoostMultiplier:0.0}x");
        if (st != null && st.Defense > 0.1f) mods.Add($"DEF {Mathf.RoundToInt(st.Defense)}");
        if (enemy.Definition != null && enemy.Definition.Category == EnemyCategory.Boss) mods.Add("BOSS");

        return mods.Count > 0 ? $"{primary} [{string.Join(", ", mods)}]" : primary;
    }

    public static string GetTowerAIState(TowerBase tower)
    {
        if (tower == null) return "NULL";
        var barrack = tower.GetComponent<Crystalforge.Gameplay.Towers.BarrackTower>();
        if (barrack != null)
        {
            return $"GARRISON (Lv{tower.CurrentLevel}, HP {Mathf.CeilToInt(barrack.CurrentHp)}/{Mathf.CeilToInt(barrack.MaxHp)}, Soldiers {barrack.ActiveSoldierCount})";
        }
        var combat = tower.GetComponent<TowerCombatController>();
        if (combat != null)
        {
            string mode = combat.CurrentTarget != null && combat.CurrentTarget.IsAlive
                ? $"ATTACKING -> {combat.CurrentTarget.name}"
                : "SCANNING / IDLE";
            return $"{mode} (Lv{tower.CurrentLevel}, R={combat.AttackRange:0.0}, DMG={combat.AttackDamage:0.0})";
        }
        return $"ACTIVE_SUPPORT (Lv{tower.CurrentLevel})";
    }

    public static string GetSoldierAIState(BarrackSoldier soldier)
    {
        if (soldier == null) return "NULL";
        string tgt = soldier.CurrentTarget != null && soldier.CurrentTarget.IsAlive ? $" -> {soldier.CurrentTarget.name}" : "";
        return $"{soldier.State.ToString().ToUpperInvariant()}{tgt} (HP {Mathf.CeilToInt(soldier.CurrentHp)}/{Mathf.CeilToInt(soldier.MaxHp)})";
    }

    public string GetLiveAIStateSummary()
    {
        var sb = new StringBuilder();
        var wm = FindAnyObjectByType<WaveManager>();
        sb.Append($"WaveAI={(wm != null ? wm.State.ToString() : "None")}");
        if (EndlessModeSessionController.IsSessionActive)
        {
            var tier = EndlessModeSessionController.CurrentDifficultyTier;
            string reliefStr = tier.IsReliefShift ? "RELIEF_ACTIVE" : $"ReliefIn={tier.ShiftsUntilNextRelief}";
            sb.Append($"|Endless={EndlessModeSessionController.ActiveMode}(Win={EndlessModeSessionController.EndlessWinCount},Br={tier.TargetBranches},Ped={EndlessModeSessionController.LastActivePedestalCount}/{tier.TargetPedestals},MinPath={EndlessModeSessionController.LastBuiltMinPathTiles}t,Budget={EndlessModeSessionController.LastBudgetSnapshot.EffectiveWeightBudget},{reliefStr})");
        }

        var enemies = EnemyBase.ActiveEnemies;
        sb.Append($"|Enemies={(enemies != null ? enemies.Count : 0)}");
        if (enemies != null && enemies.Count > 0 && enemies[0] != null)
            sb.Append($"[0:{GetEnemyAIState(enemies[0])}]");

        var towers = FindObjectsByType<TowerBase>();
        sb.Append($"|Towers={towers.Length}");
        if (towers.Length > 0 && towers[0] != null)
            sb.Append($"[0:{GetTowerAIState(towers[0])}]");

        var soldiers = BarrackSoldier.ActiveSoldiers;
        sb.Append($"|Soldiers={(soldiers != null ? soldiers.Count : 0)}");
        if (soldiers != null && soldiers.Count > 0 && soldiers[0] != null)
            sb.Append($"[0:{GetSoldierAIState(soldiers[0])}]");

        return sb.ToString();
    }

    // =========================================================================
    // RUNTIME PATH OVERLAY & TOWER RANGE RINGS (VISIBLE IN GAME VIEW)
    // =========================================================================

    public bool ToggleShowPath(bool? forceState = null)
    {
        showPathOverlay = forceState.HasValue ? forceState.Value : !showPathOverlay;
        RebuildPathOverlay();
        statusMessage = $"Show Path Overlay: {(showPathOverlay ? "ON" : "OFF")}.";
        return showPathOverlay;
    }

    public bool ToggleTowerRanges(bool? forceState = null)
    {
        showTowerRangesOverlay = forceState.HasValue ? forceState.Value : !showTowerRangesOverlay;
        var towers = FindObjectsByType<TowerCombatController>();
        for (int i = 0; i < towers.Length; i++) if (towers[i] != null) towers[i].ShowRangeGizmo = showTowerRangesOverlay;
        if (showTowerRangesOverlay) RefreshTowerRangeRings();
        else if (rangeRingsRoot != null) { Destroy(rangeRingsRoot); rangeRingsRoot = null; }
        statusMessage = $"Tower Range Rings: {(showTowerRangesOverlay ? "ON" : "OFF")}.";
        return showTowerRangesOverlay;
    }

    private void RebuildPathOverlay()
    {
        if (pathOverlayRoot != null) { pathOverlayRoot.SetActive(false); Destroy(pathOverlayRoot); pathOverlayRoot = null; }
        if (!showPathOverlay) return;

        var topo = FindAnyObjectByType<MapPathTopology>();
        if (topo == null) return;

        pathOverlayRoot = new GameObject("[AIDebug_PathOverlay]");
        var routes = topo.GetAllRoutes();
        Color[] routeColors =
        {
            new Color(0.15f, 0.95f, 1.00f, 0.95f),
            new Color(1.00f, 0.85f, 0.20f, 0.95f),
            new Color(1.00f, 0.42f, 0.82f, 0.95f),
            new Color(0.45f, 1.00f, 0.45f, 0.95f)
        };

        for (int r = 0; r < routes.Count; r++)
        {
            var route = routes[r];
            if (route == null) continue;
            var pts = route.GetWaypointPositions();
            if (pts == null || pts.Count < 2) continue;

            var lineGo = new GameObject($"PathLine_Route_{r}");
            lineGo.transform.SetParent(pathOverlayRoot.transform, false);
            var lr = lineGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = pts.Count;
            lr.startWidth = 0.42f;
            lr.endWidth = 0.42f;
            lr.material = overlayLineMat;
            Color col = routeColors[r % routeColors.Length];
            lr.startColor = col;
            lr.endColor = col;

            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 p = new Vector3(pts[i].x, 0.32f, pts[i].z);
                lr.SetPosition(i, p);

                var wp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                wp.name = $"WP_{r}_{i}";
                wp.transform.SetParent(lineGo.transform, false);
                wp.transform.position = p;
                float s = (i == 0 || i == pts.Count - 1) ? 0.95f : 0.50f;
                wp.transform.localScale = new Vector3(s, s, s);
                Destroy(wp.GetComponent<Collider>());
                var rend = wp.GetComponent<MeshRenderer>();
                rend.material = new Material(overlayLineMat);
                rend.material.color = i == 0 ? new Color(1f, 0.22f, 0.18f) : (i == pts.Count - 1 ? new Color(0.18f, 0.86f, 1f) : col);
            }
        }
    }

    private void RefreshTowerRangeRings()
    {
        if (rangeRingsRoot != null) Destroy(rangeRingsRoot);
        var towers = FindObjectsByType<TowerCombatController>();
        if (towers.Length == 0) return;

        rangeRingsRoot = new GameObject("[AIDebug_TowerRanges]");
        for (int i = 0; i < towers.Length; i++)
        {
            var t = towers[i];
            if (t == null) continue;
            var go = new GameObject($"RangeRing_{i}");
            go.transform.SetParent(rangeRingsRoot.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.positionCount = 48;
            lr.startWidth = 0.16f;
            lr.endWidth = 0.16f;
            lr.material = overlayLineMat;
            Color c = new Color(0.25f, 0.92f, 1f, 0.85f);
            lr.startColor = c;
            lr.endColor = c;
            float rad = Mathf.Max(0.5f, t.AttackRange);
            Vector3 center = t.transform.position;
            for (int p = 0; p < 48; p++)
            {
                float a = p * Mathf.PI * 2f / 48f;
                lr.SetPosition(p, new Vector3(center.x + Mathf.Cos(a) * rad, 0.28f, center.z + Mathf.Sin(a) * rad));
            }
        }
    }

    // =========================================================================
    // PUBLIC PROGRAMMATIC API (PCG, PEDESTALS, ALL-BIOME SPAWNER, ECONOMY, SIM)
    // =========================================================================

    public PedestalAuditReport RunPedestalAudit(bool autoResolve = false)
    {
        var grid = FindAnyObjectByType<ArenaGrid>();
        var topo = FindAnyObjectByType<MapPathTopology>();
        var sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
        int maxAllowed = EndlessModeSessionController.IsSessionActive
            ? EndlessModeSessionController.CurrentDifficultyTier.TargetPedestals
            : PedestalPlacementUtility.MaxPedestalsPerLevel;
        lastAudit = PedestalPlacementUtility.AuditAllActivePedestals(grid, topo, sync, pcgMinEndpointCells, maxAllowed);
        hasAudit = true;

        if (autoResolve && !lastAudit.IsClean)
        {
            PedestalPlacementUtility.RedistributeOrSpawnPedestalsCleanly(
                grid, topo, sync, maxAllowed,
                allowCloneAdditionalSlots: EndlessModeSessionController.IsSessionActive,
                minEndpointCells: pcgMinEndpointCells,
                seedOffset: pcgSeed);
            lastAudit = PedestalPlacementUtility.AuditAllActivePedestals(grid, topo, sync, pcgMinEndpointCells, maxAllowed);
            statusMessage = $"Auto-resolved overlaps! Active: {lastAudit.TotalPedestals}/{maxAllowed} | Errors: {lastAudit.TotalErrors}";
        }
        else
        {
            statusMessage = lastAudit.IsClean
                ? $"Audit CLEAN: {lastAudit.TotalPedestals}/{maxAllowed} pedestals, 0 errors."
                : $"Audit found {lastAudit.TotalErrors} error(s) (Path={lastAudit.PathOverlapErrors}, Far={lastAudit.NotPathAdjacentErrors}, Endpoint={lastAudit.EndpointTooCloseErrors}).";
        }
        return lastAudit;
    }

    public PedestalAuditReport RunRedistributePedestals()
    {
        pcgSeed = (pcgSeed * 1103515245 + 12345) & 0x7fffffff;
        var grid = FindAnyObjectByType<ArenaGrid>();
        var topo = FindAnyObjectByType<MapPathTopology>();
        var sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
        int maxAllowed = EndlessModeSessionController.IsSessionActive
            ? EndlessModeSessionController.CurrentDifficultyTier.TargetPedestals
            : PedestalPlacementUtility.MaxPedestalsPerLevel;
        PedestalPlacementUtility.RedistributeOrSpawnPedestalsCleanly(
            grid, topo, sync, maxAllowed,
            allowCloneAdditionalSlots: EndlessModeSessionController.IsSessionActive,
            minEndpointCells: pcgMinEndpointCells,
            seedOffset: pcgSeed);
        lastAudit = PedestalPlacementUtility.AuditAllActivePedestals(grid, topo, sync, pcgMinEndpointCells, maxAllowed);
        hasAudit = true;
        statusMessage = $"Redistributed {lastAudit.TotalPedestals}/{maxAllowed} pedestals (seed {pcgSeed}) | Errors: {lastAudit.TotalErrors}";
        return lastAudit;
    }

    public int RunPcgReseedDecor(int newSeed, float density = 1.0f)
    {
        pcgSeed = newSeed;
        pcgDecorDensity = Mathf.Clamp(density, 0.2f, 1.5f);
        var rng = new System.Random(pcgSeed);
        int toggled = 0;

        string[] decorRoots = { "DECOR_3D_DesertGround", "DECOR_3D_IceGround", "DECOR_3D_ForestInterior", "DECOR_3D_Environment", "DECOR_3D_GrassTufts" };
        for (int r = 0; r < decorRoots.Length; r++)
        {
            GameObject root = GameObject.Find(decorRoots[r]);
            if (root == null) continue;
            for (int c = 0; c < root.transform.childCount; c++)
            {
                Transform ch = root.transform.GetChild(c);
                if (ch == null) continue;
                bool keep = rng.NextDouble() <= pcgDecorDensity;
                ch.gameObject.SetActive(keep);
                if (keep)
                {
                    Vector3 e = ch.localEulerAngles;
                    ch.localEulerAngles = new Vector3(e.x, (float)(rng.NextDouble() * 360.0), e.z);
                }
                toggled++;
            }
        }

        var topo = FindAnyObjectByType<MapPathTopology>();
        if (topo != null)
        {
            var routes = topo.GetAllRoutes();
            for (int i = 0; i < routes.Count; i++)
            {
                if (routes[i] == null) continue;
                PedestalPlacementUtility.ClearOverlappingDecorAt(routes[i].SpawnPosition, 2.8f);
                PedestalPlacementUtility.ClearOverlappingDecorAt(routes[i].BasePosition, 2.8f);
            }
        }
        var slots = FindObjectsByType<TowerPedestalSlot>();
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null) PedestalPlacementUtility.ClearOverlappingDecorAt(slots[i].transform.position, 2.15f);

        statusMessage = $"PCG Decor re-seeded (seed={pcgSeed}, density={pcgDecorDensity:0.00}, items={toggled}).";
        return toggled;
    }

    public int AddDebugCoins(int amount)
    {
        var wallet = FindAnyObjectByType<CoinWallet>();
        if (wallet == null) { statusMessage = "CoinWallet not found."; return 0; }
        wallet.AddCoins(amount, CoinSource.WaveClear, "AIDebugPanel");
        statusMessage = $"Added +{amount} Coins (Total: {wallet.CurrentCoins}).";
        return wallet.CurrentCoins;
    }

    public int HealOrDamageBase(int deltaHp)
    {
        var baseHp = FindAnyObjectByType<PlayerBaseHealth>();
        if (baseHp == null) { statusMessage = "PlayerBaseHealth not found."; return 0; }
        if (deltaHp >= 0) baseHp.HealBase(deltaHp);
        else baseHp.ApplyLeakDamage(-deltaHp);
        statusMessage = $"Base HP updated: {baseHp.CurrentHp}/{baseHp.MaxHp}.";
        return baseHp.CurrentHp;
    }

    /// <summary>
    /// Immediately triggers defeat to test/demo Loss-Streak DDA (lower wave weight + bonus starting coin on retry).
    /// </summary>
    public bool TriggerForceLose()
    {
        baseGodMode = false;
        if (!GearProgressionService.HasActiveSlot) GearProgressionService.SelectSlot(0, createIfMissing: true);

        var baseHp = FindAnyObjectByType<PlayerBaseHealth>();
        if (baseHp == null)
        {
            statusMessage = "Force Lose failed: PlayerBaseHealth not found.";
            return false;
        }

        baseHp.ApplyLeakDamage(Mathf.Max(9999, baseHp.CurrentHp + 10));
        string scene = gameObject.scene.name;
        var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        int streak = EndlessModeSessionController.IsSessionActive
            ? GearProgressionService.GetEndlessLossStreak(EndlessModeSessionController.ActiveMode)
            : GearProgressionService.GetLevelLossStreak(activeScene);
        int bonus = GearProgressionService.GetActiveDdaBonusStartingCoins(activeScene,
            EndlessModeSessionController.IsSessionActive ? (EndlessModeId?)EndlessModeSessionController.ActiveMode : null);
        statusMessage = $"FORCE LOSE triggered! LossStreak={streak} | Next Retry Bonus=+{bonus} Coins.";
        return true;
    }

    /// <summary>
    /// Immediately triggers level Victory to test/demo win-triggered map + path regeneration and weight boost.
    /// </summary>
    public bool TriggerForceWin()
    {
        if (!GearProgressionService.HasActiveSlot) GearProgressionService.SelectSlot(0, createIfMissing: true);
        var lcc = FindAnyObjectByType<Crystalforge.Gameplay.Level.LevelCompletionController>();
        if (lcc == null)
        {
            statusMessage = "Force Win failed: LevelCompletionController not found.";
            return false;
        }
        lcc.ForceTriggerVictoryForDebug();
        if (showPathOverlay) RebuildPathOverlay();
        if (EndlessModeSessionController.IsSessionActive)
        {
            statusMessage = $"ENDLESS FORCE WIN -> Direct shift to Win #{EndlessModeSessionController.EndlessWinCount + 1} (No Victory Screen; clearing towers & applying carryover gold).";
        }
        else
        {
            string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            int winBonus = GearProgressionService.GetLevelWinWeightBonus(activeScene);
            statusMessage = $"CAMPAIGN FORCE WIN! Layout preserved | WinBonus=+{winBonus} | LossStreak=0.";
        }
        return true;
    }

    /// <summary>
    /// Triggers a full from-scratch Endless PCG map shift using the brief freeze/loading overlay coroutine.
    /// </summary>
    public void TriggerForceEndlessShiftWithOverlay(Action<PedestalAuditReport> onCompleted = null)
    {
        var sp = FindAnyObjectByType<EnemySpawner>();
        EndlessModeSessionController.TriggerMapShiftWithOverlay(
            sp != null ? sp.Database : null,
            seed: null,
            onCompleted: rep =>
            {
                lastAudit = rep;
                hasAudit = true;
                if (showPathOverlay) RebuildPathOverlay();
                var tier = EndlessModeSessionController.CurrentDifficultyTier;
                string rel = tier.IsReliefShift ? "RELIEF" : $"RelIn={tier.ShiftsUntilNextRelief}";
                statusMessage = $"Endless Win/Shift #{EndlessModeSessionController.EndlessWinCount} ({rel}) -> {EndlessModeSessionController.ActiveBiome} | Lanes={EndlessPcgArenaBuilder.LastBuiltBranchCount}/{tier.TargetBranches} | Peds={rep.TotalPedestals}/{tier.TargetPedestals} | Path>={EndlessModeSessionController.LastBuiltMinPathTiles}t | Gold={EndlessModeSessionController.LastComputedStartingGold} | Err={rep.TotalErrors}";
                onCompleted?.Invoke(rep);
            });
    }

    public string GetWeightAndDdaTelemetrySummary()
    {
        string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        var wm = FindAnyObjectByType<WaveManager>();
        var topo = FindAnyObjectByType<MapPathTopology>();
        var wallet = FindAnyObjectByType<CoinWallet>();
        int branches = topo != null && topo.GetAllRoutes() != null ? topo.GetAllRoutes().Count : 1;

        if (EndlessModeSessionController.IsSessionActive)
        {
            var snap = EndlessModeSessionController.LastBudgetSnapshot;
            var tier = EndlessModeSessionController.CurrentDifficultyTier;
            int streak = GearProgressionService.GetEndlessLossStreak(EndlessModeSessionController.ActiveMode);
            float redPct = GearProgressionService.GetEndlessDefeatWeightReductionFraction(EndlessModeSessionController.ActiveMode) * 100f;
            int coinsNow = wallet != null ? wallet.CurrentCoins : 0;
            string reliefStatus = tier.IsReliefShift
                ? "RELIEF ACTIVE (4th Win Dip)"
                : $"Next Relief in {tier.ShiftsUntilNextRelief} win(s)";
            int activePeds = FindObjectsByType<TowerPedestalSlot>().Length;
            return $"Endless({EndlessModeSessionController.ActiveMode})|WinCount={EndlessModeSessionController.EndlessWinCount}|Biome={EndlessModeSessionController.ActiveBiome}|Gold={coinsNow} (LastCarry={EndlessModeSessionController.LastComputedStartingGold})|Pedestals={activePeds}/{tier.TargetPedestals}|Lanes={branches}/{tier.TargetBranches}|MinPath={EndlessModeSessionController.LastBuiltMinPathTiles}t|TierWt={tier.BaseTierWeight}|EffWt={snap.EffectiveWeightBudget}|{reliefStatus}|NextShiftIn={EndlessModeSessionController.WavesUntilNextShift}w|Streak={streak}|DDA=-{redPct:0.#}%";
        }
        else
        {
            var act = WaveManager.GetActiveActForScene(activeScene);
            int w = Mathf.Max(1, wm != null && wm.CurrentWaveNumber > 0 ? wm.CurrentWaveNumber : 1);
            int baseWt = EndlessModeConfig.EvaluateActWaveBudget(act, w);
            int wins = GearProgressionService.GetLevelWinCount(activeScene);
            int winBonus = GearProgressionService.GetLevelWinWeightBonus(activeScene);
            int streak = GearProgressionService.GetLevelLossStreak(activeScene);
            float red = GearProgressionService.GetLevelDefeatWeightReductionFraction(activeScene);
            int effWt = WeightedWaveGenerator.ComputeEffectiveBudget(baseWt + winBonus, red, 1, GearProgressionService.Config.MinWaveBudgetFloorRatio);
            int bonusCoins = wallet != null && wallet.LastAppliedDdaBonusCoins > 0
                ? wallet.LastAppliedDdaBonusCoins
                : GearProgressionService.GetActiveDdaBonusStartingCoins(activeScene, null);
            string formula = act == EnemyAct.ActI_Verdant ? "30+5(w-1)" : (act == EnemyAct.ActII_Sunken ? "40+6(w-1)" : "50+7(w-1)");
            return $"Campaign({act} {formula})|W={w}|Br={branches}|BaseWt={baseWt}|WinBonus=+{winBonus}(Wins={wins})|EffWt={effWt}|Streak={streak}|DDA=-{red * 100f:0.#}%|BonusCoins=+{bonusCoins}";
        }
    }

    public float SetDebugTimeScale(float scale)
    {
        Time.timeScale = Mathf.Max(0f, scale);
        statusMessage = $"Time Scale set to {Time.timeScale:0.00}x.";
        return Time.timeScale;
    }

    public EnemyBase SpawnDebugEnemy(EnemyTypeId typeId, SpawnId? spawnOverride = null, int count = 1)
    {
        var spawner = FindAnyObjectByType<EnemySpawner>();
        if (spawner == null) { statusMessage = "EnemySpawner not found."; return null; }

        SpawnId targetSpawn = spawnOverride ?? GetSelectedSpawnId();
        int safeCount = Mathf.Clamp(count, 1, 10);
        EnemyBase lastSpawned = null;
        int okCount = 0;

        for (int i = 0; i < safeCount; i++)
        {
            var e = spawner.SpawnEnemy(typeId, targetSpawn);
            if (e != null)
            {
                if (e.Movement != null && Mathf.Abs(enemySpeedMultiplier - 1f) > 0.01f)
                    e.Movement.SetMoveSpeed(e.Movement.MoveSpeed * enemySpeedMultiplier);
                lastSpawned = e;
                okCount++;
            }
        }

        statusMessage = okCount > 0
            ? $"Spawned {okCount}x {typeId} on {targetSpawn} ({GetBiomeLabel(typeId)})."
            : $"Failed to spawn {typeId} on {targetSpawn}.";
        return lastSpawned;
    }

    private SpawnId GetSelectedSpawnId()
    {
        var topo = FindAnyObjectByType<MapPathTopology>();
        if (topo == null) return SpawnId.SpawnA;
        var routes = topo.GetAllRoutes();
        int count = Mathf.Clamp(routes != null ? routes.Count : 1, 1, 3);
        int idx = Mathf.Clamp(spawnerRouteIndex, 0, count - 1);
        return idx switch
        {
            1 => SpawnId.SpawnB,
            2 => SpawnId.SpawnC,
            _ => SpawnId.SpawnA
        };
    }

    public static string GetBiomeLabel(EnemyTypeId id)
    {
        int v = (int)id;
        if (v <= 5) return "Act I Forest";
        if (v <= 13) return "Act II Desert";
        return "Act III Ice";
    }

    private static List<EnemyTypeId> GetEnemiesForBiomeFilter(int filter)
    {
        var list = new List<EnemyTypeId>(23);
        foreach (EnemyTypeId id in Enum.GetValues(typeof(EnemyTypeId)))
        {
            int v = (int)id;
            if (filter == 0 ||
                (filter == 1 && v <= 5) ||
                (filter == 2 && v >= 6 && v <= 13) ||
                (filter == 3 && v >= 14))
            {
                list.Add(id);
            }
        }
        return list;
    }

    public int KillAllDebugEnemies()
    {
        var all = FindObjectsByType<EnemyBase>();
        int killed = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].IsAlive)
            {
                all[i].TakeDamage(999999f);
                killed++;
            }
        }
        statusMessage = $"Killed {killed} active enemies.";
        return killed;
    }

    // =========================================================================
    // SOLID NON-TRANSPARENT IMGUI RENDERING
    // =========================================================================

    private static Texture2D MakeSolidTex(Color col)
    {
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, new Color(col.r, col.g, col.b, 1.0f));
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private void EnsureSolidTextures()
    {
        if (solidBgTex == null) solidBgTex = MakeSolidTex(new Color(0.06f, 0.09f, 0.14f, 1f));
        if (solidBorderTex == null) solidBorderTex = MakeSolidTex(new Color(0.22f, 0.44f, 0.68f, 1f));
        if (solidCardTex == null) solidCardTex = MakeSolidTex(new Color(0.10f, 0.14f, 0.21f, 1f));
        if (solidBtnTex == null) solidBtnTex = MakeSolidTex(new Color(0.15f, 0.22f, 0.33f, 1f));
        if (solidBtnHoverTex == null) solidBtnHoverTex = MakeSolidTex(new Color(0.21f, 0.33f, 0.49f, 1f));
        if (solidTabActiveTex == null) solidTabActiveTex = MakeSolidTex(new Color(0.11f, 0.38f, 0.56f, 1f));
        if (solidToggleOnTex == null) solidToggleOnTex = MakeSolidTex(new Color(0.12f, 0.48f, 0.26f, 1f));
        if (solidToggleOffTex == null) solidToggleOffTex = MakeSolidTex(new Color(0.14f, 0.19f, 0.27f, 1f));
    }

    private void OnGUI()
    {
        if (!IsOnGameplayScene()) return;
        EnsureStyles();

        // Positioned on the LEFT side directly below the top-left HP/Coin/Wave HUD bar
        toggleBtnRect = new Rect(16f, 112f, 224f, 38f);
        float panelW = Mathf.Min(600f, Screen.width - 32f);
        float panelH = Mathf.Min(620f, Screen.height - 172f);
        panelRect = new Rect(16f, 156f, panelW, panelH);

        DrawToggleButton();
        if (debugModeActive) DrawControlCenterWindow();
    }

    private void EnsureStyles()
    {
        EnsureSolidTextures();
        if (panelBoxStyle != null) return;

        panelBoxStyle = new GUIStyle
        {
            normal = { background = solidBgTex, textColor = Color.white },
            padding = new RectOffset(10, 10, 10, 10)
        };
        cardBoxStyle = new GUIStyle
        {
            normal = { background = solidCardTex, textColor = Color.white },
            padding = new RectOffset(10, 10, 8, 8),
            margin = new RectOffset(0, 0, 5, 5)
        };
        headerStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 17,
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(0.45f, 0.94f, 1f, 1f) }
        };
        subHeaderStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(1f, 0.86f, 0.36f, 1f) }
        };
        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            richText = true,
            wordWrap = true,
            normal = { textColor = new Color(0.96f, 0.98f, 1f, 1f) }
        };
        smallLabelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 13,
            richText = true,
            wordWrap = true,
            normal = { textColor = new Color(0.90f, 0.94f, 0.98f, 1f) }
        };
        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            normal = { background = solidBtnTex, textColor = Color.white },
            hover = { background = solidBtnHoverTex, textColor = Color.white },
            active = { background = solidTabActiveTex, textColor = Color.white },
            padding = new RectOffset(8, 8, 5, 5)
        };
        activeTabStyle = new GUIStyle(buttonStyle)
        {
            fontSize = 13,
            normal = { background = solidTabActiveTex, textColor = new Color(0.55f, 0.98f, 1f, 1f) },
            hover = { background = solidTabActiveTex, textColor = Color.white }
        };
        toggleBtnStyle = new GUIStyle(buttonStyle)
        {
            fontSize = 14,
            normal = { background = solidToggleOffTex, textColor = Color.white }
        };
    }

    private void DrawToggleButton()
    {
        var st = new GUIStyle(toggleBtnStyle);
        st.normal.background = debugModeActive ? solidToggleOnTex : solidToggleOffTex;
        st.hover.background = debugModeActive ? solidToggleOnTex : solidBtnHoverTex;
        GUI.DrawTexture(new Rect(toggleBtnRect.x - 1f, toggleBtnRect.y - 1f, toggleBtnRect.width + 2f, toggleBtnRect.height + 2f), solidBorderTex);
        string text = debugModeActive ? "AI Debug: ON (F1)" : "AI Debug: OFF (F1)";
        if (GUI.Button(toggleBtnRect, text, st)) SetDebugMode(!debugModeActive);
    }

    private void DrawControlCenterWindow()
    {
        // Crisp 2px solid border + 100% opaque dark panel background
        GUI.DrawTexture(new Rect(panelRect.x - 2f, panelRect.y - 2f, panelRect.width + 4f, panelRect.height + 4f), solidBorderTex);
        GUI.DrawTexture(panelRect, solidBgTex);

        GUILayout.BeginArea(new Rect(panelRect.x + 12f, panelRect.y + 10f, panelRect.width - 24f, panelRect.height - 20f));

        GUILayout.BeginHorizontal();
        GUILayout.Label("AI DEBUG & PCG CONTROL CENTER", headerStyle);
        if (GUILayout.Button("X", buttonStyle, GUILayout.Width(30f), GUILayout.Height(24f))) SetDebugMode(false);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        GUILayout.BeginHorizontal();
        for (int i = 0; i < TabNames.Length; i++)
        {
            if (GUILayout.Button(TabNames[i], activeTab == i ? activeTabStyle : buttonStyle, GUILayout.Height(28f)))
            {
                activeTab = i;
                if (activeTab == 1) RunPedestalAudit();
            }
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        scrollPos = GUILayout.BeginScrollView(scrollPos, GUILayout.ExpandHeight(true));

        switch (activeTab)
        {
            case 0: DrawVisualsPathTab(); break;
            case 1: DrawPcgPedestalsTab(); break;
            case 2: DrawWavesAndAllBiomeSpawnerTab(); break;
            case 3: DrawLiveAIStatesTab(); break;
            case 4: DrawEconomyBaseTab(); break;
            case 5: DrawSimCombatTab(); break;
        }

        GUILayout.EndScrollView();
        GUILayout.Space(4f);

        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label($"<color=#9BE8FF>{statusMessage}</color>", smallLabelStyle);
        GUILayout.EndVertical();

        GUILayout.EndArea();
    }

    private void DrawVisualsPathTab()
    {
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("PATH & WORLD VISUALIZERS", subHeaderStyle);

        if (GUILayout.Button(showPathOverlay ? "Show Path Overlay: ON" : "Show Path Overlay: OFF", showPathOverlay ? activeTabStyle : buttonStyle, GUILayout.Height(34f)))
            ToggleShowPath();

        if (GUILayout.Button(showTowerRangesOverlay ? "Tower Attack Range Rings: ON" : "Tower Attack Range Rings: OFF", showTowerRangesOverlay ? activeTabStyle : buttonStyle, GUILayout.Height(32f)))
            ToggleTowerRanges();

        if (GUILayout.Button("Toggle Scene Grid / Waypoint Gizmos", buttonStyle, GUILayout.Height(28f)))
        {
            var dbg = FindAnyObjectByType<ArenaDebugVisualizer>();
            if (dbg != null) { dbg.ShowDebugVisualization = !dbg.ShowDebugVisualization; statusMessage = $"Scene Gizmos: {(dbg.ShowDebugVisualization ? "ON" : "OFF")}."; }
        }
        if (GUILayout.Button("Toggle Biome Weather VFX (Wind / Snow)", buttonStyle, GUILayout.Height(28f)))
        {
            var w = GameObject.Find("VFX_DesertWind") ?? GameObject.Find("VFX_Snowfall");
            if (w != null) { w.SetActive(!w.activeSelf); statusMessage = $"Weather VFX: {(w.activeSelf ? "ON" : "OFF")}."; }
            else statusMessage = "No weather VFX in this scene.";
        }
        if (GUILayout.Button("Toggle Outer Terrain Apron", buttonStyle, GUILayout.Height(28f)))
        {
            var ap = GameObject.Find("ENV_OuterGrassApron") ?? GameObject.Find("ENV_OuterTerrainApron");
            if (ap != null) { ap.SetActive(!ap.activeSelf); statusMessage = $"Outer Apron: {(ap.activeSelf ? "ON" : "OFF")}."; }
        }
        if (GUILayout.Button(hideHealthBarsDebug ? "Show Monster Red HP Bars" : "Hide Monster Red HP Bars", buttonStyle, GUILayout.Height(28f)))
        {
            hideHealthBarsDebug = !hideHealthBarsDebug;
            var bars = FindObjectsByType<EnemyHealthBar>();
            for (int i = 0; i < bars.Length; i++)
                if (bars[i] != null && bars[i].BarRoot != null) bars[i].BarRoot.gameObject.SetActive(!hideHealthBarsDebug);
            statusMessage = $"Monster HP Bars: {(hideHealthBarsDebug ? "HIDDEN" : "VISIBLE")}.";
        }
        GUILayout.EndVertical();
    }

    private void DrawPcgPedestalsTab()
    {
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("PCG DECORATION & SEED CONTROLS", subHeaderStyle);
        GUILayout.BeginHorizontal();
        GUILayout.Label($"Seed: <b>{pcgSeed}</b>", labelStyle, GUILayout.Width(110f));
        if (GUILayout.Button("-1", buttonStyle, GUILayout.Width(42f))) pcgSeed--;
        if (GUILayout.Button("+1", buttonStyle, GUILayout.Width(42f))) pcgSeed++;
        if (GUILayout.Button("Randomize", buttonStyle)) pcgSeed = UnityEngine.Random.Range(100, 99999);
        GUILayout.EndHorizontal();

        GUILayout.Label($"Decor Density: <b>{pcgDecorDensity:0.00}x</b>  |  Min Endpoint Dist: <b>{pcgMinEndpointCells:0.0} cells</b>", labelStyle);
        pcgDecorDensity = GUILayout.HorizontalSlider(pcgDecorDensity, 0.2f, 1.5f);
        pcgMinEndpointCells = GUILayout.HorizontalSlider(pcgMinEndpointCells, 3.2f, 5.5f);

        if (GUILayout.Button("Regenerate / Re-Seed PCG Decor", buttonStyle, GUILayout.Height(30f))) RunPcgReseedDecor(pcgSeed, pcgDecorDensity);
        if (EndlessModeSessionController.IsSessionActive)
        {
            if (GUILayout.Button($"Force Endless Map Shift Now (Next in {EndlessModeSessionController.WavesUntilNextShift}w)", activeTabStyle, GUILayout.Height(32f)))
            {
                TriggerForceEndlessShiftWithOverlay();
            }
        }
        GUILayout.EndVertical();

        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("PEDESTALS & ZERO-ERROR PLACEMENT AUDIT", subHeaderStyle);
        if (!hasAudit) RunPedestalAudit();

        string col = lastAudit.IsClean ? "#66FF88" : "#FF6666";
        int maxAllowedPeds = lastAudit.EffectiveMaxAllowed;
        GUILayout.Label($"<color={col}>Pedestals: {lastAudit.TotalPedestals}/{maxAllowedPeds} | Errors: {lastAudit.TotalErrors}</color>", labelStyle);
        GUILayout.Label($"Path Overlaps: {lastAudit.PathOverlapErrors} | Far/Non-Adj: {lastAudit.NotPathAdjacentErrors} | Near Spawn/Base: {lastAudit.EndpointTooCloseErrors} | MinEp: {lastAudit.MinEndpointDistance:0.0}u", smallLabelStyle);

        if (GUILayout.Button($"Re-Distribute Pedestals Evenly (Max {maxAllowedPeds})", buttonStyle, GUILayout.Height(30f))) RunRedistributePedestals();
        if (GUILayout.Button("Run Placement Audit & Auto-Fix Overlaps", buttonStyle, GUILayout.Height(28f))) RunPedestalAudit(autoResolve: true);
        if (GUILayout.Button(pedestalsHiddenDebug ? "Show Unoccupied Pedestals" : "Hide Unoccupied Pedestals", buttonStyle, GUILayout.Height(26f)))
        {
            pedestalsHiddenDebug = !pedestalsHiddenDebug;
            var slots = FindObjectsByType<TowerPedestalSlot>();
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] != null && slots[i].AttachedTower == null)
                { if (pedestalsHiddenDebug) slots[i].HideForTower(null); else slots[i].RestorePedestal(); }
        }
        GUILayout.EndVertical();
    }

    private void DrawWavesAndAllBiomeSpawnerTab()
    {
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("WAVE CONTROLS", subHeaderStyle);
        var wm = FindAnyObjectByType<WaveManager>();
        var active = EnemyBase.ActiveEnemies;
        GUILayout.Label($"Active Enemies: <b>{(active != null ? active.Count : 0)}</b>  |  Speed Mult: <b>{enemySpeedMultiplier:0.0}x</b>", labelStyle);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Start / Next Wave", buttonStyle, GUILayout.Height(30f)) && wm != null) { wm.TryStartNextWave(); statusMessage = "Started Next Wave."; }
        if (GUILayout.Button("Kill All", buttonStyle, GUILayout.Height(30f))) KillAllDebugEnemies();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Damage All (-50%)", buttonStyle, GUILayout.Height(26f)))
        {
            var list = FindObjectsByType<EnemyBase>();
            for (int i = 0; i < list.Length; i++) if (list[i] != null && list[i].IsAlive) list[i].TakeDamage(list[i].Stats.MaxHealth * 0.5f);
            statusMessage = "Damaged all active enemies by 50%.";
        }
        if (GUILayout.Button("Clear All Enemies", buttonStyle, GUILayout.Height(26f)))
        {
            var sp = FindAnyObjectByType<EnemySpawner>();
            if (sp != null) sp.ClearActiveEnemies();
            statusMessage = "Cleared all active enemies.";
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Speed:", smallLabelStyle, GUILayout.Width(50f));
        if (GUILayout.Button("0.5x", Mathf.Approximately(enemySpeedMultiplier, 0.5f) ? activeTabStyle : buttonStyle)) { enemySpeedMultiplier = 0.5f; }
        if (GUILayout.Button("1.0x", Mathf.Approximately(enemySpeedMultiplier, 1.0f) ? activeTabStyle : buttonStyle)) { enemySpeedMultiplier = 1.0f; }
        if (GUILayout.Button("2.0x", Mathf.Approximately(enemySpeedMultiplier, 2.0f) ? activeTabStyle : buttonStyle)) { enemySpeedMultiplier = 2.0f; }
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        // ALL-BIOME ENEMY SPAWNER
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("ALL-BIOME ENEMY SPAWNER (ACT I / II / III)", subHeaderStyle);

        GUILayout.BeginHorizontal();
        for (int b = 0; b < BiomeFilterNames.Length; b++)
        {
            if (GUILayout.Button(BiomeFilterNames[b], spawnerBiomeFilter == b ? activeTabStyle : buttonStyle, GUILayout.Height(26f)))
                spawnerBiomeFilter = b;
        }
        GUILayout.EndHorizontal();

        // Batch count & route branch selector
        GUILayout.BeginHorizontal();
        GUILayout.Label("Count:", smallLabelStyle, GUILayout.Width(46f));
        int[] counts = { 1, 3, 5 };
        for (int c = 0; c < counts.Length; c++)
        {
            if (GUILayout.Button($"{counts[c]}x", spawnerBatchCount == counts[c] ? activeTabStyle : buttonStyle, GUILayout.Width(38f)))
                spawnerBatchCount = counts[c];
        }
        GUILayout.Space(8f);
        GUILayout.Label("Route:", smallLabelStyle, GUILayout.Width(44f));
        var topo = FindAnyObjectByType<MapPathTopology>();
        int routeCount = topo != null && topo.GetAllRoutes() != null ? Mathf.Clamp(topo.GetAllRoutes().Count, 1, 4) : 1;
        string[] rLabels = { "A", "B", "C", "D" };
        for (int r = 0; r < routeCount; r++)
        {
            if (GUILayout.Button(rLabels[r], spawnerRouteIndex == r ? activeTabStyle : buttonStyle, GUILayout.Width(32f)))
                spawnerRouteIndex = r;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        var enemiesToShow = GetEnemiesForBiomeFilter(spawnerBiomeFilter);
        int cols = 3;
        for (int i = 0; i < enemiesToShow.Count; i += cols)
        {
            GUILayout.BeginHorizontal();
            for (int c = 0; c < cols; c++)
            {
                int idx = i + c;
                if (idx < enemiesToShow.Count)
                {
                    EnemyTypeId id = enemiesToShow[idx];
                    if (GUILayout.Button(id.ToString(), buttonStyle, GUILayout.Height(26f)))
                        SpawnDebugEnemy(id, GetSelectedSpawnId(), spawnerBatchCount);
                }
                else GUILayout.FlexibleSpace();
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndVertical();
    }

    private void DrawLiveAIStatesTab()
    {
        // 1. Live Weight, Shift & DDA Telemetry + Wave FSM State
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("WEIGHT, MAP SHIFT & LOSS-STREAK DDA TELEMETRY", subHeaderStyle);
        var wm = FindAnyObjectByType<WaveManager>();
        string wmState = wm != null ? $"{wm.State} (Wave {wm.CurrentWaveNumber}/{(wm.IsEndlessSessionActive ? "∞" : wm.TotalWaves.ToString())})" : "No WaveManager";
        GUILayout.Label($"Wave FSM: <b><color=#7FFFD4>{wmState}</color></b>", labelStyle);
        GUILayout.Label($"<color=#FFD966>{GetWeightAndDdaTelemetrySummary().Replace("|", "  |  ")}</color>", smallLabelStyle);
        GUILayout.EndVertical();

        // 2. Selected Entity Inspector
        if (selectedEntity != null)
        {
            GUILayout.BeginVertical(cardBoxStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"SELECTED AI: <color=#FFD966>{selectedEntity.name}</color>", subHeaderStyle);
            if (GUILayout.Button("Clear", buttonStyle, GUILayout.Width(54f))) Deselect();
            GUILayout.EndHorizontal();

            var se = selectedEntity.GetComponent<EnemyBase>();
            var st = selectedEntity.GetComponent<TowerBase>();
            var ss = selectedEntity.GetComponent<BarrackSoldier>();
            if (se != null)
                GUILayout.Label($"State: <b>{GetEnemyAIState(se)}</b>\nHP: {Mathf.CeilToInt(se.Stats.CurrentHealth)}/{Mathf.CeilToInt(se.Stats.MaxHealth)} | Speed: {se.Movement.EffectiveMoveSpeed:0.00}", smallLabelStyle);
            else if (st != null)
                GUILayout.Label($"State: <b>{GetTowerAIState(st)}</b>", smallLabelStyle);
            else if (ss != null)
                GUILayout.Label($"State: <b>{GetSoldierAIState(ss)}</b>", smallLabelStyle);
            GUILayout.EndVertical();
        }

        // 3. All Active Enemies AI States
        GUILayout.BeginVertical(cardBoxStyle);
        var enemies = EnemyBase.ActiveEnemies;
        int eCount = enemies != null ? enemies.Count : 0;
        GUILayout.Label($"ACTIVE ENEMIES AI ({eCount}) — Click to inspect", subHeaderStyle);
        if (eCount == 0)
        {
            GUILayout.Label("<color=#9AA6B8>No active enemies on the field.</color>", smallLabelStyle);
        }
        else
        {
            int maxShow = Mathf.Min(eCount, 24);
            for (int i = 0; i < maxShow; i++)
            {
                var e = enemies[i];
                if (e == null) continue;
                GUILayout.BeginHorizontal();
                string eName = e.Definition != null ? e.Definition.DisplayName : e.name;
                string hpStr = e.Stats != null ? $"{Mathf.CeilToInt(e.Stats.CurrentHealth)}/{Mathf.CeilToInt(e.Stats.MaxHealth)}" : "?";
                GUILayout.Label($"<b>{eName}</b> ({hpStr}) → <color=#7FFFD4>{GetEnemyAIState(e)}</color>", smallLabelStyle);
                if (GUILayout.Button("Sel", buttonStyle, GUILayout.Width(38f), GUILayout.Height(20f))) selectedEntity = e.gameObject;
                GUILayout.EndHorizontal();
            }
        }
        GUILayout.EndVertical();

        // 4. All Placed Towers AI States
        GUILayout.BeginVertical(cardBoxStyle);
        var towers = FindObjectsByType<TowerBase>();
        GUILayout.Label($"PLACED TOWERS AI ({towers.Length})", subHeaderStyle);
        if (towers.Length == 0)
        {
            GUILayout.Label("<color=#9AA6B8>No towers placed yet.</color>", smallLabelStyle);
        }
        else
        {
            for (int i = 0; i < towers.Length; i++)
            {
                var t = towers[i];
                if (t == null) continue;
                GUILayout.BeginHorizontal();
                string tName = t.Definition != null ? t.Definition.DisplayName : t.name;
                GUILayout.Label($"<b>{tName}</b> → <color=#FFE07D>{GetTowerAIState(t)}</color>", smallLabelStyle);
                if (GUILayout.Button("Sel", buttonStyle, GUILayout.Width(38f), GUILayout.Height(20f))) selectedEntity = t.gameObject;
                GUILayout.EndHorizontal();
            }
        }
        GUILayout.EndVertical();

        // 5. All Active Barrack Soldiers AI States
        GUILayout.BeginVertical(cardBoxStyle);
        var soldiers = BarrackSoldier.ActiveSoldiers;
        int sCount = soldiers != null ? soldiers.Count : 0;
        GUILayout.Label($"BARRACK SOLDIERS AI ({sCount})", subHeaderStyle);
        if (sCount == 0)
        {
            GUILayout.Label("<color=#9AA6B8>No active soldiers.</color>", smallLabelStyle);
        }
        else
        {
            for (int i = 0; i < sCount; i++)
            {
                var s = soldiers[i];
                if (s == null) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>Soldier #{i + 1}</b> → <color=#98FF98>{GetSoldierAIState(s)}</color>", smallLabelStyle);
                if (GUILayout.Button("Sel", buttonStyle, GUILayout.Width(38f), GUILayout.Height(20f))) selectedEntity = s.gameObject;
                GUILayout.EndHorizontal();
            }
        }
        GUILayout.EndVertical();
    }

    private void DrawEconomyBaseTab()
    {
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("ECONOMY & BASE CONTROLS", subHeaderStyle);
        var wallet = FindAnyObjectByType<CoinWallet>();
        var baseHp = FindAnyObjectByType<PlayerBaseHealth>();
        GUILayout.Label($"Coins: <b>{(wallet != null ? wallet.CurrentCoins : 0)}</b>  |  Base HP: <b>{(baseHp != null ? $"{baseHp.CurrentHp}/{baseHp.MaxHp}" : "N/A")}</b>", labelStyle);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("+100 Coins", buttonStyle, GUILayout.Height(30f))) AddDebugCoins(100);
        if (GUILayout.Button("+500 Coins", buttonStyle, GUILayout.Height(30f))) AddDebugCoins(500);
        if (GUILayout.Button("+2000 Coins", buttonStyle, GUILayout.Height(30f))) AddDebugCoins(2000);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Heal Base +5", buttonStyle, GUILayout.Height(30f))) HealOrDamageBase(5);
        if (GUILayout.Button("Full Base HP", buttonStyle, GUILayout.Height(30f))) HealOrDamageBase(999);
        if (GUILayout.Button("Damage Base -1", buttonStyle, GUILayout.Height(30f))) HealOrDamageBase(-1);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        if (GUILayout.Button(baseGodMode ? "Base God Mode: ON" : "Base God Mode: OFF", baseGodMode ? activeTabStyle : buttonStyle, GUILayout.Height(30f)))
        {
            baseGodMode = !baseGodMode;
            statusMessage = $"Base God Mode: {(baseGodMode ? "ON" : "OFF")}.";
        }

        GUILayout.Space(4f);
        GUILayout.BeginHorizontal();
        GUI.color = new Color(1f, 0.42f, 0.42f, 1f);
        if (GUILayout.Button("FORCE LOSE (Test DDA)", buttonStyle, GUILayout.Height(32f)))
        {
            TriggerForceLose();
        }
        GUI.color = new Color(0.38f, 0.96f, 0.56f, 1f);
        if (GUILayout.Button("FORCE WIN (Regen +Wt)", buttonStyle, GUILayout.Height(32f)))
        {
            TriggerForceWin();
        }
        GUI.color = Color.white;
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        if (GUILayout.Button("Unlock All Campaign Towers & Mastery", buttonStyle, GUILayout.Height(30f)))
        {
            var cfg = GearProgressionService.Config;
            if (cfg != null && cfg.CampaignLevels != null)
                for (int i = 0; i < cfg.CampaignLevels.Count; i++) GearProgressionService.RecordLevelVictory(cfg.CampaignLevels[i].levelId, 20);
            if (cfg != null && cfg.TowerEntries != null)
                for (int i = 0; i < cfg.TowerEntries.Count; i++)
                {
                    GearProgressionService.TryPurchaseTowerUnlock(cfg.TowerEntries[i].towerId);
                    GearProgressionService.TryPurchaseTowerMastery(cfg.TowerEntries[i].towerId);
                    GearProgressionService.TryPurchaseTowerMastery(cfg.TowerEntries[i].towerId);
                }
            statusMessage = "Unlocked all campaign levels, towers & Gear Mastery!";
        }
        GUILayout.EndVertical();
    }

    private void DrawSimCombatTab()
    {
        GUILayout.BeginVertical(cardBoxStyle);
        GUILayout.Label("SIMULATION SPEED & CAMERA", subHeaderStyle);
        GUILayout.Label($"Active Time Scale: <b>{Time.timeScale:0.00}x</b>", labelStyle);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("0.05x", buttonStyle, GUILayout.Height(30f))) SetDebugTimeScale(0.05f);
        if (GUILayout.Button("0.2x", buttonStyle, GUILayout.Height(30f))) SetDebugTimeScale(0.2f);
        if (GUILayout.Button("1x", buttonStyle, GUILayout.Height(30f))) SetDebugTimeScale(1.0f);
        if (GUILayout.Button("2x", buttonStyle, GUILayout.Height(30f))) SetDebugTimeScale(2.0f);
        if (GUILayout.Button("3x", buttonStyle, GUILayout.Height(30f))) SetDebugTimeScale(3.0f);
        if (GUILayout.Button("0x", buttonStyle, GUILayout.Height(30f))) SetDebugTimeScale(0f);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        var camCtrl = FindAnyObjectByType<GameplayCameraController>();
        string camInfo = camCtrl != null ? $"Zoom={camCtrl.CurrentZoomValue:0.0} | NoVoid={camCtrl.IsWithinNoVoidBounds()}" : "N/A";
        GUILayout.Label($"Camera: {camInfo}", labelStyle);
        if (GUILayout.Button("Reset Camera Framing (No-Void)", buttonStyle, GUILayout.Height(30f)) && camCtrl != null)
        {
            camCtrl.ResetCamera(immediate: true);
            statusMessage = "Camera reset cleanly to active map framing.";
        }

        GUILayout.Space(4f);
        if (GUILayout.Button("Clear All Placed Towers (Restore Pedestals)", buttonStyle, GUILayout.Height(30f)))
        {
            var placer = FindAnyObjectByType<TowerPlacementController>();
            if (placer != null) placer.ClearPlacedTowers();
            statusMessage = "Cleared all placed towers and restored stone pedestals.";
        }
        GUILayout.EndVertical();
    }

    private static bool IsOnGameplayScene() => FindAnyObjectByType<ArenaGrid>() != null;

    private bool WasToggleKeyPressed()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) return true;
#endif
        return Input.GetKeyDown(toggleKey);
    }
}
