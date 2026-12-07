using System;
using UnityEngine;

namespace Crystalforge.Gameplay.Towers
{
    public enum TowerUpgradeFailureReason
    {
        None = 0,
        MissingDefinition = 1,
        MaxLevelReached = 2,
        InvalidUpgradeTier = 3,
        InsufficientCoins = 4,
        MissingCoinWallet = 5,
        LevelEnded = 6,
        TowerDestroyed = 7,
        AlreadyUnlocked = 8,
        SkillLockedByLevel = 9,
        SkillNotConfigured = 10
    }

    public enum ArcherSkillMode
    {
        None = 0,
        PiercingArrow = 1,
        HuntersMark = 2,
        FireArrow = 3
    }

    /// <summary>
    /// Configurable per-tier tower upgrade definition (Inspector/ScriptableObject driven).
    /// All numbers are provisional prototype values unless formally finalized in GDD.
    /// </summary>
    [Serializable]
    public struct TowerUpgradeTier
    {
        [Header("Tier Identity (PROVISIONAL PROTOTYPE — NOT FINAL BALANCE)")]
        [Min(2)]
        public int targetLevel;
        public string tierLabel;
        public bool isProvisionalPrototype;

        [Min(0)]
        public int upgradeCost;

        [Header("Ranged Combat Deltas (Archer / Cannon)")]
        public float attackDamageBonus;
        [Tooltip("Seconds added to attackInterval (negative = faster attack rate; clamped >= 0.05s).")]
        public float attackIntervalDelta;
        public float attackRangeBonus;

        [Header("Barrack Deltas (Barrack Tower Only)")]
        public float barrackMaxHpBonus;
        public int maxActiveSoldiersBonus;
        public float guardRadiusBonus;
        [Tooltip("Seconds added to soldierRegenInterval (negative = faster regen; clamped >= 0.5s).")]
        public float soldierRegenIntervalDelta;
        public float soldierMaxHpBonus;
        public float soldierMeleeDamageBonus;
        [Tooltip("Seconds added to soldierAttackInterval (negative = faster melee; clamped >= 0.05s).")]
        public float soldierAttackIntervalDelta;

        [Header("Mechanic / Skill Unlocks")]
        [Tooltip("When true, reaching this level unlocks Cannon Blast AoE on towers with CannonBlastSkillConfig enabled.")]
        public bool unlocksCannonBlast;
        [Tooltip("When true, reaching this level unlocks the configured provisional Archer enhancement skill.")]
        public bool unlocksArcherEnhancement;

        [Header("Sandguard Bastion Deltas (Act II Path Tower — TBD)")]
        public float sandguardMaxHpBonus;
        public float sandguardProtectionRadiusBonus;
        public float sandguardProtectionStrengthBonus;
        public bool unlocksShiftingDunes;
        public bool unlocksShiftingDunesPlus;
        public bool unlocksBuriedFortress;
        public bool unlocksReinforcedFortress;

        [Header("Crystal Drill Deltas (Act II Path Tower — TBD)")]
        public float crystalDrillMaxHpBonus;
        public float crystalDrillDamageBonus;
        [Tooltip("Seconds added to drillAttackInterval (negative = faster base drill speed; clamped >= 0.05s).")]
        public float crystalDrillIntervalDelta;
        public float crystalDrillRangeBonus;
        public bool unlocksGroundBreaker;
        public bool unlocksGroundBreakerPlus;
        public bool unlocksOverdrive;
        public bool unlocksOverdrivePlus;

        [Header("Sandbinder Tower Deltas (Act II Side Tower — TBD)")]
        public float sandbinderQuicksandDurationBonus;
        public bool unlocksQuicksand;
        public bool unlocksQuicksandPlus;
        public bool unlocksSandburst;
        public bool unlocksSandburstPlus;

        [Header("Stormcaller Tower Deltas (Act III Side Tower — TBD)")]
        public float stormcallerDamageBonus;
        public float stormcallerRangeBonus;
        public int stormcallerChainCountBonus;
        public bool unlocksStormMark;
        public bool unlocksStormMarkPlus;
        public bool unlocksOverload;
        public bool unlocksOverloadPlus;

