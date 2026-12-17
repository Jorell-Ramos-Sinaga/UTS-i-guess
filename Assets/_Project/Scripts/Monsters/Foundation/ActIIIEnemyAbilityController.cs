using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Map;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;
using CfBarrackTower = Crystalforge.Gameplay.Towers.BarrackTower;

namespace Crystalforge.Gameplay.Enemies
{
    public enum IceWardenMode
    {
        None = 0,
        Attack = 1,
        Heal = 2
    }

    public enum CorruptedKingCombatMode
    {
        Melee = 0,
        Ranged = 1
    }

    /// <summary>
    /// Modular ability controller for Act III (The Shattered Realm / Ice) enemies:
    /// Part 1 (Task 27):
    /// - IceWraith (IceWraithBlink): untargetable pre-blink; single blink per run, then targetable.
    /// Part 2 (Task 28):
    /// - IceWarden (IceWardenExclusiveMode): deterministic exclusive toggle (Attack+slow if tower in radius; Heal if no tower in radius).
    /// - IceSkeletonBomb (IceBombAreaSlow): lower direct damage + slow; on death applies area slow without blast damage.
    /// - CrystalAnchor (CrystalAnchorOnDeath): on death spawns targetable Anchor (40% HP) boosting ahead / slowing behind by PathProgress.
    /// - Afterimage (AfterimagePullBackOnDeath): on death teleports furthest-back non-boss enemy to death path progress.
    /// - TheCorruptedKing (CorruptedKingBoss): Shield, 70%/40%/15% invulnerable summon+shield-regen thresholds,
    ///   ally support when >4 monsters nearby, Melee (>30% HP) / Ranged (<30% HP) mode switch.
    /// </summary>
    public class ActIIIEnemyAbilityController : MonoBehaviour
    {
        private static readonly EnemyTypeId[] ActIIIOrdinarySummonPool =
        {
            EnemyTypeId.IceShard,
            EnemyTypeId.IceSlime,
            EnemyTypeId.IceGuardian,
            EnemyTypeId.IceWraith,
            EnemyTypeId.IceWarden,
            EnemyTypeId.IceSkeletonBomb,
            EnemyTypeId.CrystalAnchor,
            EnemyTypeId.Afterimage
        };

        private EnemyBase enemyBase;
        private EnemyDefinition definition;
        private EnemySpawner ownerSpawner;

        // Part 1: IceWraith
        private bool hasBlinkedThisRun;
        private float blinkTimer;

        // Part 2: IceWarden
        private float wardenActionTimer;
        private IceWardenMode lastWardenMode = IceWardenMode.None;
        private int wardenAttackCount;
        private int wardenHealCount;

        // Part 2: IceSkeletonBomb
        private TowerBase iceBombLockedTower;
        private bool iceBombLockedIsOffPath;
        private bool iceBombHasDetonated;
        private bool iceBombDeathSlowApplied;
        private int lastIceBombDeathSlowCount;
        private GameObject iceBombTelegraphVisual;

        // Part 2: CrystalAnchor
        private bool anchorSpawnedOnDeath;
        private CrystalAnchorObject spawnedAnchor;

        // Part 2: Afterimage
        private bool afterimageTriggered;
        private EnemyBase lastAfterimagePulledEnemy;

        // Part 2: TheCorruptedKing (Final Boss)
        private readonly bool[] kingThresholdsTriggered = new bool[3];
        private bool isKingInThresholdPhase;
        private float kingThresholdTimer;
        private int kingThresholdTriggerCount;
        private readonly List<EnemyBase> kingSummonedUnits = new List<EnemyBase>();
        private float kingSupportTimer;
        private int kingSupportCastCount;
        private bool isKingHighPrioritySupportActive;
        private float kingRangedTimer;
        private int kingRangedAttackCount;

        // Properties
        public bool HasBlinkedThisRun => hasBlinkedThisRun;
        public float BlinkTimer => blinkTimer;
        public bool IsPreBlinkUntargetable =>
            definition != null
            && (definition.PlannedAbilities & EnemyPlannedAbility.IceWraithBlink) != 0
            && !hasBlinkedThisRun
            && enemyBase != null
            && enemyBase.IsInvulnerable;

