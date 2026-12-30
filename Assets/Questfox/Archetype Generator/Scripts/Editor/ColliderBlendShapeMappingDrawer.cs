using System;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomPropertyDrawer(typeof(ColliderBlendShapeAdaptingController.BlendShapeMapping))]
    internal class ColliderBlendShapeMappingDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float lineHeight = EditorGUIUtility.singleLineHeight;
            float spacing = EditorGUIUtility.standardVerticalSpacing;

            if (!property.isExpanded)
                return lineHeight;

            float height = lineHeight + spacing; // foldout
            height += lineHeight + spacing; // dropdown

            height += FieldHeight(property, "Position") + spacing;
            height += FieldHeight(property, "Rotation") + spacing;
            height += FieldHeight(property, "Scale") + spacing;

            return height - spacing;
        }

        // Vector3 fields wrap to two lines instead of one once the inspector gets too narrow for
        // label + X/Y/Z side by side — asking Unity for the field's real height (rather than
        // assuming a fixed single-line row) is what keeps rows from clipping into each other.
        private static float FieldHeight(SerializedProperty property, string relativeName)
        {
            return EditorGUI.GetPropertyHeight(property.FindPropertyRelative(relativeName), true);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            SerializedProperty nameProp = property.FindPropertyRelative("BlendShapeName");
            float lineHeight = EditorGUIUtility.singleLineHeight;
            float spacing = EditorGUIUtility.standardVerticalSpacing;
            float y = position.y;

            string displayName = string.IsNullOrEmpty(nameProp.stringValue) ? "(no blend shape selected)" : nameProp.stringValue;
            Rect foldoutRect = new Rect(position.x, y, position.width, lineHeight);
            property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, displayName, true);
            y += lineHeight + spacing;

            if (property.isExpanded)
            {
                EditorGUI.indentLevel++;

                Rect dropdownRect = new Rect(position.x, y, position.width, lineHeight);
                DrawBlendShapeDropdown(dropdownRect, property, nameProp);
                y += lineHeight + spacing;

                y = DrawField(position, y, spacing, property.FindPropertyRelative("Position"));
                y = DrawField(position, y, spacing, property.FindPropertyRelative("Rotation"));
                y = DrawField(position, y, spacing, property.FindPropertyRelative("Scale"));

                EditorGUI.indentLevel--;
            }

            EditorGUI.EndProperty();
        }

        private static float DrawField(Rect position, float y, float spacing, SerializedProperty prop)
        {
            float height = EditorGUI.GetPropertyHeight(prop, true);
            EditorGUI.PropertyField(new Rect(position.x, y, position.width, height), prop, true);
            return y + height + spacing;
        }

        // Populated from the controller's TargetRenderer mesh so you pick a real blend shape name
        // instead of typing one in by hand.
        private static void DrawBlendShapeDropdown(Rect rect, SerializedProperty mappingProperty, SerializedProperty nameProp)
        {
            string[] availableNames = GetAvailableBlendShapeNames(mappingProperty);
            if (availableNames.Length == 0)
            {
                EditorGUI.PropertyField(rect, nameProp, new GUIContent("Blend Shape Name"));
                return;
            }

            int currentIndex = Array.IndexOf(availableNames, nameProp.stringValue);
            int newIndex = EditorGUI.Popup(rect, "Blend Shape Name", Mathf.Max(currentIndex, 0), availableNames);
            if (newIndex != currentIndex)
                nameProp.stringValue = availableNames[newIndex];
        }

        private static string[] GetAvailableBlendShapeNames(SerializedProperty property)
        {
            var controller = property.serializedObject.targetObject as ColliderBlendShapeAdaptingController;
            Mesh mesh = controller != null && controller.TargetRenderer != null ? controller.TargetRenderer.sharedMesh : null;
            if (mesh == null) return Array.Empty<string>();

            var names = new string[mesh.blendShapeCount];
            for (int i = 0; i < mesh.blendShapeCount; i++)
                names[i] = mesh.GetBlendShapeName(i);
            return names;
        }
    }
}
