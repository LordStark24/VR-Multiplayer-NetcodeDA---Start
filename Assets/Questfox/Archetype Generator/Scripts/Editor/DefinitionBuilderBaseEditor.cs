using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using UnityEditor;
using UnityEngine;
using QFS.CharacterCompilation;
using static QFS.DefinitionBuilderBase;

namespace QFS
{
    [CustomEditor(typeof(DefinitionBuilderBase), true)]
    internal abstract class DefinitionBuilderBaseEditor : UnityEditor.Editor
    {
        protected DefinitionBuilderBase _builder;

        protected bool _showSlots;
        protected bool _showGlobals;
        protected bool _showExpressions;
        protected bool _showMocap;
        protected readonly Dictionary<Slots, bool> _slotFoldouts = new();
        protected readonly Dictionary<string, bool> _materialFoldouts = new();
        protected readonly Dictionary<string, bool> _channelFoldouts = new();
        protected bool _showSlotCuts;
        protected bool _showBodyExclusionList;
        protected bool _showMaterialFields;
        protected bool _showThumbnailFraming;
        private Texture2D _thumbnailPreview;
        private bool _previewDirty = true;
        private ThumbnailSettingsSO _thumbnailSettings;
        private ItemMaterialSetup _materialSetup;
            

        #region Unity Members
        protected virtual void OnEnable()
        {
            _builder = target as DefinitionBuilderBase;
            _previewDirty = true;
            _materialSetup = new ItemMaterialSetup(_builder);
        }

        protected virtual void OnDisable()
        {
            CleanupThumbnailPreview();
        }

        private void CleanupThumbnailPreview()
        {
            if (_thumbnailPreview != null)
            {
                DestroyImmediate(_thumbnailPreview);
                _thumbnailPreview = null;
            }
        }

        public override void OnInspectorGUI()
        {
            if (_builder == null) 
                return;

            if (_builder.CachedColorPresets == null || _builder.CachedColorPresets.Length == 0)
                _builder.CacheColorPresets();

            DrawSOFields();
            DrawRendererSlots();

            EditorGUILayout.Space();

            if (_builder.DefinitionSO == null) return;

            if (_materialSetup.Draw())
                _previewDirty = true;

            if (GUILayout.Button("Force Rescan", GUILayout.Height(40)))
            {
                ForceFullRescan();
            }

            DrawHeaderFields();

            DrawSlotsAndSpecificBlendShapes(_builder.DefinitionSO);        

            DrawBlendCategory("GLOBAL BLENDSHAPES", ref _showGlobals, _builder.DefinitionSO.GlobalBlendShapes, _builder.DefinitionSO);
            DrawBlendCategory("EXPRESSIONS", ref _showExpressions, _builder.DefinitionSO.ExpressionBlendShapes, _builder.DefinitionSO);
            DrawBlendCategory("MOCAP", ref _showMocap, _builder.DefinitionSO.MocapBlendShapes, _builder.DefinitionSO);
            
            DrawSlotsToCut(_builder.DefinitionSO);        
            DrawExcludeBodyFilterFields();
            DrawMaterialFields();
            DrawGeneratePrefabButton();
            DrawPrefabSyncBanner();
            DrawThumbnailFramingSection();
        }

        #endregion

        #region Helpers

