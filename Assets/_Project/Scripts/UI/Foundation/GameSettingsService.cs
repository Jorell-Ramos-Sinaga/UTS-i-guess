using System;
using UnityEngine;

namespace Crystalforge.Gameplay.UI
{
    public enum GameLanguage
    {
        English = 0,
        Indonesian = 1
    }

    /// <summary>
    /// Persistent Settings service for Sound (SFX), Music (BGM), Mute toggles,
    /// Fullscreen mode, Language (English / Bahasa Indonesia), Camera Sensitivity,
    /// Visual Effects / Screen Shake, Target Frame Rate, Preferred Game Speed, and Debug Overlay.
    /// </summary>
    public static class GameSettingsService
    {
        private const string KeyMasterVol = "CF_Settings_MasterVolume";
        private const string KeyMusicVol = "CF_Settings_MusicVolume";
        private const string KeySfxVol = "CF_Settings_SfxVolume";
        private const string KeyMusicMuted = "CF_Settings_MusicMuted";
        private const string KeySfxMuted = "CF_Settings_SfxMuted";
        private const string KeyFullscreen = "CF_Settings_Fullscreen";
        private const string KeyLanguage = "CF_Settings_Language";
        private const string KeyCameraSens = "CF_Settings_CameraSensitivity";
        private const string KeyScreenShake = "CF_Settings_ScreenShake";
        private const string KeyTargetFps = "CF_Settings_TargetFrameRate";
        private const string KeyGameSpeed = "CF_Settings_GameSpeed";
        private const string KeyShowDebugHud = "CF_Settings_ShowDebugHud";

        public static readonly int[] FrameRatePresets = { 30, 60, 120, -1 };

        private static bool initialized;
        private static float masterVolume = 1.0f;
        private static float musicVolume = 0.8f;
        private static float sfxVolume = 1.0f;
        private static bool isMusicMuted = false;
        private static bool isSfxMuted = false;
        private static bool isFullscreen = true;
        private static GameLanguage language = GameLanguage.English;
        private static float cameraSensitivity = 1.0f;
        private static bool screenShakeEnabled = true;
        private static int targetFrameRate = 60;
        private static float preferredGameSpeed = 1.0f;
        private static bool showDebugHudOverlay = true;

        public static event Action OnSettingsChanged;

        public static float MasterVolume
        {
            get { EnsureLoaded(); return masterVolume; }
            set
            {
                EnsureLoaded();
                float clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(masterVolume, clamped)) return;
                masterVolume = clamped;
                AudioListener.volume = masterVolume;
                PlayerPrefs.SetFloat(KeyMasterVol, masterVolume);
                OnSettingsChanged?.Invoke();
            }
        }

