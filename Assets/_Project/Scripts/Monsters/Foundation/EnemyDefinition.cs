using UnityEngine;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Centralized ScriptableObject definition for a single enemy archetype.
    /// Clearly separates finalized design rules from temporary/TBD numerical prototype statistics.
    /// </summary>
    [CreateAssetMenu(fileName = "EnemyDef_New", menuName = "CRYSTALFORGE/Enemies/Enemy Definition")]
    public class EnemyDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private EnemyTypeId typeId;
        [SerializeField] private string displayName;
        [SerializeField] private EnemyCategory category = EnemyCategory.Ordinary;
        [SerializeField] private EnemyAct act = EnemyAct.ActI_Verdant;
        [SerializeField] private string roleSummary;

        [Header("Prefab (Placeholder)")]
        [SerializeField] private GameObject prefab;

        [Header("Finalized GDD Rules")]
        [Tooltip("Finalized GDD leak damage: 1 for Ordinary enemies, 7 for Bosses.")]
        [Min(1)]
        [SerializeField] private int leakDamage = 1;

        [Tooltip("Expected spawn group size range (min, max) per GDD (e.g., Slime 2-6, Goblin 2-3, single units 1-1).")]
        [SerializeField] private Vector2Int spawnGroupSizeRange = new Vector2Int(1, 1);

        [Tooltip("True if this enemy can be summoned by a Boss (e.g., Trunk by Forest Guardian).")]
        [SerializeField] private bool canBeSummonedByBoss = false;

        [Header("Weighted Wave PCG (Provisional / Inspector-Editable)")]
        [Tooltip("Weight cost of spawning 1 unit of this enemy inside a weighted PCG wave budget (e.g., Slime=1, Goblin=2, Golem=5).")]
        [Min(1)]
        [SerializeField] private int spawnWeightCost = 1;

        [Header("Temporary Prototype Stats (TBD — Not Finalized in GDD)")]
        [Tooltip("Indicates that numeric HP, DEF, and Speed below are temporary prototype placeholders pending GDD finalization.")]
        [SerializeField] private bool statsAreTemporaryTbd = true;

        [Tooltip("TBD / Temporary prototype value — not finalized in GDD.")]
        [Min(1f)]
        [SerializeField] private float temporaryMaxHealth = 50f;

        [Tooltip("TBD / Temporary prototype value — not finalized in GDD.")]
        [Min(0f)]
        [SerializeField] private float temporaryDefense = 0f;

        [Tooltip("TBD / Temporary prototype value — not finalized in GDD. Used to verify configurable movement speeds.")]
        [Min(0.1f)]
        [SerializeField] private float temporaryMoveSpeed = 3f;

        [TextArea(2, 4)]
        [SerializeField] private string tbdDesignNotes;

        [Header("Ability Configuration")]
        [SerializeField] private EnemyPlannedAbility plannedAbilities = EnemyPlannedAbility.None;

        [Tooltip("Wraith Phase Through: maximum number of BarrackTower obstructions this enemy can phase through per journey.")]
        [Min(0)]
        [SerializeField] private int plannedMaxPhaseThroughPerJourney = 0;

        [Tooltip("SandWraith repeatable phase-through cooldown in seconds (0 = never recharges, preserving Act I Wraith).")]
        [Min(0f)]
        [SerializeField] private float phaseThroughRechargeCooldown = 0f;

        [Header("Act II Ability — Sandstone Guardian Split On Death (TBD)")]
        [Min(0)]
        [SerializeField] private int splitChildCount = 3;
        [Range(0.05f, 1f)]
        [SerializeField] private float splitChildHealthRatio = 0.25f;
        [Range(0.05f, 1f)]
        [SerializeField] private float splitChildDamageRatio = 1f / 3f;
        [Min(0f)]
        [SerializeField] private float splitChildDefense = 0f;

        [Header("Act II Ability — Tomb Warden Heal Redistribution (TBD)")]
        [Min(0f)]
        [SerializeField] private float tombHealAmount = 24f;
        [Min(0.5f)]
        [SerializeField] private float tombHealRadius = 4.5f;
        [Min(0.5f)]
        [SerializeField] private float tombHealCooldown = 5.0f;

        [Header("Act II Ability — Skeleton Bomb Tower Lock (TBD)")]
        [Min(0.5f)]
        [SerializeField] private float bombDetectionRadius = 4.5f;
        [Min(0f)]
        [SerializeField] private float bombOffPathTowerDamage = 18f;
        [Min(0f)]
        [SerializeField] private float bombPathTowerDamage = 36f;
        [Min(0.2f)]
        [SerializeField] private float bombTriggerRange = 1.1f;

        [Header("Act II Ability — Dune Scorpion Ranged Tower Attack (TBD)")]
        [Min(0.5f)]
        [SerializeField] private float scorpionAttackRange = 4.0f;
        [Min(0f)]
        [SerializeField] private float scorpionAttackDamage = 6f;
        [Min(0.1f)]
        [SerializeField] private float scorpionAttackInterval = 1.6f;

        [Header("Act II Ability — Dune Berserker Rage Armor (TBD)")]
        [Min(0f)]
        [SerializeField] private float rageArmorMaxHp = 50f;
        [Min(0.1f)]
        [SerializeField] private float berserkerEnragedMoveSpeed = 3.8f;

        [Header("Act II Boss — Sand Colossus Abilities (TBD)")]
        [SerializeField] private GameObject sandstormHazardPrefab;
        [Min(0)]
        [SerializeField] private int sandstormSpawnCount = 3;
        [Min(1f)]
        [SerializeField] private float buriedSummonCooldown = 18f;
        [Min(0.5f)]
        [SerializeField] private float buriedDuration = 4.0f;
        [Min(1)]
        [SerializeField] private int buriedSummonCount = 4;
        [Min(0.5f)]
        [SerializeField] private float crushingBoltCooldown = 6.0f;
        [Min(0.5f)]
        [SerializeField] private float crushingBoltRange = 5.5f;
        [Min(0f)]
        [SerializeField] private float crushingBoltDamage = 15f;
        [Range(0.1f, 1f)]
        [SerializeField] private float crushingBoltSlowMultiplier = 0.6f;
        [Min(0.2f)]
        [SerializeField] private float crushingBoltSlowDuration = 3.0f;

        [Header("Act III Ability — Ice Wraith Single Blink (TBD)")]
        [Min(0.1f)]
        [SerializeField] private float iceWraithBlinkDelaySeconds = 2.5f;
        [Min(0.5f)]
        [SerializeField] private float iceWraithBlinkDistance = 4.5f;

        [Header("Act III Ability — Ice Warden Exclusive Mode (TBD)")]
        [Min(0.5f)] [SerializeField] private float iceWardenDetectionRadius = 4.5f;
        [Min(0f)] [SerializeField] private float iceWardenAttackDamage = 6f;
        [Range(0.2f, 1f)] [SerializeField] private float iceWardenAttackSlowMultiplier = 0.80f;
        [Min(0.2f)] [SerializeField] private float iceWardenAttackSlowDuration = 2.0f;
        [Min(0.2f)] [SerializeField] private float iceWardenActionInterval = 2.0f;
        [Min(0f)] [SerializeField] private float iceWardenHealAmount = 20f;
        [Min(0.5f)] [SerializeField] private float iceWardenHealRadius = 4.5f;

        [Header("Act III Ability — Ice Skeleton Bomb Area Slow (TBD)")]
        [Range(0.2f, 1f)] [SerializeField] private float iceBombSlowMultiplier = 0.70f;
        [Min(0.2f)] [SerializeField] private float iceBombSlowDuration = 2.5f;
        [Min(0.5f)] [SerializeField] private float iceBombDeathSlowRadius = 3.5f;

        [Header("Act III Ability — Crystal Anchor On Death (TBD)")]
        [Range(0.1f, 1f)] [SerializeField] private float crystalAnchorHealthRatio = 0.40f;
        [Min(1.05f)] [SerializeField] private float crystalAnchorAheadSpeedBoost = 1.25f;
        [Range(0.05f, 0.5f)] [SerializeField] private float crystalAnchorBehindSlowFraction = 0.15f;

        [Header("Act III Final Boss — The Corrupted King (TBD)")]
        [Min(0f)] [SerializeField] private float kingShieldMaxHp = 180f;
        [Range(0.05f, 0.95f)] [SerializeField] private float kingThreshold1 = 0.70f;
        [Range(0.05f, 0.95f)] [SerializeField] private float kingThreshold2 = 0.40f;
        [Range(0.05f, 0.95f)] [SerializeField] private float kingThreshold3 = 0.15f;
        [Min(0.5f)] [SerializeField] private float kingThresholdPauseDuration = 3.0f;
        [Min(1)] [SerializeField] private int kingThresholdSummonMin = 5;
        [Min(1)] [SerializeField] private int kingThresholdSummonMax = 10;
        [Min(1)] [SerializeField] private int kingSupportMinNearbyAllies = 5;
        [Min(1f)] [SerializeField] private float kingSupportRadius = 6.0f;
        [Min(0.5f)] [SerializeField] private float kingSupportCooldown = 4.0f;
        [Min(1.05f)] [SerializeField] private float kingSupportSpeedBoost = 1.25f;
        [Min(0f)] [SerializeField] private float kingSupportHealAmount = 12f;
        [Range(0.05f, 0.9f)] [SerializeField] private float kingRangedHpThreshold = 0.30f;
        [Min(0.5f)] [SerializeField] private float kingRangedRange = 6.0f;
        [Min(0f)] [SerializeField] private float kingRangedDamage = 18f;
        [Min(0.2f)] [SerializeField] private float kingRangedInterval = 1.8f;
        [SerializeField] private GameObject blizzardHazardPrefab;

        [Header("Boss Ability 1 — Call of the Trunks")]
        [Tooltip("Number of regular Trunk enemies summoned per activation when capacity allows.")]
        [Min(1)]
        [SerializeField] private int callOfTheTrunksCount = 2;

        [Tooltip("Seconds between Call of the Trunks activations.")]
        [Min(0.5f)]
        [SerializeField] private float callOfTheTrunksCooldown = 15f;

        [Tooltip("Maximum living summoned Trunks allowed at one time for this Boss.")]
        [Min(1)]
        [SerializeField] private int callOfTheTrunksMaxLiving = 4;

        [Tooltip("Path distance offset (in units) from the Boss where summoned Trunks appear along ArenaPath.")]
        [Min(0.2f)]
        [SerializeField] private float callOfTheTrunksSpawnOffset = 1.0f;

        [Header("Boss Ability 2 — Root Emergence")]
        [Tooltip("Number of roots spawned per distinct stop event.")]
        [Min(1)]
        [SerializeField] private int rootEmergenceCount = 3;

        [Tooltip("Immediate damage dealt if a spawned root hits a BarrackTower or BarrackSoldier.")]
        [Min(0f)]
        [SerializeField] private float rootEmergenceDamage = 10f;

        [Tooltip("Duration in seconds that an unblocked root obstacle blocks Barrack placement on its Path cell.")]
        [Min(0.5f)]
        [SerializeField] private float rootEmergenceDuration = 8f;

        [Tooltip("Maximum active root obstacles allowed simultaneously (oldest removed first when exceeded).")]
        [Min(1)]
        [SerializeField] private int rootEmergenceMaxActive = 6;

        public EnemyTypeId TypeId => typeId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? typeId.ToString() : displayName;
        public EnemyCategory Category => category;
        public EnemyAct Act => act;
        public string RoleSummary => roleSummary;
        public GameObject Prefab => prefab;

        public int LeakDamage => leakDamage;
        public Vector2Int SpawnGroupSizeRange => spawnGroupSizeRange;
        public bool CanBeSummonedByBoss => canBeSummonedByBoss;

        public bool StatsAreTemporaryTbd => statsAreTemporaryTbd;
        public float MaxHealth => temporaryMaxHealth;
        public float Defense => temporaryDefense;
        public float MoveSpeed => temporaryMoveSpeed;
        public string TbdDesignNotes => tbdDesignNotes;

        public EnemyPlannedAbility PlannedAbilities => plannedAbilities;
        public int PlannedMaxPhaseThroughPerJourney => plannedMaxPhaseThroughPerJourney;
        public float PhaseThroughRechargeCooldown => Mathf.Max(0f, phaseThroughRechargeCooldown);
        public int SplitChildCount => Mathf.Max(0, splitChildCount);
        public float SplitChildHealthRatio => Mathf.Clamp(splitChildHealthRatio, 0.05f, 1f);
        public float SplitChildDamageRatio => Mathf.Clamp(splitChildDamageRatio, 0.05f, 1f);
        public float SplitChildDefense => Mathf.Max(0f, splitChildDefense);
        public float TombHealAmount => Mathf.Max(0f, tombHealAmount);
        public float TombHealRadius => Mathf.Max(0.5f, tombHealRadius);
        public float TombHealCooldown => Mathf.Max(0.5f, tombHealCooldown);
        public float BombDetectionRadius => Mathf.Max(0.5f, bombDetectionRadius);
        public float BombOffPathTowerDamage => Mathf.Max(0f, bombOffPathTowerDamage);
        public float BombPathTowerDamage => Mathf.Max(0f, bombPathTowerDamage);
        public float BombTriggerRange => Mathf.Max(0.2f, bombTriggerRange);
        public float ScorpionAttackRange => Mathf.Max(0.5f, scorpionAttackRange);
        public float ScorpionAttackDamage => Mathf.Max(0f, scorpionAttackDamage);
        public float ScorpionAttackInterval => Mathf.Max(0.1f, scorpionAttackInterval);
        public float RageArmorMaxHp => Mathf.Max(0f, rageArmorMaxHp);
        public float BerserkerEnragedMoveSpeed => Mathf.Max(0.1f, berserkerEnragedMoveSpeed);
        public GameObject SandstormHazardPrefab => sandstormHazardPrefab;
        public int SandstormSpawnCount => Mathf.Max(0, sandstormSpawnCount);
        public float BuriedSummonCooldown => Mathf.Max(1f, buriedSummonCooldown);
        public float BuriedDuration => Mathf.Max(0.5f, buriedDuration);
        public int BuriedSummonCount => Mathf.Max(1, buriedSummonCount);
        public float CrushingBoltCooldown => Mathf.Max(0.5f, crushingBoltCooldown);
        public float CrushingBoltRange => Mathf.Max(0.5f, crushingBoltRange);
        public float CrushingBoltDamage => Mathf.Max(0f, crushingBoltDamage);
        public float CrushingBoltSlowMultiplier => Mathf.Clamp(crushingBoltSlowMultiplier, 0.1f, 1f);
        public float CrushingBoltSlowDuration => Mathf.Max(0.2f, crushingBoltSlowDuration);
        public float IceWraithBlinkDelaySeconds => Mathf.Max(0.1f, iceWraithBlinkDelaySeconds);
        public float IceWraithBlinkDistance => Mathf.Max(0.5f, iceWraithBlinkDistance);
        public float IceWardenDetectionRadius => Mathf.Max(0.5f, iceWardenDetectionRadius);
        public float IceWardenAttackDamage => Mathf.Max(0f, iceWardenAttackDamage);
        public float IceWardenAttackSlowMultiplier => Mathf.Clamp(iceWardenAttackSlowMultiplier, 0.2f, 1f);
        public float IceWardenAttackSlowDuration => Mathf.Max(0.2f, iceWardenAttackSlowDuration);
        public float IceWardenActionInterval => Mathf.Max(0.2f, iceWardenActionInterval);
        public float IceWardenHealAmount => Mathf.Max(0f, iceWardenHealAmount);
        public float IceWardenHealRadius => Mathf.Max(0.5f, iceWardenHealRadius);
        public float IceBombSlowMultiplier => Mathf.Clamp(iceBombSlowMultiplier, 0.2f, 1f);
        public float IceBombSlowDuration => Mathf.Max(0.2f, iceBombSlowDuration);
        public float IceBombDeathSlowRadius => Mathf.Max(0.5f, iceBombDeathSlowRadius);
        public float CrystalAnchorHealthRatio => Mathf.Clamp(crystalAnchorHealthRatio, 0.1f, 1f);
        public float CrystalAnchorAheadSpeedBoost => Mathf.Max(1.05f, crystalAnchorAheadSpeedBoost);
        public float CrystalAnchorBehindSlowFraction => Mathf.Clamp(crystalAnchorBehindSlowFraction, 0.05f, 0.5f);
        public float KingShieldMaxHp => Mathf.Max(0f, kingShieldMaxHp);
        public float KingThreshold1 => Mathf.Clamp(kingThreshold1, 0.05f, 0.95f);
        public float KingThreshold2 => Mathf.Clamp(kingThreshold2, 0.05f, 0.95f);
        public float KingThreshold3 => Mathf.Clamp(kingThreshold3, 0.05f, 0.95f);
        public float KingThresholdPauseDuration => Mathf.Max(0.5f, kingThresholdPauseDuration);
        public int KingThresholdSummonMin => Mathf.Max(1, kingThresholdSummonMin);
        public int KingThresholdSummonMax => Mathf.Max(KingThresholdSummonMin, kingThresholdSummonMax);
        public int KingSupportMinNearbyAllies => Mathf.Max(1, kingSupportMinNearbyAllies);
        public float KingSupportRadius => Mathf.Max(1f, kingSupportRadius);
        public float KingSupportCooldown => Mathf.Max(0.5f, kingSupportCooldown);
        public float KingSupportSpeedBoost => Mathf.Max(1.05f, kingSupportSpeedBoost);
        public float KingSupportHealAmount => Mathf.Max(0f, kingSupportHealAmount);
        public float KingRangedHpThreshold => Mathf.Clamp(kingRangedHpThreshold, 0.05f, 0.9f);
        public float KingRangedRange => Mathf.Max(0.5f, kingRangedRange);
        public float KingRangedDamage => Mathf.Max(0f, kingRangedDamage);
        public float KingRangedInterval => Mathf.Max(0.2f, kingRangedInterval);
        public GameObject BlizzardHazardPrefab => blizzardHazardPrefab;
        public int CallOfTheTrunksCount => Mathf.Max(1, callOfTheTrunksCount);
        public float CallOfTheTrunksCooldown => Mathf.Max(0.5f, callOfTheTrunksCooldown);
        public int CallOfTheTrunksMaxLiving => Mathf.Max(1, callOfTheTrunksMaxLiving);
        public float CallOfTheTrunksSpawnOffset => Mathf.Max(0.2f, callOfTheTrunksSpawnOffset);
        public int RootEmergenceCount => Mathf.Max(1, rootEmergenceCount);
        public float RootEmergenceDamage => Mathf.Max(0f, rootEmergenceDamage);
        public float RootEmergenceDuration => Mathf.Max(0.5f, rootEmergenceDuration);
        public int RootEmergenceMaxActive => Mathf.Max(1, rootEmergenceMaxActive);
        public bool IsBoss => category == EnemyCategory.Boss;
        public bool HasPlannedAbilities => plannedAbilities != EnemyPlannedAbility.None;
        public int SpawnWeightCost => Mathf.Max(1, spawnWeightCost);

        public void SetSpawnWeightCost(int weight)
        {
            spawnWeightCost = Mathf.Max(1, weight);
        }
    }
}