        [Header("Soul Siphon Tower Deltas (Act III Side Tower — TBD)")]
        public float soulSiphonCollectionBonus;
        public bool unlocksSoulReserve;
        public bool unlocksSoulEfficiencyPlus;
        public bool unlocksSoulRelease;
        public bool unlocksSoulReleasePlus;

        [Header("Crystal Beacon Deltas (Act III Side Tower — TBD)")]
        public float crystalBeaconAuraRadiusBonus;
        public float crystalBeaconRangeBonus;
        public bool unlocksHarmonicField;
        public bool unlocksHarmonicFieldPlus;
        public bool unlocksPrismaticSurge;
        public bool unlocksPrismaticSurgePlus;
    }

    /// <summary>
    /// Configurable Cannon Blast AoE skill unlocked at Level 3 (default 50% splash damage, 100% after skill upgrade).
    /// </summary>
    [Serializable]
    public struct CannonBlastSkillConfig
    {
        public bool isProvisionalPrototype;
        public bool enabledOnTower;
        [Min(1)]
        public int unlockLevel;
        [Min(0.2f)]
        public float blastRadius;
        [Range(0.05f, 2f)]
        public float initialAoEDamageMultiplier;
        [Min(0)]
        public int skillUpgradeCost;
        [Range(0.05f, 2f)]
        public float upgradedAoEDamageMultiplier;

        public static CannonBlastSkillConfig CreateDisabledDefault()
        {
            return new CannonBlastSkillConfig
            {
                isProvisionalPrototype = true,
                enabledOnTower = false,
                unlockLevel = 3,
                blastRadius = 2.2f,
                initialAoEDamageMultiplier = 0.5f,
                skillUpgradeCost = 80,
                upgradedAoEDamageMultiplier = 1.0f
            };
        }
    }

    /// <summary>
    /// Modular, toggleable provisional Archer enhancement skill (defaults to single-target Hunter's Mark;
    /// Fire Arrow / Piercing Arrow / None selectable in Inspector).
    /// Disabled at Level 1 so Level 1 single-target normal arrow behavior remains unchanged.
    /// </summary>
    [Serializable]
    public struct ArcherEnhancementConfig
    {
        public bool isProvisionalPrototype;
        public bool enabledOnTower;
        [Min(1)]
        public int unlockLevel;
        public ArcherSkillMode skillMode;
        [Min(0)]
        public int skillUpgradeCost;

        [Header("Hunter's Mark / Fire Arrow Settings (Single-Target)")]
        [Min(0f)]
        public float baseBonusDamage;
        [Min(0f)]
        public float upgradedBonusDamage;

        [Header("Optional Piercing Arrow Settings (When skillMode == PiercingArrow)")]
        [Min(0)]
        public int baseExtraTargets;
        [Min(0)]
        public int upgradedExtraTargets;
        [Range(0.05f, 2f)]
        public float baseSecondaryDamageMultiplier;
        [Range(0.05f, 2f)]
        public float upgradedSecondaryDamageMultiplier;
        [Min(0.2f)]
        public float secondarySearchRadius;

        public static ArcherEnhancementConfig CreateDisabledDefault()
        {
            return new ArcherEnhancementConfig
            {
                isProvisionalPrototype = true,
                enabledOnTower = false,
                unlockLevel = 3,
                skillMode = ArcherSkillMode.HuntersMark,
                skillUpgradeCost = 60,
                baseBonusDamage = 2f,
                upgradedBonusDamage = 4f,
                baseExtraTargets = 1,
                upgradedExtraTargets = 2,
                baseSecondaryDamageMultiplier = 0.5f,
                upgradedSecondaryDamageMultiplier = 0.75f,
                secondarySearchRadius = 2.5f
            };
        }
    }

    /// <summary>
    /// Configurable Act II Path Tower settings for Sandguard Bastion.
    /// All numbers are provisional/TBD and tunable in Unity Inspector.
    /// </summary>
    [Serializable]
    public struct SandguardBastionConfig
    {
        public bool isProvisionalPrototype;

        [Header("Core Building Stats (TBD)")]
        [Min(1f)] public float buildingMaxHp;
        [Min(0.2f)] public float blockRadius;

        [Header("Sand Barrier — Base Ability (TBD)")]
        [Min(0.5f)] public float sandBarrierCooldown;
        [Min(0.5f)] public float sandBarrierDuration;
        [Min(0.5f)] public float sandBarrierRadius;
        [Min(0f)] public float sandBarrierDamage;
        [Range(0.05f, 0.5f)] public float sandBarrierSlowFraction;
        [Min(0.2f)] public float sandBarrierSlowDuration;