        public static float MusicVolume
        {
            get { EnsureLoaded(); return musicVolume; }
            set
            {
                EnsureLoaded();
                float clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(musicVolume, clamped)) return;
                musicVolume = clamped;
                PlayerPrefs.SetFloat(KeyMusicVol, musicVolume);
                OnSettingsChanged?.Invoke();
            }
        }

        public static float SfxVolume
        {
            get { EnsureLoaded(); return sfxVolume; }
            set
            {
                EnsureLoaded();
                float clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(sfxVolume, clamped)) return;
                sfxVolume = clamped;
                PlayerPrefs.SetFloat(KeySfxVol, sfxVolume);
                OnSettingsChanged?.Invoke();
            }
        }

        public static bool IsMusicMuted
        {
            get { EnsureLoaded(); return isMusicMuted; }
            set
            {
                EnsureLoaded();
                if (isMusicMuted == value) return;
                isMusicMuted = value;
                PlayerPrefs.SetInt(KeyMusicMuted, isMusicMuted ? 1 : 0);
                OnSettingsChanged?.Invoke();
            }
        }

        public static bool IsSfxMuted
        {
            get { EnsureLoaded(); return isSfxMuted; }
            set
            {
                EnsureLoaded();
                if (isSfxMuted == value) return;
                isSfxMuted = value;
                PlayerPrefs.SetInt(KeySfxMuted, isSfxMuted ? 1 : 0);
                OnSettingsChanged?.Invoke();
            }
        }

        public static float EffectiveMusicVolume => IsMusicMuted ? 0f : MusicVolume * MasterVolume;
        public static float EffectiveSfxVolume => IsSfxMuted ? 0f : SfxVolume * MasterVolume;

        public static bool IsFullscreen
        {
            get { EnsureLoaded(); return isFullscreen; }
            set
            {
                EnsureLoaded();
                if (isFullscreen == value) return;
                isFullscreen = value;
                ApplyFullscreen();
                PlayerPrefs.SetInt(KeyFullscreen, isFullscreen ? 1 : 0);
                OnSettingsChanged?.Invoke();
            }
        }

        public static GameLanguage Language
        {
            get { EnsureLoaded(); return language; }
            set
            {
                EnsureLoaded();
                if (language == value) return;
                language = value;
                PlayerPrefs.SetInt(KeyLanguage, (int)language);
                OnSettingsChanged?.Invoke();
            }
        }

        public static float CameraSensitivity
        {
            get { EnsureLoaded(); return cameraSensitivity; }
            set
            {
                EnsureLoaded();
                float clamped = Mathf.Clamp(value, 0.5f, 2.0f);
                if (Mathf.Approximately(cameraSensitivity, clamped)) return;
                cameraSensitivity = clamped;
                PlayerPrefs.SetFloat(KeyCameraSens, cameraSensitivity);
                OnSettingsChanged?.Invoke();
            }
        }

        public static bool ScreenShakeEnabled
        {
            get { EnsureLoaded(); return screenShakeEnabled; }
            set
            {
                EnsureLoaded();
                if (screenShakeEnabled == value) return;
                screenShakeEnabled = value;
                PlayerPrefs.SetInt(KeyScreenShake, screenShakeEnabled ? 1 : 0);
                OnSettingsChanged?.Invoke();
            }
        }

        public static int TargetFrameRate
        {
            get { EnsureLoaded(); return targetFrameRate; }
            set
            {
                EnsureLoaded();
                int clamped = value <= 0 ? -1 : Mathf.Clamp(value, 30, 240);
                if (targetFrameRate == clamped) return;
                targetFrameRate = clamped;
                Application.targetFrameRate = targetFrameRate;
                PlayerPrefs.SetInt(KeyTargetFps, targetFrameRate);
                OnSettingsChanged?.Invoke();
            }
        }

        public static float PreferredGameSpeed
        {
            get { EnsureLoaded(); return preferredGameSpeed; }
            set
            {
                EnsureLoaded();
                float clamped = Mathf.Clamp(value, 0.5f, 3.0f);
                if (Mathf.Approximately(preferredGameSpeed, clamped)) return;
                preferredGameSpeed = clamped;
                PlayerPrefs.SetFloat(KeyGameSpeed, preferredGameSpeed);
                OnSettingsChanged?.Invoke();
            }
        }

        public static bool ShowDebugHudOverlay
        {
            get { EnsureLoaded(); return showDebugHudOverlay; }
            set
            {
                EnsureLoaded();
                if (showDebugHudOverlay == value) return;
                showDebugHudOverlay = value;
                PlayerPrefs.SetInt(KeyShowDebugHud, showDebugHudOverlay ? 1 : 0);
                OnSettingsChanged?.Invoke();
            }
        }

        public static void EnsureLoaded()
        {
            if (initialized) return;
            initialized = true;
            masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyMasterVol, 1.0f));
            musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyMusicVol, 0.8f));
            sfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeySfxVol, 1.0f));
            isMusicMuted = PlayerPrefs.GetInt(KeyMusicMuted, 0) != 0;
            isSfxMuted = PlayerPrefs.GetInt(KeySfxMuted, 0) != 0;
            isFullscreen = PlayerPrefs.GetInt(KeyFullscreen, Screen.fullScreen ? 1 : 0) != 0;
            language = (GameLanguage)Mathf.Clamp(PlayerPrefs.GetInt(KeyLanguage, 0), 0, 1);
            cameraSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(KeyCameraSens, 1.0f), 0.5f, 2.0f);
            screenShakeEnabled = PlayerPrefs.GetInt(KeyScreenShake, 1) != 0;
            targetFrameRate = PlayerPrefs.GetInt(KeyTargetFps, 60);
            preferredGameSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(KeyGameSpeed, 1.0f), 0.5f, 3.0f);
            showDebugHudOverlay = PlayerPrefs.GetInt(KeyShowDebugHud, 1) != 0;

            AudioListener.volume = masterVolume;
            Application.targetFrameRate = targetFrameRate;
        }

        public static void ReloadFromPrefs()
        {
            initialized = false;
            EnsureLoaded();
        }

        public static void Save()
        {
            EnsureLoaded();
            PlayerPrefs.SetFloat(KeyMasterVol, masterVolume);
            PlayerPrefs.SetFloat(KeyMusicVol, musicVolume);
            PlayerPrefs.SetFloat(KeySfxVol, sfxVolume);
            PlayerPrefs.SetInt(KeyMusicMuted, isMusicMuted ? 1 : 0);
            PlayerPrefs.SetInt(KeySfxMuted, isSfxMuted ? 1 : 0);
            PlayerPrefs.SetInt(KeyFullscreen, isFullscreen ? 1 : 0);
            PlayerPrefs.SetInt(KeyLanguage, (int)language);
            PlayerPrefs.SetFloat(KeyCameraSens, cameraSensitivity);
            PlayerPrefs.SetInt(KeyScreenShake, screenShakeEnabled ? 1 : 0);
            PlayerPrefs.SetInt(KeyTargetFps, targetFrameRate);
            PlayerPrefs.SetFloat(KeyGameSpeed, preferredGameSpeed);
            PlayerPrefs.SetInt(KeyShowDebugHud, showDebugHudOverlay ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void ResetToDefaults()
        {
            initialized = true;
            masterVolume = 1.0f;
            musicVolume = 0.8f;
            sfxVolume = 1.0f;
            isMusicMuted = false;
            isSfxMuted = false;
            isFullscreen = true;
            language = GameLanguage.English;
            cameraSensitivity = 1.0f;
            screenShakeEnabled = true;
            targetFrameRate = 60;
            preferredGameSpeed = 1.0f;
            showDebugHudOverlay = true;

            AudioListener.volume = masterVolume;
            Application.targetFrameRate = targetFrameRate;
            ApplyFullscreen();
            Save();
            OnSettingsChanged?.Invoke();
        }

        public static string GetLocalized(string english, string indonesian)
        {
            return Language == GameLanguage.Indonesian ? indonesian : english;
        }

        private static void ApplyFullscreen()
        {
            Screen.fullScreen = isFullscreen;
            Screen.fullScreenMode = isFullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
        }
    }
}
