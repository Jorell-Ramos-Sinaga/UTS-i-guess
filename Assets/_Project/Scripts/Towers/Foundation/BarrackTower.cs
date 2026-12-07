using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Combat;
using Crystalforge.Gameplay.Enemies;
using Crystalforge.Gameplay.Map;

namespace Crystalforge.Gameplay.Towers
{
    /// <summary>
    /// Barrack Tower Level 1 controller.
    /// Occupies a valid Path cell, physically obstructs enemies via IPathObstruction, has independent HP,
    /// manages up to 3 active BarrackSoldier units with an accumulated regeneration timer (pauses while full,
    /// resumes without resetting when a slot opens), displays placeholder HP + soldier count, and leaves
    /// surviving soldiers alive with their original guard radius if the Barrack is destroyed.
    /// </summary>
    public class BarrackTower : PathTowerBehaviorBase
    {
        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");

        [Header("Barrack Stats (Provisional Prototype Defaults — NOT Final Balance)")]
        [Min(1f)]
        [SerializeField] private float maxHp = 60f;
        [Min(0.5f)]
        [SerializeField] private float guardRadius = 4f;
        [Min(1)]
        [SerializeField] private int maxActiveSoldiers = 3;
        [Min(0)]
        [SerializeField] private int initialSoldierCount = 1;
        [Min(0.5f)]
        [SerializeField] private float soldierRegenInterval = 8f;
        [Min(0.2f)]
        [SerializeField] private float blockRadius = 0.95f;

        [Header("Soldier Stats (Provisional Prototype Defaults — NOT Final Balance)")]
        [SerializeField] private GameObject soldierPrefab;
        [Min(1f)]
        [SerializeField] private float soldierHp = 20f;
        [Min(0.1f)]
        [SerializeField] private float soldierMeleeDamage = 3f;
        [Min(0.05f)]
        [SerializeField] private float soldierAttackInterval = 1.2f;
        [Min(0.2f)]
        [SerializeField] private float soldierMeleeRange = 1f;
        [Min(0.2f)]
        [SerializeField] private float soldierMoveSpeed = 3.5f;

        [Header("Placeholder Visual & Status Label")]
        [SerializeField] private TextMesh statusLabel;
        [SerializeField] private Color hitFlashColor = Color.white;
        [SerializeField] private float hitFlashDuration = 0.10f;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private float currentHp = 60f;
        [SerializeField] private float accumulatedRegenTimer;
        [SerializeField] private int activeSoldierCount;
        [SerializeField] private int currentBarrackLevel = 1;
        [SerializeField] private bool isAlive;

        private readonly List<BarrackSoldier> activeSoldiers = new List<BarrackSoldier>();
        private TowerBase towerBase;
        private ArenaGrid arenaGrid;
        private TowerPlacementController placementController;
        private Transform soldierContainer;
        private Renderer[] cachedRenderers;
        private MaterialPropertyBlock hitFlashBlock;
        private Coroutine hitFlashCoroutine;
        private int totalSoldiersSpawned;
        private bool isInitialized;

        public override float MaxHp => maxHp;
        public override float CurrentHp => currentHp;
        public override int CurrentLevel => currentBarrackLevel;
        public override bool IsInitialized => isInitialized;
        public float GuardRadius => guardRadius;
        public int MaxActiveSoldiers => maxActiveSoldiers;
        public int InitialSoldierCount => initialSoldierCount;
        public float SoldierRegenInterval => soldierRegenInterval;
        public float AccumulatedRegenTimer => accumulatedRegenTimer;
        public bool IsRegenTimerRunning => isInitialized && IsAlive && !PlayerBaseHealth.IsAnyBaseDefeated && activeSoldiers.Count < maxActiveSoldiers;
        public IReadOnlyList<BarrackSoldier> ActiveSoldiers => activeSoldiers;
        public int ActiveSoldierCount => activeSoldiers.Count;
        public float SoldierHp => soldierHp;
        public float SoldierMeleeDamage => soldierMeleeDamage;
        public float SoldierAttackInterval => soldierAttackInterval;
        public float SoldierMeleeRange => soldierMeleeRange;
        public float SoldierMoveSpeed => soldierMoveSpeed;
        public string StatusLabelText => statusLabel != null ? statusLabel.text : string.Empty;

