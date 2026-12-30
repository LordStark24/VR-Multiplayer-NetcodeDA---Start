using UnityEditor;
using UnityEngine;
using QFS;

namespace QFS
{
    /// <summary>
    /// Custom property drawer for <see cref="WeightedClothingItem"/>.
    /// Shows the item's Thumbnail.Base and UIName instead of generic "Element X" labels.
    /// </summary>
    [CustomPropertyDrawer(typeof(WeightedClothingItem))]
    internal class WeightedClothingItemDrawer : PropertyDrawer
    {
        private const float THUMBNAIL_SIZE = 48f;
        private const float FIELD_SPACING = 2f;
        private const float FOLDOUT_HEIGHT = 18f;
        private const int THUMBNAIL_PREVIEW_RESOLUTION = 128;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (!property.isExpanded)
                return FOLDOUT_HEIGHT;

            var itemProp = property.FindPropertyRelative("Item");
            float height = FOLDOUT_HEIGHT + FIELD_SPACING;

            // Thumbnail + Item field row
            height += Mathf.Max(THUMBNAIL_SIZE, EditorGUIUtility.singleLineHeight) + FIELD_SPACING;
            // Weight field
            height += EditorGUIUtility.singleLineHeight + FIELD_SPACING;

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            var itemProp = property.FindPropertyRelative("Item");
            var weightProp = property.FindPropertyRelative("Weight");

            string displayName = GetDisplayName(itemProp, label);

            // Foldout header
            var foldoutRect = new Rect(position.x, position.y, position.width, FOLDOUT_HEIGHT);
            property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, displayName, true);

            if (property.isExpanded)
            {
                EditorGUI.indentLevel++;
                float yOffset = position.y + FOLDOUT_HEIGHT + FIELD_SPACING;

                // Thumbnail + Item field row
                DrawThumbnailRow(position, ref yOffset, itemProp);

                // Weight field
                var weightRect = new Rect(position.x, yOffset, position.width, EditorGUIUtility.singleLineHeight);
                EditorGUI.PropertyField(weightRect, weightProp);

                EditorGUI.indentLevel--;
            }

            EditorGUI.EndProperty();
        }

        /// <summary>Draws the composited thumbnail preview alongside the Item object field.</summary>
        private static void DrawThumbnailRow(Rect position, ref float yOffset, SerializedProperty itemProp)
        {
            float rowHeight = Mathf.Max(THUMBNAIL_SIZE, EditorGUIUtility.singleLineHeight);
            var definition = itemProp.objectReferenceValue as DefinitionBaseSO;
            Texture2D thumb = ThumbnailPreviewUtility.GetPreview(definition, THUMBNAIL_PREVIEW_RESOLUTION);

            float indentedX = position.x + EditorGUI.indentLevel * 15f;
            float usableWidth = position.width - EditorGUI.indentLevel * 15f;

            if (thumb != null)
            {
                // Thumbnail
                var thumbRect = new Rect(indentedX, yOffset, THUMBNAIL_SIZE, THUMBNAIL_SIZE);
                EditorGUI.DrawPreviewTexture(thumbRect, thumb, null, ScaleMode.ScaleToFit);

                // Item field next to thumbnail
                float fieldX = indentedX + THUMBNAIL_SIZE + FIELD_SPACING;
                float fieldWidth = usableWidth - THUMBNAIL_SIZE - FIELD_SPACING;
                var fieldRect = new Rect(fieldX, yOffset + (THUMBNAIL_SIZE - EditorGUIUtility.singleLineHeight) * 0.5f,
                    fieldWidth, EditorGUIUtility.singleLineHeight);

                // Draw without label to save space since the foldout already shows the name
                int prevIndent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                EditorGUI.PropertyField(fieldRect, itemProp, GUIContent.none);
                EditorGUI.indentLevel = prevIndent;
            }
            else
            {
                // No thumbnail — just the object field at full width
                var fieldRect = new Rect(position.x, yOffset, position.width, EditorGUIUtility.singleLineHeight);
                EditorGUI.PropertyField(fieldRect, itemProp);
                rowHeight = EditorGUIUtility.singleLineHeight;
            }

            yOffset += rowHeight + FIELD_SPACING;
        }

        /// <summary>Returns the UIName from the referenced definition, or falls back to the default label.</summary>
        private static string GetDisplayName(SerializedProperty itemProp, GUIContent fallbackLabel)
        {
            var definition = itemProp.objectReferenceValue as DefinitionBaseSO;
            if (definition != null && !string.IsNullOrEmpty(definition.UIName))
                return definition.UIName;

            return fallbackLabel.text;
        }
    }
}
