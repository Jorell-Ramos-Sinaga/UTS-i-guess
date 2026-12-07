using System;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;
using CfBarrackTower = Crystalforge.Gameplay.Towers.BarrackTower;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Modular ability controller for Act II (The Sunken Empire) enemies:
    /// Part 1 (Task 21):
    /// - SandstoneGuardian (SplitOnDeath): spawns 3 child units with 1/4 base HP, 1/3 damage, 0 DEF, no further split.
    /// - TombWarden (TombHealRedistribute): heals nearby allies + self and redistributes unused heal to remaining injured allies.
    /// - SkeletonBomb (BombTowerLock): locks onto nearest off-path tower within detection radius (low-medium dmg),
    ///   or falls back to nearest path BarrackTower (medium-high collision dmg) and self-destructs on impact.
    /// Part 2 (Task 22):
    /// - DuneScorpion (RangedTowerAttack): stops when a tower enters range, fires ranged attacks, and resumes safely when target leaves/dies.
    /// - DuneBerserker (RageArmor): starts with Rage Armor HP and slower-medium speed; shifts to medium-fast speed without armor priority when depleted.
    /// - SandColossus (SandstormSpawn | BuriedSummoning | CrushingSandBolt): spawns 3 Sandstorm hazards on spawn,
    ///   burrows invulnerably to summon up to 4 random Act II ordinary enemies, and fires Crushing Sand Bolt (damage + slow debuff).
    /// </summary>
    public class ActIIEnemyAbilityController : MonoBehaviour
    {
        private static readonly EnemyTypeId[] ActIIOrdinarySummonPool =
        {
            EnemyTypeId.SandSlime,
            EnemyTypeId.SandstoneGuardian,
            EnemyTypeId.SandWraith,
            EnemyTypeId.TombWarden,
            EnemyTypeId.SkeletonBomb,
            EnemyTypeId.DuneScorpion,
            EnemyTypeId.DuneBerserker
        };

        private EnemyBase enemyBase;
        private EnemyDefinition definition;
        private EnemySpawner ownerSpawner;

        // Part 1: SandstoneGuardian split state
        private bool isSplitChild;
        private bool hasSplitOnDeath;
        private readonly List<EnemyBase> spawnedSplitChildren = new List<EnemyBase>(3);

        // Part 1: TombWarden heal state
        private float tombHealTimer;
        private int tombHealCastCount;
        private float lastTombHealTotalRestored;

        // Part 1: SkeletonBomb lock state
        private TowerBase lockedTowerTarget;
        private bool lockedTargetIsOffPath;
        private bool hasDetonated;
        private float lastDetonationDamage;

        // Part 2: DuneScorpion ranged tower attack state
        private TowerBase scorpionTarget;
        private bool isStoppedForRangedAttack;
        private float scorpionAttackTimer;
        private int scorpionAttackCount;

        // Part 2: DuneBerserker Rage Armor state
        private bool isEnraged;

        // Part 2: SandColossus Boss state
        private readonly List<SandstormHazard> spawnedSandstorms = new List<SandstormHazard>(3);
        private bool hasSpawnedInitialSandstorms;
        private float buriedSummonTimer;
        private bool isBuried;
        private float buriedRemainingTimer;
        private int buriedSummonCastCount;
        private readonly List<EnemyBase> buriedSummonedUnits = new List<EnemyBase>();
        private Transform buriedVisualTransform;
        private float originalVisualLocalY;
        private float crushingBoltTimer;
        private int crushingBoltCastCount;
        private TowerBase lastCrushingBoltTarget;

        // Part 1 properties
        public bool IsSplitChild => isSplitChild;
        public bool HasSplitOnDeath => hasSplitOnDeath;
        public IReadOnlyList<EnemyBase> SpawnedSplitChildren => spawnedSplitChildren;
        public int TombHealCastCount => tombHealCastCount;
        public float LastTombHealTotalRestored => lastTombHealTotalRestored;
        public TowerBase LockedTowerTarget => lockedTowerTarget;
        public bool LockedTargetIsOffPath => lockedTargetIsOffPath;
        public bool HasDetonated => hasDetonated;
        public float LastDetonationDamage => lastDetonationDamage;

        // Part 2 properties
        public TowerBase ScorpionTarget => scorpionTarget;
        public bool IsStoppedForRangedAttack => isStoppedForRangedAttack;
        public int ScorpionAttackCount => scorpionAttackCount;
        public bool HasActiveRageArmor => enemyBase != null && enemyBase.HasActiveRageArmor;
        public bool IsEnraged => isEnraged;
        public bool HasArmorPriorityState => !isEnraged && HasActiveRageArmor;
        public IReadOnlyList<SandstormHazard> SpawnedSandstorms => spawnedSandstorms;
        public bool IsBuried => isBuried;
        public int BuriedSummonCastCount => buriedSummonCastCount;
        public IReadOnlyList<EnemyBase> BuriedSummonedUnits => buriedSummonedUnits;
        public int CrushingBoltCastCount => crushingBoltCastCount;
        public TowerBase LastCrushingBoltTarget => lastCrushingBoltTarget;

        public static event Action<ActIIEnemyAbilityController, TowerBase, bool, float> OnAnySkeletonBombDetonated;
        public static event Action<ActIIEnemyAbilityController, TowerBase, float> OnAnyDuneScorpionAttackedTower;
        public static event Action<ActIIEnemyAbilityController> OnAnyBerserkerEnraged;
        public static event Action<ActIIEnemyAbilityController, TowerBase, float, float, float> OnAnyCrushingSandBoltHit;

        private void Awake()
        {
            enemyBase = GetComponent<EnemyBase>();
        }

        private void OnDisable()
        {
            if (enemyBase != null)
            {
                enemyBase.OnDied -= HandleEnemyDied;
                enemyBase.OnRageArmorDepleted -= HandleRageArmorDepleted;
            }
        }

        public void InitializeFromDefinition(EnemyDefinition enemyDef)
        {
            definition = enemyDef;
            if (enemyBase == null) enemyBase = GetComponent<EnemyBase>();

            // Reset Part 1 state
            hasSplitOnDeath = false;
            spawnedSplitChildren.Clear();
            tombHealTimer = 0f;
            tombHealCastCount = 0;
            lastTombHealTotalRestored = 0f;
            lockedTowerTarget = null;
            lockedTargetIsOffPath = false;
            hasDetonated = false;
            lastDetonationDamage = 0f;

            // Reset Part 2 state
            scorpionTarget = null;
            isStoppedForRangedAttack = false;
            scorpionAttackTimer = 0f;
            scorpionAttackCount = 0;
            isEnraged = false;
            spawnedSandstorms.Clear();
            hasSpawnedInitialSandstorms = false;
            buriedSummonTimer = 0f;
            isBuried = false;
            buriedRemainingTimer = 0f;
            buriedSummonCastCount = 0;
            buriedSummonedUnits.Clear();
            crushingBoltTimer = 0f;
            crushingBoltCastCount = 0;
            lastCrushingBoltTarget = null;

            if (transform.childCount > 0)
            {
                buriedVisualTransform = transform.GetChild(0);
                originalVisualLocalY = buriedVisualTransform.localPosition.y;
            }

            if (enemyBase != null)
            {
                enemyBase.OnDied -= HandleEnemyDied;
                enemyBase.OnRageArmorDepleted -= HandleRageArmorDepleted;

                if (definition != null && (definition.PlannedAbilities & EnemyPlannedAbility.SplitOnDeath) != 0)
                {
                    enemyBase.OnDied += HandleEnemyDied;
                }

                if (definition != null && (definition.PlannedAbilities & EnemyPlannedAbility.RageArmor) != 0)
                {
                    enemyBase.ConfigureRageArmor(definition.RageArmorMaxHp);
                    enemyBase.OnRageArmorDepleted += HandleRageArmorDepleted;
                }

                if (definition != null
                    && Application.isPlaying
                    && (definition.PlannedAbilities & EnemyPlannedAbility.SandstormSpawn) != 0)
                {
                    SpawnInitialSandstorms();
                }
            }
        }

        public void BindRuntimeContext(EnemySpawner spawner)
        {
            ownerSpawner = spawner;
        }

        public void MarkAsSplitChild()
        {
            isSplitChild = true;
            if (enemyBase != null)
            {
                enemyBase.OnDied -= HandleEnemyDied;
            }
        }

        private void Update()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            float dt = Time.deltaTime;

            // Part 1: TombWarden periodic heal with unused-heal redistribution
            if ((definition.PlannedAbilities & EnemyPlannedAbility.TombHealRedistribute) != 0)
            {
                tombHealTimer += dt;
                if (tombHealTimer >= definition.TombHealCooldown)
                {
                    tombHealTimer = 0f;
                    TryCastTombHeal();
                }
            }

            // Part 1: SkeletonBomb tower lock & detonation
            if ((definition.PlannedAbilities & EnemyPlannedAbility.BombTowerLock) != 0 && !hasDetonated)
            {
                UpdateSkeletonBombBehavior();
            }

            // Part 2: DuneScorpion ranged tower attack
            if ((definition.PlannedAbilities & EnemyPlannedAbility.RangedTowerAttack) != 0)
            {
                UpdateDuneScorpionBehavior(dt);
            }

            // Part 2: SandColossus Buried Summoning
            if ((definition.PlannedAbilities & EnemyPlannedAbility.BuriedSummoning) != 0)
            {
                if (isBuried)
                {
                    buriedRemainingTimer -= dt;
                    if (buriedRemainingTimer <= 0f)
                    {
                        FinishBuriedSummoning();
                    }
                }
                else
                {
                    buriedSummonTimer += dt;
                    if (buriedSummonTimer >= definition.BuriedSummonCooldown)
                    {
                        buriedSummonTimer = 0f;
                        TryCastBuriedSummoning();
                    }
                }
            }

            // Part 2: SandColossus Crushing Sand Bolt (only while surfaced)
            if ((definition.PlannedAbilities & EnemyPlannedAbility.CrushingSandBolt) != 0 && !isBuried)
            {
                crushingBoltTimer += dt;
                if (crushingBoltTimer >= definition.CrushingBoltCooldown)
                {
                    if (TryCastCrushingSandBolt() != null)
                    {
                        crushingBoltTimer = 0f;
                    }
                    else
                    {
                        crushingBoltTimer = definition.CrushingBoltCooldown;
                    }
                }
            }
        }

        // =========================================================================
        // PART 1 ABILITIES (Task 21)
        // =========================================================================

        public float TryCastTombHeal()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive) return 0f;

            float pool = definition.TombHealAmount;
            float radiusSqr = definition.TombHealRadius * definition.TombHealRadius;
            if (pool <= 0f) return 0f;

            IReadOnlyList<EnemyBase> allEnemies = EnemyBase.ActiveEnemies;
            if (allEnemies == null || allEnemies.Count == 0) return 0f;

            Vector3 myPos = transform.position;
            List<EnemyBase> injured = new List<EnemyBase>();

            for (int i = 0; i < allEnemies.Count; i++)
            {
                EnemyBase e = allEnemies[i];
                if (e == null || !e.IsAlive || e.Stats == null) continue;
                if (e.Stats.CurrentHealth >= e.Stats.MaxHealth - 0.0001f) continue;

                Vector3 diff = e.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr <= radiusSqr)
                {
                    injured.Add(e);
                }
            }

            if (injured.Count == 0) return 0f;

            float remainingPool = pool;
            float totalRestored = 0f;

            int safetyPasses = 0;
            while (remainingPool > 0.0001f && injured.Count > 0 && safetyPasses < 16)
            {
                safetyPasses++;
                float share = remainingPool / injured.Count;
                float spentThisPass = 0f;

                for (int i = injured.Count - 1; i >= 0; i--)
                {
                    EnemyBase target = injured[i];
                    if (target == null || !target.IsAlive || target.Stats == null)
                    {
                        injured.RemoveAt(i);
                        continue;
                    }

                    float restored = target.Stats.Heal(share);
                    spentThisPass += restored;
                    totalRestored += restored;

                    if (target.Stats.CurrentHealth >= target.Stats.MaxHealth - 0.0001f)
                    {
                        injured.RemoveAt(i);
                    }
                }

                if (spentThisPass <= 0.0001f) break;
                remainingPool = Mathf.Max(0f, remainingPool - spentThisPass);
            }

            if (totalRestored > 0f)
            {
                tombHealCastCount++;
                lastTombHealTotalRestored = totalRestored;
            }

            return totalRestored;
        }

        private void HandleEnemyDied(EnemyBase deadEnemy)
        {
            if (isSplitChild || hasSplitOnDeath || definition == null) return;
            if ((definition.PlannedAbilities & EnemyPlannedAbility.SplitOnDeath) == 0) return;

            hasSplitOnDeath = true;
            if (ownerSpawner == null) ownerSpawner = FindAnyObjectByType<EnemySpawner>();
            if (ownerSpawner == null || enemyBase.AssignedPath == null) return;

            int count = definition.SplitChildCount;
            float baseDist = enemyBase.Movement != null ? enemyBase.Movement.PathProgressDistance : 0f;
            float childMaxHp = Mathf.Max(1f, definition.MaxHealth * definition.SplitChildHealthRatio);
            float parentAttackDmg = enemyBase.Movement != null ? enemyBase.Movement.ObstructionAttackDamage : 4f;
            float childAttackDmg = Mathf.Max(0.1f, parentAttackDmg * definition.SplitChildDamageRatio);
            float childDef = definition.SplitChildDefense;

            WaveManager wm = FindAnyObjectByType<WaveManager>();

            for (int i = 0; i < count; i++)
            {
                float offset = (i - (count - 1) * 0.5f) * 0.55f;
                float spawnDist = Mathf.Clamp(baseDist + offset, 0.1f, Mathf.Max(0.1f, enemyBase.AssignedPath.TotalLength - 0.5f));

                EnemyBase child = ownerSpawner.SpawnSplitChildEnemy(
                    definition.TypeId,
                    enemyBase.AssignedPath,
                    enemyBase.AssignedSpawnId,
                    spawnDist,
                    enemyBase.OriginWaveIndex,
                    childMaxHp,
                    childDef,
                    definition.MoveSpeed,
                    childAttackDmg);

                if (child != null)
                {
                    spawnedSplitChildren.Add(child);
                    if (enemyBase.BelongsToWave && wm != null)
                    {
                        wm.RegisterSummonedWaveEnemy(child);
                    }
                }
            }
        }

        private void UpdateSkeletonBombBehavior()
        {
            if (lockedTowerTarget == null)
            {
                AcquireSkeletonBombTarget();
            }

            if (lockedTowerTarget == null) return;

            CfBarrackTower barrack = lockedTowerTarget.GetComponent<CfBarrackTower>();
            if (barrack != null && !barrack.IsAlive)
            {
                lockedTowerTarget = null;
                return;
            }

            if (enemyBase.Movement != null)
            {
                if (enemyBase.Movement.IsMoving) enemyBase.Movement.StopMovement();
                if (enemyBase.Movement.enabled) enemyBase.Movement.enabled = false;
            }

            Vector3 targetPos = new Vector3(lockedTowerTarget.transform.position.x, transform.position.y, lockedTowerTarget.transform.position.z);
            Vector3 toTarget = targetPos - transform.position;
            float dist = toTarget.magnitude;
            float speed = enemyBase.Stats != null ? enemyBase.Stats.MoveSpeed : definition.MoveSpeed;

            if (dist <= definition.BombTriggerRange)
            {
                DetonateOnLockedTower(barrack);
                return;
            }

            if (dist > 0.001f)
            {
                Vector3 dir = toTarget / dist;
                transform.position += dir * (speed * Time.deltaTime);
                transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
        }

        private void AcquireSkeletonBombTarget()
        {
            float detRadiusSqr = definition.BombDetectionRadius * definition.BombDetectionRadius;
            Vector3 myPos = transform.position;

            TowerBase[] allTowers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            TowerBase bestOffPath = null;
            float bestOffPathDistSqr = float.MaxValue;
            TowerBase bestPathBarrack = null;
            float bestPathDistSqr = float.MaxValue;

            for (int i = 0; i < allTowers.Length; i++)
            {
                TowerBase tower = allTowers[i];
                if (tower == null || !tower.HasOccupiedCell || tower.Definition == null) continue;

                Vector3 diff = tower.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr > detRadiusSqr) continue;

                if (!tower.Definition.IsBarrackTower)
                {
                    if (flatDistSqr < bestOffPathDistSqr)
                    {
                        bestOffPathDistSqr = flatDistSqr;
                        bestOffPath = tower;
                    }
                }
                else
                {
                    CfBarrackTower bar = tower.GetComponent<CfBarrackTower>();
                    if (bar != null && bar.IsAlive && flatDistSqr < bestPathDistSqr)
                    {
                        bestPathDistSqr = flatDistSqr;
                        bestPathBarrack = tower;
                    }
                }
            }

            if (bestOffPath != null)
            {
                lockedTowerTarget = bestOffPath;
                lockedTargetIsOffPath = true;
            }
            else if (bestPathBarrack != null)
            {
                lockedTowerTarget = bestPathBarrack;
                lockedTargetIsOffPath = false;
            }
        }

        private void DetonateOnLockedTower(CfBarrackTower barrack)
        {
            if (hasDetonated) return;
            hasDetonated = true;

            float dmg = lockedTargetIsOffPath
                ? definition.BombOffPathTowerDamage
                : definition.BombPathTowerDamage;

            lastDetonationDamage = dmg;

            if (!lockedTargetIsOffPath && barrack != null && barrack.IsAlive)
            {
                barrack.TakeDamage(dmg);
            }

            Debug.Log($"[SkeletonBomb] Detonated on {(lockedTargetIsOffPath ? "off-path tower" : "path Barrack")} '{lockedTowerTarget.name}' for {dmg} damage.");
            OnAnySkeletonBombDetonated?.Invoke(this, lockedTowerTarget, lockedTargetIsOffPath, dmg);

            enemyBase.Despawn();
        }

        // =========================================================================
        // PART 2 ABILITIES (Task 22)
        // =========================================================================

        private void UpdateDuneScorpionBehavior(float dt)
        {
            float range = definition.ScorpionAttackRange;
            float rangeSqr = range * range;

            if (scorpionTarget != null && !IsTowerValidAndInRange(scorpionTarget, rangeSqr))
            {
                scorpionTarget = null;
            }

            if (scorpionTarget == null)
            {
                scorpionTarget = FindNearestValidTower(rangeSqr);
            }

            if (scorpionTarget != null)
            {
                if (!isStoppedForRangedAttack)
                {
                    isStoppedForRangedAttack = true;
                    if (enemyBase.Movement != null)
                    {
                        enemyBase.Movement.StopMovement();
                    }
                }

                Vector3 lookDir = scorpionTarget.transform.position - transform.position;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude > 0.0001f)
                {
                    transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
                }

                scorpionAttackTimer -= dt;
                if (scorpionAttackTimer <= 0f)
                {
                    scorpionAttackTimer = definition.ScorpionAttackInterval;
                    FireDuneScorpionAttack(scorpionTarget);
                }
            }
            else if (isStoppedForRangedAttack)
            {
                isStoppedForRangedAttack = false;
                if (enemyBase.Movement != null)
                {
                    enemyBase.Movement.ResumeMovement();
                }
            }
        }

        private void FireDuneScorpionAttack(TowerBase target)
        {
            if (target == null) return;

            float dmg = definition.ScorpionAttackDamage;
            CfBarrackTower barrack = target.GetComponent<CfBarrackTower>();
            if (barrack != null && barrack.IsAlive)
            {
                barrack.TakeDamage(dmg);
            }

            scorpionAttackCount++;
            OnAnyDuneScorpionAttackedTower?.Invoke(this, target, dmg);
        }

        private void HandleRageArmorDepleted(EnemyBase _)
        {
            if (isEnraged || definition == null) return;
            isEnraged = true;

            float enragedSpeed = definition.BerserkerEnragedMoveSpeed;
            if (enemyBase.Stats != null)
            {
                enemyBase.Stats.SetMoveSpeed(enragedSpeed);
            }
            if (enemyBase.Movement != null)
            {
                enemyBase.Movement.SetMoveSpeed(enragedSpeed);
            }

            Debug.Log($"[DuneBerserker] '{name}' Rage Armor depleted — shifting to enraged speed {enragedSpeed:F2}.");
            OnAnyBerserkerEnraged?.Invoke(this);
        }

        private void SpawnInitialSandstorms()
        {
            if (hasSpawnedInitialSandstorms || definition == null) return;
            hasSpawnedInitialSandstorms = true;

            int count = definition.SandstormSpawnCount;
            if (count <= 0) return;

            Vector3 origin = transform.position;
            for (int i = 0; i < count; i++)
            {
                float angleRad = (i * (360f / count) + 30f) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Cos(angleRad), 0f, Mathf.Sin(angleRad));
                Vector3 spawnPos = origin + dir * 2.2f;

                GameObject stormGo;
                if (definition.SandstormHazardPrefab != null)
                {
                    stormGo = Instantiate(definition.SandstormHazardPrefab, spawnPos, Quaternion.identity);
                }
                else
                {
                    stormGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    stormGo.transform.position = spawnPos;
                    stormGo.transform.localScale = new Vector3(2.4f, 1.4f, 2.4f);
                    Collider col = stormGo.GetComponent<Collider>();
                    if (col != null) Destroy(col);
                    stormGo.AddComponent<SandstormHazard>();
                }

                stormGo.name = $"PLACEHOLDER_Hazard_Sandstorm_{i + 1:D2}";
                SandstormHazard hazard = stormGo.GetComponent<SandstormHazard>();
                if (hazard == null)
                {
                    hazard = stormGo.AddComponent<SandstormHazard>();
                }

                hazard.Initialize(spawnPos, dir);
                spawnedSandstorms.Add(hazard);
            }
        }

        /// <summary>
        /// Sand Colossus Buried Summoning: burrows underground (invulnerable & immobile) and summons
        /// up to BuriedSummonCount (default 4) random units from the Act II ordinary roster.
        /// </summary>
        public int TryCastBuriedSummoning()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive || isBuried) return 0;

            isBuried = true;
            buriedRemainingTimer = definition.BuriedDuration;
            buriedSummonCastCount++;
            enemyBase.SetInvulnerable(true);

            if (enemyBase.Movement != null)
            {
                enemyBase.Movement.StopMovement();
            }

            if (buriedVisualTransform != null)
            {
                Vector3 lp = buriedVisualTransform.localPosition;
                buriedVisualTransform.localPosition = new Vector3(lp.x, originalVisualLocalY - 0.85f, lp.z);
            }

            if (ownerSpawner == null) ownerSpawner = FindAnyObjectByType<EnemySpawner>();
            if (ownerSpawner == null || enemyBase.AssignedPath == null) return 0;

            int summonCount = definition.BuriedSummonCount;
            float baseDist = enemyBase.Movement != null ? enemyBase.Movement.PathProgressDistance : 0f;
            float maxDist = Mathf.Max(0.1f, enemyBase.AssignedPath.TotalLength - 0.5f);
            WaveManager wm = FindAnyObjectByType<WaveManager>();

            int spawned = 0;
            for (int i = 0; i < summonCount; i++)
            {
                EnemyTypeId chosenType = ActIIOrdinarySummonPool[UnityEngine.Random.Range(0, ActIIOrdinarySummonPool.Length)];
                float offset = (i - (summonCount - 1) * 0.5f) * 0.65f;
                float spawnDist = Mathf.Clamp(baseDist + offset, 0.1f, maxDist);

                EnemyBase unit = ownerSpawner.SpawnSummonedEnemy(
                    chosenType,
                    enemyBase.AssignedPath,
                    enemyBase.AssignedSpawnId,
                    spawnDist,
                    enemyBase.OriginWaveIndex);

                if (unit != null)
                {
                    spawned++;
                    buriedSummonedUnits.Add(unit);
                    if (enemyBase.BelongsToWave && wm != null)
                    {
                        wm.RegisterSummonedWaveEnemy(unit);
                    }
                }
            }

            Debug.Log($"[SandColossus] Buried Summoning activated: invulnerable for {definition.BuriedDuration:F1}s, summoned {spawned} Act II units.");
            return spawned;
        }

        public void FinishBuriedSummoning()
        {
            if (!isBuried) return;
            isBuried = false;
            buriedRemainingTimer = 0f;

            if (enemyBase != null)
            {
                enemyBase.SetInvulnerable(false);
                if (enemyBase.IsAlive && enemyBase.Movement != null)
                {
                    enemyBase.Movement.ResumeMovement();
                }
            }

            if (buriedVisualTransform != null)
            {
                Vector3 lp = buriedVisualTransform.localPosition;
                buriedVisualTransform.localPosition = new Vector3(lp.x, originalVisualLocalY, lp.z);
            }
        }

        /// <summary>
        /// Sand Colossus Crushing Sand Bolt: hits nearest tower within CrushingBoltRange for damage + attack-rate slow debuff.
        /// </summary>
        public TowerBase TryCastCrushingSandBolt()
        {
            if (definition == null || enemyBase == null || !enemyBase.IsAlive || isBuried) return null;

            float rangeSqr = definition.CrushingBoltRange * definition.CrushingBoltRange;
            TowerBase target = FindNearestValidTower(rangeSqr);
            if (target == null) return null;

            float dmg = definition.CrushingBoltDamage;
            CfBarrackTower barrack = target.GetComponent<CfBarrackTower>();
            if (barrack != null && barrack.IsAlive)
            {
                barrack.TakeDamage(dmg);
            }

            TowerCombatController combat = target.GetComponent<TowerCombatController>();
            if (combat != null)
            {
                combat.ApplyTemporaryAttackSlow(definition.CrushingBoltSlowMultiplier, definition.CrushingBoltSlowDuration);
            }

            crushingBoltCastCount++;
            lastCrushingBoltTarget = target;
            OnAnyCrushingSandBoltHit?.Invoke(
                this,
                target,
                dmg,
                definition.CrushingBoltSlowMultiplier,
                definition.CrushingBoltSlowDuration);

            Debug.Log($"[SandColossus] Crushing Sand Bolt hit '{target.name}' for {dmg} damage + {(1f - definition.CrushingBoltSlowMultiplier) * 100f:F0}% slow for {definition.CrushingBoltSlowDuration:F1}s.");
            return target;
        }

        private bool IsTowerValidAndInRange(TowerBase tower, float rangeSqr)
        {
            if (tower == null || !tower.isActiveAndEnabled || !tower.HasOccupiedCell) return false;
            CfBarrackTower barrack = tower.GetComponent<CfBarrackTower>();
            if (barrack != null && !barrack.IsAlive) return false;

            Vector3 diff = tower.transform.position - transform.position;
            float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
            return flatDistSqr <= rangeSqr;
        }

        private TowerBase FindNearestValidTower(float rangeSqr)
        {
            TowerBase[] allTowers = FindObjectsByType<TowerBase>(FindObjectsSortMode.None);
            TowerBase best = null;
            float bestDistSqr = float.MaxValue;
            Vector3 myPos = transform.position;

            for (int i = 0; i < allTowers.Length; i++)
            {
                TowerBase tower = allTowers[i];
                if (tower == null || !tower.isActiveAndEnabled || !tower.HasOccupiedCell) continue;

                CfBarrackTower barrack = tower.GetComponent<CfBarrackTower>();
                if (barrack != null && !barrack.IsAlive) continue;

                Vector3 diff = tower.transform.position - myPos;
                float flatDistSqr = diff.x * diff.x + diff.z * diff.z;
                if (flatDistSqr <= rangeSqr && flatDistSqr < bestDistSqr)
                {
                    bestDistSqr = flatDistSqr;
                    best = tower;
                }
            }

            return best;
        }
    }
}
