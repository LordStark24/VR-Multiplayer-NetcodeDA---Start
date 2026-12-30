using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static QFS.CharacterRecipeSO;

namespace QFS
{
    internal class UIBlendShapeSlider : UICustomizationSlider
    {
        private UICategoryBase _categoryBase;
        private BlendShapesData _blendShapesData;
        private BlendShapesData _blendShapesDataNegative;
        private bool _suspendedMagicaForDrag;

        protected override SliderMode _mode => RecipeManager.Instance.CurrentRecipe.IsArchetype ? SliderMode.DualSliderMode : SliderMode.SingleMode;
        
        public void Populate(UICategoryBase categoryBase, BlendShapesData blendShapeData, BlendShapesData blendShapeDataNegative, string blendShapeUIName = null)
        {
            _categoryBase = categoryBase;
            _blendShapesData = blendShapeData;
            _blendShapesDataNegative = blendShapeDataNegative;

            _title.text = blendShapeUIName ?? blendShapeData.BlendShapeName;

            var translation = RecipeManager.Instance.BlendShapeTranslationSO.GetTranslation(blendShapeData.BlendShapeName, out _);

            _invert = translation.Invert;

            if (_blendShapesDataNegative == null)
            {
                _minSliderSize = translation.LimitMin;
                _maxSliderSize = translation.LimitMax;
            }
            else
            {
                RangedFloat limits = new RangedFloat(-translation.NegativeLimitMax, translation.LimitMax);
                
                _minSliderSize = limits.Min;
                _maxSliderSize = limits.Max;
            }
            
            UpdateLimits();
            UpdateValue();
            SetSliderMode();
        }
        
        public void UpdateValue()
        {
            var recipe = RecipeManager.Instance.CurrentRecipe;
            var sliderValue = recipe.GetBlendShapeValue(RecipeManager.Instance.BlendShapeTranslationSO, _blendShapesData.BlendShapeName);
            UpdateValue(sliderValue);
        }

        public override void OnValueChange(RangedFloat value)
        {
            RecipeManager.Instance.SetBlendShapeWeight(_blendShapesData, value);
        }

        protected override void PreviewValue(float heldValue)
        {
            RecipeManager.Instance.PreviewBlendShapeValue(_blendShapesData, heldValue);
        }

        // Magica locks a handful of body blend shapes to whatever value they were at when it was
        // turned on (see GeneratorManager.ApplyBlendshapeValue), which would otherwise make this
        // slider look and feel unresponsive. Instead, suspend Magica for the duration of the drag so
        // the shape moves normally, then restore it on release with the new value as its baseline.
        protected override void OnDragBegin()
        {
            var creator = CharacterCreator.Instance;
            if (creator == null || !creator.IsMagicaActive || !AffectsMagicaLockedBlendShape())
                return;

            creator.SetMagicaActiveSilently(false);
            _suspendedMagicaForDrag = true;
        }

        protected override void OnDragEnd()
        {
            if (!_suspendedMagicaForDrag)
                return;

            _suspendedMagicaForDrag = false;
            CharacterCreator.Instance?.SetMagicaActiveSilently(true);
        }

        private bool AffectsMagicaLockedBlendShape() =>
            GeneratorManager.IsMagicaAffectedBlendShape(_blendShapesData.BlendShapeName) ||
            (_blendShapesDataNegative != null && GeneratorManager.IsMagicaAffectedBlendShape(_blendShapesDataNegative.BlendShapeName));

        public override void RandomizeValue()
        {
            if (Mode == SliderMode.SingleMode)
            {
                var currentRecipe = RecipeManager.Instance.CurrentRecipe;
                var translations = RecipeManager.Instance._blendShapeTranslationSO;
                Randomizer.Instance.RandomizeBlendShape(_blendShapesData.BlendShapeName, currentRecipe, currentRecipe.BaseArchetype, translations);
                RecipeManager.Instance.SetBlendShapeWeight(_blendShapesData, currentRecipe.GetBlendShapeValue(translations, _blendShapesData.BlendShapeName));
            }
            else
                RecipeManager.Instance.SetBlendShapeWeight(_blendShapesData, _rangedSlider.Value);
        }

        // Same as RandomizeValue, but rolls the new value without calling RecipeManager.SetBlendShapeWeight
        public (string Name, RangedFloat Weight) RandomizeValueForBatch()
        {
            if (Mode == SliderMode.SingleMode)
            {
                var currentRecipe = RecipeManager.Instance.CurrentRecipe;
                var translations = RecipeManager.Instance._blendShapeTranslationSO;
                Randomizer.Instance.RandomizeBlendShape(_blendShapesData.BlendShapeName, currentRecipe, currentRecipe.BaseArchetype, translations);
                return (_blendShapesData.BlendShapeName, currentRecipe.GetBlendShapeValue(translations, _blendShapesData.BlendShapeName));
            }

            return (_blendShapesData.BlendShapeName, _rangedSlider.Value);
        }
    }
}