        [Header("Shifting Dunes & Shifting Dunes+ (TBD)")]
        [Min(1)] public int shiftingDunesUnlockLevel;
        [Min(1)] public int shiftingDunesPlusUnlockLevel;
        [Min(0.5f)] public float shiftingDunesBaseRadius;
        [Min(0.5f)] public float shiftingDunesPlusRadius;
        [Min(0.5f)] public float shiftingDunesBaseDuration;
        [Min(0.5f)] public float shiftingDunesPlusDuration;
        [Range(0.05f, 0.6f)] public float shiftingDunesBaseSlowFraction;
        [Range(0.05f, 0.6f)] public float shiftingDunesPlusSlowFraction;
        [Range(0.1f, 0.65f)] public float maxSlowCapFraction;

        [Header("Buried Fortress & Reinforced Fortress (TBD)")]
        [Min(1)] public int buriedFortressUnlockLevel;
        [Min(1)] public int reinforcedFortressUnlockLevel;
        [Min(0.5f)] public float protectionRadius;
        [Min(0.5f)] public float protectionCooldown;
        [Min(0.5f)] public float protectionDuration;
        [Range(0.05f, 0.75f)] public float buriedFortressDamageReduction;
        [Range(0.05f, 0.75f)] public float reinforcedFortressDamageReduction;

        public static SandguardBastionConfig CreateProvisionalDefaults()
        {
            return new SandguardBastionConfig
            {
                isProvisionalPrototype = true,
                buildingMaxHp = 120f,
                blockRadius = 0.75f,
                sandBarrierCooldown = 4.5f,
                sandBarrierDuration = 3.0f,
                sandBarrierRadius = 2.2f,
                sandBarrierDamage = 6f,
                sandBarrierSlowFraction = 0.20f,
                sandBarrierSlowDuration = 2.0f,
                shiftingDunesUnlockLevel = 2,
                shiftingDunesPlusUnlockLevel = 4,
                shiftingDunesBaseRadius = 2.8f,
                shiftingDunesPlusRadius = 3.8f,
                shiftingDunesBaseDuration = 4.5f,
                shiftingDunesPlusDuration = 6.5f,
                shiftingDunesBaseSlowFraction = 0.30f,
                shiftingDunesPlusSlowFraction = 0.45f,
                maxSlowCapFraction = 0.50f,
                buriedFortressUnlockLevel = 3,
                reinforcedFortressUnlockLevel = 5,
                protectionRadius = 4.5f,
                protectionCooldown = 6.0f,
                protectionDuration = 3.5f,
                buriedFortressDamageReduction = 0.30f,
                reinforcedFortressDamageReduction = 0.50f
            };
        }
    }

    /// <summary>
    /// Configurable Act II Path Tower settings for Crystal Drill.
    /// All numbers are provisional/TBD and tunable in Unity Inspector.
    /// </summary>
    [Serializable]
    public struct CrystalDrillConfig
    {
        public bool isProvisionalPrototype;

        [Header("Core Building Stats (TBD)")]
        [Min(1f)] public float buildingMaxHp;
        [Min(0.2f)] public float blockRadius;

        [Header("Rotary Drill — Base Close-Range Attack (TBD)")]
        [Min(0.5f)] public float drillRange;
        [Min(0.1f)] public float drillDamagePerHit;
        [Min(0.05f)] public float drillAttackInterval;
        [Min(10f)] public float drillSpinSpeedDegPerSec;

        [Header("Ground Breaker & Ground Breaker+ (TBD)")]
        [Min(1)] public int groundBreakerUnlockLevel;
        [Min(1)] public int groundBreakerPlusUnlockLevel;
        [Min(1)] public int groundBreakerHitsRequired;
        [Min(1f)] public float groundBreakerWaveLength;
        [Min(0.5f)] public float groundBreakerBaseWaveWidth;
        [Min(0.5f)] public float groundBreakerPlusWaveWidth;
        [Min(0.1f)] public float groundBreakerBaseDamage;
        [Min(0.1f)] public float groundBreakerPlusDamage;

