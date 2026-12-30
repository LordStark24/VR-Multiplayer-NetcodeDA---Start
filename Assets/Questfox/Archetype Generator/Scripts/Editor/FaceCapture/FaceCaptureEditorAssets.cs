using System.IO;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureEditorAssets
    {
        internal const string Root = "Assets/Archetype Generator Face Capture";

        internal static string Folder(string name)
        {
            string path = Root + "/" + name;
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(Root));
            if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(Root, name);
            return path;
        }

        internal static T Create<T>(string folder, string name) where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>();
            string path = AssetDatabase.GenerateUniqueAssetPath(Folder(folder) + "/" + name + ".asset");
            AssetDatabase.CreateAsset(asset, path);
            Undo.RegisterCreatedObjectUndo(asset, "Create " + typeof(T).Name);
            return asset;
        }
    }
}
