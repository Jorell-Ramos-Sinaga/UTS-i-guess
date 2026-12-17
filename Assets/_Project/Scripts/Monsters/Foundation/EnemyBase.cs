using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Shared enemy identity and lifecycle coordinator.
    /// Connects EnemyDefinition, EnemyStats, and EnemyMovement, and exposes clean
    /// lifecycle events, damage handling, active registry, and future ability extension hooks.
    /// </summary>
    [RequireComponent(typeof(EnemyStats))]
    [RequireComponent(typeof(EnemyMovement))]
    public class EnemyBase : CombatEntityBase
    {
        private static readonly List<EnemyBase> activeEnemies = new List<EnemyBase>();
        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");

        [Header("Components")]
        [SerializeField] private EnemyStats stats;
        [SerializeField] private EnemyMovement movement;

        [Header("Runtime Identity")]
        [SerializeField] private EnemyDefinition definition;
        [SerializeField] private int originWaveIndex = -1;
        [SerializeField] private bool isSummonedByBoss;
        [SerializeField] private ArenaPath assignedPath;
        [SerializeField] private SpawnId assignedSpawnId = SpawnId.SpawnA;

        [Header("Hit & Death Feedback (Placeholder)")]
        [SerializeField] private bool enableHitFlash = true;
        [SerializeField] private Color hitFlashColor = Color.white;
        [SerializeField] private float hitFlashDuration = 0.10f;
        [SerializeField] private float hitScalePunch = 1.12f;
        [SerializeField] private bool enableDeathPop = true;

        private bool hasCompletedLifecycle;
        private bool hasAppliedLeakDamage;
        private bool isInvulnerable;
        private float maxRageArmorHp;
        private float currentRageArmorHp;
        private Renderer[] cachedRenderers;
        private MaterialPropertyBlock hitFlashBlock;
        private Coroutine hitFlashCoroutine;
        private Vector3 baseLocalScale = Vector3.one;

        public static IReadOnlyList<EnemyBase> ActiveEnemies => activeEnemies;

        public EnemyDefinition Definition => definition;
        public EnemyStats Stats => stats;
        public EnemyMovement Movement => movement;
        public EnemyTypeId TypeId => definition != null ? definition.TypeId : default;
        public EnemyCategory Category => definition != null ? definition.Category : EnemyCategory.Ordinary;
        public int OriginWaveIndex => originWaveIndex;
        public bool BelongsToWave => originWaveIndex >= 0;
        public bool IsSummonedByBoss => isSummonedByBoss;
        public bool HasCompletedLifecycle => hasCompletedLifecycle;
        public override bool IsAlive => !hasCompletedLifecycle && stats != null && stats.IsAlive;
        public override bool IsInvulnerable => isInvulnerable;
        public float MaxRageArmorHp => maxRageArmorHp;
        public float CurrentRageArmorHp => currentRageArmorHp;
        public bool HasActiveRageArmor => currentRageArmorHp > 0f;
        public float PathProgress => movement != null ? movement.PathProgressDistance : 0f;
        public ArenaPath AssignedPath => assignedPath;
        public SpawnId AssignedSpawnId => assignedSpawnId;
        public LogicalPathId AssignedLogicalPathId => assignedPath != null ? assignedPath.LogicalPathId : LogicalPathId.Path1;

        /// <summary>
        /// Remaining distance along this enemy's own AssignedPath to the Base:
        /// RemainingDistance = AssignedPath.TotalLength - DistanceTravelled.
        /// Clamps negative values safely to 0 and returns PositiveInfinity if no valid route is assigned.
        /// </summary>
        public float RemainingDistanceToBase
        {
            get
            {
                float totalLen = (assignedPath != null && assignedPath.IsValidRoute())
                    ? assignedPath.TotalLength
                    : (movement != null ? movement.TotalRouteLength : 0f);

                if (float.IsNaN(totalLen) || float.IsInfinity(totalLen) || totalLen <= 0f)
                {
                    return float.PositiveInfinity;
                }

                float travelled = movement != null ? movement.PathProgressDistance : 0f;
                if (float.IsNaN(travelled) || float.IsInfinity(travelled) || travelled < 0f)
                {
                    travelled = 0f;
                }

                return Mathf.Max(0f, totalLen - travelled);
            }
        }

        /// <summary>
        /// Fired after stats and movement have been initialized for a new journey.
        /// </summary>
        public event Action<EnemyBase> OnInitialized;

        /// <summary>
        /// Fired when this enemy takes combat damage. Second parameter is the HP lost.
        /// </summary>
        public event Action<EnemyBase, float> OnDamaged;

        /// <summary>
        /// Fired when an enemy's Rage Armor HP reaches zero.
        /// </summary>
        public event Action<EnemyBase> OnRageArmorDepleted;

        /// <summary>
        /// Global event fired when any EnemyBase is defeated in combat, before instance-level wave listeners.
        /// Allows economy listeners to award final-enemy kill rewards before level completion transitions.
        /// </summary>
        public static event Action<EnemyBase> OnAnyEnemyDied;

        /// <summary>
        /// Fired when this enemy is defeated in combat (HP reaches zero). Does not trigger Base leak damage.
        /// </summary>
        public event Action<EnemyBase> OnDied;

        /// <summary>
        /// Global event fired when any EnemyBase reaches the Base, before instance-level wave listeners.
        /// Second parameter is the configured LeakDamage.
        /// </summary>
        public static event Action<EnemyBase, int> OnAnyEnemyReachedBase;

        /// <summary>
        /// Fired when this enemy reaches the Base. Second parameter is the configured LeakDamage.
        /// </summary>
        public event Action<EnemyBase, int> OnReachedBase;

        /// <summary>
        /// Fired immediately before this enemy instance is removed from the scene.
        /// </summary>
        public event Action<EnemyBase> OnDespawning;

        private void Reset()
        {
            CacheComponents();
        }

        /// <summary>
        /// Refreshes the cached base scale after prefab instantiation or runtime scale adjustments
        /// so hit-flash reactions always preserve and return to the exact intended scale.
        /// </summary>
        public void RefreshBaseScale()
        {
            baseLocalScale = transform.localScale;
        }

        private void Awake()
        {
            CacheComponents();
            cachedRenderers = GetComponentsInChildren<Renderer>(true);
            baseLocalScale = transform.localScale;
        }

        private void OnEnable()
        {
            CacheComponents();
            if (!activeEnemies.Contains(this))
            {
                activeEnemies.Add(this);
            }

            if (movement != null)
            {
                movement.OnReachedBase += HandleReachedBase;
            }
        }

        private void OnDisable()
        {
            activeEnemies.Remove(this);

            if (movement != null)
            {
                movement.OnReachedBase -= HandleReachedBase;
            }
        }

        private void Update()
        {
            if (definition != null && !hasCompletedLifecycle && stats != null && !stats.IsAlive)
            {
                Die();
            }
        }

        /// <summary>
        /// Initializes this enemy instance from its EnemyDefinition and starts moving along the given ArenaPath.
        /// Pass originWaveIndex >= 0 for wave-spawned enemies, or -1 for manual/non-wave spawns.
        /// </summary>
        public void Initialize(
            EnemyDefinition enemyDefinition,
            ArenaPath arenaPath,
            int waveIndex = -1,
            SpawnId spawnId = SpawnId.SpawnA)
        {
            InitializeInternal(enemyDefinition, arenaPath, waveIndex, startDistanceAlongPath: 0f, summonedByBoss: false, spawnId: spawnId);
        }

        /// <summary>
        /// Initializes a Boss-summoned enemy at a clamped distance along ArenaPath, retaining its inherited route and SpawnId.
        /// Preserves wave ownership for wave/victory tracking while marking IsSummonedByBoss so 0 Coins are awarded.
        /// </summary>
        public void InitializeSummoned(
            EnemyDefinition enemyDefinition,
            ArenaPath arenaPath,
            float startDistanceAlongPath,
            int waveIndex = -1,
            SpawnId spawnId = SpawnId.SpawnA)
        {
            InitializeInternal(enemyDefinition, arenaPath, waveIndex, startDistanceAlongPath, summonedByBoss: true, spawnId: spawnId);
        }

        private void InitializeInternal(
            EnemyDefinition enemyDefinition,
            ArenaPath arenaPath,
            int waveIndex,
            float startDistanceAlongPath,
            bool summonedByBoss,
            SpawnId spawnId)
        {
            CacheComponents();

            definition = enemyDefinition;
            originWaveIndex = waveIndex;
            isSummonedByBoss = summonedByBoss;
            assignedPath = arenaPath;
            assignedSpawnId = spawnId;
            hasCompletedLifecycle = false;
            hasAppliedLeakDamage = false;
            isInvulnerable = false;
            maxRageArmorHp = 0f;
            currentRageArmorHp = 0f;

            stats.Initialize(definition);

            int barrackPhases = (definition != null && (definition.PlannedAbilities & EnemyPlannedAbility.PhaseThroughSingleBlocker) != 0)
                ? Mathf.Max(0, definition.PlannedMaxPhaseThroughPerJourney)
                : 0;
            movement.ConfigureBarrackPhaseThrough(barrackPhases);
            movement.InitializeAtPathDistance(arenaPath, stats.MoveSpeed, startDistanceAlongPath);

            if (GetComponent<EnemyHealthBar>() == null)
            {
                gameObject.AddComponent<EnemyHealthBar>();
            }

            OnJourneyStarted();
            OnInitialized?.Invoke(this);
        }

        public void SetInvulnerable(bool invulnerable)
        {
            isInvulnerable = invulnerable;
        }

        public void ConfigureRageArmor(float armorHp)
        {
            maxRageArmorHp = Mathf.Max(0f, armorHp);
            currentRageArmorHp = maxRageArmorHp;
        }

        /// <summary>
        /// Applies raw prototype combat damage to this enemy. Kills and removes the enemy if HP reaches zero.
        /// </summary>
        public override void TakeDamage(float amount)
        {
            if (!IsAlive || isInvulnerable || amount <= 0f) return;

            float totalApplied = 0f;
            bool rageArmorDepletedNow = false;

            if (currentRageArmorHp > 0f)
            {
                float mitigated = EnemyStats.CalculateMitigatedDamage(amount, stats.Defense);
                if (mitigated <= 0f) return;

                float absorbed = Mathf.Min(currentRageArmorHp, mitigated);
                currentRageArmorHp -= absorbed;
                totalApplied += absorbed;

                if (currentRageArmorHp <= 0.0001f)
                {
                    currentRageArmorHp = 0f;
                    rageArmorDepletedNow = true;
                }

                float overflowMitigated = mitigated - absorbed;
                if (overflowMitigated > 0.0001f)
                {
                    totalApplied += stats.ApplyMitigatedDamage(overflowMitigated);
                }
            }
            else
            {
                totalApplied = stats.ApplyDamage(amount);
            }

            if (totalApplied <= 0f) return;

            OnDamaged?.Invoke(this, totalApplied);

            if (rageArmorDepletedNow)
            {
                OnRageArmorDepleted?.Invoke(this);
            }

            if (!stats.IsAlive)
            {
                Die();
                return;
            }

            if (enableHitFlash && isActiveAndEnabled)
            {
                TriggerHitFlash();
            }
        }

        /// <summary>
        /// Resets per-journey ability states (Wraith single-Barrack phase charge and Boss ability controllers).
        /// </summary>
        protected virtual void OnJourneyStarted()
        {
            if (definition == null) return;

            int barrackPhases = (definition.PlannedAbilities & EnemyPlannedAbility.PhaseThroughSingleBlocker) != 0
                ? Mathf.Max(0, definition.PlannedMaxPhaseThroughPerJourney)
                : 0;
            float phaseRecharge = (definition.PlannedAbilities & EnemyPlannedAbility.RepeatablePhaseThrough) != 0
                ? definition.PhaseThroughRechargeCooldown
                : 0f;
            if (movement != null)
            {
                movement.ConfigureBarrackPhaseThrough(barrackPhases, phaseRecharge);
            }

            const EnemyPlannedAbility BossMask = EnemyPlannedAbility.CallOfTheTrunks | EnemyPlannedAbility.RootEmergence;
            if ((definition.PlannedAbilities & BossMask) != 0)
            {
                ForestGuardianAbilityController bossAbilities = GetComponent<ForestGuardianAbilityController>();
                if (bossAbilities == null)
                {
                    bossAbilities = gameObject.AddComponent<ForestGuardianAbilityController>();
                }
                bossAbilities.InitializeFromDefinition(definition);
            }

            const EnemyPlannedAbility ActIIMask =
                EnemyPlannedAbility.SplitOnDeath |
                EnemyPlannedAbility.TombHealRedistribute |
                EnemyPlannedAbility.BombTowerLock |
                EnemyPlannedAbility.RangedTowerAttack |
                EnemyPlannedAbility.RageArmor |
                EnemyPlannedAbility.SandstormSpawn |
                EnemyPlannedAbility.BuriedSummoning |
                EnemyPlannedAbility.CrushingSandBolt;
            if ((definition.PlannedAbilities & ActIIMask) != 0)
            {
                ActIIEnemyAbilityController actIIAbilities = GetComponent<ActIIEnemyAbilityController>();
                if (actIIAbilities == null)
                {
                    actIIAbilities = gameObject.AddComponent<ActIIEnemyAbilityController>();
                }
                actIIAbilities.InitializeFromDefinition(definition);
            }

            const EnemyPlannedAbility ActIIIMask =
                EnemyPlannedAbility.IceWraithBlink |
                EnemyPlannedAbility.IceWardenExclusiveMode |
                EnemyPlannedAbility.IceBombAreaSlow |
                EnemyPlannedAbility.CrystalAnchorOnDeath |
                EnemyPlannedAbility.AfterimagePullBackOnDeath |
                EnemyPlannedAbility.CorruptedKingBoss;
            if ((definition.PlannedAbilities & ActIIIMask) != 0)
            {
                ActIIIEnemyAbilityController actIIIAbilities = GetComponent<ActIIIEnemyAbilityController>();
                if (actIIIAbilities == null)
                {
                    actIIIAbilities = gameObject.AddComponent<ActIIIEnemyAbilityController>();
                }
                actIIIAbilities.InitializeFromDefinition(definition);
            }
        }

        /// <summary>
        /// Cleanly removes this enemy instance from the scene.
        /// </summary>
        public void Despawn()
        {
            if (hasCompletedLifecycle) return;
            hasCompletedLifecycle = true;
            activeEnemies.Remove(this);

            if (movement != null)
            {
                movement.StopMovement();
            }

            OnDespawning?.Invoke(this);
            Destroy(gameObject);
        }

        private void Die()
        {
            if (hasCompletedLifecycle) return;
            hasCompletedLifecycle = true;
            activeEnemies.Remove(this);

            if (movement != null)
            {
                movement.StopMovement();
            }

            string label = definition != null ? definition.DisplayName : name;
            Debug.Log($"[EnemyBase] {label} defeated in combat.");

            if (enableDeathPop)
            {
                Material popMat = (cachedRenderers != null && cachedRenderers.Length > 0 && cachedRenderers[0] != null)
                    ? cachedRenderers[0].sharedMaterial
                    : null;
                PlaceholderDeathPop.Spawn(transform.position, popMat);
            }

            try { OnAnyEnemyDied?.Invoke(this); } catch (Exception ex) { Debug.LogError($"[EnemyBase] OnAnyEnemyDied error: {ex.Message}"); }
            try { OnDied?.Invoke(this); } catch (Exception ex) { Debug.LogError($"[EnemyBase] OnDied error: {ex.Message}"); }
            try { OnDespawning?.Invoke(this); } catch (Exception ex) { Debug.LogError($"[EnemyBase] OnDespawning error: {ex.Message}"); }

            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void HandleReachedBase()
        {
            if (hasCompletedLifecycle || hasAppliedLeakDamage) return;
            hasCompletedLifecycle = true;
            hasAppliedLeakDamage = true;
            activeEnemies.Remove(this);

            int leakDamage = stats != null ? stats.LeakDamage : 1;
            string label = definition != null ? definition.DisplayName : name;
            Debug.Log($"[EnemyBase] {label} reached Base (Leak Damage: {leakDamage}).");

            // Notify Base health before wave listeners so a fatal leak transitions Base to Defeated first.
            OnAnyEnemyReachedBase?.Invoke(this, leakDamage);
            OnReachedBase?.Invoke(this, leakDamage);
            OnDespawning?.Invoke(this);
            Destroy(gameObject);
        }

        private void TriggerHitFlash()
        {
            if (cachedRenderers == null || cachedRenderers.Length == 0) return;

            if (hitFlashCoroutine != null)
            {
                StopCoroutine(hitFlashCoroutine);
            }

            hitFlashCoroutine = StartCoroutine(HitFlashRoutine());
        }

        private IEnumerator HitFlashRoutine()
        {
            hitFlashBlock ??= new MaterialPropertyBlock();
            hitFlashBlock.SetColor(BaseColorPropertyId, hitFlashColor);

            float safePunch = Mathf.Max(1.0f, hitScalePunch);
            transform.localScale = baseLocalScale * safePunch;

            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                if (cachedRenderers[i] != null)
                {
                    cachedRenderers[i].SetPropertyBlock(hitFlashBlock);
                }
            }

            yield return new WaitForSeconds(hitFlashDuration);

            transform.localScale = baseLocalScale;

            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                if (cachedRenderers[i] != null)
                {
                    cachedRenderers[i].SetPropertyBlock(null);
                }
            }

            hitFlashCoroutine = null;
        }

        private void CacheComponents()
        {
            if (stats == null) stats = GetComponent<EnemyStats>();
            if (movement == null) movement = GetComponent<EnemyMovement>();
        }
    }
}
