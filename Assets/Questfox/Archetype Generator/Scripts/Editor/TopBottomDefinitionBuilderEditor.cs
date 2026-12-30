using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(TopBottomDefinitionBuilder))]
    internal class TopBottomDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {
       

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("TOP & BOTTOM SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here
        }
    }
}
