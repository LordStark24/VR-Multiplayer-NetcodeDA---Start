using UnityEditor;
using UnityEngine;
using QFS;

namespace QFS
{
    /// <summary>
    /// Custom inspector for <see cref="ClothingCollectionSO"/>.
    /// Draws a thumbnail strip inline with each list's foldout header so all
    /// items are visible at a glance without expanding individual elements.
    /// </summary>
    [CustomEditor(typeof(ClothingCollectionSO))]
    internal class ClothingPaletteSOEditor : UnityEditor.Editor
    {
        private const float THUMB_SIZE = 28f;
        private const float THUMB_SPACING = 2f;
        private const int THUMB_RESOLUTION = 64;

        private static readonly string[] _clothingListNames =
        {
            "HairItems", "TopItems", "BottomItems", "HandItems", "FeetItems"
        };

        private static readonly string _accessoryListName = "Accessories";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("CollectionName"));
            EditorGUILayout.Space(2f);

            foreach (var listName in _clothingListNames)
                DrawListWithInlineStrip(serializedObject.FindProperty(listName), isAccessory: false);

            DrawListWithInlineStrip(serializedObject.FindProperty(_accessoryListName), isAccessory: true);

            EditorGUILayout.PropertyField(serializedObject.FindProperty("FullOutfitChance"));

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Draws the list foldout header with a thumbnail strip on the same line,
        /// then the expanded list contents below it when open.
        /// </summary>
        private static void DrawListWithInlineStrip(SerializedProperty listProp, bool isAccessory)
        {
            float lineHeight = EditorGUIUtility.singleLineHeight;

            // Reserve the header row — tall enough to fit the thumbnails
            float rowHeight = Mathf.Max(lineHeight, THUMB_SIZE);
            var headerRect = GUILayoutUtility.GetRect(0f, rowHeight + 2f, GUILayout.ExpandWidth(true));
            headerRect.y += 1f;
            headerRect.height = rowHeight;

            // Foldout in the label portion
            string label = $"{listProp.displayName} ({listProp.arraySize})";
            var foldoutRect = new Rect(headerRect.x, headerRect.y + (rowHeight - lineHeight) * 0.5f,
                EditorGUIUtility.labelWidth, lineHeight);
            listProp.isExpanded = EditorGUI.Foldout(foldoutRect, listProp.isExpanded, label, true);

            // Measure actual rendered text width so thumbnails sit tight against the label
            float textWidth = EditorStyles.foldout.CalcSize(new GUIContent(label)).x;
            float stripX = headerRect.x + textWidth;
            float stripWidth = headerRect.width - textWidth;
            DrawInlineStrip(listProp, stripX, headerRect.y, stripWidth, rowHeight);

            // Expanded list contents
            if (listProp.isExpanded)
            {
                EditorGUI.indentLevel++;
                for (int i = 0; i < listProp.arraySize; i++)
                    EditorGUILayout.PropertyField(listProp.GetArrayElementAtIndex(i), true);

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("+", GUILayout.Width(20f)))
                    listProp.InsertArrayElementAtIndex(listProp.arraySize);
                if (listProp.arraySize > 0 && GUILayout.Button("-", GUILayout.Width(20f)))
                    listProp.DeleteArrayElementAtIndex(listProp.arraySize - 1);
                EditorGUILayout.EndHorizontal();

                EditorGUI.indentLevel--;
                EditorGUILayout.Space(2f);
            }
        }

        /// <summary>
        /// Draws a row of composited thumbnails within the given horizontal bounds.
        /// Thumbnails are right-aligned and clipped if there isn't enough space.
        /// </summary>
        private static void DrawInlineStrip(SerializedProperty listProp, float x, float y, float maxWidth, float rowHeight)
        {
            int count = listProp.arraySize;
            if (count == 0)
                return;

            float thumbY = y + (rowHeight - THUMB_SIZE) * 0.5f;
            float totalWidth = count * (THUMB_SIZE + THUMB_SPACING) - THUMB_SPACING;

            // Start from the left edge, clip if too many items
            float curX = x;
            for (int i = 0; i < count; i++)
            {
                if (curX + THUMB_SIZE > x + maxWidth)
                    break;

                var element = listProp.GetArrayElementAtIndex(i);
                var itemProp = element.FindPropertyRelative("Item");
                var definition = itemProp?.objectReferenceValue as DefinitionBaseSO;
                var preview = ThumbnailPreviewUtility.GetPreview(definition, THUMB_RESOLUTION);

                if (preview != null)
                {
                    var rect = new Rect(curX, thumbY, THUMB_SIZE, THUMB_SIZE);
                    EditorGUI.DrawPreviewTexture(rect, preview, null, ScaleMode.ScaleToFit);
                    GUI.Label(rect, new GUIContent(string.Empty, definition.UIName));
                }

                curX += THUMB_SIZE + THUMB_SPACING;
            }
        }
    }
}
