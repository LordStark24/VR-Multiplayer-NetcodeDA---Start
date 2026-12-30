using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static QFS.ColorPresetInfo;

namespace QFS
{
    // Handles all TextAsset inspectors:
    //   • ColorPalettes/library.json  → full palette editor
    //   • any valid CharacterRecipeSO JSON → editable recipe viewer (writes back to disk live)
    //   • any valid BlendShapeListSO (face preset) JSON → read-only preset viewer
    //   • everything else             → standard text preview
    [CustomEditor(typeof(TextAsset))]
    internal class ColorPaletteLibraryJsonEditor : UnityEditor.Editor
    {
        // ── Library JSON ──────────────────────────────────────────────────────
        private bool _isLibraryJson;

        // ── Recipe JSON ───────────────────────────────────────────────────────
        private bool      _isRecipeJson;
        private RecipeDto _dto;
        private Texture2D _thumbnail;
        private string    _recipeJsonPath;
        private bool      _recipeSaveQueued;

        // RGBA → palette Id lookup, rebuilt whenever a recipe JSON is opened so edits made to
        // the color library in the same session (via the Library JSON mode above) stay accurate.
        private List<(int id, Color color)> _paletteColorLookup;

        // ── Blend shape preset JSON ────────────────────────────────────────────
        private bool                       _isPresetJson;
        private RuntimeBlendShapePresetDto _presetDto;
        private bool                       _showPresetEyeColor = true;
        private bool                       _showPresetBlends   = true;

        // per-slot/acc foldout state
        private readonly Dictionary<string, bool> _foldouts = new();

        private bool _showSlots          = true;
        private bool _showAccessories    = true;
        private bool _showSkin           = true;
        private bool _showEyeColor       = true;
        private bool _showHeight         = true;
        private bool _showGlobalBlends   = true;
        private bool _showExprBlends     = true;
        private bool _showOverrides      = true;

        // ── Foldout helper ─────────────────────────────────────────────────────
        // Opening/closing a foldout is pure UI state, not a data edit — swallow GUI.changed
        // around it so the EditorGUI.EndChangeCheck() in OnInspectorGUI doesn't treat it as a
        // change worth saving. Saving forces AssetDatabase.ImportAsset(ForceUpdate), which
        // recreates this Editor (clearing _foldouts in OnDisable) — without this, opening a
        // slot foldout collapsed it again on the very next repaint.
        private static bool DrawFoldout(bool state, string label, GUIStyle style)
        {
            bool changed = GUI.changed;
            bool result = EditorGUILayout.Foldout(state, label, true, style);
            GUI.changed = changed;
            return result;
        }

        // ── Definition cache (static — built once per domain reload) ──────────
        private static Dictionary<string, (Texture2D thumb, string uiName)> _defCache;

        private static void EnsureDefCache()
        {
            if (_defCache != null) return;
            _defCache = new Dictionary<string, (Texture2D, string)>();
            foreach (var guid in AssetDatabase.FindAssets("t:DefinitionBaseSO"))
            {
                var def = AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (def == null || string.IsNullOrEmpty(def.Id)) continue;
                _defCache[def.Id] = (def.Thumbnail?.Base, def.UIName);
            }
        }

        // ─────────────────────────────────────────────────────────────────────

        private void OnEnable()
        {
            var path = AssetDatabase.GetAssetPath(target).Replace('\\', '/');

            _isLibraryJson = path.Contains("ColorPalettes/library.json") || path.Contains("ColorPalettes/StockLibrary.json");
            if (_isLibraryJson) return;

            if (path.EndsWith(".json"))
            {
                try
                {
                    _dto          = Json.Deserialize<RecipeDto>(((TextAsset)target).text);
                    _isRecipeJson = _dto != null && !string.IsNullOrEmpty(_dto.BodyDefinitionId);
                }
                catch { _isRecipeJson = false; }

                if (_isRecipeJson)
                {
                    EnsureDefCache();
                    _recipeJsonPath = path;
                    BuildPaletteColorLookup();
                    var texPath = path[..^".json".Length] + "_Texture.png";
                    _thumbnail  = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                    return;
                }

                try
                {
                    _presetDto    = Json.Deserialize<RuntimeBlendShapePresetDto>(((TextAsset)target).text);
                    _isPresetJson = _presetDto != null && _presetDto.BlendShapes is { Count: > 0 };
                }
                catch { _isPresetJson = false; }
            }
        }

