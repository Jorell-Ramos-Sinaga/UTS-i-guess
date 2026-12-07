using UnityEngine;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Abstract OOP base class for tower projectiles.
    /// </summary>
    public abstract class ProjectileBase : MonoBehaviour
    {
        public abstract float Speed { get; }
        public abstract float Damage { get; }
        public abstract bool IsInitialized { get; }
    }
}
