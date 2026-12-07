using UnityEngine;
using Crystalforge.Gameplay.Combat;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Abstract OOP base class for all specialized CRYSTALFORGE tower behavior controllers.
    /// Provides a unified polymorphic contract for placement surface type, ownership, and level tracking
    /// while preserving concrete component serialization.
    /// </summary>
    public abstract class TowerBehaviorBase : MonoBehaviour
    {
        public abstract TowerPlacementSurface PlacementKind { get; }
        public abstract int CurrentLevel { get; }
        public abstract bool IsInitialized { get; }

        public TowerBase OwnerTower => GetComponent<TowerBase>();
    }

    /// <summary>
    /// Abstract OOP base class for off-path Side Tower controllers (Sandbinder, Stormcaller, Soul Siphon, Crystal Beacon).
    /// </summary>
    public abstract class SideTowerBehaviorBase : TowerBehaviorBase
    {
        public override TowerPlacementSurface PlacementKind => TowerPlacementSurface.BuildableGround;
    }

    /// <summary>
    /// Abstract OOP base class for on-path obstructing Path Tower controllers (Barrack, Sandguard Bastion, Crystal Drill).
    /// </summary>
    public abstract class PathTowerBehaviorBase : TowerBehaviorBase, IPathObstruction
    {
        public override TowerPlacementSurface PlacementKind => TowerPlacementSurface.Path;

        public abstract float MaxHp { get; }
        public abstract float CurrentHp { get; }
        public abstract bool IsAlive { get; }
        public abstract ObstructionKind Kind { get; }
        public abstract Vector3 Position { get; }
        public abstract float BlockRadius { get; }
        public abstract float TakeDamage(float amount);
    }
}
