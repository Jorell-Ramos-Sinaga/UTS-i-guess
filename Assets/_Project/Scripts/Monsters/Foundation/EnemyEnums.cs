using System;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Identifiers for registered CRYSTALFORGE enemy archetypes.
    /// Act I roster is defined here; Acts II and III can extend this enum later.
    /// </summary>
    public enum EnemyTypeId
    {
        // Act I — Verdant Forest
        Slime = 0,
        Goblin = 1,
        Golem = 2,
        Wraith = 3,
        Trunk = 4,
        ForestGuardian = 5,

        // Act II — Sunken Empire (Part 1: Task 21)
        SandSlime = 6,
        SandstoneGuardian = 7,
        SandWraith = 8,
        TombWarden = 9,
        SkeletonBomb = 10,

        // Act II — Sunken Empire (Part 2: Task 22)
        DuneScorpion = 11,
        DuneBerserker = 12,
        SandColossus = 13,

        // Act III — The Shattered Realm / Ice (Part 1: Task 27)
        IceShard = 14,
        IceSlime = 15,
        IceGuardian = 16,
        IceWraith = 17,

        // Act III — The Shattered Realm / Ice (Part 2: Task 28)
        IceWarden = 18,
        IceSkeletonBomb = 19,
        CrystalAnchor = 20,
        Afterimage = 21,
        TheCorruptedKing = 22
    }

    /// <summary>
    /// Distinguishes ordinary enemies from bosses (e.g., leak damage rules and future boss-only hooks).
    /// </summary>
    public enum EnemyCategory
    {
        Ordinary = 0,
        Boss = 1
    }

    /// <summary>
    /// Campaign Act classification for filtering and future expansion to Acts II and III.
    /// </summary>
    public enum EnemyAct
    {
        ActI_Verdant = 1,
        ActII_Sunken = 2,
        ActIII_Shattered = 3
    }

    /// <summary>
    /// Architectural metadata flags declaring future unique abilities.
    /// Declared here so definitions preserve design intent; abilities are NOT implemented yet.
    /// </summary>
    [Flags]
    public enum EnemyPlannedAbility
    {
        None = 0,
        PhaseThroughSingleBlocker = 1 << 0,
        CallOfTheTrunks = 1 << 1,
        RootEmergence = 1 << 2,
        SplitOnDeath = 1 << 3,
        RepeatablePhaseThrough = 1 << 4,
        TombHealRedistribute = 1 << 5,
        BombTowerLock = 1 << 6,
        RangedTowerAttack = 1 << 7,
        RageArmor = 1 << 8,
        SandstormSpawn = 1 << 9,
        BuriedSummoning = 1 << 10,
        CrushingSandBolt = 1 << 11,
        IceWraithBlink = 1 << 12,
        IceWardenExclusiveMode = 1 << 13,
        IceBombAreaSlow = 1 << 14,
        CrystalAnchorOnDeath = 1 << 15,
        AfterimagePullBackOnDeath = 1 << 16,
        CorruptedKingBoss = 1 << 17
    }
}
