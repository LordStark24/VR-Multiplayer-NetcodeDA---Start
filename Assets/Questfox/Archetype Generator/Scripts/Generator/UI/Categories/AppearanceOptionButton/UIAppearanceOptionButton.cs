using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIAppearanceOptionButton : MonoBehaviour
    {
        public DefinitionBaseSO DefinitionBaseSO;
        public bool Selected;

        [Space(10)]
        [SerializeField] private RawImage _thumbnailImage;
        [SerializeField] private Button _button;
        [SerializeField] private TMP_Dropdown _weightDropdown;
        [SerializeField] private UIAppearanceOptionColorButton _colorbutton;
        [SerializeField] private GameObject _emptySlotMarker;
        [SerializeField] private TMP_Text _emptyText;
        [SerializeField] private GameObject _selectedMark;

        private float? _selectedWeight = null;

        private void Start()
        {
            _button.onClick.AddListener(OnClickedInList);
            _button.gameObject.AddComponent<RightClickRelay>().OnRightClick = RandomizeColor;
        }

        public void Populate(DefinitionBaseSO definitionBaseSO, UIPaintPanelAppearanceOption paintPanel, bool selected = false)
        {
            DefinitionBaseSO = definitionBaseSO;
            Color thumbnailColor = _thumbnailImage.color;
            if (definitionBaseSO.HasPrefabTemplate)
            {
                _thumbnailImage.texture = definitionBaseSO.Thumbnail.Base;
                thumbnailColor.a = 1;
            }
            else
            {
                _thumbnailImage.texture = null;
                thumbnailColor.a = 0;
            }
            _thumbnailImage.color = thumbnailColor;
            _colorbutton.Populate(definitionBaseSO, paintPanel);
            _emptySlotMarker.SetActive(!definitionBaseSO.HasPrefabTemplate);

            if (definitionBaseSO is AccessoryDefinitionSO accessoryDefinitionSO)
            {
                _emptyText.text = accessoryDefinitionSO.AccessoryType switch
                {
                    AccessoryTypeEnum.Wrist => "NO WRISTBANDS",
                    AccessoryTypeEnum.Neck => "NO NECKLACE",
                    AccessoryTypeEnum.Hat => "NO HAT",
                    AccessoryTypeEnum.Glasses => "NO GLASSES",
                    AccessoryTypeEnum.Backpack => "NO BACKPACK",
                    AccessoryTypeEnum.Earring => "NO EARRINGS",
                    _ => string.Empty
                };
            }
            else
            {
                _emptyText.text = definitionBaseSO.ReferenceSlot.BodySlot switch
                {
                    Slots.Head => "NO HAIR",
                    Slots.Top => "NO SHIRT",
                    Slots.Bottom => "NO PANTS",
                    Slots.Top_Bottom => "NO FULL OUTFIT",
                    Slots.Feet => "NO SHOES",
                    Slots.Hands => "NO GLOVES",
                    _ => string.Empty
                };
            }
            
            _weightDropdown.onValueChanged.AddListener(OnWeightDropdownValueChanged);

            UpdateAppearanceOptionSelected(selected);
        }

        public void OnWeightDropdownValueChanged(int newWeightIdx) => OnWeightChanged(float.Parse(_weightDropdown.options[newWeightIdx].text, CultureInfo.InvariantCulture));

        public void OnWeightChanged(float weightAsFloat)
        {
            RecipeManager.Instance.SetAppearenceOptionWeight(DefinitionBaseSO, weightAsFloat);
        }

        // A person's click in the list. A hat picked here also shows the floating hat panel, so it is clear the hat can
        // be adjusted; code that calls OnButtonClicked only puts the item on or takes it off.
        private void OnClickedInList()
        {
            OnButtonClicked();
            HatStyleFloatingPanel.OpenForPickedHat(DefinitionBaseSO);
        }

        public void OnButtonClicked()
        {
            bool itemIsAlreadyEquipped = RecipeManager.Instance.IsAppearanceOptionEquipped(DefinitionBaseSO);

            if (itemIsAlreadyEquipped)
                RecipeManager.Instance.RemoveAppearanceOption(DefinitionBaseSO);
            else
                RecipeManager.Instance.AddAppearanceOption(DefinitionBaseSO);
        }

        private void RandomizeColor()
        {
            if (RecipeManager.Instance.IsAppearanceOptionEquipped(DefinitionBaseSO) == false)
                return;

            var bodySlot = DefinitionBaseSO is AccessoryDefinitionSO ? Slots.None : DefinitionBaseSO.ReferenceSlot.BodySlot;

            if (bodySlot == Slots.Head || bodySlot == Slots.FacialHair)
                RandomizeHairColor();
            else
                _colorbutton.RandomizeColor();
        }

        private void RandomizeHairColor()
        {
            var recipe = RecipeManager.Instance.CurrentRecipe;

            if (recipe.IsArchetype)
            {
                CharacterCreator.Instance.RandomizePreviewCategoryWideColor(Slots.Head);
                return;
            }

            Randomizer.Instance.RandomizeHairColor(recipe, recipe.BaseArchetype);
            RecipeManager.Instance.SetCategoryWideColorPresetData(Slots.Head, recipe.GetCategoryWideColorData(Slots.Head));
        }

        public void UpdateWeightField(CharacterRecipeSlotData.Options.SlotOption slotOption)
        {
            if (slotOption.Definition != DefinitionBaseSO) return;
            UpdateWeightField(slotOption.Weight);
        }

        public void UpdateWeightField(float weight)
        {
            _selectedWeight = weight;

            int index = _weightDropdown.options.FindIndex(option => option.text == weight.ToString());
            if (index >= 0)
                _weightDropdown.SetValueWithoutNotify(index);
        }

        public void UpdateAppearanceOptionSelected(DefinitionBaseSO definitionBaseSO)
        {
            if (DefinitionBaseSO is AccessoryDefinitionSO thisAccessoryDefinitionSO)
            {
                if (definitionBaseSO is AccessoryDefinitionSO changedAccessoryDefinitionSO)
                {
                    if (thisAccessoryDefinitionSO.AccessoryType != changedAccessoryDefinitionSO.AccessoryType)
                        return;
                }
                else
                    return;
            }
            else if (definitionBaseSO is AccessoryDefinitionSO)
                return;

            UpdateAppearanceOptionSelected(RecipeManager.Instance.IsAppearanceOptionEquipped(DefinitionBaseSO), definitionBaseSO == DefinitionBaseSO);
        }

        public void UpdateAppearanceOptionSelected(bool selected, bool thisSelected = false)
        {
            Selected = RecipeManager.Instance.IsAppearanceOptionEquipped(DefinitionBaseSO);
            _selectedMark?.SetActive(Selected);

            _weightDropdown.gameObject.SetActive(Selected && RecipeManager.Instance.CurrentRecipe.IsArchetype);

            if (_selectedWeight == null)
            {
                _selectedWeight = RecipeManager.Instance.GetSlotOptionPresetData(DefinitionBaseSO)?.Weight;
                _selectedWeight ??= 1;
                UpdateWeightField(_selectedWeight.Value);
            }

            _colorbutton.UpdateAppearanceOptionSelected(thisSelected, Selected);
        }

        public void RefreshValues()
        {
            Selected = RecipeManager.Instance.IsAppearanceOptionEquipped(DefinitionBaseSO);
            _selectedMark?.SetActive(Selected);

            _weightDropdown.gameObject.SetActive(Selected && RecipeManager.Instance.CurrentRecipe.IsArchetype);

            var slotOption = RecipeManager.Instance.GetSlotOptionPresetData(DefinitionBaseSO);
            _selectedWeight = slotOption?.Weight ?? 1;
            UpdateWeightField(_selectedWeight.Value);

            _colorbutton.RefreshSelectedPalette();
        }

        public void UpdateSlotColors(CharacterRecipeSlotData.Options.SlotOption slotOption, List<Palette> oldPalettes)
        {
            if (Selected == false || _colorbutton == null) return;

            _colorbutton.UpdateSelectedPalette(slotOption.Definition == DefinitionBaseSO, slotOption.ColorPresetData, oldPalettes);
        }
    }
}
