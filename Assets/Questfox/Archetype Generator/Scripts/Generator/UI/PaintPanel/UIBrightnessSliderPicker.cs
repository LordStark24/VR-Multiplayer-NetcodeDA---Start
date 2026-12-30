using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal class UIBrightnessSliderPicker : UISliderPicker, IPointerUpHandler
    {
        [SerializeField] private UIColorWheelPanel _colorWheelPanel;

        protected override void Awake()
        {
            base.Awake();
            _colorWheelPanel.OnColorChanged.AddListener(OnColorChanged);
        }
        
        private void OnEnable()
        {
            OnColorChanged(_colorWheelPanel.CurrentColor);
        }
        
        public void OnColorChanged(Color color)
        {
            UpdateValue(_colorWheelPanel.CurrentBrightness, Color.HSVToRGB(_colorWheelPanel.CurrentHue, _colorWheelPanel.CurrentSaturation, 1), Color.HSVToRGB(_colorWheelPanel.CurrentHue, _colorWheelPanel.CurrentSaturation, 0));
        }

        public override void SetValue(float value)
        {
            _colorWheelPanel.BrightnessChanged(value);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _colorWheelPanel.FinishChangingColor();
            RecipeHistory.Instance.EndGesture();
        }
    }
}
