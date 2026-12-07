using System;
using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.UI
{
    /// <summary>
    /// Configurable map entry for Main Menu / Map Selection.
    /// Editable via Inspector / ScriptableObject without modifying C# code.
    /// </summary>
    [Serializable]
    public struct MapCatalogEntry
    {
        public string mapId;
        public string displayTitle;
        public string subtitle;
        [TextArea(2, 3)]
        public string description;
        [Tooltip("Scene name matching Build Settings (e.g., CF_Forest_Map_01).")]
        public string sceneName;
        [Tooltip("Full asset path (e.g., Assets/_Project/Scenes/CF_Forest_Map_01.unity) for Editor validation.")]
        public string scenePath;
        public string difficultyTag;
        [Tooltip("Optional swap-friendly placeholder icon/thumbnail Sprite.")]
        public Sprite previewIcon;
        public Color accentColor;
        public bool isUnlockedByDefault;
        public bool isPrototypeEntry;
    }

    /// <summary>
    /// ScriptableObject catalog listing playable maps and the Main Menu scene reference.
    /// Allows adding, removing, reordering, or re-skinning map cards entirely in Unity Inspector.
    /// </summary>
    [CreateAssetMenu(fileName = "MapCatalog_New", menuName = "CRYSTALFORGE/UI/Map Catalog Definition")]
    public class MapCatalogDefinition : ScriptableObject
    {
        [Header("Scene Navigation References")]
        [SerializeField] private string mainMenuSceneName = "CF_MainMenu";
        [SerializeField] private string mainMenuScenePath = "Assets/_Project/Scenes/CF_MainMenu.unity";

        [Header("Playable Map Entries (Inspector-Editable)")]
        [SerializeField] private List<MapCatalogEntry> maps = new List<MapCatalogEntry>();

        public string MainMenuSceneName => string.IsNullOrEmpty(mainMenuSceneName) ? "CF_MainMenu" : mainMenuSceneName;
        public string MainMenuScenePath => string.IsNullOrEmpty(mainMenuScenePath) ? "Assets/_Project/Scenes/CF_MainMenu.unity" : mainMenuScenePath;
        public IReadOnlyList<MapCatalogEntry> Maps => maps;
        public int MapCount => maps != null ? maps.Count : 0;

        public bool TryGetMapById(string mapId, out MapCatalogEntry entry)
        {
            if (maps != null && !string.IsNullOrEmpty(mapId))
            {
                for (int i = 0; i < maps.Count; i++)
                {
                    if (string.Equals(maps[i].mapId, mapId, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = maps[i];
                        return true;
                    }
                }
            }

            entry = default;
            return false;
        }

        public bool TryGetFirstPlayableMap(out MapCatalogEntry entry)
        {
            if (maps != null)
            {
                for (int i = 0; i < maps.Count; i++)
                {
                    if (!maps[i].isPrototypeEntry && maps[i].isUnlockedByDefault && !string.IsNullOrEmpty(maps[i].sceneName))
                    {
                        entry = maps[i];
                        return true;
                    }
                }

                if (maps.Count > 0)
                {
                    entry = maps[0];
                    return true;
                }
            }

            entry = default;
            return false;
        }

        public void SetEntries(List<MapCatalogEntry> newEntries, string menuSceneName = "CF_MainMenu", string menuScenePath = "Assets/_Project/Scenes/CF_MainMenu.unity")
        {
            maps = newEntries ?? new List<MapCatalogEntry>();
            mainMenuSceneName = menuSceneName;
            mainMenuScenePath = menuScenePath;
        }
    }
}
