using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class DocumentationMenu
    {
        // Both PDFs are found by GUID, so the items keep working if the folder is moved or renamed.
        // If a PDF was deleted, the public documentation folder (the store page's Documentation link) opens instead.
        private const string ManualGuid = "c2685fca046b4fc49c5a3be55fed1527";
        private const string ItemGuideGuid = "a20df56686aaa164bafd78cd6f89d4bd";
        private const string OnlineDocs = "https://drive.google.com/drive/folders/1KWYU4cl5NBDetYkf3wu9SZCHJ5wFP-X7";

        // Priorities 0 and 1 put these above the other items (default priority 1000), with a separator between.
        [MenuItem("Tools/Archetype Generator/Manual", priority = 0)]
        private static void OpenManual() => Open(ManualGuid);

        [MenuItem("Tools/Archetype Generator/Adding Your Own Clothes and Accessories", priority = 1)]
        private static void OpenItemGuide() => Open(ItemGuideGuid);

        internal static string FindPath(string guid)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && AssetDatabase.LoadMainAssetAtPath(path) != null ? path : null;
        }

        private static void Open(string guid)
        {
            string path = FindPath(guid);
            if (path != null) AssetDatabase.OpenAsset(AssetDatabase.LoadMainAssetAtPath(path));
            else Application.OpenURL(OnlineDocs);
        }
    }
}
