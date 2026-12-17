using System;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Map;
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
        [SerializeField] private int skillTierPurchased = 0;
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
            skillTierPurchased = 0;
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

        public int SkillTierPurchased => skillTierPurchased;

        public readonly struct TowerStatUpgradeChoice
        {
            public string Title { get; }
            public string Description { get; }
            public string IconKey { get; }
            public int Cost { get; }
            public int ChoiceKind { get; } // 0=Range/HP, 1=Damage/SpawnCD, 2=AttackSpeed/SoldierDmg

            public TowerStatUpgradeChoice(string title, string description, string iconKey, int cost, int choiceKind)
            {
                Title = title;
                Description = description;
                IconKey = iconKey;
                Cost = cost;
                ChoiceKind = choiceKind;
            }
        }

        /// <summary>
        /// Returns 3 tailored in-level stat upgrade choices for this tower (used by the 3-Choice Upgrade Popup).
        /// </summary>
        public TowerStatUpgradeChoice[] GetThreeStatUpgradeChoices()
        {
            int tier = Mathf.Max(0, currentLevel - 1);
            bool isBarrack = definition != null && definition.IsBarrackTower;
            if (isBarrack)
            {
                return new[]
                {
                    new TowerStatUpgradeChoice("Fortify Barrack", "+30 Building HP & +10 Soldier HP", "icon_defense_hp", 45 + tier * 15, 0),
                    new TowerStatUpgradeChoice("Rapid Training", "-18% Soldier Spawn Cooldown", "icon_duration", 50 + tier * 18, 1),
                    new TowerStatUpgradeChoice("Sharpened Blades", "+2.5 Soldier Melee Damage", "icon_damage", 55 + tier * 20, 2)
                };
            }

            TowerCombatController combat = GetComponent<TowerCombatController>();
            float curDmg = combat != null ? combat.AttackDamage : (definition != null ? definition.AttackDamage : 5f);
            float dmgBoost = Mathf.Max(2f, Mathf.Round(curDmg * 0.28f));

            return new[]
            {
                new TowerStatUpgradeChoice("Extended Range", "+1.2 Attack Range", "icon_range", 45 + tier * 15, 0),
                new TowerStatUpgradeChoice("Heavy Impact", $"+{dmgBoost:0.#} Attack Damage", "icon_damage", 55 + tier * 20, 1),
                new TowerStatUpgradeChoice("Swift Volley", "+18% Attack Speed", "icon_attack_speed", 50 + tier * 18, 2)
            };
        }

        /// <summary>
        /// Purchases one of the 3 stat upgrade choices, spends Coins atomically, increments tower level,
        /// and applies the stat bonus immediately to the live tower.
        /// </summary>
        public bool TryPurchaseStatUpgradeChoice(int choiceIndex, CoinWallet wallet = null)
        {
            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded) return false;
            var choices = GetThreeStatUpgradeChoices();
            if (choiceIndex < 0 || choiceIndex >= choices.Length) return false;

            TowerStatUpgradeChoice choice = choices[choiceIndex];
            CoinWallet targetWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (targetWallet == null || !targetWallet.TrySpendCoins(choice.Cost, $"Upgrade {name}: {choice.Title}"))
            {
                return false;
            }

            totalCoinsInvested += choice.Cost;
            currentLevel++;

            bool isBarrack = definition != null && definition.IsBarrackTower;
            if (isBarrack)
            {
                BarrackTower barrack = GetComponent<BarrackTower>();
                if (barrack != null && definition != null)
                {
                    BarrackConfig cfg = definition.GetCumulativeBarrackConfig(currentLevel);
                    if (choice.ChoiceKind == 0)
                    {
                        cfg.barrackMaxHp += 30f;
                        cfg.soldierMaxHp += 10f;
                    }
                    else if (choice.ChoiceKind == 1)
                    {
                        cfg.soldierRegenInterval = Mathf.Max(2f, cfg.soldierRegenInterval * 0.82f);
                    }
                    else
                    {
                        cfg.soldierMeleeDamage += 2.5f;
                    }
                    barrack.ApplyUpgradeConfig(cfg, currentLevel);
                }
            }
            else
            {
                TowerCombatController combat = GetComponent<TowerCombatController>();
                if (combat != null)
                {
                    if (choice.ChoiceKind == 0)
                    {
                        combat.ApplyStatUpgradeDelta(1.2f, 0f, 1f);
                    }
                    else if (choice.ChoiceKind == 1)
                    {
                        float dmgBoost = Mathf.Max(2f, Mathf.Round(combat.AttackDamage * 0.28f));
                        combat.ApplyStatUpgradeDelta(0f, dmgBoost, 1f);
                    }
                    else
                    {
                        combat.ApplyStatUpgradeDelta(0f, 0f, 0.84f);
                    }
                }
            }

            OnTowerUpgraded?.Invoke(this, currentLevel);
            return true;
        }

        /// <summary>
        /// Evaluates Unlock Skill -> Upgrade Skill gating using BOTH in-level tower level AND Gear permanent mastery.
        /// </summary>
        public void GetSkillGateState(
            out string buttonTitle,
            out string lockReason,
            out int cost,
            out bool canPurchase,
            out bool isSkillUnlocked,
            out bool isSkillMaxed)
        {
            isSkillUnlocked = skillTierPurchased >= 1;
            isSkillMaxed = skillTierPurchased >= 2;
            lockReason = string.Empty;

            if (isSkillMaxed)
            {
                buttonTitle = "SKILL MAXED";
                cost = 0;
                canPurchase = false;
                return;
            }

            int nextSkillTier = skillTierPurchased + 1; // 1 = Unlock Skill, 2 = Upgrade Skill
            int requiredLevel = nextSkillTier == 1 ? 2 : 3;
            buttonTitle = nextSkillTier == 1 ? "UNLOCK SKILL" : "UPGRADE SKILL";
            cost = nextSkillTier == 1 ? 80 : 120;

            if (currentLevel < requiredLevel)
            {
                lockReason = $"LOCKED (Requires Tower Lv.{requiredLevel})";
                canPurchase = false;
                return;
            }

            int activeGearTier = definition != null ? GearProgressionService.GetTowerMasteryTier(definition.TowerId) : nextSkillTier;
            if (activeGearTier < nextSkillTier)
            {
                lockReason = $"LOCKED (Requires Gear Mastery Tier {nextSkillTier})";
                canPurchase = false;
                return;
            }

            canPurchase = true;
        }

        /// <summary>
        /// Purchases Unlock Skill (Tier 1) or Upgrade Skill (Tier 2) when both Level and Gear Mastery gates are satisfied.
        /// </summary>
        public bool TryPurchaseTowerSkill(CoinWallet wallet = null)
        {
            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded) return false;
            GetSkillGateState(out string title, out _, out int cost, out bool canPurchase, out _, out _);
            if (!canPurchase) return false;

            CoinWallet targetWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (targetWallet == null || !targetWallet.TrySpendCoins(cost, $"{title} on {name}"))
            {
                return false;
            }

            totalCoinsInvested += cost;
            skillTierPurchased++;

            // Activate tower skill combat effects cleanly
            TowerCombatController combat = GetComponent<TowerCombatController>();
            if (combat != null && definition != null)
            {
                if (definition.CannonBlastConfig.enabledOnTower)
                {
                    isCannonBlastUnlocked = true;
                    isCannonBlastUpgraded = skillTierPurchased >= 2;
                    float mult = isCannonBlastUpgraded
                        ? definition.CannonBlastConfig.upgradedAoEDamageMultiplier
                        : definition.CannonBlastConfig.initialAoEDamageMultiplier;
                    combat.ConfigureCannonBlast(Mathf.Max(2.2f, definition.CannonBlastConfig.blastRadius), Mathf.Max(0.55f, mult));
                }
                else if (definition.ArcherEnhancementConfig.enabledOnTower)
                {
                    isArcherSkillUnlocked = true;
                    isArcherSkillUpgraded = skillTierPurchased >= 2;
                    var a = definition.ArcherEnhancementConfig;
                    int extra = isArcherSkillUpgraded ? Mathf.Max(2, a.upgradedExtraTargets) : Mathf.Max(1, a.baseExtraTargets);
                    float secMult = isArcherSkillUpgraded ? Mathf.Max(0.75f, a.upgradedSecondaryDamageMultiplier) : Mathf.Max(0.55f, a.baseSecondaryDamageMultiplier);
                    float bonusDmg = isArcherSkillUpgraded ? Mathf.Max(4f, a.upgradedBonusDamage) : Mathf.Max(2f, a.baseBonusDamage);
                    ArcherSkillMode mode = a.skillMode != ArcherSkillMode.None ? a.skillMode : ArcherSkillMode.PiercingArrow;
                    combat.ConfigureArcherSkill(mode, extra, secMult, Mathf.Max(3.5f, a.secondarySearchRadius), bonusDmg);
                }
                else
                {
                    // General skill power boost for other towers
                    combat.ApplyStatUpgradeDelta(0.6f, Mathf.Max(3f, combat.AttackDamage * 0.30f), 0.90f);
                }
            }

            OnTowerSkillUpgraded?.Invoke(this, title);
            return true;
        }

        /// <summary>
        /// Sells this placed tower, refunds a fraction of totalCoinsInvested, frees its grid cell,
        /// restores any 3D Stone Pedestal at this coordinate, and destroys the tower GameObject.
        /// </summary>
        public bool TrySellTower(
            float refundRatio = 0.7f,
            CoinWallet wallet = null,
            TowerPlacementController placementController = null,
            ArenaGrid arenaGrid = null)
        {
            if (PlayerBaseHealth.IsAnyBaseDefeated || LevelCompletionController.IsAnyLevelEnded)
            {
                return false;
            }

            int refund = Mathf.Max(0, Mathf.RoundToInt(totalCoinsInvested * Mathf.Clamp01(refundRatio)));
            CoinWallet targetWallet = wallet != null ? wallet : CoinWallet.Instance;
            if (targetWallet != null && refund > 0)
            {
                string label = definition != null ? definition.DisplayName : name;
                targetWallet.AddCoins(refund, default(CoinSource), $"Sold {label}");
            }

            ArenaGrid grid = arenaGrid != null ? arenaGrid : FindAnyObjectByType<ArenaGrid>();
            if (grid != null && hasOccupiedCell)
            {
                grid.SetCellOccupied(occupiedCoordinate, false);
            }

            TowerPlacementController placer = placementController != null ? placementController : FindAnyObjectByType<TowerPlacementController>();
            if (placer != null)
            {
                placer.UnregisterDestroyedTower(this);
            }

            if (hasOccupiedCell)
            {
                TowerPedestalSlot.NotifyTowerRemoved(occupiedCoordinate);
            }

            Destroy(gameObject);
            return true;
        }

        private void OnDestroy()
        {
            if (hasOccupiedCell)
            {
                TowerPedestalSlot.NotifyTowerRemoved(occupiedCoordinate);
            }
        }
    }
}
