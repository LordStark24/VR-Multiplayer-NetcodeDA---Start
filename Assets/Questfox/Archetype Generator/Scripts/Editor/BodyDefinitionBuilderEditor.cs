using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(BodyDefinitionBuilder))]
    internal class BodyDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {
            

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("BODY SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here
        }

        protected override void DrawExcludeBodyFilterFields()
        {
            //do nothing here as a body can not be excluded from another
        }

    }
}
