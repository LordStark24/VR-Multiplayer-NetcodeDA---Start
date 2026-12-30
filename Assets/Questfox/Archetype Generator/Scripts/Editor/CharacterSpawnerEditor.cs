using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(CharacterSpawner))]
    internal class CharacterSpawnerEditor : UnityEditor.Editor
    {
        private SerializedProperty _recipeProp;
        private SerializedProperty _appearanceOptionProp;
        private SerializedProperty _expressionMapProp;
        private SerializedProperty _lookAtStrengthProp;
        private SerializedProperty _lookAtPositionProp;
        // Export as Prefab's "Add Character Look" box: off unless the character's low glasses need it (then ticked in
        // advance). The user's own tick or untick holds until that need changes.
        private bool? _addLookChoice;
        private bool _lookNeeded;
        private ResolvedCharacter _lookCheckedFor;

        private void OnEnable()
        {
            _recipeProp = serializedObject.FindProperty("_recipeJson");
            _appearanceOptionProp = serializedObject.FindProperty("_appearanceOption");
            _expressionMapProp = serializedObject.FindProperty("_expressionMap");
            _lookAtStrengthProp = serializedObject.FindProperty("_lookAtStrength");
            _lookAtPositionProp = serializedObject.FindProperty("_lookAtPosition");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));
            }

            EditorGUILayout.PropertyField(_recipeProp);

            EditorGUILayout.Space();
            bool magicaActive = serializedObject.FindProperty("_magicaActive").boolValue;
            DrawPropertiesExcluding(serializedObject, "m_Script", "_recipeJson", "_appearanceOption", "_expressionMap", "_lookAtStrength", "_lookAtPosition");

            serializedObject.ApplyModifiedProperties();

            CharacterSpawner spawner = (CharacterSpawner)target;
            if (spawner.MagicaActiveNow != magicaActive)
                spawner.SetMagicaActive(spawner.MagicaActiveNow);

            if (spawner.SeedFromOtherSamplerVersion)
                EditorGUILayout.HelpBox("This seed was chosen with an older character sampler, so it now builds a different character.", MessageType.Warning);
            if (GUILayout.Button("New Seed"))
            {
                Undo.RecordObject(spawner, "New Seed");
                spawner.SetSeed(RecipeRandom.NewSeed());
                EditorUtility.SetDirty(spawner);
                if (spawner.ActiveRecipe != null)
                    spawner.SpawnCharacter();
            }

            EditorGUILayout.Space();

            if (GUILayout.Button("Spawn Character"))
            {
                spawner.SpawnCharacter();
                EditorUtility.SetDirty(spawner);
            }

            if (GUILayout.Button("Delete Character"))
            {
                spawner.DeleteCharacter();
                EditorUtility.SetDirty(spawner);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Export", EditorStyles.boldLabel);
            var lodGroup = spawner.GetComponentInChildren<LODGroup>(true);
            if (lodGroup != null && GUILayout.Button("Select native LOD settings")) Selection.activeObject = lodGroup;
            using (new EditorGUI.DisabledScope(!CharacterPrefabExporter.CanExport(spawner, out string exportBlocked)))
            {
                bool addLook = AddLookBox(spawner);
                if (GUILayout.Button(new GUIContent("Export as Prefab", exportBlocked ??
                        "Saves this character as a plain prefab with its own meshes and materials in " + CharacterPrefabExporter.ExportRoot + ", preserving the active pipeline.")))
                    CharacterPrefabExporter.ExportFromInspector(spawner, addLook);
                if (GUILayout.Button(new GUIContent("Export as Unity Package...", exportBlocked ??
                        "A prefab package for another project using the same render pipeline, preserving all native material settings.")))
                    CharacterPrefabExporter.ExportPackageFromInspector(spawner);
                if (GUILayout.Button(new GUIContent("Export for URP + HDRP...", exportBlocked ??
                        "A cross-pipeline Unity package. Unsupported material settings are reported before export.")))
                    CharacterPrefabExporter.ExportPackageFromInspector(spawner, portable: true);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Look At", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_lookAtStrengthProp);
            EditorGUILayout.PropertyField(_lookAtPositionProp);
            serializedObject.ApplyModifiedProperties();

            if (GUILayout.Button("Update Look At"))
            {
                spawner.UpdateLookAt();
                EditorUtility.SetDirty(spawner);
            }

            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(_appearanceOptionProp);
            serializedObject.ApplyModifiedProperties();

            if (GUILayout.Button("Set Appearance Option"))
            {
                spawner.ApplyAppearanceOption();
                EditorUtility.SetDirty(spawner);
            }

            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(_expressionMapProp);
            serializedObject.ApplyModifiedProperties();

            if (GUILayout.Button("Apply Expressions"))
            {
                spawner.ApplyExpressionMap();
                EditorUtility.SetDirty(spawner);
            }
        }

        private bool AddLookBox(CharacterSpawner spawner)
        {
            var current = CharacterPrefabExporter.BuiltCharacter(spawner);
            if (!ReferenceEquals(current, _lookCheckedFor))
            {
                _lookCheckedFor = current;
                bool needed = CharacterPrefabExporter.LowGlassesNeedLook(spawner);
                if (needed != _lookNeeded) _addLookChoice = null;
                _lookNeeded = needed;
            }
            bool addLook = _addLookChoice ?? _lookNeeded;
            bool ticked = EditorGUILayout.ToggleLeft("Add Character Look (looks at a target)", addLook);
            if (ticked != addLook) _addLookChoice = ticked;
            // The Unity package exports never add it: they stay plain (no generator scripts), so the other project
            // doesn't need the generator.
            EditorGUILayout.LabelField((_lookNeeded
                ? "This character's over-the-glasses look needs Character Look. Added for you; untick to leave it out."
                : "Gaze, blinks and the chin tilt for low glasses.")
                + " Export as Prefab only: the Unity package exports stay plain, without generator scripts.", EditorStyles.wordWrappedMiniLabel);
            return ticked;
        }
    }
}
