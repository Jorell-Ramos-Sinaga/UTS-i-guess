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
    /// Act II (The Sunken Empire) Path Tower: Sandguard Bastion.
    /// - Occupies a valid Path cell and physically obstructs enemies via IPathObstruction.
    /// - Sand Barrier (Lv1+): periodically creates a sand barrier nearby; enemies passing through take minor damage + light slow.
    /// - Shifting Dunes (Lv2+) & Shifting Dunes+ (Lv4+): expands the sand area radius/duration/slow along the path
    ///   without teleporting/shoving enemies, strictly respecting maxSlowCapFraction.
    /// - Buried Fortress (Lv3+) & Reinforced Fortress (Lv5+): grants temporary damage protection (never invulnerability,
    ///   no extra soldiers) to nearby living BarrackSoldiers while still operating normally when no soldiers are nearby.
    /// </summary>
    public class SandguardBastionTower : PathTowerBehaviorBase
    {
        [Header("Configured Stats (Populated from TowerDefinition — Provisional / TBD)")]
        [SerializeField] private SandguardBastionConfig config = SandguardBastionConfig.CreateProvisionalDefaults();

        [Header("Placeholder Sand Zone Visual")]
        [SerializeField] private Transform sandZoneVisual;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private float maxHp = 120f;
        [SerializeField] private float currentHp = 120f;
        [SerializeField] private int currentLevel = 1;
        [SerializeField] private bool isAlive;
        [SerializeField] private bool isSandZoneActive;

        private TowerBase towerBase;
        private ArenaGrid arenaGrid;
        private TowerPlacementController placementController;
        private bool isInitialized;

        // Sand Barrier / Shifting Dunes runtime state
        private float sandZoneCooldownTimer;
        private float sandZoneRemainingDuration;
        private int sandZoneActivationCount;
        private int totalEnemiesAffectedBySandZone;
        private readonly HashSet<EnemyBase> damagedEnemiesThisActivation = new HashSet<EnemyBase>();

        // Buried / Reinforced Fortress runtime state
        private float fortressProtectionTimer;
        private int fortressPulseCount;
        private int lastFortressProtectedSoldierCount;

        public SandguardBastionConfig Config => config;
        public override float MaxHp => maxHp;
        public override float CurrentHp => currentHp;
        public override int CurrentLevel => currentLevel;
        public override bool IsAlive => isAlive && currentHp > 0f;
        public override bool IsInitialized => isInitialized;
        public bool IsSandZoneActive => isSandZoneActive;
        public int SandZoneActivationCount => sandZoneActivationCount;
        public int TotalEnemiesAffectedBySandZone => totalEnemiesAffectedBySandZone;
        public int FortressPulseCount => fortressPulseCount;
        public int LastFortressProtectedSoldierCount => lastFortressProtectedSoldierCount;

        public bool IsShiftingDunesUnlocked => currentLevel >= config.shiftingDunesUnlockLevel;
        public bool IsShiftingDunesPlusUnlocked => currentLevel >= config.shiftingDunesPlusUnlockLevel;
        public bool IsBuriedFortressUnlocked => currentLevel >= config.buriedFortressUnlockLevel;
        public bool IsReinforcedFortressUnlocked => currentLevel >= config.reinforcedFortressUnlockLevel;

        public float ActiveSandZoneRadius
        {
            get
            {
                if (IsShiftingDunesPlusUnlocked) return Mathf.Max(0.5f, config.shiftingDunesPlusRadius);
                if (IsShiftingDunesUnlocked) return Mathf.Max(0.5f, config.shiftingDunesBaseRadius);
                return Mathf.Max(0.5f, config.sandBarrierRadius);
            }
        }

        public float ActiveSandZoneDuration
        {
            get
            {
                if (IsShiftingDunesPlusUnlocked) return Mathf.Max(0.5f, config.shiftingDunesPlusDuration);
                if (IsShiftingDunesUnlocked) return Mathf.Max(0.5f, config.shiftingDunesBaseDuration);
                return Mathf.Max(0.5f, config.sandBarrierDuration);
            }
        }

        public float ActiveSandZoneSlowFraction
        {
            get
            {
                float cap = Mathf.Clamp(config.maxSlowCapFraction, 0.1f, 0.65f);
                float raw;
                if (IsShiftingDunesPlusUnlocked) raw = config.shiftingDunesPlusSlowFraction;
                else if (IsShiftingDunesUnlocked) raw = config.shiftingDunesBaseSlowFraction;
                else raw = config.sandBarrierSlowFraction;
                return Mathf.Clamp(raw, 0f, cap);
            }
        }

        public float ActiveProtectionStrength
        {
            get
            {
                if (!IsBuriedFortressUnlocked) return 0f;
                float raw = IsReinforcedFortressUnlocked
                    ? config.reinforcedFortressDamageReduction
                    : config.buriedFortressDamageReduction;
                return Mathf.Clamp(raw, 0f, 0.75f);
            }
        }

        // IPathObstruction
        public override ObstructionKind Kind => ObstructionKind.Barrack;
        public override Vector3 Position => transform.position;
        public override float BlockRadius => Mathf.Max(0.2f, config.blockRadius);

        public event Action<SandguardBastionTower, float> OnDamaged;
        public event Action<SandguardBastionTower> OnDestroyed;
        public event Action<SandguardBastionTower, float, float> OnSandZoneActivated;
        public event Action<SandguardBastionTower, int, float> OnFortressProtectionPulsed;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
            if (sandZoneVisual != null)
            {
                sandZoneVisual.gameObject.SetActive(false);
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

            if (definition != null && definition.IsSandguardBastionTower)
            {
                config = definition.SandguardSettings;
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
            isSandZoneActive = false;
            sandZoneCooldownTimer = 0f;
            sandZoneRemainingDuration = 0f;
            sandZoneActivationCount = 0;
            totalEnemiesAffectedBySandZone = 0;
            damagedEnemiesThisActivation.Clear();
            fortressProtectionTimer = 0f;
            fortressPulseCount = 0;
            lastFortressProtectedSoldierCount = 0;

            UpdateSandZoneVisual(false);
            PathObstructionRegistry.Register(this);
        }

        public void ApplyUpgradeConfig(SandguardBastionConfig upgradedConfig, int newLevel)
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

            if (isSandZoneActive)
            {
                UpdateSandZoneVisual(true);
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

            // 1. Sand Barrier / Shifting Dunes lifecycle
            if (isSandZoneActive)
            {
                ApplySandZoneEffectsToEnemiesInRadius();
                sandZoneRemainingDuration -= dt;
                if (sandZoneRemainingDuration <= 0f)
                {
                    isSandZoneActive = false;
                    sandZoneRemainingDuration = 0f;
                    damagedEnemiesThisActivation.Clear();
                    UpdateSandZoneVisual(false);
                }
            }
            else
            {
                sandZoneCooldownTimer += dt;
                if (sandZoneCooldownTimer >= Mathf.Max(0.5f, config.sandBarrierCooldown))
                {
                    sandZoneCooldownTimer = 0f;
                    TryActivateSandZone();
                }
            }

            // 2. Buried Fortress / Reinforced Fortress periodic protection pulse (Lv3+)
            if (IsBuriedFortressUnlocked)
            {
                fortressProtectionTimer += dt;
                if (fortressProtectionTimer >= Mathf.Max(0.5f, config.protectionCooldown))
                {
                    fortressProtectionTimer = 0f;
                    TryPulseFortressProtection();
                }
            }
        }

        /// <summary>
        /// Activates the Sand Barrier (Lv1) or Shifting Dunes / Shifting Dunes+ (Lv2/Lv4) area immediately.
        /// Applies minor pass-through damage + capped slow to enemies inside ActiveSandZoneRadius.
        /// </summary>
        public bool TryActivateSandZone()
        {
            if (!isInitialized || !IsAlive) return false;

            isSandZoneActive = true;
            sandZoneRemainingDuration = ActiveSandZoneDuration;
            sandZoneActivationCount++;
            damagedEnemiesThisActivation.Clear();
            UpdateSandZoneVisual(true);

            ApplySandZoneEffectsToEnemiesInRadius();
            OnSandZoneActivated?.Invoke(this, ActiveSandZoneRadius, ActiveSandZoneSlowFraction);
            return true;
        }

        /// <summary>
        /// Pulses Buried Fortress (Lv3+) or Reinforced Fortress (Lv5+) temporary damage protection
        /// to nearby living BarrackSoldiers within config.protectionRadius (without invulnerability or spawning soldiers).
        /// Safe to call when 0 soldiers are nearby.
        /// </summary>
        public int TryPulseFortressProtection()
        {
            if (!isInitialized || !IsAlive || !IsBuriedFortressUnlocked) return 0;

            float strength = ActiveProtectionStrength;
            float duration = Mathf.Max(0.5f, config.protectionDuration);
            float radius = Mathf.Max(0.5f, config.protectionRadius);
            float radiusSqr = radius * radius;

            IReadOnlyList<BarrackSoldier> soldiers = BarrackSoldier.ActiveSoldiers;
            int protectedCount = 0;
            Vector3 myPos = transform.position;

            if (soldiers != null)
            {
                for (int i = 0; i < soldiers.Count; i++)
                {
                    BarrackSoldier soldier = soldiers[i];
                    if (soldier == null || !soldier.IsAlive) continue;

                    Vector3 diff = soldier.transform.position - myPos;
                    float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                    if (flatDistSqr <= radiusSqr)
                    {
                        soldier.ApplyTemporaryDamageProtection(strength, duration);
                        protectedCount++;
                    }
                }
            }

            fortressPulseCount++;
            lastFortressProtectedSoldierCount = protectedCount;
            OnFortressProtectionPulsed?.Invoke(this, protectedCount, strength);
            return protectedCount;
        }

        private void ApplySandZoneEffectsToEnemiesInRadius()
        {
            IReadOnlyList<EnemyBase> enemies = EnemyBase.ActiveEnemies;
            if (enemies == null || enemies.Count == 0) return;

            float radius = ActiveSandZoneRadius;
            float radiusSqr = radius * radius;
            float slowFrac = ActiveSandZoneSlowFraction;
            float slowCap = Mathf.Clamp(config.maxSlowCapFraction, 0.1f, 0.65f);
            float slowDur = Mathf.Max(0.2f, config.sandBarrierSlowDuration);
            float dmg = Mathf.Max(0f, config.sandBarrierDamage);
            Vector3 myPos = transform.position;

            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyBase enemy = enemies[i];
                if (enemy == null || !enemy.IsAlive || enemy.IsInvulnerable) continue;

                Vector3 diff = enemy.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr > radiusSqr) continue;

                if (enemy.Movement != null && slowFrac > 0f)
                {
                    enemy.Movement.ApplyTemporarySlow(slowFrac, slowDur, slowCap);
                }

                if (!damagedEnemiesThisActivation.Contains(enemy))
                {
                    damagedEnemiesThisActivation.Add(enemy);
                    totalEnemiesAffectedBySandZone++;
                    if (dmg > 0f)
                    {
                        enemy.TakeDamage(dmg);
                    }
                }
            }
        }

        private void UpdateSandZoneVisual(bool visible)
        {
            if (sandZoneVisual == null) return;
            sandZoneVisual.gameObject.SetActive(visible);
            if (visible)
            {
                float diameter = ActiveSandZoneRadius * 2f;
                sandZoneVisual.localScale = new Vector3(diameter, 0.08f, diameter);
            }
        }

        private void HandleDestroyed()
        {
            if (!isAlive) return;
            isAlive = false;
            isSandZoneActive = false;
            UpdateSandZoneVisual(false);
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
