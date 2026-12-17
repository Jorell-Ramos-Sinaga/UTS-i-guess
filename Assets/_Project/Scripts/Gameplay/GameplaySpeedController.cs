using System;
using UnityEngine;

namespace Crystalforge.Gameplay
{
    /// <summary>
    /// Modular gameplay simulation speed controller cycling cleanly through 1x -> 2x -> 3x -> 1x.
    /// Supports 0.2x slow-motion override when the tower build/pedestal menu is open,
    /// coordinates safely with Pause/Resume, and always resets Time.timeScale to 1.0x on exit/restart.
    /// </summary>
    public static class GameplaySpeedController
    {
        public static readonly float[] SpeedPresets = { 1.0f, 2.0f, 3.0f };
        public const float DefaultBuildSlowMoScale = 0.05f;

        private static int currentPresetIndex = 0;
        private static bool isPaused = false;
        private static bool isSlowMoActive = false;
        private static float slowMoScale = DefaultBuildSlowMoScale;

        public static int CurrentPresetIndex => currentPresetIndex;
        public static float CurrentSpeedMultiplier => SpeedPresets[currentPresetIndex];
        public static bool IsPaused => isPaused;
        public static bool IsSlowMoActive => isSlowMoActive;
        public static float ActiveTimeScale => isPaused ? 0f : (isSlowMoActive ? slowMoScale : CurrentSpeedMultiplier);

        public static string CurrentSpeedLabel
        {
            get
            {
                float s = isSlowMoActive ? slowMoScale : CurrentSpeedMultiplier;
                return Mathf.Approximately(s, Mathf.Round(s)) ? $"{Mathf.RoundToInt(s)}x" : $"{s:0.0}x";
            }
        }

        public static event Action<float> OnSpeedChanged;

        /// <summary>
        /// Cycles gameplay speed: 1x -> 2x -> 3x -> 1x.
        /// </summary>
        public static float CycleSpeed()
        {
            return SetSpeedPresetIndex((currentPresetIndex + 1) % SpeedPresets.Length);
        }

        public static float SetSpeedPresetIndex(int index)
        {
            int clamped = ((index % SpeedPresets.Length) + SpeedPresets.Length) % SpeedPresets.Length;
            currentPresetIndex = clamped;
            Time.timeScale = ActiveTimeScale;
            OnSpeedChanged?.Invoke(ActiveTimeScale);
            return CurrentSpeedMultiplier;
        }

        /// <summary>
        /// Engages or releases the 0.2x slow-motion time scale while the build/pedestal UI is open.
        /// </summary>
        public static void SetBuildMenuSlowMo(bool active, float scale = DefaultBuildSlowMoScale)
        {
            isSlowMoActive = active;
            slowMoScale = Mathf.Clamp(scale, 0.05f, 1.0f);
            Time.timeScale = ActiveTimeScale;
            OnSpeedChanged?.Invoke(ActiveTimeScale);
        }

        public static void SetPaused(bool paused)
        {
            isPaused = paused;
            Time.timeScale = ActiveTimeScale;
        }

        public static void ResetToNormalSpeed()
        {
            isPaused = false;
            isSlowMoActive = false;
            slowMoScale = DefaultBuildSlowMoScale;
            currentPresetIndex = 0;
            Time.timeScale = 1.0f;
            OnSpeedChanged?.Invoke(1.0f);
        }
    }
}
