using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal enum SliderMode
    {
        Random,
        Fixed,
        Range
    }

    [RequireComponent(typeof(CanvasGroup))]
    internal class RangeSlider : UIBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [Header("UI References")]
        [SerializeField] private RectTransform _track;
        [SerializeField] private RectTransform _fill;
        [SerializeField] private RectTransform _minThumb;
        [SerializeField] private RectTransform _maxThumb;
        [SerializeField] private RectTransform _valueIndicator;

        [Header("Settings")]
        [SerializeField] private float _minLimit = 0f;
        [SerializeField] private float _maxLimit = 100f;
        [SerializeField] private float _dimmedAlpha = 0.4f;

        private SliderMode _mode = SliderMode.Random;
        private float _fixedValue = 50f;
        private float _minValue = 0f;
        private float _maxValue = 100f;
        private CanvasGroup _canvasGroup;
        private bool _isDragging;
        private RectTransform _draggingThumb;
        private float _lastClickTime;
        private float _indicatorValue;
        private const float DoubleClickThreshold = 0.3f;

        public SliderMode Mode => _mode;
        public float FixedValue => _fixedValue;
        public float MinValue => _minValue;
        public float MaxValue => _maxValue;

        public event Action<float> OnFixedValueChanged;
        public event Action<float, float> OnRangeChanged;
        public event Action<SliderMode> OnModeChanged;
        public event Action<SliderMode, float, float, float> OnValueChanged;


        public void SetIndicatorValue(float value)
        {
            _indicatorValue = value;
            UpdateIndicator();
        }

        protected override void Awake()
        {
            base.Awake();
            _canvasGroup = GetComponent<CanvasGroup>();
            UpdateVisuals();
        }

        public void SetMode(SliderMode mode)
        {
            if (_mode == mode) return;
            _mode = mode;
            UpdateVisuals();
            OnModeChanged?.Invoke(_mode);
            OnValueChanged?.Invoke(_mode, _fixedValue, _minValue, _maxValue);
        }

        public void SetFixedValue(float value, bool notify = true)
        {
            _fixedValue = Mathf.Clamp(value, _minLimit, _maxLimit);
            UpdateVisuals();

            if (notify)
            {
                OnFixedValueChanged?.Invoke(_fixedValue);
                OnValueChanged?.Invoke(_mode, _fixedValue, _minValue, _maxValue);
            }
        }

        public void SetRange(float min, float max, bool notify = true)
        {
            _minValue = Mathf.Clamp(min, _minLimit, _maxLimit);
            _maxValue = Mathf.Clamp(max, _minValue, _maxLimit);
            UpdateVisuals();

            if (notify)
            {
                OnRangeChanged?.Invoke(_minValue, _maxValue);
                OnValueChanged?.Invoke(_mode, _fixedValue, _minValue, _maxValue);
            }
        }

        public void SetState(SliderMode mode, float fixedValue, float min, float max, bool notify = true)
        {
            _mode = mode;
            _fixedValue = Mathf.Clamp(fixedValue, _minLimit, _maxLimit);
            _minValue = Mathf.Clamp(min, _minLimit, _maxLimit);
            _maxValue = Mathf.Clamp(max, _minValue, _maxLimit);
            UpdateVisuals();

            if (notify)
            {
                OnModeChanged?.Invoke(_mode);
                OnValueChanged?.Invoke(_mode, _fixedValue, _minValue, _maxValue);
            }
        }

        public float GenerateValue()
        {
            return _mode switch
            {
                SliderMode.Fixed => _fixedValue,
                SliderMode.Range => UnityEngine.Random.Range(_minValue, _maxValue),
                SliderMode.Random => UnityEngine.Random.Range(_minLimit, _maxLimit),
                _ => 0f
            };
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;

            var timeSinceLastClick = Time.unscaledTime - _lastClickTime;
            _lastClickTime = Time.unscaledTime;

            // Double-click resets to Random from any non-Random mode
            if (timeSinceLastClick < DoubleClickThreshold && _mode != SliderMode.Random)
            {
                SetMode(SliderMode.Random);
                return;
            }

            // Single click in Random mode: promote to Fixed at click position
            if (_mode == SliderMode.Random)
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _track, eventData.position, eventData.pressEventCamera, out var localPt))
                    return;

                var clickedValue = LocalXToValue(localPt.x);
                _fixedValue = clickedValue;
                SetMode(SliderMode.Fixed);
                _draggingThumb = _minThumb;
                _isDragging = true;
                return;
            }

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _track, eventData.position, eventData.pressEventCamera, out var localPoint))
                return;

            var clickValue = LocalXToValue(localPoint.x);

            if (_mode == SliderMode.Fixed)
            {
                bool shiftHeld = false;

#if ENABLE_LEGACY_INPUT_MANAGER
                shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#elif QFS_INPUT_SYSTEM
                var keyboard = UnityEngine.InputSystem.Keyboard.current;

                if (keyboard != null)
                {
                    shiftHeld =
                        keyboard.leftShiftKey.isPressed ||
                        keyboard.rightShiftKey.isPressed;
                }
#endif
                if (shiftHeld)
                {
                    // Shift+click splits Fixed into Range
                    _minValue = Mathf.Min(clickValue, _fixedValue);
                    _maxValue = Mathf.Max(clickValue, _fixedValue);
                    SetMode(SliderMode.Range);
                    return;
                }

                _draggingThumb = _minThumb;
                _isDragging = true;
                SetFixedValue(clickValue);
            }
            else if (_mode == SliderMode.Range)
            {
                var distToMin = Mathf.Abs(clickValue - _minValue);
                var distToMax = Mathf.Abs(clickValue - _maxValue);
                _draggingThumb = distToMin <= distToMax ? _minThumb : _maxThumb;
                _isDragging = true;
                UpdateDragValue(eventData);
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging) return;
            UpdateDragValue(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _isDragging = false;
            _draggingThumb = null;
        }

        private void UpdateDragValue(PointerEventData eventData)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _track, eventData.position, eventData.pressEventCamera, out var localPoint))
                return;

            var newValue = LocalXToValue(localPoint.x);

            if (_mode == SliderMode.Fixed)
            {
                SetFixedValue(newValue);
            }
            else if (_mode == SliderMode.Range)
            {
                if (_draggingThumb == _minThumb)
                    SetRange(newValue, _maxValue);
                else
                    SetRange(_minValue, newValue);
            }
        }

        private float LocalXToValue(float localX)
        {
            var trackWidth = _track.rect.width;
            var normalized = Mathf.Clamp01((localX + trackWidth * 0.5f) / trackWidth);
            return Mathf.Lerp(_minLimit, _maxLimit, normalized);
        }

        private float ValueToLocalX(float value)
        {
            var trackWidth = _track.rect.width;
            var normalized = Mathf.InverseLerp(_minLimit, _maxLimit, value);
            return Mathf.Lerp(-trackWidth * 0.5f, trackWidth * 0.5f, normalized);
        }

        private void UpdateVisuals()
        {
            if (_canvasGroup != null)
                _canvasGroup.alpha = _mode == SliderMode.Random ? _dimmedAlpha : 1f;

            if (_minThumb == null || _maxThumb == null || _track == null || _fill == null)
                return;

            if (_mode == SliderMode.Fixed)
            {
                _minThumb.gameObject.SetActive(true);
                _maxThumb.gameObject.SetActive(false);
                _fill.gameObject.SetActive(false);

                _minThumb.anchoredPosition = new Vector2(ValueToLocalX(_fixedValue), _minThumb.anchoredPosition.y);
            }
            else if (_mode == SliderMode.Range)
            {
                _minThumb.gameObject.SetActive(true);
                _maxThumb.gameObject.SetActive(true);
                _fill.gameObject.SetActive(true);

                var minX = ValueToLocalX(_minValue);
                var maxX = ValueToLocalX(_maxValue);
                var thumbHalfW = _minThumb.sizeDelta.x * 0.5f;

                _minThumb.anchoredPosition = new Vector2(minX - thumbHalfW, _minThumb.anchoredPosition.y);
                _maxThumb.anchoredPosition = new Vector2(maxX + thumbHalfW, _maxThumb.anchoredPosition.y);

                var trackLeft = _track.localPosition.x - _track.rect.width * _track.pivot.x;
                var fillLeftX = trackLeft + minX + _track.rect.width * 0.5f;
                var fillRightX = trackLeft + maxX + _track.rect.width * 0.5f;
                _fill.anchorMin = new Vector2(0.5f, 0.5f);
                _fill.anchorMax = new Vector2(0.5f, 0.5f);
                _fill.sizeDelta = new Vector2(fillRightX - fillLeftX, _track.rect.height);
                _fill.anchoredPosition = new Vector2((fillLeftX + fillRightX) * 0.5f, 0f);
            }
            else
            {
                _minThumb.gameObject.SetActive(false);
                _maxThumb.gameObject.SetActive(false);
                _fill.gameObject.SetActive(false);
            }

            UpdateIndicator();
        }

        private void UpdateIndicator()
        {
            if (_valueIndicator == null || _track == null) return;
            var showIndicator = _mode == SliderMode.Range || _mode == SliderMode.Random;
            _valueIndicator.gameObject.SetActive(showIndicator);
            if (showIndicator)
                _valueIndicator.anchoredPosition = new Vector2(ValueToLocalX(_indicatorValue), 0f);
        }

        private float _cachedTrackWidth;

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            if (_track == null) return;
            var w = _track.rect.width;
            if (Mathf.Approximately(w, _cachedTrackWidth)) return;
            _cachedTrackWidth = w;
            UpdateVisuals();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            if (!Application.isPlaying)
                UpdateVisuals();
        }
#endif
    }
}
