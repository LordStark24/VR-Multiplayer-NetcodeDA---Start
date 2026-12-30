using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static QFS.UIPaintPanel;

namespace QFS
{
    internal class UIAppearanceOptionColorButton : MonoBehaviour
    {
        [SerializeField] private List<GameObject> _selectedOnPaintPanelHighlights;
        [SerializeField] private Button _colorPickerButton;
        private bool SelectedOnPaintPanel
        {
            set
            {
                foreach (var go in _selectedOnPaintPanelHighlights)
                    go.SetActive(value);
            }
        }

        private DefinitionBaseSO _definitionBaseSO;
        private UIPaintPanelAppearanceOption _paintPanel;

        private List<Palette> _selectedColorPalettes;

        private void Awake()
        {
            _colorPickerButton.onClick.AddListener(OpenPaintPanel);
            _colorPickerButton.gameObject.AddComponent<RightClickRelay>().OnRightClick = RandomizeColor;
        }

        private void OnDestroy()
        {
            if (_paintPanel != null)
                _paintPanel.ClearCallbacksIfOwnedBy(this);
        }

        public void Populate(DefinitionBaseSO definitionBaseSO, UIPaintPanelAppearanceOption paintPanel)
        {
            _definitionBaseSO = definitionBaseSO;
            _paintPanel = paintPanel;

            _colorPickerButton.gameObject.SetActive(definitionBaseSO.HasPrefabTemplate && definitionBaseSO.ReferenceTintSlot != null && (definitionBaseSO is AccessoryDefinitionSO || (definitionBaseSO.ReferenceSlot.BodySlot != Slots.Head && definitionBaseSO.ReferenceSlot.BodySlot != Slots.FacialHair)));
            RefreshSelectedPalettesFromRecipe();

            SelectedOnPaintPanel = false;
        }

        public void RefreshSelectedPalette()
        {
            RefreshSelectedPalettesFromRecipe();
            if (_paintPanel != null && _paintPanel.DefinitionBaseSo == _definitionBaseSO)
                _paintPanel.UpdateSelectedPalette(_selectedColorPalettes, null);
        }

        private void RefreshSelectedPalettesFromRecipe()
        {
            _selectedColorPalettes = RecipeManager.Instance?.GetSlotColorPresetData(_definitionBaseSO)?.GetColorPresetsList();

            if (_selectedColorPalettes != null && _selectedColorPalettes.Count != 0)
                return;

            _selectedColorPalettes = new() { GetRandomNonCustomPalette() };
        }

        private Palette GetRandomNonCustomPalette()
        {
            var category = _definitionBaseSO.ReferenceTintSlot?.BaseCategory ?? ColorCategory.None;
            var forBody = RecipeManager.Instance?.CurrentRecipe?.BodyDefinitionData;

            var nonCustomPalettes = DefinitionsManager.Instance
                .GetActivePalettesAsPalette(category, _definitionBaseSO, forBody)
                .Where(palette => !palette.IsCustomPalette)
                .ToList();

            if (nonCustomPalettes.Count == 0)
                return new Palette(new List<InlineColorData>(), 1);

            return nonCustomPalettes[UnityEngine.Random.Range(0, nonCustomPalettes.Count)];
        }
        
        public void UpdateAppearanceOptionSelected(bool thisSelected, bool selected)
        {
            if (selected)
                SelectedOnPaintPanel = false;
            
            if (thisSelected == false || _paintPanel == null)
                return;

            if (selected)
            {
                SelectNewPalette(_selectedColorPalettes);
            }
            else
            {
                // If Definitions don't match, than paint panel was opened by another selected object
                if (_paintPanel.DefinitionBaseSo != _definitionBaseSO)
                    return;
                
                _paintPanel.Close();
            }
        }

        private void OpenPaintPanel()
        {
            if (RecipeManager.Instance.IsAppearanceOptionEquipped(_definitionBaseSO) == false)
            {
                RecipeManager.Instance.AddAppearanceOption(_definitionBaseSO);
                HatStyleFloatingPanel.OpenForPickedHat(_definitionBaseSO); // a hat put on from the list, as its main button does
                return;
            }
            
            SlotTint referenceTintInfo = _definitionBaseSO.ReferenceTintSlot;

            if (referenceTintInfo == null)
                return;

            SelectedOnPaintPanel = true;
            _paintPanel.Populate(referenceTintInfo.BaseCategory, _definitionBaseSO.ColorCount, _selectedColorPalettes, RecipeManager.Instance.CurrentRecipe.IsArchetype, null, SelectNewPalette, OnClosePaintPanel, _definitionBaseSO);
            _paintPanel.OpenAtPosition(((RectTransform)_colorPickerButton.transform).position);
        }

        void OnClosePaintPanel()
        {
            SelectedOnPaintPanel = false;
        }
        
        public void UpdateSelectedPalette(bool selectedOnPaintPanel, ColorPresetInfo newColorPresetInfo, List<Palette> oldPalettes)
        {
            SelectedOnPaintPanel = selectedOnPaintPanel;
            
            if (selectedOnPaintPanel)
            {
                _selectedColorPalettes = newColorPresetInfo.GetColorPresetsList();
                if (_paintPanel != null)
                    _paintPanel.UpdateSelectedPalette(_selectedColorPalettes, oldPalettes);
            }
        }

        private void SelectNewPalette(List<Palette> newSelectedPalettes)
        {
            if (_definitionBaseSO is AccessoryDefinitionSO accessorySo)
            {
                RecipeManager.Instance.SetAccessorySlotColorPresetData(accessorySo, newSelectedPalettes);
            }
            else
            {
                RecipeManager.Instance.SetSlotColorPresetData(_definitionBaseSO, newSelectedPalettes);
            }
        }

        public void RandomizeColor()
        {
            if (_colorPickerButton.gameObject.activeSelf == false)
                return;

            if (RecipeManager.Instance.IsAppearanceOptionEquipped(_definitionBaseSO) == false)
                return;

            if (RecipeManager.Instance.CurrentRecipe.IsArchetype)
                RandomizePreviewColor();
            else
                RandomizeFromAvailablePalettes();
        }

        private void RandomizePreviewColor()
        {
            if (_definitionBaseSO is AccessoryDefinitionSO accessorySo)
                CharacterCreator.Instance.RandomizePreviewAccessoryColor(accessorySo);
            else
                CharacterCreator.Instance.RandomizePreviewSlotColor(_definitionBaseSO);
        }

        private void RandomizeFromAvailablePalettes()
        {
            var slotOption = RecipeManager.Instance.GetSlotOptionPresetData(_definitionBaseSO);
            if (slotOption == null)
                return;

            var category = slotOption.Slot is CharacterRecipeBodySlotData bodySlot
                ? bodySlot.GetCategory()
                : BlendShapeTranslationSO.Categories.Accesories;

            var recipe = RecipeManager.Instance.CurrentRecipe;
            Randomizer.Instance.RandomizeSlotOptionsColor(recipe.BodyDefinitionData, slotOption, category, recipe.BaseArchetype);

            SelectNewPalette(slotOption.ColorPresetData.GetColorPresetsList());
        }
    }
}
