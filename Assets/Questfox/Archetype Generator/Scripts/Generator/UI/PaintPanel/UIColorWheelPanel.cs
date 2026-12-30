using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal class UIColorWheelPanel : MonoBehaviour
    {
        [SerializeField] private GameObject _content;
        [SerializeField] private UIColorWheelPicker _wheelPicker;
        [SerializeField] private UIBrightnessSliderPicker _brightnessSlider;
        [SerializeField] private UITransparencySliderPicker _transparencySlider;
        [SerializeField] private Image _colorDisplayer;
        [SerializeField] private TMP_InputField _colorInputField;
        [SerializeField] private Button _colorPickerTool;
        
        public UnityEvent<Color> OnColorChanged;
        public UnityEvent OnFinishChangingColor;
        public float CurrentHue;
        public float CurrentSaturation;
        public float CurrentBrightness;
        public float CurrentTransparency;
        public Color CurrentColor
        {
            get
            {
                Color color = Color.HSVToRGB(CurrentHue, CurrentSaturation, CurrentBrightness);
                color.a = CurrentTransparency;
                return color;
            }
        }
        
        private RectTransform rectTransform;

        // The pickers on show, so the preview character's double-click gaze hold can stay out of their way.
        private static readonly List<UIColorWheelPanel> s_open = new List<UIColorWheelPanel>();
        internal static bool AnyOpen
        {
            get
            {
                foreach (var panel in s_open)
                    if (panel != null && (panel._content == null || panel._content.activeInHierarchy)) return true;
                return false;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_open.Clear();

        private void OnEnable() { if (!s_open.Contains(this)) s_open.Add(this); }
        private void OnDisable() => s_open.Remove(this);

        private void Awake()
        {
            rectTransform = GetComponent<RectTransform>();
            // The hex field had nothing a click could land on (no background, and its texts are laid out 0 high), so it
            // could not be selected for copying or typing: a click there went to the panel behind it. A see-through
            // background takes the click; the field then selects its whole value.
            if (_colorInputField != null && _colorInputField.GetComponent<Graphic>() == null)
            {
                var clickArea = _colorInputField.gameObject.AddComponent<Image>();
                clickArea.color = Color.clear;
                clickArea.raycastTarget = true;
            }
        }

        void Update()
        {
            if (ColorPickerTool.IsActive)
                return;

            bool clicked = false;
            Vector2 mousePosition = default;

#if ENABLE_LEGACY_INPUT_MANAGER
            clicked = Input.GetMouseButtonDown(0);
            mousePosition = Input.mousePosition;
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;

            if (mouse == null)
                return;

            clicked = mouse.leftButton.wasPressedThisFrame;
            mousePosition = mouse.position.ReadValue();
#endif

            if (!clicked)
                return;

            // Verify if the click location falls inside the Image's RectTransform boundaries
            bool isInside = RectTransformUtility.RectangleContainsScreenPoint(rectTransform, mousePosition, null);

            if (!isInside)
            {
                gameObject.SetActive(false);
            }
        }

        public void Populate(Color color, UnityAction<Color> onColorChanged, UnityAction onFinishChangingColor)
        {
            _transparencySlider.gameObject.SetActive(color.a != 1);
            gameObject.SetActive(true);
            _content.SetActive(true);

            Canvas.ForceUpdateCanvases();

            OnColorChanged.RemoveAllListeners();
            OnFinishChangingColor.RemoveAllListeners();

            ResetColors(color);
            
            OnColorChanged.AddListener(onColorChanged);
            OnColorChanged.AddListener(ResetColors);
            OnFinishChangingColor.AddListener(onFinishChangingColor);
            
            // Added once: every opening of the panel added them again, so one typed hex value was applied once per opening.
            _colorInputField.onEndEdit.RemoveListener(OnColorInputFieldValueChanged);
            _colorInputField.onEndEdit.AddListener(OnColorInputFieldValueChanged);
            if (_pickerToolClick != null) _colorPickerTool.onClick.RemoveListener(_pickerToolClick);
            _colorPickerTool.onClick.AddListener(_pickerToolClick ??= OnPickerToolClick);
        }

        private UnityAction _pickerToolClick;
        private void OnPickerToolClick()
        {
            // Hovering only previews in the panel itself (wheel/slider/swatch) via ResetColors —
            // it must not touch OnColorChanged, since that's what actually applies to the model.
            // Only a real click applies + commits.
            ColorPickerTool.ActivateColorPicker(
                hoveredColorChanged: ResetColors,
                pickedColor: () =>
                {
                    OnColorChanged?.Invoke(CurrentColor);
                    OnFinishChangingColor?.Invoke();
                });
        }

        // A hex value typed or pasted in (Enter or leaving the field): 3 or 6 digits, with or without '#'. The colour's
        // own transparency stays. Anything else, or the same colour, only puts the current value back in the field.
        private void OnColorInputFieldValueChanged(string newValue)
        {
            Color current = CurrentColor;
            if (TryParseHex(newValue, out Color color))
            {
                color.a = current.a;
                if (ColorUtility.ToHtmlStringRGB(color) != ColorUtility.ToHtmlStringRGB(current))
                {
                    OnColorChanged?.Invoke(color);
                    OnFinishChangingColor?.Invoke();
                    return;
                }
            }
            _colorInputField.SetTextWithoutNotify(ColorUtility.ToHtmlStringRGB(current));
        }

        internal static bool TryParseHex(string text, out Color color)
        {
            color = default;
            if (string.IsNullOrEmpty(text)) return false;
            string hex = text.Trim();
            if (hex.StartsWith("#")) hex = hex.Substring(1);
            if (hex.Length != 3 && hex.Length != 6) return false;
            foreach (char c in hex)
                if (!Uri.IsHexDigit(c)) return false;
            return ColorUtility.TryParseHtmlString("#" + hex, out color);
        }
        
        public void ResetColors(Color color)
        {
            Color.RGBToHSV(color, out float h, out float s, out float v);

            CurrentHue = h;
            CurrentSaturation = s;
            CurrentBrightness = v;
            CurrentTransparency = color.a;
            
            _wheelPicker.SetHS(h, s);
            _brightnessSlider.OnColorChanged(color);
            _transparencySlider.OnColorChanged(color);
            
            _colorDisplayer.color = color;
            _colorInputField.text = ColorUtility.ToHtmlStringRGB(color);
        }

        public void FinishChangingColor() => OnFinishChangingColor?.Invoke();
        
        public void ColorBaseChanged(float hue, float saturation)
        {
            CurrentHue = hue;
            CurrentSaturation = saturation;
            
            OnColorChanged?.Invoke(CurrentColor);
        }

        public void BrightnessChanged(float brightness)
        {
            CurrentBrightness = brightness;
            
            OnColorChanged?.Invoke(CurrentColor);
        }
        
        public void TransparencyChanged(float transparency)
        {
            CurrentTransparency = transparency;
            
            OnColorChanged?.Invoke(CurrentColor);
        }

    }
}
