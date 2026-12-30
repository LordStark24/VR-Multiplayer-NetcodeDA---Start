using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class UICategoryBody : UICategoryBase
    {
        [Header("Height Sliders")]
        [SerializeField]
        private UIHeightSlider _heightSlider;
        private Dictionary<HeightControlData.HeightControlSectionEnum, List<UIHeightSlider>> _heightSliderInstancesBySection = new();

        protected override void Start()
        {
            if (RecipeManager.Instance.CurrentRecipe == null) return;
            
            base.Start();

            BuildHeightSliders();
            SubscribedManager.OnHeightUpdated += OnHeightUpdated;
        }

        public override void Randomize()
        {
            // Randomize height
            foreach (var instances in _heightSliderInstancesBySection.Values)
                foreach (var instance in instances)
                    instance.RandomizeValue();
            
            base.Randomize();
        }
        
        protected override void Rebuild()
        {
            base.Rebuild();
            BuildHeightSliders();
            _blendShapeSliderParent.gameObject.SetActive(_blendShapeSliderParent.childCount > 0);
        }

        public override void RefreshValues()
        {
            base.RefreshValues();
            foreach (var instances in _heightSliderInstancesBySection.Values)
                foreach (var instance in instances)
                {
                    instance.UpdateValue();
                    instance.SetSliderMode();
                }
        }

        private void BuildHeightSliders()
        {
            _heightSliderInstancesBySection.Clear();

            foreach (HeightControlData.HeightControlSectionEnum section in Enum.GetValues(typeof(HeightControlData.HeightControlSectionEnum)))
            {
                var heightSliderInstance = Instantiate(_heightSlider, _blendShapeSliderParent);
                heightSliderInstance.Populate(section);
                // TODO: Hacky solution but we do need this slider in the dictionary
                if (section == HeightControlData.HeightControlSectionEnum.HeadSize)
                    heightSliderInstance.gameObject.SetActive(false);

                _heightSliderInstancesBySection.Add(section, new List<UIHeightSlider>() { heightSliderInstance });
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();

            if (!ReferenceEquals(SubscribedManager, null))
                SubscribedManager.OnHeightUpdated -= OnHeightUpdated;
        }

        public void OnHeightUpdated(CharacterRecipeSO recipe, HeightControlData data, HeightControlData.HeightControlSectionEnum section)
        {
            if (_heightSliderInstancesBySection.TryGetValue(section, out var heightSliderInstances) == false)
                return;

            foreach (var heightSliderInstance in heightSliderInstances)
                heightSliderInstance.UpdateValue();
        }
    }
}