        private void OnDisable()
        {
            // Flush any pending edit immediately rather than losing it when the inspector closes.
            if (_recipeSaveQueued)
                SaveRecipeJson();

            _dto              = null;
            _thumbnail        = null;
            _isRecipeJson     = false;
            _recipeJsonPath   = null;
            _paletteColorLookup = null;
            _presetDto        = null;
            _isPresetJson     = false;
            _foldouts.Clear();
        }

        public override void OnInspectorGUI()
        {
            if (_isLibraryJson)
            {
                EditorGUILayout.HelpBox(
                    "This file is edited through the Color Palette Library window.",
                    MessageType.Info);
                return;
            }

            if (_isRecipeJson)
            {
                bool prevEnabled = GUI.enabled;
                GUI.enabled = true;

                EditorGUI.BeginChangeCheck();
                DrawRecipeInspector();
                if (EditorGUI.EndChangeCheck())
                {
                    EditorUtility.SetDirty(target);
                    QueueRecipeSave();
                }

                GUI.enabled = prevEnabled;
                return;
            }

            if (_isPresetJson)
            {
                bool prevEnabled = GUI.enabled;
                GUI.enabled = true;
                DrawPresetInspector();
                GUI.enabled = prevEnabled;
                return;
            }

            DrawDefaultTextAssetPreview();
        }

        // ── Recipe live-save ───────────────────────────────────────────────────

        // Coalesces rapid edits (dragging a slider, typing) into a single write + reimport.
        private void QueueRecipeSave()
        {
            if (_recipeSaveQueued) return;
            _recipeSaveQueued = true;
            EditorApplication.delayCall += SaveRecipeJson;
        }

        private void SaveRecipeJson()
        {
            _recipeSaveQueued = false;
            if (_dto == null || string.IsNullOrEmpty(_recipeJsonPath)) return;

            var json = Json.Serialize(_dto);
            PersistenceIO.WriteAtomic(Path.GetFullPath(_recipeJsonPath), json);
            AssetDatabase.ImportAsset(_recipeJsonPath, ImportAssetOptions.ForceUpdate);
        }

        // ── Color → palette Id lookup ──────────────────────────────────────────

        private void BuildPaletteColorLookup()
        {
            _paletteColorLookup = new List<(int, Color)>();
            var library = RuntimeColorPaletteStore.LoadLibrary();
            foreach (var palette in library.Palettes)
                foreach (var inline in palette.InlineColors)
                    _paletteColorLookup.Add((palette.Id, inline.Color));
        }

        private string FindColorPaletteId(Color color)
        {
            if (_paletteColorLookup == null) return "—";
            foreach (var (id, paletteColor) in _paletteColorLookup)
                if (ColorsApproximatelyEqual(paletteColor, color))
                    return id.ToString();
            return "—";
        }

        private static bool ColorsApproximatelyEqual(Color a, Color b)
        {
            const float eps = 0.002f;
            return Mathf.Abs(a.r - b.r) < eps && Mathf.Abs(a.g - b.g) < eps &&
                   Mathf.Abs(a.b - b.b) < eps && Mathf.Abs(a.a - b.a) < eps;
        }

        // ── Blend shape preset inspector (read-only) ───────────────────────────

