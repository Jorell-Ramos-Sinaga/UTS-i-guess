using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Act III (The Shattered Realm / Ice) Side Tower: Stormcaller Tower.
    /// - Chain Lightning (Lv1+): strikes primary target and chains to secondary enemy(s) with reduced damage,
    ///   strictly skipping invulnerable/untargetable enemies (e.g., pre-blink IceWraith, burrowed units).
    /// - Storm Mark (Lv2+) & Storm Mark+ (Lv4+): marks hit targets; subsequent lightning hit detonates the mark
    ///   for minor AoE damage WITHOUT recursively detonating or chaining other marks.
    /// - Overload (Lv3+) & Overload+ (Lv5+): lightning attacks build energy; when full, discharges an electric
    ///   area burst and resets energy; Lv5 reduces required attacks.
    /// </summary>
    public class StormcallerTowerController : SideTowerBehaviorBase
    {
        [Header("Configured Stats (Populated from TowerDefinition — Provisional / TBD)")]
        [SerializeField] private StormcallerConfig config = StormcallerConfig.CreateProvisionalDefaults();

        [Header("Placeholder Visual Feedback")]
        [SerializeField] private Transform arcOriginPoint;
        [SerializeField] private LineRenderer lightningArcVisual;
        [SerializeField] private Transform overloadBurstVisual;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private int currentLevel = 1;
        [SerializeField] private int overloadEnergy;

        private TowerBase towerBase;
        private bool isInitialized;
        private float attackCooldown;
        private float visualTimer;

        private int totalLightningCasts;
        private int lastChainHitCount;
        private int stormMarkDetonationCount;
        private int lastStormMarkAoEHitCount;
        private int overloadDischargeCount;
        private int lastOverloadHitCount;
        private float globalRangeMultiplier = 1f;
        private readonly HashSet<EnemyBase> markedEnemies = new HashSet<EnemyBase>();

        public StormcallerConfig Config => config;
        public override int CurrentLevel => currentLevel;
        public override bool IsInitialized => isInitialized;
        public float GlobalRangeMultiplier => globalRangeMultiplier;
        public float EffectiveAttackRange => Mathf.Max(0.5f, config.attackRange) * globalRangeMultiplier;
        public int OverloadEnergy => overloadEnergy;
        public int TotalLightningCasts => totalLightningCasts;
        public int LastChainHitCount => lastChainHitCount;
        public int StormMarkDetonationCount => stormMarkDetonationCount;
        public int LastStormMarkAoEHitCount => lastStormMarkAoEHitCount;
        public int OverloadDischargeCount => overloadDischargeCount;
        public int LastOverloadHitCount => lastOverloadHitCount;

        public bool IsStormMarkUnlocked => currentLevel >= config.stormMarkUnlockLevel;
        public bool IsStormMarkPlusUnlocked => currentLevel >= config.stormMarkPlusUnlockLevel;
        public bool IsOverloadUnlocked => currentLevel >= config.overloadUnlockLevel;
        public bool IsOverloadPlusUnlocked => currentLevel >= config.overloadPlusUnlockLevel;

        public float ActiveStormMarkDamage =>
            IsStormMarkPlusUnlocked ? Mathf.Max(0.1f, config.stormMarkPlusDamage) : Mathf.Max(0.1f, config.stormMarkBaseDamage);

        public float ActiveStormMarkAoERadius =>
            IsStormMarkPlusUnlocked ? Mathf.Max(0.5f, config.stormMarkPlusAoERadius) : Mathf.Max(0.5f, config.stormMarkBaseAoERadius);

        public int ActiveOverloadAttacksRequired =>
            IsOverloadPlusUnlocked ? Mathf.Max(1, config.overloadPlusAttacksRequired) : Mathf.Max(1, config.overloadBaseAttacksRequired);

        public bool IsEnemyMarked(EnemyBase enemy) => enemy != null && markedEnemies.Contains(enemy);

        public event Action<StormcallerTowerController, EnemyBase, int> OnChainLightningCast;
        public event Action<StormcallerTowerController, Vector3, int> OnStormMarkDetonated;
        public event Action<StormcallerTowerController, Vector3, int> OnOverloadDischarged;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
            if (lightningArcVisual != null) lightningArcVisual.enabled = false;
            if (overloadBurstVisual != null) overloadBurstVisual.gameObject.SetActive(false);
        }

        public void InitializeFromPlacement(TowerDefinition definition)
        {
            if (towerBase == null) towerBase = GetComponent<TowerBase>();

            if (definition != null && definition.IsStormcallerTower)
            {
                config = definition.StormcallerSettings;
                currentLevel = definition.TowerLevel;
            }
            else
            {
                currentLevel = 1;
            }

            isInitialized = true;
            globalRangeMultiplier = GearProgressionService.GetGlobalRangeMultiplier();
            attackCooldown = 0f;
            visualTimer = 0f;
            overloadEnergy = 0;
            totalLightningCasts = 0;
            lastChainHitCount = 0;
            stormMarkDetonationCount = 0;
            lastStormMarkAoEHitCount = 0;
            overloadDischargeCount = 0;
            lastOverloadHitCount = 0;
            markedEnemies.Clear();

            if (lightningArcVisual != null) lightningArcVisual.enabled = false;
            if (overloadBurstVisual != null) overloadBurstVisual.gameObject.SetActive(false);
        }

        public void ApplyUpgradeConfig(StormcallerConfig upgradedConfig, int newLevel)
        {
            config = upgradedConfig;
            currentLevel = Mathf.Max(1, newLevel);
        }

        private void Update()
        {
            if (!isInitialized) return;
            if (towerBase != null && !towerBase.HasOccupiedCell) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            if (visualTimer > 0f)
            {
                visualTimer -= dt;
                if (visualTimer <= 0f)
                {
                    if (lightningArcVisual != null) lightningArcVisual.enabled = false;
                    if (overloadBurstVisual != null) overloadBurstVisual.gameObject.SetActive(false);
                }
            }

            if (attackCooldown > 0f)
            {
                attackCooldown = Mathf.Max(0f, attackCooldown - dt);
            }

            if (attackCooldown <= 0f)
            {
                if (TryCastChainLightning() != null)
                {
                    attackCooldown = Mathf.Max(0.1f, config.attackInterval);
                }
            }
        }

        /// <summary>
        /// Fires a Chain Lightning strike at the highest-priority valid non-invulnerable target in range,
        /// chaining to secondary enemies, handling non-recursive Storm Mark detonations, and building Overload energy.
        /// </summary>
        public EnemyBase TryCastChainLightning()
        {
            if (!isInitialized) return null;

            EnemyBase primary = FindPrimaryTargetInRange();
            if (primary == null) return null;

            PruneDeadMarks();

            List<EnemyBase> hitTargets = new List<EnemyBase>(1 + Mathf.Max(1, config.chainTargetsCount));
            hitTargets.Add(primary);

            // Build chain hops (strictly skipping invulnerable/dead/already-hit enemies)
            Vector3 lastPos = primary.transform.position;
            float chainRadiusSqr = config.chainSearchRadius * config.chainSearchRadius;
            int maxChains = Mathf.Max(0, config.chainTargetsCount);

            for (int hop = 0; hop < maxChains; hop++)
            {
                EnemyBase next = FindNearestUnvisitedEnemy(lastPos, chainRadiusSqr, hitTargets);
                if (next == null) break;
                hitTargets.Add(next);
                lastPos = next.transform.position;
            }

            // Show placeholder lightning arc visual
            ShowLightningArcVisual(hitTargets);

            Vector3 primaryPos = primary.transform.position;
            float primaryDmg = Mathf.Max(0.1f, config.primaryLightningDamage);
            float chainDmg = Mathf.Max(0.1f, primaryDmg * Mathf.Clamp(config.chainDamageMultiplier, 0.1f, 1f));

            // Apply lightning hits + Storm Mark (strictly non-recursive)
            for (int i = 0; i < hitTargets.Count; i++)
            {
                EnemyBase target = hitTargets[i];
                if (target == null || !target.IsAlive || target.IsInvulnerable) continue;

                Vector3 targetPos = target.transform.position;
                bool wasMarked = IsStormMarkUnlocked && markedEnemies.Contains(target);

                target.TakeDamage(i == 0 ? primaryDmg : chainDmg);

                if (wasMarked)
                {
                    // Remove mark and detonate non-recursively (NEVER detonates or applies other marks!)
                    markedEnemies.Remove(target);
                    DetonateStormMarkNonRecursive(targetPos);
                }
                else if (IsStormMarkUnlocked && target.IsAlive)
                {
                    markedEnemies.Add(target);
                }
            }

            totalLightningCasts++;
            lastChainHitCount = hitTargets.Count;
            OnChainLightningCast?.Invoke(this, primary, hitTargets.Count);

            // Overload / Overload+ energy buildup & discharge
            if (IsOverloadUnlocked)
            {
                overloadEnergy++;
                if (overloadEnergy >= ActiveOverloadAttacksRequired)
                {
                    overloadEnergy = 0;
                    DischargeOverloadBurst(primaryPos);
                }
            }

            return primary;
        }

        private void DetonateStormMarkNonRecursive(Vector3 center)
        {
            float dmg = ActiveStormMarkDamage;
            float r = ActiveStormMarkAoERadius;
            float rSqr = r * r;

            List<EnemyBase> victims = CollectLivingTargetableEnemiesInRadius(center, rSqr);
            int hits = 0;
            for (int i = 0; i < victims.Count; i++)
            {
                if (victims[i] != null && victims[i].IsAlive)
                {
                    // Pure AoE damage — intentionally does NOT touch markedEnemies (zero recursion!)
                    victims[i].TakeDamage(dmg);
                    hits++;
                }
            }

            stormMarkDetonationCount++;
            lastStormMarkAoEHitCount = hits;
            OnStormMarkDetonated?.Invoke(this, center, hits);
        }

        private void DischargeOverloadBurst(Vector3 center)
        {
            float dmg = Mathf.Max(0.1f, config.overloadBurstDamage);
            float r = Mathf.Max(0.5f, config.overloadBurstRadius);
            float rSqr = r * r;

            if (overloadBurstVisual != null)
            {
                overloadBurstVisual.gameObject.SetActive(true);
                overloadBurstVisual.position = new Vector3(center.x, 0.10f, center.z);
                float d = r * 2f;
                overloadBurstVisual.localScale = new Vector3(d, 0.10f, d);
                visualTimer = Mathf.Max(visualTimer, 0.25f);
            }

            List<EnemyBase> victims = CollectLivingTargetableEnemiesInRadius(center, rSqr);
            int hits = 0;
            for (int i = 0; i < victims.Count; i++)
            {
                if (victims[i] != null && victims[i].IsAlive)
                {
                    victims[i].TakeDamage(dmg);
                    hits++;
                }
            }

            overloadDischargeCount++;
            lastOverloadHitCount = hits;
            OnOverloadDischarged?.Invoke(this, center, hits);
        }

        private EnemyBase FindPrimaryTargetInRange()
        {
            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            if (all == null || all.Count == 0) return null;

            float effectiveRange = EffectiveAttackRange;
            float rangeSqr = effectiveRange * effectiveRange;
            Vector3 myPos = transform.position;
            EnemyBase best = null;
            float bestRemaining = float.PositiveInfinity;

            for (int i = 0; i < all.Count; i++)
            {
                EnemyBase e = all[i];
                if (e == null || !e.IsAlive || e.IsInvulnerable) continue;
                Vector3 diff = e.transform.position - myPos;
                if (diff.x * diff.x + diff.z * diff.z > rangeSqr) continue;

                float rem = e.RemainingDistanceToBase;
                if (best == null || rem < bestRemaining)
                {
                    best = e;
                    bestRemaining = rem;
                }
            }

            return best;
        }

        private static EnemyBase FindNearestUnvisitedEnemy(Vector3 fromPos, float radiusSqr, List<EnemyBase> visited)
        {
            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            if (all == null || all.Count == 0) return null;

            EnemyBase best = null;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < all.Count; i++)
            {
                EnemyBase e = all[i];
                if (e == null || !e.IsAlive || e.IsInvulnerable || visited.Contains(e)) continue;
                Vector3 diff = e.transform.position - fromPos;
                float dSqr = diff.x * diff.x + diff.z * diff.z;
                if (dSqr <= radiusSqr && dSqr < bestDistSqr)
                {
                    bestDistSqr = dSqr;
                    best = e;
                }
            }

            return best;
        }

        private static List<EnemyBase> CollectLivingTargetableEnemiesInRadius(Vector3 center, float radiusSqr)
        {
            List<EnemyBase> result = new List<EnemyBase>();
            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            if (all == null) return result;

            for (int i = 0; i < all.Count; i++)
            {
                EnemyBase e = all[i];
                if (e == null || !e.IsAlive || e.IsInvulnerable) continue;
                Vector3 diff = e.transform.position - center;
                if (diff.x * diff.x + diff.z * diff.z <= radiusSqr)
                {
                    result.Add(e);
                }
            }
            return result;
        }

        private void PruneDeadMarks()
        {
            if (markedEnemies.Count == 0) return;
            markedEnemies.RemoveWhere(e => e == null || !e.IsAlive);
        }

        private void ShowLightningArcVisual(List<EnemyBase> chain)
        {
            if (lightningArcVisual == null || chain == null || chain.Count == 0) return;

            Vector3 start = arcOriginPoint != null ? arcOriginPoint.position : transform.position + Vector3.up * 2.0f;
            lightningArcVisual.positionCount = 1 + chain.Count;
            lightningArcVisual.SetPosition(0, start);
            for (int i = 0; i < chain.Count; i++)
            {
                lightningArcVisual.SetPosition(i + 1, chain[i].transform.position + Vector3.up * 0.6f);
            }
            lightningArcVisual.enabled = true;
            visualTimer = Mathf.Max(visualTimer, 0.18f);
        }
    }
}