        public IceWardenMode LastWardenMode => lastWardenMode;
        public int WardenAttackCount => wardenAttackCount;
        public int WardenHealCount => wardenHealCount;

        public TowerBase IceBombLockedTower => iceBombLockedTower;
        public bool IsIceBombTargetingOffPathTower => iceBombLockedTower != null && iceBombLockedIsOffPath;
        public bool IceBombHasDetonated => iceBombHasDetonated;
        public int LastIceBombDeathSlowCount => lastIceBombDeathSlowCount;

        public CrystalAnchorObject SpawnedAnchor => spawnedAnchor;
        public EnemyBase LastAfterimagePulledEnemy => lastAfterimagePulledEnemy;

        public bool IsKingInThresholdPhase => isKingInThresholdPhase;
        public int KingThresholdTriggerCount => kingThresholdTriggerCount;
        public IReadOnlyList<EnemyBase> KingSummonedUnits => kingSummonedUnits;
        public int KingSupportCastCount => kingSupportCastCount;
        public bool IsKingHighPrioritySupportActive => isKingHighPrioritySupportActive;
        public int KingRangedAttackCount => kingRangedAttackCount;
        public CorruptedKingCombatMode CurrentKingCombatMode
        {
            get
            {
                if (definition == null || enemyBase == null || enemyBase.Stats == null) return CorruptedKingCombatMode.Melee;
                float hpRatio = enemyBase.Stats.MaxHealth > 0f ? enemyBase.Stats.CurrentHealth / enemyBase.Stats.MaxHealth : 1f;
                return hpRatio < definition.KingRangedHpThreshold ? CorruptedKingCombatMode.Ranged : CorruptedKingCombatMode.Melee;
            }
        }

        public static event Action<ActIIIEnemyAbilityController> OnAnyIceWraithBlinked;
        public static event Action<ActIIIEnemyAbilityController, IceWardenMode> OnAnyIceWardenActed;
        public static event Action<ActIIIEnemyAbilityController, int> OnAnyIceBombDeathSlowed;
        public static event Action<ActIIIEnemyAbilityController, CrystalAnchorObject> OnAnyCrystalAnchorSpawned;
        public static event Action<ActIIIEnemyAbilityController, EnemyBase, float> OnAnyAfterimagePulled;
        public static event Action<ActIIIEnemyAbilityController, int, int> OnAnyCorruptedKingThreshold;

        private void Awake()
        {
            enemyBase = GetComponent<EnemyBase>();
        }

        private void OnDisable()
        {
            if (enemyBase != null)
            {
                enemyBase.OnDied -= HandleEnemyDied;
                enemyBase.OnDamaged -= HandleEnemyDamaged;
            }
        }

        public void BindRuntimeContext(EnemySpawner spawner)
        {
            ownerSpawner = spawner;
        }

        public void InitializeFromDefinition(EnemyDefinition enemyDef)
        {
            definition = enemyDef;
            if (enemyBase == null) enemyBase = GetComponent<EnemyBase>();

            hasBlinkedThisRun = false;
            blinkTimer = 0f;
            wardenActionTimer = 0f;
            lastWardenMode = IceWardenMode.None;
            wardenAttackCount = 0;
            wardenHealCount = 0;
            iceBombLockedTower = null;
            iceBombLockedIsOffPath = false;
            iceBombHasDetonated = false;
            iceBombDeathSlowApplied = false;
            lastIceBombDeathSlowCount = 0;
            anchorSpawnedOnDeath = false;
            spawnedAnchor = null;
            afterimageTriggered = false;
            lastAfterimagePulledEnemy = null;

            kingThresholdsTriggered[0] = false;
            kingThresholdsTriggered[1] = false;
            kingThresholdsTriggered[2] = false;
            isKingInThresholdPhase = false;
            kingThresholdTimer = 0f;
            kingThresholdTriggerCount = 0;
            kingSummonedUnits.Clear();
            kingSupportTimer = 0f;
            kingSupportCastCount = 0;
            isKingHighPrioritySupportActive = false;
            kingRangedTimer = 0f;
            kingRangedAttackCount = 0;

            if (definition == null || enemyBase == null) return;

            enemyBase.OnDied -= HandleEnemyDied;
            enemyBase.OnDamaged -= HandleEnemyDamaged;

            if ((definition.PlannedAbilities & EnemyPlannedAbility.IceWraithBlink) != 0)
            {
                enemyBase.SetInvulnerable(true);
            }

            const EnemyPlannedAbility OnDeathMask =
                EnemyPlannedAbility.IceBombAreaSlow |
                EnemyPlannedAbility.CrystalAnchorOnDeath |
                EnemyPlannedAbility.AfterimagePullBackOnDeath;
            if ((definition.PlannedAbilities & OnDeathMask) != 0)
            {
                enemyBase.OnDied += HandleEnemyDied;
            }

            if ((definition.PlannedAbilities & EnemyPlannedAbility.CorruptedKingBoss) != 0)
            {
                enemyBase.ConfigureRageArmor(definition.KingShieldMaxHp);
                enemyBase.OnDamaged += HandleEnemyDamaged;
            }
        }

