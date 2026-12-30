#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(MultiDefinitionBuilder))]
    internal class MultiDefinitionBuilderEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.Space();            
            var buttonStyle = new GUIStyle(GUI.skin.button); 
            buttonStyle.fixedHeight = 50;
            if (GUILayout.Button("Build", buttonStyle))
            {
                ((MultiDefinitionBuilder)target).Build();
            }
        }
    }
}
#endif