        [Header("Overdrive & Overdrive+ (TBD)")]
        [Min(1)] public int overdriveUnlockLevel;
        [Min(1)] public int overdrivePlusUnlockLevel;
        [Min(1)] public int overdriveHitsRequired;
        [Min(1.1f)] public float overdriveAttackSpeedMultiplier;
        [Min(0.5f)] public float overdriveBaseDuration;
        [Min(0.5f)] public float overdrivePlusDuration;

        public static CrystalDrillConfig CreateProvisionalDefaults()
        {
            return new CrystalDrillConfig
            {
                isProvisionalPrototype = true,
                buildingMaxHp = 100f,
                blockRadius = 0.70f,
                drillRange = 1.9f,
                drillDamagePerHit = 3.5f,
                drillAttackInterval = 0.25f,
                drillSpinSpeedDegPerSec = 420f,
                groundBreakerUnlockLevel = 2,
                groundBreakerPlusUnlockLevel = 4,
                groundBreakerHitsRequired = 5,
                groundBreakerWaveLength = 6.0f,
                groundBreakerBaseWaveWidth = 1.4f,
                groundBreakerPlusWaveWidth = 2.4f,
                groundBreakerBaseDamage = 14f,
                groundBreakerPlusDamage = 24f,
                overdriveUnlockLevel = 3,
                overdrivePlusUnlockLevel = 5,
                overdriveHitsRequired = 8,
                overdriveAttackSpeedMultiplier = 1.75f,
                overdriveBaseDuration = 3.5f,
                overdrivePlusDuration = 6.0f
            };
        }
    }

    /// <summary>
    /// Configurable Act II Side Tower settings for Sandbinder Tower.
    /// All numbers are provisional/TBD and tunable in Unity Inspector.
    /// </summary>
    [Serializable]
    public struct SandbinderConfig
    {
        public bool isProvisionalPrototype;

        [Header("Sand Bolt — Base Projectile Slow (TBD)")]
        [Range(0.05f, 0.5f)] public float sandBoltSlowFraction;
        [Min(0.2f)] public float sandBoltSlowDuration;
        [Range(0.1f, 0.65f)] public float maxSlowCapFraction;

        [Header("Quicksand & Quicksand+ (TBD)")]
        [Min(1)] public int quicksandUnlockLevel;
        [Min(1)] public int quicksandPlusUnlockLevel;
        [Min(0.5f)] public float quicksandCooldown;
        [Min(0.5f)] public float quicksandBaseRadius;
        [Min(0.5f)] public float quicksandPlusRadius;
        [Min(0.5f)] public float quicksandBaseDuration;
        [Min(0.5f)] public float quicksandPlusDuration;
        [Range(0.05f, 0.6f)] public float quicksandSlowFraction;
        [Min(0.2f)] public float quicksandSlowDuration;
        [Min(0f)] public float quicksandDamagePerTick;
        [Min(0.1f)] public float quicksandTickInterval;

        [Header("Sandburst & Sandburst+ (TBD)")]
        [Min(1)] public int sandburstUnlockLevel;
        [Min(1)] public int sandburstPlusUnlockLevel;
        [Min(0.5f)] public float sandburstCooldown;
        [Min(0.1f)] public float sandburstBaseMainDamage;
        [Min(0.1f)] public float sandburstPlusMainDamage;
        [Min(0f)] public float sandburstBaseAoEDamage;
        [Min(0f)] public float sandburstPlusAoEDamage;
        [Min(0.5f)] public float sandburstBaseAoERadius;
        [Min(0.5f)] public float sandburstPlusAoERadius;

        public static SandbinderConfig CreateProvisionalDefaults()
        {
            return new SandbinderConfig
            {
                isProvisionalPrototype = true,
                sandBoltSlowFraction = 0.20f,
                sandBoltSlowDuration = 1.2f,
                maxSlowCapFraction = 0.50f,
                quicksandUnlockLevel = 2,
                quicksandPlusUnlockLevel = 4,
                quicksandCooldown = 7.5f,
                quicksandBaseRadius = 2.4f,
                quicksandPlusRadius = 3.4f,
                quicksandBaseDuration = 4.0f,
                quicksandPlusDuration = 6.5f,
                quicksandSlowFraction = 0.35f,
                quicksandSlowDuration = 1.2f,
                quicksandDamagePerTick = 3.0f,
                quicksandTickInterval = 0.8f,
                sandburstUnlockLevel = 3,
                sandburstPlusUnlockLevel = 5,
                sandburstCooldown = 4.0f,
                sandburstBaseMainDamage = 24f,
                sandburstPlusMainDamage = 40f,
                sandburstBaseAoEDamage = 10f,
                sandburstPlusAoEDamage = 16f,
                sandburstBaseAoERadius = 2.0f,
                sandburstPlusAoERadius = 3.2f
            };
        }
    }

