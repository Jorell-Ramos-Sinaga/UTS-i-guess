using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Enemies;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Act II (The Sunken Empire) Side Tower controller: Sandbinder Tower.
    /// Works alongside TowerBase and TowerCombatController:
    /// - Sand Bolt (Lv1+): configures TowerCombatController projectiles with damage + brief slow.
    /// - Quicksand (Lv2+) & Quicksand+ (Lv4+): creates a quicksand zone that slows enemies (within safe slow cap)
    ///   and deals periodic minor damage; upgrading increases radius and duration.
    /// - Sandburst (Lv3+) & Sandburst+ (Lv5+): periodically targets an enemy inside Quicksand and triggers a
    ///   burst dealing main burst damage to the target + smaller AoE damage to nearby enemies (waits cleanly if
    ///   no eligible enemy is inside Quicksand); upgrading increases main burst damage and AoE radius.
    /// </summary>
    public class SandbinderTowerController : SideTowerBehaviorBase
    {
        [Header("Configured Stats (Populated from TowerDefinition — Provisional / TBD)")]
        [SerializeField] private SandbinderConfig config = SandbinderConfig.CreateProvisionalDefaults();

        [Header("Placeholder Visual Feedback")]
        [SerializeField] private Transform quicksandZoneVisual;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private int currentLevel = 1;
        [SerializeField] private bool isQuicksandActive;
        [SerializeField] private Vector3 quicksandCenter;

        private TowerBase towerBase;
        private TowerCombatController combatController;
        private bool isInitialized;

        // Quicksand runtime state
        private float quicksandCooldownTimer;
        private float quicksandRemainingDuration;
        private float quicksandTickTimer;
        private int quicksandCastCount;
        private int quicksandDamageTickCount;

        // Sandburst runtime state
        private float sandburstCooldownTimer;
        private int sandburstCastCount;
        private EnemyBase lastSandburstTarget;
        private int lastSandburstAoECount;

        public SandbinderConfig Config => config;
        public override int CurrentLevel => currentLevel;
        public override bool IsInitialized => isInitialized;
        public bool IsQuicksandActive => isQuicksandActive;
        public Vector3 QuicksandCenter => quicksandCenter;
        public float QuicksandRemainingDuration => Mathf.Max(0f, quicksandRemainingDuration);
        public int QuicksandCastCount => quicksandCastCount;
        public int QuicksandDamageTickCount => quicksandDamageTickCount;
        public int SandburstCastCount => sandburstCastCount;
        public EnemyBase LastSandburstTarget => lastSandburstTarget;
        public int LastSandburstAoECount => lastSandburstAoECount;

        public bool IsQuicksandUnlocked => currentLevel >= config.quicksandUnlockLevel;
        public bool IsQuicksandPlusUnlocked => currentLevel >= config.quicksandPlusUnlockLevel;
        public bool IsSandburstUnlocked => currentLevel >= config.sandburstUnlockLevel;
        public bool IsSandburstPlusUnlocked => currentLevel >= config.sandburstPlusUnlockLevel;

        public float ActiveQuicksandRadius =>
            IsQuicksandPlusUnlocked
                ? Mathf.Max(0.5f, config.quicksandPlusRadius)
                : Mathf.Max(0.5f, config.quicksandBaseRadius);

        public float ActiveQuicksandDuration =>
            IsQuicksandPlusUnlocked
                ? Mathf.Max(0.5f, config.quicksandPlusDuration)
                : Mathf.Max(0.5f, config.quicksandBaseDuration);

        public float ActiveQuicksandSlowFraction =>
            Mathf.Clamp(config.quicksandSlowFraction, 0f, Mathf.Clamp(config.maxSlowCapFraction, 0.1f, 0.65f));

        public float ActiveSandburstMainDamage =>
            IsSandburstPlusUnlocked
                ? Mathf.Max(0.1f, config.sandburstPlusMainDamage)
                : Mathf.Max(0.1f, config.sandburstBaseMainDamage);

        public float ActiveSandburstAoEDamage =>
            IsSandburstPlusUnlocked
                ? Mathf.Max(0f, config.sandburstPlusAoEDamage)
                : Mathf.Max(0f, config.sandburstBaseAoEDamage);

        public float ActiveSandburstAoERadius =>
            IsSandburstPlusUnlocked
                ? Mathf.Max(0.5f, config.sandburstPlusAoERadius)
                : Mathf.Max(0.5f, config.sandburstBaseAoERadius);

        public event Action<SandbinderTowerController, Vector3, float, float> OnQuicksandCreated;
        public event Action<SandbinderTowerController, EnemyBase, float, int> OnSandburstTriggered;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
            combatController = GetComponent<TowerCombatController>();
            if (quicksandZoneVisual != null)
            {
                quicksandZoneVisual.gameObject.SetActive(false);
            }
        }

        public void InitializeFromPlacement(TowerDefinition definition)
        {
            if (towerBase == null) towerBase = GetComponent<TowerBase>();
            if (combatController == null) combatController = GetComponent<TowerCombatController>();

            if (definition != null && definition.IsSandbinderTower)
            {
                config = definition.SandbinderSettings;
                currentLevel = definition.TowerLevel;
            }
            else
            {
                currentLevel = 1;
            }

            isInitialized = true;
            isQuicksandActive = false;
            quicksandCooldownTimer = 0f;
            quicksandRemainingDuration = 0f;
            quicksandTickTimer = 0f;
            quicksandCastCount = 0;
            quicksandDamageTickCount = 0;
            sandburstCooldownTimer = 0f;
            sandburstCastCount = 0;
            lastSandburstTarget = null;
            lastSandburstAoECount = 0;

            ApplySandBoltSlowToCombat();
            UpdateQuicksandVisual(false);
        }

        public void ApplyUpgradeConfig(SandbinderConfig upgradedConfig, int newLevel)
        {
            config = upgradedConfig;
            currentLevel = Mathf.Max(1, newLevel);
            ApplySandBoltSlowToCombat();

            if (isQuicksandActive)
            {
                UpdateQuicksandVisual(true);
            }
        }

        private void ApplySandBoltSlowToCombat()
        {
            if (combatController == null) combatController = GetComponent<TowerCombatController>();
            if (combatController != null)
            {
                combatController.ConfigureProjectileSlow(
                    config.sandBoltSlowFraction,
                    config.sandBoltSlowDuration,
                    config.maxSlowCapFraction);
            }
        }

        private void Update()
        {
            if (!isInitialized) return;
            if (towerBase != null && !towerBase.HasOccupiedCell) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            // 1. Quicksand / Quicksand+ lifecycle (Lv2+)
            if (IsQuicksandUnlocked)
            {
                if (isQuicksandActive)
                {
                    ApplyQuicksandSlowToEnemiesInZone();

                    quicksandTickTimer += dt;
                    float tickInt = Mathf.Max(0.1f, config.quicksandTickInterval);
                    if (quicksandTickTimer >= tickInt)
                    {
                        quicksandTickTimer -= tickInt;
                        ApplyQuicksandPeriodicDamageTick();
                    }

                    quicksandRemainingDuration -= dt;
                    if (quicksandRemainingDuration <= 0f)
                    {
                        ClearQuicksandZone();
                    }
                }
                else
                {
                    quicksandCooldownTimer += dt;
                    if (quicksandCooldownTimer >= Mathf.Max(0.5f, config.quicksandCooldown))
                    {
                        if (TryCastQuicksand(null))
                        {
                            quicksandCooldownTimer = 0f;
                        }
                        else
                        {
                            // Wait cleanly until an enemy enters range
                            quicksandCooldownTimer = config.quicksandCooldown;
                        }
                    }
                }
            }

            // 2. Sandburst / Sandburst+ lifecycle (Lv3+)
            if (IsSandburstUnlocked)
            {
                sandburstCooldownTimer += dt;
                float sbCd = Mathf.Max(0.5f, config.sandburstCooldown);
                if (sandburstCooldownTimer >= sbCd)
                {
                    if (TryCastSandburst() != null)
                    {
                        sandburstCooldownTimer = 0f;
                    }
                    else
                    {
                        // Wait cleanly if no eligible enemy is currently inside Quicksand
                        sandburstCooldownTimer = sbCd;
                    }
                }
            }
        }

        /// <summary>
        /// Creates a Quicksand zone at overrideCenter (or at the current/nearest enemy in AttackRange).
        /// Applies immediate slow to enemies inside and begins periodic minor damage ticks.
        /// </summary>
        public bool TryCastQuicksand(Vector3? overrideCenter = null)
        {
            if (!isInitialized || !IsQuicksandUnlocked) return false;

            Vector3 center;
            if (overrideCenter.HasValue)
            {
                center = overrideCenter.Value;
                center.y = 0f;
            }
            else
            {
                EnemyBase target = combatController != null ? combatController.FindTargetInRange() : null;
                if (target == null) return false;
                center = new Vector3(target.transform.position.x, 0f, target.transform.position.z);
            }

            quicksandCenter = center;
            isQuicksandActive = true;
            quicksandRemainingDuration = ActiveQuicksandDuration;
            quicksandTickTimer = 0f;
            quicksandCastCount++;

            UpdateQuicksandVisual(true);
            ApplyQuicksandSlowToEnemiesInZone();
            OnQuicksandCreated?.Invoke(this, quicksandCenter, ActiveQuicksandRadius, ActiveQuicksandDuration);
            return true;
        }

        public void ClearQuicksandZone()
        {
            isQuicksandActive = false;
            quicksandRemainingDuration = 0f;
            quicksandTickTimer = 0f;
            UpdateQuicksandVisual(false);
        }

        /// <summary>
        /// Applies one periodic minor damage tick to all living non-invulnerable enemies inside active Quicksand.
        /// </summary>
        public int ApplyQuicksandPeriodicDamageTick()
        {
            if (!isQuicksandActive) return 0;

            float dmg = Mathf.Max(0f, config.quicksandDamagePerTick);
            if (dmg <= 0f) return 0;

            List<EnemyBase> inZone = CollectLivingEnemiesInQuicksand();
            int hitCount = 0;
            for (int i = 0; i < inZone.Count; i++)
            {
                if (inZone[i] != null && inZone[i].IsAlive)
                {
                    inZone[i].TakeDamage(dmg);
                    hitCount++;
                }
            }

            if (hitCount > 0)
            {
                quicksandDamageTickCount++;
            }
            return hitCount;
        }

        /// <summary>
        /// Triggers Sandburst / Sandburst+ on an eligible living enemy currently inside Quicksand.
        /// Returns null and waits cleanly if Quicksand is inactive or contains no eligible enemies.
        /// </summary>
        public EnemyBase TryCastSandburst()
        {
            if (!isInitialized || !IsSandburstUnlocked || !isQuicksandActive) return null;

            List<EnemyBase> eligible = CollectLivingEnemiesInQuicksand();
            if (eligible.Count == 0) return null;

            // Pick the enemy closest to the Base (least RemainingDistanceToBase) inside Quicksand
            EnemyBase primary = eligible[0];
            float bestRemaining = primary.RemainingDistanceToBase;
            for (int i = 1; i < eligible.Count; i++)
            {
                float rem = eligible[i].RemainingDistanceToBase;
                if (rem < bestRemaining)
                {
                    bestRemaining = rem;
                    primary = eligible[i];
                }
            }

            Vector3 burstOrigin = primary.transform.position;
            float mainDmg = ActiveSandburstMainDamage;
            float aoeDmg = ActiveSandburstAoEDamage;
            float aoeRadius = ActiveSandburstAoERadius;
            float aoeRadiusSqr = aoeRadius * aoeRadius;

            // Collect nearby AoE victims before applying primary damage (in case primary dies)
            List<EnemyBase> nearby = new List<EnemyBase>();
            IReadOnlyList<EnemyBase> allEnemies = EnemyBase.ActiveEnemies;
            if (allEnemies != null && aoeDmg > 0f)
            {
                for (int i = 0; i < allEnemies.Count; i++)
                {
                    EnemyBase e = allEnemies[i];
                    if (e == null || !e.IsAlive || e.IsInvulnerable || ReferenceEquals(e, primary)) continue;
                    Vector3 diff = e.transform.position - burstOrigin;
                    float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                    if (flatDistSqr <= aoeRadiusSqr)
                    {
                        nearby.Add(e);
                    }
                }
            }

            primary.TakeDamage(mainDmg);

            int aoeHitCount = 0;
            for (int i = 0; i < nearby.Count; i++)
            {
                if (nearby[i] != null && nearby[i].IsAlive)
                {
                    nearby[i].TakeDamage(aoeDmg);
                    aoeHitCount++;
                }
            }

            sandburstCastCount++;
            lastSandburstTarget = primary;
            lastSandburstAoECount = aoeHitCount;
            OnSandburstTriggered?.Invoke(this, primary, mainDmg, aoeHitCount);
            return primary;
        }

        private void ApplyQuicksandSlowToEnemiesInZone()
        {
            if (!isQuicksandActive) return;

            float slowFrac = ActiveQuicksandSlowFraction;
            float slowCap = Mathf.Clamp(config.maxSlowCapFraction, 0.1f, 0.65f);
            float slowDur = Mathf.Max(0.2f, config.quicksandSlowDuration);
            if (slowFrac <= 0f) return;

            List<EnemyBase> inZone = CollectLivingEnemiesInQuicksand();
            for (int i = 0; i < inZone.Count; i++)
            {
                EnemyBase e = inZone[i];
                if (e != null && e.Movement != null)
                {
                    e.Movement.ApplyTemporarySlow(slowFrac, slowDur, slowCap);
                }
            }
        }

        private List<EnemyBase> CollectLivingEnemiesInQuicksand()
        {
            List<EnemyBase> result = new List<EnemyBase>();
            if (!isQuicksandActive) return result;

            IReadOnlyList<EnemyBase> enemies = EnemyBase.ActiveEnemies;
            if (enemies == null || enemies.Count == 0) return result;

            float radius = ActiveQuicksandRadius;
            float radiusSqr = radius * radius;

            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyBase e = enemies[i];
                if (e == null || !e.IsAlive || e.IsInvulnerable) continue;

                Vector3 diff = e.transform.position - quicksandCenter;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr <= radiusSqr)
                {
                    result.Add(e);
                }
            }

            return result;
        }

        private void UpdateQuicksandVisual(bool visible)
        {
            if (quicksandZoneVisual == null) return;
            quicksandZoneVisual.gameObject.SetActive(visible);
            if (visible)
            {
                quicksandZoneVisual.position = new Vector3(quicksandCenter.x, 0.06f, quicksandCenter.z);
                float diameter = ActiveQuicksandRadius * 2f;
                quicksandZoneVisual.localScale = new Vector3(diameter, 0.07f, diameter);
            }
        }
    }
}
