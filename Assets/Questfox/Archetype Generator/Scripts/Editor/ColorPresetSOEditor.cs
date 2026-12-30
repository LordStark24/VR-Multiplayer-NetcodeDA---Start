using UnityEditor;
using UnityEngine;
using QFS;

namespace QFS
{
    /// <summary>
    /// Custom editor for <see cref="ColorPresetSO"/>.
    /// Renders a solid color swatch as the Project window thumbnail so that
    /// color preset assets are visually identifiable at a glance.
    /// </summary>
    [CustomEditor(typeof(ColorPresetSO))]
    internal class ColorPresetSOEditor : UnityEditor.Editor
    {
        private const float BORDER_DARKEN = 0.2f;

        /// <summary>
        /// Returns a solid-color <see cref="Texture2D"/> matching <see cref="ColorPresetSO.Color"/>
        /// as the Project window thumbnail. Pure CPU fill — no Camera.Render() involved.
        /// </summary>
        public override Texture2D RenderStaticPreview(string assetPath, Object[] subAssets, int width, int height)
        {
            var preset = target as ColorPresetSO;
            if (preset == null)
                return base.RenderStaticPreview(assetPath, subAssets, width, height);

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color32 fill = preset.Color;
            Color32 border = new Color32(
                (byte)Mathf.Max(0, fill.r - (int)(255 * BORDER_DARKEN)),
                (byte)Mathf.Max(0, fill.g - (int)(255 * BORDER_DARKEN)),
                (byte)Mathf.Max(0, fill.b - (int)(255 * BORDER_DARKEN)),
                fill.a);

            var pixels = new Color32[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool isBorder = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                    pixels[y * width + x] = isBorder ? border : fill;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }
    }
}