        private void DrawPresetInspector()
        {
            EditorGUILayout.LabelField(_presetDto.Name ?? "(unnamed)", EditorStyles.boldLabel);
            var typeStyle = new GUIStyle(EditorStyles.miniLabel);
            typeStyle.normal.textColor = _presetDto.IsArchetype ? new Color(0.4f, 0.8f, 1f) : new Color(0.4f, 1f, 0.5f);
            EditorGUILayout.LabelField(_presetDto.IsArchetype ? "Archetype preset" : "Character preset", typeStyle);
            GUILayout.Space(4);
            ReadOnlyField("Slot", _presetDto.Slot.ToString());

            EditorGUILayout.Space(8);

            // ── Eye color ─────────────────────────────────────────────────────
            if (_presetDto.EyeColor != null)
            {
                _showPresetEyeColor = EditorGUILayout.Foldout(_showPresetEyeColor, "Eye Color", true, EditorStyles.foldoutHeader);
                if (_showPresetEyeColor)
                {
                    EditorGUI.indentLevel++;
                    DrawRange("Iris Radius",        _presetDto.EyeColor.IrisRadius);
                    DrawRange("Iris Softness",      _presetDto.EyeColor.IrisSoftness);
                    DrawRange("Iris Depth",         _presetDto.EyeColor.IrisDepth);
                    DrawRange("Iris Detail",        _presetDto.EyeColor.IrisDetail);
                    DrawRange("Iris Detail Density", _presetDto.EyeColor.IrisDetailDensity);
                    DrawRange("Pupil Radius",        _presetDto.EyeColor.PupilRadius);
                    DrawRange("Pupil Softness",      _presetDto.EyeColor.PupilSoftness);
                    DrawRange("Spec Radius",         _presetDto.EyeColor.SpecRadius);
                    DrawRange("Spec Softness",       _presetDto.EyeColor.SpecSoftness);
                    DrawRange("Shadow Radius",       _presetDto.EyeColor.ShadowRadius);
                    DrawRange("Shadow Offset",       _presetDto.EyeColor.ShadowOffset);
                    DrawRange("Shadow Softness",     _presetDto.EyeColor.ShadowSoftness);
                    DrawRange("Shadow Lightness",    _presetDto.EyeColor.ShadowLightness);
                    EditorGUI.indentLevel--;
                }
                EditorGUILayout.Space(4);
            }

            // ── Blend shapes ──────────────────────────────────────────────────
            if (_presetDto.BlendShapes is { Count: > 0 })
            {
                _showPresetBlends = EditorGUILayout.Foldout(_showPresetBlends, $"Blend Shapes ({_presetDto.BlendShapes.Count})", true, EditorStyles.foldoutHeader);
                if (_showPresetBlends)
                {
                    EditorGUI.indentLevel++;
                    foreach (var bs in _presetDto.BlendShapes) DrawBlendShapeRow(bs);
                    EditorGUI.indentLevel--;
                }
            }
        }

        // ── Recipe inspector (editable — every change here writes straight to disk) ────

        private void DrawRecipeInspector()
        {
            // Header
            EditorGUILayout.BeginHorizontal();
            if (_thumbnail != null)
            {
                var rect = GUILayoutUtility.GetRect(90, 112, GUILayout.Width(90), GUILayout.Height(112));
                GUI.DrawTexture(rect, _thumbnail, ScaleMode.ScaleToFit);
                GUILayout.Space(8);
            }
            EditorGUILayout.BeginVertical();
            _dto.Name = EditorGUILayout.TextField("Name", _dto.Name ?? "");
            _dto.IsArchetype = EditorGUILayout.Toggle("Is Archetype", _dto.IsArchetype);
            GUILayout.Space(4);
            _dto.Id = EditorGUILayout.TextField("ID", _dto.Id ?? "");
            _dto.BodyDefinitionId = EditorGUILayout.TextField("Body", _dto.BodyDefinitionId ?? "");
            _dto.BaseArchetypeId = EditorGUILayout.TextField("Base Archetype", _dto.BaseArchetypeId ?? "");
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8);