        private void ForceFullRescan()
        {
            if (_builder == null || _builder.DefinitionSO == null)
                return;

            Undo.RecordObject(_builder, "Force Rescan");

            // Clear cached scan results
            _builder.LastMaskMapScanResults?.Clear();

            // Perform full rebuild
            _builder.ScanAndPopulate();

            _builder.ValuesChanged = true;

            EditorUtility.SetDirty(_builder);
            EditorUtility.SetDirty(_builder.DefinitionSO);

            // Refresh inspector immediately
            Repaint();

            Debug.Log("Definition Builder: Force Rescan complete.");
        }
        private void DrawMaterialFields()
        {
            DrawPaletteSource();
            _showMaterialFields = EditorGUILayout.Foldout(_showMaterialFields, "COLOUR CHANNELS", true);
            if (!_showMaterialFields) return;

            if (_builder.DefinitionSO == null || _builder.DefinitionSO.Slots == null)
            {
                EditorGUILayout.HelpBox("No slots or materials detected.", MessageType.Info);
                return;
            }
            

            foreach (var slot in _builder.DefinitionSO.Slots)
            {
                if (slot.SlotTints == null || slot.SlotTints.Count == 0)
                    continue;

                EditorGUI.indentLevel++;

                foreach (var tint in slot.SlotTints)
                {
                    string key = $"{slot.BodySlot}_{tint.SlotAnchorName}";
                    string label = $"{tint.SlotAnchorName} ({tint.MaterialName})";

                    if (!_materialFoldouts.ContainsKey(key))
                        _materialFoldouts[key] = false;

                    _materialFoldouts[key] = EditorGUILayout.Foldout(_materialFoldouts[key], label, true);
                    if (!_materialFoldouts[key])
                        continue;

                    EditorGUI.indentLevel++;
                                    
                    // Retrieve cached scan result (if any)                
                    TextureScanResult scanResult = null;
                    if (_builder.LastMaskMapScanResults != null &&
                        _builder.LastMaskMapScanResults.TryGetValue(tint.SlotAnchorName, out var matDict))
                    {
                        if (matDict != null &&
                            matDict.TryGetValue(tint.MaterialName, out var result))
                        {
                            scanResult = result;
                        }
                    }

                    DrawBaseColorPreset(tint, _builder.DefinitionSO);

                    if(tint.RUsed) DrawChannelWithPreview("RED CHANNEL", tint.RUsed, ref tint.RUIName, tint.RColorPreset, scanResult?.RedPreview, _builder.DefinitionSO, tint, DefinitionBuilderBase.ChannelEnum.R);
                    if(tint.GUsed) DrawChannelWithPreview("GREEN CHANNEL", tint.GUsed, ref tint.GUIName, tint.GColorPreset, scanResult?.GreenPreview, _builder.DefinitionSO, tint, DefinitionBuilderBase.ChannelEnum.G);
                    if(tint.BUsed) DrawChannelWithPreview("BLUE CHANNEL", tint.BUsed, ref tint.BUIName, tint.BColorPreset, scanResult?.BluePreview, _builder.DefinitionSO, tint, DefinitionBuilderBase.ChannelEnum.B);

                    EditorGUI.indentLevel--;
                }

                EditorGUI.indentLevel--;
            }
        }
        private void DrawBaseColorPreset(SlotTint tint, DefinitionBaseSO so)
        {
            string key = $"{tint.SlotAnchorName}_{tint.MaterialName}_BaseColor";
            if (!_channelFoldouts.ContainsKey(key))
                _channelFoldouts[key] = false;

            _channelFoldouts[key] = EditorGUILayout.Foldout(_channelFoldouts[key], "BASE COLOR", true);

            if (!_channelFoldouts[key]) return;

            if (tint.BaseColorPreset == null)
            {
                EditorGUILayout.LabelField("(Not Used)", EditorStyles.miniLabel);
                return;
            }

            string newName = EditorGUILayout.TextField("UI Name", tint.BaseUIName);
            if (newName != tint.BaseUIName)
            {
                Undo.RecordObject(so, "Change Base UI Name");
                tint.BaseUIName = newName;
                EditorUtility.SetDirty(so);
            }

            ColorCategory newBaseCategory = (ColorCategory)EditorGUILayout.EnumPopup("Color Category", tint.BaseCategory);
            if (newBaseCategory != tint.BaseCategory)
            {
                Undo.RecordObject(so, "Change Base Color Category");
                tint.BaseCategory = newBaseCategory;
                EditorUtility.SetDirty(so);
            }

            // Show color preset popup
            if (_builder.CachedColorPresets != null && _builder.CachedColorPresets.Length > 0)
            {
                int currentIndex = System.Array.IndexOf(_builder.CachedColorPresets, tint.BaseColorPreset);
                string[] presetNames = _builder.CachedColorPresets.Select(p => p.name).ToArray();
                int selectedIndex = EditorGUILayout.Popup("Color Preset", currentIndex, presetNames);

                if (selectedIndex != currentIndex)
                {

                    Undo.RecordObject(so, "Change Base Color Preset");
                    tint.BaseColorPreset = _builder.CachedColorPresets[selectedIndex];
                    ApplyBaseColorPresetToMaterial(tint);
                    EditorUtility.SetDirty(so);
                }
            }

            EditorGUILayout.Space(6);
        }
        private void DrawChannelWithPreview(string label, bool used, ref string uiName, ColorPresetSO colorPresetSO, Texture2D previewTexture, DefinitionBaseSO so, SlotTint tint, ChannelEnum channel)
        {
            string key = $"{tint.SlotAnchorName}_{tint.MaterialName}_{label}";
            if (!_channelFoldouts.ContainsKey(key))
                _channelFoldouts[key] = false;

            _channelFoldouts[key] = EditorGUILayout.Foldout(_channelFoldouts[key], label, true);

            if (!_channelFoldouts[key])
            {
                if (!used)
                    EditorGUILayout.LabelField("(Not Used)", EditorStyles.miniLabel);
                return;
            }

            if (!used)
            {
                EditorGUILayout.LabelField("(Not Used)", EditorStyles.miniLabel);
                return;
            }

            //EditorGUILayout.LabelField(label, EditorStyles.boldLabel);

            // show preview
            if (previewTexture != null)
            {
                float previewSize = 90f;

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.Label(previewTexture, GUILayout.Width(previewSize), GUILayout.Height(previewSize));
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(4);
            }

            // UI Name
            string newName = EditorGUILayout.TextField("UI Name", uiName);
            if (newName != uiName)
            {
                Undo.RecordObject(so, "Change Tint UI Name");
                uiName = newName;
                EditorUtility.SetDirty(so);
            }

            // Color category for this channel
            ColorCategory currentCategory = channel switch
            {
                ChannelEnum.R => tint.RCategory,
                ChannelEnum.G => tint.GCategory,
                ChannelEnum.B => tint.BCategory,
                _ => ColorCategory.Clothing
            };
            ColorCategory newCategory = (ColorCategory)EditorGUILayout.EnumPopup("Color Category", currentCategory);
            if (newCategory != currentCategory)
            {
                Undo.RecordObject(so, "Change Channel Color Category");
                switch (channel)
                {
                    case ChannelEnum.R: tint.RCategory = newCategory; break;
                    case ChannelEnum.G: tint.GCategory = newCategory; break;
                    case ChannelEnum.B: tint.BCategory = newCategory; break;
                }
                EditorUtility.SetDirty(so);
            }

            // Color preset
            if (_builder.CachedColorPresets != null && _builder.CachedColorPresets.Length > 0)
            {
                int currentIndex = System.Array.IndexOf(_builder.CachedColorPresets, colorPresetSO);
                string[] presetNames = _builder.CachedColorPresets.Select(p => p.name).ToArray();
                int selectedIndex = EditorGUILayout.Popup("Color Preset", currentIndex, presetNames);

                if (selectedIndex != currentIndex)
                {
                    Undo.RecordObject(so, "Change Color Preset");
                    colorPresetSO = _builder.CachedColorPresets[selectedIndex];

                    switch (channel)
                    {
                        case ChannelEnum.R: tint.RColorPreset = colorPresetSO; break;
                        case ChannelEnum.G: tint.GColorPreset = colorPresetSO; break;
                        case ChannelEnum.B: tint.BColorPreset = colorPresetSO; break;
                    }

                    ApplyColorPresetToMaterial(tint, channel);
                    EditorUtility.SetDirty(so);
                }
            }

            EditorGUILayout.Space(6);
        }
        protected void DrawPrefabSyncBanner()
        {
            if (!_builder.ValuesChanged || _builder.DefinitionSO == null || _builder.DefinitionSO.PrefabTemplate == null)
                return;

            EditorGUILayout.HelpBox(
                "Click Update Item to save the current item setup.",
                MessageType.Info);

          
        }
        protected virtual void DrawGeneratePrefabButton()
        {            
            bool canGenerate = !string.IsNullOrEmpty(_builder.DefinitionSO.UIName);
            EditorGUI.BeginDisabledGroup(!canGenerate);

            if (GUILayout.Button(_builder.DefinitionSO.PrefabTemplate == null ? "Build Item" : "Update Item", GUILayout.Height(40)))
            {
                GenerateTemplatePrefab();
            }

            EditorGUI.EndDisabledGroup();
        }
        protected virtual void DrawSOFields()
        {
            EditorGUILayout.BeginHorizontal();
            DefinitionBaseSO newSO = (DefinitionBaseSO)EditorGUILayout.ObjectField(
                "Item Definition",
                _builder.DefinitionSO,
                DefinitionType,
                false
            );
            if (GUILayout.Button("Create New…", GUILayout.Width(100)))
            {
                string path = EditorUtility.SaveFilePanelInProject("Create Item Definition", _builder.gameObject.name, "asset", "Choose the item's folder.");
                if (!string.IsNullOrEmpty(path))
                    newSO = CreateDefinition(path);
            }
            EditorGUILayout.EndHorizontal();

            if (newSO != _builder.DefinitionSO)
            {
                Undo.RecordObject(_builder, "Assign relevant SO");
                _builder.DefinitionSO = newSO;
                _builder.ValuesChanged = true;
                if (newSO != null)
                {
                    newSO.ModelType = _builder.DefinitionModelType;
                    ApplyEditorDefaults(newSO);
                    _builder.ScanAndPopulate();
                }

                EditorUtility.SetDirty(_builder);
            }

            if (_builder.DefinitionSO == null)
            {
                EditorGUILayout.HelpBox("Create an Item Definition, or select an existing one.", MessageType.Info);
                return;
            }
        }
        private Type DefinitionType => _builder.DefinitionModelType switch
        {
            DefinitionModelType.Body => typeof(BodyDefinitionSO),
            DefinitionModelType.Hair => typeof(HairDefinitionSO),
            DefinitionModelType.Top => typeof(TopDefinitionSO),
            DefinitionModelType.Bottom => typeof(BottomDefinitionSO),
            DefinitionModelType.Top_Bottom => typeof(TopBottomDefinitionSO),
            DefinitionModelType.Hands => typeof(HandsDefinitionSO),
            DefinitionModelType.Feet => typeof(FeetDefinitionSO),
            DefinitionModelType.Accessory => typeof(AccessoryDefinitionSO),
            _ => throw new InvalidOperationException("This builder has no definition type.")
        };

