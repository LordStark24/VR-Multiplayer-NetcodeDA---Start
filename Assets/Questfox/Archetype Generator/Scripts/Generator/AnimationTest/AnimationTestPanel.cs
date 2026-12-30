/*
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class AnimationTestPanel : MonoBehaviour
    {
        #region Serialized Fields

        [SerializeField] private AnimationTestManager _manager;
        [SerializeField] private GameObject _clipRowPrefab;
        [SerializeField] private RectTransform _clipListContainer;
        [SerializeField] private Button _playPauseButton;
        [SerializeField] private Image _playPauseIcon;
        [SerializeField] private Sprite _playSprite;
        [SerializeField] private Sprite _pauseSprite;
        [SerializeField] private Toggle _holdToggle;
        [SerializeField] private Slider _speedSlider;
        [SerializeField] private GameObject _panelContent;
        [SerializeField] private Button _headerButton;
        [SerializeField] private Image _backgroundImage;

        #endregion

        private const int TPoseIndex = -1;
        private readonly List<AnimationTestClipRow> _rows = new();
        private AnimationTestClipRow _tposeRow;
        private int _cachedActiveRowIndex = -1;
        private bool _characterExists;

        #region Unity Members

        private void OnEnable()
        {
            //GeneratorManager.OnBodyGenerated += GeneratorManager_OnBodyGenerated;
            _headerButton.onClick.AddListener(OnHeaderClicked);
            _playPauseButton.onClick.AddListener(OnPlayPauseClicked);
            _holdToggle.onValueChanged.AddListener(OnHoldToggled);
            _speedSlider.onValueChanged.AddListener(OnSpeedChanged);
        }

        private void OnDisable()
        {
            //GeneratorManager.OnBodyGenerated -= GeneratorManager_OnBodyGenerated;
            _headerButton.onClick.RemoveListener(OnHeaderClicked);
            _playPauseButton.onClick.RemoveListener(OnPlayPauseClicked);
            _holdToggle.onValueChanged.RemoveListener(OnHoldToggled);
            _speedSlider.onValueChanged.RemoveListener(OnSpeedChanged);
        }

        private void Start()
        {
            _headerButton.gameObject.SetActive(false);
            _panelContent.SetActive(false);
        }

        private void Update()
        {
            if (!_characterExists)
                return;

            UpdateProgressBar();
            UpdatePlayPauseVisual();
            UpdateInteractability();
        }

        #endregion

        #region Public Members

        public void OnClipNameClicked(int index)
        {
            if (index == TPoseIndex)
            {
                _manager.SetTPose();
                if (_tposeRow != null) _tposeRow.SetCurrent(true);
                ClearActiveRow();
                return;
            }

            if (_tposeRow != null) _tposeRow.SetCurrent(false);
            _manager.SetClipEnabled(index, true);
            _manager.JumpToClip(index);

            if (index >= 0 && index < _rows.Count)
                _rows[index].SetCheckbox(true);
        }

        public void OnClipCheckboxChanged(int index, bool enabled)
        {
            _manager.SetClipEnabled(index, enabled);
            UpdateInteractability();
        }

        #endregion

        #region Event Handlers

        private void GeneratorManager_OnBodyGenerated(BodyDefinitionSO _)
        {
            _characterExists = true;
            _headerButton.gameObject.SetActive(true);
            UpdateInteractability();

            if (_panelContent.activeSelf)
                RebuildClipList();
        }

        private void OnHeaderClicked()
        {
            var expanding = !_panelContent.activeSelf;
            _panelContent.SetActive(expanding);
            _backgroundImage.enabled = expanding;

            if (expanding && _characterExists)
                RebuildClipList();
        }

        private void OnPlayPauseClicked()
        {
            if (_manager.IsPlaying)
                _manager.Pause();
            else
                _manager.Play();
        }

        private void OnHoldToggled(bool value) => _manager.SetHold(value);

        private void OnSpeedChanged(float value) => _manager.SetSpeed(value);

        #endregion

        #region Private Methods

        private void RebuildClipList()
        {
            ClearRows();
            _manager.DiscoverClips();

            var tposeGo = Instantiate(_clipRowPrefab, _clipListContainer);
            _tposeRow = tposeGo.GetComponent<AnimationTestClipRow>();
            _tposeRow.Setup(TPoseIndex, "T-Pose", true, this);
            _tposeRow.SetCheckboxVisible(false);
            if (_manager.IsTPose) _tposeRow.SetCurrent(true);

            for (var i = 0; i < _manager.ClipCount; i++)
            {
                var clip = _manager.GetClip(i);
                var rowGo = Instantiate(_clipRowPrefab, _clipListContainer);
                var row = rowGo.GetComponent<AnimationTestClipRow>();
                row.Setup(i, clip.Name, clip.Enabled, this);
                _rows.Add(row);
            }

            _cachedActiveRowIndex = -1;
        }

        private void ClearRows()
        {
            if (_tposeRow != null) Destroy(_tposeRow.gameObject);
            _tposeRow = null;
            foreach (var row in _rows)
            {
                if (row != null) Destroy(row.gameObject);
            }
            _rows.Clear();
            _cachedActiveRowIndex = -1;
        }

        private void ClearActiveRow()
        {
            if (_cachedActiveRowIndex >= 0 && _cachedActiveRowIndex < _rows.Count)
                _rows[_cachedActiveRowIndex].SetCurrent(false);
            _cachedActiveRowIndex = -1;
        }

        private void UpdateProgressBar()
        {
            var currentIndex = _manager.CurrentClipIndex;

            if (_manager.IsPlaying || _manager.IsPaused)
            {
                if (currentIndex != _cachedActiveRowIndex)
                {
                    if (_tposeRow != null) _tposeRow.SetCurrent(false);

                    if (_cachedActiveRowIndex >= 0 && _cachedActiveRowIndex < _rows.Count)
                        _rows[_cachedActiveRowIndex].SetCurrent(false);

                    if (currentIndex >= 0 && currentIndex < _rows.Count)
                        _rows[currentIndex].SetCurrent(true);

                    _cachedActiveRowIndex = currentIndex;
                }

                if (currentIndex >= 0 && currentIndex < _rows.Count)
                    _rows[currentIndex].SetProgress(_manager.NormalizedProgress);
            }
            else
            {
                if (_cachedActiveRowIndex >= 0 && _cachedActiveRowIndex < _rows.Count)
                    _rows[_cachedActiveRowIndex].SetCurrent(false);

                _cachedActiveRowIndex = -1;
            }
        }

        private void UpdatePlayPauseVisual()
        {
            if (_playPauseIcon != null)
                _playPauseIcon.sprite = _manager.IsPlaying ? _pauseSprite : _playSprite;
        }

        private void UpdateInteractability()
        {
            _playPauseButton.interactable = _characterExists && (_manager.HasEnabledClips || _manager.IsPlaying);
            _holdToggle.interactable = _characterExists;
            _speedSlider.interactable = _characterExists;
        }

        #endregion
    }
}
*/