        public override bool IsAlive => isAlive && currentHp > 0f;
        public override ObstructionKind Kind => ObstructionKind.Barrack;
        public override Vector3 Position => transform.position;
        public override float BlockRadius => blockRadius;

        public event Action<BarrackTower, float> OnDamaged;
        public event Action<BarrackTower> OnDestroyed;
        public event Action<BarrackTower, BarrackSoldier> OnSoldierSpawned;

        private void Awake()
        {
            towerBase = GetComponent<TowerBase>();
            cachedRenderers = GetComponentsInChildren<Renderer>(true);
            if (statusLabel == null)
            {
                statusLabel = GetComponentInChildren<TextMesh>(true);
            }
        }

        private void OnEnable()
        {
            if (isInitialized && IsAlive)
            {
                PathObstructionRegistry.Register(this);
            }
        }

        private void OnDisable()
        {
            PathObstructionRegistry.Unregister(this);
        }

        /// <summary>
        /// Applies configurable Barrack and Soldier prototype stats from TowerDefinition and deploys initial garrison.
        /// Called once when the Barrack is placed on a valid Path cell.
        /// </summary>
        public void InitializeFromPlacement(
            TowerDefinition definition,
            ArenaGrid grid,
            TowerPlacementController ownerPlacementController)
        {
            arenaGrid = grid;
            placementController = ownerPlacementController;

            if (definition != null && definition.IsBarrackTower)
            {
                BarrackConfig cfg = definition.BarrackSettings;
                maxHp = Mathf.Max(1f, cfg.barrackMaxHp);
                guardRadius = Mathf.Max(0.5f, cfg.guardRadius);
                maxActiveSoldiers = Mathf.Max(1, cfg.maxActiveSoldiers);
                initialSoldierCount = Mathf.Clamp(cfg.initialSoldierCount, 0, maxActiveSoldiers);
                soldierRegenInterval = Mathf.Max(0.5f, cfg.soldierRegenInterval);
                soldierHp = Mathf.Max(1f, cfg.soldierMaxHp);
                soldierMeleeDamage = Mathf.Max(0.1f, cfg.soldierMeleeDamage);
                soldierAttackInterval = Mathf.Max(0.05f, cfg.soldierAttackInterval);
                soldierMeleeRange = Mathf.Max(0.2f, cfg.soldierMeleeRange);
                soldierMoveSpeed = Mathf.Max(0.2f, cfg.soldierMoveSpeed);
                if (cfg.soldierPrefab != null)
                {
                    soldierPrefab = cfg.soldierPrefab;
                }
            }

            currentHp = maxHp;
            accumulatedRegenTimer = 0f;
            totalSoldiersSpawned = 0;
            isAlive = true;
            isInitialized = true;
            activeSoldiers.Clear();
            activeSoldierCount = 0;

            EnsureSoldierContainer();
            PathObstructionRegistry.Register(this);

            // Deploy initial garrison up to initialSoldierCount (never exceeding maxActiveSoldiers)
            int toSpawn = Mathf.Clamp(initialSoldierCount, 0, maxActiveSoldiers);
            for (int i = 0; i < toSpawn; i++)
            {
                SpawnSoldierInternal(i);
            }

            RefreshStatusLabel();
        }

        /// <summary>
        /// Applies upgraded Barrack & Soldier stats from TowerDefinition upgrade tiers without resetting
        /// accumulated regen progress or full-healing prior damage taken.
        /// </summary>
        public void ApplyUpgradeConfig(BarrackConfig upgradedCfg, int newLevel)
        {
            if (!IsAlive) return;

            currentBarrackLevel = Mathf.Max(1, newLevel);

            float newMaxHp = Mathf.Max(1f, upgradedCfg.barrackMaxHp);
            float hpDelta = Mathf.Max(0f, newMaxHp - maxHp);
            maxHp = newMaxHp;
            currentHp = Mathf.Min(maxHp, currentHp + hpDelta);

            guardRadius = Mathf.Max(0.5f, upgradedCfg.guardRadius);
            maxActiveSoldiers = Mathf.Max(1, upgradedCfg.maxActiveSoldiers);
            soldierRegenInterval = Mathf.Max(0.5f, upgradedCfg.soldierRegenInterval);
            soldierHp = Mathf.Max(1f, upgradedCfg.soldierMaxHp);
            soldierMeleeDamage = Mathf.Max(0.1f, upgradedCfg.soldierMeleeDamage);
            soldierAttackInterval = Mathf.Max(0.05f, upgradedCfg.soldierAttackInterval);
            soldierMeleeRange = Mathf.Max(0.2f, upgradedCfg.soldierMeleeRange);
            soldierMoveSpeed = Mathf.Max(0.2f, upgradedCfg.soldierMoveSpeed);

            for (int i = 0; i < activeSoldiers.Count; i++)
            {
                if (activeSoldiers[i] != null && activeSoldiers[i].IsAlive)
                {
                    activeSoldiers[i].ApplyUpgradeStats(upgradedCfg);
                }
            }

            RefreshStatusLabel();
        }

