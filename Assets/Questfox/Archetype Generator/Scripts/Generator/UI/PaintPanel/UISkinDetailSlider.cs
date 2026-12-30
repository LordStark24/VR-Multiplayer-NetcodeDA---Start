using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal sealed class UISkinDetailSlider : UICustomizationSlider
    {
        private Action<RangedFloat> _write;
        private Action<float> _preview;
        private Action _randomize;

        // A tool setting (the freckle brush), not a recipe value: one value, also on archetypes.
        internal bool SingleValue;

        // The pointer went down (true) or up (false) on the slider, and the value it just set or holds (for the Start
        // point preview on the face).
        internal Action<bool> Held;
        internal Action<float> Shown;

        protected override SliderMode _mode => !SingleValue && RecipeManager.Instance.CurrentRecipe.IsArchetype
            ? SliderMode.DualSliderMode : SliderMode.SingleMode;

        public TMP_Text Title => _title;
        public RectTransform ValueRect => (RectTransform)_slider.transform;
        public Button RandomizeButton => _randomizeButton;
        internal RangedSlider Range => _rangedSlider;

        public void Populate(string title, float min, float max, Action<RangedFloat> write, Action<float> preview, Action randomize)
        {
            _title.text = title;
            _minSliderSize = min;
            _maxSliderSize = max;
            _write = write;
            _preview = preview;
            _randomize = randomize;
            UpdateLimits();
            SetSliderMode();
        }

        public void Refresh(RangedFloat value)
        {
            UpdateValue(value);
            SetSliderMode();
        }

        public override void OnValueChange(RangedFloat value)
        {
            _write(value);
            if (Mode == SliderMode.SingleMode) Shown?.Invoke(value.Min);
        }

        protected override void PreviewValue(float heldValue)
        {
            if (Mode == SliderMode.DualSliderMode) _preview(heldValue);
            else _write((RangedFloat)heldValue);
            Shown?.Invoke(heldValue);
        }

        protected override void OnDragBegin() => Held?.Invoke(true);
        protected override void OnDragEnd() => Held?.Invoke(false);

        public override void RandomizeValue() => _randomize();
    }
}
