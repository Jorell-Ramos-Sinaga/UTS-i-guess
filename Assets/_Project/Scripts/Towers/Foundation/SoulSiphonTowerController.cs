using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Enemies;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Act III (The Shattered Realm / Ice) Side Tower: Soul Siphon Tower.
    /// Works alongside TowerBase and TowerCombatController:
    /// - Soul Bolt (Lv1+): collects soul energy from ANY enemy dying within soulCollectRadius (regardless of killer);
    ///   consuming energy empowers shots with bonus damage, while still firing normal shots when energy is empty.
    /// - Soul Reserve (Lv2+) & Soul Efficiency+ (Lv4+): improves collection efficiency and shares a temporary damage
    ///   buff with nearby Side towers from the shared energy pool; Lv4 reduces shot & buff-share energy costs.
    /// - Soul Release (Lv3+) & Soul Release+ (Lv5+): automatically discharges an area burst when energy reaches max
    ///   and resets energy to 0; Lv5 increases burst damage and radius.
    /// </summary>
    public class SoulSiphonTowerController : SideTowerBehaviorBase
    {
        [Header("Configured Stats (Populated from TowerDefinition — Provisional / TBD)")]
        [SerializeField] private SoulSiphonConfig config = SoulSiphonConfig.CreateProvisionalDefaults();

        [Header("Placeholder Visual Feedback")]
        [SerializeField] private Transform soulReleaseVisual;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private int currentLevel = 1;
        [SerializeField] private float currentSoulEnergy;

        private TowerBase towerBase;
        private TowerCombatController combatController;
        private bool isInitialized;
        private float buffShareTimer;
        private float releaseVisualTimer;

        private int totalSoulsCollected;
        private int empoweredShotCount;
        private int buffShareCastCount;
        private int lastBuffedSideTowerCount;
        private int soulReleaseCount;
        private int lastSoulReleaseHitCount;

        public SoulSiphonConfig Config => config;
        public override int CurrentLevel => currentLevel;
        public override bool IsInitialized => isInitialized;
        public float CurrentSoulEnergy => currentSoulEnergy;
        public float MaxSoulEnergy => Mathf.Max(10f, config.maxSoulEnergy);
        public int TotalSoulsCollected => totalSoulsCollected;
        public int EmpoweredShotCount => empoweredShotCount;
        public int BuffShareCastCount => buffShareCastCount;
        public int LastBuffedSideTowerCount => lastBuffedSideTowerCount;
        public int SoulReleaseCount => soulReleaseCount;
        public int LastSoulReleaseHitCount => lastSoulReleaseHitCount;

        public bool IsSoulReserveUnlocked => currentLevel >= config.soulReserveUnlockLevel;
        public bool IsSoulEfficiencyPlusUnlocked => currentLevel >= config.soulEfficiencyPlusUnlockLevel;
        public bool IsSoulReleaseUnlocked => currentLevel >= config.soulReleaseUnlockLevel;
        public bool IsSoulReleasePlusUnlocked => currentLevel >= config.soulReleasePlusUnlockLevel;

        public float EffectiveEnergyPerDeath =>
            Mathf.Max(1f, config.energyPerEnemyDeath) * (IsSoulReserveUnlocked ? Mathf.Max(1f, config.collectionEfficiencyMultiplier) : 1f);

        public float ActiveShotEnergyCost =>
            IsSoulEfficiencyPlusUnlocked ? Mathf.Max(1f, config.efficientShotEnergyCost) : Mathf.Max(1f, config.baseShotEnergyCost);

        public float ActiveBuffShareEnergyCost =>
            IsSoulEfficiencyPlusUnlocked ? Mathf.Max(1f, config.efficientBuffShareEnergyCost) : Mathf.Max(1f, config.baseBuffShareEnergyCost);

        public float ActiveSoulReleaseDamage =>
            IsSoulReleasePlusUnlocked ? Mathf.Max(1f, config.soulReleasePlusDamage) : Mathf.Max(1f, config.soulReleaseBaseDamage);

        public float ActiveSoulReleaseRadius =>
            IsSoulReleasePlusUnlocked ? Mathf.Max(0.5f, config.soulReleasePlusRadius) : Mathf.Max(0.5f, config.soulReleaseBaseRadius);

        public event Action<SoulSiphonTowerController, float> OnSoulEnergyCollected;
        public event Action<SoulSiphonTowerController, int, float> OnSoulBuffShared;
        public event Action<SoulSiphonTowerController, int, float> OnSoulReleaseDischarged;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
            combatController = GetComponent<TowerCombatController>();
            if (soulReleaseVisual != null) soulReleaseVisual.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            EnemyBase.OnAnyEnemyDied += HandleAnyEnemyDied;
        }

        private void OnDisable()
        {
            EnemyBase.OnAnyEnemyDied -= HandleAnyEnemyDied;
            if (combatController != null && combatController.BonusDamageProvider == ConsumeEnergyForShotBonus)
            {
                combatController.BonusDamageProvider = null;
            }
        }

        public void InitializeFromPlacement(TowerDefinition definition)
        {
            if (towerBase == null) towerBase = GetComponent<TowerBase>();
            if (combatController == null) combatController = GetComponent<TowerCombatController>();

            if (definition != null && definition.IsSoulSiphonTower)
            {
                config = definition.SoulSiphonSettings;
                currentLevel = definition.TowerLevel;
            }
            else
            {
                currentLevel = 1;
            }

            isInitialized = true;
            currentSoulEnergy = 0f;
            buffShareTimer = 0f;
            releaseVisualTimer = 0f;
            totalSoulsCollected = 0;
            empoweredShotCount = 0;
            buffShareCastCount = 0;
            lastBuffedSideTowerCount = 0;
            soulReleaseCount = 0;
            lastSoulReleaseHitCount = 0;

            if (combatController != null)
            {
                combatController.BonusDamageProvider = ConsumeEnergyForShotBonus;
            }
            if (soulReleaseVisual != null) soulReleaseVisual.gameObject.SetActive(false);
        }

        public void ApplyUpgradeConfig(SoulSiphonConfig upgradedConfig, int newLevel)
        {
            config = upgradedConfig;
            currentLevel = Mathf.Max(1, newLevel);
            currentSoulEnergy = Mathf.Min(currentSoulEnergy, MaxSoulEnergy);
            CheckAutoSoulRelease();
        }

        private void Update()
        {
            if (!isInitialized) return;
            if (towerBase != null && !towerBase.HasOccupiedCell) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            if (releaseVisualTimer > 0f)
            {
                releaseVisualTimer -= dt;
                if (releaseVisualTimer <= 0f && soulReleaseVisual != null)
                {
                    soulReleaseVisual.gameObject.SetActive(false);
                }
            }

            // Soul Reserve / Soul Efficiency+ periodic buff sharing with nearby Side towers
            if (IsSoulReserveUnlocked)
            {
                buffShareTimer += dt;
                float cd = Mathf.Max(0.5f, config.buffShareCooldown);
                if (buffShareTimer >= cd)
                {
                    if (TryShareDamageBuff() > 0)
                    {
                        buffShareTimer = 0f;
                    }
                    else
                    {
                        buffShareTimer = cd;
                    }
                }
            }
        }

        private void HandleAnyEnemyDied(EnemyBase deadEnemy)
        {
            if (!isInitialized || deadEnemy == null) return;
            if (towerBase != null && !towerBase.HasOccupiedCell) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            Vector3 diff = deadEnemy.transform.position - transform.position;
            float r = Mathf.Max(1f, config.soulCollectRadius);
            if (diff.x * diff.x + diff.z * diff.z > r * r) return;

            AddSoulEnergy(EffectiveEnergyPerDeath);
        }

        /// <summary>
        /// Adds soul energy (capped at MaxSoulEnergy) and triggers Soul Release if at max (Lv3+).
        /// </summary>
        public void AddSoulEnergy(float amount)
        {
            if (amount <= 0f) return;
            currentSoulEnergy = Mathf.Min(MaxSoulEnergy, currentSoulEnergy + amount);
            totalSoulsCollected++;
            OnSoulEnergyCollected?.Invoke(this, currentSoulEnergy);
            CheckAutoSoulRelease();
        }

        /// <summary>
        /// Consumes ActiveShotEnergyCost from currentSoulEnergy to grant soulBonusShotDamage on a fired shot.
        /// Spent energy cannot be reused. Returns 0 when energy is insufficient so normal shots still fire.
        /// </summary>
        public float ConsumeEnergyForShotBonus()
        {
            float cost = ActiveShotEnergyCost;
            if (currentSoulEnergy < cost) return 0f;

            currentSoulEnergy = Mathf.Max(0f, currentSoulEnergy - cost);
            empoweredShotCount++;
            return Mathf.Max(0f, config.soulBonusShotDamage);
        }

        /// <summary>
        /// Shares a temporary damage buff with nearby Side towers using the shared energy pool.
        /// Consumes ActiveBuffShareEnergyCost only if >= 1 eligible Side tower is in radius and energy suffices.
        /// </summary>
        public int TryShareDamageBuff()
        {
            if (!isInitialized || !IsSoulReserveUnlocked) return 0;

            float cost = ActiveBuffShareEnergyCost;
            if (currentSoulEnergy < cost) return 0;

            float r = Mathf.Max(1f, config.buffShareRadius);
            float rSqr = r * r;
            Vector3 myPos = transform.position;
            TowerBase[] allTowers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            List<TowerCombatController> eligible = new List<TowerCombatController>();

            for (int i = 0; i < allTowers.Length; i++)
            {
                TowerBase tb = allTowers[i];
                if (tb == null || !tb.HasOccupiedCell || ReferenceEquals(tb, towerBase)) continue;
                if (tb.Definition == null || tb.Definition.PlacementSurface != TowerPlacementSurface.BuildableGround) continue;

                TowerCombatController cc = tb.GetComponent<TowerCombatController>();
                if (cc == null) continue;

                Vector3 diff = tb.transform.position - myPos;
                if (diff.x * diff.x + diff.z * diff.z <= rSqr)
                {
                    eligible.Add(cc);
                }
            }

            if (eligible.Count == 0) return 0;

            currentSoulEnergy = Mathf.Max(0f, currentSoulEnergy - cost);
            float mult = Mathf.Max(1.05f, config.sharedDamageBuffMultiplier);
            float dur = Mathf.Max(0.5f, config.sharedDamageBuffDuration);

            for (int i = 0; i < eligible.Count; i++)
            {
                eligible[i].ApplyTemporaryDamageBuff(mult, dur);
            }

            buffShareCastCount++;
            lastBuffedSideTowerCount = eligible.Count;
            OnSoulBuffShared?.Invoke(this, eligible.Count, mult);
            return eligible.Count;
        }

        private void CheckAutoSoulRelease()
        {
            if (!IsSoulReleaseUnlocked) return;
            if (currentSoulEnergy >= MaxSoulEnergy - 0.001f)
            {
                DischargeSoulRelease();
            }
        }

        public int DischargeSoulRelease()
        {
            if (!isInitialized || !IsSoulReleaseUnlocked) return 0;

            currentSoulEnergy = 0f;
            float dmg = ActiveSoulReleaseDamage;
            float r = ActiveSoulReleaseRadius;
            float rSqr = r * r;
            Vector3 center = transform.position;

            if (soulReleaseVisual != null)
            {
                soulReleaseVisual.gameObject.SetActive(true);
                soulReleaseVisual.position = new Vector3(center.x, 0.12f, center.z);
                float d = r * 2f;
                soulReleaseVisual.localScale = new Vector3(d, 0.10f, d);
                releaseVisualTimer = 0.30f;
            }

            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            List<EnemyBase> victims = new List<EnemyBase>();
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    EnemyBase e = all[i];
                    if (e == null || !e.IsAlive || e.IsInvulnerable) continue;
                    Vector3 diff = e.transform.position - center;
                    if (diff.x * diff.x + diff.z * diff.z <= rSqr)
                    {
                        victims.Add(e);
                    }
                }
            }

            int hits = 0;
            for (int i = 0; i < victims.Count; i++)
            {
                if (victims[i] != null && victims[i].IsAlive)
                {
                    victims[i].TakeDamage(dmg);
                    hits++;
                }
            }

            soulReleaseCount++;
            lastSoulReleaseHitCount = hits;
            OnSoulReleaseDischarged?.Invoke(this, hits, dmg);
            return hits;
        }
    }
}
