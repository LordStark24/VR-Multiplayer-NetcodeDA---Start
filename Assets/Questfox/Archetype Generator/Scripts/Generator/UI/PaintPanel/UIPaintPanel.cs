using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using TMPro;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace QFS
{
    internal abstract class UIPaintPanel : MonoBehaviour
    {
        public DefinitionBaseSO DefinitionBaseSo;
        public UnityAction<List<Palette>> OnPaletteChanged;
        
        [SerializeField] protected UICustomColorPanel _customColorPanel;
        [SerializeField] protected GameObject _content;
        [SerializeField] protected TMP_Dropdown _baseCategoryDropdown;
        [SerializeField] protected GameObject _devModeContent;
        public ColorCategory ColorCategory => _colorCategory;
        [SerializeField] protected ColorCategory _colorCategory;
        [SerializeField] protected int _colorCount;

        [Header("Palette section")]
        [SerializeField] protected UIColorPalleteButton _colorPalettePrefab;
        [SerializeField] protected Button _plusButtonPrefab;
        [SerializeField] protected Transform _paletteSectionParent;
        
        [Header("Copy and Paste")]
        [SerializeField] protected Button _copyButton;
        [SerializeField] protected Button _pasteButton;

        protected List<UIColorPalleteButton> _colorPaletteInstances = new();
        protected List<Palette> _availablePalettes = new();
        protected List<Palette> _currentPalettes;

        private static readonly Dictionary<Type, List<Palette>> _copiedPalettesByPanelType = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => _copiedPalettesByPanelType.Clear();

        protected List<Palette> _coppiedPalette
        {
            get
            {
                var type = GetType();
                if (!_copiedPalettesByPanelType.TryGetValue(type, out var list))
                    _copiedPalettesByPanelType[type] = list = new List<Palette>();
                return list;
            }
        }

        protected UnityAction _onClose;
        protected bool _allowMultipleColorsSelected;
        protected virtual bool AllowMultipleColorsSelected => _allowMultipleColorsSelected;
        protected bool? _allowChange;

        private bool _restoreCaptured;
        private bool _restorePreWasOwner;
        private int _restorePreEditedId = -1;
        private UIColorPalleteButton _lastClickedButton;
        private RecipeHistory _history;

        public virtual void Populate(ColorCategory colorCategory, int colorCount, List<Palette> selectedColorPalette, bool allowMultipleColorsSelected, bool? allowChange,
            UnityAction<List<Palette>> onPaletteChanged, UnityAction onClose, DefinitionBaseSO definitionBase = null)
        {
            DefinitionBaseSo = definitionBase;
            UpdateBaseCategoryDropdown();

            _onClose?.Invoke();
            
            OnPaletteChanged = onPaletteChanged;
            _onClose = onClose;
            _colorCategory = colorCategory;
            _allowChange = allowChange;
            _currentPalettes = selectedColorPalette;
            _colorCount = colorCount;
            _allowMultipleColorsSelected = allowMultipleColorsSelected;

            if (_customColorPanel != null && _customColorPanel.CurrentPaintPanel == this)
                _customColorPanel.Close();

            UpdateAvailablePalettes(colorCategory);
        }

        public void ClearCallbacksIfOwnedBy(object owner)
        {
            if (_onClose != null && ReferenceEquals(_onClose.Target, owner))
                _onClose = null;
            if (OnPaletteChanged != null && ReferenceEquals(OnPaletteChanged.Target, owner))
                OnPaletteChanged = null;
        }

        protected void UpdateAvailablePalettes(ColorCategory colorCategory)
        {
            _colorCategory = colorCategory;
            
            var paletteList = DefinitionsManager.Instance.GetActivePalettesAsPalette(colorCategory, DefinitionBaseSo, RecipeManager.Instance.CurrentRecipe.BodyDefinitionData);

            // Sorting availablePalettes so all custom palettes are at the end
            paletteList = paletteList
                .OrderBy(p => p.IsCustomPalette)
                .ToList();

            ClearAllChildren(_paletteSectionParent);
            _colorPaletteInstances.Clear();
            _availablePalettes.Clear();
            _lastClickedButton = null;

            if ((_customColorPanel != null && _allowChange != false) || RecipeManager.Instance.DevMode)
            {
                // Add custom color button
                var plusButton = Instantiate(_plusButtonPrefab, _paletteSectionParent);
                plusButton.onClick.AddListener(AddCustomColor);
            }

            // Add options
            for (int i = 0; i < paletteList.Count; i++)
            {
                var palette = paletteList[i];
                var savedColorPalette = DefinitionsManager.Instance.GetMatchingCustomColorPaletteForCategory(colorCategory, DefinitionBaseSo, palette);
                AddOption(palette, savedColorPalette);
            }
            
            _content.SetActive(true);
        }

        protected virtual UIColorPalleteButton AddOption(Palette palette, ColorPaletteSO savedColorPalette)
        {
            return AddOptionInstance(palette, savedColorPalette, null);
        }
        protected UIColorPalleteButton AddOptionInstance(Palette palette, ColorPaletteSO savedColorPalette, Vector2? customColorPanelOffset)
        {
            var paletteInstance = Instantiate(_colorPalettePrefab, _paletteSectionParent);

            if (_customColorPanel != null) // Put it as second last child, so + button remains as last child
                paletteInstance.transform.SetSiblingIndex(Mathf.Max(_paletteSectionParent.childCount - 2, 0));

            paletteInstance.Populate(_colorCategory, palette, _colorCount, this, _customColorPanel, savedColorPalette, _allowChange, customColorPanelOffset);
            _colorPaletteInstances.Add(paletteInstance);
            _availablePalettes.Add(palette);
            RefreshSelectionMarks();

            return paletteInstance;
        }

        private void RefreshSelectionMarks()
        {
            var selected = new HashSet<UIColorPalleteButton>();
            var resolvedValues = new List<Palette>();

            foreach (var equipped in _currentPalettes)
            {
                if (resolvedValues.Any(v => v.IsEqual(equipped)))
                    continue;
                resolvedValues.Add(equipped);

                var candidates = _colorPaletteInstances.Where(b => equipped.IsEqual(b.Palette)).ToList();
                if (candidates.Count == 0)
                    continue;

                var winner = candidates.Count == 1
                    ? candidates[0]
                    : candidates.FirstOrDefault(b => b == _lastClickedButton) ?? candidates.FirstOrDefault(b => b.IsSelected) ?? candidates[0];

                selected.Add(winner);
            }

            foreach (var button in _colorPaletteInstances)
            {
                bool isSelected = selected.Contains(button);
                var matchingPalette = isSelected ? _currentPalettes.FirstOrDefault(p => p.IsEqual(button.Palette)) : null;
                button.SetSelected(isSelected, matchingPalette);
            }
        }

        private void Awake()
        {
            _content.SetActive(false);
            InitializeBaseCategoryDropdown();
            RuntimeColorPaletteStore.OnPaletteLibraryRestored += OnPaletteLibraryRestored;
            _history = RecipeHistory.Instance;
            _history.OnHistoryNavigatedTo += OnRecipeHistoryNavigated;
        }

        private void OnDestroy()
        {
            RuntimeColorPaletteStore.OnPaletteLibraryRestored -= OnPaletteLibraryRestored;
            if (!ReferenceEquals(_history, null))
                _history.OnHistoryNavigatedTo -= OnRecipeHistoryNavigated;
            Close();
        }

        private void OnPaletteLibraryRestored()
        {
            if (_content == null || !_content.activeSelf || _currentPalettes == null)
                return;

            CaptureCustomColorPanelStateIfNeeded();

            UpdateAvailablePalettes(_colorCategory);
        }

        private void CaptureCustomColorPanelStateIfNeeded()
        {
            if (!RecipeHistory.Instance.IsRestoring || _restoreCaptured)
                return;

            _restoreCaptured = true;
            _restorePreWasOwner = _customColorPanel != null && _customColorPanel.IsOpen && _customColorPanel.CurrentPaintPanel == this;
            _restorePreEditedId = _restorePreWasOwner ? (_customColorPanel.ColorPaletteButton?.SavedColorPalette?.Id ?? -1) : -1;
        }

        private void OnRecipeHistoryNavigated(CharacterRecipeSO recipe)
        {
            if (!_restoreCaptured)
                return;
            _restoreCaptured = false;

            if (!_restorePreWasOwner || _content == null || !_content.activeSelf)
                return;

            var sameButton = _restorePreEditedId >= 0
                ? _colorPaletteInstances.Find(b => b.SavedColorPalette != null && b.SavedColorPalette.Id == _restorePreEditedId)
                : null;

            if (sameButton != null && sameButton.IsSelected)
            {
                sameButton.SetCustomColorPanel(false);
                return;
            }

            var replacement = FindSoleNewlySelectedCustomButton(sameButton, null);
            if (replacement != null)
                replacement.SetCustomColorPanel();
            else if (_customColorPanel != null && _customColorPanel.CurrentPaintPanel == this)
                _customColorPanel.Close();
        }

        private UIColorPalleteButton FindSoleNewlySelectedCustomButton(UIColorPalleteButton excluding, List<Palette> oldPalettes)
        {
            UIColorPalleteButton found = null;
            foreach (var button in _colorPaletteInstances)
            {
                if (button == excluding || !button.IsSelected)
                    continue;
                if (oldPalettes != null && oldPalettes.Any(p => p.IsEqual(button.Palette)))
                    continue;

                if (found != null)
                    return null;
                found = button;
            }

            return found != null && (found.SavedColorPalette?.IsCustomPalette ?? false) ? found : null;
        }

        public virtual void Open()
        {
            if (_customColorPanel != null && RecipeHistory.Instance.IsRestoring == false)
                _customColorPanel.Close();

            if (_copyButton != null && _pasteButton != null)
            {
                _copyButton.onClick.AddListener(CopyPalettes);
                _pasteButton.onClick.AddListener(PastePalettes);
            }
        }

        public virtual void Close()
        {
            if (_content != null)
                _content.SetActive(false);

            if (_customColorPanel != null && _customColorPanel.CurrentPaintPanel == this)
                _customColorPanel.Close();

            _onClose?.Invoke();
            _onClose = null;
        }

        public abstract bool IsDefaultPalette(Palette palette);
        public abstract void SetAsDefaultPalette(Palette palette);

        // True when nothing is currently set as the default palette, so a freshly saved
        // custom color has no other color to compete with and should become the default.
        public virtual bool HasNoDefaultPalette => false;

        public void SelectPalette(Palette palette) => SelectPalette(palette, false, out _, null);
        public void SelectPalette(Palette palette, bool removeOnSelectedAgain, out bool added) => SelectPalette(palette, removeOnSelectedAgain, out added, null);
        public void SelectPalette(Palette palette, bool removeOnSelectedAgain, out bool added, UIColorPalleteButton source)
        {
            if (source != null)
                _lastClickedButton = source;

            added = true;
            if (AllowMultipleColorsSelected)
            {
                var matchingSelectedPalettes = GetMatchingPalette(palette);
                if (matchingSelectedPalettes.Count != 0)
                {
                    if (removeOnSelectedAgain && _currentPalettes.Count > 1)
                    {
                        foreach (var matchingSelectedPalette in matchingSelectedPalettes)
                            _currentPalettes.Remove(matchingSelectedPalette);
                        added = false;
                    }
                }
                else
                    _currentPalettes.Add(palette);
            }
            else
            {
                _currentPalettes.Clear();
                _currentPalettes.Add(palette);
            }
            UpdatePalette();
        }

        // Removes the palette from the current selection outright (even if it's the only one left),
        // used when the underlying custom color is being deleted rather than swapped for another.
        public void DeselectPalette(Palette palette)
        {
            var matchingSelectedPalettes = GetMatchingPalette(palette);
            if (matchingSelectedPalettes.Count == 0) return;

            foreach (var matchingSelectedPalette in matchingSelectedPalettes)
                _currentPalettes.Remove(matchingSelectedPalette);
            UpdatePalette();
        }

        public void SetWeight(Palette palette, float weight)
        {
            var matchingSelectedPalettes = GetMatchingPalette(palette);
            if (matchingSelectedPalettes.Count != 0)
            {
                foreach (var matchingSelectedPalette in matchingSelectedPalettes)
                    matchingSelectedPalette.Weight = weight;
                UpdatePalette();
            }
        }

        private void InitializeBaseCategoryDropdown()
        {
            if (_baseCategoryDropdown == null)
                return;
            
            if (_devModeContent != null)
                _devModeContent.SetActive(RecipeManager.Instance.DevMode);

            _baseCategoryDropdown.ClearOptions();

            _baseCategoryDropdown.AddOptions(
                System.Enum.GetNames(typeof(ColorCategory)).ToList());

            _baseCategoryDropdown.onValueChanged.RemoveAllListeners();
            _baseCategoryDropdown.onValueChanged.AddListener(OnBaseCategoryDropdownChanged);
        }

        private void UpdateBaseCategoryDropdown()
        {
            if (_baseCategoryDropdown == null)
                return;

            if (DefinitionBaseSo?.ReferenceTintSlot == null)
                return;

            _baseCategoryDropdown.SetValueWithoutNotify(
                (int)DefinitionBaseSo.ReferenceTintSlot.BaseCategory);
        }
        
        private void OnBaseCategoryDropdownChanged(int selectedIndex)
        {
            if (DefinitionBaseSo?.ReferenceTintSlot == null)
                return;
            if (_colorCategory == (ColorCategory)selectedIndex)
                return;
            
            DefinitionBaseSo.ReferenceTintSlot.BaseCategory =
                (ColorCategory)selectedIndex;
#if UNITY_EDITOR
            EditorUtility.SetDirty(DefinitionBaseSo);
#endif
            
            UpdateAvailablePalettes((ColorCategory)selectedIndex);
        }

        private void CopyPalettes()
        {
            _coppiedPalette.Clear();
            foreach (var palette in _availablePalettes)
                _coppiedPalette.Add(new Palette(palette));
        }

        private void PastePalettes()
        {
            foreach (var palette in _availablePalettes)
                DefinitionsManager.Instance.DeletePalette(DefinitionsManager.Instance.GetMatchingCustomColorPaletteForCategory(_colorCategory, DefinitionBaseSo, palette), false);
            foreach (var palette in _coppiedPalette)
                DefinitionsManager.Instance.SavePalette(_colorCategory, DefinitionBaseSo, palette, false);
            
            RuntimeColorPaletteStore.SaveAll();
            UpdateAvailablePalettes(_colorCategory);
        }
        
        public void UpdatePalette()
        {
            OnPaletteChanged?.Invoke(_currentPalettes);
        }

        public void UpdateSelectedPalette(List<Palette> palette, List<Palette> oldPalettes)
        {
            _currentPalettes = palette;
            RefreshSelectionMarks();

            if (RecipeHistory.Instance.IsRestoring)
            {
                CaptureCustomColorPanelStateIfNeeded();
                return;
            }

            if (_customColorPanel == null || !_customColorPanel.IsOpen || _customColorPanel.CurrentPaintPanel != this)
                return;

            var editedButton = _customColorPanel.ColorPaletteButton;
            if (editedButton != null && editedButton.IsSelected)
                return;

            var replacement = FindSoleNewlySelectedCustomButton(editedButton, oldPalettes);
            if (replacement != null)
                replacement.SetCustomColorPanel();
            else
                _customColorPanel.Close();
        }

        public void AddCustomColor()
        {
            Telemetry.Track("color_custom", "category", _colorCategory.ToString());
            Palette palette = null;
            if (_currentPalettes.Count > 0) palette = _currentPalettes[_currentPalettes.Count - 1];
            else palette = _availablePalettes[_availablePalettes.Count - 1];

            var newPalette = new Palette(palette.Colors, 1, !RecipeManager.Instance.DevMode);
            var savedColorPalette = DefinitionsManager.Instance.SavePalette(_colorCategory, DefinitionBaseSo, newPalette);
            var button = AddOption(newPalette, savedColorPalette);

            button.SelectAsNewlyCreated();
        }

        private void ClearAllChildren(Transform parent)
        {
            foreach (Transform child in parent)
                Destroy(child.gameObject);
        }

        private List<Palette> GetMatchingPalette(Palette palette)
        {
            var matchingPalettes = new List<Palette>();
            foreach (var p in _currentPalettes)
            {
                bool equal = true;
                for (int i = 0; i < p.Colors.Count && i < palette.Colors.Count && i < _colorCount; i++)
                {
                    if (p.Colors[i].Color != palette.Colors[i].Color)
                    {
                        equal = false;
                        break;
                    }
                }
                    

                if (equal == true)
                    matchingPalettes.Add(p);
            }
            return matchingPalettes;
        }
    }
}
