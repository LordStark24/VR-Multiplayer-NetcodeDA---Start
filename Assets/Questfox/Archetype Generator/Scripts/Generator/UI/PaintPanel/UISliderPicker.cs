using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal class UISliderPicker : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        [SerializeField] protected Image _targetImage;
        [SerializeField] protected UIGradient _uiGradient;
        [SerializeField] protected RectTransform _picker;
        [SerializeField] protected bool _horizontal;
        private RectTransform _rectTransform;
        private float _storedValue;

        protected virtual void Awake()
        {
            if (_targetImage == null)
                _targetImage = GetComponent<Image>();

            _rectTransform = _targetImage.rectTransform;
        }
        
        public void OnPointerDown(PointerEventData eventData)
        {
            RecipeHistory.Instance.BeginGesture();
            Pick(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            Pick(eventData);
        }

        void Pick(PointerEventData eventData)
        {
            Vector2 localPoint;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _rectTransform,
                    eventData.position,
                    eventData.pressEventCamera,
                    out localPoint))
                return;

            Rect rect = _rectTransform.rect;

            // Convert to 0–1 range
            float x = Mathf.InverseLerp(rect.xMin, rect.xMax, localPoint.x);
            float y = Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y);

            float brightnessValue = y;
            if (_horizontal) {
                brightnessValue = x;
            }

            // Move picker
            var anchoredPosition = _picker.anchoredPosition;

            if (_horizontal) {
                anchoredPosition.x = localPoint.x;
            }
            else {
                anchoredPosition.y = localPoint.y;
            }
            _picker.anchoredPosition = anchoredPosition;
            
            SetValue(brightnessValue);
        }

        public virtual void SetValue(float value)
        {
            
        }
        
        public void UpdateValue(float value, Color topColor, Color botColor)
        {
            value = Mathf.Clamp01(value);

            Rect rect = _rectTransform.rect;

            // Convert 0–1 → local Y position
            float x = Mathf.Lerp(rect.xMin, rect.xMax, value);
            float y = Mathf.Lerp(rect.yMin, rect.yMax, value);

            // Move picker
            var anchoredPosition = _picker.anchoredPosition;
            if (_horizontal) {
                anchoredPosition.x = x;
            }
            else {
                anchoredPosition.y = y;
            }
            
            _picker.anchoredPosition = anchoredPosition;

            _uiGradient.TopColor = topColor;
            _uiGradient.BottomColor = botColor;
        }
    }
}
