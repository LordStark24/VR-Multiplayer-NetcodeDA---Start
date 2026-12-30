using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // A crowd spawned from one recipe text read that text again for every character: for a stock archetype about
    // 10 ms and 4 MB of garbage each, most of it the JSON reading and a copy of the base archetype. Now the text is
    // read once and every call gets its own copy, made the way the generator copies a concrete recipe (CloneRuntime).
    // The kept recipe is never handed out, so nothing a caller does to its copy reaches the next one.
    internal static class RecipeJsonCache
    {
        private const int Capacity = 8;

        private sealed class Entry
        {
            public string Json;
            public TextAsset Asset;
#if UNITY_EDITOR
            public Hash128 AssetVersion;
#endif
            public CharacterRecipeSO Recipe;
            public bool HadBaseArchetype;
        }

        private static readonly List<Entry> _entries = new();

        // A new recipe the caller owns, or null when the text gives none (the caller reports it, as before).
        public static CharacterRecipeSO FromJson(string json)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (!string.Equals(entry.Json, json)) continue;
                if (TryCopy(i, out var copy)) return copy;
                break;
            }

            var recipe = RecipeSerializer.FromJson(json);
            if (recipe == null) return null;

            var kept = recipe.CloneRuntime();
            _entries.Insert(0, new Entry { Json = json, Recipe = kept, HadBaseArchetype = kept.HasExplicitBaseArchetype });
            if (_entries.Count > Capacity)
            {
                RuntimeObjects.Destroy(_entries[_entries.Count - 1].Recipe);
                _entries.RemoveAt(_entries.Count - 1);
            }
            return recipe;
        }

        // The same for a recipe file: its text is only fetched (a new string each time) and compared the first time.
        public static CharacterRecipeSO FromAsset(TextAsset asset)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (!ReferenceEquals(_entries[i].Asset, asset)) continue;
#if UNITY_EDITOR
                if (_entries[i].AssetVersion != VersionOf(asset)) { _entries[i].Asset = null; continue; }
#endif
                if (TryCopy(i, out var copy)) return copy;
                break;
            }
            var recipe = FromJson(asset.text);
            if (recipe == null) return null;
            _entries[0].Asset = asset;
#if UNITY_EDITOR
            _entries[0].AssetVersion = VersionOf(asset);
#endif
            return recipe;
        }

#if UNITY_EDITOR
        private static Hash128 VersionOf(TextAsset asset) =>
            UnityEditor.AssetDatabase.GetAssetDependencyHash(UnityEditor.AssetDatabase.GetAssetPath(asset));
#endif

        private static bool TryCopy(int index, out CharacterRecipeSO copy)
        {
            var entry = _entries[index];
            _entries.RemoveAt(index);
            // The editor unloads recipes nothing references when it opens a scene: read the text again then.
            if (entry.Recipe == null || entry.HadBaseArchetype && !entry.Recipe.HasExplicitBaseArchetype)
            {
                RuntimeObjects.Destroy(entry.Recipe);
                copy = null;
                return false;
            }
            _entries.Insert(0, entry);
            copy = entry.Recipe.CloneRuntime();
            return true;
        }

        // With the definitions (DefinitionResolver.Invalidate: a new play session, changed content).
        public static void Clear()
        {
            foreach (var entry in _entries) RuntimeObjects.Destroy(entry.Recipe);
            _entries.Clear();
        }
    }
}
