using System;
using System.IO;
using UnityEngine;

namespace Crystalforge.Gameplay.Progression
{
    /// <summary>
    /// Persistent JSON file storage for the 3-slot CRYSTALFORGE save model.
    /// Stores slot files under Application.persistentDataPath/CrystalforgeSaves/ by default,
    /// with an optional custom directory override for isolated testing.
    /// </summary>
    public static class ProgressionSaveStorage
    {
        public const int SlotCount = 3;

        private static string customSaveDirectory;

        public static string SaveDirectory =>
            !string.IsNullOrEmpty(customSaveDirectory)
                ? customSaveDirectory
                : Path.Combine(Application.persistentDataPath, "CrystalforgeSaves");

        /// <summary>
        /// Sets an optional custom directory (e.g. for isolated unit/Play-Mode tests).
        /// Pass null or empty string to restore Application.persistentDataPath/CrystalforgeSaves.
        /// </summary>
        public static void SetCustomSaveDirectory(string directoryPath)
        {
            customSaveDirectory = string.IsNullOrWhiteSpace(directoryPath) ? null : directoryPath;
        }

        public static bool IsValidSlotIndex(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < SlotCount;
        }

        public static string GetSlotFilePath(int slotIndex)
        {
            int clamped = Mathf.Clamp(slotIndex, 0, SlotCount - 1);
            return Path.Combine(SaveDirectory, $"save_slot_{clamped}.json");
        }

        public static bool SlotExists(int slotIndex)
        {
            if (!IsValidSlotIndex(slotIndex)) return false;
            return File.Exists(GetSlotFilePath(slotIndex));
        }

        public static bool SaveSlot(SaveSlotData data)
        {
            if (data == null || !IsValidSlotIndex(data.slotIndex))
            {
                Debug.LogWarning("[ProgressionSaveStorage] Rejected SaveSlot: null data or invalid slotIndex.");
                return false;
            }

            try
            {
                string dir = SaveDirectory;
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                data.hasData = true;
                data.lastSavedUtc = DateTime.UtcNow.ToString("O");

                string path = GetSlotFilePath(data.slotIndex);
                string tmpPath = path + ".tmp";
                string json = JsonUtility.ToJson(data, true);

                File.WriteAllText(tmpPath, json);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(tmpPath, path);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ProgressionSaveStorage] Failed to save slot {data.slotIndex}: {ex.Message}");
                return false;
            }
        }

        public static SaveSlotData LoadSlot(int slotIndex)
        {
            if (!IsValidSlotIndex(slotIndex))
            {
                Debug.LogWarning($"[ProgressionSaveStorage] Invalid slotIndex {slotIndex}; returning empty slot 0.");
                return SaveSlotData.CreateEmpty(0);
            }

            string path = GetSlotFilePath(slotIndex);
            if (!File.Exists(path))
            {
                return SaveSlotData.CreateEmpty(slotIndex);
            }

            try
            {
                string json = File.ReadAllText(path);
                SaveSlotData loaded = JsonUtility.FromJson<SaveSlotData>(json);
                if (loaded == null)
                {
                    return SaveSlotData.CreateEmpty(slotIndex);
                }

                loaded.slotIndex = slotIndex;
                if (loaded.levels == null) loaded.levels = new System.Collections.Generic.List<LevelProgressRecord>();
                if (loaded.unlockedTowerIds == null) loaded.unlockedTowerIds = new System.Collections.Generic.List<string>();
                if (loaded.towerMasteries == null) loaded.towerMasteries = new System.Collections.Generic.List<TowerMasteryRecord>();
                if (loaded.endlessModes == null) loaded.endlessModes = new System.Collections.Generic.List<EndlessModeProgressRecord>();
                return loaded;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ProgressionSaveStorage] Failed to load slot {slotIndex}: {ex.Message}");
                return SaveSlotData.CreateEmpty(slotIndex);
            }
        }

        public static bool DeleteSlot(int slotIndex)
        {
            if (!IsValidSlotIndex(slotIndex)) return false;

            try
            {
                string path = GetSlotFilePath(slotIndex);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ProgressionSaveStorage] Failed to delete slot {slotIndex}: {ex.Message}");
                return false;
            }
        }

        public static SaveSlotData[] LoadAllSlots()
        {
            SaveSlotData[] results = new SaveSlotData[SlotCount];
            for (int i = 0; i < SlotCount; i++)
            {
                results[i] = LoadSlot(i);
            }
            return results;
        }
    }
}
