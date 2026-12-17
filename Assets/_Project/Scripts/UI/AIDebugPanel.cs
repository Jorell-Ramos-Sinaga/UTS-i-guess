using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.CameraSystem;
using Crystalforge.Gameplay.Economy;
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
/// Upgraded AI Debug & PCG Control Center (F1):
/// - Press F1 or click [AI Debug: ON/OFF (F1)] on any gameplay map to open the clean 5-tab panel:
///   [Visuals & Path] [PCG & Pedestals] [Waves & AI] [Economy & Base] [Sim & Combat]
/// - Includes real Game-View runtime overlays: Show Path (routes + waypoints + spawns + base)
///   and Show Tower Attack Range Rings.
/// </summary>
public class AIDebugPanel : MonoBehaviour
{
    public static AIDebugPanel Instance { get; private set; }

    [Header("Debug Settings")]
    [SerializeField] private bool debugModeActive = false;
    [SerializeField] private KeyCode toggleKey = KeyCode.F1;

    private static readonly string[] TabNames = { "Path & Visuals", "PCG & Pedestals", "Waves & AI", "Economy & Base", "Sim & Combat" };

    // Control state
    private int activeTab = 0;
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

    // Runtime Game-View Visualizers (Show Path & Tower Range Rings)
    private GameObject pathOverlayRoot;
    private GameObject rangeRingsRoot;
    private Material overlayLineMat;

    // Legacy compatibility fields
    private GameObject selectedNPC;

    // GUI Styles
    private GUIStyle panelBoxStyle;
    private GUIStyle headerStyle;
    private GUIStyle subHeaderStyle;
    private GUIStyle labelStyle;
    private GUIStyle buttonStyle;
    private GUIStyle activeTabStyle;
    private GUIStyle toggleBtnStyle;
    private Rect panelRect;
    private Rect toggleBtnRect;