        /// <summary>
        /// Applies incoming enemy damage to the Barrack building.
        /// When HP reaches zero, destroys the Barrack while preserving all surviving soldiers.
        /// </summary>
        public override float TakeDamage(float amount)
        {
            if (!IsAlive || amount <= 0f) return 0f;

            float previous = currentHp;
            currentHp = Mathf.Max(0f, currentHp - amount);
            float applied = previous - currentHp;
            if (applied <= 0f) return 0f;

            RefreshStatusLabel();
            OnDamaged?.Invoke(this, applied);

            if (currentHp <= 0f)
            {
                DestroyBarrack();
                return applied;
            }

            if (isActiveAndEnabled)
            {
                TriggerHitFlash();
            }

            return applied;
        }

        private void Update()
        {
            if (!isInitialized || !IsAlive) return;
            if (towerBase != null && !towerBase.HasOccupiedCell) return;
            if (PlayerBaseHealth.IsAnyBaseDefeated) return;

            // Prune any null references defensively without resetting regen timer
            for (int i = activeSoldiers.Count - 1; i >= 0; i--)
            {
                if (activeSoldiers[i] == null || !activeSoldiers[i].IsAlive)
                {
                    activeSoldiers.RemoveAt(i);
                }
            }
            activeSoldierCount = activeSoldiers.Count;

            // Accumulated regeneration timer:
            // - Runs ONLY while activeSoldiers < maxActiveSoldiers.
            // - Pauses (without resetting!) when full.
            // - Resumes with its accumulated progress when a slot opens.
            if (activeSoldiers.Count < maxActiveSoldiers)
            {
                accumulatedRegenTimer += Time.deltaTime;
                if (accumulatedRegenTimer >= soldierRegenInterval)
                {
                    accumulatedRegenTimer -= soldierRegenInterval;
                    SpawnSoldierInternal(totalSoldiersSpawned);
                }
            }
        }

        private BarrackSoldier SpawnSoldierInternal(int slotHint)
        {
            if (!IsAlive) return null;
            if (activeSoldiers.Count >= maxActiveSoldiers) return null;
            if (soldierPrefab == null)
            {
                Debug.LogError($"[BarrackTower] {name}: soldierPrefab is not assigned.");
                return null;
            }

            EnsureSoldierContainer();

            float angleDeg = (slotHint % Mathf.Max(1, maxActiveSoldiers)) * (360f / Mathf.Max(1, maxActiveSoldiers));
            float rad = angleDeg * Mathf.Deg2Rad;
            float spawnDist = Mathf.Min(1.25f, guardRadius * 0.45f);
            Vector3 spawnPos = new Vector3(
                transform.position.x + Mathf.Cos(rad) * spawnDist,
                0f,
                transform.position.z + Mathf.Sin(rad) * spawnDist);

            // Spawn under independent container so destroying the Barrack NEVER destroys surviving soldiers.
            GameObject soldierGo = Instantiate(soldierPrefab, spawnPos, Quaternion.identity, soldierContainer);
            totalSoldiersSpawned++;
            soldierGo.name = $"{name}_Soldier_{totalSoldiersSpawned:D2}";

            BarrackSoldier soldier = soldierGo.GetComponent<BarrackSoldier>();
            if (soldier == null)
            {
                Debug.LogError($"[BarrackTower] Soldier prefab '{soldierPrefab.name}' is missing BarrackSoldier.");
                Destroy(soldierGo);
                return null;
            }

            soldier.Initialize(
                transform.position,
                guardRadius,
                slotHint % Mathf.Max(1, maxActiveSoldiers),
                soldierHp,
                soldierMeleeDamage,
                soldierAttackInterval,
                soldierMeleeRange,
                soldierMoveSpeed);

            activeSoldiers.Add(soldier);
            activeSoldierCount = activeSoldiers.Count;
            soldier.OnDied += HandleSoldierDied;

            RefreshStatusLabel();
            OnSoldierSpawned?.Invoke(this, soldier);
            return soldier;
        }

