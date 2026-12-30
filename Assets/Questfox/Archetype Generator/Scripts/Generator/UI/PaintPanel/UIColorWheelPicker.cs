using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal class UIColorWheelPicker : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private UIColorWheelPanel _colorWheelPanel;
        [SerializeField] private Image _targetImage;
        [SerializeField] private Image _wheelFade;
        [SerializeField] private RectTransform _picker;

        private Texture2D _texture;
        private RectTransform _rectTransform;

        void Awake()
        {
            if (_targetImage == null)
                _targetImage = GetComponent<Image>();

            _rectTransform = _targetImage.rectTransform;
            _texture = _targetImage.sprite.texture;
        }

        private void Update()
        {
            var color = _wheelFade.color;
            color.a = 1 - _colorWheelPanel.CurrentBrightness;
            _wheelFade.color = color;
        }

        private void OnEnable()
        {
            SetHS(_colorWheelPanel.CurrentHue, _colorWheelPanel.CurrentSaturation);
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

            // Convert to texture coords
            int texX = Mathf.Clamp(Mathf.FloorToInt(x * _texture.width), 0, _texture.width - 1);
            int texY = Mathf.Clamp(Mathf.FloorToInt(y * _texture.height), 0, _texture.height - 1);

            Color color = _texture.GetPixel(texX, texY);

            // Ignore transparent pixels (outside the wheel)
            if (color.a <= 0.01f)
                return;

            // Move picker
            _picker.anchoredPosition = localPoint;

            // Compute HSV from position instead of texture
            Vector2 dir = localPoint;

            float angle = Mathf.Atan2(dir.y, dir.x);
            float h = angle / (2 * Mathf.PI);
            if (h < 0) h += 1f;

            float radius = _rectTransform.rect.width * 0.5f;
            float s = Mathf.Clamp01(dir.magnitude / radius);

            _colorWheelPanel.ColorBaseChanged(h, s);
        }

        public void SetHS(float h, float s)
        {
            Rect rect = _rectTransform.rect;
            float radius = rect.width * 0.5f;

            // Handle grayscale (center)
            if (s <= 0.001f)
            {
                _picker.anchoredPosition = Vector2.zero;
                return;
            }

            // Hue → angle
            float angle = h * Mathf.PI * 2f;

            // Saturation → distance
            float distance = s * radius;

            Vector2 localPoint = new Vector2(
                Mathf.Cos(angle),
                Mathf.Sin(angle)
            ) * distance;

            // Move picker
            _picker.anchoredPosition = localPoint;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _colorWheelPanel.FinishChangingColor();
            RecipeHistory.Instance.EndGesture();
        }
    }
}
