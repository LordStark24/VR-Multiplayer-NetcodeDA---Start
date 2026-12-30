using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

namespace QFS
{
    [CustomEditor(typeof(ColorPresetBuilder))]
    internal class ColorPresetBuilderEditor : UnityEditor.Editor
    {
        private ColorPresetBuilder _builder;

        private Dictionary<string, bool> _foldouts = new();

        void OnEnable()
        {
            _builder = (ColorPresetBuilder)target;

            // Try to restore preset if PreviewModel and SelectedSlot exist
            //it might work with the builder definition so, so check if one is somewhere added and preset it
            var possibleBuilderDef = _builder.GetComponent<DefinitionBuilderBase>();
            if(possibleBuilderDef != null && possibleBuilderDef.DefinitionSO != null)
            {
                _builder.PreviewModel = possibleBuilderDef.DefinitionSO;
                _builder.ExistingModelUsed = true;
                _builder.PreviewInstance = _builder.gameObject;
            }
                

            if (_builder.PreviewModel != null)
            {
                foreach (var slot in _builder.PreviewModel.Slots)
                {
                    if (slot.SlotTints == null || slot.SlotTints.Count == 0) continue;

                    var tint = slot.SlotTints[0];

                    switch (_builder.SelectedChannel)
                    {
                        case ColorPresetInfo.PaintChannelEnum.Base:
                            _builder.CurrentPreset = tint.BaseColorPreset;
                            break;
                        case ColorPresetInfo.PaintChannelEnum.R:
                            _builder.CurrentPreset = tint.RColorPreset;
                            break;
                        case ColorPresetInfo.PaintChannelEnum.G:
                            _builder.CurrentPreset = tint.GColorPreset;
                            break;
                        case ColorPresetInfo.PaintChannelEnum.B:
                            _builder.CurrentPreset = tint.BColorPreset;
                            break;
                    }

                    _builder.UpdateBuilderFieldsFromPreset(slot, tint, _builder.SelectedChannel);
                    break;
                }
            }
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawPreviewModelPicker();

            if (_builder.PreviewModel != null)
            {
                DrawSlotSections();
            }

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawPreviewModelPicker()
        {            
            EditorGUI.BeginChangeCheck();
            if (!_builder.ExistingModelUsed)
            {
                _builder.PreviewModel =
                    (DefinitionBaseSO)EditorGUILayout.ObjectField(
                        "Preview Model",
                        _builder.PreviewModel,
                        typeof(DefinitionBaseSO),
                        false);
            }


            if (EditorGUI.EndChangeCheck())
            {
                if (_builder.PreviewModel != null)
                {
                    if(!_builder.ExistingModelUsed)
                        _builder.CreatePreview();

                    // Populate builder fields from first available slot/channel
                    foreach (var slot in _builder.PreviewModel.Slots)
                    {
                        if (slot.SlotTints == null || slot.SlotTints.Count == 0)
                            continue;

                        var tint = slot.SlotTints[0];

                        // Check for Base first, then R/G/B in order
                        if (tint.BaseColorPreset != null)
                            _builder.UpdateBuilderFieldsFromPreset(slot, tint, ColorPresetInfo.PaintChannelEnum.Base);
                        else if (tint.RUsed && tint.RColorPreset != null)
                            _builder.UpdateBuilderFieldsFromPreset(slot, tint, ColorPresetInfo.PaintChannelEnum.R);
                        else if (tint.GUsed && tint.GColorPreset != null)
                            _builder.UpdateBuilderFieldsFromPreset(slot, tint, ColorPresetInfo.PaintChannelEnum.G);
                        else if (tint.BUsed && tint.BColorPreset != null)
                            _builder.UpdateBuilderFieldsFromPreset(slot, tint, ColorPresetInfo.PaintChannelEnum.B);

                        break; // only do first slot for now
                    }
                }


            }
        }

        private void DrawSlotSections()
        {
            foreach (var slot in _builder.PreviewModel.Slots)
            {
                if (slot.SlotTints == null || slot.SlotTints.Count == 0)
                    continue;

                var tint = slot.SlotTints[0];

                string key = slot.BodySlot.ToString();

                if (!_foldouts.ContainsKey(key))
                    _foldouts[key] = true;

                _foldouts[key] = EditorGUILayout.Foldout(
                    _foldouts[key],
                    $"{slot.BodySlot} Coloring Target",
                    true);

                if (!_foldouts[key])
                    continue;

                EditorGUI.indentLevel++;

                DrawChannel(slot, tint, ColorPresetInfo.PaintChannelEnum.Base, tint.BaseUIName);

                if (tint.RUsed)
                    DrawChannel(slot, tint, ColorPresetInfo.PaintChannelEnum.R, tint.RUIName);

                if (tint.GUsed)
                    DrawChannel(slot, tint, ColorPresetInfo.PaintChannelEnum.G, tint.GUIName);

                if (tint.BUsed)
                    DrawChannel(slot, tint, ColorPresetInfo.PaintChannelEnum.B, tint.BUIName);

                EditorGUI.indentLevel--;
            }
        }

        private void DrawChannel(BodySlotItem slot, SlotTint tint, ColorPresetInfo.PaintChannelEnum channel, string uiName)
        {
            string foldKey = $"{slot.BodySlot}_{channel}";

            if (!_foldouts.ContainsKey(foldKey))
                _foldouts[foldKey] = true;

            _foldouts[foldKey] =
                EditorGUILayout.Foldout(_foldouts[foldKey], uiName, true);

            if (!_foldouts[foldKey])
                return;

            EditorGUI.indentLevel++;

            DrawPresetPicker(slot, tint, slot.BodySlot, channel);

            DrawColorControls(slot.BodySlot, channel);

            // ✅ Show warning if values differ from current preset
            ColorPresetSO preset = channel switch
            {
                ColorPresetInfo.PaintChannelEnum.Base => tint.BaseColorPreset,
                ColorPresetInfo.PaintChannelEnum.R => tint.RColorPreset,
                ColorPresetInfo.PaintChannelEnum.G => tint.GColorPreset,
                ColorPresetInfo.PaintChannelEnum.B => tint.BColorPreset,
                _ => null
            };

            bool isDirty = false;
            if (preset != null)
            {
                isDirty =
                    (channel == ColorPresetInfo.PaintChannelEnum.Base &&
                        (_builder.PreviewColorBase != preset.Color ||
                         _builder.PreviewMetallicBase != preset.Metalic ||
                         _builder.PreviewSmoothnessBase != preset.Smoothness)) ||
                    (channel == ColorPresetInfo.PaintChannelEnum.R &&
                        (_builder.PreviewColorR != preset.Color ||
                         _builder.PreviewMetallicR != preset.Metalic ||
                         _builder.PreviewSmoothnessR != preset.Smoothness)) ||
                    (channel == ColorPresetInfo.PaintChannelEnum.G &&
                        (_builder.PreviewColorG != preset.Color ||
                         _builder.PreviewMetallicG != preset.Metalic ||
                         _builder.PreviewSmoothnessG != preset.Smoothness)) ||
                    (channel == ColorPresetInfo.PaintChannelEnum.B &&
                        (_builder.PreviewColorB != preset.Color ||
                         _builder.PreviewMetallicB != preset.Metalic ||
                         _builder.PreviewSmoothnessB != preset.Smoothness));
            }

            if (isDirty)
            {
                EditorGUILayout.HelpBox("You have unsaved changes! Press 'Save Preset' to apply them.", MessageType.Warning);
            }

            if (GUILayout.Button("Save Preset"))
            {
                SavePresetForChannel(slot, tint, slot.BodySlot, channel);
            }

            EditorGUI.indentLevel--;
        }

        private void DrawPresetPicker(BodySlotItem slotItem, SlotTint tint, Slots slot, ColorPresetInfo.PaintChannelEnum channel)
        {
            ColorPresetSO currentPreset = channel switch
            {
                ColorPresetInfo.PaintChannelEnum.Base => tint.BaseColorPreset,
                ColorPresetInfo.PaintChannelEnum.R => tint.RColorPreset,
                ColorPresetInfo.PaintChannelEnum.G => tint.GColorPreset,
                ColorPresetInfo.PaintChannelEnum.B => tint.BColorPreset,
                _ => null
            };

            EditorGUI.BeginChangeCheck();
            ColorPresetSO newPreset =
                (ColorPresetSO)EditorGUILayout.ObjectField(
                    "Color Preset",
                    currentPreset,
                    typeof(ColorPresetSO),
                    false);

            if (EditorGUI.EndChangeCheck())
            {
                _builder.SelectedSlot = slot;
                _builder.SelectedChannel = channel;
                _builder.CurrentPreset = newPreset;

                if (newPreset != null)
                {
                    // Update builder preview values immediately
                    switch (channel)
                    {
                        case ColorPresetInfo.PaintChannelEnum.Base:
                            _builder.PreviewColorBase = newPreset.Color;
                            _builder.PreviewMetallicBase = newPreset.Metalic;
                            _builder.PreviewSmoothnessBase = newPreset.Smoothness;
                            tint.BaseColorPreset = newPreset;
                            EditorUtility.SetDirty(_builder.PreviewModel);
                            break;
                        case ColorPresetInfo.PaintChannelEnum.R:
                            _builder.PreviewColorR = newPreset.Color;
                            _builder.PreviewMetallicR = newPreset.Metalic;
                            _builder.PreviewSmoothnessR = newPreset.Smoothness;
                            tint.RColorPreset = newPreset;
                            EditorUtility.SetDirty(_builder.PreviewModel);
                            break;
                        case ColorPresetInfo.PaintChannelEnum.G:
                            _builder.PreviewColorG = newPreset.Color;
                            _builder.PreviewMetallicG = newPreset.Metalic;
                            _builder.PreviewSmoothnessG = newPreset.Smoothness;
                            tint.GColorPreset = newPreset;
                            EditorUtility.SetDirty(_builder.PreviewModel);
                            break;
                        case ColorPresetInfo.PaintChannelEnum.B:
                            _builder.PreviewColorB = newPreset.Color;
                            _builder.PreviewMetallicB = newPreset.Metalic;
                            _builder.PreviewSmoothnessB = newPreset.Smoothness;
                            tint.BColorPreset = newPreset;
                            EditorUtility.SetDirty(_builder.PreviewModel);
                            break;
                    }
                }
                else
                {
                    // Null preset → reset preview values
                    switch (channel)
                    {
                        case ColorPresetInfo.PaintChannelEnum.Base:
                            _builder.PreviewColorBase = Color.white;
                            _builder.PreviewMetallicBase = 0f;
                            _builder.PreviewSmoothnessBase = 0f;
                            tint.BaseColorPreset = null;
                            break;
                        case ColorPresetInfo.PaintChannelEnum.R:
                            _builder.PreviewColorR = Color.white;
                            _builder.PreviewMetallicR = 0f;
                            _builder.PreviewSmoothnessR = 0f;
                            tint.RColorPreset = null;
                            break;
                        case ColorPresetInfo.PaintChannelEnum.G:
                            _builder.PreviewColorG = Color.white;
                            _builder.PreviewMetallicG = 0f;
                            _builder.PreviewSmoothnessG = 0f;
                            tint.GColorPreset = null;
                            break;
                        case ColorPresetInfo.PaintChannelEnum.B:
                            _builder.PreviewColorB = Color.white;
                            _builder.PreviewMetallicB = 0f;
                            _builder.PreviewSmoothnessB = 0f;
                            tint.BColorPreset = null;
                            break;
                    }
                }

                _builder.ApplyPreviewToModel();
                EditorUtility.SetDirty(_builder);
                
            }
        }

        private void DrawColorControls(Slots slot, ColorPresetInfo.PaintChannelEnum channel)
        {
            Color color = Color.white;
            float metallic = 0f;
            float smoothness = 0f;

            // use the correct channel fields
            switch (channel)
            {
                case ColorPresetInfo.PaintChannelEnum.Base:
                    color = _builder.PreviewColorBase;
                    metallic = _builder.PreviewMetallicBase;
                    smoothness = _builder.PreviewSmoothnessBase;
                    break;
                case ColorPresetInfo.PaintChannelEnum.R:
                    color = _builder.PreviewColorR;
                    metallic = _builder.PreviewMetallicR;
                    smoothness = _builder.PreviewSmoothnessR;
                    break;
                case ColorPresetInfo.PaintChannelEnum.G:
                    color = _builder.PreviewColorG;
                    metallic = _builder.PreviewMetallicG;
                    smoothness = _builder.PreviewSmoothnessG;
                    break;
                case ColorPresetInfo.PaintChannelEnum.B:
                    color = _builder.PreviewColorB;
                    metallic = _builder.PreviewMetallicB;
                    smoothness = _builder.PreviewSmoothnessB;
                    break;
            }

            EditorGUI.BeginChangeCheck();

            color = EditorGUILayout.ColorField("Color", color);
            metallic = EditorGUILayout.Slider("Metallic", metallic, 0, 1);
            smoothness = EditorGUILayout.Slider("Smoothness", smoothness, 0, 1);

            if (EditorGUI.EndChangeCheck())
            {
                // write back to the correct channel
                switch (channel)
                {
                    case ColorPresetInfo.PaintChannelEnum.Base:
                        _builder.PreviewColorBase = color;
                        _builder.PreviewMetallicBase = metallic;
                        _builder.PreviewSmoothnessBase = smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.R:
                        _builder.PreviewColorR = color;
                        _builder.PreviewMetallicR = metallic;
                        _builder.PreviewSmoothnessR = smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.G:
                        _builder.PreviewColorG = color;
                        _builder.PreviewMetallicG = metallic;
                        _builder.PreviewSmoothnessG = smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.B:
                        _builder.PreviewColorB = color;
                        _builder.PreviewMetallicB = metallic;
                        _builder.PreviewSmoothnessB = smoothness;
                        break;
                }

                // also update the preview model immediately
                _builder.SelectedSlot = slot;
                _builder.SelectedChannel = channel;
                _builder.ApplyPreviewToModel();

                EditorUtility.SetDirty(_builder);
            }
        }

        private void SavePresetForChannel(BodySlotItem slotItem, SlotTint tint, Slots slot, ColorPresetInfo.PaintChannelEnum channel)
        {
            // Determine the current preset
            ColorPresetSO preset = channel switch
            {
                ColorPresetInfo.PaintChannelEnum.Base => tint.BaseColorPreset,
                ColorPresetInfo.PaintChannelEnum.R => tint.RColorPreset,
                ColorPresetInfo.PaintChannelEnum.G => tint.GColorPreset,
                ColorPresetInfo.PaintChannelEnum.B => tint.BColorPreset,
                _ => null
            };

            string initialName = preset != null ? preset.name : "NewColorPreset";
            string initialFolder = "Assets";
            if (preset != null)
            {
                string path = AssetDatabase.GetAssetPath(preset);
                if (!string.IsNullOrEmpty(path))
                    initialFolder = System.IO.Path.GetDirectoryName(path);
            }

            bool saved = false;

            while (!saved)
            {
                string path = EditorUtility.SaveFilePanelInProject(
                    "Save Color Preset",
                    initialName,
                    "asset",
                    "Choose location",
                    initialFolder
                );

                if (string.IsNullOrEmpty(path)) return; // cancelled

                var existing = AssetDatabase.LoadAssetAtPath<ColorPresetSO>(path);

                if (existing != null)
                {
                    if (!EditorUtility.DisplayDialog(
                        "Warning! File exists",
                        "A ColorPreset already exists at this path, so any changes will override for all models using it. Override?",
                        "Yes",
                        "No"))
                    {
                        // User chose No → reopen panel
                        initialFolder = System.IO.Path.GetDirectoryName(path);
                        initialName = System.IO.Path.GetFileNameWithoutExtension(path);
                        continue;
                    }

                    Undo.RecordObject(existing, "Override ColorPreset");
                }
                else
                {
                    existing = ScriptableObject.CreateInstance<ColorPresetSO>();
                    AssetDatabase.CreateAsset(existing, path);
                }

                // Set preset values
                existing.Color = channel switch
                {
                    ColorPresetInfo.PaintChannelEnum.Base => _builder.PreviewColorBase,
                    ColorPresetInfo.PaintChannelEnum.R => _builder.PreviewColorR,
                    ColorPresetInfo.PaintChannelEnum.G => _builder.PreviewColorG,
                    ColorPresetInfo.PaintChannelEnum.B => _builder.PreviewColorB,
                    _ => Color.white
                };

                existing.Metalic = channel switch
                {
                    ColorPresetInfo.PaintChannelEnum.Base => _builder.PreviewMetallicBase,
                    ColorPresetInfo.PaintChannelEnum.R => _builder.PreviewMetallicR,
                    ColorPresetInfo.PaintChannelEnum.G => _builder.PreviewMetallicG,
                    ColorPresetInfo.PaintChannelEnum.B => _builder.PreviewMetallicB,
                    _ => 0f
                };

                existing.Smoothness = channel switch
                {
                    ColorPresetInfo.PaintChannelEnum.Base => _builder.PreviewSmoothnessBase,
                    ColorPresetInfo.PaintChannelEnum.R => _builder.PreviewSmoothnessR,
                    ColorPresetInfo.PaintChannelEnum.G => _builder.PreviewSmoothnessG,
                    ColorPresetInfo.PaintChannelEnum.B => _builder.PreviewSmoothnessB,
                    _ => 0f
                };

                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssets();

                // Assign to SlotTint
                switch (channel)
                {
                    case ColorPresetInfo.PaintChannelEnum.Base: tint.BaseColorPreset = existing; break;
                    case ColorPresetInfo.PaintChannelEnum.R: tint.RColorPreset = existing; break;
                    case ColorPresetInfo.PaintChannelEnum.G: tint.GColorPreset = existing; break;
                    case ColorPresetInfo.PaintChannelEnum.B: tint.BColorPreset = existing; break;
                }

                // ✅ Mark parent asset dirty so tint change persists
                if (_builder.PreviewModel != null)
                {
                    EditorUtility.SetDirty(_builder.PreviewModel);
                    AssetDatabase.SaveAssets();
                }

                // Update builder fields
                _builder.CurrentPreset = existing;
                _builder.SelectedChannel = channel;

                switch (channel)
                {
                    case ColorPresetInfo.PaintChannelEnum.Base:
                        _builder.PreviewColorBase = existing.Color;
                        _builder.PreviewMetallicBase = existing.Metalic;
                        _builder.PreviewSmoothnessBase = existing.Smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.R:
                        _builder.PreviewColorR = existing.Color;
                        _builder.PreviewMetallicR = existing.Metalic;
                        _builder.PreviewSmoothnessR = existing.Smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.G:
                        _builder.PreviewColorG = existing.Color;
                        _builder.PreviewMetallicG = existing.Metalic;
                        _builder.PreviewSmoothnessG = existing.Smoothness;
                        break;
                    case ColorPresetInfo.PaintChannelEnum.B:
                        _builder.PreviewColorB = existing.Color;
                        _builder.PreviewMetallicB = existing.Metalic;
                        _builder.PreviewSmoothnessB = existing.Smoothness;
                        break;
                }

                // Apply preview model
                _builder.ApplyPreviewToModel();
                Selection.activeObject = existing;
                Repaint();

                saved = true;
            }
        }
        
    }
}
