using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal abstract class UICustomizationSlider : MonoBehaviour
    {
        public enum SliderMode
        {
            None,
            SingleMode,
            DualSliderMode,
        }
        
        [SerializeField] protected float _minSliderSize = 0;
        [SerializeField] protected float _maxSliderSize = 100;
        // When true, _maxSliderSize renders/drags on the left and _minSliderSize on the right.
        protected bool _invert = false;

        [SerializeField] protected TMP_Text _title;
        [SerializeField] protected TMP_Text _valueDisplay;
        [SerializeField] protected Slider _slider;
        [SerializeField] protected RangedSlider _rangedSlider;
        [SerializeField] protected Button _randomizeButton;
        [SerializeField] private SliderMode _overrideSliderMode = SliderMode.None;
        
        private RangedFloat _currentValue;
        private bool _isUpdating;

        protected virtual SliderMode Mode
        {
            get
            {
                if (_overrideSliderMode == SliderMode.None)
                    return _mode;

                return _overrideSliderMode;
            }
        }
        protected virtual SliderMode _mode => SliderMode.SingleMode;

        protected virtual void Awake()
        {
            UpdateLimits();

            _slider.onValueChanged.AddListener(OnValueChange);
            _rangedSlider.OnValueChanged.AddListener(OnValueChange);
            _rangedSlider.OnDragValue.AddListener(OnRangedHandleDragged);
            _randomizeButton.onClick.AddListener(Randomize);

            _slider.gameObject.AddComponent<RecipeHistoryGesture>();
            _rangedSlider.gameObject.AddComponent<RecipeHistoryGesture>();

            var sliderDragGesture = _slider.gameObject.AddComponent<SliderDragGesture>();
            sliderDragGesture.OnDragBegin = OnDragBegin;
            sliderDragGesture.OnDragEnd = OnDragEnd;

            var rangedSliderDragGesture = _rangedSlider.gameObject.AddComponent<SliderDragGesture>();
            rangedSliderDragGesture.OnDragBegin = OnDragBegin;
            rangedSliderDragGesture.OnDragEnd = OnDragEnd;
        }

        protected virtual void OnDestroy()
        {
            _slider.onValueChanged.RemoveListener(OnValueChange);
            _rangedSlider.OnValueChanged.RemoveListener(OnValueChange);
            _rangedSlider.OnDragValue.RemoveListener(OnRangedHandleDragged);
            _randomizeButton.onClick.RemoveListener(Randomize);
        }

        protected void UpdateLimits()
        {
            _isUpdating = true;
            _slider.minValue = _minSliderSize;
            _slider.maxValue = _maxSliderSize;
            _slider.direction = _invert ? Slider.Direction.RightToLeft : Slider.Direction.LeftToRight;
            _rangedSlider.Limits = new RangedFloat(_minSliderSize, _maxSliderSize);
            _rangedSlider.Invert = _invert;
            _isUpdating = false;
        }

        public void SetSliderMode()
        {
            _isUpdating = true;
            _slider.gameObject.SetActive(Mode == SliderMode.SingleMode);
            _rangedSlider.gameObject.SetActive(Mode == SliderMode.DualSliderMode);
            _isUpdating = false;
        }

        public void UpdateValue(RangedFloat value)
        {
            _isUpdating = true;
            _slider.SetValueWithoutNotify(value.Min);
            _rangedSlider.SetValue(value);
            _currentValue = value;
            if (_currentValue != null && _valueDisplay != null)
            {
                _valueDisplay.gameObject.SetActive(RecipeManager.Instance?.DevMode ?? false);
                _valueDisplay.text = RangedSlider.FormatValue(_currentValue.Min, _maxSliderSize - _minSliderSize);
            }
            _isUpdating = false;
        }

        public void OnValueChange(float value)
        {
            if (_isUpdating) return;

            if (_currentValue != null && Mathf.Approximately(_currentValue.Min, value))
                return;

            if (Mode == SliderMode.SingleMode)
                OnValueChange((RangedFloat)value);
        }

        private void OnRangedHandleDragged(float heldValue) => PreviewValue(heldValue);
        private void Randomize() => RandomizeValue();

        public abstract void OnValueChange(RangedFloat value);

        protected abstract void PreviewValue(float heldValue);

        public abstract void RandomizeValue();

        // Fired on pointer down/up over either slider variant — see SliderDragGesture. Lets a subclass
        // (e.g. UIBlendShapeSlider) react to the start/end of a drag gesture, as opposed to every
        // intermediate value change.
        protected virtual void OnDragBegin() { }
        protected virtual void OnDragEnd() { }
    }
}
