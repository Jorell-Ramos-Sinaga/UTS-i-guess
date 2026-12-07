using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Towers;
using CfBarrackTower = Crystalforge.Gameplay.Towers.BarrackTower;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Act II Desert Hazard: moving, non-targetable Sandstorm with placeholder telegraph visual.
    /// - Deals continuous low damage to towers inside its radius (BarrackTower HP + event hook for off-path towers).
    /// - Deflects/pulls passing BasicProjectiles toward the storm's movement direction so they miss their targets.
    /// </summary>
    public class SandstormHazard : EnvironmentalHazardBase
    {
        private static readonly List<SandstormHazard> activeSandstorms = new List<SandstormHazard>();

        [Header("Sandstorm Configuration (Provisional / Inspector-Editable)")]
        [Min(0.5f)]
        [SerializeField] private float radius = 2.6f;

        [Min(0.1f)]
        [SerializeField] private float moveSpeed = 2.0f;

        [Min(1f)]
        [SerializeField] private float duration = 12f;

        [Min(0f)]
        [SerializeField] private float damagePerSecond = 2.5f;

        [Min(0.1f)]
        [SerializeField] private float damageTickInterval = 0.5f;

        [Min(1f)]
        [SerializeField] private float projectilePullStrength = 16f;

        [Min(2f)]
        [SerializeField] private float maxRoamRadius = 16f;

        [Header("Placeholder Telegraph Visual")]
        [SerializeField] private Transform rotatingVisual;
        [SerializeField] private float swirlRotationSpeed = 140f;

        private Vector3 moveDirection = Vector3.right;
        private Vector3 roamOrigin;
        private float elapsedLifetime;
        private float damageTickTimer;
        private int totalTowerDamageTicks;
        private float totalTowerDamageDealt;
        private int totalProjectilesDeflected;
        private bool isInitialized;

        public static IReadOnlyList<SandstormHazard> ActiveSandstorms => activeSandstorms;

        public override float Radius => Mathf.Max(0.5f, radius);
        public override float MoveSpeed => Mathf.Max(0.1f, moveSpeed);
        public override float Duration => Mathf.Max(1f, duration);
        public override float DamagePerSecond => Mathf.Max(0f, damagePerSecond);
        public float ProjectilePullStrength => Mathf.Max(1f, projectilePullStrength);
        public override Vector3 MoveDirection => moveDirection;
        public float ElapsedLifetime => elapsedLifetime;
        public int TotalTowerDamageTicks => totalTowerDamageTicks;
        public float TotalTowerDamageDealt => totalTowerDamageDealt;
        public int TotalProjectilesDeflected => totalProjectilesDeflected;

        public static event Action<SandstormHazard, TowerBase, float> OnAnySandstormDamagedTower;
        public static event Action<SandstormHazard, BasicProjectile> OnAnySandstormDeflectedProjectile;

        private void OnEnable()
        {
            if (!activeSandstorms.Contains(this))
            {
                activeSandstorms.Add(this);
            }
        }

        private void OnDisable()
        {
            activeSandstorms.Remove(this);
        }

        public override void Initialize(Vector3 startPosition, Vector3 initialMoveDirection, float durationOverride = -1f)
        {
            transform.position = startPosition;
            roamOrigin = startPosition;

            Vector3 flatDir = new Vector3(initialMoveDirection.x, 0f, initialMoveDirection.z);
            moveDirection = flatDir.sqrMagnitude > 0.0001f ? flatDir.normalized : Vector3.right;

            if (durationOverride > 0f)
            {
                duration = durationOverride;
            }

            elapsedLifetime = 0f;
            damageTickTimer = 0f;
            totalTowerDamageTicks = 0;
            totalTowerDamageDealt = 0f;
            totalProjectilesDeflected = 0;
            isInitialized = true;
        }

        public void NotifyProjectileDeflected(BasicProjectile projectile)
        {
            totalProjectilesDeflected++;
            OnAnySandstormDeflectedProjectile?.Invoke(this, projectile);
        }

        private void Update()
        {
            if (PlayerBaseHealth.IsAnyBaseDefeated)
            {
                Destroy(gameObject);
                return;
            }

            if (!isInitialized)
            {
                roamOrigin = transform.position;
                isInitialized = true;
            }

            float dt = Time.deltaTime;
            elapsedLifetime += dt;
            if (elapsedLifetime >= duration)
            {
                Destroy(gameObject);
                return;
            }

            // Move smoothly across the XZ arena plane and gently bounce within roam radius
            transform.position += moveDirection * (moveSpeed * dt);
            Vector3 fromOrigin = transform.position - roamOrigin;
            fromOrigin.y = 0f;
            if (fromOrigin.sqrMagnitude > maxRoamRadius * maxRoamRadius)
            {
                Vector3 inward = (-fromOrigin).normalized;
                moveDirection = Vector3.Lerp(moveDirection, inward, 0.75f).normalized;
            }

            // Rotate placeholder telegraph visual for clear visibility
            if (rotatingVisual != null)
            {
                rotatingVisual.Rotate(0f, swirlRotationSpeed * dt, 0f, Space.Self);
            }
            else
            {
                transform.Rotate(0f, swirlRotationSpeed * dt, 0f, Space.Self);
            }

            // Periodic low damage to towers inside Sandstorm radius
            damageTickTimer += dt;
            if (damageTickTimer >= damageTickInterval)
            {
                damageTickTimer -= damageTickInterval;
                ApplyTowerDamageTick(damagePerSecond * damageTickInterval);
            }
        }

        public int ApplyTowerDamageTick(float tickDamage)
        {
            if (tickDamage <= 0f) return 0;

            float radiusSqr = Radius * Radius;
            Vector3 myPos = transform.position;
            TowerBase[] towers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            int affectedCount = 0;

            for (int i = 0; i < towers.Length; i++)
            {
                TowerBase tower = towers[i];
                if (tower == null || !tower.HasOccupiedCell) continue;

                Vector3 diff = tower.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr > radiusSqr) continue;

                CfBarrackTower barrack = tower.GetComponent<CfBarrackTower>();
                if (barrack != null && barrack.IsAlive)
                {
                    barrack.TakeDamage(tickDamage);
                }

                totalTowerDamageTicks++;
                totalTowerDamageDealt += tickDamage;
                affectedCount++;
                OnAnySandstormDamagedTower?.Invoke(this, tower, tickDamage);
            }

            return affectedCount;
        }
    }
}
