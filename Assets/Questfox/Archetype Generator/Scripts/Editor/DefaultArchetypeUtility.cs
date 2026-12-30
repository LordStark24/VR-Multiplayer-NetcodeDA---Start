using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class DefaultArchetypeUtility
    {
        private static IReadOnlyList<TextAsset> _cachedDefaultArchetypes;

        internal static IReadOnlyList<TextAsset> GetDefaultArchetypes()
        {
            if (_cachedDefaultArchetypes != null)
                return _cachedDefaultArchetypes;

            var rootSO = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            return _cachedDefaultArchetypes = (IReadOnlyList<TextAsset>)rootSO?._defaultArchetypes ?? Array.Empty<TextAsset>();
        }

        internal static bool TryGetLabel(TextAsset recipe, out string label)
        {
            label = null;
            if (recipe == null) return false;

            foreach (var defaultRecipe in GetDefaultArchetypes())
            {
                if (defaultRecipe != recipe) continue;
                label = "DEFAULT " + GuessGenderLabel(recipe.name);
                return true;
            }
            return false;
        }

        internal static string GuessGenderLabel(string recipeName)
        {
            if (recipeName.IndexOf("female", StringComparison.OrdinalIgnoreCase) >= 0) return "FEMALE";
            if (recipeName.IndexOf("male", StringComparison.OrdinalIgnoreCase) >= 0) return "MALE";
            return recipeName.ToUpperInvariant();
        }
    }
}