    /// <summary>
    /// Configurable Act III Side Tower settings for Stormcaller Tower.
    /// All numbers are provisional/TBD and tunable in Unity Inspector.
    /// </summary>
    [Serializable]
    public struct StormcallerConfig
    {
        public bool isProvisionalPrototype;

        [Header("Chain Lightning — Base Ability (TBD)")]
        [Min(0.5f)] public float attackRange;
        [Min(0.1f)] public float attackInterval;
        [Min(0.1f)] public float primaryLightningDamage;
        [Min(1)] public int chainTargetsCount;
        [Min(0.5f)] public float chainSearchRadius;
        [Range(0.1f, 1f)] public float chainDamageMultiplier;

        [Header("Storm Mark & Storm Mark+ (TBD)")]
        [Min(1)] public int stormMarkUnlockLevel;
        [Min(1)] public int stormMarkPlusUnlockLevel;
        [Min(0.1f)] public float stormMarkBaseDamage;
        [Min(0.1f)] public float stormMarkPlusDamage;
        [Min(0.5f)] public float stormMarkBaseAoERadius;
        [Min(0.5f)] public float stormMarkPlusAoERadius;

        [Header("Overload & Overload+ (TBD)")]
        [Min(1)] public int overloadUnlockLevel;
        [Min(1)] public int overloadPlusUnlockLevel;
        [Min(1)] public int overloadBaseAttacksRequired;
        [Min(1)] public int overloadPlusAttacksRequired;
        [Min(0.1f)] public float overloadBurstDamage;
        [Min(0.5f)] public float overloadBurstRadius;

        public static StormcallerConfig CreateProvisionalDefaults()
        {
            return new StormcallerConfig
            {
                isProvisionalPrototype = true,
                attackRange = 6.0f,
                attackInterval = 1.25f,
                primaryLightningDamage = 12f,
                chainTargetsCount = 1,
                chainSearchRadius = 3.5f,
                chainDamageMultiplier = 0.65f,
                stormMarkUnlockLevel = 2,
                stormMarkPlusUnlockLevel = 4,
                stormMarkBaseDamage = 10f,
                stormMarkPlusDamage = 18f,
                stormMarkBaseAoERadius = 2.0f,
                stormMarkPlusAoERadius = 3.2f,
                overloadUnlockLevel = 3,
                overloadPlusUnlockLevel = 5,
                overloadBaseAttacksRequired = 5,
                overloadPlusAttacksRequired = 3,
                overloadBurstDamage = 26f,
                overloadBurstRadius = 3.5f
            };
        }
    }

    /// <summary>
    /// Configurable Act III Side Tower settings for Soul Siphon Tower.
    /// All numbers are provisional/TBD and tunable in Unity Inspector.
    /// </summary>
    [Serializable]
    public struct SoulSiphonConfig
    {
        public bool isProvisionalPrototype;

        [Header("Soul Bolt — Energy Collection & Empowered Shots (TBD)")]
        [Min(1f)] public float soulCollectRadius;
        [Min(10f)] public float maxSoulEnergy;
        [Min(1f)] public float energyPerEnemyDeath;
        [Min(1f)] public float baseShotEnergyCost;
        [Min(1f)] public float efficientShotEnergyCost;
        [Min(0.5f)] public float soulBonusShotDamage;

        [Header("Soul Reserve & Soul Efficiency+ (TBD)")]
        [Min(1)] public int soulReserveUnlockLevel;
        [Min(1)] public int soulEfficiencyPlusUnlockLevel;
        [Min(1f)] public float collectionEfficiencyMultiplier;
        [Min(1f)] public float buffShareRadius;
        [Min(0.5f)] public float buffShareCooldown;
        [Min(1f)] public float baseBuffShareEnergyCost;
        [Min(1f)] public float efficientBuffShareEnergyCost;
        [Min(1.05f)] public float sharedDamageBuffMultiplier;
        [Min(0.5f)] public float sharedDamageBuffDuration;

