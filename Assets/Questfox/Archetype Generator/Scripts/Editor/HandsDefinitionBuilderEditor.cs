using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(HandsDefinitionBuilder))]
    internal class HandsDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {
       

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("HANDS SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here
        }
    }
}
