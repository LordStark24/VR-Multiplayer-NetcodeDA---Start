#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    /// <summary>
    /// MonoBehaviour on the color swatch prefab.
    /// Applies a runtime color to the swatch Image.
    /// </summary>
    internal class UIArchetypeEditorColorSwatch : MonoBehaviour
    {
        [SerializeField] private Image _swatchImage;

        /// <summary>Applies a color to the swatch image.</summary>
        public void Setup(Color color)
        {
            if (_swatchImage == null)
            {
                Debug.LogWarning("[UIArchetypeEditorColorSwatch] _swatchImage is not assigned.");
                return;
            }
            _swatchImage.color = color;
        }
    }
}
#endif
