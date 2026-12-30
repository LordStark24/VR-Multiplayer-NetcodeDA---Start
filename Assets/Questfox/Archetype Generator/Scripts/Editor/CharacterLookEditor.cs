using System.Collections.Generic;
using UnityEditor;

namespace QFS
{
    // Character Look's Inspector: the everyday settings on top, the fine-tuning numbers in one "Advanced" foldout,
    // closed until opened.
    [CustomEditor(typeof(CharacterLook))]
    [CanEditMultipleObjects]
    internal class CharacterLookEditor : UnityEditor.Editor
    {
        // The first field of the advanced settings; everything declared after it goes in the foldout.
        internal const string FirstAdvancedField = nameof(CharacterLook.EyeYaw);
        const string AdvancedOpenKey = "QFS.CharacterLook.AdvancedOpen";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            SplitProperties(serializedObject, out var main, out var advanced);
            foreach (var property in main)
                EditorGUILayout.PropertyField(property, true);

            EditorGUILayout.Space();
            bool open = SessionState.GetBool(AdvancedOpenKey, false);
            bool nowOpen = EditorGUILayout.Foldout(open, "Advanced", true);
            if (nowOpen != open) SessionState.SetBool(AdvancedOpenKey, nowOpen);
            if (nowOpen)
            {
                EditorGUI.indentLevel++;
                foreach (var property in advanced)
                    EditorGUILayout.PropertyField(property, true);
                EditorGUI.indentLevel--;
            }

            serializedObject.ApplyModifiedProperties();
        }

        // The visible properties in declaration order (without the script field), split at the first advanced field.
        internal static void SplitProperties(SerializedObject serializedObject, out List<SerializedProperty> main,
            out List<SerializedProperty> advanced)
        {
            main = new List<SerializedProperty>();
            advanced = new List<SerializedProperty>();
            var list = main;
            var iterator = serializedObject.GetIterator();
            for (bool enterChildren = true; iterator.NextVisible(enterChildren); enterChildren = false)
            {
                if (iterator.propertyPath == "m_Script") continue;
                if (iterator.propertyPath == FirstAdvancedField) list = advanced;
                list.Add(iterator.Copy());
            }
        }
    }
}
