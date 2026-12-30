using System;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomPropertyDrawer(typeof(ColorPresetInfo.ColorPresetInfoItem))]
    internal class ColorPresetInfoItemDrawer : PropertyDrawer
    {
        private const float Spacing = 4f;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            float lineHeight = EditorGUIUtility.singleLineHeight;
            float y = position.y;

            var weightProp = property.FindPropertyRelative("Weight");
            var colorsProp = property.FindPropertyRelative("Colors");

            // Weight field
            Rect weightRect = new(position.x, y, position.width, lineHeight);
            EditorGUI.PropertyField(weightRect, weightProp);

            y += lineHeight + Spacing;

            // Color rows
            foreach (ColorPresetInfo.PaintChannelEnum channel in Enum.GetValues(typeof(ColorPresetInfo.PaintChannelEnum)))
            {
                SerializedProperty itemProp = GetOrCreateItem(colorsProp, channel);

                var colorPresetProp = itemProp.FindPropertyRelative("ColorPreset");

                var colorProp = colorPresetProp.FindPropertyRelative("_color");
                var smoothnessProp = colorPresetProp.FindPropertyRelative("_smoothness");
                var metalicProp = colorPresetProp.FindPropertyRelative("_metalic");

                Rect rowRect = new(position.x, y, position.width, lineHeight);

                float labelWidth = 120f;
                float fieldWidth = (rowRect.width - labelWidth - 10f) / 3f;

                Rect labelRect = new(rowRect.x, rowRect.y, labelWidth, lineHeight);
                Rect colorRect = new(labelRect.xMax + 5f, rowRect.y, fieldWidth, lineHeight);
                Rect smoothRect = new(colorRect.xMax + 5f, rowRect.y, fieldWidth, lineHeight);
                Rect metalRect = new(smoothRect.xMax + 5f, rowRect.y, fieldWidth, lineHeight);

                EditorGUI.LabelField(labelRect, channel.ToString());

                EditorGUI.PropertyField(colorRect, colorProp, GUIContent.none);
                EditorGUI.PropertyField(smoothRect, smoothnessProp, GUIContent.none);
                EditorGUI.PropertyField(metalRect, metalicProp, GUIContent.none);

                y += lineHeight + Spacing;
            }

            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            int enumCount = Enum.GetValues(typeof(ColorPresetInfo.PaintChannelEnum)).Length;

            // +1 for Weight field
            return (enumCount + 1) * (EditorGUIUtility.singleLineHeight + Spacing);
        }

        private SerializedProperty GetOrCreateItem(SerializedProperty colorsProp, ColorPresetInfo.PaintChannelEnum channel)
        {
            for (int i = 0; i < colorsProp.arraySize; i++)
            {
                var element = colorsProp.GetArrayElementAtIndex(i);
                var channelProp = element.FindPropertyRelative("ColorChannel");

                if ((ColorPresetInfo.PaintChannelEnum)channelProp.enumValueIndex == channel)
                    return element;
            }

            int index = colorsProp.arraySize;
            colorsProp.InsertArrayElementAtIndex(index);

            var newElement = colorsProp.GetArrayElementAtIndex(index);

            newElement.FindPropertyRelative("ColorChannel").enumValueIndex = (int)channel;

            return newElement;
        }
    }
}
