using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    internal class UITransparencySliderPicker : UISliderPicker, IPointerUpHandler
    {
        [SerializeField] private UIColorWheelPanel _colorWheelPanel;

        protected override void Awake()
        {
            base.Awake();
            _colorWheelPanel.OnColorChanged.AddListener(OnColorChanged);
        }

        IEnumerator Start()
        {
            // This is a janky fix for this code not updating the first time you open a transparent item
            yield return null;
            OnColorChanged(_colorWheelPanel.CurrentColor);
        }
        
        private void OnEnable()
        {
            OnColorChanged(_colorWheelPanel.CurrentColor);
        }
        
        public void OnColorChanged(Color color)
        {
            Color transparentColor = color, fullColor = color;
            transparentColor.a = 0;
            fullColor.a = 1;
            
            UpdateValue(color.a, fullColor, transparentColor);
        }

        public override void SetValue(float value)
        {
            value = Mathf.Min(value, 0.999f);
            
            _colorWheelPanel.TransparencyChanged(value);
        }
        
        public void OnPointerUp(PointerEventData eventData)
        {
            _colorWheelPanel.FinishChangingColor();
            RecipeHistory.Instance.EndGesture();
        }
    }
}