        private void HandleSoldierDied(BarrackSoldier soldier)
        {
            if (soldier != null)
            {
                soldier.OnDied -= HandleSoldierDied;
                activeSoldiers.Remove(soldier);
            }

            activeSoldierCount = activeSoldiers.Count;
            // Intentionally do NOT reset accumulatedRegenTimer when a soldier dies.
            RefreshStatusLabel();
        }

        private void DestroyBarrack()
        {
            if (!isAlive) return;
            isAlive = false;
            currentHp = 0f;

            PathObstructionRegistry.Unregister(this);

            // Detach all surviving soldiers so they remain alive, keep their original guardRadius,
            // and never expect regeneration from this destroyed Barrack.
            for (int i = 0; i < activeSoldiers.Count; i++)
            {
                BarrackSoldier soldier = activeSoldiers[i];
                if (soldier == null) continue;
                soldier.OnDied -= HandleSoldierDied;
                soldier.NotifyBarrackDestroyed();
            }

            // Free the occupied Path grid cell and notify TowerPlacementController
            if (towerBase != null && towerBase.HasOccupiedCell)
            {
                if (arenaGrid != null)
                {
                    arenaGrid.SetCellOccupied(towerBase.OccupiedCoordinate, false);
                }
                if (placementController != null)
                {
                    placementController.UnregisterDestroyedTower(towerBase);
                }
            }

            Material popMat = (cachedRenderers != null && cachedRenderers.Length > 0 && cachedRenderers[0] != null)
                ? cachedRenderers[0].sharedMaterial
                : null;
            PlaceholderDeathPop.Spawn(transform.position + Vector3.up * 0.6f, popMat);

            Debug.Log($"[BarrackTower] {name} destroyed! Surviving soldiers ({activeSoldiers.Count}) remain active in guard radius {guardRadius}.");
            OnDestroyed?.Invoke(this);

            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void RefreshStatusLabel()
        {
            if (statusLabel == null) return;
            int hpInt = Mathf.CeilToInt(currentHp);
            int maxInt = Mathf.CeilToInt(maxHp);
            string levelPrefix = currentBarrackLevel > 1 ? $"LV{currentBarrackLevel} " : string.Empty;
            statusLabel.text = $"BARRACK {levelPrefix}{hpInt}/{maxInt}\nSOLDIERS {activeSoldiers.Count}/{maxActiveSoldiers}";

            float ratio = maxHp > 0f ? currentHp / maxHp : 0f;
            statusLabel.color = ratio <= 0.30f
                ? new Color(1.0f, 0.35f, 0.35f, 1f)
                : new Color(0.85f, 0.94f, 1.0f, 1f);
        }

        private void EnsureSoldierContainer()
        {
            if (soldierContainer != null) return;
            GameObject existing = GameObject.Find("GameplaySystems/BarrackSoldiers");
            if (existing != null)
            {
                soldierContainer = existing.transform;
                return;
            }

            GameObject systems = GameObject.Find("GameplaySystems");
            GameObject go = new GameObject("BarrackSoldiers");
            if (systems != null)
            {
                go.transform.SetParent(systems.transform, false);
            }
            soldierContainer = go.transform;
        }

        private void TriggerHitFlash()
        {
            if (cachedRenderers == null || cachedRenderers.Length == 0) return;
            if (hitFlashCoroutine != null) StopCoroutine(hitFlashCoroutine);
            hitFlashCoroutine = StartCoroutine(HitFlashRoutine());
        }

        private IEnumerator HitFlashRoutine()
        {
            hitFlashBlock ??= new MaterialPropertyBlock();
            hitFlashBlock.SetColor(BaseColorPropertyId, hitFlashColor);
            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                if (cachedRenderers[i] != null && cachedRenderers[i].GetComponent<TextMesh>() == null)
                {
                    cachedRenderers[i].SetPropertyBlock(hitFlashBlock);
                }
            }

            yield return new WaitForSeconds(hitFlashDuration);

            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                if (cachedRenderers[i] != null && cachedRenderers[i].GetComponent<TextMesh>() == null)
                {
                    cachedRenderers[i].SetPropertyBlock(null);
                }
            }
            hitFlashCoroutine = null;
        }
    }
}
