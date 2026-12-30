using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using QFS;

namespace QFS
{
    /// <summary>
    /// Custom inspector for <see cref="DefinitionBaseSO"/> and all subclasses.
    /// Draws an inline thumbnail preview at the top of the Inspector, and overrides
    /// <see cref="RenderStaticPreview"/> to show the base thumbnail in the Project view.
    /// </summary>
    [CustomEditor(typeof(DefinitionBaseSO), true)]
    internal class DefinitionBaseSOEditor : UnityEditor.Editor
    {
        private const float MAX_PREVIEW_SIZE = 200f;
        private const float PREVIEW_PADDING = 32f;
        private const float PREVIEW_SPACING = 6f;
        private const int INSPECTOR_PREVIEW_RESOLUTION = 400;

        private DefinitionBaseSO _target;

        private void OnEnable()
        {
            _target = (DefinitionBaseSO)target;
        }

        private const float INCOMPATIBLE_ENTRY_HEIGHT = 28f;
        private const float INCOMPATIBLE_REMOVE_WIDTH = 20f;
        private const int INCOMPATIBLE_THUMBNAIL_RESOLUTION = 64;

        /// <summary>Draws composited thumbnail preview then default inspector fields.</summary>
        public override void OnInspectorGUI()
        {
            var preview = ThumbnailPreviewUtility.GetPreview(_target, INSPECTOR_PREVIEW_RESOLUTION);
            if (preview != null)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                float previewSize = Mathf.Min(EditorGUIUtility.currentViewWidth - PREVIEW_PADDING, MAX_PREVIEW_SIZE);
                var rect = GUILayoutUtility.GetRect(previewSize, previewSize, GUILayout.Width(previewSize), GUILayout.Height(previewSize));
                EditorGUI.DrawPreviewTexture(rect, preview, null, ScaleMode.ScaleToFit);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(PREVIEW_SPACING);
            }

            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            DrawPropertiesExcluding(serializedObject, "m_Script", nameof(DefinitionBaseSO.IncompatibleWith),
                nameof(DefinitionBaseSO.FaceCaptureFollow), nameof(DefinitionBaseSO.TransferEmotionShapes), nameof(DefinitionBaseSO.FaceRoleOverrides));
            DrawIncompatibleWithSection();
            DrawFaceCaptureSection();
            serializedObject.ApplyModifiedProperties();
        }

        private void DrawFaceCaptureSection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Face Capture", EditorStyles.boldLabel);

            bool followsAFace = !(_target is BodyDefinitionSO);
            if (followsAFace)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(DefinitionBaseSO.FaceCaptureFollow)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(DefinitionBaseSO.TransferEmotionShapes)));
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(DefinitionBaseSO.FaceRoleOverrides)), true);
        }

        private void DrawIncompatibleWithSection()
        {
            var listProp = serializedObject.FindProperty(nameof(DefinitionBaseSO.IncompatibleWith));
            if (listProp == null) return;

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Incompatible With", EditorStyles.boldLabel);

            int removeIndex = -1;

            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (DrawIncompatibleEntry(listProp.GetArrayElementAtIndex(i)))
                    removeIndex = i;
            }

            if (removeIndex >= 0)
            {
                // Deleting a non-null object-reference element sometimes only nulls it out instead
                // of shrinking the array (depends on Unity version) — delete again only if the
                // first call didn't actually remove the slot.
                int sizeBefore = listProp.arraySize;
                listProp.DeleteArrayElementAtIndex(removeIndex);
                if (listProp.arraySize == sizeBefore && removeIndex < listProp.arraySize)
                    listProp.DeleteArrayElementAtIndex(removeIndex);
            }

            if (GUILayout.Button("Add Incompatible Item"))
            {
                var so = serializedObject;

                AppearanceOptionPickerWindow.OpenMultiple(selected =>
                {
                    so.Update();
                    var prop = so.FindProperty(nameof(DefinitionBaseSO.IncompatibleWith));

                    var existing = new HashSet<Object>();
                    for (int i = 0; i < prop.arraySize; i++)
                        existing.Add(prop.GetArrayElementAtIndex(i).objectReferenceValue);

                    foreach (var definition in selected)
                    {
                        if (!existing.Add(definition)) continue;
                        int newIndex = prop.arraySize;
                        prop.arraySize = newIndex + 1;
                        prop.GetArrayElementAtIndex(newIndex).objectReferenceValue = definition;
                    }

                    so.ApplyModifiedProperties();
                });
            }
        }

        // Returns true if the caller should remove this entry.
        private bool DrawIncompatibleEntry(SerializedProperty element)
        {
            var definition = element.objectReferenceValue as DefinitionBaseSO;

            EditorGUILayout.BeginHorizontal();
            Rect rowRect = GUILayoutUtility.GetRect(0, INCOMPATIBLE_ENTRY_HEIGHT, GUILayout.ExpandWidth(true));

            Rect clickRect = new Rect(rowRect.x, rowRect.y, rowRect.width - INCOMPATIBLE_REMOVE_WIDTH - 4, rowRect.height);
            Rect removeRect = new Rect(rowRect.xMax - INCOMPATIBLE_REMOVE_WIDTH, rowRect.y, INCOMPATIBLE_REMOVE_WIDTH, rowRect.height);
            Rect thumbRect = new Rect(clickRect.x, clickRect.y, INCOMPATIBLE_ENTRY_HEIGHT, INCOMPATIBLE_ENTRY_HEIGHT);
            Rect labelRect = new Rect(thumbRect.xMax + 6, clickRect.y, clickRect.width - INCOMPATIBLE_ENTRY_HEIGHT - 6, clickRect.height);

            EditorGUI.DrawRect(clickRect, EditorGUIUtility.isProSkin ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.8f, 0.8f, 0.8f));

            Texture2D thumb = ThumbnailPreviewUtility.GetPreview(definition, INCOMPATIBLE_THUMBNAIL_RESOLUTION);
            if (thumb != null)
                EditorGUI.DrawPreviewTexture(thumbRect, thumb, null, ScaleMode.ScaleToFit);
            else
                GUI.Box(thumbRect, GUIContent.none);

            string labelText = definition != null ? AppearanceOptionDisplayUtility.GetDisplayName(definition) : "None (click to choose)";
            GUI.Label(labelRect, labelText, EditorStyles.wordWrappedLabel);

            EditorGUIUtility.AddCursorRect(clickRect, MouseCursor.Link);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && clickRect.Contains(Event.current.mousePosition))
            {
                var so = serializedObject;
                string propertyPath = element.propertyPath;

                AppearanceOptionPickerWindow.Open(selected =>
                {
                    so.Update();
                    so.FindProperty(propertyPath).objectReferenceValue = selected;
                    so.ApplyModifiedProperties();
                });
                Event.current.Use();
            }

            bool remove = GUI.Button(removeRect, "x");

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(2);

            return remove;
        }

        /// <summary>
        /// Returns a Project-view thumbnail by directly copying the Thumbnail.Base texture.
        /// </summary>
        public override Texture2D RenderStaticPreview(string assetPath, Object[] subAssets, int width, int height)
        {
            if (_target == null || _target.Thumbnail.Base == null)
                return null;

            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(_target.Thumbnail.Base, rt);

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;

            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }
    }
}
