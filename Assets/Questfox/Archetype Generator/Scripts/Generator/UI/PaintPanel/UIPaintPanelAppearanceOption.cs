using System;
using System.Collections.Generic;
using System.Linq;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    // Paint panel for per-appearance-option color selection.
    // Populated externally by UIAppearanceOptionColorButton.
    internal class UIPaintPanelAppearanceOption : UIPaintPanel
    {
        [SerializeField] private Vector2 _openOffset;
        [SerializeField] private Button _closeBtn;

        private void Start()
        {
            _closeBtn.onClick.AddListener(Close);
        }

        public void OpenAtPosition(Vector2 callerWorldPosition)
        {
            var canvas = GetComponentInParent<Canvas>();
            float sf = canvas != null ? canvas.scaleFactor : 1f;
            ((RectTransform)transform).position = callerWorldPosition + _openOffset * sf;
            Open();
        }

        public override bool IsDefaultPalette(Palette palette)
        {
            int defaultId = DefinitionBaseSo?.ReferenceTintSlot?.DefaultColorPaletteId ?? -1;
            if (defaultId < 0) return false;
            var defaultPalette = DefinitionsManager.Instance.GetPaletteById(defaultId);
            return palette.IsEqual(defaultPalette);
        }

        public override bool HasNoDefaultPalette =>
            (DefinitionBaseSo?.ReferenceTintSlot?.DefaultColorPaletteId ?? -1) < 0;

        public override void SetAsDefaultPalette(Palette palette)
        {
            var tintSlot = DefinitionBaseSo?.ReferenceTintSlot;
            if (tintSlot == null) return;

            var matchingColor = DefinitionsManager.Instance.GetMatchingCustomColorPaletteForCategory(tintSlot.BaseCategory, DefinitionBaseSo, palette);
            if (matchingColor == null) return;

            tintSlot.DefaultColorPaletteId = matchingColor.Id;
            
            #if UNITY_EDITOR
            EditorUtility.SetDirty(DefinitionBaseSo);
            #endif
        }
    }
}
