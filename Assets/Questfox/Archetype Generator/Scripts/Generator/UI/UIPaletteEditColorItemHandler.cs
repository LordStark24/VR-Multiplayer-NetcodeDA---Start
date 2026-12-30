using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    /// <summary>
    /// Handles a single color preset item within the palette edit sub-panel.
    /// Shows a color swatch, the preset name, and a remove button.
    /// </summary>
    internal class UIPaletteEditColorItemHandler : MonoBehaviour
    {
        [SerializeField] private Image _colorSwatch;
        [SerializeField] private TextMeshProUGUI _presetNameText;
        [SerializeField] private Button _removeButton;

        private ColorPresetSO _presetSO;
        private Action<ColorPresetSO> _onRemoveCallback;

        public void SetupUI(ColorPresetSO preset, Action<ColorPresetSO> onRemoveCallback)
        {
            
        }

        private void OnRemoveClicked()
        {
            _onRemoveCallback?.Invoke(_presetSO);
        }

        private void OnDestroy()
        {
            _removeButton.onClick.RemoveAllListeners();
        }
    }
}
