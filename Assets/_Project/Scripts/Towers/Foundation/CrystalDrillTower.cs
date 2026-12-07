using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Combat;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Act II (The Sunken Empire) Path Tower: Crystal Drill.
    /// - Occupies a valid Path cell and physically obstructs enemies via IPathObstruction.
    /// - Rotary Drill (Lv1+): continuous close-range drill damage with low per-hit damage and high attack speed.
    /// - Ground Breaker (Lv2+) & Ground Breaker+ (Lv4+): after configurable hits, slams the ground and sends a
    ///   straight wave/line along the Path damaging multiple enemies; upgrading increases wave width and damage.
    /// - Overdrive (Lv3+) & Overdrive+ (Lv5+): after collecting configurable hits, enters a temporary fast-attack
    ///   mode and cleanly returns to normal; upgrading extends Overdrive duration.
    /// </summary>
    public class CrystalDrillTower : PathTowerBehaviorBase
    {
        [Header("Configured Stats (Populated from TowerDefinition — Provisional / TBD)")]
        [SerializeField] private CrystalDrillConfig config = CrystalDrillConfig.CreateProvisionalDefaults();

        [Header("Placeholder Visual Feedback")]
        [SerializeField] private Transform drillHeadVisual;
        [SerializeField] private Transform groundBreakerWaveVisual;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private float maxHp = 100f;
        [SerializeField] private float currentHp = 100f;
        [SerializeField] private int currentLevel = 1;
        [SerializeField] private bool isAlive;
        [SerializeField] private bool isOverdriveActive;

        private TowerBase towerBase;
        private ArenaGrid arenaGrid;
        private TowerPlacementController placementController;
        private bool isInitialized;

        // Rotary Drill runtime state
        private float attackCooldown;
        private int totalRotaryHits;
        private EnemyBase lastRotaryTarget;

        // Ground Breaker runtime state
        private int groundBreakerHitCounter;
        private int groundBreakerTriggerCount;
        private int lastGroundBreakerEnemiesHit;
        private float waveVisualTimer;

        // Overdrive runtime state
        private int overdriveHitCounter;
        private float overdriveRemainingDuration;
        private int overdriveActivationCount;

        public CrystalDrillConfig Config => config;
        public override float MaxHp => maxHp;
        public override float CurrentHp => currentHp;
        public override int CurrentLevel => currentLevel;
        public override bool IsAlive => isAlive && currentHp > 0f;
        public override bool IsInitialized => isInitialized;
        public int TotalRotaryHits => totalRotaryHits;
        public EnemyBase LastRotaryTarget => lastRotaryTarget;
        public int GroundBreakerHitCounter => groundBreakerHitCounter;
        public int GroundBreakerTriggerCount => groundBreakerTriggerCount;
        public int LastGroundBreakerEnemiesHit => lastGroundBreakerEnemiesHit;
        public bool IsOverdriveActive => isOverdriveActive;
        public float OverdriveRemainingDuration => Mathf.Max(0f, overdriveRemainingDuration);
        public int OverdriveActivationCount => overdriveActivationCount;

        public bool IsGroundBreakerUnlocked => currentLevel >= config.groundBreakerUnlockLevel;
        public bool IsGroundBreakerPlusUnlocked => currentLevel >= config.groundBreakerPlusUnlockLevel;
        public bool IsOverdriveUnlocked => currentLevel >= config.overdriveUnlockLevel;
        public bool IsOverdrivePlusUnlocked => currentLevel >= config.overdrivePlusUnlockLevel;

        public float ActiveAttackSpeedMultiplier =>
            isOverdriveActive ? Mathf.Max(1.1f, config.overdriveAttackSpeedMultiplier) : 1.0f;

        public float EffectiveAttackInterval =>
            Mathf.Max(0.03f, Mathf.Max(0.05f, config.drillAttackInterval) / ActiveAttackSpeedMultiplier);

        public float ActiveGroundBreakerWaveWidth =>
            IsGroundBreakerPlusUnlocked
                ? Mathf.Max(0.5f, config.groundBreakerPlusWaveWidth)
                : Mathf.Max(0.5f, config.groundBreakerBaseWaveWidth);

        public float ActiveGroundBreakerDamage =>
            IsGroundBreakerPlusUnlocked
                ? Mathf.Max(0.1f, config.groundBreakerPlusDamage)
                : Mathf.Max(0.1f, config.groundBreakerBaseDamage);

        public float ActiveOverdriveDuration =>
            IsOverdrivePlusUnlocked
                ? Mathf.Max(0.5f, config.overdrivePlusDuration)
                : Mathf.Max(0.5f, config.overdriveBaseDuration);

        // IPathObstruction
        public override ObstructionKind Kind => ObstructionKind.Barrack;
        public override Vector3 Position => transform.position;
        public override float BlockRadius => Mathf.Max(0.2f, config.blockRadius);

        public event Action<CrystalDrillTower, float> OnDamaged;
        public event Action<CrystalDrillTower> OnDestroyed;
        public event Action<CrystalDrillTower, EnemyBase, float> OnRotaryHit;
        public event Action<CrystalDrillTower, int, float, float> OnGroundBreakerTriggered;
        public event Action<CrystalDrillTower, float> OnOverdriveStarted;
        public event Action<CrystalDrillTower> OnOverdriveEnded;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
            if (groundBreakerWaveVisual != null)
            {
                groundBreakerWaveVisual.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (isInitialized && IsAlive)
            {
                PathObstructionRegistry.Register(this);
            }
        }

        private void OnDisable()
        {
            PathObstructionRegistry.Unregister(this);
        }

        public void InitializeFromPlacement(
            TowerDefinition definition,
            ArenaGrid grid,
            TowerPlacementController ownerPlacementController)
        {
            arenaGrid = grid;
            placementController = ownerPlacementController;

            if (definition != null && definition.IsCrystalDrillTower)
            {
                config = definition.CrystalDrillSettings;
                currentLevel = definition.TowerLevel;
            }
            else
            {
                currentLevel = 1;
            }

            maxHp = Mathf.Max(1f, config.buildingMaxHp);
            currentHp = maxHp;
            isAlive = true;
            isInitialized = true;

            attackCooldown = 0f;
            totalRotaryHits = 0;
            lastRotaryTarget = null;
            groundBreakerHitCounter = 0;
            groundBreakerTriggerCount = 0;
            lastGroundBreakerEnemiesHit = 0;
            waveVisualTimer = 0f;
            overdriveHitCounter = 0;
            isOverdriveActive = false;
            overdriveRemainingDuration = 0f;
            overdriveActivationCount = 0;

            if (groundBreakerWaveVisual != null)
            {
                groundBreakerWaveVisual.gameObject.SetActive(false);
            }

            PathObstructionRegistry.Register(this);
        }

        public void ApplyUpgradeConfig(CrystalDrillConfig upgradedConfig, int newLevel)
        {
            float oldMaxHp = maxHp;
            config = upgradedConfig;
            currentLevel = Mathf.Max(1, newLevel);

            float newMaxHp = Mathf.Max(1f, config.buildingMaxHp);
            float hpDelta = Mathf.Max(0f, newMaxHp - oldMaxHp);
            maxHp = newMaxHp;
            if (IsAlive)
            {
                currentHp = Mathf.Min(maxHp, currentHp + hpDelta);
            }
        }

        public override float TakeDamage(float amount)
        {
            if (!IsAlive || amount <= 0f) return 0f;

            float prev = currentHp;
            currentHp = Mathf.Max(0f, currentHp - amount);
            float applied = prev - currentHp;
            if (applied <= 0f) return 0f;

            OnDamaged?.Invoke(this, applied);
            if (currentHp <= 0f)
            {
                HandleDestroyed();
            }
            return applied;
        }

        private void Update()
        {
            if (!isInitialized || !IsAlive) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            // 1. Placeholder drill head rotation feedback (spins 2x faster during Overdrive)
            if (drillHeadVisual != null)
            {
                float spinMult = isOverdriveActive ? 2.0f : 1.0f;
                drillHeadVisual.Rotate(0f, config.drillSpinSpeedDegPerSec * spinMult * dt, 0f, Space.Self);
            }

            // 2. Ground Breaker wave visual fade-out
            if (waveVisualTimer > 0f)
            {
                waveVisualTimer -= dt;
                if (waveVisualTimer <= 0f && groundBreakerWaveVisual != null)
                {
                    groundBreakerWaveVisual.gameObject.SetActive(false);
                }
            }

            // 3. Overdrive duration tick & clean revert to normal speed
            if (isOverdriveActive)
            {
                overdriveRemainingDuration -= dt;
                if (overdriveRemainingDuration <= 0f)
                {
                    EndOverdrive();
                }
            }

            // 4. Rotary Drill continuous close-range attack
            if (attackCooldown > 0f)
            {
                attackCooldown = Mathf.Max(0f, attackCooldown - dt);
            }

            if (attackCooldown <= 0f)
            {
                EnemyBase target = FindNearestEnemyInDrillRange();
                if (target != null)
                {
                    PerformRotaryHit(target);
                    attackCooldown = EffectiveAttackInterval;
                }
            }
        }

        /// <summary>
        /// Executes a single Rotary Drill hit on the specified target, advancing Ground Breaker
        /// and Overdrive hit counters when unlocked.
        /// </summary>
        public bool PerformRotaryHit(EnemyBase target)
        {
            if (!isInitialized || !IsAlive || target == null || !target.IsAlive || target.IsInvulnerable) return false;

            float dmg = Mathf.Max(0.1f, config.drillDamagePerHit);
            Vector3 dirToTarget = target.transform.position - transform.position;
            dirToTarget.y = 0f;
            if (dirToTarget.sqrMagnitude < 0.0001f) dirToTarget = transform.forward;
            else dirToTarget.Normalize();

            target.TakeDamage(dmg);
            totalRotaryHits++;
            lastRotaryTarget = target;
            OnRotaryHit?.Invoke(this, target, dmg);

            // Ground Breaker / Ground Breaker+ hit counter
            if (IsGroundBreakerUnlocked)
            {
                groundBreakerHitCounter++;
                if (groundBreakerHitCounter >= Mathf.Max(1, config.groundBreakerHitsRequired))
                {
                    groundBreakerHitCounter = 0;
                    TryTriggerGroundBreaker(dirToTarget);
                }
            }

            // Overdrive / Overdrive+ hit counter (collects hits while not already in Overdrive)
            if (IsOverdriveUnlocked && !isOverdriveActive)
            {
                overdriveHitCounter++;
                if (overdriveHitCounter >= Mathf.Max(1, config.overdriveHitsRequired))
                {
                    overdriveHitCounter = 0;
                    StartOverdrive();
                }
            }

            return true;
        }

        /// <summary>
        /// Sends a straight Ground Breaker wave along the given XZ path direction, damaging all living
        /// enemies inside [0..waveLength] x [-waveWidth/2..+waveWidth/2].
        /// </summary>
        public int TryTriggerGroundBreaker(Vector3 waveDirection)
        {
            if (!isInitialized || !IsAlive || !IsGroundBreakerUnlocked) return 0;

            Vector3 flatDir = new Vector3(waveDirection.x, 0f, waveDirection.z);
            if (flatDir.sqrMagnitude < 0.0001f) flatDir = Vector3.forward;
            else flatDir.Normalize();

            Vector3 rightDir = new Vector3(-flatDir.z, 0f, flatDir.x);
            float length = Mathf.Max(1f, config.groundBreakerWaveLength);
            float width = ActiveGroundBreakerWaveWidth;
            float halfWidth = width * 0.5f;
            float waveDamage = ActiveGroundBreakerDamage;
            Vector3 origin = transform.position;

            // Show placeholder Ground Breaker wave visual
            if (groundBreakerWaveVisual != null)
            {
                groundBreakerWaveVisual.gameObject.SetActive(true);
                groundBreakerWaveVisual.position = origin + flatDir * (length * 0.5f) + Vector3.up * 0.12f;
                groundBreakerWaveVisual.rotation = Quaternion.LookRotation(flatDir, Vector3.up);
                groundBreakerWaveVisual.localScale = new Vector3(width, 0.15f, length);
                waveVisualTimer = 0.35f;
            }

            IReadOnlyList<EnemyBase> enemies = EnemyBase.ActiveEnemies;
            int hitCount = 0;
            if (enemies != null && enemies.Count > 0)
            {
                // Copy references first in case TakeDamage kills an enemy and mutates ActiveEnemies
                List<EnemyBase> hits = new List<EnemyBase>();
                for (int i = 0; i < enemies.Count; i++)
                {
                    EnemyBase e = enemies[i];
                    if (e == null || !e.IsAlive || e.IsInvulnerable) continue;

                    Vector3 rel = e.transform.position - origin;
                    rel.y = 0f;
                    float forwardProj = Vector3.Dot(rel, flatDir);
                    float sideProj = Mathf.Abs(Vector3.Dot(rel, rightDir));

                    if (forwardProj >= -0.5f && forwardProj <= length && sideProj <= halfWidth)
                    {
                        hits.Add(e);
                    }
                }

                for (int i = 0; i < hits.Count; i++)
                {
                    if (hits[i] != null && hits[i].IsAlive)
                    {
                        hits[i].TakeDamage(waveDamage);
                        hitCount++;
                    }
                }
            }

            groundBreakerTriggerCount++;
            lastGroundBreakerEnemiesHit = hitCount;
            OnGroundBreakerTriggered?.Invoke(this, hitCount, width, waveDamage);
            return hitCount;
        }

        private void StartOverdrive()
        {
            isOverdriveActive = true;
            overdriveRemainingDuration = ActiveOverdriveDuration;
            overdriveActivationCount++;
            OnOverdriveStarted?.Invoke(this, overdriveRemainingDuration);
        }

        private void EndOverdrive()
        {
            if (!isOverdriveActive) return;
            isOverdriveActive = false;
            overdriveRemainingDuration = 0f;
            OnOverdriveEnded?.Invoke(this);
        }

        public void ForceAdvanceOverdriveTimer(float deltaSeconds)
        {
            if (!isOverdriveActive || deltaSeconds <= 0f) return;
            overdriveRemainingDuration -= deltaSeconds;
            if (overdriveRemainingDuration <= 0f)
            {
                EndOverdrive();
            }
        }

        private EnemyBase FindNearestEnemyInDrillRange()
        {
            IReadOnlyList<EnemyBase> enemies = EnemyBase.ActiveEnemies;
            if (enemies == null || enemies.Count == 0) return null;

            float range = Mathf.Max(0.5f, config.drillRange);
            float rangeSqr = range * range;
            Vector3 myPos = transform.position;
            EnemyBase best = null;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyBase e = enemies[i];
                if (e == null || !e.IsAlive || e.IsInvulnerable) continue;

                Vector3 diff = e.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr <= rangeSqr && flatDistSqr < bestDistSqr)
                {
                    bestDistSqr = flatDistSqr;
                    best = e;
                }
            }

            return best;
        }

        private void HandleDestroyed()
        {
            if (!isAlive) return;
            isAlive = false;
            isOverdriveActive = false;
            PathObstructionRegistry.Unregister(this);

            if (arenaGrid != null && towerBase != null && towerBase.HasOccupiedCell)
            {
                arenaGrid.SetCellOccupied(towerBase.OccupiedCoordinate, false);
            }

            if (placementController != null && towerBase != null)
            {
                placementController.UnregisterDestroyedTower(towerBase);
            }

            OnDestroyed?.Invoke(this);
            Destroy(gameObject);
        }
    }
}
