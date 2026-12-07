using System.Collections.Generic;
using UnityEngine;
using Crystalforge.Gameplay.Base;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Targetable stationary Crystal Anchor left behind when a CrystalAnchor enemy dies (40% initial HP).
    /// Until destroyed, grants a speed boost to enemies AHEAD on the path and a slight slow to enemies
    /// BEHIND on the path strictly based on PathProgress (NOT Euclidean distance).
    /// </summary>
    public class CrystalAnchorObject : MonoBehaviour
    {
        private EnemyBase enemyBase;
        private float anchorPathProgress;
        private float aheadSpeedBoost = 1.25f;
        private float behindSlowFraction = 0.15f;
        private float auraTickTimer;
        private int lastAheadBoostedCount;
        private int lastBehindSlowedCount;

        public EnemyBase AnchorEnemyBase => enemyBase;
        public float AnchorPathProgress => anchorPathProgress;
        public int LastAheadBoostedCount => lastAheadBoostedCount;
        public int LastBehindSlowedCount => lastBehindSlowedCount;
        public bool IsAlive => enemyBase != null && enemyBase.IsAlive;

        public void InitializeAnchor(
            EnemyBase anchorBase,
            float pathProgressAtDeath,
            float aheadBoost,
            float behindSlow)
        {
            enemyBase = anchorBase;
            anchorPathProgress = Mathf.Max(0f, pathProgressAtDeath);
            aheadSpeedBoost = Mathf.Max(1.05f, aheadBoost);
            behindSlowFraction = Mathf.Clamp(behindSlow, 0.05f, 0.5f);
            auraTickTimer = 0f;

            if (enemyBase != null && enemyBase.Movement != null)
            {
                enemyBase.Movement.StopMovement();
                enemyBase.Movement.enabled = false;
            }

            PulsePathProgressAura();
        }

        private void Update()
        {
            if (enemyBase == null || !enemyBase.IsAlive || PlayerBaseHealth.IsAnyBaseDefeated) return;

            auraTickTimer += Time.deltaTime;
            if (auraTickTimer >= 0.25f)
            {
                auraTickTimer = 0f;
                PulsePathProgressAura();
            }
        }

        /// <summary>
        /// Evaluates all living enemies strictly by PathProgress relative to AnchorPathProgress:
        /// ahead -> speed boost; behind -> slight slow.
        /// </summary>
        public void PulsePathProgressAura()
        {
            lastAheadBoostedCount = 0;
            lastBehindSlowedCount = 0;

            IReadOnlyList<EnemyBase> all = EnemyBase.ActiveEnemies;
            if (all == null || all.Count == 0) return;

            for (int i = 0; i < all.Count; i++)
            {
                EnemyBase e = all[i];
                if (e == null || !e.IsAlive || ReferenceEquals(e, enemyBase) || e.Movement == null) continue;
                if (e.GetComponent<CrystalAnchorObject>() != null) continue;

                float prog = e.PathProgress;
                if (prog > anchorPathProgress + 0.05f)
                {
                    e.Movement.ApplyTemporarySpeedBoost(aheadSpeedBoost, 0.6f);
                    lastAheadBoostedCount++;
                }
                else if (prog < anchorPathProgress - 0.05f)
                {
                    e.Movement.ApplyTemporarySlow(behindSlowFraction, 0.6f, 0.50f);
                    lastBehindSlowedCount++;
                }
            }
        }
    }
}
