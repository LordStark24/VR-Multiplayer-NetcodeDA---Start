using System.Collections.Generic;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace QFS
{
    internal class EditorDefaultPaletteAssigner : MonoBehaviour { }

#if UNITY_EDITOR
    [CustomEditor(typeof(EditorDefaultPaletteAssigner))]
    internal class EditorDefaultPaletteAssignerEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("Assign Default Color Palette IDs"))
                Run();
        }

        private static void Run()
        {
            // Load and ensure every palette has an ID before building the lookup.
            var library = RuntimeColorPaletteStore.LoadLibrary();
            RuntimeColorPaletteStore.SaveLibrary(library);

            // Build ColorCategory → first palette ID found for that category.
            var categoryFirstId = new Dictionary<ColorCategory, int>();
            foreach (var palette in library.Palettes)
            {
                foreach (var cat in palette.ApplicableCategories)
                {
                    if (cat == ColorCategory.None) continue;
                    if (!categoryFirstId.ContainsKey(cat))
                        categoryFirstId[cat] = palette.Id;
                }
            }

            var categoryLog = new StringBuilder("[EditorDefaultPaletteAssigner] Category → first palette ID: ");
            foreach (var kv in categoryFirstId)
                categoryLog.Append($"{kv.Key}={kv.Value}  ");
            Debug.Log(categoryLog);

            int found = 0, updated = 0, skippedNoTints = 0, skippedNoMatch = 0;

            foreach (var guid in AssetDatabase.FindAssets("t:DefinitionBaseSO"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var def = AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(path);
                if (def == null) continue;
                found++;

                bool dirty = false;
                foreach (var bodySlot in def.Slots)
                {
                    if (bodySlot.SlotTints == null || bodySlot.SlotTints.Count == 0)
                    {
                        skippedNoTints++;
                        continue;
                    }

                    foreach (var tint in bodySlot.SlotTints)
                    {
                        if (!categoryFirstId.TryGetValue(tint.BaseCategory, out int id))
                        {
                            skippedNoMatch++;
                            continue;
                        }

                        // Always assign — existing assets serialise int fields as 0 (not -1)
                        // after a field rename, so a skip-if-equal guard would wrongly skip
                        // any definition whose first-category palette happens to have ID 0.
                        tint.DefaultColorPaletteId = id;
                        dirty = true;
                    }
                }

                if (!dirty) continue;
                EditorUtility.SetDirty(def);
                updated++;
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[EditorDefaultPaletteAssigner] Found {found} definitions. " +
                      $"Updated {updated}. " +
                      $"Slots skipped (no tints): {skippedNoTints}. " +
                      $"Tints skipped (no category match): {skippedNoMatch}.");
        }
    }
#endif
}
