using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UICustomColorChannel : MonoBehaviour
    {
        [SerializeField] private Image _colorImage;
        [SerializeField] private TMP_Text _colorTitle;
        [SerializeField] private Button _button;
        private Action<InlineColorData, int> _onColorChanged;
        private Action _onFinishChangingColor;
        private Action<UICustomColorChannel> _onSelected;
        private UIColorWheelPanel _colorWheelPanel;
        private int _index;
        public InlineColorData Color => _color;
        private InlineColorData _color;

        private void OnEnable() => _button.onClick.AddListener(OnButtonClick);
        private void OnDisable() => _button.onClick.RemoveListener(OnButtonClick);

        public void Populate(UIColorWheelPanel colorWheelPanel, int index, InlineColorData color, string title, Action<InlineColorData, int> onColorChanged, Action onFinishChangingColor, Action<UICustomColorChannel> onSelected)
        {
            _onColorChanged = onColorChanged;
            _onFinishChangingColor = onFinishChangingColor;
            _onSelected = onSelected;
            _colorWheelPanel = colorWheelPanel;
            _index = index;

            if (_colorTitle != null)
                _colorTitle.text = title;

            UpdateColor(color);

            if (index == 0)
            {
                if (_colorWheelPanel.gameObject.activeInHierarchy)
                    _colorWheelPanel.Populate(_color.Color, OnColorChanged, OnFinishChangingColor);
            }
        }

        public void SetSelected(bool selected)
        {
            if (_colorTitle != null)
                _colorTitle.gameObject.SetActive(selected && !string.IsNullOrEmpty(_colorTitle.text));
        }

        public void UpdateColor(InlineColorData newColor)
        {
            _color = newColor;
            _colorImage.color = newColor.Color;
        }

        private void OnButtonClick()
        {
            _colorWheelPanel.gameObject.SetActive(true);
            _colorWheelPanel.Populate(_color.Color, OnColorChanged, OnFinishChangingColor);
            _onSelected?.Invoke(this);
        }

        private void OnColorChanged(Color newColor)
        {
            _color.Color = newColor;
            UpdateColor(_color);
            _onColorChanged?.Invoke(_color, _index);
        }

        private void OnFinishChangingColor()
        {
            _onFinishChangingColor?.Invoke();
        }
    }
}
