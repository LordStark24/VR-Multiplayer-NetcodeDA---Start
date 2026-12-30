#if UNITY_EDITOR
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    /// <summary>
    /// MonoBehaviour on the collection row prefab.
    /// Owns all per-row SerializeField references and exposes Setup and SetToggleLabel for external binding.
    /// Hosts the GetEntryDisplayName and GetEntryWeight reflection helpers.
    /// </summary>
    internal class UIArchetypeEditorCollectionRow : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _nameLabel;
        [SerializeField] private TextMeshProUGUI _weightLabel;
        [SerializeField] private Button _editButton;
        [SerializeField] private Button _removeButton;
        [SerializeField] private Button _toggleButton;
        [SerializeField] private TextMeshProUGUI _toggleLabel;

        /// <summary>Binds entry data and interaction callbacks into the row.</summary>
        public void Setup(object weightedEntry, bool hasPreview, TMP_FontAsset font,
            Action onEdit, Action onRemove, Action onToggle)
        {
            if (_nameLabel == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionRow] _nameLabel is not assigned.");
            if (_weightLabel == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionRow] _weightLabel is not assigned.");
            if (_editButton == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionRow] _editButton is not assigned.");
            if (_removeButton == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionRow] _removeButton is not assigned.");
            if (_toggleButton == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionRow] _toggleButton is not assigned.");

            // Apply font
            if (font != null)
            {
                if (_nameLabel != null) _nameLabel.font = font;
                if (_weightLabel != null) _weightLabel.font = font;
                if (_toggleLabel != null) _toggleLabel.font = font;
            }

            // Populate text
            if (_nameLabel != null)
                _nameLabel.text = GetEntryDisplayName(weightedEntry);
            if (_weightLabel != null)
                _weightLabel.text = GetEntryWeight(weightedEntry);

            // Wire buttons
            if (_editButton != null)
                _editButton.onClick.AddListener(() => onEdit?.Invoke());
            if (_removeButton != null)
                _removeButton.onClick.AddListener(() => onRemove?.Invoke());

            // Toggle button visibility
            if (_toggleButton != null)
            {
                _toggleButton.gameObject.SetActive(hasPreview);
                if (hasPreview)
                    _toggleButton.onClick.AddListener(() => onToggle?.Invoke());
            }

            SetToggleLabel(false);
        }

        /// <summary>Updates the expand/collapse chevron text.</summary>
        public void SetToggleLabel(bool isExpanded)
        {
            if (_toggleLabel != null)
                _toggleLabel.text = isExpanded ? "V" : ">";
        }

        private string GetEntryDisplayName(object entry)
        {
            var paletteField = entry.GetType().GetField("Palette");
            if (paletteField != null)
            {
                var so = paletteField.GetValue(entry) as UnityEngine.Object;
                return so != null ? so.name : "(None)";
            }
            return entry.ToString();
        }

        private string GetEntryWeight(object entry)
        {
            var weightField = entry.GetType().GetField("Weight");
            if (weightField != null)
            {
                var value = weightField.GetValue(entry);
                if (value is float f) return f.ToString("F1");
            }
            return "";
        }
    }
}
#endif