        private void Update()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            // 1. IceWraith single blink
            if ((definition.PlannedAbilities & EnemyPlannedAbility.IceWraithBlink) != 0 && !hasBlinkedThisRun)
            {
                blinkTimer += dt;
                if (blinkTimer >= definition.IceWraithBlinkDelaySeconds)
                {
                    TryPerformBlink();
                }
            }

            // 2. IceWarden exclusive mode toggle
            if ((definition.PlannedAbilities & EnemyPlannedAbility.IceWardenExclusiveMode) != 0)
            {
                wardenActionTimer += dt;
                if (wardenActionTimer >= definition.IceWardenActionInterval)
                {
                    wardenActionTimer = 0f;
                    TryExecuteIceWardenAction();
                }
            }

            // 3. IceSkeletonBomb tower lock & detonation
            if ((definition.PlannedAbilities & EnemyPlannedAbility.IceBombAreaSlow) != 0 && !iceBombHasDetonated)
            {
                UpdateIceSkeletonBombBehavior();
            }

            // 4. TheCorruptedKing Final Boss
            if ((definition.PlannedAbilities & EnemyPlannedAbility.CorruptedKingBoss) != 0)
            {
                UpdateCorruptedKingBehavior(dt);
            }
        }

        // =========================================================================
        // PART 1: ICE WRAITH
        // =========================================================================

