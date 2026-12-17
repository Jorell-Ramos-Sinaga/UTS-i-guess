using UnityEngine;
using UnityEngine.UI;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// uGUI Help panel controller built with sprites from ui_sheet.png & ui_sheet_2.png.
    /// Displays localized gameplay instructions (controls, towers, waves, PCG, Gear & Endless)
    /// inside strict padded bounds with zero text overflow or asset overlap.
    /// </summary>
    public class HelpPanelController : MonoBehaviour
    {
        [Header("Header, Body & Footer")]
        [SerializeField] private Text headerText;
        [SerializeField] private Text bodyText;
        [SerializeField] private Button backButton;
        [SerializeField] private Text backButtonLabel;

        private MainMenuUIController ownerMenu;

        public void BindOwner(MainMenuUIController menu)
        {
            ownerMenu = menu;
        }

        private void Awake()
        {
            WireListeners();
        }

        private void OnEnable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshUiFromSettings;
            GameSettingsService.OnSettingsChanged += RefreshUiFromSettings;
            RefreshUiFromSettings();
        }

        private void OnDisable()
        {
            GameSettingsService.OnSettingsChanged -= RefreshUiFromSettings;
        }

        private void WireListeners()
        {
            if (backButton != null)
            {
                backButton.onClick.RemoveAllListeners();
                backButton.onClick.AddListener(() =>
                {
                    if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
                    if (ownerMenu != null) ownerMenu.ShowMainMenu();
                });
            }
        }

        public void RefreshUiFromSettings()
        {
            if (headerText != null)
            {
                headerText.text = GameSettingsService.GetLocalized("HELP & HOW TO PLAY", "BANTUAN & CARA BERMAIN");
            }

            if (bodyText != null)
            {
                bodyText.supportRichText = true;
                bodyText.lineSpacing = 1.18f;
                bodyText.text = GameSettingsService.GetLocalized(
                    "<color=#FFD97D><b>OBJECTIVE</b></color>\n" +
                    "Defend your Crystal Base across 3 Realms (Forest, Desert, Ice — 9 Campaign Maps) plus 4 Endless Modes.\n\n" +
                    "<color=#FFD97D><b>TOWERS & UPGRADES</b></color>\n" +
                    "Place Side Towers on buildable ground and Path Towers directly on enemy lanes. Upgrade towers Lv1–Lv5 during combat and invest permanent Gear in the Upgrade Shop.\n\n" +
                    "<color=#FFD97D><b>CONTROLS</b></color>\n" +
                    "• Left Click: Place or select towers\n" +
                    "• Mouse Wheel: Zoom camera in / out\n" +
                    "• A / D or Arrow Keys: Pan camera left / right\n" +
                    "• Speed Toggle: Cycle 1x → 1.5x → 2x simulation speed\n\n" +
                    "<color=#FFD97D><b>PROGRESSION & PCG</b></color>\n" +
                    "Earn 1–3 Stars per level for permanent Gear rewards. Weighted Wave PCG adapts dynamically, and Endless Modes feature rising sawtooth waves with procedural branching lanes.",
                    "<color=#FFD97D><b>TUJUAN</b></color>\n" +
                    "Lindungi Markas Kristal di 3 Alam (Hutan, Gurun, Es — 9 Peta Kampanye) ditambah 4 Mode Tanpa Batas (Endless).\n\n" +
                    "<color=#FFD97D><b>MENARA & PENINGKATAN</b></color>\n" +
                    "Bangun Menara Sisi di tanah kosong dan Menara Jalur langsung di lintasan musuh. Tingkatkan menara Lv1–Lv5 saat bertempur dan gunakan Gear permanen di Toko Upgrade.\n\n" +
                    "<color=#FFD97D><b>KONTROL</b></color>\n" +
                    "• Klik Kiri: Pasang atau pilih menara\n" +
                    "• Roda Mouse: Perbesar / perkecil kamera\n" +
                    "• A / D atau Panah: Geser kamera kiri / kanan\n" +
                    "• Tombol Kecepatan: Ubah kecepatan 1x → 1.5x → 2x\n\n" +
                    "<color=#FFD97D><b>PROGRESI & PCG</b></color>\n" +
                    "Raih 1–3 Bintang per level untuk hadiah Gear permanen. Gelombang PCG berbobot beradaptasi dinamis, dan Mode Endless menghadirkan gelombang bergerigi dengan jalur bercabang prosedural."
                );
            }

            if (backButtonLabel != null)
            {
                backButtonLabel.text = GameSettingsService.GetLocalized("BACK", "KEMBALI");
            }
        }
    }
}
