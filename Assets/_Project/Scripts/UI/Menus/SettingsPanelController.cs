using UnityEngine;
using UnityEngine.UI;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// uGUI Settings / Options panel controller built with sprites from ui_sheet.png & ui_sheet_2.png.
    /// Syncs bi-directionally with GameSettingsService for Sound, Music, Mute toggles, Fullscreen,
    /// Language (English / Bahasa Indonesia), Camera Sensitivity, Screen Shake / VFX, and FPS Cap.
    /// </summary>
    public class SettingsPanelController : MonoBehaviour
    {
        [Header("Sprites (from ui_sheet & ui_sheet_2)")]
        [SerializeField] private Sprite soundOnSprite;
        [SerializeField] private Sprite musicOnSprite;
        [SerializeField] private Sprite mutedSprite;
        [SerializeField] private Sprite toggleOnSprite;
        [SerializeField] private Sprite toggleOffSprite;

        [Header("Header & Audio Controls")]
        [SerializeField] private Text headerText;
        [SerializeField] private Slider sfxSlider;
        [SerializeField] private Text sfxValueText;
        [SerializeField] private Image sfxMuteIcon;
        [SerializeField] private Button sfxMuteButton;

        [SerializeField] private Slider musicSlider;
        [SerializeField] private Text musicValueText;
        [SerializeField] private Image musicMuteIcon;
        [SerializeField] private Button musicMuteButton;

        [Header("Display, Language & Extra Controls")]
        [SerializeField] private Image fullscreenToggleImage;
        [SerializeField] private Button fullscreenToggleButton;
        [SerializeField] private Text fullscreenLabelText;

        [SerializeField] private Text languageValueText;
        [SerializeField] private Button languageCycleButton;
        [SerializeField] private Text languageLabelText;

        [SerializeField] private Slider cameraSensSlider;
        [SerializeField] private Text cameraSensValueText;
        [SerializeField] private Text cameraSensLabelText;

        [SerializeField] private Image vfxToggleImage;
        [SerializeField] private Button vfxToggleButton;
        [SerializeField] private Text vfxLabelText;

        [SerializeField] private Text fpsValueText;
        [SerializeField] private Button fpsCycleButton;
        [SerializeField] private Text fpsLabelText;

        [Header("Footer Buttons")]
        [SerializeField] private Button resetButton;
        [SerializeField] private Text resetButtonLabel;
        [SerializeField] private Button backButton;
        [SerializeField] private Text backButtonLabel;

        private MainMenuUIController ownerMenu;
        private bool isRefreshingUi;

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
            GameSettingsService.EnsureLoaded();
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
            if (sfxSlider != null)
            {
                sfxSlider.onValueChanged.RemoveAllListeners();
                sfxSlider.onValueChanged.AddListener(v =>
                {
                    if (isRefreshingUi) return;
                    GameSettingsService.SfxVolume = v;
                    if (v > 0.01f && GameSettingsService.IsSfxMuted) GameSettingsService.IsSfxMuted = false;
                });
            }

            if (sfxMuteButton != null)
            {
                sfxMuteButton.onClick.RemoveAllListeners();
                sfxMuteButton.onClick.AddListener(() => GameSettingsService.IsSfxMuted = !GameSettingsService.IsSfxMuted);
            }

            if (musicSlider != null)
            {
                musicSlider.onValueChanged.RemoveAllListeners();
                musicSlider.onValueChanged.AddListener(v =>
                {
                    if (isRefreshingUi) return;
                    GameSettingsService.MusicVolume = v;
                    if (v > 0.01f && GameSettingsService.IsMusicMuted) GameSettingsService.IsMusicMuted = false;
                });
            }

            if (musicMuteButton != null)
            {
                musicMuteButton.onClick.RemoveAllListeners();
                musicMuteButton.onClick.AddListener(() => GameSettingsService.IsMusicMuted = !GameSettingsService.IsMusicMuted);
            }

            if (fullscreenToggleButton != null)
            {
                fullscreenToggleButton.onClick.RemoveAllListeners();
                fullscreenToggleButton.onClick.AddListener(() => GameSettingsService.IsFullscreen = !GameSettingsService.IsFullscreen);
            }

            if (languageCycleButton != null)
            {
                languageCycleButton.onClick.RemoveAllListeners();
                languageCycleButton.onClick.AddListener(() =>
                {
                    GameSettingsService.Language = GameSettingsService.Language == GameLanguage.English
                        ? GameLanguage.Indonesian
                        : GameLanguage.English;
                });
            }

            if (cameraSensSlider != null)
            {
                cameraSensSlider.onValueChanged.RemoveAllListeners();
                cameraSensSlider.onValueChanged.AddListener(v =>
                {
                    if (isRefreshingUi) return;
                    GameSettingsService.CameraSensitivity = v;
                });
            }

            if (vfxToggleButton != null)
            {
                vfxToggleButton.onClick.RemoveAllListeners();
                vfxToggleButton.onClick.AddListener(() => GameSettingsService.ScreenShakeEnabled = !GameSettingsService.ScreenShakeEnabled);
            }

            if (fpsCycleButton != null)
            {
                fpsCycleButton.onClick.RemoveAllListeners();
                fpsCycleButton.onClick.AddListener(CycleFrameRate);
            }

            if (resetButton != null)
            {
                resetButton.onClick.RemoveAllListeners();
                resetButton.onClick.AddListener(GameSettingsService.ResetToDefaults);
            }

            if (backButton != null)
            {
                backButton.onClick.RemoveAllListeners();
                backButton.onClick.AddListener(() =>
                {
                    GameSettingsService.Save();
                    if (ownerMenu == null) ownerMenu = FindAnyObjectByType<MainMenuUIController>();
                    if (ownerMenu != null) ownerMenu.CloseSettingsAndReturn();
                });
            }
        }

        private static void CycleFrameRate()
        {
            int cur = GameSettingsService.TargetFrameRate;
            int[] presets = GameSettingsService.FrameRatePresets;
            int nextIdx = 0;
            for (int i = 0; i < presets.Length; i++)
            {
                if (presets[i] == cur)
                {
                    nextIdx = (i + 1) % presets.Length;
                    break;
                }
            }
            GameSettingsService.TargetFrameRate = presets[nextIdx];
        }

        public void RefreshUiFromSettings()
        {
            isRefreshingUi = true;
            try
            {
                if (headerText != null) headerText.text = GameSettingsService.GetLocalized("OPTIONS", "PENGATURAN");

                if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(GameSettingsService.SfxVolume);
                if (sfxValueText != null)
                    sfxValueText.text = GameSettingsService.IsSfxMuted
                        ? GameSettingsService.GetLocalized("MUTED", "BISU")
                        : $"{Mathf.RoundToInt(GameSettingsService.SfxVolume * 100f)}%";
                if (sfxMuteIcon != null)
                    sfxMuteIcon.sprite = GameSettingsService.IsSfxMuted && mutedSprite != null ? mutedSprite : soundOnSprite;

                if (musicSlider != null) musicSlider.SetValueWithoutNotify(GameSettingsService.MusicVolume);
                if (musicValueText != null)
                    musicValueText.text = GameSettingsService.IsMusicMuted
                        ? GameSettingsService.GetLocalized("MUTED", "BISU")
                        : $"{Mathf.RoundToInt(GameSettingsService.MusicVolume * 100f)}%";
                if (musicMuteIcon != null)
                    musicMuteIcon.sprite = GameSettingsService.IsMusicMuted && mutedSprite != null ? mutedSprite : musicOnSprite;

                if (fullscreenToggleImage != null)
                    fullscreenToggleImage.sprite = GameSettingsService.IsFullscreen ? toggleOnSprite : toggleOffSprite;
                if (fullscreenLabelText != null)
                    fullscreenLabelText.text = GameSettingsService.GetLocalized("FULLSCREEN", "LAYAR PENUH");

                if (languageLabelText != null)
                    languageLabelText.text = GameSettingsService.GetLocalized("LANGUAGE", "BAHASA");
                if (languageValueText != null)
                    languageValueText.text = GameSettingsService.Language == GameLanguage.Indonesian ? "Bahasa Indonesia" : "English";

                if (cameraSensSlider != null) cameraSensSlider.SetValueWithoutNotify(GameSettingsService.CameraSensitivity);
                if (cameraSensValueText != null) cameraSensValueText.text = $"{GameSettingsService.CameraSensitivity:F2}x";
                if (cameraSensLabelText != null)
                    cameraSensLabelText.text = GameSettingsService.GetLocalized("CAMERA SPEED", "KECEPATAN KAMERA");

                if (vfxToggleImage != null)
                    vfxToggleImage.sprite = GameSettingsService.ScreenShakeEnabled ? toggleOnSprite : toggleOffSprite;
                if (vfxLabelText != null)
                    vfxLabelText.text = GameSettingsService.GetLocalized("SCREEN SHAKE / VFX", "EFEK GETAR / VFX");

                if (fpsLabelText != null)
                    fpsLabelText.text = GameSettingsService.GetLocalized("FPS LIMIT", "BATAS FPS");
                if (fpsValueText != null)
                    fpsValueText.text = GameSettingsService.TargetFrameRate <= 0
                        ? GameSettingsService.GetLocalized("Unlimited", "Tanpa Batas")
                        : $"{GameSettingsService.TargetFrameRate} FPS";

                if (resetButtonLabel != null)
                    resetButtonLabel.text = GameSettingsService.GetLocalized("RESET", "RESET");
                if (backButtonLabel != null)
                    backButtonLabel.text = GameSettingsService.GetLocalized("BACK", "KEMBALI");
            }
            finally
            {
                isRefreshingUi = false;
            }
        }
    }
}
