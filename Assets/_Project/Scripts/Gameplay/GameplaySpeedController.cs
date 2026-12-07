using System;
using UnityEngine;

namespace Crystalforge.Gameplay
{
    /// <summary>
    /// Modular gameplay simulation speed controller cycling cleanly through 1x -> 1.5x -> 2x.
    /// Coordinates safely with Pause/Resume and always resets Time.timeScale to 1.0x on exit/restart.
    /// </summary>
    public static class GameplaySpeedController
    {
        public static readonly float[] SpeedPresets = { 1.0f, 1.5f, 2.0f };

        private static int currentPresetIndex = 0;
        private static bool isPaused = false;

        public static int CurrentPresetIndex => currentPresetIndex;
        public static float CurrentSpeedMultiplier => SpeedPresets[currentPresetIndex];
        public static bool IsPaused => isPaused;

        public static string CurrentSpeedLabel
        {
            get
            {
                float s = CurrentSpeedMultiplier;
                return Mathf.Approximately(s, Mathf.Round(s)) ? $"{Mathf.RoundToInt(s)}x" : $"{s:0.0}x";
            }
        }

        public static event Action<float> OnSpeedChanged;

        /// <summary>
        /// Cycles gameplay speed: 1x -> 1.5x -> 2x -> 1x.
        /// </summary>
        public static float CycleSpeed()
        {
            return SetSpeedPresetIndex((currentPresetIndex + 1) % SpeedPresets.Length);
        }

        public static float SetSpeedPresetIndex(int index)
        {
            int clamped = ((index % SpeedPresets.Length) + SpeedPresets.Length) % SpeedPresets.Length;
            currentPresetIndex = clamped;
            if (!isPaused)
            {
                Time.timeScale = CurrentSpeedMultiplier;
            }
            OnSpeedChanged?.Invoke(CurrentSpeedMultiplier);
            return CurrentSpeedMultiplier;
        }

        public static void SetPaused(bool paused)
        {
            isPaused = paused;
            Time.timeScale = isPaused ? 0f : CurrentSpeedMultiplier;
        }

        public static void ResetToNormalSpeed()
        {
            isPaused = false;
            currentPresetIndex = 0;
            Time.timeScale = 1.0f;
            OnSpeedChanged?.Invoke(1.0f);
        }
    }
}
