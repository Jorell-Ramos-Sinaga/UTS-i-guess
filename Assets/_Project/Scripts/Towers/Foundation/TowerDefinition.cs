using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Towers
{
    public enum TowerTargetingPriority
    {
        FurthestAlongPath = 0,
        Nearest = 1
    }

    public enum TowerPlacementSurface
    {
        BuildableGround = 0,
        Path = 1
    }

    [Serializable]
    public struct BarrackConfig
    {
        [Min(1f)] public float barrackMaxHp;
        [Min(0.5f)] public float guardRadius;
        [Min(1)] public int maxActiveSoldiers;
        [Min(0)] public int initialSoldierCount;
        [Min(0.5f)] public float soldierRegenInterval;
        public GameObject soldierPrefab;
        [Min(1f)] public float soldierMaxHp;
        [Min(0.1f)] public float soldierMeleeDamage;
        [Min(0.05f)] public float soldierAttackInterval;
        [Min(0.2f)] public float soldierMeleeRange;
        [Min(0.2f)] public float soldierMoveSpeed;

        public static BarrackConfig CreateLevel1PrototypeDefaults()
        {
            return new BarrackConfig
            {
                barrackMaxHp = 60f,
                guardRadius = 4f,
                maxActiveSoldiers = 3,
                initialSoldierCount = 1,
                soldierRegenInterval = 8f,
                soldierPrefab = null,
                soldierMaxHp = 20f,
                soldierMeleeDamage = 3f,
                soldierAttackInterval = 1.2f,
                soldierMeleeRange = 1f,
                soldierMoveSpeed = 3.5f
            };
        }
    }

    /// <summary>
    /// Configurable tower definition for placement and combat foundation.
    /// Stores identity, placeholder prefab reference, temporary prototype purchase cost,
    /// and optional provisional combat statistics.
    /// </summary>
    [CreateAssetMenu(fileName = "TowerDef_New", menuName = "CRYSTALFORGE/Towers/Tower Definition")]
    public class TowerDefinition : ScriptableObject
    {
        [Header("Identity (Placeholder Foundation)")]
        [SerializeField] private string towerId = "placeholder_basic_tower";
        [SerializeField] private string displayName = "Basic Placeholder Tower";
        [Min(1)]
        [SerializeField] private int towerLevel = 1;

        [Header("Prefab")]
        [SerializeField] private GameObject prefab;

        [Header("Economy Cost (PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE)")]
        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Marks the purchase cost below as temporary.")]
        [SerializeField] private bool costIsPrototypePlaceholder = true;

        [Tooltip("PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Temporary Coins purchase cost.")]
        [Min(0)]
        [SerializeField] private int purchaseCost = 0;

        [Header("Combat Stats (PROVISIONAL PROTOTYPE — NOT FINAL BALANCE)")]
        [Tooltip("When enabled, placed towers apply the provisional combat stats below onto their TowerCombatController.")]
        [SerializeField] private bool overridePrefabCombatStats = false;

        [Tooltip("PROVISIONAL PROTOTYPE — NOT FINAL BALANCE. Raw damage applied per hit.")]
        [Min(0.1f)]
        [SerializeField] private float attackDamage = 3f;

        [Tooltip("PROVISIONAL PROTOTYPE — NOT FINAL BALANCE. Seconds between consecutive attacks.")]
        [Min(0.05f)]
        [SerializeField] private float attackInterval = 1.5f;

        [Tooltip("PROVISIONAL PROTOTYPE — NOT FINAL BALANCE. Horizontal XZ attack range in Unity units.")]
        [Min(0.5f)]
        [SerializeField] private float attackRange = 3f;

        [Tooltip("PROVISIONAL PROTOTYPE — NOT FINAL BALANCE. Projectile speed in units/sec (0 keeps prefab default).")]
        [Min(0f)]
        [SerializeField] private float projectileSpeed = 0f;

        [Tooltip("Target selection priority within range (Nearest for Archer/Cannon, FurthestAlongPath for Basic Placeholder Tower).")]
        [SerializeField] private TowerTargetingPriority targetingPriority = TowerTargetingPriority.FurthestAlongPath;

        [Header("Placement Rules")]
        [Tooltip("Surface type this tower can be placed on (BuildableGround for Basic/Archer/Cannon, Path for Barrack).")]
        [SerializeField] private TowerPlacementSurface placementSurface = TowerPlacementSurface.BuildableGround;

        [Tooltip("For Path-placed towers (Barrack), minimum Chebyshev cell distance from Spawn and Base cells (1 = reject one block around each).")]
        [Min(0)]
        [SerializeField] private int endpointBufferCells = 1;

        [Header("Barrack Settings (PROVISIONAL PROTOTYPE — NOT FINAL BALANCE)")]
        [SerializeField] private bool isBarrackTower = false;
        [SerializeField] private BarrackConfig barrackSettings = BarrackConfig.CreateLevel1PrototypeDefaults();

        [Header("Sandguard Bastion Settings (Act II Path Tower — PROVISIONAL / TBD)")]
        [SerializeField] private bool isSandguardBastionTower = false;
        [SerializeField] private SandguardBastionConfig sandguardSettings = SandguardBastionConfig.CreateProvisionalDefaults();

        [Header("Crystal Drill Settings (Act II Path Tower — PROVISIONAL / TBD)")]
        [SerializeField] private bool isCrystalDrillTower = false;
        [SerializeField] private CrystalDrillConfig crystalDrillSettings = CrystalDrillConfig.CreateProvisionalDefaults();

        [Header("Sandbinder Tower Settings (Act II Side Tower — PROVISIONAL / TBD)")]
        [SerializeField] private bool isSandbinderTower = false;
        [SerializeField] private SandbinderConfig sandbinderSettings = SandbinderConfig.CreateProvisionalDefaults();

        [Header("Stormcaller Tower Settings (Act III Side Tower — PROVISIONAL / TBD)")]
        [SerializeField] private bool isStormcallerTower = false;
        [SerializeField] private StormcallerConfig stormcallerSettings = StormcallerConfig.CreateProvisionalDefaults();

        [Header("Soul Siphon Tower Settings (Act III Side Tower — PROVISIONAL / TBD)")]
        [SerializeField] private bool isSoulSiphonTower = false;
        [SerializeField] private SoulSiphonConfig soulSiphonSettings = SoulSiphonConfig.CreateProvisionalDefaults();

        [Header("Crystal Beacon Settings (Act III Side Tower — PROVISIONAL / TBD)")]
        [SerializeField] private bool isCrystalBeaconTower = false;
        [SerializeField] private CrystalBeaconConfig crystalBeaconSettings = CrystalBeaconConfig.CreateProvisionalDefaults();

        [Header("Upgrade Tiers (PROVISIONAL PROTOTYPE — NOT FINAL BALANCE)")]
        [Tooltip("Ordered upgrade tiers (Lv2, Lv3, ...) editable in Inspector. Leave empty for single-level placeholder towers.")]
        [SerializeField] private List<TowerUpgradeTier> upgradeTiers = new List<TowerUpgradeTier>();

        [Header("Advanced Combat Mechanics (PROVISIONAL PROTOTYPE — NOT FINAL BALANCE)")]
        [SerializeField] private CannonBlastSkillConfig cannonBlastConfig = CannonBlastSkillConfig.CreateDisabledDefault();
        [SerializeField] private ArcherEnhancementConfig archerEnhancementConfig = ArcherEnhancementConfig.CreateDisabledDefault();

        [TextArea(2, 3)]
        [SerializeField] private string notes = "PROTOTYPE PLACEHOLDER — NOT FINAL BALANCE. Placeholder tower for placement foundation.";

        public string TowerId => string.IsNullOrEmpty(towerId) ? name : towerId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? TowerId : displayName;
        public int TowerLevel => Mathf.Max(1, towerLevel);
        public GameObject Prefab => prefab;
        public bool CostIsPrototypePlaceholder => costIsPrototypePlaceholder;
        public int PurchaseCost => purchaseCost;
        public bool OverridePrefabCombatStats => overridePrefabCombatStats;
        public float AttackDamage => Mathf.Max(0.1f, attackDamage);
        public float AttackInterval => Mathf.Max(0.05f, attackInterval);
        public float AttackRange => Mathf.Max(0.5f, attackRange);
        public float ProjectileSpeed => Mathf.Max(0f, projectileSpeed);
        public TowerTargetingPriority TargetingPriority => targetingPriority;
        public TowerPlacementSurface PlacementSurface => placementSurface;
        public int EndpointBufferCells => Mathf.Max(0, endpointBufferCells);
        public bool IsBarrackTower => isBarrackTower;
        public BarrackConfig BarrackSettings => barrackSettings;
        public bool IsSandguardBastionTower => isSandguardBastionTower;
        public SandguardBastionConfig SandguardSettings => sandguardSettings;
        public bool IsCrystalDrillTower => isCrystalDrillTower;
        public CrystalDrillConfig CrystalDrillSettings => crystalDrillSettings;
        public bool IsSandbinderTower => isSandbinderTower;
        public SandbinderConfig SandbinderSettings => sandbinderSettings;
        public bool IsStormcallerTower => isStormcallerTower;
        public StormcallerConfig StormcallerSettings => stormcallerSettings;
        public bool IsSoulSiphonTower => isSoulSiphonTower;
        public SoulSiphonConfig SoulSiphonSettings => soulSiphonSettings;
        public bool IsCrystalBeaconTower => isCrystalBeaconTower;
        public CrystalBeaconConfig CrystalBeaconSettings => crystalBeaconSettings;
        public IReadOnlyList<TowerUpgradeTier> UpgradeTiers => upgradeTiers;
        public CannonBlastSkillConfig CannonBlastConfig => cannonBlastConfig;
        public ArcherEnhancementConfig ArcherEnhancementConfig => archerEnhancementConfig;
        public string Notes => notes;

        public int MaxLevel
        {
            get
            {
                int max = TowerLevel;
                if (upgradeTiers != null)
                {
                    for (int i = 0; i < upgradeTiers.Count; i++)
                    {
                        if (upgradeTiers[i].targetLevel > max)
                        {
                            max = upgradeTiers[i].targetLevel;
                        }
                    }
                }
                return max;
            }
        }

        public bool TryGetUpgradeTierForLevel(int targetLvl, out TowerUpgradeTier tier)
        {
            if (upgradeTiers != null)
            {
                for (int i = 0; i < upgradeTiers.Count; i++)
                {
                    if (upgradeTiers[i].targetLevel == targetLvl)
                    {
                        tier = upgradeTiers[i];
                        return true;
                    }
                }
            }

            tier = default;
            return false;
        }

        public void GetCumulativeRangedStats(int currentLvl, out float damage, out float interval, out float range)
        {
            damage = AttackDamage;
            interval = AttackInterval;
            range = AttackRange;

            if (upgradeTiers == null || currentLvl <= TowerLevel) return;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    damage += tier.attackDamageBonus;
                    interval += tier.attackIntervalDelta;
                    range += tier.attackRangeBonus;
                }
            }

            damage = Mathf.Max(0.1f, damage);
            interval = Mathf.Max(0.05f, interval);
            range = Mathf.Max(0.5f, range);
        }

        public BarrackConfig GetCumulativeBarrackConfig(int currentLvl)
        {
            BarrackConfig cfg = barrackSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.barrackMaxHp = Mathf.Max(1f, cfg.barrackMaxHp + tier.barrackMaxHpBonus);
                    cfg.maxActiveSoldiers = Mathf.Max(1, cfg.maxActiveSoldiers + tier.maxActiveSoldiersBonus);
                    cfg.guardRadius = Mathf.Max(0.5f, cfg.guardRadius + tier.guardRadiusBonus);
                    cfg.soldierRegenInterval = Mathf.Max(0.5f, cfg.soldierRegenInterval + tier.soldierRegenIntervalDelta);
                    cfg.soldierMaxHp = Mathf.Max(1f, cfg.soldierMaxHp + tier.soldierMaxHpBonus);
                    cfg.soldierMeleeDamage = Mathf.Max(0.1f, cfg.soldierMeleeDamage + tier.soldierMeleeDamageBonus);
                    cfg.soldierAttackInterval = Mathf.Max(0.05f, cfg.soldierAttackInterval + tier.soldierAttackIntervalDelta);
                }
            }

            return cfg;
        }

        public SandguardBastionConfig GetCumulativeSandguardConfig(int currentLvl)
        {
            SandguardBastionConfig cfg = sandguardSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.buildingMaxHp = Mathf.Max(1f, cfg.buildingMaxHp + tier.sandguardMaxHpBonus);
                    cfg.protectionRadius = Mathf.Max(0.5f, cfg.protectionRadius + tier.sandguardProtectionRadiusBonus);
                    cfg.buriedFortressDamageReduction = Mathf.Clamp(
                        cfg.buriedFortressDamageReduction + tier.sandguardProtectionStrengthBonus, 0.05f, 0.75f);
                    cfg.reinforcedFortressDamageReduction = Mathf.Clamp(
                        cfg.reinforcedFortressDamageReduction + tier.sandguardProtectionStrengthBonus, 0.05f, 0.75f);
                }
            }

            return cfg;
        }

        public void SetSandguardConfiguration(bool enabled, SandguardBastionConfig config)
        {
            isSandguardBastionTower = enabled;
            sandguardSettings = config;
        }

        public CrystalDrillConfig GetCumulativeCrystalDrillConfig(int currentLvl)
        {
            CrystalDrillConfig cfg = crystalDrillSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.buildingMaxHp = Mathf.Max(1f, cfg.buildingMaxHp + tier.crystalDrillMaxHpBonus);
                    cfg.drillDamagePerHit = Mathf.Max(0.1f, cfg.drillDamagePerHit + tier.crystalDrillDamageBonus);
                    cfg.drillAttackInterval = Mathf.Max(0.05f, cfg.drillAttackInterval + tier.crystalDrillIntervalDelta);
                    cfg.drillRange = Mathf.Max(0.5f, cfg.drillRange + tier.crystalDrillRangeBonus);
                }
            }

            return cfg;
        }

        public void SetCrystalDrillConfiguration(bool enabled, CrystalDrillConfig config)
        {
            isCrystalDrillTower = enabled;
            crystalDrillSettings = config;
        }

        public SandbinderConfig GetCumulativeSandbinderConfig(int currentLvl)
        {
            SandbinderConfig cfg = sandbinderSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.quicksandBaseDuration = Mathf.Max(0.5f, cfg.quicksandBaseDuration + tier.sandbinderQuicksandDurationBonus);
                    cfg.quicksandPlusDuration = Mathf.Max(0.5f, cfg.quicksandPlusDuration + tier.sandbinderQuicksandDurationBonus);
                }
            }

            return cfg;
        }

        public void SetSandbinderConfiguration(bool enabled, SandbinderConfig config)
        {
            isSandbinderTower = enabled;
            sandbinderSettings = config;
        }

        public StormcallerConfig GetCumulativeStormcallerConfig(int currentLvl)
        {
            StormcallerConfig cfg = stormcallerSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.primaryLightningDamage = Mathf.Max(0.1f, cfg.primaryLightningDamage + tier.stormcallerDamageBonus);
                    cfg.attackRange = Mathf.Max(0.5f, cfg.attackRange + tier.stormcallerRangeBonus);
                    cfg.chainTargetsCount = Mathf.Max(1, cfg.chainTargetsCount + tier.stormcallerChainCountBonus);
                }
            }

            return cfg;
        }

        public void SetStormcallerConfiguration(bool enabled, StormcallerConfig config)
        {
            isStormcallerTower = enabled;
            stormcallerSettings = config;
        }

        public SoulSiphonConfig GetCumulativeSoulSiphonConfig(int currentLvl)
        {
            SoulSiphonConfig cfg = soulSiphonSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.energyPerEnemyDeath = Mathf.Max(1f, cfg.energyPerEnemyDeath + tier.soulSiphonCollectionBonus);
                }
            }

            return cfg;
        }

        public void SetSoulSiphonConfiguration(bool enabled, SoulSiphonConfig config)
        {
            isSoulSiphonTower = enabled;
            soulSiphonSettings = config;
        }

        public CrystalBeaconConfig GetCumulativeCrystalBeaconConfig(int currentLvl)
        {
            CrystalBeaconConfig cfg = crystalBeaconSettings;
            if (upgradeTiers == null || currentLvl <= TowerLevel) return cfg;

            for (int lvl = TowerLevel + 1; lvl <= currentLvl; lvl++)
            {
                if (TryGetUpgradeTierForLevel(lvl, out TowerUpgradeTier tier))
                {
                    cfg.auraRadius = Mathf.Max(1f, cfg.auraRadius + tier.crystalBeaconAuraRadiusBonus);
                    cfg.rangeBonusUnits = Mathf.Max(0.1f, cfg.rangeBonusUnits + tier.crystalBeaconRangeBonus);
                }
            }

            return cfg;
        }

        public void SetCrystalBeaconConfiguration(bool enabled, CrystalBeaconConfig config)
        {
            isCrystalBeaconTower = enabled;
            crystalBeaconSettings = config;
        }

        /// <summary>
        /// Programmatic helper for configuring provisional upgrade tiers and skills in Editor setup scripts or tests.
        /// </summary>
        public void SetUpgradeConfiguration(
            List<TowerUpgradeTier> tiers,
            CannonBlastSkillConfig cannonBlast,
            ArcherEnhancementConfig archerSkill)
        {
            upgradeTiers = tiers ?? new List<TowerUpgradeTier>();
            cannonBlastConfig = cannonBlast;
            archerEnhancementConfig = archerSkill;
        }

        private void OnValidate()
        {
            towerLevel = Mathf.Max(1, towerLevel);
            purchaseCost = Mathf.Max(0, purchaseCost);
            attackDamage = Mathf.Max(0.1f, attackDamage);
            attackInterval = Mathf.Max(0.05f, attackInterval);
            attackRange = Mathf.Max(0.5f, attackRange);
            projectileSpeed = Mathf.Max(0f, projectileSpeed);
            endpointBufferCells = Mathf.Max(0, endpointBufferCells);

            if (isBarrackTower)
            {
                barrackSettings.barrackMaxHp = Mathf.Max(1f, barrackSettings.barrackMaxHp);
                barrackSettings.guardRadius = Mathf.Max(0.5f, barrackSettings.guardRadius);
                barrackSettings.maxActiveSoldiers = Mathf.Max(1, barrackSettings.maxActiveSoldiers);
                barrackSettings.initialSoldierCount = Mathf.Clamp(barrackSettings.initialSoldierCount, 0, barrackSettings.maxActiveSoldiers);
                barrackSettings.soldierRegenInterval = Mathf.Max(0.5f, barrackSettings.soldierRegenInterval);
                barrackSettings.soldierMaxHp = Mathf.Max(1f, barrackSettings.soldierMaxHp);
                barrackSettings.soldierMeleeDamage = Mathf.Max(0.1f, barrackSettings.soldierMeleeDamage);
                barrackSettings.soldierAttackInterval = Mathf.Max(0.05f, barrackSettings.soldierAttackInterval);
                barrackSettings.soldierMeleeRange = Mathf.Max(0.2f, barrackSettings.soldierMeleeRange);
                barrackSettings.soldierMoveSpeed = Mathf.Max(0.2f, barrackSettings.soldierMoveSpeed);
            }
        }
    }
}
