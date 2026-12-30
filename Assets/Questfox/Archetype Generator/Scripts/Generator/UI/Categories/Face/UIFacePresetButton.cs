using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIFacePresetButton : MonoBehaviour
    {
        [SerializeField] private GameObject _unrestrictedFaceMarker;
        [SerializeField] private GameObject _inProgressMarker;
        [SerializeField] private Button _button;
        [SerializeField] private Button _deleteButton;
        [SerializeField] private RawImage _rawImage;
        [SerializeField] private TMP_Text _text;
        [SerializeField] private GameObject _selectionMarker;
        [SerializeField] private int _thumbnailWidth = 128;
        [SerializeField] private int _thumbnailHeight = 128;

        private BlendShapeListSO _list;
        private UIFacePresets _facePresets;
        private Texture2D _runtimeThumbnail;
        private bool _isDefault;
        private bool _isInProgress;
        private int _thumbnailGeneration;

        internal void CancelThumbnail() => _thumbnailGeneration++;

        private void OnDisable() => CancelThumbnail();

        public BlendShapeListSO List => _list;
        public bool IsDefault => _isDefault;
        public int ThumbnailWidth => _thumbnailWidth;
        public int ThumbnailHeight => _thumbnailHeight;

        private void OnDestroy()
        {
            _button.onClick.RemoveListener(OnClick);
            _deleteButton.onClick.RemoveListener(OnDeleteClicked);
            if (_runtimeThumbnail != null)
                RuntimeObjects.Destroy(_runtimeThumbnail);
        }

        public void Populate(BlendShapeListSO list, UIFacePresets facePresets, bool isUnrestricted, bool isInProgress = false)
        {
            _isDefault = isUnrestricted;
            _isInProgress = isInProgress;
            _thumbnailGeneration++;
            _unrestrictedFaceMarker.SetActive(isUnrestricted);
            _inProgressMarker.SetActive(isInProgress);
            _text.enabled = isUnrestricted == false && isInProgress == false;
            _deleteButton.gameObject.SetActive(list.IsCustom);
            _rawImage.enabled = isUnrestricted == false && isInProgress == false && list.Thumbnail != null;

            _list = list;
            _text.text = list.name;
            _facePresets = facePresets;
            _rawImage.texture = list.Thumbnail;
            UpdateValues();

            _button.onClick.RemoveListener(OnClick);
            _button.onClick.AddListener(OnClick);
            _deleteButton.onClick.RemoveListener(OnDeleteClicked);
            _deleteButton.onClick.AddListener(OnDeleteClicked);
        }

        private void OnClick() { if (_facePresets != null) _facePresets.SelectList(_list); }

        private void OnDeleteClicked()
        {
            if (_facePresets != null)
            {
                ModalWindow.Instance.Show("Are you sure you want to delete this face preset?", "", "Yes", "No", () =>
                {
                    RecipeManager.Instance.DeleteSlotBlendShapes(_list);
                });
            }
        }

        public void UpdateValues()
        {
            var currentRecipe = RecipeManager.Instance.CurrentRecipe;
            bool isArchetype = currentRecipe.IsArchetype;
            var usedRecipe = isArchetype ? currentRecipe : currentRecipe.BaseArchetype;
            var slot = usedRecipe.GetSlot(Slots.Head);

            _selectionMarker.SetActive(_list.MatchesLiveBlendShapes(slot.BlendShapeData));
        }

        public void RerenderThumbnail(CharacterRecipeSO baseRecipe)
        {
            if (_isDefault || _isInProgress || _list == null || baseRecipe == null) return;

            int generation = ++_thumbnailGeneration;

            var recipeCopy = baseRecipe.CloneRuntime();
            try
            {
                var slot = recipeCopy.GetSlot(Slots.Head);
                if (slot != null)
                {
                    slot.BlendShapeData.Clear();
                    foreach (var blendShape in _list.BlendShapeData)
                        slot.BlendShapeData.Add(blendShape.Copy());
                }
                recipeCopy.EyeColor = _list.EyeColor.Copy();

                ThumbnailRenderQueue.Instance.Enqueue(recipeCopy, _thumbnailWidth, _thumbnailHeight, true, rendered =>
                {
                    if (this == null || generation != _thumbnailGeneration || !isActiveAndEnabled)
                    {
                        RuntimeObjects.Destroy(rendered);
                        return;
                    }
                    if (rendered == null) return;
                    if (_runtimeThumbnail != null)
                        RuntimeObjects.Destroy(_runtimeThumbnail);
                    _runtimeThumbnail = rendered;
                    _rawImage.texture = rendered;
                    _rawImage.enabled = true;
                }, () => this != null && isActiveAndEnabled && generation == _thumbnailGeneration);
            }
            finally
            {
                RuntimeObjects.Destroy(recipeCopy);
            }
        }

        public void Refresh()
        {
            _text.text = _list.name;
            _rawImage.texture = _runtimeThumbnail != null ? _runtimeThumbnail : _list.Thumbnail;
        }
    }
}