            // ── Slots ─────────────────────────────────────────────────────────
            if (_dto.Slots is { Count: > 0 })
            {
                _showSlots = DrawFoldout(_showSlots, "Slots", EditorStyles.foldoutHeader);
                if (_showSlots)
                {
                    EditorGUI.indentLevel++;
                    for (int i = 0; i < _dto.Slots.Count; i++)
                        DrawSlotFoldout(_dto.Slots[i], $"slot:{i}", useAccessoryLabel: false);
                    EditorGUI.indentLevel--;
                }
                EditorGUILayout.Space(4);
            }

            // ── Accessories ───────────────────────────────────────────────────
            if (_dto.Accessories is { Count: > 0 })
            {
                _showAccessories = DrawFoldout(_showAccessories, "Accessories", EditorStyles.foldoutHeader);
                if (_showAccessories)
                {
                    EditorGUI.indentLevel++;
                    for (int i = 0; i < _dto.Accessories.Count; i++)
                        DrawSlotFoldout(_dto.Accessories[i], $"acc:{i}", useAccessoryLabel: true);
                    EditorGUI.indentLevel--;
                }
                EditorGUILayout.Space(4);
            }

            // ── Skin color ────────────────────────────────────────────────────
            _dto.SkinColor ??= new SkinColorDto();
            _dto.SkinColor.Colors ??= new List<SkinColorEntryDto>();
            _showSkin = DrawFoldout(_showSkin, $"Skin Color ({_dto.SkinColor.Colors.Count})", EditorStyles.foldoutHeader);
            if (_showSkin)
            {
                EditorGUI.indentLevel++;

                int removeIndex = -1;
                for (int i = 0; i < _dto.SkinColor.Colors.Count; i++)
                {
                    var entry = _dto.SkinColor.Colors[i];
                    if (entry?.Color == null) continue;
                    DrawSkinColorEntry(entry, i, ref removeIndex);
                }
                if (removeIndex >= 0) _dto.SkinColor.Colors.RemoveAt(removeIndex);

                DrawAddButton("+ Add Color", () => _dto.SkinColor.Colors.Add(new SkinColorEntryDto
                {
                    Type = default,
                    Weight = 1f,
                    Color = new ColorDto { R = 1f, G = 1f, B = 1f, A = 1f }
                }));

                EditorGUI.indentLevel--;
            }
            EditorGUILayout.Space(4);

            // ── Eye color ─────────────────────────────────────────────────────
            if (_dto.EyeColor != null)
            {
                _showEyeColor = DrawFoldout(_showEyeColor, "Eye Color", EditorStyles.foldoutHeader);
                if (_showEyeColor)
                {
                    EditorGUI.indentLevel++;
                    DrawEditableRange("Iris Radius",         _dto.EyeColor.IrisRadius);
                    DrawEditableRange("Iris Softness",        _dto.EyeColor.IrisSoftness);
                    DrawEditableRange("Iris Depth",           _dto.EyeColor.IrisDepth);
                    DrawEditableRange("Iris Detail",          _dto.EyeColor.IrisDetail);
                    DrawEditableRange("Iris Detail Density",  _dto.EyeColor.IrisDetailDensity);
                    DrawEditableRange("Pupil Radius",         _dto.EyeColor.PupilRadius);
                    DrawEditableRange("Pupil Softness",       _dto.EyeColor.PupilSoftness);
                    DrawEditableRange("Spec Radius",          _dto.EyeColor.SpecRadius);
                    DrawEditableRange("Spec Softness",        _dto.EyeColor.SpecSoftness);
                    DrawEditableRange("Shadow Radius",        _dto.EyeColor.ShadowRadius);
                    DrawEditableRange("Shadow Offset",        _dto.EyeColor.ShadowOffset);
                    DrawEditableRange("Shadow Softness",      _dto.EyeColor.ShadowSoftness);
                    DrawEditableRange("Shadow Lightness",     _dto.EyeColor.ShadowLightness);
                    EditorGUI.indentLevel--;
                }
                EditorGUILayout.Space(4);
            }

