using System;
using UnityEngine;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// Lightweight, persistent Settings service for Master/Music/SFX volume,
    /// preferred gameplay speed, and optional debug overlay visibility.
    /// </summary>
    public static class GameSettingsService
    {
        private const string KeyMasterVol = "CF_Settings_MasterVolume";
        private const string KeyMusicVol = "CF_Settings_MusicVolume";
        private const string KeySfxVol = "CF_Settings_SfxVolume";
        private const string KeyGameSpeed = "CF_Settings_GameSpeed";
        private const string KeyShowDebugHud = "CF_Settings_ShowDebugHud";

        private static bool initialized;
        private static float masterVolume = 1.0f;
        private static float musicVolume = 0.8f;
        private static float sfxVolume = 1.0f;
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
            preferredGameSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(KeyGameSpeed, 1.0f), 0.5f, 3.0f);
            showDebugHudOverlay = PlayerPrefs.GetInt(KeyShowDebugHud, 1) != 0;
            AudioListener.volume = masterVolume;
        }

        public static void Save()
        {
            EnsureLoaded();
            PlayerPrefs.Save();
        }

        public static void ResetToDefaults()
        {
            initialized = true;
            masterVolume = 1.0f;
            musicVolume = 0.8f;
            sfxVolume = 1.0f;
            preferredGameSpeed = 1.0f;
            showDebugHudOverlay = true;
            AudioListener.volume = masterVolume;

            PlayerPrefs.SetFloat(KeyMasterVol, masterVolume);
            PlayerPrefs.SetFloat(KeyMusicVol, musicVolume);
            PlayerPrefs.SetFloat(KeySfxVol, sfxVolume);
            PlayerPrefs.SetFloat(KeyGameSpeed, preferredGameSpeed);
            PlayerPrefs.SetInt(KeyShowDebugHud, 1);
            PlayerPrefs.Save();
            OnSettingsChanged?.Invoke();
        }
    }
}
