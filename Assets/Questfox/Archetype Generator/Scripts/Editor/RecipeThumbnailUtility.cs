using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class RecipeThumbnailUtility
    {
        internal static void DrawAspectFit(Rect container, Texture2D texture)
        {
            if (texture == null)
                return;

            Rect fitRect = GetAspectFitRect(container, texture);
            GUI.DrawTexture(fitRect, texture, ScaleMode.StretchToFill);
        }

        private static Rect GetAspectFitRect(Rect container, Texture2D texture)
        {
            float aspect = GetTrueAspect(texture);
            float containerAspect = container.width / container.height;

            float w, h;
            if (aspect > containerAspect)
            {
                w = container.width;
                h = w / aspect;
            }
            else
            {
                h = container.height;
                w = h * aspect;
            }

            return new Rect(
                container.x + (container.width - w) * 0.5f,
                container.y + (container.height - h) * 0.5f,
                w, h);
        }

        // Textures with non-power-of-two dimensions can be non-uniformly resampled
        // at import time (TextureImporter NPOTScale), which distorts texture.width/height.
        // The true aspect ratio must come from the original source image instead.
        private static float GetTrueAspect(Texture2D texture)
        {
            string path = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(path) && AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.GetSourceTextureWidthAndHeight(out int sourceWidth, out int sourceHeight);
                if (sourceWidth > 0 && sourceHeight > 0)
                    return sourceWidth / (float)sourceHeight;
            }

            return texture.height > 0 ? texture.width / (float)texture.height : 1f;
        }
    }
}
