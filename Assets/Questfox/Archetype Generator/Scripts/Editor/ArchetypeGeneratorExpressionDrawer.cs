using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomPropertyDrawer(typeof(ArchetypeGeneratorExpression))]
    internal class ArchetypeGeneratorExpressionDrawer : PropertyDrawer
    {
        private const float Spacing = 2f;
        private const float RemoveButtonWidth = 20f;
        private const float WeightWidth = 70f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            SerializedProperty entries = property.FindPropertyRelative("_entries");
            float rowHeight = EditorGUIUtility.singleLineHeight + Spacing;

            float height = rowHeight; // label
            height += rowHeight; // reset-other-blend-shapes toggle
            height += entries.arraySize * rowHeight; // one row per entry
            height += rowHeight; // add button

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            SerializedProperty entries = property.FindPropertyRelative("_entries");
            SerializedProperty resetOtherProp = property.FindPropertyRelative("_resetOtherBlendShapes");
            string[] availableNames = ExpressionBlendShapeDiscovery.GetAvailableExpressionNames();

            float y = position.y;
            EditorGUI.LabelField(new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight), label, EditorStyles.boldLabel);
            y += EditorGUIUtility.singleLineHeight + Spacing;

            EditorGUI.PropertyField(new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight), resetOtherProp,
                new GUIContent("Reset Other Blend Shapes", "If enabled, every expression blend shape not listed below is included in the result at weight 0."));
            y += EditorGUIUtility.singleLineHeight + Spacing;

            int removeIndex = -1;
            for (int i = 0; i < entries.arraySize; i++)
            {
                SerializedProperty element = entries.GetArrayElementAtIndex(i);
                DrawEntryRow(new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight), element, availableNames, i, ref removeIndex);
                y += EditorGUIUtility.singleLineHeight + Spacing;
            }

            if (removeIndex >= 0)
                entries.DeleteArrayElementAtIndex(removeIndex);

            Rect addButtonRect = new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight);
            if (GUI.Button(addButtonRect, "+ Add Expression"))
            {
                entries.InsertArrayElementAtIndex(entries.arraySize);
                SerializedProperty newElement = entries.GetArrayElementAtIndex(entries.arraySize - 1);
                newElement.FindPropertyRelative("_blendShapeName").stringValue = availableNames.Length > 0 ? availableNames[0] : string.Empty;
                newElement.FindPropertyRelative("_weight").floatValue = 100f;
            }

            property.serializedObject.ApplyModifiedProperties();
            EditorGUI.EndProperty();
        }

        private static void DrawEntryRow(Rect rowRect, SerializedProperty element, string[] availableNames, int index, ref int removeIndex)
        {
            SerializedProperty nameProp = element.FindPropertyRelative("_blendShapeName");
            SerializedProperty weightProp = element.FindPropertyRelative("_weight");

            float dropdownWidth = rowRect.width - WeightWidth - RemoveButtonWidth - Spacing * 2f;
            Rect dropdownRect = new Rect(rowRect.x, rowRect.y, dropdownWidth, rowRect.height);
            Rect weightRect = new Rect(dropdownRect.xMax + Spacing, rowRect.y, WeightWidth, rowRect.height);
            Rect removeRect = new Rect(weightRect.xMax + Spacing, rowRect.y, RemoveButtonWidth, rowRect.height);

            if (availableNames.Length > 0)
            {
                int currentIndex = System.Array.IndexOf(availableNames, nameProp.stringValue);
                int newIndex = EditorGUI.Popup(dropdownRect, Mathf.Max(currentIndex, 0), availableNames);
                if (newIndex != currentIndex)
                    nameProp.stringValue = availableNames[newIndex];
            }
            else
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUI.Popup(dropdownRect, 0, new[] { "(no EX_ blend shapes found)" });
            }

            weightProp.floatValue = EditorGUI.Slider(weightRect, weightProp.floatValue, 0f, 100f);

            if (GUI.Button(removeRect, "×"))
                removeIndex = index;
        }
    }
}