        public bool TryPerformBlink()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive || hasBlinkedThisRun) return false;
            if ((definition.PlannedAbilities & EnemyPlannedAbility.IceWraithBlink) == 0) return false;

            hasBlinkedThisRun = true;
            if (enemyBase.Movement != null)
            {
                enemyBase.Movement.BlinkForwardAlongPath(definition.IceWraithBlinkDistance);
            }

            enemyBase.SetInvulnerable(false);
            Debug.Log($"[IceWraith] '{name}' blinked forward {definition.IceWraithBlinkDistance:F1}u and is now targetable.");
            OnAnyIceWraithBlinked?.Invoke(this);
            return true;
        }

        // =========================================================================
        // PART 2: ICE WARDEN (EXCLUSIVE ATTACK vs HEAL)
        // =========================================================================

        public IceWardenMode TryExecuteIceWardenAction()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive) return IceWardenMode.None;

            float detR = definition.IceWardenDetectionRadius;
            TowerBase tower = FindNearestValidTower(detR * detR);

            // EXCLUSIVE BRANCH A: Tower in radius -> Ranged Attack + Light Ice Slow (NO HEAL)
            if (tower != null)
            {
                CfBarrackTower barrack = tower.GetComponent<CfBarrackTower>();
                if (barrack != null && barrack.IsAlive)
                {
                    barrack.TakeDamage(definition.IceWardenAttackDamage);
                }

                TowerCombatController combat = tower.GetComponent<TowerCombatController>();
                if (combat != null)
                {
                    combat.ApplyTemporaryAttackSlow(definition.IceWardenAttackSlowMultiplier, definition.IceWardenAttackSlowDuration);
                }

                lastWardenMode = IceWardenMode.Attack;
                wardenAttackCount++;
                OnAnyIceWardenActed?.Invoke(this, IceWardenMode.Attack);
                return IceWardenMode.Attack;
            }

            // EXCLUSIVE BRANCH B: No tower in radius -> Heal nearby allies/self (NO ATTACK)
            float healR = definition.IceWardenHealRadius;
            float healRSqr = healR * healR;
            float healAmt = definition.IceWardenHealAmount;
            Vector3 myPos = transform.position;
            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;

            if (all != null && healAmt > 0f)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    EnemyBase e = all[i];
                    if (e == null || !e.IsAlive || e.Stats == null) continue;
                    Vector3 diff = e.transform.position - myPos;
                    if (diff.x * diff.x + diff.z * diff.z <= healRSqr)
                    {
                        e.Stats.Heal(healAmt);
                    }
                }
            }

            lastWardenMode = IceWardenMode.Heal;
            wardenHealCount++;
            OnAnyIceWardenActed?.Invoke(this, IceWardenMode.Heal);
            return IceWardenMode.Heal;
        }

        // =========================================================================
        // PART 2: ICE SKELETON BOMB (LOWER DIRECT DMG + SLOW, AREA SLOW ON DEATH)
        // =========================================================================

        private void UpdateIceSkeletonBombBehavior()
        {
            // Cleanly recover path movement if a previously locked tower was demolished/destroyed
            if (iceBombLockedTower != null && (!iceBombLockedTower.gameObject.activeInHierarchy))
            {
                ClearIceBombLockAndResumePath();
            }

            if (iceBombLockedTower == null)
            {
                // Generous detection radius on widened CellSize=2.60 arenas so off-path pedestal towers are actively targeted
                float detR = Mathf.Max(definition.BombDetectionRadius, 9.5f);
                float detRSqr = detR * detR;
                TowerBase[] allTowers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
                TowerBase bestOff = null; float bestOffD = float.MaxValue;
                TowerBase bestBar = null; float bestBarD = float.MaxValue;
                Vector3 myPos = transform.position;

                for (int i = 0; i < allTowers.Length; i++)
                {
                    TowerBase t = allTowers[i];
                    if (t == null || !t.gameObject.activeInHierarchy || t.Definition == null) continue;
                    Vector3 diff = t.transform.position - myPos;
                    float dSqr = diff.x * diff.x + diff.z * diff.z;
                    if (dSqr > detRSqr) continue;

                    bool isOffPathSideTower = t.Definition.PlacementSurface == TowerPlacementSurface.BuildableGround
                        || !t.Definition.IsBarrackTower;
                    if (isOffPathSideTower)
                    {
                        if (dSqr < bestOffD) { bestOffD = dSqr; bestOff = t; }
                    }
                    else
                    {
                        CfBarrackTower bar = t.GetComponent<CfBarrackTower>();
                        if (bar != null && bar.IsAlive && dSqr < bestBarD) { bestBarD = dSqr; bestBar = t; }
                    }
                }

                if (bestOff != null)
                {
                    iceBombLockedTower = bestOff;
                    iceBombLockedIsOffPath = true;
                    EnsureIceBombTelegraph();
                }
                else if (bestBar != null)
                {
                    iceBombLockedTower = bestBar;
                    iceBombLockedIsOffPath = false;
                    EnsureIceBombTelegraph();
                }
            }

            if (iceBombLockedTower == null) return;

            CfBarrackTower lockedBarrack = iceBombLockedTower.GetComponent<CfBarrackTower>();
            if (lockedBarrack != null && !lockedBarrack.IsAlive)
            {
                ClearIceBombLockAndResumePath();
                return;
            }

            // Divert off the walkable path to rush directly toward the locked tower
            if (enemyBase.Movement != null)
            {
                if (enemyBase.Movement.IsMoving) enemyBase.Movement.StopMovement();
                if (enemyBase.Movement.enabled) enemyBase.Movement.enabled = false;
            }

            // Pulse telegraph ring while charging toward off-path tower
            if (iceBombTelegraphVisual != null)
            {
                float pulse = 1.0f + Mathf.Sin(Time.time * 12f) * 0.18f;
                iceBombTelegraphVisual.transform.localScale = new Vector3(2.4f * pulse, 0.08f, 2.4f * pulse);
            }

            Vector3 tPos = new Vector3(iceBombLockedTower.transform.position.x, transform.position.y, iceBombLockedTower.transform.position.z);
            Vector3 toTarget = tPos - transform.position;
            float dist = toTarget.magnitude;
            float speed = (enemyBase.Stats != null ? enemyBase.Stats.MoveSpeed : definition.MoveSpeed) * 1.15f;
            float triggerRange = Mathf.Max(definition.BombTriggerRange, 1.85f);

            if (dist <= triggerRange)
            {
                DetonateIceBomb(lockedBarrack);
                return;
            }

            if (dist > 0.001f)
            {
                Vector3 dir = toTarget / dist;
                transform.position += dir * (speed * Time.deltaTime);
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
        }

        private void ClearIceBombLockAndResumePath()
        {
            iceBombLockedTower = null;
            iceBombLockedIsOffPath = false;
            if (iceBombTelegraphVisual != null)
            {
                Destroy(iceBombTelegraphVisual);
                iceBombTelegraphVisual = null;
            }
            if (enemyBase != null && enemyBase.Movement != null && !enemyBase.Movement.enabled)
            {
                enemyBase.Movement.enabled = true;
            }
        }

        private void EnsureIceBombTelegraph()
        {
            if (iceBombTelegraphVisual != null) return;
            iceBombTelegraphVisual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            iceBombTelegraphVisual.name = "IceBomb_OffPathTelegraph";
            iceBombTelegraphVisual.transform.SetParent(transform, false);
            iceBombTelegraphVisual.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            iceBombTelegraphVisual.transform.localScale = new Vector3(2.4f, 0.08f, 2.4f);
            var col = iceBombTelegraphVisual.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var mr = iceBombTelegraphVisual.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                var mat = new Material(Shader.Find("Sprites/Default"));
                mat.color = new Color(0.20f, 0.90f, 1.00f, 0.55f);
                mr.material = mat;
            }
        }

        private void DetonateIceBomb(CfBarrackTower barrack)
        {
            if (iceBombHasDetonated) return;
            iceBombHasDetonated = true;

            float directDmg = iceBombLockedIsOffPath ? definition.BombOffPathTowerDamage : definition.BombPathTowerDamage;
            if (barrack != null && barrack.IsAlive)
            {
                barrack.TakeDamage(directDmg);
            }

            // Explicitly disrupt locked off-path tower immediately (in addition to area frost burst)
            if (iceBombLockedTower != null)
            {
                var combat = iceBombLockedTower.GetComponent<TowerCombatController>();
                if (combat != null)
                {
                    combat.ApplyTemporaryAttackSlow(
                        Mathf.Clamp(definition.IceBombSlowMultiplier, 0.25f, 0.75f),
                        Mathf.Max(definition.IceBombSlowDuration, 4.0f));
                }
            }

            // Spawn crisp transient frost blast ring VFX
            var burst = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            burst.name = "VFX_IceBombBlast";
            burst.transform.position = new Vector3(transform.position.x, 0.14f, transform.position.z);
            float blastR = Mathf.Max(definition.IceBombDeathSlowRadius, 5.5f) * 1.4f;
            burst.transform.localScale = new Vector3(blastR, 0.10f, blastR);
            var bCol = burst.GetComponent<Collider>();
            if (bCol != null) Destroy(bCol);
            var bMr = burst.GetComponent<MeshRenderer>();
            if (bMr != null)
            {
                var mat = new Material(Shader.Find("Sprites/Default"));
                mat.color = new Color(0.32f, 0.94f, 1.00f, 0.45f);
                bMr.material = mat;
            }
            Destroy(burst, 0.55f);

            if (iceBombTelegraphVisual != null)
            {
                Destroy(iceBombTelegraphVisual);
                iceBombTelegraphVisual = null;
            }

            // Apply area frost slow to all nearby towers & clean up enemy without soft-locking waves
            ApplyIceBombDeathAreaSlow();
            enemyBase.Despawn();
        }

        public int ApplyIceBombDeathAreaSlow()
        {
            if (iceBombDeathSlowApplied || definition == null) return 0;
            iceBombDeathSlowApplied = true;

            float r = Mathf.Max(definition.IceBombDeathSlowRadius, 5.5f);
            float rSqr = r * r;
            Vector3 myPos = transform.position;
            TowerBase[] allTowers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            int slowedCount = 0;

            for (int i = 0; i < allTowers.Length; i++)
            {
                TowerBase t = allTowers[i];
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                Vector3 diff = t.transform.position - myPos;
                if (diff.x * diff.x + diff.z * diff.z > rSqr) continue;

                TowerCombatController combat = t.GetComponent<TowerCombatController>();
                if (combat != null)
                {
                    combat.ApplyTemporaryAttackSlow(definition.IceBombSlowMultiplier, definition.IceBombSlowDuration);
                    slowedCount++;
                }
            }

            lastIceBombDeathSlowCount = slowedCount;
            OnAnyIceBombDeathSlowed?.Invoke(this, slowedCount);
            return slowedCount;
        }

        // =========================================================================
        // PART 2: ON-DEATH HANDLERS (ICE BOMB, CRYSTAL ANCHOR, AFTERIMAGE)
        // =========================================================================

        private void HandleEnemyDied(EnemyBase deadEnemy)
        {
            if (definition == null || enemyBase == null) return;

            if ((definition.PlannedAbilities & EnemyPlannedAbility.IceBombAreaSlow) != 0)
            {
                ApplyIceBombDeathAreaSlow();
            }

            if ((definition.PlannedAbilities & EnemyPlannedAbility.CrystalAnchorOnDeath) != 0 && !anchorSpawnedOnDeath)
            {
                SpawnCrystalAnchorOnDeath();
            }

            if ((definition.PlannedAbilities & EnemyPlannedAbility.AfterimagePullBackOnDeath) != 0 && !afterimageTriggered)
            {
                TriggerAfterimagePullOnDeath();
            }
        }

        private void SpawnCrystalAnchorOnDeath()
        {
            anchorSpawnedOnDeath = true;
            float anchorHp = Mathf.Max(1f, definition.MaxHealth * definition.CrystalAnchorHealthRatio);
            float deathProgress = enemyBase.PathProgress;

            GameObject anchorGo = new GameObject("PLACEHOLDER_CrystalAnchor_Remnant");
            anchorGo.transform.position = transform.position;

            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "AnchorCrystal";
            visual.transform.SetParent(anchorGo.transform, false);
            visual.transform.localPosition = new Vector3(0f, 0.7f, 0f);
            visual.transform.localScale = new Vector3(0.75f, 1.4f, 0.75f);

            EnemyStats aStats = anchorGo.AddComponent<EnemyStats>();
            anchorGo.AddComponent<EnemyMovement>();
            EnemyBase aBase = anchorGo.AddComponent<EnemyBase>();
            CrystalAnchorObject anchorComp = anchorGo.AddComponent<CrystalAnchorObject>();

            // Initialize as non-wave summoned targetable unit so towers target & destroy it, 0 Coins
            aBase.InitializeSummoned(definition, enemyBase.AssignedPath, deathProgress, waveIndex: -1, spawnId: enemyBase.AssignedSpawnId);
            // Strip ActIIIEnemyAbilityController if auto-attached so destroying Anchor does NOT spawn another Anchor!
            ActIIIEnemyAbilityController nestedCtrl = anchorGo.GetComponent<ActIIIEnemyAbilityController>();
            if (nestedCtrl != null) Destroy(nestedCtrl);

            aStats.ApplyRuntimeStatOverrides(anchorHp, 0f, 0.1f);
            anchorComp.InitializeAnchor(
                aBase,
                deathProgress,
                definition.CrystalAnchorAheadSpeedBoost,
                definition.CrystalAnchorBehindSlowFraction);

            spawnedAnchor = anchorComp;
            OnAnyCrystalAnchorSpawned?.Invoke(this, anchorComp);
        }

        private void TriggerAfterimagePullOnDeath()
        {
            afterimageTriggered = true;
            float deathProgress = enemyBase.PathProgress;

            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            if (all == null || all.Count == 0) return;

            EnemyBase furthestBack = null;
            float minProgress = float.MaxValue;

            for (int i = 0; i < all.Count; i++)
            {
                EnemyBase candidate = all[i];
                if (candidate == null || !candidate.IsAlive || ReferenceEquals(candidate, enemyBase)) continue;
                if (candidate.Category == EnemyCategory.Boss) continue;
                if (candidate.IsInvulnerable) continue;
                if (candidate.GetComponent<CrystalAnchorObject>() != null) continue;
                if (candidate.Movement == null || candidate.AssignedPath == null) continue;

                float prog = candidate.PathProgress;
                if (prog < minProgress)
                {
                    minProgress = prog;
                    furthestBack = candidate;
                }
            }

            if (furthestBack != null)
            {
                furthestBack.Movement.TeleportToPathDistance(deathProgress);
                lastAfterimagePulledEnemy = furthestBack;
                OnAnyAfterimagePulled?.Invoke(this, furthestBack, deathProgress);
            }
        }

        // =========================================================================
        // PART 2: THE CORRUPTED KING (FINAL BOSS)
        // =========================================================================

        private void HandleEnemyDamaged(EnemyBase _, float __)
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive) return;
            if ((definition.PlannedAbilities & EnemyPlannedAbility.CorruptedKingBoss) == 0) return;
            CheckCorruptedKingThresholds();
        }

        private void UpdateCorruptedKingBehavior(float dt)
        {
            CheckCorruptedKingThresholds();

            if (isKingInThresholdPhase)
            {
                kingThresholdTimer -= dt;
                if (kingThresholdTimer <= 0f)
                {
                    FinishKingThresholdPhase();
                }
                return;
            }

            // Ally support check (> 4 nearby monsters => >= 5)
            kingSupportTimer += dt;
            if (kingSupportTimer >= definition.KingSupportCooldown)
            {
                if (TryCastKingAllySupport() > 0)
                {
                    kingSupportTimer = 0f;
                }
                else
                {
                    isKingHighPrioritySupportActive = false;
                    kingSupportTimer = definition.KingSupportCooldown;
                }
            }

            // Combat Mode: Melee (>= 30% HP) vs Ranged (< 30% HP)
            if (CurrentKingCombatMode == CorruptedKingCombatMode.Ranged)
            {
                kingRangedTimer += dt;
                if (kingRangedTimer >= definition.KingRangedInterval)
                {
                    if (TryCastKingRangedAttack() != null)
                    {
                        kingRangedTimer = 0f;
                    }
                    else
                    {
                        kingRangedTimer = definition.KingRangedInterval;
                    }
                }
            }
        }

        private void CheckCorruptedKingThresholds()
        {
            if (isKingInThresholdPhase || enemyBase == null || enemyBase.Stats == null || enemyBase.Stats.MaxHealth <= 0f) return;

            float hpRatio = enemyBase.Stats.CurrentHealth / enemyBase.Stats.MaxHealth;
            float[] thresholds = { definition.KingThreshold1, definition.KingThreshold2, definition.KingThreshold3 };

            for (int i = 0; i < 3; i++)
            {
                if (!kingThresholdsTriggered[i] && hpRatio <= thresholds[i])
                {
                    TriggerKingThresholdPhase(i);
                    break;
                }
            }
        }

        private void TriggerKingThresholdPhase(int thresholdIdx)
        {
            kingThresholdsTriggered[thresholdIdx] = true;
            kingThresholdTriggerCount++;
            isKingInThresholdPhase = true;
            kingThresholdTimer = definition.KingThresholdPauseDuration;

            enemyBase.SetInvulnerable(true);
            if (enemyBase.Movement != null)
            {
                enemyBase.Movement.StopMovement();
            }

            // Regenerate Shield back to max
            enemyBase.ConfigureRageArmor(definition.KingShieldMaxHp);

            // Summon 5-10 Act III ordinary enemies from Spawn (startDistance = 0f)
            if (ownerSpawner == null) ownerSpawner = FindAnyObjectByType<EnemySpawner>();
            int summonedCount = 0;
            if (ownerSpawner != null && enemyBase.AssignedPath != null)
            {
                int count = UnityEngine.Random.Range(definition.KingThresholdSummonMin, definition.KingThresholdSummonMax + 1);
                WaveManager wm = FindAnyObjectByType<WaveManager>();

                for (int i = 0; i < count; i++)
                {
                    EnemyTypeId chosen = ActIIIOrdinarySummonPool[UnityEngine.Random.Range(0, ActIIIOrdinarySummonPool.Length)];
                    EnemyBase unit = ownerSpawner.SpawnSummonedEnemy(
                        chosen,
                        enemyBase.AssignedPath,
                        enemyBase.AssignedSpawnId,
                        distanceAlongPath: 0f,
                        originWaveIndex: enemyBase.OriginWaveIndex);

                    if (unit != null)
                    {
                        summonedCount++;
                        kingSummonedUnits.Add(unit);
                        if (enemyBase.BelongsToWave && wm != null)
                        {
                            wm.RegisterSummonedWaveEnemy(unit);
                        }
                    }
                }
            }

            Debug.Log($"[TheCorruptedKing] Threshold #{thresholdIdx + 1} triggered: invulnerable, Shield restored ({definition.KingShieldMaxHp}), summoned {summonedCount} enemies from spawn.");
            OnAnyCorruptedKingThreshold?.Invoke(this, thresholdIdx, summonedCount);
        }

        public void FinishKingThresholdPhase()
        {
            if (!isKingInThresholdPhase) return;
            isKingInThresholdPhase = false;
            kingThresholdTimer = 0f;

            if (enemyBase != null)
            {
                enemyBase.SetInvulnerable(false);
                if (enemyBase.IsAlive && enemyBase.Movement != null)
                {
                    enemyBase.Movement.ResumeMovement();
                }
            }
        }

        public int TryCastKingAllySupport()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive || isKingInThresholdPhase) return 0;

            float r = definition.KingSupportRadius;
            float rSqr = r * r;
            Vector3 myPos = transform.position;
            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            List<EnemyBase> nearby = new List<EnemyBase>();

            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    EnemyBase e = all[i];
                    if (e == null || !e.IsAlive || ReferenceEquals(e, enemyBase)) continue;
                    if (e.GetComponent<CrystalAnchorObject>() != null) continue;
                    Vector3 diff = e.transform.position - myPos;
                    if (diff.x * diff.x + diff.z * diff.z <= rSqr)
                    {
                        nearby.Add(e);
                    }
                }
            }

            // Requires > 4 nearby monsters (default >= 5)
            if (nearby.Count < definition.KingSupportMinNearbyAllies)
            {
                isKingHighPrioritySupportActive = false;
                return 0;
            }

            isKingHighPrioritySupportActive = true;
            for (int i = 0; i < nearby.Count; i++)
            {
                EnemyBase ally = nearby[i];
                if (ally.Movement != null)
                {
                    ally.Movement.ApplyTemporarySpeedBoost(definition.KingSupportSpeedBoost, 3.0f);
                }
                if (ally.Stats != null && definition.KingSupportHealAmount > 0f)
                {
                    ally.Stats.Heal(definition.KingSupportHealAmount);
                }
            }

            kingSupportCastCount++;
            return nearby.Count;
        }

        public TowerBase TryCastKingRangedAttack()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive || isKingInThresholdPhase) return null;
            if (CurrentKingCombatMode != CorruptedKingCombatMode.Ranged) return null;

            float r = definition.KingRangedRange;
            TowerBase target = FindNearestValidTower(r * r);
            if (target == null) return null;

            CfBarrackTower barrack = target.GetComponent<CfBarrackTower>();
            if (barrack != null && barrack.IsAlive)
            {
                barrack.TakeDamage(definition.KingRangedDamage);
            }

            kingRangedAttackCount++;
            return target;
        }

        private TowerBase FindNearestValidTower(float rangeSqr)
        {
            TowerBase[] allTowers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            TowerBase best = null;
            float bestDistSqr = float.MaxValue;
            Vector3 myPos = transform.position;

            for (int i = 0; i < allTowers.Length; i++)
            {
                TowerBase t = allTowers[i];
                if (t == null || !t.isActiveAndEnabled || !t.HasOccupiedCell) continue;
                CfBarrackTower bar = t.GetComponent<CfBarrackTower>();
                if (bar != null && !bar.IsAlive) continue;

                Vector3 diff = t.transform.position - myPos;
                float dSqr = diff.x * diff.x + diff.z * diff.z;
                if (dSqr <= rangeSqr && dSqr < bestDistSqr)
                {
                    bestDistSqr = dSqr;
                    best = t;
                }
            }

            return best;
        }
    }
}
