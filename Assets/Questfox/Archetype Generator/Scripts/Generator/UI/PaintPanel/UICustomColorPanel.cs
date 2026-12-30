using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UICustomColorPanel : MonoBehaviour
    {
        [SerializeField] private UIColorWheelPanel _colorWheelPanel;
        [SerializeField] private UICustomColorChannel _colorChannel;
        [SerializeField] private Transform _parent;
        
        [Header("Dev panel")]
        [SerializeField] private Toggle _defaultColorToggle;
        [SerializeField] private Toggle _customColorToggle;
        [SerializeField] private GameObject _devModeContent;
        
        private Palette _currentPalette;
        public UIColorPalleteButton ColorPaletteButton => _colorPaletteButton;
        private UIColorPalleteButton _colorPaletteButton;
        private UIPaintPanel _paintPanel;
        private readonly List<UICustomColorChannel> _colorChannels = new();

        public bool IsOpen => _colorWheelPanel != null && _colorWheelPanel.gameObject.activeSelf;

        public UIPaintPanel CurrentPaintPanel => _paintPanel;

        public void Populate(Palette currentPalette, int colorCount, UIColorPalleteButton colorPaletteButton, UIPaintPanel paintPanel)
        {
            _colorWheelPanel.gameObject.SetActive(true);
            _currentPalette = currentPalette;
            _colorPaletteButton = colorPaletteButton;
            _paintPanel = paintPanel;

            _customColorToggle.SetIsOnWithoutNotify(currentPalette.IsCustomPalette);
            _customColorToggle.onValueChanged.AddListener(SetCustomColor);
            _defaultColorToggle.SetIsOnWithoutNotify(paintPanel.IsDefaultPalette(currentPalette));
            _defaultColorToggle.onValueChanged.AddListener((value) => { if (value) paintPanel.SetAsDefaultPalette(_currentPalette); });
            _devModeContent.SetActive(RecipeManager.Instance.DevMode);
            
            for (int i = _parent.childCount - 1; i >= 0; i--)
                Destroy(_parent.GetChild(i).gameObject);

            _colorChannels.Clear();

            bool isHair = _paintPanel != null && _paintPanel.ColorCategory == ColorCategory.Hair;

            for (int i = 0; i < colorCount; i++)
            {
                var color = currentPalette.Colors[i];
                var colorChannelInstance = Instantiate(_colorChannel, _parent);
                var title = isHair ? HairChannelTitle(i) : string.Empty;
                colorChannelInstance.Populate(_colorWheelPanel, i, color, title, OnColorChanged, OnFinishChangingColor, OnColorChannelSelected);
                _colorChannels.Add(colorChannelInstance);
            }

            OnColorChannelSelected(_colorChannels.Count > 0 ? _colorChannels[0] : null);
        }

        private static string HairChannelTitle(int index) => index switch
        {
            0 => "Hair",
            1 => "Tie",
            _ => string.Empty,
        };

        private void OnColorChannelSelected(UICustomColorChannel selected)
        {
            foreach (var channel in _colorChannels)
                channel.SetSelected(channel == selected);
        }

        private void SetCustomColor(bool value)
        {
            _currentPalette.IsCustomPalette = value; 
            _colorPaletteButton?.UpdatePalette(_currentPalette);
        }
        
        public void Close()
        {
            _colorWheelPanel.gameObject.SetActive(false);
            if (CharacterCreator.Instance != null)
                CharacterCreator.Instance.EditedItemColor = default;
        }

        public void OnColorChanged(InlineColorData color, int index)
        {
            if (index >= _currentPalette.Colors.Count)
                return;
            
            _currentPalette.Colors[index] = color;
            _colorPaletteButton?.UpdatePalette(_currentPalette);
        }
        
        private void OnFinishChangingColor()
        {
            _colorPaletteButton?.SavePalette();
        }
    }
}
