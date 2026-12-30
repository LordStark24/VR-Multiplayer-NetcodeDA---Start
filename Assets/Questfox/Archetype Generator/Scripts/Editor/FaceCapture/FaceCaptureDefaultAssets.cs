using System.IO;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureDefaultAssets
    {
        internal const string Folder = PackagePaths.DefaultRoot + "/Resources/" + FaceCaptureBodyDefaults.ResourcesFolder;

        [MenuItem("Tools/Archetype Generator/Face Capture/Create Default Settings")]
        internal static void Create()
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(PackagePaths.DefaultRoot + "/Resources", FaceCaptureBodyDefaults.ResourcesFolder);
                string tablePath = Folder + "/Default Viseme Table.asset";
                var table = AssetDatabase.LoadAssetAtPath<FaceCaptureVisemeTable>(tablePath);
                if (table == null)
                {
                    table = ScriptableObject.CreateInstance<FaceCaptureVisemeTable>();
                    AssetDatabase.CreateAsset(table, tablePath);
                }
                foreach (string guid in AssetDatabase.FindAssets("t:BodyDefinitionSO"))
                {
                    var body = AssetDatabase.LoadAssetAtPath<BodyDefinitionSO>(AssetDatabase.GUIDToAssetPath(guid));
                    if (body == null || string.IsNullOrEmpty(body.Id)) continue;
                    string path = Folder + "/" + Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(guid)) + " Face Capture.asset";
                    var existing = AssetDatabase.LoadAssetAtPath<FaceCaptureBodyDefaults>(path);
                    if (existing != null)
                    {
                        if (existing.Visemes == null) { existing.Visemes = table; EditorUtility.SetDirty(existing); }
                        continue;
                    }
                    var defaults = ScriptableObject.CreateInstance<FaceCaptureBodyDefaults>();
                    defaults.BodyDefinitionId = body.Id;
                    defaults.Visemes = table;
                    AssetDatabase.CreateAsset(defaults, path);
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.SaveAssets();
            FaceCaptureBodyDefaults.ResetCache();
            Debug.Log("[face capture] default settings created at " + Folder);
        }
    }
}
