using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class ColorOverrideToggle : MonoBehaviour
    {
        [SerializeField] private BlendShapeTranslationSO.Categories _type;
        [SerializeField] private Toggle _toggle;
        private RecipeManager _manager;

        private void Start()
        {
            _manager = RecipeManager.Instance;
            _manager.OnBodyDefinitionChanged += UpdateValue;
            _manager.OnRecipeChanged += OnRecipeChanged;
            _toggle.onValueChanged.AddListener(SetValue);

            _type = GetComponentInParent<UICategoryBase>().Category;
            
            UpdateValue(_manager.CurrentRecipe);
        }
        private void OnDestroy()
        {
            if (!ReferenceEquals(_manager, null))
            {
                _manager.OnBodyDefinitionChanged -= UpdateValue;
                _manager.OnRecipeChanged -= OnRecipeChanged;
            }
            if (_toggle != null) _toggle.onValueChanged.RemoveListener(SetValue);
        }

        private void OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.BodyChanged) return;
            UpdateValue(change.CurrentRecipe);
        }

        public void SetValue(bool value) => RecipeManager.Instance.SetOverrides(_type, null, value);

        public void UpdateValue(CharacterRecipeSO recipe)
        {
            if (recipe == null)
                return;
            
            gameObject.SetActive(recipe.IsArchetype);
            _toggle.SetIsOnWithoutNotify(recipe.GetOverride(_type, true));
        }
    }
}
