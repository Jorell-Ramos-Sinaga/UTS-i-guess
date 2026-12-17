using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Map;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Modular enemy spawner supporting individual and group spawning from EnemyDatabase
    /// along an existing ArenaPath. Includes temporary Inspector & Play-Mode test triggers
    /// without implementing a full wave system.
    /// </summary>
    public class EnemySpawner : MonoBehaviour
    {
        [Header("Required References")]
        [SerializeField] private EnemyDatabase enemyDatabase;
        [SerializeField] private ArenaPath arenaPath;
        [Tooltip("Optional multi-spawn topology resolver (3 Spawns -> 2 Paths -> 1 Shared Base). Leave unassigned in single-path prototype scenes.")]
        [SerializeField] private MapPathTopology mapPathTopology;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;
        [Tooltip("Optional parent Transform for spawned enemy instances to keep the Hierarchy clean.")]
        [SerializeField] private Transform spawnedEnemiesContainer;

        [Header("Visual Scale")]
        [Min(0.5f)]
        [SerializeField] private float enemyVisualScaleMultiplier = 1f;

        [Header("Group Spawning Defaults")]
        [Min(0.05f)]
        [SerializeField] private float defaultGroupSpawnInterval = 0.6f;

        [Header("Prototype Test Controls (Temporary — Not a Wave System)")]
        [SerializeField] private EnemyTypeId testEnemyType = EnemyTypeId.Slime;
        [SerializeField] private SpawnId testSpawnId = SpawnId.SpawnA;
        [Tooltip("Number of enemies to spawn when running a group test. Set 0 to use the enemy definition's minimum group size.")]
        [Min(0)]
        [SerializeField] private int testGroupSize = 3;
        [Tooltip("Enable Play-Mode hotkeys: 1=Slime, 2=Goblin, 3=Golem, 4=Wraith, 5=Trunk, 6=ForestGuardian, G=Spawn Group, 0=Clear Active.")]
        [SerializeField] private bool enableKeyboardTestHotkeys = true;

        private readonly List<EnemyBase> activeEnemies = new List<EnemyBase>();
        private PlayerBaseHealth subscribedBaseHealth;
        private int totalSpawnedCount;
        private int totalReachedBaseCount;
        private int totalLeakDamageObserved;

        private bool IsBaseDefeated =>
            (playerBaseHealth != null && playerBaseHealth.IsDefeated) || PlayerBaseHealth.IsAnyBaseDefeated;

        private bool IsLevelEnded =>
            IsBaseDefeated || LevelCompletionController.IsAnyLevelEnded;

        public EnemyDatabase Database => enemyDatabase;
        public ArenaPath Path => arenaPath;
        public MapPathTopology PathTopology => mapPathTopology;
        public IReadOnlyList<EnemyBase> ActiveEnemies => activeEnemies;
        public int ActiveEnemyCount => activeEnemies.Count;
        public int TotalSpawnedCount => totalSpawnedCount;
        public int TotalReachedBaseCount => totalReachedBaseCount;
        public int TotalLeakDamageObserved => totalLeakDamageObserved;

        public event Action<EnemyBase> OnEnemySpawned;
        public event Action<EnemyBase, int> OnEnemyReachedBase;

        public float EnemyVisualScaleMultiplier => Mathf.Max(0.5f, enemyVisualScaleMultiplier);

        private static void ApplyEnemyScaleAndGround(GameObject instance, float groundY, float scaleMult)
        {
            if (instance == null) return;
            float mult = Mathf.Max(0.5f, scaleMult);
            instance.transform.localScale *= mult;

            // Ground child visuals cleanly so EnemyMovement (which moves root XZ at y=0) never floats or sinks the 2x mesh.
            Renderer[] rends = instance.GetComponentsInChildren<Renderer>(true);
            float minY = float.MaxValue;
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] == null || rends[i] is ParticleSystemRenderer) continue;
                if (rends[i].GetComponent<TMPro.TMP_Text>() != null || rends[i].GetComponent<TextMesh>() != null) continue;
                float bMin = rends[i].bounds.min.y;
                if (bMin < minY) minY = bMin;
            }
            if (minY < float.MaxValue * 0.5f)
            {
                float deltaY = groundY - minY;
                if (Mathf.Abs(deltaY) > 0.005f)
                {
                    // Shift direct children if present; otherwise shift root
                    if (instance.transform.childCount > 0)
                    {
                        float localDelta = deltaY / Mathf.Max(0.01f, instance.transform.localScale.y);
                        for (int c = 0; c < instance.transform.childCount; c++)
                        {
                            Transform ch = instance.transform.GetChild(c);
                            ch.localPosition += new Vector3(0f, localDelta, 0f);
                        }
                    }
                    else
                    {
                        instance.transform.position += new Vector3(0f, deltaY, 0f);
                    }
                }
            }
        }

        private void OnEnable()
        {
            SubscribeToBaseHealth();
        }

        private void Start()
        {
            SubscribeToBaseHealth();
        }

        private void OnDisable()
        {
            UnsubscribeFromBaseHealth();
        }

        private void Update()
        {
            if (!enableKeyboardTestHotkeys || IsLevelEnded) return;

            if (WasKeyPressed(1)) SpawnEnemy(EnemyTypeId.Slime, testSpawnId);
            else if (WasKeyPressed(2)) SpawnEnemy(EnemyTypeId.Goblin, testSpawnId);
            else if (WasKeyPressed(3)) SpawnEnemy(EnemyTypeId.Golem, testSpawnId);
            else if (WasKeyPressed(4)) SpawnEnemy(EnemyTypeId.Wraith, testSpawnId);
            else if (WasKeyPressed(5)) SpawnEnemy(EnemyTypeId.Trunk, testSpawnId);
            else if (WasKeyPressed(6)) SpawnEnemy(EnemyTypeId.ForestGuardian, testSpawnId);
            else if (WasGroupKeyPressed()) SpawnTestGroup();
            else if (WasClearKeyPressed()) ClearActiveEnemies();
        }

        /// <summary>
        /// Assigns or clears the MapPathTopology reference at runtime (e.g., scene setup or automated testing).
        /// </summary>
        public void SetPathTopology(MapPathTopology topology)
        {
            mapPathTopology = topology;
        }

        /// <summary>
        /// Assigns the single-path ArenaPath fallback reference programmatically.
        /// </summary>
        public void SetSingleArenaPath(ArenaPath singlePath)
        {
            arenaPath = singlePath;
        }

        /// <summary>
        /// Resolves the ArenaPath for a requested SpawnId.
        /// - When MapPathTopology is assigned, resolves strictly via MapPathTopology and NEVER falls back to another route.
        /// - When MapPathTopology is unassigned (single-path prototype mode), only SpawnId.SpawnA may use the legacy arenaPath;
        ///   non-SpawnA or out-of-range SpawnId requests fail safely with descriptive diagnostics.
        /// </summary>
        public bool TryResolveSpawnRoute(SpawnId spawnId, out ArenaPath resolvedPath, out string diagnosticMessage)
        {
            resolvedPath = null;

            if (!Enum.IsDefined(typeof(SpawnId), spawnId))
            {
                diagnosticMessage = $"Invalid SpawnId value '{spawnId}' ({(int)spawnId}).";
                return false;
            }

            if (mapPathTopology != null)
            {
                if (!mapPathTopology.ValidateTopology(out string topError))
                {
                    diagnosticMessage = $"MapPathTopology '{mapPathTopology.name}' is invalid: {topError}";
                    return false;
                }

                if (!mapPathTopology.TryGetRoute(spawnId, out resolvedPath) || resolvedPath == null || !resolvedPath.IsValidRoute())
                {
                    diagnosticMessage = $"MapPathTopology '{mapPathTopology.name}' could not resolve a valid route for '{spawnId}'.";
                    resolvedPath = null;
                    return false;
                }

                diagnosticMessage = string.Empty;
                return true;
            }

            if (spawnId != SpawnId.SpawnA)
            {
                diagnosticMessage = $"Cannot resolve '{spawnId}' because no MapPathTopology is assigned on EnemySpawner '{name}' (multi-spawn requests never default to another route).";
                return false;
            }

            if (arenaPath == null || !arenaPath.IsValidRoute())
            {
                diagnosticMessage = "Single-path ArenaPath reference is missing or invalid.";
                return false;
            }

            resolvedPath = arenaPath;
            diagnosticMessage = string.Empty;
            return true;
        }

        /// <summary>
        /// Spawns a single enemy using the legacy single-path default (SpawnId.SpawnA).
        /// Pass originWaveIndex >= 0 when spawning on behalf of a wave; leave -1 for manual test spawns.
        /// </summary>
        public EnemyBase SpawnEnemy(EnemyTypeId typeId, int originWaveIndex = -1)
        {
            return SpawnEnemy(typeId, SpawnId.SpawnA, originWaveIndex);
        }

        /// <summary>
        /// Spawns a single enemy of the requested EnemyTypeId at the route resolved for spawnId,
        /// assigning both the resolved ArenaPath and SpawnId to the spawned EnemyBase.
        /// </summary>
        public EnemyBase SpawnEnemy(EnemyTypeId typeId, SpawnId spawnId, int originWaveIndex = -1)
        {
            if (IsBaseDefeated)
            {
                Debug.LogWarning("[EnemySpawner] Cannot spawn enemy: Player Base is defeated.");
                return null;
            }

            if (LevelCompletionController.IsAnyLevelEnded)
            {
                Debug.LogWarning("[EnemySpawner] Cannot spawn enemy: Level has already completed.");
                return null;
            }

            if (enemyDatabase == null)
            {
                Debug.LogError("[EnemySpawner] EnemyDatabase reference is missing.");
                return null;
            }

            if (!TryResolveSpawnRoute(spawnId, out ArenaPath targetRoute, out string routeError))
            {
                Debug.LogError($"[EnemySpawner] Failed to spawn '{typeId}' on '{spawnId}': {routeError}");
                return null;
            }

            if (!enemyDatabase.TryGetDefinition(typeId, out EnemyDefinition definition) || definition == null)
            {
                Debug.LogError($"[EnemySpawner] No EnemyDefinition registered for '{typeId}'.");
                return null;
            }

            if (definition.Prefab == null)
            {
                Debug.LogError($"[EnemySpawner] EnemyDefinition '{definition.DisplayName}' has no prefab assigned.");
                return null;
            }

            Vector3 spawnPos = targetRoute.SpawnPosition;
            Transform parent = spawnedEnemiesContainer != null ? spawnedEnemiesContainer : null;
            GameObject instance = Instantiate(definition.Prefab, spawnPos, Quaternion.identity, parent);
            ApplyEnemyScaleAndGround(instance, spawnPos.y, enemyVisualScaleMultiplier);
            string wavePrefix = originWaveIndex >= 0 ? $"W{originWaveIndex + 1}_" : string.Empty;
            string spawnTag = mapPathTopology != null ? $"{spawnId}_" : string.Empty;
            instance.name = $"{wavePrefix}{spawnTag}{definition.DisplayName}_{totalSpawnedCount + 1:D2}";

            EnemyBase enemy = instance.GetComponent<EnemyBase>();
            if (enemy == null)
            {
                Debug.LogError($"[EnemySpawner] Prefab '{definition.Prefab.name}' is missing an EnemyBase component.");
                Destroy(instance);
                return null;
            }

            totalSpawnedCount++;
            activeEnemies.Add(enemy);
            enemy.OnReachedBase += HandleEnemyReachedBase;
            enemy.OnDespawning += HandleEnemyDespawning;

            enemy.Initialize(definition, targetRoute, originWaveIndex, spawnId);
            enemy.RefreshBaseScale();
            ForestGuardianAbilityController bossCtrl = enemy.GetComponent<ForestGuardianAbilityController>();
            if (bossCtrl != null)
            {
                bossCtrl.BindRuntimeContext(this, mapPathTopology);
            }
            ActIIEnemyAbilityController actIICtrl = enemy.GetComponent<ActIIEnemyAbilityController>();
            if (actIICtrl != null)
            {
                actIICtrl.BindRuntimeContext(this);
            }
            ActIIIEnemyAbilityController actIIICtrl = enemy.GetComponent<ActIIIEnemyAbilityController>();
            if (actIIICtrl != null)
            {
                actIIICtrl.BindRuntimeContext(this);
            }
            OnEnemySpawned?.Invoke(enemy);
            return enemy;
        }

        /// <summary>
        /// Spawns a non-splitting derived child enemy (e.g., Sandstone Guardian death split) along the parent's
        /// exact ArenaPath and SpawnId with overridden HP/DEF/Speed/AttackDamage and reduced placeholder scale.
        /// </summary>
        public EnemyBase SpawnSplitChildEnemy(
            EnemyTypeId typeId,
            ArenaPath targetRoute,
            SpawnId inheritedSpawnId,
            float distanceAlongPath,
            int originWaveIndex,
            float childMaxHp,
            float childDefense,
            float childMoveSpeed,
            float childAttackDamage)
        {
            if (IsBaseDefeated || LevelCompletionController.IsAnyLevelEnded) return null;
            if (enemyDatabase == null || targetRoute == null || !targetRoute.IsValidRoute()) return null;
            if (!enemyDatabase.TryGetDefinition(typeId, out EnemyDefinition definition) || definition == null || definition.Prefab == null) return null;

            Vector3 spawnPos = targetRoute.TryEvaluateAtDistance(distanceAlongPath, out Vector3 evalPos, out _, out float clampedDist)
                ? evalPos
                : targetRoute.SpawnPosition;

            Transform parent = spawnedEnemiesContainer != null ? spawnedEnemiesContainer : null;
            GameObject instance = Instantiate(definition.Prefab, spawnPos, Quaternion.identity, parent);
            ApplyEnemyScaleAndGround(instance, spawnPos.y, enemyVisualScaleMultiplier);
            instance.name = $"SplitChild_{definition.DisplayName}_{totalSpawnedCount + 1:D2}";
            instance.transform.localScale *= 0.65f;

            EnemyBase enemy = instance.GetComponent<EnemyBase>();
            if (enemy == null)
            {
                Destroy(instance);
                return null;
            }

            totalSpawnedCount++;
            activeEnemies.Add(enemy);
            enemy.OnReachedBase += HandleEnemyReachedBase;
            enemy.OnDespawning += HandleEnemyDespawning;

            enemy.InitializeSummoned(definition, targetRoute, clampedDist, originWaveIndex, inheritedSpawnId);

            if (enemy.Stats != null)
            {
                enemy.Stats.ApplyRuntimeStatOverrides(childMaxHp, childDefense, childMoveSpeed);
            }
            if (enemy.Movement != null)
            {
                enemy.Movement.SetObstructionAttackDamage(childAttackDamage);
            }

            ActIIEnemyAbilityController actIICtrl = enemy.GetComponent<ActIIEnemyAbilityController>();
            if (actIICtrl != null)
            {
                actIICtrl.BindRuntimeContext(this);
                actIICtrl.MarkAsSplitChild();
            }

            OnEnemySpawned?.Invoke(enemy);
            return enemy;
        }

        /// <summary>
        /// Legacy single-path Boss summon overload preserved for single-path prototype compatibility.
        /// When MapPathTopology is assigned, callers must provide the summoner's AssignedPath and AssignedSpawnId.
        /// </summary>
        public EnemyBase SpawnSummonedEnemy(EnemyTypeId typeId, float distanceAlongPath, int originWaveIndex = -1)
        {
            if (mapPathTopology != null)
            {
                Debug.LogError("[EnemySpawner] SpawnSummonedEnemy requires an explicit AssignedPath and SpawnId when MapPathTopology is active; refusing to use a global default route.");
                return null;
            }

            return SpawnSummonedEnemy(typeId, arenaPath, SpawnId.SpawnA, distanceAlongPath, originWaveIndex);
        }

        /// <summary>
        /// Spawns a Boss-summoned enemy (e.g., Trunk from Forest Guardian's Call of the Trunks)
        /// at a clamped distance along the summoner's exact AssignedPath, inheriting AssignedPath and SpawnId
        /// while marking IsSummonedByBoss so 0 Coins are awarded on death.
        /// </summary>
        public EnemyBase SpawnSummonedEnemy(
            EnemyTypeId typeId,
            ArenaPath targetPath,
            SpawnId inheritedSpawnId,
            float distanceAlongPath,
            int originWaveIndex = -1)
        {
            if (IsBaseDefeated)
            {
                Debug.LogWarning("[EnemySpawner] Cannot spawn summoned enemy: Player Base is defeated.");
                return null;
            }

            if (LevelCompletionController.IsAnyLevelEnded)
            {
                Debug.LogWarning("[EnemySpawner] Cannot spawn summoned enemy: Level has already completed.");
                return null;
            }

            if (enemyDatabase == null)
            {
                Debug.LogError("[EnemySpawner] EnemyDatabase reference is missing.");
                return null;
            }

            if (!Enum.IsDefined(typeof(SpawnId), inheritedSpawnId))
            {
                Debug.LogError($"[EnemySpawner] Cannot spawn summoned enemy '{typeId}': invalid inherited SpawnId '{inheritedSpawnId}'.");
                return null;
            }

            if (targetPath == null || !targetPath.IsValidRoute())
            {
                Debug.LogError($"[EnemySpawner] Cannot spawn summoned enemy '{typeId}': target AssignedPath is missing or invalid.");
                return null;
            }

            if (!enemyDatabase.TryGetDefinition(typeId, out EnemyDefinition definition) || definition == null)
            {
                Debug.LogError($"[EnemySpawner] No EnemyDefinition registered for '{typeId}'.");
                return null;
            }

            if (definition.Prefab == null)
            {
                Debug.LogError($"[EnemySpawner] EnemyDefinition '{definition.DisplayName}' has no prefab assigned.");
                return null;
            }

            if (!targetPath.TryEvaluateAtDistance(distanceAlongPath, out Vector3 spawnPos, out _, out float clampedDist))
            {
                spawnPos = targetPath.SpawnPosition;
                clampedDist = 0f;
            }

            Transform parent = spawnedEnemiesContainer != null ? spawnedEnemiesContainer : null;
            GameObject instance = Instantiate(definition.Prefab, spawnPos, Quaternion.identity, parent);
            ApplyEnemyScaleAndGround(instance, spawnPos.y, enemyVisualScaleMultiplier);
            string wavePrefix = originWaveIndex >= 0 ? $"W{originWaveIndex + 1}_Summon_" : "Summon_";
            string spawnTag = mapPathTopology != null ? $"{inheritedSpawnId}_" : string.Empty;
            instance.name = $"{wavePrefix}{spawnTag}{definition.DisplayName}_{totalSpawnedCount + 1:D2}";

            EnemyBase enemy = instance.GetComponent<EnemyBase>();
            if (enemy == null)
            {
                Debug.LogError($"[EnemySpawner] Prefab '{definition.Prefab.name}' is missing an EnemyBase component.");
                Destroy(instance);
                return null;
            }

            totalSpawnedCount++;
            activeEnemies.Add(enemy);
            enemy.OnReachedBase += HandleEnemyReachedBase;
            enemy.OnDespawning += HandleEnemyDespawning;

            enemy.InitializeSummoned(definition, targetPath, clampedDist, originWaveIndex, inheritedSpawnId);
            ActIIEnemyAbilityController actIICtrl = enemy.GetComponent<ActIIEnemyAbilityController>();
            if (actIICtrl != null)
            {
                actIICtrl.BindRuntimeContext(this);
            }
            ActIIIEnemyAbilityController actIIICtrl = enemy.GetComponent<ActIIIEnemyAbilityController>();
            if (actIIICtrl != null)
            {
                actIIICtrl.BindRuntimeContext(this);
            }
            OnEnemySpawned?.Invoke(enemy);
            return enemy;
        }

        /// <summary>
        /// Spawns a group of enemies of the specified type spaced by intervalSeconds on SpawnId.SpawnA.
        /// </summary>
        public Coroutine SpawnGroup(EnemyTypeId typeId, int count, float intervalSeconds = -1f)
        {
            return SpawnGroup(typeId, count, SpawnId.SpawnA, intervalSeconds);
        }

        /// <summary>
        /// Spawns a group of enemies of the specified type spaced by intervalSeconds on the requested SpawnId.
        /// </summary>
        public Coroutine SpawnGroup(EnemyTypeId typeId, int count, SpawnId spawnId, float intervalSeconds = -1f)
        {
            if (count <= 0) return null;
            float interval = intervalSeconds > 0f ? intervalSeconds : defaultGroupSpawnInterval;
            return StartCoroutine(SpawnGroupRoutine(typeId, count, spawnId, interval));
        }

        /// <summary>
        /// Spawns a group using the EnemyDefinition's configured spawnGroupSizeRange.
        /// </summary>
        public Coroutine SpawnDefaultGroup(EnemyTypeId typeId, float intervalSeconds = -1f)
        {
            if (enemyDatabase == null || !enemyDatabase.TryGetDefinition(typeId, out EnemyDefinition def))
            {
                return null;
            }

            int min = Mathf.Max(1, def.SpawnGroupSizeRange.x);
            int max = Mathf.Max(min, def.SpawnGroupSizeRange.y);
            int count = UnityEngine.Random.Range(min, max + 1);
            return SpawnGroup(typeId, count, intervalSeconds);
        }

        /// <summary>
        /// Cancels pending group spawns and despawns all currently active enemies.
        /// </summary>
        [ContextMenu("Test: Clear Active Enemies")]
        public void ClearActiveEnemies()
        {
            StopAllCoroutines();

            for (int i = activeEnemies.Count - 1; i >= 0; i--)
            {
                if (activeEnemies[i] != null)
                {
                    activeEnemies[i].Despawn();
                }
            }

            activeEnemies.Clear();
        }

        [ContextMenu("Test: Spawn Selected Enemy")]
        public void SpawnTestSingle()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[EnemySpawner] Enter Play Mode to run spawn tests.");
                return;
            }

            SpawnEnemy(testEnemyType);
        }

        [ContextMenu("Test: Spawn Selected Group")]
        public void SpawnTestGroup()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[EnemySpawner] Enter Play Mode to run group spawn tests.");
                return;
            }

            if (testGroupSize <= 0)
            {
                SpawnDefaultGroup(testEnemyType);
            }
            else
            {
                SpawnGroup(testEnemyType, testGroupSize, testSpawnId, defaultGroupSpawnInterval);
            }
        }

        [ContextMenu("Test: Spawn All 6 Act I Enemies")]
        public void SpawnAllActIEnemies()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[EnemySpawner] Enter Play Mode to run roster spawn tests.");
                return;
            }

            StartCoroutine(SpawnAllRoutine());
        }

        private IEnumerator SpawnGroupRoutine(EnemyTypeId typeId, int count, SpawnId spawnId, float interval)
        {
            for (int i = 0; i < count; i++)
            {
                if (IsLevelEnded) yield break;
                SpawnEnemy(typeId, spawnId);
                if (i < count - 1)
                {
                    yield return new WaitForSeconds(interval);
                }
            }
        }

        private IEnumerator SpawnAllRoutine()
        {
            EnemyTypeId[] roster =
            {
                EnemyTypeId.Slime,
                EnemyTypeId.Goblin,
                EnemyTypeId.Golem,
                EnemyTypeId.Wraith,
                EnemyTypeId.Trunk,
                EnemyTypeId.ForestGuardian
            };

            for (int i = 0; i < roster.Length; i++)
            {
                SpawnEnemy(roster[i]);
                if (i < roster.Length - 1)
                {
                    yield return new WaitForSeconds(defaultGroupSpawnInterval);
                }
            }
        }

        private void HandleEnemyReachedBase(EnemyBase enemy, int leakDamage)
        {
            totalReachedBaseCount++;
            totalLeakDamageObserved += leakDamage;
            OnEnemyReachedBase?.Invoke(enemy, leakDamage);
        }

        private void HandleEnemyDespawning(EnemyBase enemy)
        {
            if (enemy != null)
            {
                enemy.OnReachedBase -= HandleEnemyReachedBase;
                enemy.OnDespawning -= HandleEnemyDespawning;
                activeEnemies.Remove(enemy);
            }
        }

        private void HandleBaseDefeated()
        {
            // Stop any running manual/group spawn coroutines without destroying existing enemies.
            StopAllCoroutines();
        }

        private void SubscribeToBaseHealth()
        {
            if (playerBaseHealth == null)
            {
                playerBaseHealth = PlayerBaseHealth.Instance;
            }

            if (playerBaseHealth != null && subscribedBaseHealth != playerBaseHealth)
            {
                UnsubscribeFromBaseHealth();
                subscribedBaseHealth = playerBaseHealth;
                subscribedBaseHealth.OnBaseDefeated += HandleBaseDefeated;
            }
        }

        private void UnsubscribeFromBaseHealth()
        {
            if (subscribedBaseHealth != null)
            {
                subscribedBaseHealth.OnBaseDefeated -= HandleBaseDefeated;
                subscribedBaseHealth = null;
            }
        }

        private static bool WasKeyPressed(int digit)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                switch (digit)
                {
                    case 1: return kb.digit1Key.wasPressedThisFrame;
                    case 2: return kb.digit2Key.wasPressedThisFrame;
                    case 3: return kb.digit3Key.wasPressedThisFrame;
                    case 4: return kb.digit4Key.wasPressedThisFrame;
                    case 5: return kb.digit5Key.wasPressedThisFrame;
                    case 6: return kb.digit6Key.wasPressedThisFrame;
                }
            }
            return false;
#else
            return Input.GetKeyDown(KeyCode.Alpha0 + digit);
#endif
        }

        private static bool WasGroupKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.G);
#endif
        }

        private static bool WasClearKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.digit0Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha0);
#endif
        }
    }
}
