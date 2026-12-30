/*
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// EditorWindow popup for detailed editing of a single collection SO.
    /// Opens when the user clicks "Edit" on a collection row in the Archetype Editor right panel.
    /// Follows the ColorSlotPickerWindow static Show() popup pattern.
    ///
    /// Supported types:
    ///   - BodyCollectionSO  — blend shape ranges + height controls
    ///   - FaceCollectionSO  — blend shape ranges
    ///   - ClothingCollectionSO — per-slot weighted item lists
    ///   - ColorPaletteSO    — color swatch entries (delegates slot editing to ColorSlotPickerWindow)
    /// </summary>
    internal class ArchetypeCollectionEditorWindow : EditorWindow
    {
        private ScriptableObject _target;
        private SerializedObject _serializedObject;
        private Action _onChanged;
        private Vector2 _scrollPos;

        // -----------------------------------------------------------------------
        // Public API
        // -----------------------------------------------------------------------

        /// <summary>
        /// Opens the editor window for the given collection SO.
        /// </summary>
        /// <param name="collectionSO">The collection SO to inspect and edit.</param>
        /// <param name="onChanged">Invoked after any change is applied so the caller can refresh.</param>
        public static void Show(ScriptableObject collectionSO, Action onChanged)
        {
            if (collectionSO == null)
            {
                Debug.LogWarning("[ArchetypeCollectionEditorWindow] Cannot open editor — collection SO is null.");
                return;
            }

            var window = CreateInstance<ArchetypeCollectionEditorWindow>();
            window._target = collectionSO;
            window._serializedObject = new SerializedObject(collectionSO);
            window._onChanged = onChanged;
            window.titleContent = new GUIContent($"Edit: {collectionSO.name}");
            window.minSize = new Vector2(420, 340);
            window.ShowUtility();
        }

        // -----------------------------------------------------------------------
        // Unity EditorWindow lifecycle
        // -----------------------------------------------------------------------

        private void OnGUI()
        {
            if (_target == null || _serializedObject == null)
            {
                EditorGUILayout.HelpBox("Collection SO has been destroyed.", MessageType.Warning);
                return;
            }

            _serializedObject.Update();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(_target.name, EditorStyles.boldLabel);
            EditorGUILayout.Space(4);

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            switch (_target)
            {
                case BodyCollectionSO body:
                    DrawBodyCollection(body);
                    break;
                case FaceCollectionSO face:
                    DrawFaceCollection(face);
                    break;
                case ClothingCollectionSO clothing:
                    DrawClothingCollection(clothing);
                    break;
                case ColorPaletteSO palette:
                    DrawColorPalette(palette);
                    break;
                default:
                    DrawGenericSerializedObject();
                    break;
            }

            EditorGUILayout.EndScrollView();

            GUILayout.FlexibleSpace();
            EditorGUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Save & Close"))
            {
                ApplyAndClose();
            }
            if (GUILayout.Button("Cancel"))
            {
                _serializedObject.SetIsDifferentCacheDirty();
                Close();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(4);
        }

        // -----------------------------------------------------------------------
        // Per-type drawers
        // -----------------------------------------------------------------------

        private void DrawBodyCollection(BodyCollectionSO body)
        {
            EditorGUILayout.LabelField("Collection Name");
            body.CollectionName = EditorGUILayout.TextField(body.CollectionName ?? string.Empty);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Height Controls", EditorStyles.boldLabel);
            DrawHeightEntry("Height", ref body.Height);
            DrawHeightEntry("Head Size", ref body.HeadSize);
            DrawHeightEntry("Shoulders", ref body.Shoulders);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Blend Shape Ranges", EditorStyles.boldLabel);
            DrawBlendShapeRanges(body.BlendShapeRanges ??= new List<CollectionBlendShapeEntry>());
        }

        private void DrawFaceCollection(FaceCollectionSO face)
        {
            EditorGUILayout.LabelField("Collection Name");
            face.CollectionName = EditorGUILayout.TextField(face.CollectionName ?? string.Empty);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Blend Shape Ranges", EditorStyles.boldLabel);
            DrawBlendShapeRanges(face.BlendShapeRanges ??= new List<CollectionBlendShapeEntry>());
        }

        private void DrawClothingCollection(ClothingCollectionSO clothing)
        {
            EditorGUILayout.LabelField("Collection Name");
            clothing.CollectionName = EditorGUILayout.TextField(clothing.CollectionName ?? string.Empty);

            clothing.FullOutfitChance = EditorGUILayout.Slider("Full Outfit Chance", clothing.FullOutfitChance, 0f, 1f);

            EditorGUILayout.Space(6);
            DrawWeightedClothingSlot("Hair Items", clothing.HairItems ??= new List<WeightedClothingItem>());
            DrawWeightedClothingSlot("Top Items", clothing.TopItems ??= new List<WeightedClothingItem>());
            DrawWeightedClothingSlot("Bottom Items", clothing.BottomItems ??= new List<WeightedClothingItem>());
            DrawWeightedClothingSlot("Hand Items", clothing.HandItems ??= new List<WeightedClothingItem>());
            DrawWeightedClothingSlot("Feet Items", clothing.FeetItems ??= new List<WeightedClothingItem>());
            DrawWeightedAccessorySlot("Accessories", clothing.Accessories ??= new List<WeightedAccessoryItem>());
        }

        private void DrawColorPalette(ColorPaletteSO palette)
        {
            EditorGUILayout.LabelField("Palette Name");
            palette.PaletteName = EditorGUILayout.TextField(palette.PaletteName ?? string.Empty);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Colors", EditorStyles.boldLabel);

            var colors = palette.Colors ??= new List<PaletteColor>();
            for (int i = 0; i < colors.Count; i++)
            {
                int capturedIndex = i;
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.ColorField(GUIContent.none, colors[i].Color, false, false, false,
                    GUILayout.Width(40), GUILayout.Height(20));
                EditorGUILayout.LabelField($"Slot {i}", GUILayout.Width(60));

                if (GUILayout.Button("Edit", GUILayout.Width(50)))
                {
                    ColorSlotPickerWindow.Show(palette, capturedIndex, false, () =>
                    {
                        EditorUtility.SetDirty(_target);
                        _onChanged?.Invoke();
                    });
                }

                if (GUILayout.Button("X", GUILayout.Width(24)))
                {
                    Undo.RecordObject(_target, "Remove Color from Palette");
                    colors.RemoveAt(capturedIndex);
                    EditorUtility.SetDirty(_target);
                    AssetDatabase.SaveAssets();
                    _onChanged?.Invoke();
                    GUIUtility.ExitGUI();
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space(4);
            if (GUILayout.Button("+ Add Color"))
            {
                ColorSlotPickerWindow.Show(palette, colors.Count, true, () =>
                {
                    EditorUtility.SetDirty(_target);
                    _onChanged?.Invoke();
                });
            }
        }

        private void DrawGenericSerializedObject()
        {
            SerializedProperty prop = _serializedObject.GetIterator();
            prop.NextVisible(true);
            while (prop.NextVisible(false))
            {
                EditorGUILayout.PropertyField(prop, true);
            }
        }

        // -----------------------------------------------------------------------
        // Field-level helpers
        // -----------------------------------------------------------------------

        private void DrawBlendShapeRanges(List<CollectionBlendShapeEntry> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                int idx = i;
                var entry = list[i];

                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                EditorGUILayout.BeginHorizontal();
                entry.BlendShapeName = EditorGUILayout.TextField("Name", entry.BlendShapeName ?? string.Empty);
                if (GUILayout.Button("X", GUILayout.Width(24)))
                {
                    list.RemoveAt(idx);
                    EditorGUILayout.EndHorizontal();
                    EditorGUILayout.EndVertical();
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();

                entry.Mode = (SliderMode)EditorGUILayout.EnumPopup("Mode", entry.Mode);

                switch (entry.Mode)
                {
                    case SliderMode.Fixed:
                        entry.FixedValue = EditorGUILayout.FloatField("Fixed Value", entry.FixedValue);
                        break;
                    case SliderMode.Range:
                        entry.RangeMin = EditorGUILayout.FloatField("Range Min", entry.RangeMin);
                        entry.RangeMax = EditorGUILayout.FloatField("Range Max", entry.RangeMax);
                        break;
                    case SliderMode.Random:
                        EditorGUILayout.LabelField("Value", "Random (0–100)");
                        break;
                }

                list[i] = entry;
                EditorGUILayout.EndVertical();
                EditorGUILayout.Space(2);
            }

            if (GUILayout.Button("+ Add Blend Shape"))
            {
                list.Add(new CollectionBlendShapeEntry
                {
                    BlendShapeName = "BC_",
                    Mode = SliderMode.Random
                });
            }
        }

        private void DrawHeightEntry(string label, ref CollectionHeightEntry entry)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            entry.Mode = (SliderMode)EditorGUILayout.EnumPopup("Mode", entry.Mode);

            switch (entry.Mode)
            {
                case SliderMode.Fixed:
                    entry.FixedValue = EditorGUILayout.Slider("Fixed Value", entry.FixedValue, -1f, 1f);
                    break;
                case SliderMode.Range:
                    entry.RangeMin = EditorGUILayout.Slider("Range Min", entry.RangeMin, -1f, 1f);
                    entry.RangeMax = EditorGUILayout.Slider("Range Max", entry.RangeMax, -1f, 1f);
                    break;
                case SliderMode.Random:
                    EditorGUILayout.LabelField("Value", "Random (−1 to 1)");
                    break;
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawWeightedClothingSlot(string slotLabel, List<WeightedClothingItem> items)
        {
            EditorGUILayout.LabelField(slotLabel, EditorStyles.boldLabel);

            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                EditorGUILayout.BeginHorizontal();
                items[i].Item = (DefinitionBaseSO)EditorGUILayout.ObjectField(items[i].Item,
                    typeof(DefinitionBaseSO), false, GUILayout.ExpandWidth(true));
                items[i].Weight = EditorGUILayout.FloatField(items[i].Weight, GUILayout.Width(50));
                if (GUILayout.Button("X", GUILayout.Width(24)))
                {
                    items.RemoveAt(idx);
                    EditorGUILayout.EndHorizontal();
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
            }

            if (GUILayout.Button($"+ {slotLabel}"))
            {
                items.Add(new WeightedClothingItem { Weight = 1f });
            }

            EditorGUILayout.Space(4);
        }

        private void DrawWeightedAccessorySlot(string slotLabel, List<WeightedAccessoryItem> items)
        {
            EditorGUILayout.LabelField(slotLabel, EditorStyles.boldLabel);

            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                items[i].Item = (AccessoryDefinitionSO)EditorGUILayout.ObjectField("Item", items[i].Item,
                    typeof(AccessoryDefinitionSO), false);
                items[i].Weight = EditorGUILayout.FloatField("Weight", items[i].Weight);
                items[i].ApplyChance = EditorGUILayout.Slider("Apply Chance", items[i].ApplyChance, 0f, 1f);

                if (GUILayout.Button("Remove"))
                {
                    items.RemoveAt(idx);
                    EditorGUILayout.EndVertical();
                    GUIUtility.ExitGUI();
                }

                EditorGUILayout.EndVertical();
                EditorGUILayout.Space(2);
            }

            if (GUILayout.Button($"+ {slotLabel}"))
            {
                items.Add(new WeightedAccessoryItem { Weight = 1f, ApplyChance = 0.7f });
            }

            EditorGUILayout.Space(4);
        }

        // -----------------------------------------------------------------------
        // Apply / close
        // -----------------------------------------------------------------------

        private void ApplyAndClose()
        {
            if (_target != null)
            {
                _serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(_target, $"Edit {_target.name}");
                EditorUtility.SetDirty(_target);
                AssetDatabase.SaveAssets();
                _onChanged?.Invoke();
            }

            Close();
        }
    }
}
#endif
*/
