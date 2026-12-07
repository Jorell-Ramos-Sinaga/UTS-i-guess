using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Towers;
using CfBarrackTower = Crystalforge.Gameplay.Towers.BarrackTower;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Act III Ice Hazard: moving, non-targetable Ice Blizzard with placeholder telegraph visual.
    /// - Deals continuous low damage (lower than Sandstorm) to towers inside its radius.
    /// - Applies temporary attack-rate slow to TowerCombatControllers inside its radius.
    /// - Does NOT pull or deflect projectiles (unlike Sandstorm).
    /// </summary>
    public class IceBlizzardHazard : EnvironmentalHazardBase
    {
        private static readonly List<IceBlizzardHazard> activeBlizzards = new List<IceBlizzardHazard>();

        [Header("Ice Blizzard Configuration (Provisional / Inspector-Editable)")]
        [Min(0.5f)] [SerializeField] private float radius = 2.8f;
        [Min(0.1f)] [SerializeField] private float moveSpeed = 1.8f;
        [Min(1f)] [SerializeField] private float duration = 12f;
        [Tooltip("Lower continuous tower DPS than Sandstorm (2.5/s).")]
        [Min(0f)] [SerializeField] private float damagePerSecond = 1.5f;
        [Min(0.1f)] [SerializeField] private float tickInterval = 0.5f;
        [Range(0.2f, 1f)] [SerializeField] private float towerSlowMultiplier = 0.70f;
        [Min(0.2f)] [SerializeField] private float towerSlowDuration = 1.5f;
        [Min(2f)] [SerializeField] private float maxRoamRadius = 16f;

        [Header("Placeholder Telegraph Visual")]
        [SerializeField] private Transform rotatingVisual;
        [SerializeField] private float swirlRotationSpeed = 110f;

        private Vector3 moveDirection = Vector3.right;
        private Vector3 roamOrigin;
        private float elapsedLifetime;
        private float tickTimer;
        private int totalTowerDamageTicks;
        private float totalTowerDamageDealt;
        private int totalTowersSlowed;
        private bool isInitialized;

        public static IReadOnlyList<IceBlizzardHazard> ActiveBlizzards => activeBlizzards;

        public override float Radius => Mathf.Max(0.5f, radius);
        public override float MoveSpeed => Mathf.Max(0.1f, moveSpeed);
        public override float Duration => Mathf.Max(1f, duration);
        public override float DamagePerSecond => Mathf.Max(0f, damagePerSecond);
        public float TowerSlowMultiplier => Mathf.Clamp(towerSlowMultiplier, 0.2f, 1f);
        public override Vector3 MoveDirection => moveDirection;
        public int TotalTowerDamageTicks => totalTowerDamageTicks;
        public float TotalTowerDamageDealt => totalTowerDamageDealt;
        public int TotalTowersSlowed => totalTowersSlowed;

        public static event Action<IceBlizzardHazard, TowerBase, float, float> OnAnyBlizzardAffectedTower;

        private void OnEnable()
        {
            if (!activeBlizzards.Contains(this))
            {
                activeBlizzards.Add(this);
            }
        }

        private void OnDisable()
        {
            activeBlizzards.Remove(this);
        }

        public override void Initialize(Vector3 startPosition, Vector3 initialMoveDirection, float durationOverride = -1f)
        {
            transform.position = startPosition;
            roamOrigin = startPosition;
            Vector3 flatDir = new Vector3(initialMoveDirection.x, 0f, initialMoveDirection.z);
            moveDirection = flatDir.sqrMagnitude > 0.0001f ? flatDir.normalized : Vector3.right;
            if (durationOverride > 0f) duration = durationOverride;

            elapsedLifetime = 0f;
            tickTimer = 0f;
            totalTowerDamageTicks = 0;
            totalTowerDamageDealt = 0f;
            totalTowersSlowed = 0;
            isInitialized = true;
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

            transform.position += moveDirection * (moveSpeed * dt);
            Vector3 fromOrigin = transform.position - roamOrigin;
            fromOrigin.y = 0f;
            if (fromOrigin.sqrMagnitude > maxRoamRadius * maxRoamRadius)
            {
                Vector3 inward = (-fromOrigin).normalized;
                moveDirection = Vector3.Lerp(moveDirection, inward, 0.75f).normalized;
            }

            if (rotatingVisual != null)
            {
                rotatingVisual.Rotate(0f, swirlRotationSpeed * dt, 0f, Space.Self);
            }
            else
            {
                transform.Rotate(0f, swirlRotationSpeed * dt, 0f, Space.Self);
            }

            tickTimer += dt;
            if (tickTimer >= tickInterval)
            {
                tickTimer -= tickInterval;
                ApplyBlizzardTick(damagePerSecond * tickInterval);
            }
        }

        public int ApplyBlizzardTick(float tickDamage)
        {
            float radiusSqr = Radius * Radius;
            Vector3 myPos = transform.position;
            TowerBase[] towers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            int affected = 0;

            for (int i = 0; i < towers.Length; i++)
            {
                TowerBase tower = towers[i];
                if (tower == null || !tower.HasOccupiedCell) continue;

                Vector3 diff = tower.transform.position - myPos;
                if (diff.x * diff.x + diff.z * diff.z > radiusSqr) continue;

                CfBarrackTower barrack = tower.GetComponent<CfBarrackTower>();
                if (barrack != null && barrack.IsAlive && tickDamage > 0f)
                {
                    barrack.TakeDamage(tickDamage);
                }

                TowerCombatController combat = tower.GetComponent<TowerCombatController>();
                if (combat != null)
                {
                    combat.ApplyTemporaryAttackSlow(TowerSlowMultiplier, towerSlowDuration);
                    totalTowersSlowed++;
                }

                totalTowerDamageTicks++;
                totalTowerDamageDealt += tickDamage;
                affected++;
                OnAnyBlizzardAffectedTower?.Invoke(this, tower, tickDamage, TowerSlowMultiplier);
            }

            return affected;
        }
    }
}
