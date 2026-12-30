using UnityEngine;
using UnityEditor;

namespace QFS
{
    [CustomEditor(typeof(TextureScanning))]
    internal class TextureScanningEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            TextureScanning scanner = (TextureScanning)target;

            GUILayout.Space(10);

            if (GUILayout.Button("Scan Texture"))
            {
                ScanTextureEditor(scanner);
            }

            if (scanner.textureToScan != null)
            {
                EditorGUILayout.LabelField("Channel Usage Results:");
                EditorGUILayout.LabelField("Red", scanner.usesR.ToString());
                EditorGUILayout.LabelField("Green", scanner.usesG.ToString());
                EditorGUILayout.LabelField("Blue", scanner.usesB.ToString());
            }
        }

        private void ScanTextureEditor(TextureScanning scanner)
        {
            Texture2D tex = scanner.textureToScan;
            if (tex == null)
            {
                Debug.LogWarning("No texture assigned to scan.");
                return;
            }

            // Get the path of the texture asset
            string path = AssetDatabase.GetAssetPath(tex);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;

            if (importer == null)
            {
                Debug.LogError("Failed to get TextureImporter for texture.");
                return;
            }

            bool wasReadable = importer.isReadable;

            // Temporarily make it readable for scanning
            if (!wasReadable)
            {
                importer.isReadable = true;
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }

            // Perform the scan
            scanner.ScanTexture();

            // Revert the readability to original
            if (!wasReadable)
            {
                importer.isReadable = false;
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
        }
    }
}
