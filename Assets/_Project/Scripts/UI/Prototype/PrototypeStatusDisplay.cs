using UnityEngine;
using Crystalforge.Gameplay.Base;
using Crystalforge.Gameplay.Economy;
using Crystalforge.Gameplay.Level;
using Crystalforge.Gameplay.Towers;
using Crystalforge.Gameplay.Waves;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// Minimal placeholder prototype status overlay for CF_Prototype_Forest.
    /// Observes WaveManager, TowerPlacementController, PlayerBaseHealth, and LevelCompletionController
    /// in read-only mode to show Base HP, wave progress, victory/defeat state, and controls.
    /// Uses zero external assets or imported fonts; NOT a final HUD or menu system.
    /// </summary>
    public class PrototypeStatusDisplay : MonoBehaviour
    {
        [Header("Observed Prototype Systems")]
        [SerializeField] private WaveManager waveManager;
        [SerializeField] private TowerPlacementController placementController;
        [SerializeField] private PlayerBaseHealth playerBaseHealth;
        [SerializeField] private LevelCompletionController levelCompletion;
        [SerializeField] private CoinWallet coinWallet;

        [Header("Display Settings")]
        [SerializeField] private bool showOverlay = true;

        private GUIStyle titleStyle;
        private GUIStyle promptStyle;
        private GUIStyle controlsStyle;
        private GUIStyle bannerStyle;

        private CoinWallet subscribedWallet;
        private int displayedCoins;
        private string cachedCoinsSegment = "<color=#FFD54F><b>COINS: 0</b></color>";

        public bool ShowOverlay
        {
            get => showOverlay;
            set => showOverlay = value;
        }

        public int DisplayedCoins => displayedCoins;
        public string DisplayedCoinsText => $"COINS: {displayedCoins}";

        private void OnEnable()
        {
            ResolveFallbackReferences();
            SubscribeToWallet();
        }

        private void Start()
        {
            ResolveFallbackReferences();
            SubscribeToWallet();
        }

        private void OnDisable()
        {
            UnsubscribeFromWallet();
        }

        private void OnGUI()
        {
            if (GameplayHudPanelController.HasActiveInstance) return;
            if (!showOverlay || waveManager == null) return;

            ResolveFallbackReferences();
            if (subscribedWallet == null && coinWallet != null)
            {
                SubscribeToWallet();
            }

            EnsureStyles();

            float topBottomY = DrawTopWaveBanner();
            if (IsBaseDefeated())
            {
                DrawDefeatBanner(topBottomY + 8f);
            }
            else if (IsLevelVictory())
            {
                DrawVictoryBanner(topBottomY + 8f);
            }
            DrawBottomControlsBar();
        }

        private void ResolveFallbackReferences()
        {
            if (playerBaseHealth == null)
            {
                playerBaseHealth = PlayerBaseHealth.Instance;
            }

            if (levelCompletion == null)
            {
                levelCompletion = LevelCompletionController.Instance;
            }

            if (coinWallet == null)
            {
                coinWallet = CoinWallet.Instance;
            }
        }

        private void SubscribeToWallet()
        {
            if (coinWallet == null) return;

            if (subscribedWallet != coinWallet)
            {
                UnsubscribeFromWallet();
                subscribedWallet = coinWallet;
                subscribedWallet.OnBalanceChanged += HandleCoinsBalanceChanged;
                UpdateCachedCoinsText(subscribedWallet.CurrentCoins);
            }
        }

        private void UnsubscribeFromWallet()
        {
            if (subscribedWallet != null)
            {
                subscribedWallet.OnBalanceChanged -= HandleCoinsBalanceChanged;
                subscribedWallet = null;
            }
        }

        private void HandleCoinsBalanceChanged(int previousBalance, int newBalance)
        {
            UpdateCachedCoinsText(newBalance);
        }

        private void UpdateCachedCoinsText(int coins)
        {
            displayedCoins = coins;
            cachedCoinsSegment = $"<color=#FFD54F><b>COINS: {coins}</b></color>";
        }

        private bool IsBaseDefeated()
        {
            return (playerBaseHealth != null && playerBaseHealth.IsDefeated)
                || (levelCompletion != null && levelCompletion.IsDefeated)
                || waveManager.State == WaveManagerState.Defeated;
        }

        private bool IsLevelVictory()
        {
            if (IsBaseDefeated()) return false;
            return (levelCompletion != null && levelCompletion.IsVictory)
                || waveManager.State == WaveManagerState.AllWavesCompleted;
        }

        private void EnsureStyles()
        {
            int baseSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.020f), 13, 19);

            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    wordWrap = false
                };
                titleStyle.normal.textColor = Color.white;

                promptStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    wordWrap = false
                };
                promptStyle.normal.textColor = Color.white;

                controlsStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    richText = true,
                    wordWrap = false
                };
                controlsStyle.normal.textColor = new Color(0.88f, 0.92f, 0.88f, 1f);

                bannerStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    richText = true,
                    wordWrap = false
                };
                bannerStyle.normal.textColor = Color.white;
            }

            titleStyle.fontSize = baseSize;
            promptStyle.fontSize = Mathf.Max(13, baseSize - 1);
            controlsStyle.fontSize = Mathf.Max(12, baseSize - 2);
            bannerStyle.fontSize = Mathf.Clamp(baseSize + 6, 18, 28);
        }

        private float DrawTopWaveBanner()
        {
            float width = Mathf.Clamp(Screen.width * 0.92f, 820f, 1180f);
            float height = Mathf.Clamp(Screen.height * 0.095f, 58f, 76f);
            float x = (Screen.width - width) * 0.5f;
            float y = 10f;

            Rect panel = new Rect(x, y, width, height);
            DrawDarkBox(panel, 0.78f);

            int waveNum = waveManager.CurrentWaveNumber;
            int totalWaves = waveManager.TotalWaves;
            string waveLabel = waveNum > 0 ? $"Wave {waveNum}/{totalWaves}" : $"Wave 0/{totalWaves}";
            string stateLabel = FormatStateLabel();
            int towers = placementController != null ? placementController.PlacedTowerCount : 0;
            string hpSegment = FormatBaseHpLabel();

            string topLine = $"<b>CRYSTALFORGE [PROTOTYPE]</b>  |  {hpSegment}  |  {cachedCoinsSegment}  |  <b>{waveLabel}</b>  |  State: {stateLabel}  |  Towers: {towers}";
            string promptLine = BuildActionPrompt();

            Rect topRect = new Rect(x + 12f, y + 4f, width - 24f, height * 0.48f);
            Rect bottomRect = new Rect(x + 12f, y + height * 0.48f, width - 24f, height * 0.46f);

            GUI.Label(topRect, topLine, titleStyle);
            GUI.Label(bottomRect, promptLine, promptStyle);

            return y + height;
        }

        private void DrawDefeatBanner(float y)
        {
            float width = Mathf.Clamp(Screen.width * 0.44f, 380f, 540f);
            float height = Mathf.Clamp(Screen.height * 0.068f, 44f, 58f);
            float x = (Screen.width - width) * 0.5f;

            Rect banner = new Rect(x, y, width, height);
            Color prev = GUI.color;
            GUI.color = new Color(0.24f, 0.04f, 0.04f, 0.88f);
            GUI.DrawTexture(banner, Texture2D.whiteTexture);
            GUI.color = prev;

            int maxHp = playerBaseHealth != null ? playerBaseHealth.MaxHp : 20;
            int curHp = playerBaseHealth != null ? playerBaseHealth.CurrentHp : 0;
            GUI.Label(banner, $"<color=#FF4D4D><b>BASE DEFEATED</b></color>   <color=#FFCCCC>(BASE HP: {curHp} / {maxHp})</color>", bannerStyle);
        }

        private void DrawVictoryBanner(float y)
        {
            float width = Mathf.Clamp(Screen.width * 0.50f, 420f, 620f);
            float height = Mathf.Clamp(Screen.height * 0.068f, 44f, 58f);
            float x = (Screen.width - width) * 0.5f;

            Rect banner = new Rect(x, y, width, height);
            Color prev = GUI.color;
            GUI.color = new Color(0.05f, 0.22f, 0.10f, 0.88f);
            GUI.DrawTexture(banner, Texture2D.whiteTexture);
            GUI.color = prev;

            int finalWave = GetDisplayFinalWave();
            int totalWaves = waveManager.TotalWaves;
            GUI.Label(banner, $"<color=#66FF99><b>LEVEL COMPLETED</b></color>   <color=#FFF0B3>(Final Wave: {finalWave} / {totalWaves})</color>", bannerStyle);
        }

        private void DrawBottomControlsBar()
        {
            float width = Mathf.Clamp(Screen.width * 0.86f, 760f, 1120f);
            float height = Mathf.Clamp(Screen.height * 0.050f, 32f, 42f);
            float x = (Screen.width - width) * 0.5f;
            float y = Screen.height - height - 10f;

            Rect bar = new Rect(x, y, width, height);
            DrawDarkBox(bar, 0.74f);

            if (IsBaseDefeated())
            {
                GUI.Label(bar, "<color=#FF7777><b>BASE DEFEATED</b>  |  Wave & tower controls locked (active enemies & towers preserved for inspection)</color>", controlsStyle);
                return;
            }

            if (IsLevelVictory())
            {
                int finalWave = GetDisplayFinalWave();
                GUI.Label(bar, $"<color=#88EEAA><b>LEVEL COMPLETED</b>  |  Final Wave {finalWave}/{waveManager.TotalWaves} cleared — wave spawning locked (arena & towers preserved)</color>", controlsStyle);
                return;
            }

            bool placing = placementController != null && placementController.IsPlacing;
            string placementText;
            if (placing)
            {
                TowerDefinition sel = placementController.SelectedDefinition;
                int cost = sel != null ? sel.PurchaseCost : 0;
                string label = sel != null ? sel.DisplayName : "Tower";
                if (placementController.CanAffordSelectedTower)
                {
                    placementText = $"<color=#55FF88><b>PLACING {label}</b> (Cost: {cost} | LMB: Place | RMB/Esc: Cancel)</color>";
                }
                else
                {
                    placementText = $"<color=#FF6B6B><b>INSUFFICIENT COINS: {label}</b> (Need {cost} | RMB/Esc: Cancel)</color>";
                }
            }
            else
            {
                int basicCost = (placementController != null && placementController.DefaultTowerDefinition != null)
                    ? placementController.DefaultTowerDefinition.PurchaseCost
                    : 0;
                int archerCost = (placementController != null && placementController.ArcherTowerDefinition != null)
                    ? placementController.ArcherTowerDefinition.PurchaseCost
                    : 0;
                int cannonCost = (placementController != null && placementController.CannonTowerDefinition != null)
                    ? placementController.CannonTowerDefinition.PurchaseCost
                    : 0;
                int barrackCost = (placementController != null && placementController.BarrackTowerDefinition != null)
                    ? placementController.BarrackTowerDefinition.PurchaseCost
                    : 0;
                string basicLabel = basicCost > 0 ? $"<b>[B]</b> Basic ({basicCost})" : "<b>[B]</b> Basic";
                string archerLabel = placementController != null && placementController.ArcherTowerDefinition != null
                    ? (archerCost > 0 ? $"  |  <b>[A]</b> Archer ({archerCost})" : "  |  <b>[A]</b> Archer")
                    : string.Empty;
                string cannonLabel = placementController != null && placementController.CannonTowerDefinition != null
                    ? (cannonCost > 0 ? $"  |  <b>[C]</b> Cannon ({cannonCost})" : "  |  <b>[C]</b> Cannon")
                    : string.Empty;
                string barrackLabel = placementController != null && placementController.BarrackTowerDefinition != null
                    ? (barrackCost > 0 ? $"  |  <b>[K]</b> Barrack ({barrackCost})" : "  |  <b>[K]</b> Barrack")
                    : string.Empty;
                placementText = basicLabel + archerLabel + cannonLabel + barrackLabel;
            }

            string line = $"{placementText}  |  <b>[Space / N]</b> Next Wave  |  <b>[R]</b> Restart";
            GUI.Label(bar, line, controlsStyle);
        }

        private int GetDisplayFinalWave()
        {
            if (levelCompletion != null && levelCompletion.FinalWaveNumber > 0)
            {
                return levelCompletion.FinalWaveNumber;
            }
            return waveManager.TotalWaves > 0 ? waveManager.TotalWaves : waveManager.CurrentWaveNumber;
        }

        private string FormatBaseHpLabel()
        {
            if (playerBaseHealth == null)
            {
                return "<color=#7AD8FF><b>BASE HP: -- / --</b></color>";
            }

            int hp = playerBaseHealth.CurrentHp;
            int max = playerBaseHealth.MaxHp;
            float ratio = max > 0 ? (float)hp / max : 0f;

            string colorHex;
            if (playerBaseHealth.IsDefeated || ratio <= 0.25f)
            {
                colorHex = "#FF5555";
            }
            else if (ratio <= 0.55f)
            {
                colorHex = "#FFD166";
            }
            else
            {
                colorHex = "#7AD8FF";
            }

            return $"<color={colorHex}><b>BASE HP: {hp} / {max}</b></color>";
        }

        private string FormatStateLabel()
        {
            if (IsBaseDefeated())
            {
                return "<color=#FF5555>Defeated</color>";
            }

            if (IsLevelVictory())
            {
                return "<color=#66FF99>Victory</color>";
            }

            switch (waveManager.State)
            {
                case WaveManagerState.NotStarted:
                    return "<color=#88EE99>Ready</color>";
                case WaveManagerState.InProgress:
                    return "<color=#FFD966>In Progress</color>";
                case WaveManagerState.WaveCompleted:
                    return "<color=#5CE1FF>Wave Complete</color>";
                case WaveManagerState.AllWavesCompleted:
                    return "<color=#66FF99>Victory</color>";
                case WaveManagerState.Defeated:
                    return "<color=#FF5555>Defeated</color>";
                default:
                    return waveManager.State.ToString();
            }
        }

        private string BuildActionPrompt()
        {
            if (IsBaseDefeated())
            {
                return "<color=#FF6B6B>BASE DEFEATED — Gameplay halted; spawning, movement, and tower combat stopped</color>";
            }

            if (IsLevelVictory())
            {
                int finalWave = GetDisplayFinalWave();
                return $"<color=#FFE066>LEVEL COMPLETED — Final Wave {finalWave}/{waveManager.TotalWaves} cleared! Arena & towers preserved for inspection</color>";
            }

            switch (waveManager.State)
            {
                case WaveManagerState.NotStarted:
                    return "<color=#66FF88>Press [SPACE] or [N] to Start Wave 1</color>";

                case WaveManagerState.InProgress:
                    string spawnNote = waveManager.IsSpawningCurrentWave ? "Spawning..." : "All Spawned";
                    return $"<color=#FFE082>{spawnNote}   |   Active: {waveManager.CurrentWaveActiveCount}   |   Resolved: {waveManager.CurrentWaveResolvedCount}/{waveManager.CurrentWaveExpectedCount}</color>";

                case WaveManagerState.WaveCompleted:
                    return $"<color=#5CE1FF>Wave {waveManager.CurrentWaveNumber} Completed!   Press [SPACE] or [N] to Start Wave {waveManager.CurrentWaveNumber + 1}</color>";

                case WaveManagerState.AllWavesCompleted:
                    return $"<color=#FFE066>LEVEL COMPLETED — Final Wave {waveManager.TotalWaves}/{waveManager.TotalWaves} cleared!</color>";

                default:
                    return string.Empty;
            }
        }

        private static void DrawDarkBox(Rect rect, float alpha)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0.06f, 0.09f, 0.08f, alpha);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
