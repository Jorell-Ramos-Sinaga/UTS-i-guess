using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Modular Boss ability controller for the Act I Boss (Forest Guardian):
    /// 1. Call of the Trunks: Summons 2 regular Trunk enemies every 15s (max 4 living summoned Trunks)
    ///    near the Forest Guardian along ArenaPath, registered with WaveManager and granting 0 Coins.
    /// 2. Root Emergence: Triggers once per distinct stop event when Forest Guardian is physically blocked
    ///    by a player unit, spawning 3 roots on nearby valid Path cells (10 damage + immediate removal if hitting
    ///    a BarrackTower or BarrackSoldier; otherwise an 8s temporary Barrack-placement restriction, max 6 active).
    /// </summary>
    [RequireComponent(typeof(EnemyBase))]
    public class ForestGuardianAbilityController : MonoBehaviour
    {
        [Header("Ability 1 — Call of the Trunks")]
        [SerializeField] private bool enableCallOfTheTrunks = true;
        [Min(1)]
        [SerializeField] private int summonCountPerActivation = 2;
        [Min(0.5f)]
        [SerializeField] private float summonCooldown = 15f;
        [Min(1)]
        [SerializeField] private int maxLivingSummonedTrunks = 4;
        [Min(0.2f)]
        [SerializeField] private float summonPathOffset = 1.0f;

        [Header("Ability 2 — Root Emergence")]
        [SerializeField] private bool enableRootEmergence = true;
        [Min(1)]
        [SerializeField] private int rootsPerActivation = 3;
        [Min(0f)]
        [SerializeField] private float rootDamage = 10f;
        [Min(0.5f)]
        [SerializeField] private float rootDuration = 8f;
        [Min(1)]
        [SerializeField] private int maxActiveRoots = 6;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private float summonCooldownRemaining;
        [SerializeField] private bool wasBlockedInCurrentStopEvent;
        [SerializeField] private int callOfTheTrunksActivations;
        [SerializeField] private int rootEmergenceActivations;

        private readonly List<EnemyBase> livingSummonedTrunks = new List<EnemyBase>();

        private EnemyBase enemyBase;
        private EnemyMovement movement;
        private EnemySpawner cachedSpawner;
        private WaveManager cachedWaveManager;
        private ArenaGrid cachedGrid;
        private MapPathTopology cachedTopology;

        public bool EnableCallOfTheTrunks => enableCallOfTheTrunks;
        public int SummonCountPerActivation => summonCountPerActivation;
        public float SummonCooldown => summonCooldown;
        public int MaxLivingSummonedTrunks => maxLivingSummonedTrunks;
        public float SummonCooldownRemaining => summonCooldownRemaining;
        public IReadOnlyList<EnemyBase> LivingSummonedTrunks => livingSummonedTrunks;
        public int LivingSummonedTrunkCount
        {
            get
            {
                PruneSummonedTrunks();
                return livingSummonedTrunks.Count;
            }
        }

        public bool EnableRootEmergence => enableRootEmergence;
        public int RootsPerActivation => rootsPerActivation;
        public float RootDamage => rootDamage;
        public float RootDuration => rootDuration;
        public int MaxActiveRoots => maxActiveRoots;
        public bool WasBlockedInCurrentStopEvent => wasBlockedInCurrentStopEvent;
        public int CallOfTheTrunksActivations => callOfTheTrunksActivations;
        public int RootEmergenceActivations => rootEmergenceActivations;

        public event Action<IReadOnlyList<EnemyBase>> OnCallOfTheTrunksActivated;
        public event Action<int> OnRootEmergenceActivated;

        private void Awake()
        {
            enemyBase = GetComponent<EnemyBase>();
            movement = GetComponent<EnemyMovement>();
        }

        /// <summary>
        /// Configures Boss abilities from EnemyDefinition and resets runtime state for a new journey.
        /// </summary>
        public void InitializeFromDefinition(EnemyDefinition definition)
        {
            if (enemyBase == null) enemyBase = GetComponent<EnemyBase>();
            if (movement == null) movement = GetComponent<EnemyMovement>();

            if (definition != null)
            {
                enableCallOfTheTrunks = (definition.PlannedAbilities & EnemyPlannedAbility.CallOfTheTrunks) != 0;
                enableRootEmergence = (definition.PlannedAbilities & EnemyPlannedAbility.RootEmergence) != 0;

                summonCountPerActivation = definition.CallOfTheTrunksCount;
                summonCooldown = definition.CallOfTheTrunksCooldown;
                maxLivingSummonedTrunks = definition.CallOfTheTrunksMaxLiving;
                summonPathOffset = definition.CallOfTheTrunksSpawnOffset;

                rootsPerActivation = definition.RootEmergenceCount;
                rootDamage = definition.RootEmergenceDamage;
                rootDuration = definition.RootEmergenceDuration;
                maxActiveRoots = definition.RootEmergenceMaxActive;
            }

            livingSummonedTrunks.Clear();
            summonCooldownRemaining = summonCooldown;
            wasBlockedInCurrentStopEvent = false;
            callOfTheTrunksActivations = 0;
            rootEmergenceActivations = 0;
        }

        /// <summary>
        /// Binds explicit spawner, topology, grid, and wave-manager references so multi-spawn Guardians
        /// deterministically use the exact spawner and topology that created them.
        /// </summary>
        public void BindRuntimeContext(
            EnemySpawner spawner,
            MapPathTopology topology = null,
            ArenaGrid grid = null,
            WaveManager waveManager = null)
        {
            if (spawner != null) cachedSpawner = spawner;
            cachedTopology = topology;
            if (grid != null) cachedGrid = grid;
            if (waveManager != null) cachedWaveManager = waveManager;
        }

        private void Update()
        {
            if (enemyBase == null || !enemyBase.IsAlive) return;
            if (movement == null || movement.HasReachedBase) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded) return;

            // 1. Root Emergence — trigger once per distinct stop event caused by a blocking player unit.
            bool isCurrentlyBlockedByPlayerUnit =
                movement.IsBlockedByObstruction
                && movement.CurrentObstruction != null
                && movement.CurrentObstruction.IsAlive;

            if (enableRootEmergence)
            {
                if (isCurrentlyBlockedByPlayerUnit && !wasBlockedInCurrentStopEvent)
                {
                    wasBlockedInCurrentStopEvent = true;
                    ActivateRootEmergence();
                }
                else if (!isCurrentlyBlockedByPlayerUnit && wasBlockedInCurrentStopEvent)
                {
                    wasBlockedInCurrentStopEvent = false;
                }
            }

            // 2. Call of the Trunks — 15s cooldown, max 4 living summoned Trunks.
            if (enableCallOfTheTrunks)
            {
                PruneSummonedTrunks();

                if (summonCooldownRemaining > 0f)
                {
                    summonCooldownRemaining = Mathf.Max(0f, summonCooldownRemaining - Time.deltaTime);
                }

                if (summonCooldownRemaining <= 0f && livingSummonedTrunks.Count < maxLivingSummonedTrunks)
                {
                    TryActivateCallOfTheTrunks(ignoreCooldown: true);
                }
            }
        }

        /// <summary>
        /// Attempts to summon up to summonCountPerActivation Trunk enemies near Forest Guardian along ArenaPath,
        /// strictly respecting maxLivingSummonedTrunks and registering wave-owned summons with WaveManager.
        /// Returns the newly spawned Trunk instances.
        /// </summary>
        public List<EnemyBase> TryActivateCallOfTheTrunks(bool ignoreCooldown = false)
        {
            List<EnemyBase> spawnedNow = new List<EnemyBase>();
            if (!enableCallOfTheTrunks) return spawnedNow;
            if (enemyBase == null || !enemyBase.IsAlive) return spawnedNow;
            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded) return spawnedNow;

            PruneSummonedTrunks();

            if (!ignoreCooldown && summonCooldownRemaining > 0f)
            {
                return spawnedNow;
            }

            int availableSlots = maxLivingSummonedTrunks - livingSummonedTrunks.Count;
            if (availableSlots <= 0)
            {
                return spawnedNow;
            }

            EnemySpawner spawner = ResolveSpawner();
            if (spawner == null)
            {
                return spawnedNow;
            }

            MapPathTopology topology = ResolveTopology(spawner);
            ArenaPath guardianPath = enemyBase.AssignedPath;
            SpawnId guardianSpawnId = enemyBase.AssignedSpawnId;

            // Legacy single-path fallback ONLY when no MapPathTopology exists in the scene
            if (guardianPath == null && topology == null)
            {
                guardianPath = spawner.Path;
            }

            if (guardianPath == null || !guardianPath.IsValidRoute())
            {
                Debug.LogError($"[ForestGuardianAbilityController] '{name}' has no valid AssignedPath; refusing to summon Trunks onto a default route.");
                return spawnedNow;
            }

            int toSpawn = Mathf.Min(summonCountPerActivation, availableSlots);
            float guardianDist = movement != null ? movement.PathProgressDistance : 0f;
            float totalLen = guardianPath.TotalLength;
            float maxPathDist = Mathf.Max(0.2f, totalLen - 0.5f);

            WaveManager wm = ResolveWaveManager();

            for (int i = 0; i < toSpawn; i++)
            {
                // Alternate ahead and behind the Guardian along its AssignedPath while staying strictly on valid path segments.
                float signedOffset;
                if (guardianDist >= summonPathOffset + 0.2f)
                {
                    signedOffset = (i % 2 == 0)
                        ? summonPathOffset * ((i / 2) + 1)
                        : -summonPathOffset * ((i / 2) + 1);
                }
                else
                {
                    signedOffset = summonPathOffset * (i + 1) * 0.65f;
                }

                float spawnDist = Mathf.Clamp(guardianDist + signedOffset, 0.1f, maxPathDist);
                EnemyBase trunk = spawner.SpawnSummonedEnemy(
                    EnemyTypeId.Trunk,
                    guardianPath,
                    guardianSpawnId,
                    spawnDist,
                    enemyBase.OriginWaveIndex);
                if (trunk == null) continue;

                livingSummonedTrunks.Add(trunk);
                spawnedNow.Add(trunk);

                if (enemyBase.BelongsToWave && wm != null)
                {
                    wm.RegisterSummonedWaveEnemy(trunk);
                }
            }

            if (spawnedNow.Count > 0)
            {
                summonCooldownRemaining = summonCooldown;
                callOfTheTrunksActivations++;
                OnCallOfTheTrunksActivated?.Invoke(spawnedNow);
            }

            return spawnedNow;
        }

        /// <summary>
        /// Spawns rootsPerActivation roots on valid Path cells belonging strictly to this Guardian's logical path.
        /// </summary>
        public int ActivateRootEmergence()
        {
            if (!enableRootEmergence) return 0;
            if (enemyBase == null || !enemyBase.IsAlive) return 0;
            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded) return 0;

            ArenaGrid grid = ResolveGrid();
            if (grid == null) return 0;

            EnemySpawner spawner = ResolveSpawner();
            MapPathTopology topology = ResolveTopology(spawner);
            ArenaPath guardianPath = enemyBase.AssignedPath;

            if (guardianPath == null && topology == null && spawner != null)
            {
                guardianPath = spawner.Path;
            }

            RootObstacleManager rootMgr = RootObstacleManager.EnsureInstance();
            int count = rootMgr.ActivateRootEmergence(
                transform.position,
                grid,
                guardianPath,
                topology,
                rootsPerActivation,
                rootDamage,
                rootDuration,
                maxActiveRoots);

            if (count > 0)
            {
                rootEmergenceActivations++;
                OnRootEmergenceActivated?.Invoke(count);
            }

            return count;
        }

        private void PruneSummonedTrunks()
        {
            for (int i = livingSummonedTrunks.Count - 1; i >= 0; i--)
            {
                if (livingSummonedTrunks[i] == null || !livingSummonedTrunks[i].IsAlive)
                {
                    livingSummonedTrunks.RemoveAt(i);
                }
            }
        }

        private EnemySpawner ResolveSpawner()
        {
            if (cachedSpawner == null)
            {
                cachedSpawner = FindAnyObjectByType<EnemySpawner>();
            }
            return cachedSpawner;
        }

        private WaveManager ResolveWaveManager()
        {
            if (cachedWaveManager == null)
            {
                cachedWaveManager = FindAnyObjectByType<WaveManager>();
            }
            return cachedWaveManager;
        }

        private ArenaGrid ResolveGrid()
        {
            if (cachedGrid == null)
            {
                cachedGrid = FindAnyObjectByType<ArenaGrid>();
            }
            return cachedGrid;
        }

        private MapPathTopology ResolveTopology(EnemySpawner spawner)
        {
            if (spawner != null && spawner.PathTopology != null)
            {
                cachedTopology = spawner.PathTopology;
                return cachedTopology;
            }
            if (cachedTopology == null)
            {
                cachedTopology = FindAnyObjectByType<MapPathTopology>();
            }
            return cachedTopology;
        }
    }
}