        [Header("Soul Release & Soul Release+ (TBD)")]
        [Min(1)] public int soulReleaseUnlockLevel;
        [Min(1)] public int soulReleasePlusUnlockLevel;
        [Min(1f)] public float soulReleaseBaseDamage;
        [Min(1f)] public float soulReleasePlusDamage;
        [Min(0.5f)] public float soulReleaseBaseRadius;
        [Min(0.5f)] public float soulReleasePlusRadius;

        public static SoulSiphonConfig CreateProvisionalDefaults()
        {
            return new SoulSiphonConfig
            {
                isProvisionalPrototype = true,
                soulCollectRadius = 6.5f,
                maxSoulEnergy = 100f,
                energyPerEnemyDeath = 20f,
                baseShotEnergyCost = 15f,
                efficientShotEnergyCost = 10f,
                soulBonusShotDamage = 8f,
                soulReserveUnlockLevel = 2,
                soulEfficiencyPlusUnlockLevel = 4,
                collectionEfficiencyMultiplier = 1.25f,
                buffShareRadius = 5.0f,
                buffShareCooldown = 4.0f,
                baseBuffShareEnergyCost = 20f,
                efficientBuffShareEnergyCost = 12f,
                sharedDamageBuffMultiplier = 1.25f,
                sharedDamageBuffDuration = 4.0f,
                soulReleaseUnlockLevel = 3,
                soulReleasePlusUnlockLevel = 5,
                soulReleaseBaseDamage = 30f,
                soulReleasePlusDamage = 50f,
                soulReleaseBaseRadius = 3.5f,
                soulReleasePlusRadius = 5.0f
            };
        }
    }

    /// <summary>
    /// Configurable Act III Side Tower settings for Crystal Beacon.
    /// All numbers are provisional/TBD and tunable in Unity Inspector.
    /// Identical buffs from multiple Beacons do not stack (strongest active bonus applies).
    /// </summary>
    [Serializable]
    public struct CrystalBeaconConfig
    {
        public bool isProvisionalPrototype;

        [Header("Crystal Resonance — Base Range Aura (TBD)")]
        [Min(1f)] public float auraRadius;
        [Min(0.1f)] public float rangeBonusUnits;
        [Min(0.1f)] public float auraRefreshInterval;
        [Min(0.2f)] public float auraBuffDuration;

        [Header("Harmonic Field & Harmonic Field+ — Attack Speed Aura (TBD)")]
        [Min(1)] public int harmonicFieldUnlockLevel;
        [Min(1)] public int harmonicFieldPlusUnlockLevel;
        [Min(1.05f)] public float harmonicBaseSpeedMultiplier;
        [Min(1.05f)] public float harmonicPlusSpeedMultiplier;

        [Header("Prismatic Surge & Prismatic Surge+ — Periodic Damage Buff (TBD)")]
        [Min(1)] public int prismaticSurgeUnlockLevel;
        [Min(1)] public int prismaticSurgePlusUnlockLevel;
        [Min(1.05f)] public float prismaticDamageMultiplier;
        [Min(0.5f)] public float prismaticBaseDuration;
        [Min(0.5f)] public float prismaticPlusDuration;
        [Min(1f)] public float prismaticBaseCooldown;
        [Min(1f)] public float prismaticPlusCooldown;

        public static CrystalBeaconConfig CreateProvisionalDefaults()
        {
            return new CrystalBeaconConfig
            {
                isProvisionalPrototype = true,
                auraRadius = 5.0f,
                rangeBonusUnits = 1.2f,
                auraRefreshInterval = 0.25f,
                auraBuffDuration = 0.60f,
                harmonicFieldUnlockLevel = 2,
                harmonicFieldPlusUnlockLevel = 4,
                harmonicBaseSpeedMultiplier = 1.20f,
                harmonicPlusSpeedMultiplier = 1.35f,
                prismaticSurgeUnlockLevel = 3,
                prismaticSurgePlusUnlockLevel = 5,
                prismaticDamageMultiplier = 1.30f,
                prismaticBaseDuration = 3.5f,
                prismaticPlusDuration = 5.5f,
                prismaticBaseCooldown = 9.0f,
                prismaticPlusCooldown = 6.0f
            };
        }
    }
}
