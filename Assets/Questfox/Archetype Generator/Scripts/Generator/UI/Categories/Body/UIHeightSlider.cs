using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIHeightSlider : UICustomizationSlider
    {
        private HeightControlData.HeightControlSectionEnum _heightControlSection;
        
        protected override SliderMode _mode => RecipeManager.Instance.CurrentRecipe.IsArchetype ? SliderMode.DualSliderMode : SliderMode.SingleMode;
        
        public void Populate(HeightControlData.HeightControlSectionEnum section)
        {
            var translation = RecipeManager.Instance.BlendShapeTranslationSO.GetTranslation(section.ToString(), out _);
            
            _title.text = translation.UIName ?? section.ToString();
            _heightControlSection = section;
            
            _minSliderSize = translation.LimitMin;
            _maxSliderSize = translation.LimitMax;
            
            UpdateLimits();
            UpdateValue();
            SetSliderMode();
        }

        public void UpdateValue()
        {
            RangedFloat value = RecipeManager.Instance.GetHeight(_heightControlSection);
            UpdateValue(value);
        }

        public override void OnValueChange(RangedFloat value)
        {
            RecipeManager.Instance.SetHeight(_heightControlSection, value);
        }

        protected override void PreviewValue(float heldValue)
        {
            RecipeManager.Instance.PreviewHeightValue(_heightControlSection, heldValue);
        }

        public override void RandomizeValue()
        {
            if (Mode == SliderMode.SingleMode)
            {
                var currentRecipe = RecipeManager.Instance.CurrentRecipe;
                var translations = RecipeManager.Instance._blendShapeTranslationSO;
                Randomizer.Instance.RandomizeHeight(_heightControlSection, currentRecipe, currentRecipe.BaseArchetype, translations);
                RecipeManager.Instance.SetHeight(_heightControlSection, currentRecipe.GetRandomHeight(_heightControlSection));
            }
            else
                RecipeManager.Instance.SetHeight(_heightControlSection, _rangedSlider.Value);
        }
    }
}
