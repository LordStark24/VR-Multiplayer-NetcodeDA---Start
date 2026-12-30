using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(TopDefinitionBuilder))]
    internal class TopDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {

       

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("TOP SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here
        }
    }
}