        internal DefinitionBaseSO CreateDefinition(string path)
        {
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            var definition = (DefinitionBaseSO)ScriptableObject.CreateInstance(DefinitionType);
            definition.UIName = System.IO.Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(definition, path);
            Undo.RegisterCreatedObjectUndo(definition, "Create Item Definition");
            definition.Id = "item_" + AssetDatabase.AssetPathToGUID(path);
            EditorUtility.SetDirty(definition);
            return definition;
        }

        private void DrawRendererSlots()
        {
            EditorGUILayout.LabelField("RENDERER SLOTS", EditorStyles.boldLabel);
            foreach (var renderer in _builder.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var binding = _builder.RendererSlots.FirstOrDefault(value => value.Renderer == renderer);
                Slots current = binding?.Slot ?? Slots.None;
                string[] names = Enum.GetNames(typeof(Slots));
                names[0] = "Auto (name)";
                Slots selected = (Slots)EditorGUILayout.Popup(renderer.name, (int)current, names);
                if (selected == current) continue;
                Undo.RecordObject(_builder, "Change Renderer Slot");
                if (binding == null)
                {
                    binding = new RendererSlotOverride { Renderer = renderer };
                    _builder.RendererSlots.Add(binding);
                }
                binding.Slot = selected;
                if (_builder.DefinitionSO != null)
                {
                    Undo.RecordObject(_builder.DefinitionSO, "Update Renderer Slots");
                    _builder.ScanAndPopulate();
                    EditorUtility.SetDirty(_builder.DefinitionSO);
                }
                _builder.ValuesChanged = true;
                _previewDirty = true;
                EditorUtility.SetDirty(_builder);
            }
        }
        protected virtual void DrawHeaderFields()
        {
            EditorGUILayout.LabelField("BASE DEFINITION DATA", EditorStyles.boldLabel);

            if (_builder.DefinitionSO != null)
            {
                // Set default UIName if empty
                if (string.IsNullOrEmpty(_builder.DefinitionSO.UIName))
                {
                    _builder.DefinitionSO.UIName = _builder.DefinitionSO.name;
                    EditorUtility.SetDirty(_builder.DefinitionSO);
                }

                // UI Name
                string newUIName = EditorGUILayout.TextField("UI Name", _builder.DefinitionSO.UIName);
                if (newUIName != _builder.DefinitionSO.UIName)
                {
                    Undo.RecordObject(_builder.DefinitionSO, "Edit UI Name");
                    _builder.DefinitionSO.UIName = newUIName;                
                    EditorUtility.SetDirty(_builder.DefinitionSO);
                }

                //Exposed in Generator
                bool currentlyExposed = _builder.DefinitionSO.ExposeInGenerator;
                bool newValue = EditorGUILayout.Toggle("Expose in Generator", currentlyExposed);

                if (newValue != currentlyExposed)
                {
                    Undo.RecordObject(_builder.DefinitionSO, "Modify Generator Exposure");                

                    _builder.DefinitionSO.ExposeInGenerator = newValue;

                    EditorUtility.SetDirty(_builder.DefinitionSO);
                }

                // Model Type (Do not show in editor, just set on SO)
                _builder.DefinitionSO.ModelType = _builder.DefinitionModelType;

                EditorUtility.SetDirty(_builder.DefinitionSO);

                EditorGUILayout.Space();
            }

        }

