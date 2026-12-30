using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QFS
{
    internal class UIPaintPanelCategoryWide : UIPaintPanelGrayable
    {
        [SerializeField] private Slots _bodySlot;

        protected List<Palette> _selectedColorPalette;

        protected override bool AllowMultipleColorsSelected =>
            RecipeManager.Instance?.CurrentRecipe?.IsArchetype ?? false;

        protected override void OnEnable()
        {
            base.OnEnable();
            SubscribedManager.OnCategoryWideColorPresetSelected += OnCategoryWideColorPresetSelected;
            SubscribedManager.OnBodyDefinitionChanged += OnBodyDefinitionChanged;
            SubscribedManager.OnRecipeChanged += OnRecipeChanged;
            SubscribedManager.OnAppearanceOptionsAdded += OnAppearanceOptionsChanged;
            SubscribedManager.OnAppearanceOptionsRemoved += OnAppearanceOptionsChanged;

            RepopulatePaintPanel();
        }

        protected override void OnDisable()
        {
            if (!ReferenceEquals(SubscribedManager, null))
            {
                SubscribedManager.OnCategoryWideColorPresetSelected -= OnCategoryWideColorPresetSelected;
                SubscribedManager.OnBodyDefinitionChanged -= OnBodyDefinitionChanged;
                SubscribedManager.OnRecipeChanged -= OnRecipeChanged;
                SubscribedManager.OnAppearanceOptionsAdded -= OnAppearanceOptionsChanged;
                SubscribedManager.OnAppearanceOptionsRemoved -= OnAppearanceOptionsChanged;
            }
            base.OnDisable();
        }

        public override void Populate(ColorCategory colorCategory, int colorCount, List<Palette> selectedColorPalette, bool allowMultipleColorsSelected,
            bool? allowChange,
            UnityAction<List<Palette>> onPaletteChanged, UnityAction onClose, DefinitionBaseSO definitionBase = null)
        {
            base.Populate(colorCategory, colorCount, selectedColorPalette, allowMultipleColorsSelected, allowChange, onPaletteChanged, onClose, definitionBase);

            UpdateColorCount();
        }
        
        protected virtual void Start()
        {
            if (RecipeManager.Instance?.CurrentRecipe == null)
                return;
        }

        protected void RepopulatePaintPanel()
        {
            var slot = RecipeManager.Instance?.CurrentRecipe?.GetSlot(_bodySlot);
            var colorData = slot.CategoryWideColorData;
            _selectedColorPalette = colorData?.GetColorPresetsList();
            
            Populate(_colorCategory, _colorCount, _selectedColorPalette, RecipeManager.Instance.CurrentRecipe.IsArchetype, null, OnPalettesSelected, null);
            TogglePaintPanel();
        }

        protected virtual void OnPalettesSelected(List<Palette> newSelectedPalettes)
        {
            _selectedColorPalette = newSelectedPalettes;
            RecipeManager.Instance.SetCategoryWideColorPresetData(_bodySlot, newSelectedPalettes);
        }

        private void OnBodyDefinitionChanged(CharacterRecipeSO recipe)
        {
            RepopulatePaintPanel();
        }

        private void OnCategoryWideColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeBodySlotData bodySlotData, List<Palette> oldPalette)
        {
            if (bodySlotData.Slot != _bodySlot) return;
            UpdateSelectedPalette(bodySlotData.CategoryWideColorData.GetColorPresetsList(), oldPalette);
        }

        private void OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.BodyChanged)
                return;

            var slot = change.CurrentRecipe.GetSlot(_bodySlot);
            UpdateSelectedPalette(slot.CategoryWideColorData.GetColorPresetsList(), null);
            TogglePaintPanel();
        }

        private void OnAppearanceOptionsChanged(CharacterRecipeSO recipe, DefinitionBaseSO so)
        {
            TogglePaintPanel();

            UpdateColorCount();
        }

        private void UpdateColorCount()
        {
            var slot = RecipeManager.Instance.CurrentRecipe.GetSlot(_bodySlot);
            int maxColorCount = 1;
            
            foreach (var option in slot.AvailableOptions.SlotOptions)
                maxColorCount = Mathf.Max(maxColorCount, option.Definition.ColorCount);
            foreach (var option in slot.SupportingOptions.SlotOptions)
                maxColorCount = Mathf.Max(maxColorCount, option.Definition.ColorCount);

            if (_colorCount == maxColorCount)
                return;
            
            _colorCount = maxColorCount;
            UpdateAvailablePalettes(_colorCategory);
        }

        public void TogglePaintPanel()
        {
            if (_colorCategory != ColorCategory.Clothing)
            {
                Open();
                return;
            }

            var items = RecipeManager.Instance.CurrentRecipe.GetOptionsOnSlot(_bodySlot);
            if (items != null && items.Count != 0) Open();
            else Close();
        }

        public override bool IsDefaultPalette(Palette palette)
        {
            var bodyDefinitionData = RecipeManager.Instance?.CurrentRecipe?.BodyDefinitionData;
            if (bodyDefinitionData == null) return false;

            var bodyDefinitionSlot = bodyDefinitionData.Slots.FirstOrDefault((s) => s.BodySlot == _bodySlot);
            if (bodyDefinitionSlot == null) return false;

            var defaultPalette = DefinitionsManager.Instance.GetPaletteById(bodyDefinitionSlot.DefaultCategoryWideColorId);
            return palette.IsEqual(defaultPalette);
        }

        public override void SetAsDefaultPalette(Palette palette)
        {
            var bodyDefinitionData = RecipeManager.Instance?.CurrentRecipe?.BodyDefinitionData;
            if (bodyDefinitionData == null) return;

            var bodyDefinitionSlot = bodyDefinitionData.Slots.FirstOrDefault((s) => s.BodySlot == _bodySlot);
            if (bodyDefinitionSlot == null) return;

            var matchingColor = DefinitionsManager.Instance.GetMatchingCustomColorPaletteForCategory(_colorCategory, null, palette);
            if (matchingColor == null) return;

            bodyDefinitionSlot.DefaultCategoryWideColorId = matchingColor.Id;
        }
    }
}
