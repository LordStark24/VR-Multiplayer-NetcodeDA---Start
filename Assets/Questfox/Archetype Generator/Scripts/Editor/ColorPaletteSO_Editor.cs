/*
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Custom inspector for <see cref="ColorPaletteSO"/>.
    /// Replaces the default inspector with:
    ///   - Collapsible per-colour entries showing a live swatch and hex value in the header.
    ///   - Contextual disabling of Weight / MinUses / MaxUses fields based on the palette's
    ///     UseWeights and UseUsageLimits toggles.
    ///   - An inline distribution simulator that calls <see cref="PaletteDistributor.Resolve"/>
    ///     and renders the resulting colour swatches and per-colour counts.
    /// </summary>
    [CustomEditor(typeof(ColorPaletteSO))]
    internal class ColorPaletteSO_Editor : UnityEditor.Editor
    {
        // Default number of slots used when the Simulate button is pressed.
        private int _simulatedSlotCount = 8;

        // Cached result of the last simulation run; null when cleared or not yet run.
        private List<ColorPresetSO> _simulationResult;

        // Per-entry foldout state, kept in sync with the Colors array length.
        private readonly List<bool> _colorFoldouts = new List<bool>();

        /// <summary>
        /// Generates the Project view thumbnail: a horizontal strip of color swatches,
        /// one per palette entry, with widths proportional to Weight when UseWeights is enabled.
        /// </summary>
        public override Texture2D RenderStaticPreview(string assetPath, Object[] subAssets, int width, int height)
        {
            var palette = (ColorPaletteSO)target;
            if (palette.Colors == null || palette.Colors.Count == 0)
                return null;

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];

            int count = palette.Colors.Count;
            const int separatorPx = 1;
            int totalSeparators = count > 1 ? count - 1 : 0;
            int usableWidth = width - totalSeparators * separatorPx;

            // --- Swatch width calculation ---
            var swatchWidths = new int[count];
            if (palette.UseWeights)
            {
                float totalWeight = 0f;
                foreach (var c in palette.Colors)
                    totalWeight += Mathf.Max(0.001f, c.Weight);

                int allocated = 0;
                for (int i = 0; i < count - 1; i++)
                {
                    float fraction = Mathf.Max(0.001f, palette.Colors[i].Weight) / totalWeight;
                    swatchWidths[i] = Mathf.Max(1, Mathf.RoundToInt(fraction * usableWidth));
                    allocated += swatchWidths[i];
                }
                swatchWidths[count - 1] = Mathf.Max(1, usableWidth - allocated);
            }
            else
            {
                int baseW = usableWidth / count;
                int remainder = usableWidth - baseW * count;
                for (int i = 0; i < count; i++)
                    swatchWidths[i] = baseW + (i == count - 1 ? remainder : 0);
            }

            // --- Paint pixels column by column ---
            const float metallicHighlightAlpha = 0.45f;
            int metallicRowThreshold = Mathf.RoundToInt(height * 0.8f); // top 20% gets highlight
            var separatorColor = new Color32(0, 0, 0, 100);

            int curX = 0;
            for (int i = 0; i < count; i++)
            {
                var entry = palette.Colors[i];
                var baseC32 = (Color32)entry.Color;

                // Metallic highlight: blend toward white on the top band
                Color32 highlightC32 = baseC32;
                if (entry.Metallic > 0.05f)
                {
                    Color blended = Color.Lerp(entry.Color, Color.white, entry.Metallic * metallicHighlightAlpha);
                    highlightC32 = (Color32)blended;
                }

                for (int x = curX; x < curX + swatchWidths[i]; x++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        pixels[y * width + x] = y >= metallicRowThreshold ? baseC32 : highlightC32;
                    }
                }
                curX += swatchWidths[i];

                // Separator column
                if (i < count - 1)
                {
                    for (int y = 0; y < height; y++)
                        pixels[y * width + curX] = separatorColor;
                    curX += separatorPx;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false);
            return tex;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            var palette = (ColorPaletteSO)target;

            DrawMasterSwatchBar(palette);
            DrawMetadata();
            EditorGUILayout.Space(6);

            DrawDistributionSettings(out bool useWeights, out bool useLimits);
            EditorGUILayout.Space(6);

            DrawColourList(palette, useWeights, useLimits);

            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.Space(10);

            DrawSimulator(palette);
        }

        // -----------------------------------------------------------------
        // Inspector sections
        // -----------------------------------------------------------------

        /// <summary>
        /// Draws the top-level palette metadata fields: name, archetype, active flag,
        /// and the list of colour categories this palette applies to.
        /// </summary>
        private void DrawMetadata()
        {
            EditorGUILayout.PropertyField(serializedObject.FindProperty("PaletteName"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("Archetype"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("IsActive"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("IsCustomPalette"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ApplicableCategories"), true);
        }

        /// <summary>
        /// Draws the Distribution Settings section and outputs the current toggle values
        /// so the colour list can grey out irrelevant fields accordingly.
        /// </summary>
        private void DrawDistributionSettings(out bool useWeights, out bool useLimits)
        {
            EditorGUILayout.LabelField("Distribution Settings", EditorStyles.boldLabel);

            var useWeightsProp = serializedObject.FindProperty("UseWeights");
            var useUsageLimitsProp = serializedObject.FindProperty("UseUsageLimits");
            EditorGUILayout.PropertyField(useWeightsProp);
            EditorGUILayout.PropertyField(useUsageLimitsProp);

            useWeights = useWeightsProp.boolValue;
            useLimits = useUsageLimitsProp.boolValue;
        }

        /// <summary>
        /// Draws the full colour list with Expand All / Collapse All shortcuts,
        /// per-entry foldouts, and an Add Colour button at the bottom.
        /// </summary>
        private void DrawColourList(ColorPaletteSO palette, bool useWeights, bool useLimits)
        {
            // Header row with bulk foldout controls.
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Colours", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Collapse All", GUILayout.Width(82)))
                for (int i = 0; i < _colorFoldouts.Count; i++) _colorFoldouts[i] = false;
            if (GUILayout.Button("Expand All", GUILayout.Width(75)))
                for (int i = 0; i < _colorFoldouts.Count; i++) _colorFoldouts[i] = true;
            EditorGUILayout.EndHorizontal();

            var colorsProp = serializedObject.FindProperty("Colors");

            // Keep the foldout list in sync with the serialized array; new entries default to collapsed.
            while (_colorFoldouts.Count < colorsProp.arraySize) _colorFoldouts.Add(false);
            while (_colorFoldouts.Count > colorsProp.arraySize) _colorFoldouts.RemoveAt(_colorFoldouts.Count - 1);

            for (int i = 0; i < colorsProp.arraySize; i++)
            {
                // Early-out on Remove so the loop does not continue with a stale index.
                bool removed = DrawColourEntry(palette, colorsProp, i, useWeights, useLimits);
                if (removed) return;

                EditorGUILayout.Space(2);
            }

            // Append a new white entry and auto-expand it so the user can immediately edit it.
            if (GUILayout.Button("+ Add Colour"))
            {
                Undo.RecordObject(palette, "Add Palette Colour");
                palette.Colors.Add(new PaletteColor(Color.white));
                _colorFoldouts.Add(true);
                EditorUtility.SetDirty(palette);
                AssetDatabase.SaveAssets();
                serializedObject.Update();
            }
        }

        /// <summary>
        /// Draws a single collapsible colour entry inside a help-box.
        /// The header row is always visible and shows a colour swatch plus its hex value.
        /// When expanded, all PaletteColor fields are shown, with Weight / MinUses / MaxUses
        /// greyed out when their governing toggle is off.
        /// </summary>
        /// <returns>True if the entry was removed, signalling the caller to break its loop.</returns>
        private bool DrawColourEntry(ColorPaletteSO palette, SerializedProperty colorsProp, int index,
            bool useWeights, bool useLimits)
        {
            var entryProp      = colorsProp.GetArrayElementAtIndex(index);
            var colorProp      = entryProp.FindPropertyRelative("Color");
            var metallicProp   = entryProp.FindPropertyRelative("Metallic");
            var smoothnessProp = entryProp.FindPropertyRelative("Smoothness");
            var weightProp     = entryProp.FindPropertyRelative("Weight");
            var minUsesProp    = entryProp.FindPropertyRelative("MinUses");
            var maxUsesProp    = entryProp.FindPropertyRelative("MaxUses");

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // Collapsed header — always visible: toggle arrow → colour swatch → hex string.
            EditorGUILayout.BeginHorizontal();
            string arrow = _colorFoldouts[index] ? "▼" : "▶";
            if (GUILayout.Button(arrow, EditorStyles.label, GUILayout.Width(16)))
                _colorFoldouts[index] = !_colorFoldouts[index];
            Rect swatchRect = GUILayoutUtility.GetRect(20, 20, GUILayout.Width(20), GUILayout.Height(20));
            EditorGUI.DrawRect(swatchRect, colorProp.colorValue);
            string hexLabel = $"#{ColorUtility.ToHtmlStringRGB(colorProp.colorValue)}";
            if (GUILayout.Button(hexLabel, EditorStyles.label, GUILayout.ExpandWidth(true)))
                _colorFoldouts[index] = !_colorFoldouts[index];
            EditorGUILayout.EndHorizontal();

            // Expanded body — all PaletteColor fields with contextual disabling.
            if (_colorFoldouts[index])
            {
                EditorGUILayout.PropertyField(colorProp);
                EditorGUILayout.PropertyField(metallicProp);
                EditorGUILayout.PropertyField(smoothnessProp);

                // Weight is only meaningful when weighted distribution is enabled.
                EditorGUI.BeginDisabledGroup(!useWeights);
                EditorGUILayout.PropertyField(weightProp);
                EditorGUI.EndDisabledGroup();

                // MinUses / MaxUses are only meaningful when usage limits are enabled.
                EditorGUI.BeginDisabledGroup(!useLimits);
                EditorGUILayout.PropertyField(minUsesProp);

                // Show an "(Unlimited)" hint when MaxUses is 0, matching PaletteDistributor behaviour.
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PropertyField(maxUsesProp);
                if (maxUsesProp.intValue == 0)
                    EditorGUILayout.LabelField("(Unlimited)", EditorStyles.miniLabel, GUILayout.Width(70));
                EditorGUILayout.EndHorizontal();
                EditorGUI.EndDisabledGroup();

                // Remove button — must apply changes and return immediately to avoid index corruption.
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Remove", GUILayout.Width(70)))
                {
                    Undo.RecordObject(palette, "Remove Palette Colour");
                    colorsProp.DeleteArrayElementAtIndex(index);
                    _colorFoldouts.RemoveAt(index);
                    serializedObject.ApplyModifiedProperties();
                    EditorUtility.SetDirty(palette);
                    AssetDatabase.SaveAssets();
                    EditorGUILayout.EndHorizontal();
                    EditorGUILayout.EndVertical();
                    return true;
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndVertical();
            return false;
        }

        /// <summary>
        /// Draws the Simulate Distribution section.
        /// Clicking Simulate calls <see cref="PaletteDistributor.Resolve"/> with the current
        /// slot count and caches the result. The result is then rendered by <see cref="DrawSimulationResult"/>.
        /// </summary>
        private void DrawSimulator(ColorPaletteSO palette)
        {
            EditorGUILayout.LabelField("Simulate Distribution", EditorStyles.boldLabel);

            _simulatedSlotCount = EditorGUILayout.IntField("Slot Count", _simulatedSlotCount);
            _simulatedSlotCount = Mathf.Max(1, _simulatedSlotCount);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Simulate"))
                _simulationResult = PaletteDistributor.Resolve(palette, _simulatedSlotCount);

            // Clear is only available when there is a result to clear.
            EditorGUI.BeginDisabledGroup(_simulationResult == null || _simulationResult.Count == 0);
            if (GUILayout.Button("Clear", GUILayout.Width(60)))
                _simulationResult = null;
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            if (_simulationResult != null && _simulationResult.Count > 0)
                DrawSimulationResult();
        }

        /// <summary>
        /// Renders the cached simulation result as:
        ///   1. A wrapping row of fixed-size colour swatches (one per slot).
        ///   2. A count summary listing each unique colour alongside how many times it appeared.
        /// </summary>
        private void DrawSimulationResult()
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Result (one swatch per slot):", EditorStyles.miniLabel);

            // Tally how many times each unique colour appears in the resolved list.
            var countsByColor = new Dictionary<Color, int>();
            foreach (var preset in _simulationResult)
            {
                if (countsByColor.ContainsKey(preset.Color))
                    countsByColor[preset.Color]++;
                else
                    countsByColor[preset.Color] = 1;
            }

            // Render swatches in rows that fit the current inspector width.
            const float SwatchSize = 24f;
            const float SwatchSpacing = 2f;
            int swatchesPerRow = Mathf.Max(1, (int)((EditorGUIUtility.currentViewWidth - 20) / (SwatchSize + SwatchSpacing)));
            int drawn = 0;

            while (drawn < _simulationResult.Count)
            {
                EditorGUILayout.BeginHorizontal();
                for (int s = 0; s < swatchesPerRow && drawn < _simulationResult.Count; s++, drawn++)
                {
                    Rect r = GUILayoutUtility.GetRect(SwatchSize, SwatchSize, GUILayout.Width(SwatchSize), GUILayout.Height(SwatchSize));
                    EditorGUI.DrawRect(r, _simulationResult[drawn].Color);
                }
                EditorGUILayout.EndHorizontal();
            }

            // Per-colour count summary: small swatch + "×N" label.
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Counts per unique colour:", EditorStyles.miniLabel);
            foreach (var kvp in countsByColor)
            {
                EditorGUILayout.BeginHorizontal();
                Rect swatchR = GUILayoutUtility.GetRect(16, 16, GUILayout.Width(16), GUILayout.Height(16));
                EditorGUI.DrawRect(swatchR, kvp.Key);
                EditorGUILayout.LabelField($"×{kvp.Value}", GUILayout.Width(40));
                EditorGUILayout.EndHorizontal();
            }
        }

        /// <summary>
        /// Draws a full-width horizontal swatch bar at the top of the Inspector,
        /// matching the Project view thumbnail layout exactly.
        /// </summary>
        private void DrawMasterSwatchBar(ColorPaletteSO palette)
        {
            if (palette.Colors == null || palette.Colors.Count == 0) return;

            const float barHeight = 20f;
            Rect barRect = GUILayoutUtility.GetRect(0, barHeight, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;

            int count = palette.Colors.Count;
            const float separatorPx = 1f;
            float usableWidth = barRect.width - separatorPx * Mathf.Max(0, count - 1);

            float totalWeight = 0f;
            if (palette.UseWeights)
                foreach (var c in palette.Colors)
                    totalWeight += Mathf.Max(0.001f, c.Weight);

            float curX = barRect.x;
            for (int i = 0; i < count; i++)
            {
                float swatchW = palette.UseWeights
                    ? Mathf.Max(1f, Mathf.Max(0.001f, palette.Colors[i].Weight) / totalWeight * usableWidth)
                    : usableWidth / count;

                // Snap last swatch to the right edge to cover any floating-point gap.
                if (i == count - 1)
                    swatchW = barRect.xMax - curX;

                EditorGUI.DrawRect(new Rect(curX, barRect.y, swatchW, barHeight), palette.Colors[i].Color);
                curX += swatchW;

                if (i < count - 1)
                {
                    EditorGUI.DrawRect(new Rect(curX, barRect.y, separatorPx, barHeight), new Color(0, 0, 0, 0.4f));
                    curX += separatorPx;
                }
            }
        }
    }
}
*/