            // ── Height ────────────────────────────────────────────────────────
            if (_dto.Height != null)
            {
                _showHeight = DrawFoldout(_showHeight, "Height", EditorStyles.foldoutHeader);
                if (_showHeight)
                {
                    EditorGUI.indentLevel++;
                    DrawEditableRange("Height",    _dto.Height.Height);
                    DrawEditableRange("Head Size", _dto.Height.HeadSize);
                    DrawEditableRange("Shoulders", _dto.Height.Shoulders);
                    EditorGUI.indentLevel--;
                }
                EditorGUILayout.Space(4);
            }

            // ── Global blend shapes ───────────────────────────────────────────
            _dto.GlobalBlendShapes ??= new List<BlendShapeDto>();
            _showGlobalBlends = DrawFoldout(_showGlobalBlends, $"Global Blend Shapes ({_dto.GlobalBlendShapes.Count})", EditorStyles.foldoutHeader);
            if (_showGlobalBlends)
            {
                EditorGUI.indentLevel++;
                DrawBlendShapeList(_dto.GlobalBlendShapes);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.Space(4);

            // ── Expression ───────────────────────────────────────────────────────
            _showExprBlends = DrawFoldout(_showExprBlends, "Expression", EditorStyles.foldoutHeader);
            if (_showExprBlends)
            {
                EditorGUI.indentLevel++;
                _dto.ExpressionPositionX = EditorGUILayout.FloatField("Position X", _dto.ExpressionPositionX);
                _dto.ExpressionPositionY = EditorGUILayout.FloatField("Position Y", _dto.ExpressionPositionY);
                _dto.ExpressionRadius    = EditorGUILayout.FloatField("Radius",     _dto.ExpressionRadius);
                _dto.MouthOpen           = EditorGUILayout.FloatField("Mouth Open", _dto.MouthOpen);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.Space(4);

            // ── Overrides ─────────────────────────────────────────────────────
            _dto.Overrides ??= new List<OverrideDto>();
            _showOverrides = DrawFoldout(_showOverrides, $"Overrides ({_dto.Overrides.Count})", EditorStyles.foldoutHeader);
            if (_showOverrides)
            {
                EditorGUI.indentLevel++;

                int removeIndex = -1;
                for (int i = 0; i < _dto.Overrides.Count; i++)
                {
                    var ov = _dto.Overrides[i];
                    EditorGUILayout.BeginHorizontal();
                    ov.Category = (BlendShapeTranslationSO.Categories)EditorGUILayout.EnumPopup(ov.Category, GUILayout.MinWidth(110));
                    ov.Override = EditorGUILayout.ToggleLeft("Base", ov.Override, GUILayout.Width(55));
                    ov.ColorOverride = EditorGUILayout.ToggleLeft("Color", ov.ColorOverride, GUILayout.Width(60));
                    if (DrawRemoveButton()) removeIndex = i;
                    EditorGUILayout.EndHorizontal();
                }
                if (removeIndex >= 0) _dto.Overrides.RemoveAt(removeIndex);

                DrawAddButton("+ Add Override", () => _dto.Overrides.Add(new OverrideDto
                {
                    Category = default,
                    Override = true,
                    ColorOverride = true
                }));

                EditorGUI.indentLevel--;
            }
        }

        // ── Slot / accessory foldout ──────────────────────────────────────────

        private void DrawSlotFoldout(SlotDto slot, string foldKey, bool useAccessoryLabel)
        {
            if (slot == null) return;

            slot.Available   ??= new List<OptionDto>();
            slot.Supporting  ??= new List<OptionDto>();
            slot.BlendShapes ??= new List<BlendShapeDto>();
            slot.CategoryWideColor ??= new ColorPresetDto();

            int optionCount = slot.Available.Count + slot.Supporting.Count;

            string baseLabel = useAccessoryLabel ? slot.AccessoryType.ToString() : slot.Slot.ToString();
            string foldLabel = optionCount > 0
                ? $"{baseLabel}  ({optionCount} option{(optionCount == 1 ? "" : "s")})"
                : baseLabel;

            _foldouts.TryGetValue(foldKey, out bool open);
            bool newOpen = DrawFoldout(open, foldLabel, EditorStyles.foldout);
            if (newOpen != open) _foldouts[foldKey] = newOpen;

            if (!newOpen) return;

            EditorGUI.indentLevel++;

            if (useAccessoryLabel)
                slot.AccessoryType = (AccessoryTypeEnum)EditorGUILayout.EnumPopup("Accessory Type", slot.AccessoryType);
            else
                slot.Slot = (Slots)EditorGUILayout.EnumPopup("Slot", slot.Slot);

            // options
            EditorGUILayout.LabelField($"Available Options ({slot.Available.Count})", EditorStyles.miniBoldLabel);
            DrawOptionList(slot.Available, false);

            EditorGUILayout.LabelField($"Supporting Options ({slot.Supporting.Count})", EditorStyles.miniBoldLabel);
            DrawOptionList(slot.Supporting, true);

            // category-wide color
            EditorGUILayout.LabelField("Category Color", EditorStyles.miniBoldLabel);
            DrawEditableColorPreset(slot.CategoryWideColor);

            // slot-level blend shapes
            EditorGUILayout.LabelField($"Blend Shapes ({slot.BlendShapes.Count})", EditorStyles.miniBoldLabel);
            DrawBlendShapeList(slot.BlendShapes);

            EditorGUI.indentLevel--;
        }

        // ── Option list / row ─────────────────────────────────────────────────

        private void DrawOptionList(List<OptionDto> options, bool isSupport)
        {
            int removeIndex = -1;
            for (int i = 0; i < options.Count; i++)
                DrawOptionRow(options[i], isSupport, i, ref removeIndex);
            if (removeIndex >= 0) options.RemoveAt(removeIndex);

            DrawAddButton("+ Add Option", () => options.Add(new OptionDto
            {
                DefinitionId = "",
                Weight = 1f,
                Color = new ColorPresetDto()
            }));
        }

        private void DrawOptionRow(OptionDto opt, bool isSupport, int index, ref int removeIndex)
        {
            if (opt == null) return;
            opt.Color ??= new ColorPresetDto();

            Texture2D thumb = null;
            string    uiName = null;

            if (!string.IsNullOrEmpty(opt.DefinitionId) && _defCache != null
                && _defCache.TryGetValue(opt.DefinitionId, out var info))
            {
                thumb  = info.thumb;
                uiName = info.uiName;
            }

            const float thumbSize = 36f;

            EditorGUILayout.BeginHorizontal();

            // thumbnail
            var thumbRect = GUILayoutUtility.GetRect(thumbSize, thumbSize,
                GUILayout.Width(thumbSize), GUILayout.Height(thumbSize));
            if (thumb != null)
                GUI.DrawTexture(thumbRect, thumb, ScaleMode.ScaleToFit);

            GUILayout.Space(4);

            EditorGUILayout.BeginVertical();

            EditorGUILayout.BeginHorizontal();
            opt.DefinitionId = EditorGUILayout.TextField(isSupport ? "Support ID" : "Definition ID", opt.DefinitionId ?? "");
            GUILayout.Label("Weight", GUILayout.Width(45));
            opt.Weight = EditorGUILayout.FloatField(opt.Weight, GUILayout.Width(40));
            EditorGUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(uiName))
                EditorGUILayout.LabelField(uiName, EditorStyles.centeredGreyMiniLabel);

            DrawEditableColorPreset(opt.Color);

            EditorGUILayout.EndVertical();

            if (DrawRemoveButton()) removeIndex = index;

            EditorGUILayout.EndHorizontal();
        }

