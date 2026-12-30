using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIPaintPanelSkinColor : UIPaintPanelGrayable
    {
        // The 1.2.0 legacy freckle-texture toggle, shown only while skin details are switched off.
        [SerializeField] private Toggle _frecklesCheckbox;
        [SerializeField] private UISkinDetailSlider _detailSliderPrefab;
        [SerializeField] private TMP_InputField _detailInputPrefab;
        [SerializeField] private UISkinDetailTab _detailTabPrefab;

        private List<Palette> _selectedColorPalette;
        private UISkinDetailControls _details;

        protected override bool AllowMultipleColorsSelected =>
            RecipeManager.Instance?.CurrentRecipe?.IsArchetype ?? false;

        protected override void OnEnable()
        {
            base.OnEnable();
            SubscribedManager.OnSkinColorSelected += OnSkinColorSelected;
            SubscribedManager.OnBodyDefinitionChanged += OnBodyDefinitionChanged;
            SubscribedManager.OnRecipeChanged += OnRecipeChanged;

            _frecklesCheckbox?.onValueChanged.AddListener(OnCheckboxValueChanged);

            if (RecipeManager.Instance?.CurrentRecipe != null)
                RepopulatePaintPanel();

            if (SkinDetailFeature.Enabled && _colorCategory == ColorCategory.Skin && _details == null)
                _details = UISkinDetailControls.Create(_paletteSectionParent.parent, _detailSliderPrefab, _detailInputPrefab, _detailTabPrefab);

            UpdateFreckles();
        }

        protected override void OnDisable()
        {
            if (!ReferenceEquals(SubscribedManager, null))
            {
                SubscribedManager.OnSkinColorSelected -= OnSkinColorSelected;
                SubscribedManager.OnBodyDefinitionChanged -= OnBodyDefinitionChanged;
                SubscribedManager.OnRecipeChanged -= OnRecipeChanged;
            }
            base.OnDisable();

            _frecklesCheckbox?.onValueChanged.RemoveListener(OnCheckboxValueChanged);
        }

        private void RepopulatePaintPanel()
        {
            _selectedColorPalette = RecipeManager.Instance.CurrentRecipe.SkinColor.GetSkinColorsOfTypeAsPalettes(_colorCategory);
            Populate(_colorCategory, _colorCount, _selectedColorPalette, RecipeManager.Instance.CurrentRecipe.IsArchetype, _colorCategory == ColorCategory.Skin ? false : null, OnPalettesSelected, null);
            Open();
        }

        private void OnPalettesSelected(List<Palette> newSelectedPalettes)
        {
            _selectedColorPalette = newSelectedPalettes;
            RecipeManager.Instance.SetSkinColorPresetData(newSelectedPalettes, _colorCategory);
        }

        private void OnBodyDefinitionChanged(CharacterRecipeSO recipe)
        {
            RepopulatePaintPanel();
            UpdateFreckles();
        }

        private void OnSkinColorSelected(CharacterRecipeSO recipe, SkinColorPreset skinColorPreset, ColorCategory colorCategory, List<Palette> oldPalette)
        {
            if (colorCategory != _colorCategory)
                return;

            RefreshSelectedPalette(skinColorPreset, oldPalette);
        }

        private void OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.BodyChanged)
                return;

            RefreshSelectedPalette(change.CurrentRecipe.SkinColor, null);
        }

        private void RefreshSelectedPalette(SkinColorPreset skinColorPreset, List<Palette> oldPalette)
        {
            UpdateSelectedPalette(skinColorPreset.GetSkinColorsOfTypeAsPalettes(_colorCategory), oldPalette);
            UpdateFreckles();
        }

        private void UpdateFreckles()
        {
            if (_frecklesCheckbox != null)
            {
                var recipe = RecipeManager.Instance?.CurrentRecipe;
                bool legacy = !SkinDetailFeature.Enabled && _colorCategory == ColorCategory.Skin && recipe != null && !recipe.IsArchetype;
                _frecklesCheckbox.gameObject.SetActive(legacy);
                if (legacy) _frecklesCheckbox.SetIsOnWithoutNotify(recipe.SkinColor?.UsedTextures?.Contains(1) ?? false);
            }
            _details?.Refresh();
        }

        private void OnCheckboxValueChanged(bool value)
        {
            RecipeManager.Instance.SetUsedTextures(new List<int>() { value ? 1 : 0 });
        }

        public override bool IsDefaultPalette(Palette palette)
        {
            var bodyDefinitionData = RecipeManager.Instance?.CurrentRecipe?.BodyDefinitionData;
            if (bodyDefinitionData == null) return false;

            int defaultId = _colorCategory switch
            {
                ColorCategory.Skin    => bodyDefinitionData.DefaultSkinColorId,
                ColorCategory.Lips    => bodyDefinitionData.DefaultLipsColorId,
                ColorCategory.Eyebrow => bodyDefinitionData.DefaultEyebrowColorId,
                ColorCategory.Pupils  => bodyDefinitionData.DefaultPupilsColorId,
                _ => -1
            };

            if (defaultId < 0) return false;
            var defaultPalette = DefinitionsManager.Instance.GetPaletteById(defaultId);
            return palette.IsEqual(defaultPalette);
        }

        public override void SetAsDefaultPalette(Palette palette)
        {
            var bodyDefinitionData = RecipeManager.Instance?.CurrentRecipe?.BodyDefinitionData;
            if (bodyDefinitionData == null) return;

            var matchingColor = DefinitionsManager.Instance.GetMatchingCustomColorPaletteForCategory(_colorCategory, null, palette);
            if (matchingColor == null) return;

            switch (_colorCategory)
            {
                case ColorCategory.Skin   : bodyDefinitionData.DefaultSkinColorId    = matchingColor.Id; break;
                case ColorCategory.Lips   : bodyDefinitionData.DefaultLipsColorId    = matchingColor.Id; break;
                case ColorCategory.Eyebrow: bodyDefinitionData.DefaultEyebrowColorId = matchingColor.Id; break;
                case ColorCategory.Pupils : bodyDefinitionData.DefaultPupilsColorId  = matchingColor.Id; break;
            }
        }
    }
}
