using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using QFS;

namespace QFS
{
    /*
    /// <summary>
    /// Custom property drawer for <see cref="CharacterRecipeSO.SlotSelectionData"/>.
    /// Uses the <c>Slot</c> enum name and <c>SelectedSO.UIName</c> as the foldout label,
    /// shows thumbnails for <c>SelectedSO</c> and optionally <c>SupportingSO</c> when expanded
    /// with recipe colors applied, and hides the runtime <c>EquippedAnchorName</c> and
    /// <c>SupportingAnchorName</c> fields.
    /// </summary>
    [CustomPropertyDrawer(typeof(CharacterRecipeSO.SlotSelectionData))]
    internal class SlotSelectionDataDrawer : PropertyDrawer
    {
        private const float THUMBNAIL_SIZE = 48f;
        private const float FIELD_SPACING = 2f;
        private const float FOLDOUT_HEIGHT = 18f;
        private const int THUMBNAIL_PREVIEW_RESOLUTION = 128;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (!property.isExpanded)
                return FOLDOUT_HEIGHT;

            var selectedProp = property.FindPropertyRelative("SelectedSO");
            var supportingProp = property.FindPropertyRelative("SupportingSO");

            var selectedDef = selectedProp?.objectReferenceValue as DefinitionBaseSO;
            var supportingDef = supportingProp?.objectReferenceValue as DefinitionBaseSO;

            bool hasSelectedThumb = selectedDef != null && selectedDef.Thumbnail.Base != null;
            bool hasSupportingThumb = supportingDef != null && supportingDef.Thumbnail.Base != null;

            float height = FOLDOUT_HEIGHT + FIELD_SPACING;

            // Slot enum field
            height += EditorGUIUtility.singleLineHeight + FIELD_SPACING;
            // Thumbnail + SelectedSO row
            height += (hasSelectedThumb ? THUMBNAIL_SIZE : EditorGUIUtility.singleLineHeight) + FIELD_SPACING;
            // SupportingSO row (always shown so designer can assign it)
            height += (hasSupportingThumb ? THUMBNAIL_SIZE : EditorGUIUtility.singleLineHeight) + FIELD_SPACING;
            // BlendShapeData list
            height += EditorGUI.GetPropertyHeight(property.FindPropertyRelative("BlendShapeData"), true) + FIELD_SPACING;
            // ColorPresetData list
            height += EditorGUI.GetPropertyHeight(property.FindPropertyRelative("ColorPresetData"), true) + FIELD_SPACING;
            // SupportingColorPresetData list
            height += EditorGUI.GetPropertyHeight(property.FindPropertyRelative("SupportingColorPresetData"), true) + FIELD_SPACING;

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            var slotProp = property.FindPropertyRelative("Slot");
            var selectedProp = property.FindPropertyRelative("SelectedSO");
            var supportingProp = property.FindPropertyRelative("SupportingSO");
            var blendShapeProp = property.FindPropertyRelative("BlendShapeData");
            var colorPresetProp = property.FindPropertyRelative("ColorPresetData");
            var supportingColorProp = property.FindPropertyRelative("SupportingColorPresetData");

            string displayName = GetDisplayName(slotProp, selectedProp, label);

            var foldoutRect = new Rect(position.x, position.y, position.width, FOLDOUT_HEIGHT);
            property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, displayName, true);

            if (property.isExpanded)
            {
                EditorGUI.indentLevel++;
                float yOffset = position.y + FOLDOUT_HEIGHT + FIELD_SPACING;

                // Slot enum
                var slotRect = new Rect(position.x, yOffset, position.width, EditorGUIUtility.singleLineHeight);
                EditorGUI.PropertyField(slotRect, slotProp);
                yOffset += EditorGUIUtility.singleLineHeight + FIELD_SPACING;

                // SelectedSO thumbnail row — apply ColorPresetData colors
                var selectedColors = ReadColorItems(colorPresetProp);
                DrawThumbnailRow(position, ref yOffset, selectedProp, "Selected SO", selectedColors);

                // SupportingSO thumbnail row — apply SupportingColorPresetData colors
                var supportingColors = ReadColorItems(supportingColorProp);
                DrawThumbnailRow(position, ref yOffset, supportingProp, "Supporting SO", supportingColors);

                // BlendShapeData
                float blendHeight = EditorGUI.GetPropertyHeight(blendShapeProp, true);
                var blendRect = new Rect(position.x, yOffset, position.width, blendHeight);
                EditorGUI.PropertyField(blendRect, blendShapeProp, true);
                yOffset += blendHeight + FIELD_SPACING;

                // ColorPresetData
                float colorHeight = EditorGUI.GetPropertyHeight(colorPresetProp, true);
                var colorRect = new Rect(position.x, yOffset, position.width, colorHeight);
                EditorGUI.PropertyField(colorRect, colorPresetProp, true);
                yOffset += colorHeight + FIELD_SPACING;

                // SupportingColorPresetData
                float supportingColorHeight = EditorGUI.GetPropertyHeight(supportingColorProp, true);
                var supportingColorRect = new Rect(position.x, yOffset, position.width, supportingColorHeight);
                EditorGUI.PropertyField(supportingColorRect, supportingColorProp, true);

                EditorGUI.indentLevel--;
            }

            EditorGUI.EndProperty();
        }

        /// <summary>
        /// Reads <see cref="CharacterRecipeSO.ColorInfoItem"/> values from a serialized list property
        /// into a plain list suitable for passing to <see cref="ThumbnailPreviewUtility.GetPreviewWithColors"/>.
        /// </summary>
        private static List<CharacterRecipeSO.ColorInfoItem> ReadColorItems(SerializedProperty listProp)
        {
            var result = new List<CharacterRecipeSO.ColorInfoItem>();
            if (listProp == null) return result;

            for (int i = 0; i < listProp.arraySize; i++)
            {
                var element = listProp.GetArrayElementAtIndex(i);
                var channelProp = element.FindPropertyRelative("ColorChannel");
                var presetProp = element.FindPropertyRelative("ColorPreset");
                
                if (presetProp?.managedReferenceValue is InlineColorData preset)
                {
                    result.Add(new CharacterRecipeSO.ColorInfoItem
                    {
                        ColorChannel = (PaintChannelEnum)channelProp.enumValueIndex,
                        ColorPreset = preset
                    });
                }
            }

            return result;
        }

        /// <summary>Draws a composited thumbnail alongside an object reference field.</summary>
        private static void DrawThumbnailRow(Rect position, ref float yOffset, SerializedProperty refProp,
            string fieldLabel, List<CharacterRecipeSO.ColorInfoItem> colors)
        {
            var definition = refProp?.objectReferenceValue as DefinitionBaseSO;
            Texture2D thumb = ThumbnailPreviewUtility.GetPreviewWithColors(definition, colors, THUMBNAIL_PREVIEW_RESOLUTION);

            float indentedX = position.x + EditorGUI.indentLevel * 15f;
            float usableWidth = position.width - EditorGUI.indentLevel * 15f;

            if (thumb != null)
            {
                var thumbRect = new Rect(indentedX, yOffset, THUMBNAIL_SIZE, THUMBNAIL_SIZE);
                EditorGUI.DrawPreviewTexture(thumbRect, thumb, null, ScaleMode.ScaleToFit);

                float fieldX = indentedX + THUMBNAIL_SIZE + FIELD_SPACING;
                float fieldWidth = usableWidth - THUMBNAIL_SIZE - FIELD_SPACING;
                var fieldRect = new Rect(fieldX, yOffset + (THUMBNAIL_SIZE - EditorGUIUtility.singleLineHeight) * 0.5f,
                    fieldWidth, EditorGUIUtility.singleLineHeight);

                int prevIndent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                EditorGUI.PropertyField(fieldRect, refProp, new GUIContent(fieldLabel));
                EditorGUI.indentLevel = prevIndent;

                yOffset += THUMBNAIL_SIZE + FIELD_SPACING;
            }
            else
            {
                var fieldRect = new Rect(position.x, yOffset, position.width, EditorGUIUtility.singleLineHeight);
                EditorGUI.PropertyField(fieldRect, refProp, new GUIContent(fieldLabel));
                yOffset += EditorGUIUtility.singleLineHeight + FIELD_SPACING;
            }
        }

        /// <summary>
        /// Returns a display name combining the <c>Slot</c> enum and <c>SelectedSO.UIName</c>.
        /// Converts <c>Top_Bottom</c> to "Top &amp; Bottom" for readability.
        /// Falls back to the generic label if neither is available.
        /// </summary>
        private static string GetDisplayName(SerializedProperty slotProp, SerializedProperty selectedProp, GUIContent fallbackLabel)
        {
            string slotName = string.Empty;
            if (slotProp != null)
            {
                var slotValue = (Slots)slotProp.enumValueIndex;
                slotName = slotValue == Slots.Top_Bottom ? "Top & Bottom" : slotValue.ToString();
            }

            var definition = selectedProp?.objectReferenceValue as DefinitionBaseSO;
            string uiName = definition != null && !string.IsNullOrEmpty(definition.UIName)
                ? definition.UIName
                : string.Empty;

            if (!string.IsNullOrEmpty(slotName) && !string.IsNullOrEmpty(uiName))
                return $"{slotName} \u2014 {uiName}";

            if (!string.IsNullOrEmpty(slotName))
                return slotName;

            return fallbackLabel.text;
        }
    }*/
}
