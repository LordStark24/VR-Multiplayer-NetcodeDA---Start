using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomPropertyDrawer(typeof(ArchetypeGeneratorRecipe))]
    internal class ArchetypeGeneratorRecipeDrawer : PropertyDrawer
    {
        private const float FieldThumbnailSize = 36f;
        private const float PreviewSize = 160f;
        private const float Spacing = 4f;

        private static readonly Dictionary<(TextAsset, string), Texture2D> _textureCache = new();

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float height = EditorGUIUtility.singleLineHeight + Spacing;
            height += FieldThumbnailSize + 4f + Spacing;

            var recipe = GetAssetProperty(property).objectReferenceValue as TextAsset;
            bool isDefault = DefaultArchetypeUtility.TryGetLabel(recipe, out _);
            if (isDefault || LoadSiblingTexture(recipe, "_Texture") != null)
                height += Spacing + PreviewSize;

            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            SerializedProperty assetProp = GetAssetProperty(property);
            var recipe = assetProp.objectReferenceValue as TextAsset;
            bool isDefault = DefaultArchetypeUtility.TryGetLabel(recipe, out string defaultLabel);

            float y = position.y;

            Rect labelRect = new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(labelRect, label, EditorStyles.boldLabel);
            y += EditorGUIUtility.singleLineHeight + Spacing;

            DrawCompact(new Rect(position.x, y, position.width, CompactHeight), assetProp);
            y += CompactHeight + Spacing;

            Texture2D bodyTexture = isDefault ? null : LoadSiblingTexture(recipe, "_Texture");
            if (isDefault || bodyTexture != null)
            {
                Rect previewRect = new Rect(position.x, y, Mathf.Min(position.width, PreviewSize), PreviewSize);
                GUI.Box(previewRect, GUIContent.none);
                if (isDefault)
                    DrawDefaultLabel(previewRect, defaultLabel, 20);
                else
                    RecipeThumbnailUtility.DrawAspectFit(previewRect, bodyTexture);
            }

            EditorGUI.EndProperty();
        }

        internal const float CompactHeight = FieldThumbnailSize + 4f;

        // The clickable picker row (face thumbnail + name) without the large body preview.
        internal static void DrawCompact(Rect fieldRect, SerializedProperty assetProp)
        {
            var recipe = assetProp.objectReferenceValue as TextAsset;
            bool isDefault = DefaultArchetypeUtility.TryGetLabel(recipe, out string defaultLabel);
            EditorGUI.DrawRect(fieldRect, EditorGUIUtility.isProSkin ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.8f, 0.8f, 0.8f));

            Rect thumbRect = new Rect(fieldRect.x + 2, fieldRect.y + 2, FieldThumbnailSize, FieldThumbnailSize);
            Texture2D faceThumb = isDefault ? null : LoadSiblingTexture(recipe, "_FaceTexture");
            if (isDefault)
                DrawDefaultLabel(thumbRect, defaultLabel, 8);
            else if (faceThumb != null)
                RecipeThumbnailUtility.DrawAspectFit(thumbRect, faceThumb);
            else
                GUI.Box(thumbRect, GUIContent.none);

            Rect labelTextRect = new Rect(thumbRect.xMax + 6, fieldRect.y, fieldRect.width - FieldThumbnailSize - 12, fieldRect.height);
            string labelText = recipe != null ? recipe.name : "None (click to choose a character)";
            GUI.Label(labelTextRect, labelText, EditorStyles.wordWrappedLabel);

            EditorGUIUtility.AddCursorRect(fieldRect, MouseCursor.Link);
            HandleFieldInteraction(fieldRect, assetProp);
        }

        private static void DrawDefaultLabel(Rect rect, string text, int fontSize)
        {
            var style = new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = fontSize,
                wordWrap = true
            };
            GUI.Label(rect, text, style);
        }

        private static void HandleFieldInteraction(Rect fieldRect, SerializedProperty assetProp)
        {
            Event evt = Event.current;

            if (evt.type == EventType.MouseDown && evt.button == 0 && fieldRect.Contains(evt.mousePosition))
            {
                SerializedObject serializedObject = assetProp.serializedObject;
                string propertyPath = assetProp.propertyPath;

                RecipePickerWindow.Open(selected =>
                {
                    serializedObject.Update();
                    serializedObject.FindProperty(propertyPath).objectReferenceValue = selected;
                    serializedObject.ApplyModifiedProperties();
                });
                evt.Use();
            }

            if ((evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform) && fieldRect.Contains(evt.mousePosition))
            {
                var draggedAsset = DragAndDrop.objectReferences.Length > 0 ? DragAndDrop.objectReferences[0] as TextAsset : null;
                DragAndDrop.visualMode = draggedAsset != null ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;

                if (evt.type == EventType.DragPerform && draggedAsset != null)
                {
                    DragAndDrop.AcceptDrag();
                    assetProp.objectReferenceValue = draggedAsset;
                    assetProp.serializedObject.ApplyModifiedProperties();
                }
                evt.Use();
            }
        }

        private static SerializedProperty GetAssetProperty(SerializedProperty property)
        {
            return property.FindPropertyRelative("_asset");
        }

        private static Texture2D LoadSiblingTexture(TextAsset recipe, string suffix)
        {
            if (recipe == null)
                return null;

            var key = (recipe, suffix);
            if (_textureCache.TryGetValue(key, out var cached))
                return cached;

            Texture2D texture = null;
            string path = AssetDatabase.GetAssetPath(recipe);
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".json"))
            {
                string texturePath = path.Substring(0, path.Length - ".json".Length) + suffix + ".png";
                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            }

            _textureCache[key] = texture;
            return texture;
        }
    }
}
