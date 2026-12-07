namespace Crystalforge.Gameplay.Map
{
    /// <summary>
    /// Identifies the three enemy spawn entry points in a multi-spawn map topology.
    /// In Forest Map 01, SpawnA and SpawnB merge into LogicalPathId.Path1 (Shared Path 1),
    /// while SpawnC follows LogicalPathId.Path2 independently.
    /// </summary>
    public enum SpawnId
    {
        SpawnA = 0,
        SpawnB = 1,
        SpawnC = 2
    }

    /// <summary>
    /// Identifies the two physically and logically distinct paths leading to the shared Base.
    /// </summary>
    public enum LogicalPathId
    {
        Path1 = 0,
        Path2 = 1
    }
}
