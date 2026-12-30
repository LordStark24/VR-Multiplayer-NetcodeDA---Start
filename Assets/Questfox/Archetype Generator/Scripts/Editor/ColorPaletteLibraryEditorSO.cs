using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "QFS/Color Palette Library Editor", fileName = "ColorPaletteLibraryEditor")]
    internal class ColorPaletteLibraryEditorSO : ScriptableObject
    {
        [HideInInspector] public List<ColorPaletteSO> Palettes = new();
    }

    [CustomEditor(typeof(ColorPaletteLibraryEditorSO))]
    internal class ColorPaletteLibraryEditorSOEditor : UnityEditor.Editor
    {
        private bool[]        _foldouts = Array.Empty<bool>();
        private Vector2       _scroll;
        private string        _search         = "";
        private ColorCategory _filterCategory = ColorCategory.None;

        private readonly Dictionary<ColorCategory, bool> _categoryExpanded = new();

        // ── Cached sort/filter results — rebuilt only when the data or the
        //    search/category filter actually changes, not on every repaint. ──
        private bool         _cacheDirty = true;
        private List<int>    _cachedIndices  = new();
        private int          _cachedTotal;
        private int          _cachedVisible;
        private string       _cachedSearch;
        private ColorCategory _cachedFilterCategory;
        private DefinitionBaseSO _cachedDefinition;
        private ColorCategory _cachedDefinitionCategory;
        internal DefinitionBaseSO DefinitionContext { get; set; }
        private bool _showAdvanced;

        // ── Autosave — flushed by the hosting window on lost focus / close, not per-edit
        //    (the write triggers a project-wide AssetDatabase.Refresh(), so batching matters). ──
        private bool _hasPendingChanges;

        private static GUIStyle _toolbarButtonStyle;
        private static GUIStyle _groupHeaderLabelStyle;

        // Flush any pending edit immediately rather than losing it when the inspector/window closes.
        private void OnDisable() => FlushPendingSaveIfNeeded();

        // Called by the hosting window when it loses focus — this is the "autosave on deselect"
        // the JSON write (and the AssetDatabase.Refresh() it triggers, see RuntimeColorPaletteStore.
        // WriteLibrary) is expensive, so it must NOT run on every keystroke/edit, only once the user
        // actually steps away.
        internal void FlushPendingSaveIfNeeded()
        {
            if (!_hasPendingChanges) return;
            _hasPendingChanges = false;
            SaveToJson((ColorPaletteLibraryEditorSO)target);
        }

        internal void ReloadUnlessEdited()
        {
            if (_hasPendingChanges) return;
            RuntimeColorPaletteStore.Flush(); // Play writes its colours up to a second later
            ((ColorPaletteLibraryEditorSO)target).Palettes = RuntimeColorPaletteStore.LoadLibrary().Palettes;
            _cacheDirty = true;
        }

        // ─────────────────────────────────────────────────────────────────
        //  Root inspector
        // ─────────────────────────────────────────────────────────────────
        public override void OnInspectorGUI()
        {
            var lib = (ColorPaletteLibraryEditorSO)target;

            DrawToolbar(lib);
            EditorGUILayout.Space(4);
            DrawFilterBar(lib);
            if (DefinitionContext != null)
                _showAdvanced = EditorGUILayout.Toggle("Advanced Settings", _showAdvanced);
            EditorGUILayout.Space(6);

            SyncFoldouts(lib.Palettes.Count);
            RebuildCacheIfNeeded(lib);

            // Only the data-editing region below is tracked for autosave — search/filter/toolbar
            // interactions above must never queue a save (they're not data edits).
            EditorGUI.BeginChangeCheck();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            bool listDirty = false;

            ColorCategory? lastCat  = null;
            string         lastDef  = null;
            bool           catOpen  = true;

            foreach (int i in _cachedIndices)
            {
                var p = lib.Palettes[i];
                var cat = PrimaryCategory(p);

                // Category separator with inline + button
                if (lastCat == null || cat != lastCat.Value)
                {
                    if (DrawGroupHeader(lib, cat))
                    { listDirty = true; break; }
                    lastCat = cat;
                    lastDef = null;
                    _categoryExpanded.TryGetValue(cat, out catOpen);
                }

                if (!catOpen) continue;

                // Sub-header for definition-specific palettes
                if (cat == ColorCategory.None)
                {
                    string defId = p.ApplicableDefinitions?.Count > 0
                        ? (p.ApplicableDefinitions[0]?.Id ?? "(null)")
                        : "(unassigned)";
                    if (defId != lastDef)
                    {
                        DrawDefinitionSubHeader(DefinitionContext != null ? DefinitionContext.UIName : defId);
                        lastDef = defId;
                    }
                }

                bool removed = DrawPaletteCard(lib, i, ref _foldouts[i]);
                if (removed) { listDirty = true; break; }
            }

            EditorGUILayout.EndScrollView();

            if (listDirty)
            {
                SyncFoldouts(lib.Palettes.Count);
                _cacheDirty = true;
            }

            EditorGUILayout.Space(6);
            EditorGUI.BeginDisabledGroup(DefinitionContext != null && DefinitionContext.ReferenceTintSlot == null);
            if (GUILayout.Button(DefinitionContext != null ? "Add Item Palette" : "Add Palette", GUILayout.Height(24)))
            {
                if (DefinitionContext != null)
                    AddItemPalette(lib);
                else
                {
                    Undo.RecordObject(lib, "Add Palette");
                    lib.Palettes.Add(new ColorPaletteSO { Id = NextPaletteId(lib.Palettes), PaletteName = "New Palette", IsActive = true, UseWeights = true });
                    SyncFoldouts(lib.Palettes.Count);
                    _foldouts[lib.Palettes.Count - 1] = true;
                    MarkDirty(lib);
                }
            }
            EditorGUI.EndDisabledGroup();

            if (EditorGUI.EndChangeCheck())
                _hasPendingChanges = true;
        }

        // Opening/closing a foldout is pure UI state, not a data edit — swallow GUI.changed
        // around it so it isn't mistaken for an edit worth autosaving.
        private static bool DrawFoldout(Rect rect, bool state, string label, GUIStyle style)
        {
            bool changed = GUI.changed;
            bool result = EditorGUI.Foldout(rect, state, label, true, style);
            GUI.changed = changed;
            return result;
        }

        // ─────────────────────────────────────────────────────────────────
        //  Toolbar
        // ─────────────────────────────────────────────────────────────────
        private void DrawToolbar(ColorPaletteLibraryEditorSO lib)
        {
            _toolbarButtonStyle ??= new GUIStyle(GUI.skin.button) { fontSize = 12, fixedHeight = 30 };
            var btnStyle = _toolbarButtonStyle;

            EditorGUILayout.BeginHorizontal();

            GUI.color = new Color(0.55f, 0.85f, 0.55f);
            if (GUILayout.Button("⬇  Load from JSON", btnStyle)) LoadFromJson(lib);

            GUI.color = new Color(0.55f, 0.75f, 1f);
            if (GUILayout.Button("⬆  Save to JSON", btnStyle)) SaveToJson(lib);

            if (DefinitionContext == null)
            {
                GUI.color = new Color(1f, 0.75f, 0.35f);
                if (GUILayout.Button("☆  Set All Colors Non-Custom", btnStyle)) SetAllColorsNonCustom(lib);

                GUI.color = new Color(1f, 0.45f, 0.45f);
                if (GUILayout.Button("🗑  Delete All Custom Colors", btnStyle)) DeleteAllCustomColors(lib);
            }

            GUI.color = Color.white;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField($"{lib.Palettes.Count} palettes in library", EditorStyles.centeredGreyMiniLabel);
        }

        // ─────────────────────────────────────────────────────────────────
        //  Search / filter bar
        // ─────────────────────────────────────────────────────────────────
        private void DrawFilterBar(ColorPaletteLibraryEditorSO lib)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Search", GUILayout.Width(52));
            _search = EditorGUILayout.TextField(_search);
            if (!string.IsNullOrEmpty(_search) && GUILayout.Button("✕", GUILayout.Width(22)))
                _search = "";
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Category", GUILayout.Width(52));
            _filterCategory = (ColorCategory)EditorGUILayout.EnumPopup(_filterCategory);
            EditorGUILayout.EndHorizontal();

            // Visible/total counts reflect the cache built by RebuildCacheIfNeeded, computed
            // right after this bar runs — see OnInspectorGUI.
            if (_cachedVisible != _cachedTotal)
                EditorGUILayout.LabelField($"Showing {_cachedVisible} of {_cachedTotal}", EditorStyles.centeredGreyMiniLabel);
        }

        // ─────────────────────────────────────────────────────────────────
        //  Group / sub-group headers
        //  DrawGroupHeader returns true if a palette was added (caller must break)
        // ─────────────────────────────────────────────────────────────────
        private bool DrawGroupHeader(ColorPaletteLibraryEditorSO lib, ColorCategory cat)
        {
            string label = cat == ColorCategory.None ? "Definition-specific" : cat.ToString();

            _groupHeaderLabelStyle ??= new GUIStyle(EditorStyles.foldout)
            {
                fontStyle = FontStyle.Bold,
                fontSize  = 11,
                normal   = { textColor = new Color(0.9f, 0.9f, 0.9f) },
                onNormal = { textColor = new Color(0.9f, 0.9f, 0.9f) }
            };

            EditorGUILayout.Space(6);
            var rect = EditorGUILayout.GetControlRect(false, 20);
            EditorGUI.DrawRect(rect, new Color(0.15f, 0.15f, 0.15f, 0.5f));

            // Leave room for the + button on the right
            var labelRect = new Rect(rect.x, rect.y, rect.width - 26, rect.height);
            var btnRect   = new Rect(rect.xMax - 24, rect.y + 1, 22, 18);

            if (!_categoryExpanded.TryGetValue(cat, out bool open)) open = true;
            open = DrawFoldout(labelRect, open, "  " + label.ToUpper(), _groupHeaderLabelStyle);
            _categoryExpanded[cat] = open;

            GUI.color = new Color(0.55f, 0.85f, 0.55f);
            bool clicked = GUI.Button(btnRect, "+", EditorStyles.miniButton);
            GUI.color = Color.white;

            if (clicked)
            {
                if (DefinitionContext != null)
                {
                    AddItemPalette(lib);
                    return true;
                }
                Undo.RecordObject(lib, "Add Palette");
                int newId = NextPaletteId(lib.Palettes);
                var source = FindLastInCategory(lib.Palettes, cat);
                ColorPaletteSO newPalette = source != null
                    ? ClonePalette(source, newId)
                    : new ColorPaletteSO
                    {
                        Id          = newId,
                        PaletteName = $"New {label} Palette",
                        IsActive    = true,
                        UseWeights  = true,
                        ApplicableCategories = cat != ColorCategory.None
                            ? new List<ColorCategory> { cat }
                            : new List<ColorCategory>()
                    };
                lib.Palettes.Add(newPalette);
                SyncFoldouts(lib.Palettes.Count);
                _foldouts[lib.Palettes.Count - 1] = true;
                MarkDirty(lib);
                return true;
            }
            return false;
        }

        private static void DrawDefinitionSubHeader(string defId)
        {
            var rect = EditorGUILayout.GetControlRect(false, 16);
            EditorGUI.DrawRect(rect, new Color(0.25f, 0.25f, 0.25f, 0.3f));
            EditorGUI.LabelField(rect, "    " + defId,
                new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = new Color(0.75f, 0.75f, 0.75f) },
                    fontStyle = FontStyle.Italic
                });
        }

        // ─────────────────────────────────────────────────────────────────
        //  Single palette card  →  returns true if it was deleted
        //
        //  Header uses EditorGUI (rect-based) so the foldout label, swatches,
        //  and buttons each get an explicit pixel region — no layout competition.
        // ─────────────────────────────────────────────────────────────────
        private bool DrawPaletteCard(ColorPaletteLibraryEditorSO lib, int idx, ref bool open)
        {
            var p = lib.Palettes[idx];

            const float LineH    = 22f;
            const float S        = 13f;   // swatch size
            const float SP       = 2f;    // swatch spacing
            const float BtnW     = 22f;
            const float ToggleW  = 50f;
            const float Pad      = 4f;
            const float MinFoldW = 80f;

            // Toggle + delete button are pinned to the right edge and never shrink; the fold
            // label always keeps at least MinFoldW — so swatches must give way first, shrinking
            // (down to zero) instead of overlapping the fixed controls on a narrow row.
            const float RightFixedW = ToggleW + BtnW + Pad * 3;

            // Allocate the full header row as a single rect
            var rowRect = EditorGUILayout.GetControlRect(false, LineH, EditorStyles.toolbar, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                EditorStyles.toolbar.Draw(rowRect, GUIContent.none, 0);

            float availableForSwatches = rowRect.width - MinFoldW - Pad - RightFixedW;
            int   maxSwatchesFit       = availableForSwatches > 0 ? Mathf.FloorToInt(availableForSwatches / (S + SP)) : 0;
            int   swatchCount          = Mathf.Clamp(Mathf.Min(p.InlineColors.Count, 10), 0, maxSwatchesFit);
            float swatchBlock          = swatchCount > 0 ? swatchCount * (S + SP) + Pad : 0f;
            float rightW               = RightFixedW + swatchBlock;

            // Foldout — gets everything left of the right-side controls
            float foldW    = Mathf.Max(rowRect.width - rightW, MinFoldW);
            var   foldRect = new Rect(rowRect.x, rowRect.y, foldW, LineH);
            string title = DefinitionContext != null ? p.PaletteName : $"[{p.Id}]  {p.PaletteName}";
            open = DrawFoldout(foldRect, open, "  " + title, EditorStyles.foldoutHeader);

            // Color swatches — packed right after the foldout
            float sx = rowRect.x + foldW + Pad;
            float sy = rowRect.y + (LineH - S) * 0.5f;
            for (int s = 0; s < swatchCount; s++)
                EditorGUI.DrawRect(new Rect(sx + s * (S + SP), sy, S, S), p.InlineColors[s].Color);

            // Active toggle
            float rightEdge  = rowRect.xMax - Pad;
            var   delRect    = new Rect(rightEdge - BtnW,              rowRect.y + 2, BtnW,    LineH - 4);
            var   toggleRect = new Rect(delRect.x - ToggleW - Pad,    rowRect.y + 2, ToggleW, LineH - 4);

            bool newActive = GUI.Toggle(toggleRect, p.IsActive, p.IsActive ? "Active" : "Off", EditorStyles.miniButton);
            if (newActive != p.IsActive)
            { Undo.RecordObject(lib, "Toggle Active"); p.IsActive = newActive; MarkDirty(lib); }

            // Delete button
            var prev = GUI.color;
            GUI.color = new Color(1f, 0.45f, 0.45f);
            if (GUI.Button(delRect, "✕", EditorStyles.miniButton))
            {
                GUI.color = prev;
                Undo.RecordObject(lib, "Delete Palette");
                lib.Palettes.RemoveAt(idx);
                MarkDirty(lib);
                return true;
            }
            GUI.color = prev;

            if (!open) return false;

            // ── Card body (layout-based) ─────────────────────────────
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUI.indentLevel++;

            bool advanced = DefinitionContext == null || _showAdvanced;
            TextField(lib, "Name", p.PaletteName, v => p.PaletteName = v);
            if (advanced)
            {
                SectionLabel("Identity");
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.IntField("Id", p.Id);
                EditorGUI.EndDisabledGroup();
                EnumField(lib, "Archetype", p.Archetype, v => p.Archetype = (PaletteArchetype)v);

                SectionLabel("Flags");
                ToggleField(lib, "Use Weights", ref p.UseWeights);
                ToggleField(lib, "Use Usage Limits", ref p.UseUsageLimits);
                ToggleField(lib, "Is Custom Palette", ref p.IsCustomPalette);

                SectionLabel("Applicable Categories");
                DrawCategoryList(lib, p);
            }

            SectionLabel("Colors");
            DrawColorList(lib, p, advanced);

            if (advanced)
            {
                SectionLabel("Applicable Definitions");
                DrawObjectList<DefinitionBaseSO>(lib, p.ApplicableDefinitions, "Definition");

                SectionLabel("Exclude From Body");
                DrawObjectList<BodyDefinitionSO>(lib, p.ExcludeFromBody, "Body");
            }

            EditorGUI.indentLevel--;
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(2);
            return false;
        }

        // ─────────────────────────────────────────────────────────────────
        //  Sub-lists
        // ─────────────────────────────────────────────────────────────────
        private void DrawCategoryList(ColorPaletteLibraryEditorSO lib, ColorPaletteSO p)
        {
            for (int i = 0; i < p.ApplicableCategories.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                var nc = (ColorCategory)EditorGUILayout.EnumPopup(p.ApplicableCategories[i]);
                if (nc != p.ApplicableCategories[i])
                { Undo.RecordObject(lib, "Edit Category"); p.ApplicableCategories[i] = nc; MarkDirty(lib); }
                if (SmallRemoveButton())
                { Undo.RecordObject(lib, "Remove Category"); p.ApplicableCategories.RemoveAt(i); MarkDirty(lib); EditorGUILayout.EndHorizontal(); break; }
                EditorGUILayout.EndHorizontal();
            }
            if (SmallAddButton("+ Category"))
            { Undo.RecordObject(lib, "Add Category"); p.ApplicableCategories.Add(ColorCategory.Clothing); MarkDirty(lib); }
        }

        private void DrawColorList(ColorPaletteLibraryEditorSO lib, ColorPaletteSO p, bool advanced)
        {
            for (int i = 0; i < p.InlineColors.Count; i++)
            {
                var ic = p.InlineColors[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                // Color row + remove button
                EditorGUILayout.BeginHorizontal();
                string label = DefinitionContext != null && p.ApplicableDefinitions.Contains(DefinitionContext)
                    ? ChannelLabel(DefinitionContext.ReferenceTintSlot, i) : $"#{i}";
                EditorGUILayout.LabelField(label, GUILayout.Width(90));
                Color nc = EditorGUILayout.ColorField(GUIContent.none, ic.Color, true, false, false);
                if (nc != ic.Color) { Undo.RecordObject(lib, "Change Color"); ic.Color = nc; MarkDirty(lib); }
                if (advanced && SmallRemoveButton())
                {
                    Undo.RecordObject(lib, "Remove Color"); p.InlineColors.RemoveAt(i); MarkDirty(lib);
                    EditorGUILayout.EndHorizontal(); EditorGUILayout.EndVertical(); break;
                }
                EditorGUILayout.EndHorizontal();

                if (advanced)
                {
                SliderField(lib, "Metallic",   ic.Metalic,    0f, 1f, v => ic.Metalic    = v);
                SliderField(lib, "Smoothness", ic.Smoothness, 0f, 1f, v => ic.Smoothness = v);

                // Texture Ids — resolved against ArchetypeGeneratorRootSO.SkinColorTextures
                var textureIds = ic.TextureIds;
                for (int t = 0; t < textureIds.Count; t++)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField("Texture", GUILayout.Width(52));
                    string nl = EditorGUILayout.TextField(textureIds[t]);
                    if (nl != textureIds[t]) { Undo.RecordObject(lib, "Edit Texture Id"); textureIds[t] = nl; MarkDirty(lib); }
                    if (SmallRemoveButton())
                    {
                        Undo.RecordObject(lib, "Remove Texture Id"); textureIds.RemoveAt(t); MarkDirty(lib);
                        EditorGUILayout.EndHorizontal(); break;
                    }
                    EditorGUILayout.EndHorizontal();
                }
                if (SmallAddButton("+ Texture"))
                { Undo.RecordObject(lib, "Add Texture Id"); textureIds.Add(""); MarkDirty(lib); }
                }

                EditorGUILayout.EndVertical();
            }
            if (advanced && SmallAddButton("+ Color"))
            { Undo.RecordObject(lib, "Add Color"); p.InlineColors.Add(new InlineColorData { Color = Color.white, Smoothness = 0.5f }); MarkDirty(lib); }
        }

        private void DrawObjectList<T>(ColorPaletteLibraryEditorSO lib, List<T> list, string label) where T : UnityEngine.Object
        {
            for (int i = 0; i < list.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                var newObj = (T)EditorGUILayout.ObjectField(list[i], typeof(T), false);
                if (newObj != list[i]) { Undo.RecordObject(lib, $"Edit {label}"); list[i] = newObj; MarkDirty(lib); }
                if (SmallRemoveButton())
                { Undo.RecordObject(lib, $"Remove {label}"); list.RemoveAt(i); MarkDirty(lib); EditorGUILayout.EndHorizontal(); break; }
                EditorGUILayout.EndHorizontal();
            }
            if (SmallAddButton($"+ {label}"))
            { Undo.RecordObject(lib, $"Add {label}"); list.Add(null); MarkDirty(lib); }
        }

        // ─────────────────────────────────────────────────────────────────
        //  Field helpers
        // ─────────────────────────────────────────────────────────────────
        private void TextField(ColorPaletteLibraryEditorSO lib, string label, string current, Action<string> set)
        {
            string v = EditorGUILayout.TextField(label, current);
            if (v != current) { Undo.RecordObject(lib, $"Edit {label}"); set(v); MarkDirty(lib); }
        }

        private void EnumField(ColorPaletteLibraryEditorSO lib, string label, Enum current, Action<Enum> set)
        {
            var v = EditorGUILayout.EnumPopup(label, current);
            if (!v.Equals(current)) { Undo.RecordObject(lib, $"Edit {label}"); set(v); MarkDirty(lib); }
        }

        private void ToggleField(ColorPaletteLibraryEditorSO lib, string label, ref bool field)
        {
            bool v = EditorGUILayout.Toggle(label, field);
            if (v != field) { Undo.RecordObject(lib, $"Toggle {label}"); field = v; MarkDirty(lib); }
        }

        private void SliderField(ColorPaletteLibraryEditorSO lib, string label, float current, float min, float max, Action<float> set)
        {
            float v = EditorGUILayout.Slider(label, current, min, max);
            if (!Mathf.Approximately(v, current)) { Undo.RecordObject(lib, $"Edit {label}"); set(v); MarkDirty(lib); }
        }

        private void MarkDirty(ColorPaletteLibraryEditorSO lib)
        {
            EditorUtility.SetDirty(lib);
            _cacheDirty = true;
            _hasPendingChanges = true;
        }

        // ─────────────────────────────────────────────────────────────────
        //  Cache — sorted + filtered indices are only recomputed when the
        //  palette count, search text, or category filter actually changes,
        //  instead of on every IMGUI repaint (mouse move, hover, etc.).
        // ─────────────────────────────────────────────────────────────────
        private void RebuildCacheIfNeeded(ColorPaletteLibraryEditorSO lib)
        {
            var palettes = lib.Palettes;
            if (!_cacheDirty &&
                _cachedTotal == palettes.Count &&
                _cachedSearch == _search &&
                _cachedFilterCategory == _filterCategory &&
                _cachedDefinition == DefinitionContext &&
                _cachedDefinitionCategory == (DefinitionContext?.ReferenceTintSlot?.BaseCategory ?? ColorCategory.None))
                return;

            var sorted = GetSortedIndices(palettes);
            _cachedIndices.Clear();
            foreach (int i in sorted)
                if (PassesFilter(palettes[i]))
                    _cachedIndices.Add(i);

            _cachedTotal          = palettes.Count;
            _cachedVisible        = _cachedIndices.Count;
            _cachedSearch         = _search;
            _cachedFilterCategory = _filterCategory;
            _cachedDefinition = DefinitionContext;
            _cachedDefinitionCategory = DefinitionContext?.ReferenceTintSlot?.BaseCategory ?? ColorCategory.None;
            _cacheDirty           = false;
        }

        // ─────────────────────────────────────────────────────────────────
        //  Sorting
        // ─────────────────────────────────────────────────────────────────
        private static List<int> GetSortedIndices(List<ColorPaletteSO> palettes)
        {
            var indices = new List<int>(palettes.Count);
            for (int i = 0; i < palettes.Count; i++) indices.Add(i);

            indices.Sort((a, b) =>
            {
                var pa = palettes[a];
                var pb = palettes[b];
                var catA = PrimaryCategory(pa);
                var catB = PrimaryCategory(pb);

                bool noneA = catA == ColorCategory.None;
                bool noneB = catB == ColorCategory.None;

                // Categorized palettes first; definition-specific at the end
                if (noneA != noneB) return noneA ? 1 : -1;

                if (!noneA)
                {
                    int cc = ((int)catA).CompareTo((int)catB);
                    if (cc != 0) return cc;
                }
                else
                {
                    // Both definition-specific: group by first definition id
                    string dA = pa.ApplicableDefinitions?.Count > 0 ? pa.ApplicableDefinitions[0]?.Id ?? "" : "";
                    string dB = pb.ApplicableDefinitions?.Count > 0 ? pb.ApplicableDefinitions[0]?.Id ?? "" : "";
                    int dc = NaturalCompare(dA, dB);
                    if (dc != 0) return dc;
                }

                return NaturalCompare(pa.PaletteName ?? "", pb.PaletteName ?? "");
            });

            return indices;
        }

        // Compares strings so that embedded digit runs are sorted numerically:
        // "Skin 2" < "Skin 10" instead of "Skin 10" < "Skin 2".
        private static int NaturalCompare(string a, string b)
        {
            int ia = 0, ib = 0;
            while (ia < a.Length && ib < b.Length)
            {
                if (char.IsDigit(a[ia]) && char.IsDigit(b[ib]))
                {
                    int numA = 0;
                    while (ia < a.Length && char.IsDigit(a[ia]))
                        numA = numA * 10 + (a[ia++] - '0');

                    int numB = 0;
                    while (ib < b.Length && char.IsDigit(b[ib]))
                        numB = numB * 10 + (b[ib++] - '0');

                    int nc = numA.CompareTo(numB);
                    if (nc != 0) return nc;
                }
                else
                {
                    int cc = char.ToLowerInvariant(a[ia]).CompareTo(char.ToLowerInvariant(b[ib]));
                    if (cc != 0) return cc;
                    ia++;
                    ib++;
                }
            }
            return a.Length - b.Length;
        }

        private static ColorCategory PrimaryCategory(ColorPaletteSO p)
        {
            if (p.ApplicableCategories != null)
                foreach (var cat in p.ApplicableCategories)
                    if (cat != ColorCategory.None) return cat;
            return ColorCategory.None;
        }

        // ─────────────────────────────────────────────────────────────────
        //  Filter
        // ─────────────────────────────────────────────────────────────────
        private bool PassesFilter(ColorPaletteSO p)
        {
            if (DefinitionContext != null)
            {
                var tint = DefinitionContext.ReferenceTintSlot;
                if (tint == null) return false;
                if (tint.BaseCategory == ColorCategory.None)
                {
                    if (!p.ApplicableDefinitions.Contains(DefinitionContext)) return false;
                }
                else if (!p.ApplicableCategories.Contains(tint.BaseCategory)) return false;
            }
            if (!string.IsNullOrEmpty(_search) &&
                (p.PaletteName == null || !p.PaletteName.ToLowerInvariant().Contains(_search.ToLowerInvariant())))
                return false;
            if (_filterCategory != ColorCategory.None &&
                !p.ApplicableCategories.Contains(_filterCategory))
                return false;
            return true;
        }

        private void SyncFoldouts(int count)
        {
            if (_foldouts.Length != count)
                Array.Resize(ref _foldouts, count);
        }

        private static int NextPaletteId(List<ColorPaletteSO> palettes)
        {
            int next = 0;
            foreach (var p in palettes)
                if (p.Id >= 0 && p.Id >= next)
                    next = p.Id + 1;
            return next;
        }

        private void AddItemPalette(ColorPaletteLibraryEditorSO lib)
        {
            Undo.RecordObject(lib, "Add Item Palette");
            Undo.RecordObject(DefinitionContext, "Use Item-specific Palettes");
            DefinitionContext.ReferenceTintSlot.SetItemSpecificPalettes(true);
            lib.Palettes.Add(CreateItemPalette(DefinitionContext, NextPaletteId(lib.Palettes)));
            EditorUtility.SetDirty(DefinitionContext);
            SyncFoldouts(lib.Palettes.Count);
            _foldouts[lib.Palettes.Count - 1] = true;
            MarkDirty(lib);
        }

        internal static ColorPaletteSO CreateItemPalette(DefinitionBaseSO definition, int id)
        {
            var palette = new ColorPaletteSO
            {
                Id = id,
                PaletteName = definition.UIName + " Palette",
                ApplicableCategories = new List<ColorCategory>(),
                IsActive = true,
                UseWeights = true,
                ApplicableDefinitions = new List<DefinitionBaseSO> { definition }
            };
            var tint = definition.ReferenceTintSlot;
            foreach (var channel in ColorPresetInfo.ChannelsForTint(tint))
            {
                var preset = channel switch
                {
                    ColorPresetInfo.PaintChannelEnum.Base => tint.BaseColorPreset,
                    ColorPresetInfo.PaintChannelEnum.R => tint.RColorPreset,
                    ColorPresetInfo.PaintChannelEnum.G => tint.GColorPreset,
                    ColorPresetInfo.PaintChannelEnum.B => tint.BColorPreset,
                    _ => throw new InvalidOperationException("Unsupported item palette channel.")
                };
                palette.InlineColors.Add(new InlineColorData
                {
                    Color = preset != null ? preset.Color : Color.white,
                    Metalic = preset != null ? preset.Metalic : 0f,
                    Smoothness = preset != null ? preset.Smoothness : 0.5f
                });
            }
            return palette;
        }

        private static string ChannelLabel(SlotTint tint, int index)
        {
            var channels = ColorPresetInfo.ChannelsForTint(tint);
            if (index >= channels.Count) return $"#{index}";
            return channels[index] switch
            {
                ColorPresetInfo.PaintChannelEnum.Base => string.IsNullOrEmpty(tint.BaseUIName) ? "Base" : tint.BaseUIName,
                ColorPresetInfo.PaintChannelEnum.R => string.IsNullOrEmpty(tint.RUIName) ? "Red" : tint.RUIName,
                ColorPresetInfo.PaintChannelEnum.G => string.IsNullOrEmpty(tint.GUIName) ? "Green" : tint.GUIName,
                ColorPresetInfo.PaintChannelEnum.B => string.IsNullOrEmpty(tint.BUIName) ? "Blue" : tint.BUIName,
                _ => $"#{index}"
            };
        }

        // Returns the last palette in the list whose primary category matches.
        private static ColorPaletteSO FindLastInCategory(List<ColorPaletteSO> palettes, ColorCategory cat)
        {
            ColorPaletteSO last = null;
            foreach (var p in palettes)
                if (PrimaryCategory(p) == cat) last = p;
            return last;
        }

        // Deep-copies a palette and increments the first number found in the name
        // and in every texture Id.
        private static ColorPaletteSO ClonePalette(ColorPaletteSO src, int newId)
        {
            var clone = new ColorPaletteSO
            {
                Id               = newId,
                PaletteName      = IncrementFirstNumber(src.PaletteName),
                Archetype        = src.Archetype,
                IsActive         = src.IsActive,
                UseWeights       = src.UseWeights,
                UseUsageLimits   = src.UseUsageLimits,
                IsCustomPalette  = src.IsCustomPalette,
                ApplicableCategories  = new List<ColorCategory>(src.ApplicableCategories),
                ApplicableDefinitions = new List<DefinitionBaseSO>(src.ApplicableDefinitions),
                ExcludeFromBody       = new List<BodyDefinitionSO>(src.ExcludeFromBody),
            };

            foreach (var ic in src.InlineColors)
            {
                var copy = ic.Copy();
                for (int t = 0; t < copy.TextureIds.Count; t++)
                    copy.TextureIds[t] = IncrementFirstNumber(copy.TextureIds[t]);
                clone.InlineColors.Add(copy);
            }

            return clone;
        }

        // Finds the first run of digits in a string and increments it,
        // preserving zero-padding width (e.g. "001" → "002", "1" → "2").
        private static string IncrementFirstNumber(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var m = Regex.Match(s, @"\d+");
            if (!m.Success) return s;
            int num = int.Parse(m.Value);
            string next = (num + 1).ToString();
            // Keep leading-zero padding if the original had it
            if (m.Value.Length > next.Length && m.Value[0] == '0')
                next = next.PadLeft(m.Value.Length, '0');
            return s.Substring(0, m.Index) + next + s.Substring(m.Index + m.Length);
        }

        // ─────────────────────────────────────────────────────────────────
        //  UI micro-helpers
        // ─────────────────────────────────────────────────────────────────
        private static void SectionLabel(string text) =>
            EditorGUILayout.LabelField(text, EditorStyles.miniBoldLabel);

        private static bool SmallRemoveButton() =>
            GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(22));

        private static bool SmallAddButton(string label) =>
            GUILayout.Button(label, EditorStyles.miniButton, GUILayout.Width(label.Length * 7 + 12));

        // ─────────────────────────────────────────────────────────────────
        //  JSON I/O
        // ─────────────────────────────────────────────────────────────────
        private void LoadFromJson(ColorPaletteLibraryEditorSO lib)
        {
            Undo.RecordObject(lib, "Load Palette Library");
            var loaded = RuntimeColorPaletteStore.LoadLibrary();
            lib.Palettes = loaded.Palettes;
            SyncFoldouts(lib.Palettes.Count);
            MarkDirty(lib);
            Debug.Log($"[ColorPaletteLibraryEditor] Loaded {lib.Palettes.Count} palettes from JSON.");
        }

        private void SaveToJson(ColorPaletteLibraryEditorSO lib)
        {
            RuntimeColorPaletteStore.SaveLibrary(new ColorPaletteLibrarySO { Palettes = lib.Palettes });
            Debug.Log($"[ColorPaletteLibraryEditor] Saved {lib.Palettes.Count} palettes to JSON.");
        }

        // Flips "Is Custom Palette" off on every palette in the library (they become part of the
        // shared default set rather than user-created colors) and immediately writes the result to
        // library.json, same as Save to JSON, so the change isn't lost if the inspector closes
        // without an explicit save afterwards.
        private void SetAllColorsNonCustom(ColorPaletteLibraryEditorSO lib)
        {
            int customCount = lib.Palettes.FindAll(p => p.IsCustomPalette).Count;
            if (customCount == 0)
            {
                EditorUtility.DisplayDialog("Set All Colors Non-Custom", "Every palette is already non-custom.", "OK");
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog("Set All Colors Non-Custom",
                $"Turn off \"Is Custom Palette\" on {customCount} palette{(customCount == 1 ? "" : "s")}? " +
                "This writes the colour library (StockLibrary.json, and library.json for custom palettes) immediately.", "Set Non-Custom", "Cancel");
            if (!confirmed) return;

            Undo.RecordObject(lib, "Set All Colors Non-Custom");
            foreach (var p in lib.Palettes)
                p.IsCustomPalette = false;
            MarkDirty(lib);

            SaveToJson(lib);
        }

        // Removes every palette flagged "Is Custom Palette" (user-created via the in-game custom
        // color picker — see RuntimeColorPaletteStore.ToDto) and immediately writes the result to
        // library.json, same as Save to JSON, so the deletion isn't lost if the inspector closes
        // without an explicit save afterwards.
        private void DeleteAllCustomColors(ColorPaletteLibraryEditorSO lib)
        {
            int customCount = lib.Palettes.FindAll(p => p.IsCustomPalette).Count;
            if (customCount == 0)
            {
                EditorUtility.DisplayDialog("Delete All Custom Colors", "There are no custom color palettes to delete.", "OK");
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog("Delete All Custom Colors",
                $"Delete {customCount} custom color palette{(customCount == 1 ? "" : "s")} from the library? " +
                "This writes the colour library (StockLibrary.json, and library.json for custom palettes) immediately and cannot be undone.", "Delete", "Cancel");
            if (!confirmed) return;

            Undo.RecordObject(lib, "Delete All Custom Colors");
            lib.Palettes.RemoveAll(p => p.IsCustomPalette);
            SyncFoldouts(lib.Palettes.Count);
            MarkDirty(lib);

            SaveToJson(lib);
        }
    }
}
