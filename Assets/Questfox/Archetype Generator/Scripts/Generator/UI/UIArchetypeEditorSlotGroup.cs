#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// MonoBehaviour on the slot group prefab.
    /// Sets the slot label and instantiates one thumbnail item per clothing definition into the ThumbRow.
    /// </summary>
    internal class UIArchetypeEditorSlotGroup : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _slotLabel;
        [SerializeField] private RectTransform _thumbRow;

        /// <summary>Populates the slot label and spawns one thumbnail item per definition.</summary>
        public void Setup<T>(string label, List<T> items, Func<T, DefinitionBaseSO> getDefinition,
            GameObject thumbnailItemPrefab, TMP_FontAsset font)
        {
            if (_slotLabel == null)
            {
                Debug.LogWarning("[UIArchetypeEditorSlotGroup] _slotLabel is not assigned.");
                return;
            }
            if (_thumbRow == null)
            {
                Debug.LogWarning("[UIArchetypeEditorSlotGroup] _thumbRow is not assigned.");
                return;
            }
            if (thumbnailItemPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorSlotGroup] thumbnailItemPrefab is not assigned.");
                return;
            }

            if (font != null)
                _slotLabel.font = font;

            _slotLabel.text = label;

            foreach (var item in items)
            {
                var def = getDefinition(item);
                var thumbGo = Instantiate(thumbnailItemPrefab, _thumbRow);
                var thumbItem = thumbGo.GetComponent<UIArchetypeEditorThumbnailItem>();
                if (thumbItem != null)
                    thumbItem.Setup(def?.Thumbnail?.Base, font);
            }
        }
    }
}
#endif
