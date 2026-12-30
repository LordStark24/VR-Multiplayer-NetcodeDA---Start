using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(BottomDefinitionBuilder))]
    internal class BottomDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {

       

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("BOTTOM SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here
        }
    }
}