        private void DrawPaletteSource()
        {
            var tint = _builder.DefinitionSO.ReferenceTintSlot;
            if (tint == null) return;
            bool itemSpecific = tint.BaseCategory == ColorCategory.None;
            bool useItemSpecific = EditorGUILayout.Popup("Palette Source", itemSpecific ? 1 : 0,
                new[] { "Shared palettes", "Item-specific palettes" }) == 1;
            if (useItemSpecific != itemSpecific)
                SetItemSpecificPalettes(useItemSpecific);
            if (GUILayout.Button("Edit Item Palettes"))
                ColorPaletteLibraryWindow.OpenFor(_builder.DefinitionSO);
        }
        internal void SetItemSpecificPalettes(bool itemSpecific)
        {
            Undo.RecordObject(_builder.DefinitionSO, "Change Palette Source");
            _builder.DefinitionSO.ReferenceTintSlot.SetItemSpecificPalettes(itemSpecific);
            EditorUtility.SetDirty(_builder.DefinitionSO);
        }
        protected virtual void DrawSlotsAndSpecificBlendShapes(DefinitionBaseSO so)
        {
            if (so.Slots == null || so.Slots.Length == 0) return;

            _showSlots = EditorGUILayout.Foldout(_showSlots, $"SLOTS & BLENDSHAPES ({so.Slots.Length})", true);
            if (!_showSlots) return;

            EditorGUI.indentLevel++;

            for (int i = 0; i < so.Slots.Length; i++)
            {
                BodySlotItem slot = so.Slots[i];

                if (!_slotFoldouts.ContainsKey(slot.BodySlot))
                    _slotFoldouts[slot.BodySlot] = false;

                int blendCount = slot.SlotBlendShapes?.Length ?? 0;
                int anchorCount = slot.SlotAnchorNames?.Count ?? 0;

                string foldoutLabel = $"{slot.BodySlot}";
                if (anchorCount > 1)
                    foldoutLabel += $" ({anchorCount} anchors)";
                foldoutLabel += $" ({blendCount} blends)";

                _slotFoldouts[slot.BodySlot] = EditorGUILayout.Foldout(_slotFoldouts[slot.BodySlot], foldoutLabel, true);
                if (!_slotFoldouts[slot.BodySlot]) continue;

                EditorGUI.indentLevel++;

                // Show all anchor names
                if (slot.SlotAnchorNames != null && slot.SlotAnchorNames.Count > 0)
                {
                    EditorGUILayout.LabelField("Anchor Names:", string.Join(", ", slot.SlotAnchorNames));
                }          


                // Show blend shapes
                if (blendCount > 0)
                {
                    EditorGUILayout.LabelField($"Blend Shapes ({blendCount})", EditorStyles.boldLabel);

                    for (int b = 0; b < blendCount; b++)
                    {
                        var blend = slot.SlotBlendShapes[b];
                        DrawSingleBlendShape(blend, so);
                    }

                }           

                EditorGUI.indentLevel--;
            }

            EditorGUI.indentLevel--;
        }  
        protected virtual void DrawBlendCategory(string title,ref bool foldout, SlotBlendShape[] blends,DefinitionBaseSO so)
        {
            if (blends == null || blends.Length == 0) return;

            foldout = EditorGUILayout.Foldout(foldout, $"{title} ({blends.Length})", true);
            if (!foldout) return;

            EditorGUI.indentLevel++;

            for (int i = 0; i < blends.Length; i++)
            {
                DrawSingleBlendShape(blends[i], so);
            }

            EditorGUI.indentLevel--;
        }
        protected virtual void GenerateTemplatePrefab()
        {
    #if UNITY_EDITOR
            
            string soPath = AssetDatabase.GetAssetPath(_builder.DefinitionSO);      
            string folder = System.IO.Path.GetDirectoryName(soPath);
            if (!AssetDatabase.IsValidFolder(folder))
            {
                Debug.LogError($"Cannot generate prefab: folder '{folder}' does not exist.");
                return;
            }

            string prefabName = _builder.DefinitionSO.name + "_template.prefab";
            string prefabPath = System.IO.Path.Combine(folder, prefabName).Replace("\\", "/");

            if (System.IO.File.Exists(prefabPath) && AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != _builder.DefinitionSO.PrefabTemplate)
            {
                if (!EditorUtility.DisplayDialog("Overwrite Prefab?",
                    $"Prefab {prefabName} already exists. Overwrite?", "Yes", "No"))
                    return;
            }

            // Instantiate a copy of the builder's GameObject
            GameObject instance = Instantiate(_builder.gameObject);
            instance.name = _builder.DefinitionSO.UIName;

            //zero out transform
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            // Remove builder component so prefab is clean
            var builderComp = instance.GetComponent<DefinitionBuilderBase>();
            if (builderComp != null)
                DestroyImmediate(builderComp);

            //if there is a color builder also remove it
            var colorBuilder = instance.GetComponent<ColorPresetBuilder>();
            if (colorBuilder != null)
                DestroyImmediate(colorBuilder);

            //note, leave the rig builder on the prefab as it will be used elsewhere

            // Save prefab to disk
            GameObject prefabAsset = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            DestroyImmediate(instance);

            if (prefabAsset == null)
            {
                Debug.LogError("Failed to save prefab.");
                return;
            }

            // Assign prefab reference to SO
            if (_builder.DefinitionSO is DefinitionBaseSO defso)
            {
                Undo.RecordObject(defso, "Assign Template Prefab");
                defso.PrefabTemplate = prefabAsset;
                EditorUtility.SetDirty(defso);

                // Force asset database to save changes
                AssetDatabase.SaveAssets();

                Debug.Log($"Template prefab assigned to SO: {prefabAsset.name}");

                if (defso is not BodyDefinitionSO)
                {
                    CharacterCatalogCompiler.CompileOnly();
                    ThumbnailGenerator.GenerateThumbnail(defso);
                }
            }

            AssetDatabase.Refresh();
            _builder.ValuesChanged = false;
            _previewDirty = true;
    #endif
        }
        protected virtual void DrawExcludeBodyFilterFields()
        {
    #if UNITY_EDITOR

            if (_builder.DefinitionSO == null)
                return;

            _showBodyExclusionList = EditorGUILayout.Foldout(_showBodyExclusionList, "BODY EXCLUSION LIST", true);
            if (!_showBodyExclusionList) return;        

            EditorGUI.indentLevel++;

            // Load all BodyDefinitionSO assets
            string[] guids = AssetDatabase.FindAssets("t:BodyDefinitionSO");

            List<BodyDefinitionSO> allBodies = new();

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                BodyDefinitionSO body = AssetDatabase.LoadAssetAtPath<BodyDefinitionSO>(path);

                if (body != null)
                    allBodies.Add(body);
            }

