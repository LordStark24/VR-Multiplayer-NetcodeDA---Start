using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(FeetDefinitionBuilder))]
    internal class FeetDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {
       

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("FEET SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here
        }
    }
}
