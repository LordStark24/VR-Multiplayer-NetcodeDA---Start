using UnityEditor;
using UnityEngine;

namespace QFS
{
    // Character Idle's Inspector: three settings, each "from the character" or set by hand, and in Play mode what it
    // is doing (playing, or why it stepped aside).
    [CustomEditor(typeof(CharacterIdle))]
    [CanEditMultipleObjects]
    internal class CharacterIdleEditor : UnityEditor.Editor
    {
        static readonly GUIContent[] Sources = { new GUIContent("From the character"), new GUIContent("Set") };

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            Choice("_livelinessFromCharacter", "_liveliness", "Liveliness", "Calm", "Lively");
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_headExpression"), new GUIContent("Head Expression",
                "How big the head poses are while the character holds a look: 0 none, 1 subtle, 2 as in the generator."));
            Choice("_moodFromCharacter", "_mood", "Mood", "Shy", "Playful");
            serializedObject.ApplyModifiedProperties();

            if (Application.isPlaying && !serializedObject.isEditingMultipleObjects)
                EditorGUILayout.HelpBox(((CharacterIdle)target).Status, MessageType.None);
        }

        // A "from the character / set" choice, with a slider when set.
        void Choice(string fromName, string valueName, string label, string low, string high)
        {
            var from = serializedObject.FindProperty(fromName);
            var value = serializedObject.FindProperty(valueName);
            var tip = from.tooltip;
            EditorGUI.showMixedValue = from.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            int pick = EditorGUILayout.Popup(new GUIContent(label, tip), from.boolValue ? 0 : 1, Sources);
            if (EditorGUI.EndChangeCheck()) from.boolValue = pick == 0;
            EditorGUI.showMixedValue = false;
            if (from.boolValue && !from.hasMultipleDifferentValues) return;
            EditorGUI.indentLevel++;
            EditorGUILayout.Slider(value, 0f, 1f, new GUIContent(low + " ... " + high, value.tooltip));
            EditorGUI.indentLevel--;
        }
    }
}