            // Sort for stable UI
            allBodies.Sort((a, b) => string.Compare(a.UIName, b.UIName, StringComparison.Ordinal));

            var excludedList = new List<BodyDefinitionSO>(_builder.DefinitionSO.ExcludeFromBody);

            foreach (var body in allBodies)
            {
                if (body == null) continue;

                bool currentlyExcluded = excludedList.Contains(body);

                bool newValue = EditorGUILayout.ToggleLeft(body.UIName, currentlyExcluded);

                if (newValue != currentlyExcluded)
                {
                    Undo.RecordObject(_builder.DefinitionSO, "Modify Body Exclusion");

                    if (newValue)
                        excludedList.Add(body);
                    else
                        excludedList.Remove(body);

                    _builder.DefinitionSO.ExcludeFromBody = excludedList.ToArray();

                    EditorUtility.SetDirty(_builder.DefinitionSO);
                }
            }

            EditorGUI.indentLevel--;

    #endif
        }
        protected virtual void DrawSingleBlendShape(SlotBlendShape blend, DefinitionBaseSO so)
        {
            EditorGUILayout.BeginVertical("box");

            //Slider
            float val = EditorGUILayout.Slider(blend.BlendShapeName, blend.Value, 0, 100);
            if (!Mathf.Approximately(val, blend.Value))
            {
                Undo.RecordObject(so, "Blend Change");
                blend.Value = val;
                _builder.ApplyAllBlendshapes();
                _builder.ValuesChanged = true;
                EditorUtility.SetDirty(so);
            }

            //Expose Toggle
            bool expose = EditorGUILayout.Toggle("Expose In UI", blend.Expose);
            if (expose != blend.Expose)
            {
                Undo.RecordObject(so, "Expose BlendShape");            
                blend.Expose = expose;

                if (blend.Expose && string.IsNullOrEmpty(blend.UIName))
                {
                    blend.UIName = FormatSystemName(blend.BlendShapeName);
                }

                EditorUtility.SetDirty(so);
            }

            //UI Name
            if (blend.Expose)
            {
                EditorGUI.indentLevel++;

                string uiName = EditorGUILayout.TextField("UI Name", blend.UIName);
                if (uiName != blend.UIName)
                {
                    Undo.RecordObject(so, "Change UI Name");
                    blend.UIName = uiName;
                    EditorUtility.SetDirty(so);
                }

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(2);
        }
        protected void DrawSlotsToCut(DefinitionBaseSO so)
        {
            if (so is BodyDefinitionSO) return;

            _showSlotCuts = EditorGUILayout.Foldout(_showSlotCuts, "BODY SLOTS TO CUT", true);
            if (!_showSlotCuts) return;      
            
            EditorGUI.indentLevel++;

            // Make a mutable copy of the current selection
            List<Slots> currentList = new List<Slots>(so.SlotsToCut ?? Array.Empty<Slots>());

            foreach (Slots s in Enum.GetValues(typeof(Slots)))
            {
                if (s == Slots.None || s== Slots.Top_Bottom)
                    continue;

                bool currentlySelected = currentList.Contains(s);
                bool newValue = EditorGUILayout.ToggleLeft(s.ToString(), currentlySelected);

                if (newValue != currentlySelected)
                {
                    Undo.RecordObject(so, "Modify Slots To Cut");

                    if (newValue)
                        currentList.Add(s);
                    else
                        currentList.Remove(s);

                    so.SlotsToCut = currentList.ToArray();
                                    
                    EditorUtility.SetDirty(so);
                }
            }

            EditorGUI.indentLevel--;
        }
        protected virtual string FormatSystemName(string systemName)
        {
            if (string.IsNullOrWhiteSpace(systemName))
                return string.Empty;

            string result = systemName;
                    
            string[] knownPrefixes = { "BC_", "FC_", "EX_" };

            foreach (var prefix in knownPrefixes)
            {
                if (result.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    result = result.Substring(prefix.Length);
                    break;
                }
            }
            
            result = result.Replace("_", " ");               
            result = result.Trim();        

            return result;
        }
        protected virtual void ApplyEditorDefaults(DefinitionBaseSO so)
        {      
                    
            List<Slots> current = new List<Slots>(
                so.SlotsToCut ?? Array.Empty<Slots>());

            void AddIfMissing(Slots slot)
            {
                if (!current.Contains(slot))
                    current.Add(slot);
            }

            if (so is TopDefinitionSO)
            {
                AddIfMissing(Slots.Top);
            }
            else if (so is BottomDefinitionSO)
            {
                AddIfMissing(Slots.Bottom);
            }
            else if (so is FeetDefinitionSO)
            {
                AddIfMissing(Slots.Feet);
            }
            else if (so is HandsDefinitionSO)
            {
                AddIfMissing(Slots.Hands);
            }
            else if (so is TopBottomDefinitionSO)
            {
                AddIfMissing(Slots.Top);
                AddIfMissing(Slots.Bottom);
            }

            so.SlotsToCut = current.ToArray();

            if (so.Thumbnail.OrthoSize <= 0f)
                ApplyThumbnailCategoryDefaults(so);

            EditorUtility.SetDirty(so);
        }
        private void ApplyThumbnailCategoryDefaults(DefinitionBaseSO so)
        {
            if (_thumbnailSettings == null)
                _thumbnailSettings = ThumbnailGenerator.FindSettings();

            if (_thumbnailSettings == null)
            {
                Debug.LogWarning("No ThumbnailSettingsSO found. Create one via Assets > Create > QFS > Characters Pack > Thumbnail Settings.");
                return;
            }

            var defaults = _thumbnailSettings.GetDefaults(so);
            so.Thumbnail.CenterX = defaults.CenterX;
            so.Thumbnail.CenterY = defaults.CenterY;
            so.Thumbnail.OrthoSize = defaults.OrthoSize;
            so.Thumbnail.YRotation = defaults.YRotation;
            so.Thumbnail.XRotation = defaults.XRotation;
            so.Thumbnail.ZRotation = defaults.ZRotation;
        }
        protected virtual void DrawThumbnailFramingSection()
        {
            if (_builder.DefinitionSO is BodyDefinitionSO) return;

            _showThumbnailFraming = EditorGUILayout.Foldout(_showThumbnailFraming, "THUMBNAIL FRAMING", true);
            if (!_showThumbnailFraming) return;

            EditorGUI.indentLevel++;

            var so = _builder.DefinitionSO;

            if (so.Thumbnail.OrthoSize <= 0f)
            {
                Undo.RecordObject(so, "Initialize Thumbnail Framing");
                so.ModelType = _builder.DefinitionModelType;
                ApplyThumbnailCategoryDefaults(so);
                _previewDirty = true;
                EditorUtility.SetDirty(so);
            }

            var newCenterX = EditorGUILayout.Slider("Center X", so.Thumbnail.CenterX, -1f, 1f);
            if (!Mathf.Approximately(newCenterX, so.Thumbnail.CenterX))
            {
                Undo.RecordObject(so, "Change Thumbnail Center X");
                so.Thumbnail.CenterX = newCenterX;
                _previewDirty = true;
                EditorUtility.SetDirty(so);
            }

            var newCenterY = EditorGUILayout.Slider("Center Y", so.Thumbnail.CenterY, 0f, 2f);
            if (!Mathf.Approximately(newCenterY, so.Thumbnail.CenterY))
            {
                Undo.RecordObject(so, "Change Thumbnail Center Y");
                so.Thumbnail.CenterY = newCenterY;
                _previewDirty = true;
                EditorUtility.SetDirty(so);
            }

            var newOrthoSize = EditorGUILayout.Slider("Ortho Size", so.Thumbnail.OrthoSize, 0.05f, 1.5f);
            if (!Mathf.Approximately(newOrthoSize, so.Thumbnail.OrthoSize))
            {
                Undo.RecordObject(so, "Change Thumbnail Ortho Size");
                so.Thumbnail.OrthoSize = newOrthoSize;
                _previewDirty = true;
                EditorUtility.SetDirty(so);
            }

            var newYRotation = EditorGUILayout.Slider("Y Rotation", so.Thumbnail.YRotation, -180f, 180f);
            if (!Mathf.Approximately(newYRotation, so.Thumbnail.YRotation))
            {
                Undo.RecordObject(so, "Change Thumbnail Y Rotation");
                so.Thumbnail.YRotation = newYRotation;
                _previewDirty = true;
                EditorUtility.SetDirty(so);
            }

            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset to Category Default"))
            {
                Undo.RecordObject(so, "Reset Thumbnail Framing");
                ApplyThumbnailCategoryDefaults(so);
                _previewDirty = true;
                EditorUtility.SetDirty(so);
            }
            if (GUILayout.Button("Refresh Preview"))
            {
                _previewDirty = true;
            }
            EditorGUILayout.EndHorizontal();

            using (new EditorGUI.DisabledScope(_builder.ValuesChanged))
            {
                if (so.PrefabTemplate != null && GUILayout.Button("Save Thumbnail", GUILayout.Height(30)))
                {
                    ThumbnailGenerator.GenerateThumbnail(so);
                    _previewDirty = true;
                }
            }

            EditorGUILayout.Space(4);

            if (_previewDirty && so.Thumbnail.OrthoSize > 0f && so.PrefabTemplate != null && !_builder.ValuesChanged)
            {
                RenderThumbnailPreview();
                _previewDirty = false;
            }

            if (_thumbnailPreview != null)
            {
                var previewSize = 200f;
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                var rect = GUILayoutUtility.GetRect(previewSize, previewSize, GUILayout.Width(previewSize), GUILayout.Height(previewSize));
                EditorGUI.DrawPreviewTexture(rect, _thumbnailPreview);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }

            EditorGUI.indentLevel--;
        }

        private void RenderThumbnailPreview()
        {
            CleanupThumbnailPreview();
            var so = _builder.DefinitionSO;
            _thumbnailPreview = ThumbnailGenerator.RenderThumbnail(so);
        }

        protected virtual void ApplyColorPresetToMaterial(SlotTint tint, DefinitionBuilderBase.ChannelEnum channel)
        {
            if (_builder == null || _builder.LastMaskMapScanResults == null)
                return;

            // Look up the material from the last scan cache
            if (!_builder.LastMaskMapScanResults.TryGetValue(tint.SlotAnchorName, out var matDict))
                return;

            if (!matDict.TryGetValue(tint.MaterialName, out var scanResult))
                return;

            // Try to get the Renderer from the scene
            SkinnedMeshRenderer renderer = null;
            foreach (var r in _builder.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMaterial != null && r.sharedMaterial.name == tint.MaterialName && r.gameObject.name == tint.SlotAnchorName)
                {
                    renderer = r;
                    break;
                }
            }

            if (renderer == null) return;

            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb);