        // ── Color helpers ─────────────────────────────────────────────────────

        // Draws every weighted color variant of a preset, each color channel editable, with the
        // matching palette Id + hex code shown next to every swatch. Variants and channels can
        // both be added/removed.
        private void DrawEditableColorPreset(ColorPresetDto preset)
        {
            if (preset == null) return;
            preset.Presets ??= new List<ColorPresetItemDto>();

            int removeVariantIndex = -1;
            for (int p = 0; p < preset.Presets.Count; p++)
            {
                var item = preset.Presets[p];
                item.Colors ??= new List<ColorChannelDto>();

                EditorGUILayout.BeginVertical(GUI.skin.box);

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"Variant {p + 1}", EditorStyles.miniBoldLabel, GUILayout.Width(70));
                GUILayout.FlexibleSpace();
                GUILayout.Label("Weight", GUILayout.Width(45));
                item.Weight = EditorGUILayout.FloatField(item.Weight, GUILayout.Width(40));
                if (DrawRemoveButton()) removeVariantIndex = p;
                EditorGUILayout.EndHorizontal();

                int removeChannelIndex = -1;
                for (int c = 0; c < item.Colors.Count; c++)
                {
                    var ch = item.Colors[c];
                    if (ch?.Color == null) continue;
                    EditorGUILayout.BeginHorizontal();
                    ch.Channel = (PaintChannelEnum)EditorGUILayout.EnumPopup(ch.Channel, GUILayout.Width(90));
                    DrawEditableColorDto(ch.Color);
                    if (DrawRemoveButton()) removeChannelIndex = c;
                    EditorGUILayout.EndHorizontal();
                }
                if (removeChannelIndex >= 0) item.Colors.RemoveAt(removeChannelIndex);

                DrawAddButton("+ Add Channel", () => item.Colors.Add(new ColorChannelDto
                {
                    Channel = PaintChannelEnum.Base,
                    Color = new ColorDto { R = 1f, G = 1f, B = 1f, A = 1f }
                }));

                EditorGUILayout.EndVertical();
            }
            if (removeVariantIndex >= 0) preset.Presets.RemoveAt(removeVariantIndex);

