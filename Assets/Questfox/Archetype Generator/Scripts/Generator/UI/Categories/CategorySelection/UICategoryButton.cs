using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QFS
{
    internal class UICategoryButton : MonoBehaviour
    {
        [SerializeField] private TMP_Text _txt;
        [SerializeField] private GameObject _countObj;
        [SerializeField] private TMP_Text _countTxt;
        [SerializeField] private Image _icon;
        [SerializeField] private Button _button;
        [SerializeField] private Image _selectedMarker;
        [SerializeField] private Toggle _overrideMarker;

        private CategorySO _category;
        private SubcategorySO _subcategory;

        public void Populate(CategorySO category, SubcategorySO subcategory, string name = null, UnityAction onClick = null) => Populate(category, subcategory, name, category.Icon, onClick);
        public void Populate(CategorySO category, SubcategorySO subcategory, string name = null, Sprite icon = null, UnityAction onClick = null)
        {
            _category = category;
            _subcategory = subcategory;
            
            if (_txt != null && !string.IsNullOrEmpty(name))
                _txt.text = name;

            if (_icon != null && icon != null)
                _icon.sprite = icon;
            
            if (_selectedMarker != null && icon != null)
                _selectedMarker.sprite = icon;
            
            if (_button != null)
                _button.onClick.AddListener(onClick);

            if (_overrideMarker != null)
                _overrideMarker.onValueChanged.AddListener(SetOverride);
        }

        public void SetOverride(bool value)
        {
            // MT TODO this logic shouldnt be here, and its gonna be repeated lower
            if (_subcategory == null)
            {
                // If its a main category, apply its value to its subcategories
                foreach(var subcategory in _category.SubCategories)
                    RecipeManager.Instance.CurrentRecipe.SetOverride(subcategory.Category, value);
            }
            else if (value)
                RecipeManager.Instance.CurrentRecipe.SetOverride(_category.Category, true);

            var categoryEnum = _subcategory?.Category ?? _category.Category;
            RecipeManager.Instance.SetOverrides(categoryEnum, value);
        }
        
        public void UpdateValues(CategorySO category, SubcategorySO subcategory)
        {
            bool selected = false;

            if (_subcategory == null && category != null)
                selected = category.name == _category.name;
            else if (category != null && subcategory != null)
                selected = category.name == _category.name && subcategory.name == _subcategory.name;
            
            _selectedMarker.gameObject.SetActive(selected);

            if (_txt != null)
                _txt.gameObject.SetActive(selected);

            if (selected)
                _button.Select();
            
            if (_overrideMarker != null)
            {
                _overrideMarker.gameObject.SetActive(RecipeManager.Instance.CurrentRecipe.IsArchetype);
                var categoryEnum = _subcategory?.Category ?? _category.Category;
                _overrideMarker.SetIsOnWithoutNotify(RecipeManager.Instance.CurrentRecipe.GetOverride(categoryEnum));
            }

            if (_countTxt != null)
            {
                // MT TODO this logic shouldnt be here, and its gonna be repeated lower
                var categoryEnum = _subcategory?.Category ?? _category.Category;
                int count = RecipeManager.Instance.CurrentRecipe.GetItemCountOfCategory(categoryEnum);
                
                _countObj.SetActive(count > 0 && RecipeManager.Instance.CurrentRecipe.IsArchetype);
                SetCount(count);
            }
        }

        // Extra badge width for each digit beyond two: one bold digit of the count text.
        const float CountBadgeDigitWidth = 9f;

        void SetCount(int count)
        {
            _countTxt.text = count.ToString();

            // Up to two digits fit the round badge. From three digits on (the female base archetype has 116
            // clothing items) it grows sideways into a pill, so the number stays on one line inside it.
            var badge = (RectTransform)_countObj.transform;
            int extraDigits = Mathf.Max(0, _countTxt.text.Length - 2);
            badge.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, badge.rect.height + CountBadgeDigitWidth * extraDigits);
        }
    }
}
