#if UNITY_EDITOR
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    /// <summary>
    /// MonoBehaviour on the thumbnail item prefab.
    /// Shows a texture when available, or activates the "?" placeholder.
    /// </summary>
    internal class UIArchetypeEditorThumbnailItem : MonoBehaviour
    {
        [SerializeField] private RawImage _thumbnailImage;
        [SerializeField] private GameObject _placeholder;
        [SerializeField] private TextMeshProUGUI _placeholderLabel;

        /// <summary>Shows the texture if available, otherwise shows the placeholder.</summary>
        public void Setup(Texture texture, TMP_FontAsset font)
        {
            if (_thumbnailImage == null)
                Debug.LogWarning("[UIArchetypeEditorThumbnailItem] _thumbnailImage is not assigned.");
            if (_placeholder == null)
                Debug.LogWarning("[UIArchetypeEditorThumbnailItem] _placeholder is not assigned.");
            if (_placeholderLabel == null)
                Debug.LogWarning("[UIArchetypeEditorThumbnailItem] _placeholderLabel is not assigned.");

            if (font != null && _placeholderLabel != null)
                _placeholderLabel.font = font;

            if (texture != null)
            {
                if (_thumbnailImage != null)
                {
                    _thumbnailImage.texture = texture;
                    _thumbnailImage.gameObject.SetActive(true);
                }
                if (_placeholder != null)
                    _placeholder.SetActive(false);
            }
            else
            {
                if (_thumbnailImage != null)
                    _thumbnailImage.gameObject.SetActive(false);
                if (_placeholder != null)
                    _placeholder.SetActive(true);
            }
        }
    }
}
#endif
