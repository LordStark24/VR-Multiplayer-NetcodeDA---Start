using UnityEngine;

namespace QFS
{
    internal class UIEyeColorSlider : UICustomizationSlider
    {
        private string _propertyName;

        protected override SliderMode _mode => RecipeManager.Instance.CurrentRecipe.IsArchetype
            ? SliderMode.DualSliderMode
            : SliderMode.SingleMode;

        public void Populate(string propertyName, string displayName = null)
        {
            _propertyName = propertyName;
            _title.text = displayName ?? propertyName;

            var translation = RecipeManager.Instance.BlendShapeTranslationSO.GetTranslation(propertyName, out _);
            _minSliderSize = translation != null ? translation.LimitMin : 0f;
            _maxSliderSize = translation != null ? translation.LimitMax : 1f;

            UpdateLimits();
            UpdateValue();
            SetSliderMode();
        }

        public void UpdateValue()
        {
            UpdateValue(GetValue(RecipeManager.Instance.CurrentRecipe.EyeColor));
        }

        public override void OnValueChange(RangedFloat value)
        {
            SetValue(value);
        }

        protected override void PreviewValue(float heldValue)
        {
            if (Mode == SliderMode.DualSliderMode)
                RecipeManager.Instance.PreviewEyeColorField(_propertyName, heldValue);
            else
                SetValue(new RangedFloat(heldValue, heldValue));
        }

        public override void RandomizeValue()
        {
            if (Mode == SliderMode.SingleMode)
            {
                var recipe = RecipeManager.Instance.CurrentRecipe;
                var translations = RecipeManager.Instance.BlendShapeTranslationSO;
                Randomizer.Instance.RandomizeEyeField(recipe, recipe.BaseArchetype, translations, _propertyName);
                UpdateValue();
                SetValue(_rangedSlider.Value);
            }
            else
                SetValue(_rangedSlider.Value);
        }

        private RangedFloat GetValue(EyeColorPreset preset)
        {
            switch (_propertyName)
            {
                case nameof(EyeColorPreset.IrisRadius):       return preset.IrisRadius;
                case nameof(EyeColorPreset.IrisSoftness):     return preset.IrisSoftness;
                case nameof(EyeColorPreset.IrisDepth):        return preset.IrisDepth;
                case nameof(EyeColorPreset.IrisDetail):       return preset.IrisDetail;
                case nameof(EyeColorPreset.IrisDetailDensity):return preset.IrisDetailDensity;
                case nameof(EyeColorPreset.PupilRadius):      return preset.PupilRadius;
                case nameof(EyeColorPreset.PupilSoftness):    return preset.PupilSoftness;
                case nameof(EyeColorPreset.SpecRadius):       return preset.SpecRadius;
                case nameof(EyeColorPreset.SpecSoftness):     return preset.SpecSoftness;
                case nameof(EyeColorPreset.ShadowRadius):     return preset.ShadowRadius;
                case nameof(EyeColorPreset.ShadowOffset):     return preset.ShadowOffset;
                case nameof(EyeColorPreset.ShadowSoftness):   return preset.ShadowSoftness;
                case nameof(EyeColorPreset.ShadowLightness):  return preset.ShadowLightness;
                default: return new RangedFloat(0f, 0f);
            }
        }

        private void SetValue(RangedFloat value)
        {
            switch (_propertyName)
            {
                case nameof(EyeColorPreset.IrisRadius):        RecipeManager.Instance.SetEyeColorPreset(irisRadius: value);        break;
                case nameof(EyeColorPreset.IrisSoftness):      RecipeManager.Instance.SetEyeColorPreset(irisSoftness: value);      break;
                case nameof(EyeColorPreset.IrisDepth):         RecipeManager.Instance.SetEyeColorPreset(irisDepth: value);         break;
                case nameof(EyeColorPreset.IrisDetail):        RecipeManager.Instance.SetEyeColorPreset(irisDetail: value);        break;
                case nameof(EyeColorPreset.IrisDetailDensity): RecipeManager.Instance.SetEyeColorPreset(irisDetailDensity: value); break;
                case nameof(EyeColorPreset.PupilRadius):       RecipeManager.Instance.SetEyeColorPreset(pupilRadius: value);       break;
                case nameof(EyeColorPreset.PupilSoftness):     RecipeManager.Instance.SetEyeColorPreset(pupilSoftness: value);     break;
                case nameof(EyeColorPreset.SpecRadius):        RecipeManager.Instance.SetEyeColorPreset(specRadius: value);        break;
                case nameof(EyeColorPreset.SpecSoftness):      RecipeManager.Instance.SetEyeColorPreset(specSoftness: value);      break;
                case nameof(EyeColorPreset.ShadowRadius):      RecipeManager.Instance.SetEyeColorPreset(shadowRadius: value);      break;
                case nameof(EyeColorPreset.ShadowOffset):      RecipeManager.Instance.SetEyeColorPreset(shadowOffset: value);      break;
                case nameof(EyeColorPreset.ShadowSoftness):    RecipeManager.Instance.SetEyeColorPreset(shadowSoftness: value);    break;
                case nameof(EyeColorPreset.ShadowLightness):   RecipeManager.Instance.SetEyeColorPreset(shadowLightness: value);   break;
            }
        }
    }
}
