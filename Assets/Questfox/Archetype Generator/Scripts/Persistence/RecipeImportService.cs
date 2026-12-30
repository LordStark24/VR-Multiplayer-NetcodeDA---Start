using System;
using System.IO;
using UnityEngine;

namespace QFS
{
    internal static class RecipeImportService
    {
        public static CharacterRecipeSO ApplyJsonToCurrentRecipe(string json, string nameOverride = null)
        {
            if (RecipeManager.Instance == null) return null;

            CharacterRecipeSO recipe;
            try
            {
                recipe = RecipeSerializer.FromJson(json);
            }
            catch (JsonException e)
            {
                Debug.LogError($"[RecipeImportService] Failed to parse recipe JSON: {e.Message}");
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[RecipeImportService] Failed to import recipe: {e.Message}");
                return null;
            }
            if (recipe == null) return null;

            if (nameOverride != null)
                recipe.name = nameOverride;

            // Before SetNewRecipe, so the note reads the file as saved.
            RecipeLoadNote.Report(recipe, RecipeManager.Instance.BlendShapeTranslationSO, recipe.name, null);
            RecipeManager.Instance.SetNewRecipe(recipe);
            Telemetry.Track("import", "body", recipe.BodyDefinitionData?.Id);
            return recipe;
        }

        public static CharacterRecipeSO ApplyFileToCurrentRecipe(string path)
        {
            if (!File.Exists(path)) return null;

            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (IOException e)
            {
                Debug.LogError($"[RecipeImportService] Failed to read recipe file '{path}': {e.Message}");
                return null;
            }

            // Always named after the imported file, not the (deprecated) "Name" field inside it.
            return ApplyJsonToCurrentRecipe(json, Path.GetFileNameWithoutExtension(path));
        }
    }
}
