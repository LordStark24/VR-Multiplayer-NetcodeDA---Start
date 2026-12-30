/*
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Small utility EditorWindow that opens when a palette color slot is clicked.
    /// Wraps Unity's native color picker with hex/RGB input, metallic/smoothness sliders,
    /// distribution weight/limit fields, and Remove option. Works with PaletteColor structs stored inline on the palette.
    /// </summary>
    internal class ColorSlotPickerWindow : EditorWindow
    {
        private Color _color;
        private float _metallic;
        private float _smoothness;
        private float _weight;
        private int _minUses;
        private int _maxUses;
        private ColorPaletteSO _palette;
        private int _slotIndex;
        private bool _isNewSlot;
        private System.Action _onChanged;

        public static void Show(ColorPaletteSO palette, int slotIndex, bool isNewSlot, System.Action onChanged)
        {
            var window = CreateInstance<ColorSlotPickerWindow>();
            window._palette = palette;
            window._slotIndex = slotIndex;
            window._isNewSlot = isNewSlot;
            window._onChanged = onChanged;

            if (isNewSlot)
            {
                window._color = Color.white;
                window._metallic = 0f;
                window._smoothness = 0.5f;
                window._weight = 1f;
                window._minUses = 0;
                window._maxUses = 0;
            }
            else
            {
                var existing = palette.Colors[slotIndex];
                window._color = existing.Color;
                window._metallic = existing.Metallic;
                window._smoothness = existing.Smoothness;
                window._weight = existing.Weight;
                window._minUses = existing.MinUses;
                window._maxUses = existing.MaxUses;
            }

            window.titleContent = new GUIContent("Color Picker");
            window.minSize = new Vector2(280, 310);
            window.maxSize = new Vector2(340, 360);
            window.ShowUtility();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);

            // Native color field (clicking the swatch opens Unity's full HSV picker)
            _color = EditorGUILayout.ColorField(new GUIContent("Color"), _color, true, false, false);

            EditorGUILayout.Space(4);

            // Hex input
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("Hex");
            string hex = ColorUtility.ToHtmlStringRGB(_color);
            string newHex = EditorGUILayout.TextField(hex);
            if (newHex != hex && ColorUtility.TryParseHtmlString("#" + newHex, out var parsed))
                _color = new Color(parsed.r, parsed.g, parsed.b, 1f);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            // Material properties
            _metallic = EditorGUILayout.Slider("Metallic", _metallic, 0f, 1f);
            _smoothness = EditorGUILayout.Slider("Smoothness", _smoothness, 0f, 1f);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Distribution", EditorStyles.boldLabel);

            EditorGUI.BeginDisabledGroup(!_palette.UseWeights);
            _weight = EditorGUILayout.FloatField("Weight", _weight);
            _weight = Mathf.Max(0f, _weight);
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(!_palette.UseUsageLimits);
            _minUses = Mathf.Max(0, EditorGUILayout.IntField("Min Uses", _minUses));
            _maxUses = Mathf.Max(0, EditorGUILayout.IntField("Max Uses", _maxUses));
            if (_maxUses == 0)
                EditorGUILayout.LabelField("(Max Uses 0 = Unlimited)", EditorStyles.miniLabel);
            EditorGUI.EndDisabledGroup();

            GUILayout.FlexibleSpace();

            // Action buttons
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply"))
            {
                ApplyColor();
                Close();
            }
            if (!_isNewSlot && GUILayout.Button("Remove"))
            {
                RemoveColor();
                Close();
            }
            if (GUILayout.Button("Cancel"))
                Close();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);
        }

        private void ApplyColor()
        {
            var paletteColor = new PaletteColor(_color, _metallic, _smoothness)
            {
                Weight = _weight,
                MinUses = _minUses,
                MaxUses = _maxUses
            };

            Undo.RecordObject(_palette, _isNewSlot ? "Add Color to Palette" : "Edit Palette Color");

            if (_isNewSlot)
                _palette.Colors.Add(paletteColor);
            else
                _palette.Colors[_slotIndex] = paletteColor;

            EditorUtility.SetDirty(_palette);
            AssetDatabase.SaveAssets();
            _onChanged?.Invoke();
        }

        private void RemoveColor()
        {
            Undo.RecordObject(_palette, "Remove Color from Palette");
            _palette.Colors.RemoveAt(_slotIndex);
            EditorUtility.SetDirty(_palette);
            AssetDatabase.SaveAssets();
            _onChanged?.Invoke();
        }
    }
}
#endif
*/
