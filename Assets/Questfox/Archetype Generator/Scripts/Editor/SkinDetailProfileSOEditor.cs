using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(SkinDetailProfileSO))]
    internal sealed class SkinDetailProfileSOEditor : UnityEditor.Editor
    {
        private bool _maps;
        private bool _shape;
        private bool _encoding;
        private string _validation;
        private MessageType _validationType;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUILayout.LabelField("Shared art direction", EditorStyles.boldLabel);
                var artist = serializedObject.FindProperty("_artist");
                EditorGUILayout.PropertyField(artist.FindPropertyRelative("_freckleDensity"), new GUIContent("Freckle coverage"));
                EditorGUILayout.PropertyField(artist.FindPropertyRelative("_agePigment"), new GUIContent("Age pigmentation"));
                EditorGUILayout.PropertyField(artist.FindPropertyRelative("_wrinkleRelief"), new GUIContent("Wrinkle relief"));
                EditorGUILayout.PropertyField(artist.FindPropertyRelative("_formStrength"), new GUIContent("Soft-tissue form"));
                EditorGUILayout.PropertyField(artist.FindPropertyRelative("_expressionStrength"), new GUIContent("Expression creases"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_freckleZoneMap"), new GUIContent("Freckle zone map",
                    "Freckle zones, two panels in face rect space. \nLeft RGBA: nose, cheeks, forehead, chin and mouth (bright = early, black = never). \nRight: nose and cheek growth lines, surface stretch. \nEmpty: uses the older density map."));
                EditorGUILayout.HelpBox("These controls define a shared style. Individual characters keep their own freckles, age, seeds and regional strengths.", MessageType.Info);
                _shape = EditorGUILayout.Foldout(_shape, "Anatomy and age shape", true);
                if (_shape)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_handBackAxis"), new GUIContent("Hand dorsal axis", "Bone-local direction away from the palm. Zero disables hand detail until the rig is calibrated."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_bodyMask"), new GUIContent("Body control mask", "Optional atlas RGBA: eligibility, sun exposure, joint relief and age pigment. Pigment placement still uses seam-independent bind-space coordinates."));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_ageMorphs"), new GUIContent("Additive age shapes"), true);
                }
                _maps = EditorGUILayout.Foldout(_maps, "Advanced face artwork", true);
                if (_maps)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_chart"), new GUIContent("Millimetre face chart"));
                    var maps = serializedObject.FindProperty("_maps");
                    if (maps.arraySize == SkinDetailProfileSO.MapCount)
                    {
                        DrawMap(maps, 0, "Freckle regions and sun");
                        DrawMap(maps, 1, "Early and mature slopes");
                        DrawMap(maps, 2, "Elder slopes and fold height");
                        DrawMap(maps, 3, "Elder height and pigment masks");
                        DrawMap(maps, 4, "Soft-tissue form and slope");
                        DrawMap(maps, 5, "Smile and raised-brow slopes");
                        DrawMap(maps, 6, "Knitted-brow slope and cavity");
                    }
                    else EditorGUILayout.PropertyField(maps, true);
                    _encoding = EditorGUILayout.Foldout(_encoding, "Technical encoding", true);
                    if (_encoding)
                    {
                        EditorGUILayout.HelpBox("Artwork stores signed physical values in normalized image channels. Keep affine decoding paired with the images produced by the authoring importer.", MessageType.Info);
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_faceRect"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_mapUvScale"), new GUIContent("Padded artwork UV scale"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_decodeScale"), true);
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_decodeBias"), true);
                    }
                }
                if (serializedObject.ApplyModifiedProperties()) _validation = null;
                if (GUILayout.Button("Validate profile"))
                {
                    var errors = CharacterCompilation.SkinDetailProfileCompiler.Validate((SkinDetailProfileSO)target);
                    _validation = errors.Count == 0 ? "Native textures, encoding and anatomy metadata are valid." : string.Join("\n", errors);
                    _validationType = errors.Count == 0 ? MessageType.Info : MessageType.Error;
                }
            }
            if (!string.IsNullOrEmpty(_validation)) EditorGUILayout.HelpBox(_validation, _validationType);
        }

        private static void DrawMap(SerializedProperty maps, int index, string label)
        {
            EditorGUILayout.PropertyField(maps.GetArrayElementAtIndex(index), new GUIContent(label));
        }
    }
}