            DrawAddButton("+ Add Variant", () => preset.Presets.Add(new ColorPresetItemDto
            {
                Weight = 1f,
                Colors = new List<ColorChannelDto>
                {
                    new() { Channel = PaintChannelEnum.Base, Color = new ColorDto { R = 1f, G = 1f, B = 1f, A = 1f } }
                }
            }));
        }

        private void DrawSkinColorEntry(SkinColorEntryDto entry, int index, ref int removeIndex)
        {
            EditorGUILayout.BeginHorizontal();
            entry.Type = (ColorCategory)EditorGUILayout.EnumPopup(entry.Type, GUILayout.Width(90));
            DrawEditableColorDto(entry.Color);
            GUILayout.FlexibleSpace();
            GUILayout.Label("Weight", GUILayout.Width(45));
            entry.Weight = EditorGUILayout.FloatField(entry.Weight, GUILayout.Width(40));
            if (DrawRemoveButton()) removeIndex = index;
            EditorGUILayout.EndHorizontal();
        }

        // Editable RGBA swatch, followed by its hex code and its matching palette Id (from
        // library.json). Call inside a BeginHorizontal block.
        private void DrawEditableColorDto(ColorDto dto)
        {
            if (dto == null) return;

            var color = new Color(dto.R, dto.G, dto.B, dto.A);
            color = EditorGUILayout.ColorField(GUIContent.none, color, true, true, false, GUILayout.Width(50));
            dto.R = color.r;
            dto.G = color.g;
            dto.B = color.b;
            dto.A = color.a;

            GUILayout.Space(4);
            EditorGUILayout.LabelField("#" + ColorUtility.ToHtmlStringRGBA(color), EditorStyles.miniLabel, GUILayout.Width(80));
            GUILayout.Space(4);
            EditorGUILayout.LabelField("ID " + FindColorPaletteId(color), EditorStyles.miniLabel, GUILayout.Width(70));
        }

