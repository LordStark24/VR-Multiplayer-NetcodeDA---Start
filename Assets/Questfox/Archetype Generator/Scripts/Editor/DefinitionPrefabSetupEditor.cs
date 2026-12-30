using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(DefinitionPrefabSetup))]
    internal class DefinitionPrefabSetupEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var setup = (DefinitionPrefabSetup)target;

            EditorGUILayout.LabelField("Definition Prefab Setup", EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            EditorGUILayout.HelpBox(
                setup.LoadedDefinition != null
                    ? $"Currently editing: {DisplayName(setup.LoadedDefinition)}"
                    : "Nothing loaded.",
                MessageType.Info);

            EditorGUILayout.Space(8);
            EditorGUILayout.BeginHorizontal();

            // Disabled in Play mode: the spawned instance may be the full-character preview rig
            // swapped in by DefinitionPrefabSetup.Awake, not the isolated item prefab — saving that
            // over the definition's real PrefabTemplate would clobber it.
            using (new EditorGUI.DisabledScope(setup.LoadedDefinition == null || setup.SpawnedInstance == null || Application.isPlaying))
            {
                if (GUILayout.Button("Save"))
                {
                    if (!SaveCurrent(setup))
                        EditorUtility.DisplayDialog("Save Failed", "Could not save the prefab. See Console for details.", "OK");
                }
            }

            EditorGUILayout.EndHorizontal();
        }

        // ── Save ─────────────────────────────────────────────────────────────────

        private static bool SaveCurrent(DefinitionPrefabSetup setup)
        {
            if (setup.LoadedDefinition == null || setup.SpawnedInstance == null) return false;
            if (setup.LoadedDefinition.PrefabTemplate == null) return false;

            var path = AssetDatabase.GetAssetPath(setup.LoadedDefinition.PrefabTemplate);
            if (string.IsNullOrEmpty(path)) return false;

            PrefabUtility.SaveAsPrefabAsset(setup.SpawnedInstance, path, out bool success);
            if (success)
                Debug.Log($"[DefinitionPrefabSetup] Saved '{DisplayName(setup.LoadedDefinition)}' prefab template at '{path}'.");
            return success;
        }

        private static string DisplayName(DefinitionBaseSO def) =>
            string.IsNullOrEmpty(def.UIName) ? def.name : def.UIName;
    }
}