            Material mat = renderer.sharedMaterial;
            if (mat == null) return;

            // Map channel to shader property names
            string colorProp = null;
            string metallicProp = null;
            string smoothnessProp = null;
            float metallicValue = 0f;
            float smoothnessValue = 0f;
            Color colorValue = Color.white;

            switch (channel)
            {
                case DefinitionBuilderBase.ChannelEnum.R:
                    colorProp = "_L1Tint";
                    metallicProp = "_L1Metallic";
                    smoothnessProp = "_L1Smoothness";
                    if (tint.RColorPreset != null)
                    {
                        colorValue = tint.RColorPreset.Color;
                        metallicValue = tint.RColorPreset.Metalic;
                        smoothnessValue = tint.RColorPreset.Smoothness;
                    }

                    break;

                case DefinitionBuilderBase.ChannelEnum.G:
                    colorProp = "_L2Tint";
                    metallicProp = "_L2Metallic";
                    smoothnessProp = "_L2Smoothness";
                    if (tint.GColorPreset != null)
                    {
                        colorValue = tint.GColorPreset.Color;
                        metallicValue = tint.GColorPreset.Metalic;
                        smoothnessValue = tint.GColorPreset.Smoothness;
                    }
            
                    break;

                case DefinitionBuilderBase.ChannelEnum.B:
                    colorProp = "_L3Tint";
                    metallicProp = "_L3Metallic";
                    smoothnessProp = "_L3Smoothness";
                    if (tint.BColorPreset != null)
                    {
                        colorValue = tint.BColorPreset.Color;
                        metallicValue = tint.BColorPreset.Metalic;
                        smoothnessValue = tint.BColorPreset.Smoothness;
                    }
                    break;
            }

