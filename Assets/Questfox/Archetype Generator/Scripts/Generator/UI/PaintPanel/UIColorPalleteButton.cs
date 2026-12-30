using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIColorPalleteButton : MonoBehaviour
    {
        [SerializeField] private GameObject _selectedMark;
        [SerializeField] private Transform _parent;
        [SerializeField] private Image _color;
        [SerializeField] private TMP_Dropdown _weightDropdown;
        [SerializeField] private Button _button;
        [SerializeField] private Button _deleteCustomColorButton;
        private int _colorCount;
        private Palette _palette;
        private UIPaintPanel _paintPanel;
        private bool _allowChange;
        private UICustomColorPanel _customColorPanel;
        private List<Image> _colorImages = new();
        private ColorCategory _colorCategory;
        private ColorPaletteSO _savedColorPalette;
        private Vector2? _customColorPanelOffset;

        public ColorPaletteSO SavedColorPalette => _savedColorPalette;
        public Palette Palette => _palette;
        public bool IsSelected => _selectedMark != null && _selectedMark.activeSelf;

        private void OnEnable()
        {
            _button.onClick.AddListener(OnButtonClick);
            _deleteCustomColorButton.onClick.AddListener(DeleteCustomColor);
            _weightDropdown.onValueChanged.AddListener(OnWeightDropdownValueChanged);
        }

        private void OnDisable()
        {
            _button.onClick.RemoveListener(OnButtonClick);
            _deleteCustomColorButton.onClick.RemoveListener(DeleteCustomColor);
            _weightDropdown.onValueChanged.RemoveListener(OnWeightDropdownValueChanged);
        }

        public void Populate(ColorCategory colorCategory, Palette palette, int colorCount, UIPaintPanel paintPanel, UICustomColorPanel customColorPanel, ColorPaletteSO savedColorPalette, bool? allowChange = null, Vector2? customColorPanelOffset = null)
        {
            _palette = palette ?? new Palette();
            _customColorPanelOffset = customColorPanelOffset;
            
            if (_palette.Colors.Count < colorCount)
            {
                var color = _palette.Colors[^1];
                for (int i = _palette.Colors.Count; i < colorCount; i++)
                    _palette.Colors.Add(color.Copy());
            }
            
            for (int i = _parent.childCount - 1; i >= 0; i--)
                Destroy(_parent.GetChild(i).gameObject);

            for (int i = 0; i < colorCount; i++)
            {
                var colorImage = Instantiate(_color, _parent);
                colorImage.fillAmount = (i+1.0f) / colorCount;
                colorImage.transform.SetAsFirstSibling();
                _colorImages.Add(colorImage);
            }
            UpdateColorImages();

            _colorCategory = colorCategory;
            _colorCount = colorCount;
            _paintPanel = paintPanel;
            _allowChange = allowChange ?? palette.IsCustomPalette;
            _deleteCustomColorButton.gameObject.SetActive(_allowChange || RecipeManager.Instance.DevMode);
            _customColorPanel = customColorPanel;
            _savedColorPalette = savedColorPalette;
        }
        
        public bool Matches(List<Palette> palettes) => palettes.Any(p => p.IsEqual(_palette));

        public void SetSelected(bool selected, Palette matchingPalette)
        {
            if (_selectedMark != null)
                _selectedMark.SetActive(selected);
            if (_weightDropdown != null)
            {
                _weightDropdown.gameObject.SetActive(selected && RecipeManager.Instance.CurrentRecipe.IsArchetype);
                if (selected && matchingPalette != null)
                {
                    string weight = matchingPalette.Weight.ToString(CultureInfo.InvariantCulture);
                    int index = _weightDropdown.options.FindIndex(option => option.text == weight);
                    if (index >= 0)
                        _weightDropdown.SetValueWithoutNotify(index);
                }
            }
        }

        public void OnWeightDropdownValueChanged(int newWeightIdx) => OnWeightChanged(float.Parse(_weightDropdown.options[newWeightIdx].text, CultureInfo.InvariantCulture));
        public void OnWeightChanged(float weightAsFloat)
        {
            _paintPanel.SetWeight(_palette, weightAsFloat);
        }
        
        public void OnButtonClick() => Select(removeOnSelectedAgain: true);

        // Used right after this button's palette was just created (see UIPaintPanel.AddCustomColor)
        // instead of OnButtonClick — the new palette starts out as a color-for-color clone of
        // whichever one was selected before it, so in multi-select mode (archetypes) SelectPalette's
        // by-value matching would otherwise treat this exactly like re-clicking that already-selected
        // swatch and toggle it back off (removeOnSelectedAgain) instead of selecting the new one.
        public void SelectAsNewlyCreated() => Select(removeOnSelectedAgain: false);

        private void Select(bool removeOnSelectedAgain)
        {
            var creator = CharacterCreator.Instance;
            var previousEdit = creator != null ? creator.EditedItemColor : default;
            if (creator != null && _customColorPanel != null && (_allowChange || RecipeManager.Instance.DevMode))
                creator.EditedItemColor = (_paintPanel.DefinitionBaseSo, _palette);

            _paintPanel.SelectPalette(_palette, removeOnSelectedAgain, out bool added, this);

            // Clicking a selected combination takes it out instead; the picker stays on the one it showed.
            if (!added && creator != null)
                creator.EditedItemColor = previousEdit;

            if (_customColorPanel != null && added)
            {
                if (_allowChange || RecipeManager.Instance.DevMode)
                    SetCustomColorPanel();
                else
                    _customColorPanel.Close();
            }
        }

        public void SetCustomColorPanel(bool updatePosition = true)
        {
            _customColorPanel.Populate(_palette, _colorCount, this, _paintPanel);
            if (updatePosition && _customColorPanelOffset != null)
                _customColorPanel.transform.position = transform.position + (Vector3)_customColorPanelOffset;
        }

        public void UpdatePalette(Palette palette)
        {
            _palette = palette;
            UpdateColorImages();

            _paintPanel.SelectPalette(_palette, false, out _, this);
        }

        public void SavePalette()
        {
            _savedColorPalette ??= DefinitionsManager.Instance.SavePalette(_colorCategory, _paintPanel.DefinitionBaseSo, _palette);

            _savedColorPalette.UpdateColors(_palette);

            // No other color is available for this item yet, so this one becomes the default.
            if (_paintPanel.HasNoDefaultPalette)
                _paintPanel.SetAsDefaultPalette(_palette);
        }

        private void UpdateColorImages()
        {
            for (int i = 0; i < _colorImages.Count; i++)
            {
                var color = _palette.Colors[Mathf.Min(_palette.Colors.Count - 1, i)].Color;
                _colorImages[i].color = color;
            }
        }

        public void DeleteCustomColor()
        {
            ModalWindow.Instance.Show($"Are you sure you want to delete this Color Palette?", "", "Yes", "No", () =>
            {
                DefinitionsManager.Instance.DeletePalette(_savedColorPalette);
                _paintPanel?.DeselectPalette(_palette);
                Destroy(this.gameObject);
            });
        }
    }
}