    public bool IsDebugMode => debugModeActive;
    public bool IsShowPathEnabled => showPathOverlay;
    public bool IsTowerRangesEnabled => showTowerRangesOverlay;
    public bool IsBaseGodMode => baseGodMode;
    public int ActiveTab => activeTab;
    public int PcgSeed => pcgSeed;
    public float PcgDecorDensity => pcgDecorDensity;
    public bool HasSelectedNPC => selectedNPC != null;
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
        selectedNPC = null;
    }

    // =========================================================================
    // RUNTIME PATH OVERLAY & TOWER RANGE RINGS (VISIBLE IN GAME VIEW!)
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
        if (pathOverlayRoot != null)
        {
            Destroy(pathOverlayRoot);
            pathOverlayRoot = null;
        }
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

                // Waypoint marker sphere (Green = Start, Blue = Base, Yellow = Turn)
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

            Vector3 center = new Vector3(t.transform.position.x, 0.26f, t.transform.position.z);
            float rad = t.EffectiveAttackRange;
            for (int s = 0; s < 48; s++)
            {
                float a = (s / 48f) * Mathf.PI * 2f;
                lr.SetPosition(s, center + new Vector3(Mathf.Cos(a) * rad, 0f, Mathf.Sin(a) * rad));
            }
        }
    }

    // =========================================================================
    // PUBLIC DEBUG / PCG / PEDESTAL / WAVE / ECONOMY / SIM ACTIONS
    // =========================================================================

    public int RunPcgReseedDecor(int newSeed = -1, float densityOverride = -1f)
    {
        if (newSeed >= 0) pcgSeed = newSeed;
        else pcgSeed++;
        if (densityOverride > 0f) pcgDecorDensity = Mathf.Clamp(densityOverride, 0.2f, 1.5f);

        var rng = new System.Random(pcgSeed);
        int activeProps = 0;
        int totalProps = 0;
        string[] roots = { "DECOR_3D_BiomeOverhaul", "DECOR_3D_ForestOverhaul" };
        for (int r = 0; r < roots.Length; r++)
        {
            GameObject root = GameObject.Find(roots[r]);
            if (root == null) continue;
            for (int i = 0; i < root.transform.childCount; i++)
            {
                Transform ch = root.transform.GetChild(i);
                if (ch == null) continue;
                if (ch.name == "InteriorForestClusters" || ch.name == "InteriorGrassTuftsAndShrubs")
                {
                    for (int j = 0; j < ch.childCount; j++)
                    {
                        Transform prop = ch.GetChild(j);
                        if (prop == null) continue;
                        totalProps++;
                        bool show = rng.NextDouble() <= Mathf.Clamp01(pcgDecorDensity);
                        prop.gameObject.SetActive(show);
                        if (show) { prop.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f); activeProps++; }
                    }
                }
                else if (ch.name != "PerimeterForestThickets")
                {
                    totalProps++;
                    bool show = rng.NextDouble() <= Mathf.Clamp01(pcgDecorDensity);
                    ch.gameObject.SetActive(show);
                    if (show) { ch.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f); activeProps++; }
                }
            }
        }

        var peds = FindObjectsByType<TowerPedestalSlot>();
        for (int i = 0; i < peds.Length; i++)
            if (peds[i] != null) PedestalPlacementUtility.ClearOverlappingDecorAt(peds[i].transform.position);

        statusMessage = $"PCG Decor re-seeded (Seed={pcgSeed}, Density={pcgDecorDensity:0.00}x, Active={activeProps}/{totalProps}).";
        return activeProps;
    }

    public PedestalAuditReport RunRedistributePedestals()
    {
        var grid = FindAnyObjectByType<ArenaGrid>();
        var topo = FindAnyObjectByType<MapPathTopology>();
        var sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
        pcgSeed++;
        int placed = PedestalPlacementUtility.RedistributeExistingPedestalsCleanly(grid, topo, sync, pcgMinEndpointCells, pcgSeed);
        lastAudit = PedestalPlacementUtility.AuditAllActivePedestals(grid, topo, sync, pcgMinEndpointCells);
        hasAudit = true;
        statusMessage = $"Redistributed {placed} pedestals (Errors: {lastAudit.TotalErrors}, MinPair: {lastAudit.MinPairwiseDistance:0.0}u).";
        return lastAudit;
    }

    public PedestalAuditReport RunPedestalAudit(bool autoResolve = false)
    {
        var grid = FindAnyObjectByType<ArenaGrid>();
        var topo = FindAnyObjectByType<MapPathTopology>();
        var sync = FindAnyObjectByType<PlaceholderPathGeometrySync>();
        lastAudit = PedestalPlacementUtility.AuditAllActivePedestals(grid, topo, sync, pcgMinEndpointCells);
        if (autoResolve && !lastAudit.IsClean)
        {
            PedestalPlacementUtility.RedistributeExistingPedestalsCleanly(grid, topo, sync, pcgMinEndpointCells, pcgSeed);
            lastAudit = PedestalPlacementUtility.AuditAllActivePedestals(grid, topo, sync, pcgMinEndpointCells);
        }
        hasAudit = true;
        statusMessage = $"Placement Audit: {lastAudit.TotalPedestals}/8 | Errors={lastAudit.TotalErrors} | MinEp={lastAudit.MinEndpointDistance:0.0}u";
        return lastAudit;
    }

    public int AddDebugCoins(int amount)
    {
        var wallet = FindAnyObjectByType<CoinWallet>();
        if (wallet == null) { statusMessage = "CoinWallet not found."; return 0; }
        wallet.AddCoins(amount, default(CoinSource), "AI Debug Grant");
        statusMessage = $"Added +{amount} Coins (Balance: {wallet.CurrentCoins}).";
        return wallet.CurrentCoins;
    }

    public void HealOrDamageBase(int deltaHp)
    {
        var baseHp = FindAnyObjectByType<PlayerBaseHealth>();
        if (baseHp == null) { statusMessage = "PlayerBaseHealth not found."; return; }
        if (deltaHp > 0) baseHp.HealBase(deltaHp);
        else if (deltaHp < 0) baseHp.ApplyLeakDamage(-deltaHp);
        statusMessage = $"Base HP: {baseHp.CurrentHp} / {baseHp.MaxHp}.";
    }

    public EnemyBase SpawnDebugEnemy(EnemyTypeId typeId)
    {
        var sp = FindAnyObjectByType<EnemySpawner>();
        if (sp == null) { statusMessage = "EnemySpawner not found."; return null; }
        var enemy = sp.SpawnEnemy(typeId, SpawnId.SpawnA);
        if (enemy != null && enemy.Stats != null && !Mathf.Approximately(enemySpeedMultiplier, 1f))
        {
            enemy.Stats.SetMoveSpeed(enemy.Stats.MoveSpeed * enemySpeedMultiplier);
        }
        statusMessage = enemy != null ? $"Spawned {typeId} at SpawnA." : $"Failed to spawn {typeId}.";
        return enemy;
    }

    public int KillAllDebugEnemies()
    {
        var enemies = FindObjectsByType<EnemyBase>();
        int killed = 0;
        for (int i = 0; i < enemies.Length; i++)
        {
            if (enemies[i] != null && enemies[i].IsAlive) { enemies[i].TakeDamage(999999f); killed++; }
        }
        statusMessage = $"Killed {killed} active enemies.";
        return killed;
    }

    public void SetDebugTimeScale(float scale)
    {
        if (scale <= 0.001f)
        {
            GameplaySpeedController.SetPaused(true);
            statusMessage = "Time Scale: PAUSED (0x).";
        }
        else if (scale < 0.99f)
        {
            GameplaySpeedController.SetPaused(false);
            GameplaySpeedController.SetBuildMenuSlowMo(true, scale);
            statusMessage = $"Time Scale: {scale:0.00}x (Slow-Mo).";
        }
        else
        {
            GameplaySpeedController.SetPaused(false);
            GameplaySpeedController.SetBuildMenuSlowMo(false);
            int presetIdx = scale >= 2.5f ? 2 : (scale >= 1.5f ? 1 : 0);
            GameplaySpeedController.SetSpeedPresetIndex(presetIdx);
            statusMessage = $"Time Scale: {Time.timeScale:0.##}x.";
        }
    }

    // =========================================================================
    // CLEAN, POLISHED ONGUI CONTROL CENTER
    // =========================================================================

    private void OnGUI()
    {
        if (!IsOnGameplayScene()) return;

        if (!debugModeActive && GameplayHudPanelController.HasActiveInstance)
        {
            var hud = FindAnyObjectByType<GameplayHudPanelController>();
            if (hud != null && hud.IsHudHidden) return;
        }

        UpdatePanelDimensions();
        InitStyles();

        DrawToggleButton();
        if (!debugModeActive) return;

        DrawControlCenterWindow();
    }

    private void UpdatePanelDimensions()
    {
        toggleBtnRect = new Rect(18f, 118f, 200f, 36f);
        float w = Mathf.Clamp(Screen.width * 0.36f, 470f, 580f);
        float h = Mathf.Clamp(Screen.height * 0.70f, 480f, 640f);
        panelRect = new Rect(18f, 162f, w, h);
    }

    private void InitStyles()
    {
        if (panelBoxStyle != null) return;
        panelBoxStyle = new GUIStyle(GUI.skin.box) { normal = { textColor = Color.white } };
        headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, normal = { textColor = new Color(0.34f, 0.95f, 1f) } };
        subHeaderStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.86f, 0.35f) } };
        labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = true, normal = { textColor = Color.white } };
        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold };
        activeTabStyle = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold, normal = { textColor = new Color(0.34f, 0.96f, 1f) } };
        toggleBtnStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, fontStyle = FontStyle.Bold };
    }

    private void DrawToggleButton()
    {
        GUI.color = debugModeActive ? new Color(0.22f, 0.86f, 0.42f, 0.95f) : new Color(0.65f, 0.72f, 0.78f, 0.88f);
        string text = debugModeActive ? "AI Debug: ON (F1)" : "AI Debug: OFF (F1)";
        if (GUI.Button(toggleBtnRect, text, toggleBtnStyle)) SetDebugMode(!debugModeActive);
        GUI.color = Color.white;
    }

    private void DrawControlCenterWindow()
    {
        GUI.color = new Color(0.06f, 0.09f, 0.13f, 0.96f);
        GUI.Box(panelRect, string.Empty, panelBoxStyle);
        GUI.color = Color.white;

        GUILayout.BeginArea(new Rect(panelRect.x + 14f, panelRect.y + 10f, panelRect.width - 28f, panelRect.height - 20f));

        GUILayout.BeginHorizontal();
        GUILayout.Label("AI DEBUG & PCG CONTROL CENTER", headerStyle);
        if (GUILayout.Button("X", buttonStyle, GUILayout.Width(32f), GUILayout.Height(24f))) SetDebugMode(false);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        GUILayout.BeginHorizontal();
        for (int i = 0; i < TabNames.Length; i++)
        {
            GUI.color = (activeTab == i) ? new Color(0.25f, 0.82f, 0.96f, 1f) : new Color(0.75f, 0.78f, 0.82f, 0.9f);
            if (GUILayout.Button(TabNames[i], activeTab == i ? activeTabStyle : buttonStyle, GUILayout.Height(28f)))
            {
                activeTab = i;
                if (activeTab == 1) RunPedestalAudit();
            }
        }
        GUI.color = Color.white;
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        scrollPos = GUILayout.BeginScrollView(scrollPos, GUILayout.ExpandHeight(true));

        switch (activeTab)
        {
            case 0: DrawVisualsPathTab(); break;
            case 1: DrawPcgPedestalsTab(); break;
            case 2: DrawWavesTab(); break;
            case 3: DrawEconomyBaseTab(); break;
            case 4: DrawSimCombatTab(); break;
        }

        GUILayout.EndScrollView();
        GUILayout.Space(4f);
        GUILayout.Label($"<color=#9BE8FF>{statusMessage}</color>", labelStyle);
        GUILayout.EndArea();
    }

    private void DrawVisualsPathTab()
    {
        GUILayout.Label("PATH & WORLD VISUALIZERS", subHeaderStyle);

        GUI.color = showPathOverlay ? new Color(0.25f, 0.92f, 0.50f, 1f) : Color.white;
        if (GUILayout.Button(showPathOverlay ? "Show Path Overlay: ON" : "Show Path Overlay: OFF", buttonStyle, GUILayout.Height(34f)))
        {
            ToggleShowPath();
        }
        GUI.color = Color.white;

        GUI.color = showTowerRangesOverlay ? new Color(0.25f, 0.88f, 1f, 1f) : Color.white;
        if (GUILayout.Button(showTowerRangesOverlay ? "Tower Attack Range Rings: ON" : "Tower Attack Range Rings: OFF", buttonStyle, GUILayout.Height(32f)))
        {
            ToggleTowerRanges();
        }
        GUI.color = Color.white;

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
    }

    private void DrawPcgPedestalsTab()
    {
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

        GUILayout.Space(8f);
        GUILayout.Label("PEDESTALS & ZERO-ERROR PLACEMENT AUDIT", subHeaderStyle);
        if (!hasAudit) RunPedestalAudit();

        string col = lastAudit.IsClean ? "#66FF88" : "#FF6666";
        GUILayout.Label($"<color={col}>Pedestals: {lastAudit.TotalPedestals}/{PedestalPlacementUtility.MaxPedestalsPerLevel} | Errors: {lastAudit.TotalErrors}</color>", labelStyle);
        GUILayout.Label($"Path Overlaps: {lastAudit.PathOverlapErrors} | Near Spawn/Base: {lastAudit.EndpointTooCloseErrors} | MinEp: {lastAudit.MinEndpointDistance:0.0}u", labelStyle);

        if (GUILayout.Button("Re-Distribute Pedestals Evenly (Max 8)", buttonStyle, GUILayout.Height(30f))) RunRedistributePedestals();
        if (GUILayout.Button("Run Placement Audit & Auto-Fix Overlaps", buttonStyle, GUILayout.Height(28f))) RunPedestalAudit(autoResolve: true);
        if (GUILayout.Button(pedestalsHiddenDebug ? "Show Unoccupied Pedestals" : "Hide Unoccupied Pedestals", buttonStyle, GUILayout.Height(26f)))
        {
            pedestalsHiddenDebug = !pedestalsHiddenDebug;
            var slots = FindObjectsByType<TowerPedestalSlot>();
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] != null && slots[i].AttachedTower == null)
                { if (pedestalsHiddenDebug) slots[i].HideForTower(null); else slots[i].RestorePedestal(); }
        }
    }

    private void DrawWavesTab()
    {
        GUILayout.Label("WAVE & ENEMY CONTROLS", subHeaderStyle);
        var wm = FindAnyObjectByType<WaveManager>();
        var active = EnemyBase.ActiveEnemies;
        GUILayout.Label($"Active Enemies: <b>{(active != null ? active.Count : 0)}</b>  |  Speed Mult: <b>{enemySpeedMultiplier:0.0}x</b>", labelStyle);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Start / Next Wave", buttonStyle, GUILayout.Height(30f)) && wm != null) { wm.TryStartNextWave(); statusMessage = "Started Next Wave."; }
        if (GUILayout.Button("Kill All (Test Death)", buttonStyle, GUILayout.Height(30f))) KillAllDebugEnemies();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Damage All (-50%)", buttonStyle, GUILayout.Height(28f)))
        {
            var list = FindObjectsByType<EnemyBase>();
            for (int i = 0; i < list.Length; i++) if (list[i] != null && list[i].IsAlive) list[i].TakeDamage(list[i].Stats.MaxHealth * 0.5f);
            statusMessage = "Damaged all active enemies by 50%.";
        }
        if (GUILayout.Button("Clear All Enemies", buttonStyle, GUILayout.Height(28f)))
        {
            var sp = FindAnyObjectByType<EnemySpawner>();
            if (sp != null) sp.ClearActiveEnemies();
            statusMessage = "Cleared all active enemies.";
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        GUILayout.Label("Enemy Speed Multiplier:", labelStyle);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("0.5x", buttonStyle)) { enemySpeedMultiplier = 0.5f; statusMessage = "Spawn Speed Mult: 0.5x"; }
        if (GUILayout.Button("1.0x", buttonStyle)) { enemySpeedMultiplier = 1.0f; statusMessage = "Spawn Speed Mult: 1.0x"; }
        if (GUILayout.Button("2.0x", buttonStyle)) { enemySpeedMultiplier = 2.0f; statusMessage = "Spawn Speed Mult: 2.0x"; }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        GUILayout.Label("Spawn Specific Test Enemy (SpawnA):", labelStyle);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Slime", buttonStyle)) SpawnDebugEnemy(EnemyTypeId.Slime);
        if (GUILayout.Button("Goblin", buttonStyle)) SpawnDebugEnemy(EnemyTypeId.Goblin);
        if (GUILayout.Button("Golem", buttonStyle)) SpawnDebugEnemy(EnemyTypeId.Golem);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("SandSlime", buttonStyle)) SpawnDebugEnemy(EnemyTypeId.SandSlime);
        if (GUILayout.Button("IceSlime", buttonStyle)) SpawnDebugEnemy(EnemyTypeId.IceSlime);
        if (GUILayout.Button("Boss", buttonStyle)) SpawnDebugEnemy(EnemyTypeId.ForestGuardian);
        GUILayout.EndHorizontal();
    }

    private void DrawEconomyBaseTab()
    {
        GUILayout.Label("ECONOMY & BASE CONTROLS", subHeaderStyle);
        var wallet = FindAnyObjectByType<CoinWallet>();
        var baseHp = FindAnyObjectByType<PlayerBaseHealth>();
        GUILayout.Label($"Coins: <b>{(wallet != null ? wallet.CurrentCoins : 0)}</b>  |  Base HP: <b>{(baseHp != null ? $"{baseHp.CurrentHp}/{baseHp.MaxHp}" : "N/A")}</b>", labelStyle);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("+100 Coins", buttonStyle, GUILayout.Height(30f))) AddDebugCoins(100);
        if (GUILayout.Button("+500 Coins", buttonStyle, GUILayout.Height(30f))) AddDebugCoins(500);
        if (GUILayout.Button("+2000 Coins", buttonStyle, GUILayout.Height(30f))) AddDebugCoins(2000);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Heal Base +5", buttonStyle, GUILayout.Height(30f))) HealOrDamageBase(5);
        if (GUILayout.Button("Full Base HP", buttonStyle, GUILayout.Height(30f))) HealOrDamageBase(999);
        if (GUILayout.Button("Damage Base -1", buttonStyle, GUILayout.Height(30f))) HealOrDamageBase(-1);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        GUI.color = baseGodMode ? new Color(0.25f, 0.92f, 0.50f, 1f) : Color.white;
        if (GUILayout.Button(baseGodMode ? "Base God Mode: ON" : "Base God Mode: OFF", buttonStyle, GUILayout.Height(30f)))
        {
            baseGodMode = !baseGodMode;
            statusMessage = $"Base God Mode: {(baseGodMode ? "ON" : "OFF")}.";
        }
        GUI.color = Color.white;

        GUILayout.Space(6f);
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
    }

    private void DrawSimCombatTab()
    {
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

        GUILayout.Space(8f);
        var camCtrl = FindAnyObjectByType<GameplayCameraController>();
        string camInfo = camCtrl != null ? $"Zoom={camCtrl.CurrentZoomValue:0.0} | NoVoid={camCtrl.IsWithinNoVoidBounds()}" : "N/A";
        GUILayout.Label($"Camera: {camInfo}", labelStyle);
        if (GUILayout.Button("Reset Camera Framing (No-Void)", buttonStyle, GUILayout.Height(30f)) && camCtrl != null)
        {
            camCtrl.ResetCamera(immediate: true);
            statusMessage = "Camera reset cleanly to active map framing.";
        }

        GUILayout.Space(6f);
        if (GUILayout.Button("Clear All Placed Towers (Restore Pedestals)", buttonStyle, GUILayout.Height(30f)))
        {
            var placer = FindAnyObjectByType<TowerPlacementController>();
            if (placer != null) placer.ClearPlacedTowers();
            statusMessage = "Cleared all placed towers and restored stone pedestals.";
        }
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
