using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

#if UNITY_6000_3_OR_NEWER
using DefinitionKey = UnityEngine.EntityId;
#else
using DefinitionKey = System.Int32;
#endif

namespace QFS
{
    /// <summary>
    /// Shared utility for rendering composited thumbnail previews of <see cref="DefinitionBaseSO"/> assets.
    /// Caches rendered textures keyed by definition instance id to avoid redundant GPU work.
    /// Used by both <see cref="DefinitionBaseSOEditor"/> and the weighted item property drawers.
    /// </summary>
    internal static class ThumbnailPreviewUtility
    {
        private const float BODY_BRIGHTNESS_FULL = 1f;

        private static readonly int BodyBrightnessID = Shader.PropertyToID("_BodyBrightness");

        private static readonly Dictionary<DefinitionKey, Texture2D> _cache = new();

        private static readonly Dictionary<(DefinitionKey, int), Texture2D> _colorCache = new();

        private static readonly Dictionary<DefinitionKey, Texture2D> _blackBackgroundCache = new();

        /// <summary>
        /// Returns a cached composited thumbnail for the given definition, rendering it on first request.
        /// Returns null if the definition or its Thumbnail.Base is null.
        /// </summary>
        public static Texture2D GetPreview(DefinitionBaseSO definition, int resolution)
        {
            if (definition == null || definition.Thumbnail.Base == null)
                return null;

#if UNITY_6000_3_OR_NEWER
            DefinitionKey key = definition.GetEntityId();
#else
            DefinitionKey key = definition.GetInstanceID();
#endif
            if (_cache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var preview = RenderComposite(definition, resolution, resolution, null);
            if (preview != null)
                preview.hideFlags = HideFlags.HideAndDontSave;

            _cache[key] = preview;
            return preview;
        }

        /// <summary>
        /// Returns a cached composited thumbnail with recipe colors applied to the tint channels.
        /// Falls back to an uncolored preview when <paramref name="colors"/> is null or empty.
        /// Returns null if the definition or its Thumbnail.Base is null.
        /// </summary>
        /// <param name="definition">The source definition to render.</param>
        /// <param name="colors">Color overrides from the recipe's <c>ColorPresetData</c> list.</param>
        /// <param name="resolution">Render resolution in pixels.</param>
        public static Texture2D GetPreviewWithColors(DefinitionBaseSO definition,
            IList<ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem> colors, int resolution)
        {
            if (definition == null || definition.Thumbnail.Base == null)
                return null;

            if (colors == null || colors.Count == 0)
                return GetPreview(definition, resolution);

#if UNITY_6000_3_OR_NEWER
            DefinitionKey defID = definition.GetEntityId();
#else
            DefinitionKey defID = definition.GetInstanceID();
#endif
            int colorHash = ComputeColorHash(colors);
            var cacheKey = (defID, colorHash);

            if (_colorCache.TryGetValue(cacheKey, out var cached) && cached != null)
                return cached;

            var preview = RenderComposite(definition, resolution, resolution, colors);
            if (preview != null)
                preview.hideFlags = HideFlags.HideAndDontSave;

            _colorCache[cacheKey] = preview;
            return preview;
        }

        /// <summary>
        /// Same as <see cref="GetPreview"/>, but with a fully-opaque solid black background baked in
        /// behind the transparent areas, instead of leaving them transparent.
        /// </summary>
        /// <remarks>
        /// Standalone single-item previews (the Definitions window, CharacterSpawner's Appearance
        /// Option field, ...) draw via <c>EditorGUI.DrawPreviewTexture</c>, which does not alpha-blend
        /// a transparent PNG cleanly — the "background" behind the item showed as a smeared/undefined
        /// color instead of transparent or solid black. Baking pure black in here sidesteps that
        /// entirely, since the result has no transparency left for the draw call to mishandle.
        /// Not used by <see cref="CompositeCharacterPreview"/>'s own per-layer sampling — that needs
        /// <see cref="GetPreview"/>'s true alpha to Porter-Duff blend layers correctly; flattening here
        /// would make every layer fully opaque and break that compositing.
        /// </remarks>
        public static Texture2D GetPreviewOnBlack(DefinitionBaseSO definition, int resolution)
        {
            if (definition == null || definition.Thumbnail.Base == null)
                return null;

#if UNITY_6000_3_OR_NEWER
            DefinitionKey key = definition.GetEntityId();
#else
            DefinitionKey key = definition.GetInstanceID();
#endif
            if (_blackBackgroundCache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var transparent = GetPreview(definition, resolution);
            var flattened = FlattenOntoBlack(transparent);
            if (flattened != null)
                flattened.hideFlags = HideFlags.HideAndDontSave;

            _blackBackgroundCache[key] = flattened;
            return flattened;
        }

        // Straight (non-premultiplied) alpha-over-black composite: result = rgb * a, alpha = 1.
        private static Texture2D FlattenOntoBlack(Texture2D source)
        {
            if (source == null) return null;

            Color[] pixels;
            try { pixels = source.GetPixels(); }
            catch { return null; } // texture not CPU-readable — skip

            for (int i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                pixels[i] = new Color(p.r * p.a, p.g * p.a, p.b * p.a, 1f);
            }

            var result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            result.SetPixels(pixels);
            result.Apply();
            return result;
        }

        /// <summary>
        /// Clears a specific entry from the cache (e.g. when a definition is modified).
        /// Also removes any associated colored cache entries for the same definition.
        /// </summary>
        public static void Invalidate(DefinitionBaseSO definition)
        {
            if (definition == null) return;

#if UNITY_6000_3_OR_NEWER
            DefinitionKey key = definition.GetEntityId();
#else
            DefinitionKey key = definition.GetInstanceID();
#endif
            if (_cache.TryGetValue(key, out var cached))
            {
                if (cached != null)
                    Object.DestroyImmediate(cached);
                _cache.Remove(key);
            }

            if (_blackBackgroundCache.TryGetValue(key, out var cachedBlack))
            {
                if (cachedBlack != null)
                    Object.DestroyImmediate(cachedBlack);
                _blackBackgroundCache.Remove(key);
            }

            var toRemove = new List<(DefinitionKey, int)>();
            foreach (var kvp in _colorCache)
            {
                if (kvp.Key.Item1 == key)
                    toRemove.Add(kvp.Key);
            }
            foreach (var k in toRemove)
            {
                if (_colorCache[k] != null)
                    Object.DestroyImmediate(_colorCache[k]);
                _colorCache.Remove(k);
            }
        }

        /// <summary>
        /// Clears all cached preview textures.
        /// </summary>
        public static void InvalidateAll()
        {
            foreach (var kvp in _cache)
            {
                if (kvp.Value != null)
                    Object.DestroyImmediate(kvp.Value);
            }
            _cache.Clear();

            foreach (var kvp in _blackBackgroundCache)
            {
                if (kvp.Value != null)
                    Object.DestroyImmediate(kvp.Value);
            }
            _blackBackgroundCache.Clear();

            foreach (var kvp in _colorCache)
            {
                if (kvp.Value != null)
                    Object.DestroyImmediate(kvp.Value);
            }
            _colorCache.Clear();
        }

        // ─── Character Recipe Composite ────────────────────────────────────────────

        /// <summary>
        /// Renders a full character preview by alpha-compositing the body, all slot items
        /// (with supporting items), and all accessories using their recipe color overrides.
        /// Layers are applied in order: Body → SlotData → AccessoryData.
        /// Returns null if <paramref name="recipe"/> has no body definition.
        /// </summary>
        public static Texture2D CompositeCharacterPreview(CharacterRecipeSO recipe, int resolution)
        {
            if (recipe == null || recipe.BodyDefinitionData == null)
                return null;

            var dst = new Color[resolution * resolution];

            // Body base
            OverlayLayer(dst, GetPreview(recipe.BodyDefinitionData, resolution));

            // Clothing slots
            if (recipe.SlotData != null)
            {
                foreach (var slot in recipe.SlotData)
                {
                    if (slot == null) continue;
                    OverlayLayer(dst, GetPreviewWithColors(slot.AvailableOptions.SelectedOption.Definition, slot.AvailableOptions.SelectedOption.ColorPresetData.Colors, resolution));
                    if (slot.SupportingOptions.SelectedOption != null)
                        OverlayLayer(dst, GetPreviewWithColors(slot.SupportingOptions.SelectedOption.Definition, slot.SupportingOptions.SelectedOption.ColorPresetData.Colors, resolution));
                }
            }

            // Accessories
            if (recipe.AccessoryData != null)
            {
                foreach (var acc in recipe.AccessoryData)
                {
                    if (acc == null) continue;
                    OverlayLayer(dst, GetPreviewWithColors(acc.AvailableOptions.SelectedOption.Definition, acc.AvailableOptions.SelectedOption.ColorPresetData.Colors, resolution));
                }
            }

            var result = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
            result.SetPixels(dst);
            result.Apply();
            return result;
        }

        /// <summary>
        /// Porter-Duff "over" composite: blends <paramref name="src"/> on top of <paramref name="dst"/> in-place.
        /// </summary>
        private static void OverlayLayer(Color[] dst, Texture2D src)
        {
            if (src == null) return;

            Color[] srcPx;
            try { srcPx = src.GetPixels(); }
            catch { return; } // texture not CPU-readable — skip

            for (int i = 0; i < dst.Length && i < srcPx.Length; i++)
            {
                float srcA = srcPx[i].a;
                if (srcA <= 0f) continue;

                float dstA = dst[i].a;
                float outA = srcA + dstA * (1f - srcA);

                if (outA > 0f)
                {
                    float rcp = 1f / outA;
                    float blend = dstA * (1f - srcA);
                    dst[i].r = (srcPx[i].r * srcA + dst[i].r * blend) * rcp;
                    dst[i].g = (srcPx[i].g * srcA + dst[i].g * blend) * rcp;
                    dst[i].b = (srcPx[i].b * srcA + dst[i].b * blend) * rcp;
                }

                dst[i].a = outA;
            }
        }

        // ─── Internal Rendering ─────────────────────────────────────────────────────

        /// <summary>
        /// Renders a composited thumbnail using the QFS/ThumbnailUI shader via GL commands.
        /// Falls back to a direct base-texture blit if the shader is unavailable.
        /// </summary>
        private static Texture2D RenderComposite(DefinitionBaseSO definition, int width, int height,
            IList<ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem> colors)
        {
            var shader = Shader.Find("QFS/ThumbnailUI");
            if (shader == null)
                return BlitBaseOnly(definition.Thumbnail.Base, width, height);

            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            ThumbnailLayerMapping.SetupMaterial(mat, definition);
            mat.SetFloat(BodyBrightnessID, BODY_BRIGHTNESS_FULL);

            if (colors != null && colors.Count > 0)
                ApplyRecipeColors(mat, definition, colors);

            var result = RenderWithGL(mat, width, height);
            Object.DestroyImmediate(mat);
            return result;
        }

        /// <summary>
        /// Applies <paramref name="colors"/> from a recipe's <c>ColorInfoItem</c> list to the material's
        /// tint properties. Each <see cref="ColorPresetInfo.PaintChannelEnum"/> maps to its corresponding tint ID
        /// (<c>_BaseTint</c>, <c>_TintR</c>, <c>_TintG</c>, <c>_TintB</c>) across all active layers.
        /// </summary>
        private static void ApplyRecipeColors(Material mat, DefinitionBaseSO definition,
            IList<ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem> colors)
        {
            int layerCount = Mathf.Min(definition.Thumbnail.Masks.Length, ThumbnailLayerMapping.MaxLayers);
            if (layerCount == 0)
                layerCount = 1; // Still apply Base tint even if there are no mask layers

            foreach (var item in colors)
            {
                if (item?.ColorPreset == null) continue;
                Color color = item.ColorPreset.Color;

                for (int i = 0; i < layerCount; i++)
                {
                    switch (item.ColorChannel)
                    {
                        case ColorPresetInfo.PaintChannelEnum.Base:
                            mat.SetColor(ThumbnailLayerMapping.BaseTintIDs[i], color);
                            break;
                        case ColorPresetInfo.PaintChannelEnum.R:
                            mat.SetColor(ThumbnailLayerMapping.TintRIDs[i], color);
                            break;
                        case ColorPresetInfo.PaintChannelEnum.G:
                            mat.SetColor(ThumbnailLayerMapping.TintGIDs[i], color);
                            break;
                        case ColorPresetInfo.PaintChannelEnum.B:
                            mat.SetColor(ThumbnailLayerMapping.TintBIDs[i], color);
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// Computes a stable hash from a list of <see cref="ColorPresetInfo.ColorInfoItem"/> values
        /// for use as a cache discriminator.
        /// </summary>
        private static int ComputeColorHash(IList<ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem> colors)
        {
            int hash = 17;
            foreach (var item in colors)
            {
                if (item == null) continue;
                hash = hash * 31 + (int)item.ColorChannel;
                //if (item.ColorPreset != null) MT TODO figure out if this is needed
                //    hash = hash * 31 + item.ColorPreset.GetInstanceID();
            }
            return hash;
        }

        /// <summary>
        /// Renders a material to a Texture2D using GL commands with explicit vertex colors
        /// and a pre-cleared RenderTexture.
        /// </summary>
        private static Texture2D RenderWithGL(Material mat, int width, int height)
        {
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var previousRT = RenderTexture.active;
            RenderTexture.active = rt;

            GL.Clear(true, true, Color.clear);
            GL.PushMatrix();
            GL.LoadOrtho();

            mat.SetPass(0);

            GL.Begin(GL.QUADS);
            GL.Color(Color.white);
            GL.TexCoord2(0f, 0f);
            GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(1f, 0f);
            GL.Vertex3(1f, 0f, 0f);
            GL.TexCoord2(1f, 1f);
            GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(0f, 1f);
            GL.Vertex3(0f, 1f, 0f);
            GL.End();

            GL.PopMatrix();

            var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            result.Apply();

            RenderTexture.active = previousRT;
            RenderTexture.ReleaseTemporary(rt);
            return result;
        }

        /// <summary>
        /// Fallback: blits the base texture directly without shader compositing.
        /// </summary>
        private static Texture2D BlitBaseOnly(Texture2D baseTexture, int width, int height)
        {
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var previousRT = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, Color.clear);
            Graphics.Blit(baseTexture, rt);
            var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            result.Apply();
            RenderTexture.active = previousRT;
            RenderTexture.ReleaseTemporary(rt);
            return result;
        }
    }
}
