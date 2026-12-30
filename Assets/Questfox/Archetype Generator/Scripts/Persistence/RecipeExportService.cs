using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace QFS
{
    internal static class RecipeExportService
    {
        private const string FileExtension = ".json";

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void QFS_DownloadTextFile(string fileName, string content);
#endif

        public static string Export(CharacterRecipeSO recipe, string fileName = null)
        {
            if (recipe == null) return null;

            var exportFileName = GetExportFileName(recipe, fileName);
            var json = RecipeSerializer.ToJson(recipe);

#if UNITY_WEBGL && !UNITY_EDITOR
            QFS_DownloadTextFile(exportFileName, json);
            return exportFileName;
#else
            var directory = Path.Combine(Application.persistentDataPath, "Exports");
            var path = Path.Combine(directory, exportFileName);
            PersistenceIO.WriteAtomic(path, json);
            return path;
#endif
        }

        private static string GetExportFileName(CharacterRecipeSO recipe, string fileName)
        {
            var baseName = string.IsNullOrEmpty(fileName) ? recipe.NameWithoutSuffix : fileName;
            var exportFileName = RuntimeRecipeStore.SanitizeRecipeName(baseName);
            return exportFileName.EndsWith(FileExtension) ? exportFileName : exportFileName + FileExtension;
        }
    }
}
