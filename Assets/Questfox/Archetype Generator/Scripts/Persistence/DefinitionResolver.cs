using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class DefinitionResolver
    {
        private static Dictionary<string, DefinitionBaseSO> _definitionsById;
        // Every candidate is kept per id, not just one winner — an id collision (e.g. two archetypes
        // accidentally saved with the same id) can then still be resolved correctly by name in
        // ResolveRecipe, instead of silently locking in whichever candidate happened to be added first.
        private static Dictionary<string, List<CharacterRecipeSO>> _recipesById;
        private static Dictionary<string, List<RuntimeRecipeEntry>> _runtimeArchetypeEntries;

        // Tracks ids currently being loaded via RuntimeRecipeStore.Load further up this same call
        // stack. A runtime archetype's BaseArchetypeId can point at another runtime archetype (see
        // RecipeSerializer.FromDto), and neither side caches its result, so a cycle in that
        // reference chain (e.g. an archetype saved with itself as its own base) recurses forever and
        // crashes with InsufficientExecutionStackException instead of failing loudly.
        private static readonly HashSet<string> _resolvingIds = new();

        public static void Rebuild()
        {
            _definitionsById = new Dictionary<string, DefinitionBaseSO>();

            // Read base definitions straight from the root asset instead of going through
            // DefinitionsManager.Instance. That getter lazily runs CacheDefinitions(), which loads
            // the color palette library and resolves each palette's ExcludeFromBodyIds via this
            // very resolver (DefinitionResolver.TryResolveDefinition). Since Rebuild() hasn't
            // finished populating _definitionsById yet at that point, EnsureBuilt() would see a
            // non-null-but-still-empty dictionary and skip re-entering Rebuild(), so every
            // ExcludeFromBodyIds lookup would silently fail and every palette would end up with an
            // empty ExcludeFromBody list — defeating body-specific palette filtering (e.g. Male vs
            // Female skin tones) for the rest of the session. Loading the root asset directly here
            // avoids ever touching DefinitionsManager.Instance during this method.
            var root = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            var baseDefinitions = root != null ? root.GetBaseDefinitions() : new List<DefinitionBaseSO>();
            foreach (var definition in baseDefinitions)
            {
                if (definition == null || string.IsNullOrEmpty(definition.Id)) continue;
                if (_definitionsById.ContainsKey(definition.Id))
                {
                    Debug.LogError($"[DefinitionResolver] Duplicate definition id '{definition.Id}' ({definition.name}) — keeping first.");
                    continue;
                }
                _definitionsById[definition.Id] = definition;
            }

            _recipesById = new Dictionary<string, List<CharacterRecipeSO>>();
            _runtimeArchetypeEntries = new Dictionary<string, List<RuntimeRecipeEntry>>();

            void AddRecipe(CharacterRecipeSO recipe)
            {
                if (recipe == null || string.IsNullOrEmpty(recipe.Id)) return;
                if (!_recipesById.TryGetValue(recipe.Id, out var list))
                    _recipesById[recipe.Id] = list = new List<CharacterRecipeSO>();
                list.Add(recipe);
            }

            void AddRecipesFrom(List<TextAsset> assets)
            {
                if (assets == null) return;
                foreach (var ta in assets)
                    if (ta != null)
                        AddRecipe(RecipeSerializer.FromJson(ta.text));
            }

            if (root != null)
            {
                foreach (var recipe in root.GetCharacterRecipes())
                    AddRecipe(recipe);
                AddRecipesFrom(root._defaultCharacters);
                AddRecipesFrom(root._defaultArchetypes);
                AddRecipesFrom(root._startingArchetypes);
                AddRecipesFrom(root._baseCharacterForScreenshots);
            }

            // A default recipe already claiming this id still wins outright here — runtime-saved
            // archetypes are only tracked (for id+name fallback matching) when no default owns the id.
            foreach (var entry in RuntimeRecipeStore.GetEntries(true))
            {
                if (string.IsNullOrEmpty(entry.Id)) continue;
                if (_recipesById.ContainsKey(entry.Id)) continue;
                if (!_runtimeArchetypeEntries.TryGetValue(entry.Id, out var list))
                    _runtimeArchetypeEntries[entry.Id] = list = new List<RuntimeRecipeEntry>();
                list.Add(entry);
            }
        }

        public static bool TryResolveDefinition(string id, out DefinitionBaseSO definition)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(id))
            {
                definition = null;
                return false;
            }
            return _definitionsById.TryGetValue(id, out definition);
        }

        public static DefinitionBaseSO ResolveDefinition(string id, string nameForLog = null)
        {
            if (TryResolveDefinition(id, out var definition)) return definition;
            Debug.LogError($"[DefinitionResolver] Missing definition id '{id}'{Annotation(nameForLog)} — content drift; character cannot be fully resolved.");
            return null;
        }

        // expectedName, when given, is checked against every candidate sharing id before falling
        // back to the first one — extra protection against an id collision (two archetypes ending up
        // with the same id) silently resolving to the wrong archetype. Absent on recipes saved before
        // this existed, in which case this behaves exactly like the old id-only lookup.
        public static CharacterRecipeSO ResolveRecipe(string id, string expectedName = null, string nameForLog = null)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(id)) return null;

            // Recipes read from JSON here are unloaded by the editor when it opens a scene (nothing
            // else references them); rebuild instead of returning a destroyed recipe.
            if (_recipesById.TryGetValue(id, out var cached) && cached.Exists(r => r == null))
            {
                Invalidate();
                EnsureBuilt();
            }

            if (_recipesById.TryGetValue(id, out var candidates))
            {
                if (!string.IsNullOrEmpty(expectedName))
                {
                    var byName = candidates.Find(r => r.name == expectedName);
                    if (byName != null) return byName;
                }
                return candidates[0];
            }

            if (_runtimeArchetypeEntries.TryGetValue(id, out var entries))
            {
                var entry = !string.IsNullOrEmpty(expectedName)
                    ? entries.Find(e => e.Name == expectedName) ?? entries[0]
                    : entries[0];

                if (RecipeLoadBatch.TryGetSavedArchetype(id, entry.Name, out var loaded)) return loaded;
                if (!_resolvingIds.Add(id))
                {
                    return null;
                }

                try
                {
                    loaded = RuntimeRecipeStore.Load(entry);
                    RecipeLoadBatch.RememberSavedArchetype(id, entry.Name, loaded);
                    return loaded;
                }
                finally
                {
                    _resolvingIds.Remove(id);
                }
            }

            return null;
        }

        public static void Invalidate()
        {
            _definitionsById = null;
            _recipesById = null;
            _runtimeArchetypeEntries = null;
            RecipeJsonCache.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => Invalidate();

        private static void EnsureBuilt()
        {
            if (_definitionsById == null) Rebuild();
        }

        private static string Annotation(string nameForLog) =>
            string.IsNullOrEmpty(nameForLog) ? string.Empty : $" (was '{nameForLog}')";
    }
}
