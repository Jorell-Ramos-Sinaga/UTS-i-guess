using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Act III (The Shattered Realm / Ice) Side Support Tower: Crystal Beacon.
    /// - Crystal Resonance (Lv1+): grants attack range bonus to nearby Side towers (never buffs itself).
    /// - Harmonic Field (Lv2+) & Harmonic Field+ (Lv4+): grants attack speed bonus to nearby Side towers (never buffs itself).
    /// - Prismatic Surge (Lv3+) & Prismatic Surge+ (Lv5+): periodically grants temporary damage buff to nearby Side towers
    ///   (never buffs itself); Lv5 extends duration and shortens cooldown.
    /// - Non-Stacking Rule: identical buff types from multiple Beacons do not stack — TowerCombatController
    ///   strictly keeps the strongest active bonus of each buff type.
    /// </summary>
    public class CrystalBeaconController : SideTowerBehaviorBase
    {
        [Header("Configured Stats (Populated from TowerDefinition — Provisional / TBD)")]
        [SerializeField] private CrystalBeaconConfig config = CrystalBeaconConfig.CreateProvisionalDefaults();

        [Header("Placeholder Aura Visual")]
        [SerializeField] private Transform auraRingVisual;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private int currentLevel = 1;

        private TowerBase towerBase;
        private bool isInitialized;
        private float auraRefreshTimer;
        private float prismaticCooldownTimer;
        private int lastAuraBuffedCount;
        private int prismaticSurgeCastCount;
        private int lastPrismaticBuffedCount;
        private float globalRangeMultiplier = 1f;

        public CrystalBeaconConfig Config => config;
        public override int CurrentLevel => currentLevel;
        public override bool IsInitialized => isInitialized;
        public float GlobalRangeMultiplier => globalRangeMultiplier;
        public int LastAuraBuffedCount => lastAuraBuffedCount;
        public int PrismaticSurgeCastCount => prismaticSurgeCastCount;
        public int LastPrismaticBuffedCount => lastPrismaticBuffedCount;

        public bool IsHarmonicFieldUnlocked => currentLevel >= config.harmonicFieldUnlockLevel;
        public bool IsHarmonicFieldPlusUnlocked => currentLevel >= config.harmonicFieldPlusUnlockLevel;
        public bool IsPrismaticSurgeUnlocked => currentLevel >= config.prismaticSurgeUnlockLevel;
        public bool IsPrismaticSurgePlusUnlocked => currentLevel >= config.prismaticSurgePlusUnlockLevel;

        public float ActiveAuraRadius => Mathf.Max(1f, config.auraRadius) * globalRangeMultiplier;
        public float ActiveRangeBonusUnits => Mathf.Max(0.1f, config.rangeBonusUnits);

        public float ActiveAttackSpeedMultiplier
        {
            get
            {
                if (!IsHarmonicFieldUnlocked) return 1f;
                return IsHarmonicFieldPlusUnlocked
                    ? Mathf.Max(1.05f, config.harmonicPlusSpeedMultiplier)
                    : Mathf.Max(1.05f, config.harmonicBaseSpeedMultiplier);
            }
        }

        public float ActivePrismaticDuration =>
            IsPrismaticSurgePlusUnlocked
                ? Mathf.Max(0.5f, config.prismaticPlusDuration)
                : Mathf.Max(0.5f, config.prismaticBaseDuration);

        public float ActivePrismaticCooldown =>
            IsPrismaticSurgePlusUnlocked
                ? Mathf.Max(1f, config.prismaticPlusCooldown)
                : Mathf.Max(1f, config.prismaticBaseCooldown);

        public event Action<CrystalBeaconController, int, float> OnPrismaticSurgeTriggered;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
        }

        public void InitializeFromPlacement(TowerDefinition definition)
        {
            if (towerBase == null) towerBase = GetComponent<TowerBase>();

            if (definition != null && definition.IsCrystalBeaconTower)
            {
                config = definition.CrystalBeaconSettings;
                currentLevel = definition.TowerLevel;
            }
            else
            {
                currentLevel = 1;
            }

            isInitialized = true;
            globalRangeMultiplier = GearProgressionService.GetGlobalRangeMultiplier();
            auraRefreshTimer = 0f;
            prismaticCooldownTimer = 0f;
            lastAuraBuffedCount = 0;
            prismaticSurgeCastCount = 0;
            lastPrismaticBuffedCount = 0;

            UpdateAuraVisualScale();
            PulseResonanceAndHarmonicAura();
        }

        public void ApplyUpgradeConfig(CrystalBeaconConfig upgradedConfig, int newLevel)
        {
            config = upgradedConfig;
            currentLevel = Mathf.Max(1, newLevel);
            UpdateAuraVisualScale();
            PulseResonanceAndHarmonicAura();
        }

        private void Update()
        {
            if (!isInitialized) return;
            if (towerBase != null && !towerBase.HasOccupiedCell) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            // 1. Crystal Resonance (Range) + Harmonic Field (Attack Speed) continuous aura refresh
            auraRefreshTimer += dt;
            float refreshInt = Mathf.Max(0.1f, config.auraRefreshInterval);
            if (auraRefreshTimer >= refreshInt)
            {
                auraRefreshTimer -= refreshInt;
                PulseResonanceAndHarmonicAura();
            }

            // 2. Prismatic Surge / Prismatic Surge+ periodic temporary damage buff (Lv3+)
            if (IsPrismaticSurgeUnlocked)
            {
                prismaticCooldownTimer += dt;
                float cd = ActivePrismaticCooldown;
                if (prismaticCooldownTimer >= cd)
                {
                    if (TryTriggerPrismaticSurge() > 0)
                    {
                        prismaticCooldownTimer = 0f;
                    }
                    else
                    {
                        prismaticCooldownTimer = cd;
                    }
                }
            }
        }

        /// <summary>
        /// Applies non-stacking Crystal Resonance (Range) and Harmonic Field (Attack Speed, Lv2+)
        /// to all eligible nearby Side towers within ActiveAuraRadius (never buffs itself).
        /// </summary>
        public int PulseResonanceAndHarmonicAura()
        {
            if (!isInitialized) return 0;

            List<TowerCombatController> targets = FindEligibleNearbySideTowers();
            float dur = Mathf.Max(0.2f, config.auraBuffDuration);
            float rangeBonus = ActiveRangeBonusUnits;
            float speedMult = ActiveAttackSpeedMultiplier;

            for (int i = 0; i < targets.Count; i++)
            {
                targets[i].ApplyTemporaryRangeBuff(rangeBonus, dur);
                if (IsHarmonicFieldUnlocked && speedMult > 1.0001f)
                {
                    targets[i].ApplyTemporaryAttackSpeedBuff(speedMult, dur);
                }
            }

            lastAuraBuffedCount = targets.Count;
            return targets.Count;
        }

        /// <summary>
        /// Triggers Prismatic Surge / Prismatic Surge+ (Lv3+) temporary damage buff on all
        /// eligible nearby Side towers within ActiveAuraRadius (never buffs itself; non-stacking).
        /// </summary>
        public int TryTriggerPrismaticSurge()
        {
            if (!isInitialized || !IsPrismaticSurgeUnlocked) return 0;

            List<TowerCombatController> targets = FindEligibleNearbySideTowers();
            if (targets.Count == 0) return 0;

            float dmgMult = Mathf.Max(1.05f, config.prismaticDamageMultiplier);
            float dur = ActivePrismaticDuration;

            for (int i = 0; i < targets.Count; i++)
            {
                targets[i].ApplyTemporaryDamageBuff(dmgMult, dur);
            }

            prismaticSurgeCastCount++;
            lastPrismaticBuffedCount = targets.Count;
            OnPrismaticSurgeTriggered?.Invoke(this, targets.Count, dmgMult);
            return targets.Count;
        }

        private List<TowerCombatController> FindEligibleNearbySideTowers()
        {
            List<TowerCombatController> result = new List<TowerCombatController>();
            float r = ActiveAuraRadius;
            float rSqr = r * r;
            Vector3 myPos = transform.position;

            TowerBase[] all = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                TowerBase tb = all[i];
                // Never buff self, unplaced previews, non-Side towers, or other Crystal Beacons
                if (tb == null || !tb.HasOccupiedCell || ReferenceEquals(tb, towerBase)) continue;
                if (tb.Definition == null || tb.Definition.PlacementSurface != TowerPlacementSurface.BuildableGround) continue;
                if (tb.Definition.IsCrystalBeaconTower) continue;

                TowerCombatController cc = tb.GetComponent<TowerCombatController>();
                if (cc == null) continue;

                Vector3 diff = tb.transform.position - myPos;
                if (diff.x * diff.x + diff.z * diff.z <= rSqr)
                {
                    result.Add(cc);
                }
            }

            return result;
        }

        private void UpdateAuraVisualScale()
        {
            if (auraRingVisual == null) return;
            float d = ActiveAuraRadius * 2f;
            auraRingVisual.localScale = new Vector3(d, 0.05f, d);
        }
    }
}
