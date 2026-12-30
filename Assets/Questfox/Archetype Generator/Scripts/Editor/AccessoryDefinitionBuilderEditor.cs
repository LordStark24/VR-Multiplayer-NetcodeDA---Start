using System.Collections;
using System.Collections.Generic;
using System.Net.WebSockets;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(AccessoryDefinitionBuilder))]
    internal class AccessoryDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {
       

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            EditorGUILayout.Space();

            EditorGUILayout.LabelField("ACCESSORY SPECIFIC DATA", EditorStyles.boldLabel);

            //add anything specific here

            if (_builder.DefinitionSO == null) return;

            var accessorySO = _builder.DefinitionSO as AccessoryDefinitionSO;

            AccessoryTypeEnum newType = (AccessoryTypeEnum)EditorGUILayout.EnumPopup("Accessory Type", accessorySO.AccessoryType);

            if (newType != accessorySO.AccessoryType)
            {
                Undo.RecordObject(accessorySO, "Change Accessory Type");
                accessorySO.AccessoryType = newType;

                _builder.ValuesChanged = true;
                EditorUtility.SetDirty(accessorySO);
            }

            //Does this hat ignore hair adaptions
            if (accessorySO.AccessoryType == AccessoryTypeEnum.Hat)
            {
                bool isIgnoring = accessorySO.IgnoreHatAdaptions;
                bool newValue = EditorGUILayout.Toggle("Hat ignores hair adaption", isIgnoring);

                if (newValue != isIgnoring)
                {
                    Undo.RecordObject(_builder.DefinitionSO, "Modify is ignoring");

                    accessorySO.IgnoreHatAdaptions = newValue;

                    EditorUtility.SetDirty(_builder.DefinitionSO);
                }
            }


            EditorGUI.indentLevel--;

        }
    }
}
