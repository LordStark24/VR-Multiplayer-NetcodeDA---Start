using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using QFS;

/*namespace QFS
{
    /// <summary>
    /// Custom inspector for <see cref="CharacterRecipeSO"/>.
    /// Provides:
    /// <list type="bullet">
    ///   <item>A 48px body thumbnail beside the BodyDefinitionData field.</item>
    ///   <item>Inline colored thumbnail strips on the SlotData and AccessoryData list headers.</item>
    ///   <item>A composited full-character preview in the Project window (RenderStaticPreview)
    ///         and in the Inspector preview pane (OnPreviewGUI).</item>
    /// </list>
    /// </summary>
    [CustomEditor(typeof(CharacterRecipeSO))]
    public class CharacterRecipeSOEditor : UnityEditor.Editor
    {
        private const float THUMB_SIZE = 28f;
        private const float THUMB_SPACING = 2f;
        private const int THUMB_RESOLUTION = 64;

        private const float BODY_THUMB_SIZE = 48f;
        private const float BODY_THUMB_SPACING = 4f;
        private const int BODY_THUMB_RESOLUTION = 128;

        private const int STATIC_PREVIEW_RESOLUTION = 256;
        private const int INSPECTOR_PREVIEW_RESOLUTION = 512;

        // Cached composite for the inspector preview pane.
        private Texture2D _compositePreview;
        private bool _compositeDirty = true;

        // Asset path cached on enable for the project-view refresh queue.
        private string _assetPath;
        private bool _refreshQueued;

        // Shared across ALL editor instances (static): populated at startup and by
        // OnPreviewGUI so that RenderStaticPreview can return a fast blit copy even
        // when called on a temporary editor instance during asset import.
        private static readonly Dictionary<string, Texture2D> s_previewCache = new();

        // ─── Startup pre-warm ───────────────────────────────────────────────────────

        /// <summary>
        /// Renders every <see cref="CharacterRecipeSO"/> into the static cache after each
        /// domain reload, then batch-reimports them so Unity picks up the thumbnails.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterStartupPrewarm()
        {
            // Delay so the editor is fully initialised and Camera.Render works.
            EditorApplication.delayCall += PrewarmAllPreviews;
        }

        private static void PrewarmAllPreviews()
        {
            string[] guids = AssetDatabase.FindAssets("t:CharacterRecipeSO");
            var pathsToRefresh = new List<string>();

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (s_previewCache.ContainsKey(path)) continue;

                var recipe = AssetDatabase.LoadAssetAtPath<CharacterRecipeSO>(path);
                if (recipe == null || recipe.BodyDefinitionData == null) continue;

                Texture2D preview = CharacterPreviewRenderer.Render(recipe, STATIC_PREVIEW_RESOLUTION);
                if (preview != null)
                {
                    s_previewCache[path] = preview;
                    pathsToRefresh.Add(path);
                }
            }

            if (pathsToRefresh.Count > 0)
                BatchImportAssets(pathsToRefresh);
        }

        /// <summary>
        /// Reimports a set of assets in one batch so Unity calls
        /// <see cref="RenderStaticPreview"/> for each in a single refresh pass.
        /// </summary>
        private static void BatchImportAssets(IEnumerable<string> paths)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths)
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.Default);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        private void OnEnable()
        {
            _assetPath = AssetDatabase.GetAssetPath(target);
        }

        private void OnDisable()
        {
            // Don't destroy — the static cache may still reference this texture
            // for project view thumbnails. Just drop the instance reference.
            _compositePreview = null;
        }

        // ─── Project-window thumbnail ───────────────────────────────────────────────

        /// <summary>
        /// Provides a full 3D render of the assembled character as the Project window thumbnail.
        /// Uses a static cross-instance cache populated by <see cref="OnPreviewGUI"/> so that the
        /// heavy render never happens inside Unity's asset import pipeline — only a GPU blit does.
        /// </summary>
        public override Texture2D RenderStaticPreview(string assetPath, Object[] subAssets, int width, int height)
        {
            var recipe = target as CharacterRecipeSO;
            if (recipe == null || recipe.BodyDefinitionData == null)
                return base.RenderStaticPreview(assetPath, subAssets, width, height);

            // Fast path: return a scaled GPU-blit copy of the cached inspector preview.
            // This is safe in any context (including during asset import) since it never
            // creates scene objects or calls Camera.Render().
            if (s_previewCache.TryGetValue(assetPath, out var cached) && cached != null)
                return BlitToSize(cached, Mathf.Max(width, height));

            // No cache yet — show the default icon until the user opens this asset in the
            // inspector (which populates the cache via OnPreviewGUI).
            return base.RenderStaticPreview(assetPath, subAssets, width, height);
        }

        // ─── Inspector preview pane ─────────────────────────────────────────────────

        /// <summary>Enables the preview pane when the recipe has a body defined.</summary>
        public override bool HasPreviewGUI()
            => (target as CharacterRecipeSO)?.BodyDefinitionData != null;

        /// <summary>Draws the 3D character preview in the Inspector preview pane.</summary>
        public override void OnPreviewGUI(Rect r, GUIStyle background)
        {
            if (Event.current.type != EventType.Repaint) return;

            if (_compositeDirty)
            {
                DestroyCompositePreview();
                var recipe = target as CharacterRecipeSO;
                _compositePreview = CharacterPreviewRenderer.Render(recipe, INSPECTOR_PREVIEW_RESOLUTION);
                _compositeDirty = false;

                // Populate the static cache so RenderStaticPreview can use this result
                // on any editor instance, including temporary ones created during import.
                if (_compositePreview != null && !string.IsNullOrEmpty(_assetPath))
                    s_previewCache[_assetPath] = _compositePreview;
            }

            if (_compositePreview != null)
                GUI.DrawTexture(r, _compositePreview, ScaleMode.ScaleToFit);
        }

        public override GUIContent GetPreviewTitle()
            => new GUIContent("Character Preview");

        // ─── Inspector body ─────────────────────────────────────────────────────────

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUI.BeginChangeCheck();

            // BodyDefinitionData with inline thumbnail
            DrawBodyDefinitionField();

            EditorGUILayout.Space(4f);

            // SlotData list with inline thumbnail strip
            DrawListWithInlineStrip(serializedObject.FindProperty("SlotData"), "SelectedSO", true);

            EditorGUILayout.Space(2f);

            // AccessoryData list with inline thumbnail strip
            DrawListWithInlineStrip(serializedObject.FindProperty("AccessoryData"), "SelectedSO", false);

            EditorGUILayout.Space(2f);

            // Remaining fields drawn with default inspector
            EditorGUILayout.PropertyField(serializedObject.FindProperty("GlobalBlendShapesData"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ExpressionBlendShapesData"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("HeightData"), true);

            if (EditorGUI.EndChangeCheck())
            {
                _compositeDirty = true;
                QueueProjectViewRefresh();
            }

            serializedObject.ApplyModifiedProperties();
        }

        // ─── Field drawers ──────────────────────────────────────────────────────────

        /// <summary>
        /// Draws the <c>BodyDefinitionData</c> object field with a 48px composited thumbnail to its right.
        /// </summary>
        private void DrawBodyDefinitionField()
        {
            var bodyProp = serializedObject.FindProperty("BodyDefinitionData");
            var definition = bodyProp.objectReferenceValue as DefinitionBaseSO;
            Texture2D thumb = ThumbnailPreviewUtility.GetPreview(definition, BODY_THUMB_RESOLUTION);

            float rowHeight = thumb != null
                ? Mathf.Max(BODY_THUMB_SIZE, EditorGUIUtility.singleLineHeight)
                : EditorGUIUtility.singleLineHeight;

            var rowRect = GUILayoutUtility.GetRect(0f, rowHeight, GUILayout.ExpandWidth(true));

            if (thumb != null)
            {
                float thumbX = rowRect.xMax - BODY_THUMB_SIZE;
                var thumbRect = new Rect(thumbX, rowRect.y + (rowHeight - BODY_THUMB_SIZE) * 0.5f,
                    BODY_THUMB_SIZE, BODY_THUMB_SIZE);
                EditorGUI.DrawPreviewTexture(thumbRect, thumb, null, ScaleMode.ScaleToFit);
                if (definition != null)
                    GUI.Label(thumbRect, new GUIContent(string.Empty, definition.UIName));

                var fieldRect = new Rect(rowRect.x, rowRect.y + (rowHeight - EditorGUIUtility.singleLineHeight) * 0.5f,
                    rowRect.width - BODY_THUMB_SIZE - BODY_THUMB_SPACING, EditorGUIUtility.singleLineHeight);
                EditorGUI.PropertyField(fieldRect, bodyProp);
            }
            else
            {
                EditorGUI.PropertyField(rowRect, bodyProp);
            }
        }

        /// <summary>
        /// Draws the list foldout header with a colored thumbnail strip on the same line,
        /// then the expanded list contents below it when open.
        /// </summary>
        private static void DrawListWithInlineStrip(SerializedProperty listProp, string soFieldName, bool includeSupportingSO)
        {
            float lineHeight = EditorGUIUtility.singleLineHeight;
            float rowHeight = Mathf.Max(lineHeight, THUMB_SIZE);

            var headerRect = GUILayoutUtility.GetRect(0f, rowHeight + 2f, GUILayout.ExpandWidth(true));
            headerRect.y += 1f;
            headerRect.height = rowHeight;

            string label = $"{listProp.displayName} ({listProp.arraySize})";
            var foldoutRect = new Rect(headerRect.x, headerRect.y + (rowHeight - lineHeight) * 0.5f,
                EditorGUIUtility.labelWidth, lineHeight);
            listProp.isExpanded = EditorGUI.Foldout(foldoutRect, listProp.isExpanded, label, true);

            float textWidth = EditorStyles.foldout.CalcSize(new GUIContent(label)).x;
            float stripX = headerRect.x + textWidth;
            float stripWidth = headerRect.width - textWidth;
            DrawInlineStrip(listProp, soFieldName, includeSupportingSO, stripX, headerRect.y, stripWidth, rowHeight);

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
        /// Draws a row of colored composited thumbnails within the given horizontal bounds.
        /// </summary>
        private static void DrawInlineStrip(SerializedProperty listProp, string soFieldName, bool includeSupportingSO,
            float x, float y, float maxWidth, float rowHeight)
        {
            int count = listProp.arraySize;
            if (count == 0) return;

            float thumbY = y + (rowHeight - THUMB_SIZE) * 0.5f;
            float curX = x;

            for (int i = 0; i < count; i++)
            {
                var element = listProp.GetArrayElementAtIndex(i);

                if (!DrawStripThumb(element, soFieldName, "ColorPresetData", ref curX, thumbY, x + maxWidth))
                    break;

                if (includeSupportingSO)
                    DrawStripThumb(element, "SupportingSO", "SupportingColorPresetData", ref curX, thumbY, x + maxWidth);
            }
        }

        /// <summary>
        /// Draws a single colored thumbnail from a named <see cref="DefinitionBaseSO"/> field.
        /// Returns false when horizontal space is exhausted.
        /// </summary>
        private static bool DrawStripThumb(SerializedProperty element, string fieldName, string colorFieldName,
            ref float curX, float thumbY, float maxX)
        {
            if (curX + THUMB_SIZE > maxX) return false;

            var fieldProp = element.FindPropertyRelative(fieldName);
            var definition = fieldProp?.objectReferenceValue as DefinitionBaseSO;

            var colors = ReadColorItems(element.FindPropertyRelative(colorFieldName));
            var preview = ThumbnailPreviewUtility.GetPreviewWithColors(definition, colors, THUMB_RESOLUTION);

            if (preview != null)
            {
                var rect = new Rect(curX, thumbY, THUMB_SIZE, THUMB_SIZE);
                EditorGUI.DrawPreviewTexture(rect, preview, null, ScaleMode.ScaleToFit);
                GUI.Label(rect, new GUIContent(string.Empty, definition.UIName));
                curX += THUMB_SIZE + THUMB_SPACING;
            }

            return true;
        }

        // ─── Helpers ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Reads <see cref="CharacterRecipeSO.ColorInfoItem"/> values from a serialized list property.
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

                if (presetProp?.managedReferenceValue is IColorData preset)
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

        /// <summary>
        /// Queues a single delayed save + reimport so Unity calls <see cref="RenderStaticPreview"/>
        /// again after any inspector edit, updating the Project window thumbnail.
        /// Multiple rapid edits in the same frame are coalesced into one refresh.
        /// </summary>
        private void QueueProjectViewRefresh()
        {
            if (_refreshQueued) return;
            _refreshQueued = true;
            EditorApplication.delayCall += ExecuteProjectViewRefresh;
        }

        private void ExecuteProjectViewRefresh()
        {
            _refreshQueued = false;
            if (target == null || string.IsNullOrEmpty(_assetPath)) return;

            // Pre-render in this safe delayCall context so the static cache is populated
            // before ImportAsset triggers RenderStaticPreview (which only does a GPU blit).
            if (_compositeDirty || _compositePreview == null)
            {
                DestroyCompositePreview();
                _compositePreview = CharacterPreviewRenderer.Render(
                    target as CharacterRecipeSO, INSPECTOR_PREVIEW_RESOLUTION);
                _compositeDirty = false;
            }

            if (_compositePreview != null)
                s_previewCache[_assetPath] = _compositePreview;

            AssetDatabase.SaveAssets();

            // Reimport ALL cached recipes (not just the edited one) because ImportAsset
            // can invalidate Unity's internal preview cache for sibling assets.
            // Since every recipe is in s_previewCache, RenderStaticPreview returns from
            // the cache for each — no heavy rendering during import.
            BatchImportAssets(new List<string>(s_previewCache.Keys));
        }

        /// <summary>
        /// Returns a new <see cref="Texture2D"/> that is a GPU-blitted copy of <paramref name="source"/>
        /// scaled to <paramref name="size"/>×<paramref name="size"/>. Safe to call in any editor context.
        /// </summary>
        private static Texture2D BlitToSize(Texture2D source, int size)
        {
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(source, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            copy.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return copy;
        }

        private void DestroyCompositePreview()
        {
            if (_compositePreview != null)
            {
                DestroyImmediate(_compositePreview);
                _compositePreview = null;
            }
        }
    }
}
*/