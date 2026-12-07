using System;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Progression;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Placed tower identity, occupied-cell reference, and modular upgrade/skill progression controller.
    /// Integrates safely with CoinWallet (atomic TrySpendCoins, zero charge on failure) and delegates
    /// upgraded combat/garrison parameters to TowerCombatController or BarrackTower.
    /// </summary>
    public class TowerBase : MonoBehaviour
    {
        [Header("Runtime Placement Identity")]
        [SerializeField] private TowerDefinition definition;
        [SerializeField] private Vector2Int occupiedCoordinate;
        [SerializeField] private bool hasOccupiedCell;

        [Header("Runtime Upgrade State (Read-Only)")]
        [SerializeField] private int currentLevel = 1;
        [SerializeField] private bool isCannonBlastUnlocked;
        [SerializeField] private bool isCannonBlastUpgraded;
        [SerializeField] private bool isArcherSkillUnlocked;
        [SerializeField] private bool isArcherSkillUpgraded;
        [SerializeField] private int totalCoinsInvested;

        public TowerDefinition Definition => definition;
        public Vector2Int OccupiedCoordinate => occupiedCoordinate;
        public bool HasOccupiedCell => hasOccupiedCell;
        public int CurrentLevel => currentLevel;
        public int MaxLevel => definition != null ? definition.MaxLevel : currentLevel;
        public bool IsMaxLevel => definition == null || currentLevel >= definition.MaxLevel;
        public bool IsCannonBlastUnlocked => isCannonBlastUnlocked;
        public bool IsCannonBlastUpgraded => isCannonBlastUpgraded;
        public bool IsArcherSkillUnlocked => isArcherSkillUnlocked;
        public bool IsArcherSkillUpgraded => isArcherSkillUpgraded;
        public int TotalCoinsInvested => totalCoinsInvested;
        public int ActiveGearMasteryTier => definition != null ? GearProgressionService.GetTowerMasteryTier(definition.TowerId) : 0;
        public bool IsSkillMasteryUnlocked(int requiredSkillTier) =>
            definition == null || GearProgressionService.IsTowerSkillMasteryUnlocked(definition.TowerId, requiredSkillTier);

        public event Action<TowerBase, int> OnTowerUpgraded;
        public event Action<TowerBase, string> OnTowerSkillUpgraded;

        public void Initialize(TowerDefinition towerDefinition, Vector2Int cellCoordinate)
        {
            definition = towerDefinition;
            occupiedCoordinate = cellCoordinate;
            hasOccupiedCell = true;

            currentLevel = towerDefinition != null ? towerDefinition.TowerLevel : 1;
            totalCoinsInvested = towerDefinition != null ? towerDefinition.PurchaseCost : 0;
            isCannonBlastUnlocked = false;
            isCannonBlastUpgraded = false;
            isArcherSkillUnlocked = false;
            isArcherSkillUpgraded = false;

            TowerCombatController combat = GetComponent<TowerCombatController>();
            if (combat != null && towerDefinition != null)
            {
                combat.ApplyDefinition(towerDefinition);
                combat.ConfigureCannonBlast(0f, 0f);
                combat.ConfigureArcherSkill(ArcherSkillMode.None, 0, 0f, 0f, 0f);
                combat.ConfigureProjectileSlow(0f, 0f);
            }

            SandbinderTowerController sandbinder = GetComponent<SandbinderTowerController>();
            if (sandbinder != null && towerDefinition != null && towerDefinition.IsSandbinderTower)
            {
                sandbinder.InitializeFromPlacement(towerDefinition);
            }

            StormcallerTowerController stormcaller = GetComponent<StormcallerTowerController>();
            if (stormcaller != null && towerDefinition != null && towerDefinition.IsStormcallerTower)
            {
                stormcaller.InitializeFromPlacement(towerDefinition);
            }

            SoulSiphonTowerController soulSiphon = GetComponent<SoulSiphonTowerController>();
            if (soulSiphon != null && towerDefinition != null && towerDefinition.IsSoulSiphonTower)
            {
                soulSiphon.InitializeFromPlacement(towerDefinition);
            }

            CrystalBeaconController beacon = GetComponent<CrystalBeaconController>();
            if (beacon != null && towerDefinition != null && towerDefinition.IsCrystalBeaconTower)
            {
                beacon.InitializeFromPlacement(towerDefinition);
            }
        }

        /// <summary>
        /// Checks whether this tower can advance to its next upgrade tier (without spending Coins).
        /// </summary>
        public bool CanUpgrade(
            out TowerUpgradeTier nextTier,
            out TowerUpgradeFailureReason reason,
            CoinWallet wallet = null)
        {
            nextTier = default;

            if (definition == null)
            {
                reason = TowerUpgradeFailureReason.MissingDefinition;
                return false;
            }

            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded)
            {
                reason = TowerUpgradeFailureReason.LevelEnded;
                return false;
            }

            BarrackTower barrack = GetComponent<BarrackTower>();
            if (barrack != null && !barrack.IsAlive)
            {
                reason = TowerUpgradeFailureReason.TowerDestroyed;
                return false;
            }

            SandguardBastionTower sandguard = GetComponent<SandguardBastionTower>();
            if (sandguard != null && !sandguard.IsAlive)
            {
                reason = TowerUpgradeFailureReason.TowerDestroyed;
                return false;
            }

            CrystalDrillTower drill = GetComponent<CrystalDrillTower>();
            if (drill != null && !drill.IsAlive)
            {
                reason = TowerUpgradeFailureReason.TowerDestroyed;
                return false;
            }

            if (currentLevel >= definition.MaxLevel)
            {
                reason = TowerUpgradeFailureReason.MaxLevelReached;
                return false;
            }

            if (!definition.TryGetUpgradeTierForLevel(currentLevel + 1, out nextTier))
            {
                reason = TowerUpgradeFailureReason.InvalidUpgradeTier;
                return false;
            }

            CoinWallet activeWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (nextTier.upgradeCost > 0)
            {
                if (activeWallet == null)
                {
                    reason = TowerUpgradeFailureReason.MissingCoinWallet;
                    return false;
                }

                if (!activeWallet.CanAfford(nextTier.upgradeCost))
                {
                    reason = TowerUpgradeFailureReason.InsufficientCoins;
                    return false;
                }
            }

            reason = TowerUpgradeFailureReason.None;
            return true;
        }

        /// <summary>
        /// Atomically upgrades this tower to the next configured tier using CoinWallet.TrySpendCoins.
        /// Guarantees zero Coin charge if validation or spending fails.
        /// </summary>
        public bool TryUpgrade(out TowerUpgradeFailureReason reason, CoinWallet wallet = null)
        {
            if (!CanUpgrade(out TowerUpgradeTier nextTier, out reason, wallet))
            {
                return false;
            }

            CoinWallet activeWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (nextTier.upgradeCost > 0)
            {
                string spendReason = $"Upgrade {definition.DisplayName} to Lv{nextTier.targetLevel}";
                if (!activeWallet.TrySpendCoins(nextTier.upgradeCost, spendReason))
                {
                    reason = TowerUpgradeFailureReason.InsufficientCoins;
                    return false;
                }
                totalCoinsInvested += nextTier.upgradeCost;
            }

            currentLevel = nextTier.targetLevel;

            if (nextTier.unlocksCannonBlast || (definition.CannonBlastConfig.enabledOnTower && currentLevel >= definition.CannonBlastConfig.unlockLevel))
            {
                if (definition.CannonBlastConfig.enabledOnTower)
                {
                    isCannonBlastUnlocked = true;
                }
            }

            if (nextTier.unlocksArcherEnhancement || (definition.ArcherEnhancementConfig.enabledOnTower && currentLevel >= definition.ArcherEnhancementConfig.unlockLevel))
            {
                if (definition.ArcherEnhancementConfig.enabledOnTower && definition.ArcherEnhancementConfig.skillMode != ArcherSkillMode.None)
                {
                    isArcherSkillUnlocked = true;
                }
            }

            ApplyCurrentLevelStatsToComponents();
            OnTowerUpgraded?.Invoke(this, currentLevel);
            reason = TowerUpgradeFailureReason.None;
            return true;
        }

        /// <summary>
        /// Upgrades Cannon Blast AoE from its initial multiplier (default 50%) to its upgraded multiplier (default 100%).
        /// Requires Cannon Blast to be unlocked (Lv3+) and sufficient Coins in CoinWallet.
        /// </summary>
        public bool TryUpgradeCannonBlastSkill(out TowerUpgradeFailureReason reason, CoinWallet wallet = null)
        {
            if (definition == null)
            {
                reason = TowerUpgradeFailureReason.MissingDefinition;
                return false;
            }

            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded)
            {
                reason = TowerUpgradeFailureReason.LevelEnded;
                return false;
            }

            CannonBlastSkillConfig cfg = definition.CannonBlastConfig;
            if (!cfg.enabledOnTower)
            {
                reason = TowerUpgradeFailureReason.SkillNotConfigured;
                return false;
            }

            if (!isCannonBlastUnlocked || currentLevel < cfg.unlockLevel || !IsSkillMasteryUnlocked(1))
            {
                reason = TowerUpgradeFailureReason.SkillLockedByLevel;
                return false;
            }

            if (isCannonBlastUpgraded)
            {
                reason = TowerUpgradeFailureReason.AlreadyUnlocked;
                return false;
            }

            CoinWallet activeWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (cfg.skillUpgradeCost > 0)
            {
                if (activeWallet == null)
                {
                    reason = TowerUpgradeFailureReason.MissingCoinWallet;
                    return false;
                }

                if (!activeWallet.TrySpendCoins(cfg.skillUpgradeCost, $"Upgrade Cannon Blast ({definition.DisplayName})"))
                {
                    reason = TowerUpgradeFailureReason.InsufficientCoins;
                    return false;
                }
                totalCoinsInvested += cfg.skillUpgradeCost;
            }

            isCannonBlastUpgraded = true;
            ApplyCurrentLevelStatsToComponents();
            OnTowerSkillUpgraded?.Invoke(this, "CannonBlast");
            reason = TowerUpgradeFailureReason.None;
            return true;
        }

        /// <summary>
        /// Upgrades the configured provisional Archer enhancement skill once unlocked (Lv3+).
        /// </summary>
        public bool TryUpgradeArcherSkill(out TowerUpgradeFailureReason reason, CoinWallet wallet = null)
        {
            if (definition == null)
            {
                reason = TowerUpgradeFailureReason.MissingDefinition;
                return false;
            }

            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded)
            {
                reason = TowerUpgradeFailureReason.LevelEnded;
                return false;
            }

            ArcherEnhancementConfig cfg = definition.ArcherEnhancementConfig;
            if (!cfg.enabledOnTower || cfg.skillMode == ArcherSkillMode.None)
            {
                reason = TowerUpgradeFailureReason.SkillNotConfigured;
                return false;
            }

            if (!isArcherSkillUnlocked || currentLevel < cfg.unlockLevel || !IsSkillMasteryUnlocked(1))
            {
                reason = TowerUpgradeFailureReason.SkillLockedByLevel;
                return false;
            }

            if (isArcherSkillUpgraded)
            {
                reason = TowerUpgradeFailureReason.AlreadyUnlocked;
                return false;
            }

            CoinWallet activeWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (cfg.skillUpgradeCost > 0)
            {
                if (activeWallet == null)
                {
                    reason = TowerUpgradeFailureReason.MissingCoinWallet;
                    return false;
                }

                if (!activeWallet.TrySpendCoins(cfg.skillUpgradeCost, $"Upgrade Archer Skill ({cfg.skillMode})"))
                {
                    reason = TowerUpgradeFailureReason.InsufficientCoins;
                    return false;
                }
                totalCoinsInvested += cfg.skillUpgradeCost;
            }

            isArcherSkillUpgraded = true;
            ApplyCurrentLevelStatsToComponents();
            OnTowerSkillUpgraded?.Invoke(this, cfg.skillMode.ToString());
            reason = TowerUpgradeFailureReason.None;
            return true;
        }

        private void ApplyCurrentLevelStatsToComponents()
        {
            if (definition == null) return;

            if (definition.IsBarrackTower)
            {
                BarrackTower barrack = GetComponent<BarrackTower>();
                if (barrack != null)
                {
                    BarrackConfig upgradedBarrack = definition.GetCumulativeBarrackConfig(currentLevel);
                    barrack.ApplyUpgradeConfig(upgradedBarrack, currentLevel);
                }
                return;
            }

            if (definition.IsSandguardBastionTower)
            {
                SandguardBastionTower sandguard = GetComponent<SandguardBastionTower>();
                if (sandguard != null)
                {
                    SandguardBastionConfig upgradedSandguard = definition.GetCumulativeSandguardConfig(currentLevel);
                    sandguard.ApplyUpgradeConfig(upgradedSandguard, currentLevel);
                }
                return;
            }

            if (definition.IsCrystalDrillTower)
            {
                CrystalDrillTower drill = GetComponent<CrystalDrillTower>();
                if (drill != null)
                {
                    CrystalDrillConfig upgradedDrill = definition.GetCumulativeCrystalDrillConfig(currentLevel);
                    drill.ApplyUpgradeConfig(upgradedDrill, currentLevel);
                }
                return;
            }

            TowerCombatController combat = GetComponent<TowerCombatController>();
            if (combat != null)
            {
                definition.GetCumulativeRangedStats(currentLevel, out float dmg, out float interval, out float range);
                combat.ConfigureCombatStats(range, interval, dmg, definition.TargetingPriority);

                CannonBlastSkillConfig blast = definition.CannonBlastConfig;
                if (isCannonBlastUnlocked && blast.enabledOnTower)
                {
                    float aoeMult = isCannonBlastUpgraded
                        ? blast.upgradedAoEDamageMultiplier
                        : blast.initialAoEDamageMultiplier;
                    combat.ConfigureCannonBlast(blast.blastRadius, aoeMult);
                }
                else
                {
                    combat.ConfigureCannonBlast(0f, 0f);
                }

                ArcherEnhancementConfig archer = definition.ArcherEnhancementConfig;
                if (isArcherSkillUnlocked && archer.enabledOnTower && archer.skillMode != ArcherSkillMode.None)
                {
                    int extraTargets = isArcherSkillUpgraded ? archer.upgradedExtraTargets : archer.baseExtraTargets;
                    float secMult = isArcherSkillUpgraded ? archer.upgradedSecondaryDamageMultiplier : archer.baseSecondaryDamageMultiplier;
                    float bonusDmg = isArcherSkillUpgraded ? archer.upgradedBonusDamage : archer.baseBonusDamage;
                    combat.ConfigureArcherSkill(archer.skillMode, extraTargets, secMult, archer.secondarySearchRadius, bonusDmg);
                }
                else
                {
                    combat.ConfigureArcherSkill(ArcherSkillMode.None, 0, 0f, 0f, 0f);
                }
            }

            if (definition.IsSandbinderTower)
            {
                SandbinderTowerController sandbinder = GetComponent<SandbinderTowerController>();
                if (sandbinder != null)
                {
                    SandbinderConfig upgradedSandbinder = definition.GetCumulativeSandbinderConfig(currentLevel);
                    sandbinder.ApplyUpgradeConfig(upgradedSandbinder, currentLevel);
                }
            }

            if (definition.IsStormcallerTower)
            {
                StormcallerTowerController stormcaller = GetComponent<StormcallerTowerController>();
                if (stormcaller != null)
                {
                    StormcallerConfig upgradedStormcaller = definition.GetCumulativeStormcallerConfig(currentLevel);
                    stormcaller.ApplyUpgradeConfig(upgradedStormcaller, currentLevel);
                }
            }

            if (definition.IsSoulSiphonTower)
            {
                SoulSiphonTowerController soulSiphon = GetComponent<SoulSiphonTowerController>();
                if (soulSiphon != null)
                {
                    SoulSiphonConfig upgradedSoulSiphon = definition.GetCumulativeSoulSiphonConfig(currentLevel);
                    soulSiphon.ApplyUpgradeConfig(upgradedSoulSiphon, currentLevel);
                }
            }

            if (definition.IsCrystalBeaconTower)
            {
                CrystalBeaconController beacon = GetComponent<CrystalBeaconController>();
                if (beacon != null)
                {
                    CrystalBeaconConfig upgradedBeacon = definition.GetCumulativeCrystalBeaconConfig(currentLevel);
                    beacon.ApplyUpgradeConfig(upgradedBeacon, currentLevel);
                }
            }
        }
    }
}
