using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomPropertyDrawer(typeof(ArchetypeGeneratorAppearanceOption))]
    internal class ArchetypeGeneratorAppearanceOptionDrawer : PropertyDrawer
    {
        private const float FieldThumbnailSize = 36f;
        private const float PreviewSize = 160f;
        private const float Spacing = 4f;
        private const float ColorFieldSize = 36f;
        private const float ColorFieldSpacing = 4f;
        private const int FieldThumbnailResolution = 64;
        private const int PreviewResolution = 256;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float height = EditorGUIUtility.singleLineHeight + Spacing;
            height += FieldThumbnailSize + 4f + Spacing;

            var definition = GetDefinitionProperty(property).objectReferenceValue as DefinitionBaseSO;

            if (definition != null && definition.ColorCount > 0)
                height += ColorFieldSize + Spacing;

            if (!AppearanceOptionDisplayUtility.IsEmptyOption(definition) && ThumbnailPreviewUtility.GetPreviewOnBlack(definition, PreviewResolution) != null)
                height += Spacing + PreviewSize;

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            SerializedProperty defProp = GetDefinitionProperty(property);
            var definition = defProp.objectReferenceValue as DefinitionBaseSO;

            float y = position.y;

            Rect labelRect = new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(labelRect, label, EditorStyles.boldLabel);
            y += EditorGUIUtility.singleLineHeight + Spacing;

            Rect fieldRect = new Rect(position.x, y, position.width, FieldThumbnailSize + 4f);
            EditorGUI.DrawRect(fieldRect, EditorGUIUtility.isProSkin ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.8f, 0.8f, 0.8f));

            bool isEmpty = AppearanceOptionDisplayUtility.IsEmptyOption(definition);

            Rect thumbRect = new Rect(fieldRect.x + 2, fieldRect.y + 2, FieldThumbnailSize, FieldThumbnailSize);
            if (isEmpty)
            {
                DrawEmptyIcon(thumbRect);
            }
            else
            {
                Texture2D thumb = ThumbnailPreviewUtility.GetPreviewOnBlack(definition, FieldThumbnailResolution);
                if (thumb != null)
                    EditorGUI.DrawPreviewTexture(thumbRect, thumb, null, ScaleMode.ScaleToFit);
                else
                    GUI.Box(thumbRect, GUIContent.none);
            }

            Rect labelTextRect = new Rect(thumbRect.xMax + 6, fieldRect.y, fieldRect.width - FieldThumbnailSize - 12, fieldRect.height);
            string labelText = definition != null
                ? AppearanceOptionDisplayUtility.GetDisplayName(definition)
                : "None (click to choose an option)";
            GUI.Label(labelTextRect, labelText, EditorStyles.wordWrappedLabel);

            EditorGUIUtility.AddCursorRect(fieldRect, MouseCursor.Link);
            HandleFieldInteraction(fieldRect, defProp);

            y += FieldThumbnailSize + 4f + Spacing;

            int colorCount = definition != null ? definition.ColorCount : 0;
            if (colorCount > 0)
            {
                y = DrawColors(property, position, y, colorCount);
            }

            if (!isEmpty)
            {
                Texture2D preview = ThumbnailPreviewUtility.GetPreviewOnBlack(definition, PreviewResolution);
                if (preview != null)
                {
                    Rect previewRect = new Rect(position.x, y, Mathf.Min(position.width, PreviewSize), PreviewSize);
                    GUI.Box(previewRect, GUIContent.none);
                    EditorGUI.DrawPreviewTexture(previewRect, preview, null, ScaleMode.ScaleToFit);
                }
            }

            EditorGUI.EndProperty();
        }

        private static void HandleFieldInteraction(Rect fieldRect, SerializedProperty defProp)
        {
            Event evt = Event.current;

            if (evt.type == EventType.MouseDown && evt.button == 0 && fieldRect.Contains(evt.mousePosition))
            {
                SerializedObject serializedObject = defProp.serializedObject;
                string propertyPath = defProp.propertyPath;

                AppearanceOptionPickerWindow.Open(selected =>
                {
                    serializedObject.Update();
                    serializedObject.FindProperty(propertyPath).objectReferenceValue = selected;
                    serializedObject.ApplyModifiedProperties();
                });
                evt.Use();
            }

            if ((evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform) && fieldRect.Contains(evt.mousePosition))
            {
                var draggedAsset = DragAndDrop.objectReferences.Length > 0 ? DragAndDrop.objectReferences[0] as DefinitionBaseSO : null;
                DragAndDrop.visualMode = draggedAsset != null ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;

                if (evt.type == EventType.DragPerform && draggedAsset != null)
                {
                    DragAndDrop.AcceptDrag();
                    defProp.objectReferenceValue = draggedAsset;
                    defProp.serializedObject.ApplyModifiedProperties();
                }
                evt.Use();
            }
        }

        // One color swatch per paint channel the definition uses (DefinitionBaseSO.ColorCount),
        // side by side with no labels. Resizes _colors to match colorCount, so it always tracks
        // whichever definition is currently picked.
        private static float DrawColors(SerializedProperty property, Rect position, float y, int colorCount)
        {
            var colorsProp = GetColorsProperty(property);
            if (colorsProp.arraySize != colorCount)
                colorsProp.arraySize = colorCount;

            float totalSpacing = ColorFieldSpacing * (colorCount - 1);
            float fieldWidth = (position.width - totalSpacing) / colorCount;
            Rect colorRect = new Rect(position.x, y, fieldWidth, ColorFieldSize);

            for (int i = 0; i < colorCount; i++)
            {
                var colorElement = colorsProp.GetArrayElementAtIndex(i);
                colorElement.colorValue = EditorGUI.ColorField(colorRect, GUIContent.none, colorElement.colorValue, true, true, false);
                colorRect.x += fieldWidth + ColorFieldSpacing;
            }

            return y + ColorFieldSize + Spacing;
        }

        private static SerializedProperty GetDefinitionProperty(SerializedProperty property)
        {
            return property.FindPropertyRelative("_definition");
        }

        private static SerializedProperty GetColorsProperty(SerializedProperty property)
        {
            return property.FindPropertyRelative("_colors");
        }

        private static readonly GUIStyle EmptyIconStyle = new GUIStyle(EditorStyles.boldLabel)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 18
        };

        internal static void DrawEmptyIcon(Rect rect)
        {
            GUI.Box(rect, GUIContent.none);
            Color prevColor = GUI.color;
            GUI.color = new Color(0.9f, 0.35f, 0.35f);
            GUI.Label(rect, "✕", EmptyIconStyle);
            GUI.color = prevColor;
        }
    }
}
