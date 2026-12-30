using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class UICategoryEye : UICategoryBase
    {
        [Header("Eye Color Sliders")]
        [SerializeField] private UIEyeColorSlider _eyeColorSliderPrefab;

        private List<UIEyeColorSlider> _eyeColorSliderInstances = new();

        protected override void Start()
        {
            base.Start();

            _blendShapeSliderParent.gameObject.SetActive(true);
            BuildEyeColorSliders();
            RecipeManager.Instance.OnEyeColorPresetChanged += OnEyeColorPresetChanged;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();

            RecipeManager.Instance.OnEyeColorPresetChanged -= OnEyeColorPresetChanged;
        }

        public override void Randomize()
        {
            foreach (var slider in _eyeColorSliderInstances)
                slider.RandomizeValue();

            base.Randomize();
        }

        protected override void Rebuild()
        {
            base.Rebuild();
            _blendShapeSliderParent.gameObject.SetActive(true);
            BuildEyeColorSliders();
        }

        public override void RefreshValues()
        {
            base.RefreshValues();
            foreach (var slider in _eyeColorSliderInstances)
            {
                slider.UpdateValue();
                slider.SetSliderMode();
            }
        }

        private void BuildEyeColorSliders()
        {
            foreach (var slider in _eyeColorSliderInstances)
                Destroy(slider.gameObject);
            _eyeColorSliderInstances.Clear();

            Spawn(nameof(EyeColorPreset.IrisRadius),        "Iris Radius");
            Spawn(nameof(EyeColorPreset.IrisSoftness),      "Iris Softness");
            Spawn(nameof(EyeColorPreset.IrisDepth),         "Iris Depth");
            Spawn(nameof(EyeColorPreset.IrisDetail),        "Iris Detail");
            Spawn(nameof(EyeColorPreset.IrisDetailDensity), "Iris Detail Density");
            Spawn(nameof(EyeColorPreset.PupilRadius),       "Pupil Radius");
            Spawn(nameof(EyeColorPreset.PupilSoftness),     "Pupil Softness");
            Spawn(nameof(EyeColorPreset.SpecRadius),        "Spec Radius");
            Spawn(nameof(EyeColorPreset.SpecSoftness),      "Spec Softness");
            Spawn(nameof(EyeColorPreset.ShadowRadius),      "Shadow Radius");
            Spawn(nameof(EyeColorPreset.ShadowOffset),      "Shadow Offset");
            Spawn(nameof(EyeColorPreset.ShadowSoftness),    "Shadow Softness");
            Spawn(nameof(EyeColorPreset.ShadowLightness),   "Shadow Lightness");

            void Spawn(string propertyName, string displayName)
            {
                var instance = Instantiate(_eyeColorSliderPrefab, _blendShapeSliderParent);
                instance.Populate(propertyName, displayName);
                _eyeColorSliderInstances.Add(instance);
            }
        }

        private void OnEyeColorPresetChanged(CharacterRecipeSO recipe, EyeColorPreset preset, string fieldName)
        {
            foreach (var slider in _eyeColorSliderInstances)
                slider.UpdateValue();
        }
    }
}
