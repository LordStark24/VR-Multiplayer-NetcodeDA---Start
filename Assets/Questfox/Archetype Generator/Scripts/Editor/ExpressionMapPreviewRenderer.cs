using UnityEngine;

namespace QFS
{
    // Renders a live face-closeup preview of ArchetypeGeneratorRoot's "Default Boy" screenshot
    // recipe posed at a given expression-map position, reusing the same ThumbnailStudio rig/camera
    // already used for asset thumbnail baking. Caches by position so dragging doesn't re-render
    // every OnGUI pass, only when the position actually changes.
    //
    // Outside Play Mode, ThumbnailStudio.Instance's rig would otherwise sit in the currently open
    // scene indefinitely (it's a shared singleton with no teardown hook) — so in edit mode we spin
    // up a throwaway ThumbnailStudio per render and Dispose it immediately after. In Play Mode the
    // shared instance is reused instead, matching how the rest of the tool uses it.
    internal static class ExpressionMapPreviewRenderer
    {
        private const int PreviewResolution = 256;

        private static CharacterRecipeSO _recipe;
        private static Vector2? _lastPosition;
        private static float? _lastMouthOpen;
        private static Texture2D _lastTexture;

        // When ThumbnailStudio can't be built (e.g. right after a bulk asset move, before a full
        // reimport), don't retry — or log — on every OnGUI repaint.
        private static double _suppressStudioUntil;

        // Returns the last rendered texture without rendering a new one, even if position/mouthOpen
        // have since changed — used while the drawer's pad or slider is mid-drag so the preview
        // stays cheap until the mouse is released.
        public static Texture2D PeekCachedPreview() => _lastTexture;

        public static Texture2D GetPreview(Vector2 position, float mouthOpen)
        {
            if (_lastTexture != null && _lastPosition.HasValue && _lastPosition.Value == position
                && _lastMouthOpen.HasValue && Mathf.Approximately(_lastMouthOpen.Value, mouthOpen))
                return _lastTexture;

            var recipe = GetRecipe();
            if (recipe == null) return _lastTexture;

            recipe.ExpressionPosition = position;
            recipe.ExpressionRadius = 0f;
            recipe.MouthOpen = mouthOpen;

            var texture = RenderFace(recipe);
            if (texture == null) return _lastTexture;

            if (_lastTexture != null)
                Object.DestroyImmediate(_lastTexture);

            texture.hideFlags = HideFlags.HideAndDontSave;
            _lastTexture = texture;
            _lastPosition = position;
            _lastMouthOpen = mouthOpen;
            return _lastTexture;
        }

        private static Texture2D RenderFace(CharacterRecipeSO recipe)
        {
            if (Application.isPlaying)
                return ThumbnailStudio.Instance.Render(recipe, PreviewResolution, PreviewResolution, faceCloseup: true);

            if (Time.realtimeSinceStartupAsDouble < _suppressStudioUntil)
                return null;

            try
            {
                using var studio = new ThumbnailStudio();
                return studio.Render(recipe, PreviewResolution, PreviewResolution, faceCloseup: true);
            }
            catch (System.Exception e)
            {
                _suppressStudioUntil = Time.realtimeSinceStartupAsDouble + 5.0;
                Debug.LogWarning($"Expression map preview unavailable: {e.Message}");
                return null;
            }
        }

        private static CharacterRecipeSO GetRecipe()
        {
            if (_recipe != null) return _recipe;

            var root = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            var textAsset = root != null && root._baseCharacterForScreenshots != null && root._baseCharacterForScreenshots.Count > 0
                ? root._baseCharacterForScreenshots[0]
                : null;
            if (textAsset == null) return null;

            _recipe = RecipeSerializer.FromJson(textAsset.text);
            return _recipe;
        }
    }
}