        // ── Blend shape / range helpers ───────────────────────────────────────

        // Read-only variants — used by the blend shape preset inspector only.
        private static void DrawBlendShapeRow(BlendShapeDto bs)
        {
            if (bs == null) return;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(string.IsNullOrEmpty(bs.Name) ? "?" : bs.Name);
            EditorGUILayout.SelectableLabel($"{bs.Min:F2} – {bs.Max:F2}", EditorStyles.label,
                GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawRange(string label, RangeDto range)
        {
            if (range == null) return;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(label);
            EditorGUILayout.SelectableLabel($"{range.Min:F2} – {range.Max:F2}", EditorStyles.label,
                GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.EndHorizontal();
        }

        // Editable variants — used by the recipe inspector.
        private void DrawBlendShapeList(List<BlendShapeDto> list)
        {
            int removeIndex = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var bs = list[i];
                if (bs == null) continue;
                EditorGUILayout.BeginHorizontal();
                bs.Name = EditorGUILayout.TextField(bs.Name ?? "", GUILayout.MinWidth(80));
                bs.Min  = EditorGUILayout.FloatField(bs.Min, GUILayout.Width(50));
                EditorGUILayout.LabelField("–", GUILayout.Width(12));
                bs.Max  = EditorGUILayout.FloatField(bs.Max, GUILayout.Width(50));
                if (DrawRemoveButton()) removeIndex = i;
                EditorGUILayout.EndHorizontal();
            }
            if (removeIndex >= 0) list.RemoveAt(removeIndex);

            DrawAddButton("+ Add Blend Shape", () => list.Add(new BlendShapeDto { Name = "", Min = 0f, Max = 0f }));
        }

        private static void DrawEditableRange(string label, RangeDto range)
        {
            if (range == null) return;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(label);
            range.Min = EditorGUILayout.FloatField(range.Min, GUILayout.Width(60));
            EditorGUILayout.LabelField("–", GUILayout.Width(12));
            range.Max = EditorGUILayout.FloatField(range.Max, GUILayout.Width(60));
            EditorGUILayout.EndHorizontal();
        }

        // ── Add / remove helpers ──────────────────────────────────────────────

        // Call inside a BeginHorizontal block; returns true the frame the button is clicked.
        private static bool DrawRemoveButton() => GUILayout.Button("✕", GUILayout.Width(20));

        private static void DrawAddButton(string label, System.Action onAdd)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(label, GUILayout.Width(120)))
                onAdd();
            EditorGUILayout.EndHorizontal();
        }

        // ── Misc helpers ──────────────────────────────────────────────────────

        private static void ReadOnlyField(string label, string value)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(label);
            EditorGUILayout.SelectableLabel(value, EditorStyles.label,
                GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.EndHorizontal();
        }

        // ── Default fallback ──────────────────────────────────────────────────

        private void DrawDefaultTextAssetPreview()
        {
            var ta = (TextAsset)target;

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("Asset");
            if (GUILayout.Button("Open", EditorStyles.miniButton, GUILayout.Width(50)))
                AssetDatabase.OpenAsset(target);
            EditorGUILayout.EndHorizontal();

            using (new EditorGUI.DisabledScope(true))
            {
                string preview = ta.text.Length > 4096
                    ? ta.text.Substring(0, 4096) + "\n\n[truncated — open file to see full contents]"
                    : ta.text;
                EditorGUILayout.TextArea(preview, GUILayout.MaxHeight(320));
            }
        }
    }
}