            // Base tint
            if (tint.BaseColorPreset != null)
            {
                mpb.SetColor("_BaseTint", tint.BaseColorPreset.Color);
            }

            // Set channel values
            if (colorProp != null) mpb.SetColor(colorProp, colorValue);
            if (metallicProp != null) mpb.SetFloat(metallicProp, metallicValue);
            if (smoothnessProp != null) mpb.SetFloat(smoothnessProp, smoothnessValue);

            _builder.ValuesChanged = true;

            // Apply the changes to this renderer only
            renderer.SetPropertyBlock(mpb);

            EditorUtility.SetDirty(mat);
        }
        protected virtual void ApplyBaseColorPresetToMaterial(SlotTint tint)
        {   

            var renderer = _builder.FindRenderer(tint.SlotAnchorName);
            if (renderer == null) return;

            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb);

            Material mat = renderer.sharedMaterial;
            if (mat == null) return;

            if (tint.BaseColorPreset != null)
            {
                mpb.SetColor("_BaseTint", tint.BaseColorPreset.Color);
                mpb.SetFloat("_BaseMetallic", tint.BaseColorPreset.Metalic);
                mpb.SetFloat("_BaseSmoothness", tint.BaseColorPreset.Smoothness);
            }

            _builder.ValuesChanged = true;

            // Apply the changes to this renderer only
            renderer.SetPropertyBlock(mpb);

            EditorUtility.SetDirty(mat);
        }

        #endregion
    }
}
