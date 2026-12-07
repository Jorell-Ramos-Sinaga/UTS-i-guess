using System.Collections.Generic;
using UnityEngine;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Centralized ScriptableObject registry for retrieving EnemyDefinition assets by EnemyTypeId, Act, or Category.
    /// Eliminates hardcoded enemy-specific lookups across gameplay systems.
    /// </summary>
    [CreateAssetMenu(fileName = "EnemyDatabase", menuName = "CRYSTALFORGE/Enemies/Enemy Database")]
    public class EnemyDatabase : ScriptableObject
    {
        [SerializeField] private List<EnemyDefinition> definitions = new List<EnemyDefinition>();

        private Dictionary<EnemyTypeId, EnemyDefinition> lookup;

        public int Count => definitions != null ? definitions.Count : 0;
        public IReadOnlyList<EnemyDefinition> Definitions => definitions;

        private void OnEnable()
        {
            BuildLookup();
        }

        public void BuildLookup()
        {
            lookup = new Dictionary<EnemyTypeId, EnemyDefinition>();
            if (definitions == null) return;

            for (int i = 0; i < definitions.Count; i++)
            {
                EnemyDefinition def = definitions[i];
                if (def == null) continue;

                if (lookup.ContainsKey(def.TypeId))
                {
                    Debug.LogWarning($"[EnemyDatabase] Duplicate EnemyTypeId '{def.TypeId}' registered in {name}.");
                    continue;
                }

                lookup.Add(def.TypeId, def);
            }
        }

        public bool TryGetDefinition(EnemyTypeId typeId, out EnemyDefinition definition)
        {
            if (lookup == null || lookup.Count != Count)
            {
                BuildLookup();
            }

            return lookup.TryGetValue(typeId, out definition);
        }

        public EnemyDefinition GetDefinition(EnemyTypeId typeId)
        {
            TryGetDefinition(typeId, out EnemyDefinition definition);
            return definition;
        }

        public List<EnemyDefinition> GetDefinitionsByAct(EnemyAct act)
        {
            List<EnemyDefinition> result = new List<EnemyDefinition>();
            if (definitions == null) return result;

            for (int i = 0; i < definitions.Count; i++)
            {
                if (definitions[i] != null && definitions[i].Act == act)
                {
                    result.Add(definitions[i]);
                }
            }

            return result;
        }

        public List<EnemyDefinition> GetDefinitionsByCategory(EnemyCategory category)
        {
            List<EnemyDefinition> result = new List<EnemyDefinition>();
            if (definitions == null) return result;

            for (int i = 0; i < definitions.Count; i++)
            {
                if (definitions[i] != null && definitions[i].Category == category)
                {
                    result.Add(definitions[i]);
                }
            }

            return result;
        }
    }
}
