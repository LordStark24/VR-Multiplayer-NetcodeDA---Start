using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

namespace QFS
{
    internal static class ThumbnailGenerator
    {
        public const int TextureSize = 256;
        public const float StagingPositionX = 1000f;
        public const float CameraDistance = 2f;

        #region Public Members

        // channelColorOverrides, when provided, is indexed Base=0/R=1/G=2/B=3. A null entry (or a
        // shorter list) falls back to the item's own palette color for that channel — this lets a
        // caller override only some channels. Overrides are applied via MaterialPropertyBlock only
        // (see ApplyChannelColor/SetMaterialChannelColor), so they never touch the palette, material
        // asset, or SO — purely cosmetic for this one render.
        public static void GenerateThumbnail(DefinitionBaseSO so, IReadOnlyList<Color?> channelColorOverrides = null)
        {
            if (so == null || !so.HasPrefabTemplate)
            {
                Debug.LogWarning("Cannot generate thumbnail: SO or PrefabTemplate is null.");
                return;
            }

            try
            {
                GenerateThumbnailForSO(so, channelColorOverrides);
#if UNITY_EDITOR
                AssetDatabase.SaveAssets();
#endif
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Failed to generate thumbnail for '{so.name}': {e.Message}\n{e.StackTrace}");
            }
        }
        public static ThumbnailSettingsSO FindSettings()
        {
#if UNITY_EDITOR
            var guids = AssetDatabase.FindAssets("t:ThumbnailSettingsSO");
            if (guids.Length == 0) return null;
            return AssetDatabase.LoadAssetAtPath<ThumbnailSettingsSO>(AssetDatabase.GUIDToAssetPath(guids[0]));
#else
            return null;
#endif
        }
        public static void FrameCamera(Camera cam, float centerX, float centerY, float orthoSize)
        {
            cam.orthographicSize = orthoSize;
            var center = new Vector3(StagingPositionX + centerX, centerY, 0f);
            cam.transform.position = center + Vector3.forward * CameraDistance;
            cam.transform.LookAt(center);
        }

        #endregion


        #region Private Members

        private static void GenerateThumbnailForSO(DefinitionBaseSO so, IReadOnlyList<Color?> channelColorOverrides = null)
        {
#if UNITY_EDITOR
            var texture = RenderThumbnail(so, channelColorOverrides);
            try
            {
                var folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(so)).Replace("\\", "/");
                var thumbnailFolder = folder + "/Thumbnails";
                if (!AssetDatabase.IsValidFolder(thumbnailFolder))
                    AssetDatabase.CreateFolder(folder, "Thumbnails");
                var basePath = thumbnailFolder + "/" + so.name + "_thumb_base.png";
                SaveTexture(texture, basePath);
                AssetDatabase.ImportAsset(basePath);
                ConfigureTextureImport(basePath, alphaIsTransparency: true);
                DeleteOldMaskFile(thumbnailFolder, so.name);
                so.Thumbnail.Base = AssetDatabase.LoadAssetAtPath<Texture2D>(basePath);
                so.Thumbnail.Masks = Array.Empty<Texture2D>();
                EditorUtility.SetDirty(so);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
#endif
        }

#if UNITY_EDITOR
        internal static Texture2D RenderThumbnail(DefinitionBaseSO so, IReadOnlyList<Color?> channelColorOverrides = null)
        {
            ThumbnailRig rig = null;
            GameObject cameraGo = null;
            RenderTexture rt = null;

            try
            {
                EnsureFramingInitialized(so);
                var rotation = Quaternion.Euler(so.Thumbnail.XRotation, so.Thumbnail.YRotation, so.Thumbnail.ZRotation);

                // Prefer rendering the item on a fully-dressed base character (so bundled body-cut
                // meshes get proper skin material/context instead of showing up blank/white) —
                // falls back to the old isolated-item render if no base recipe/studio rig is set up.
                bool builtFullCharacter = false;
                if (so is not BodyDefinitionSO)
                {
                    rig = TryBuildFullCharacterRig(so, rotation);
                    builtFullCharacter = rig != null;
                }

                if (!builtFullCharacter)
                {
                    rig = new ThumbnailRig((GameObject)PrefabUtility.InstantiatePrefab(so.PrefabTemplate), null);
                    rig.Root.transform.position = new Vector3(StagingPositionX, 0, 0);
                    rig.Root.transform.rotation = rotation;
                }

                var rigInstance = rig.Root;
                PlayIdlePose(rigInstance);

                cameraGo = new GameObject("ThumbnailCamera");
                var cam = cameraGo.AddComponent<Camera>();
                cam.orthographic = true;
                // HDRP fits the sun's shadow map to the clip range. Over 0.01–100 m its shadow filter left a
                // dot pattern on the item, so in HDRP the range hugs the item, CameraDistance in front.
                bool highDefinition = CharacterRenderPipeline.Kind == CharacterPipelineKind.HighDefinition;
                cam.nearClipPlane = highDefinition ? CameraDistance - 1.5f : 0.01f;
                cam.farClipPlane = highDefinition ? CameraDistance + 1.5f : 100f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.allowMSAA = false;
                cam.enabled = false;

                FrameCamera(cam, so.Thumbnail.CenterX, so.Thumbnail.CenterY, so.Thumbnail.OrthoSize);

                rt = CharacterRenderPipeline.CreateTarget(TextureSize, TextureSize);
                cam.targetTexture = rt;

                var allRenderers = rigInstance.GetComponentsInChildren<Renderer>();

                // Only the renderer(s) for the item actually being thumbnailed get colored — the rest
                // of a full-character rig keeps whatever the base recipe already dressed it in. An item
                // can bundle more than one SkinnedMeshRenderer sharing the same tint material (e.g.
                // Dress's fixed mesh + its separate MagicaCloth mesh) — so every renderer named in the
                // item's full slot anchor list gets checked, same as GeneratorManager.ApplyColorPresetToSo
                // does for live gameplay, not just the single renderer the tint slot itself names.
                if (so.ReferenceTintSlot != null)
                {
                    var colors = DefinitionsManager.Instance.GetPaletteById(so.ReferenceTintSlot.DefaultColorPaletteId)?.InlineColors ?? new();
                    var anchorNames = so.ReferenceSlot?.SlotAnchorNames;
                    if (anchorNames == null || anchorNames.Count == 0)
                        anchorNames = new List<string> { so.ReferenceTintSlot.SlotAnchorName };

                    foreach (var anchorName in anchorNames)
                    {
                        if (FindRendererByAnchorName(allRenderers, anchorName) is not SkinnedMeshRenderer targetRenderer)
                            continue;

                        var materialIndex = CharacterAPI.FindMaterialIndexByName(targetRenderer, so.ReferenceTintSlot.MaterialName);
                        if (materialIndex < 0)
                            continue;

                        // A dense palette (one entry per *used* channel) maps back onto the used
                        // channels in order — so an item with R unused paints its 2nd/3rd colours
                        // onto G and B, not R and G. Matches ColorPresetInfo.AddColorPreset.
                        var channels = ColorPresetInfo.ChannelsForTint(so.ReferenceTintSlot);
                        for (int channelIndex = 0; channelIndex < channels.Count; channelIndex++)
                            ApplyChannelColor(targetRenderer, channelColorOverrides, channelIndex, colors, channels[channelIndex], materialIndex);
                    }
                }

                if (!builtFullCharacter) CharacterStudioRig.CreateItemRig(rigInstance.transform);
                cam.backgroundColor = Color.clear;
                using (new CharacterCaptureScope(cam, rigInstance))
                    return CharacterRenderPipeline.Capture(cam, CharacterCapturePolicy.Transparent);
            }
            finally
            {
                rig?.Dispose();

                if (cameraGo != null)
                    UnityEngine.Object.DestroyImmediate(cameraGo);

                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }

            }
        }
#endif
        private static void EnsureFramingInitialized(DefinitionBaseSO so)
        {
#if UNITY_EDITOR
            if (so.Thumbnail.OrthoSize > 0f) return;

            var settings = FindSettings();
            if (settings == null)
            {
                Debug.LogWarning("No ThumbnailSettingsSO found — using hardcoded fallback.");
                so.Thumbnail.CenterY = 0.85f;
                so.Thumbnail.OrthoSize = 0.75f;
                return;
            }

            var defaults = settings.GetDefaults(so);
            so.Thumbnail.CenterX = defaults.CenterX;
            so.Thumbnail.CenterY = defaults.CenterY;
            so.Thumbnail.OrthoSize = defaults.OrthoSize;
            so.Thumbnail.YRotation = defaults.YRotation;
            so.Thumbnail.XRotation = defaults.XRotation;
            so.Thumbnail.ZRotation = defaults.ZRotation;
            EditorUtility.SetDirty(so);
#endif
        }

#if UNITY_EDITOR
        public static ThumbnailRig TryBuildFullCharacterRig(DefinitionBaseSO so, Quaternion rotation)
        {
            var baseRecipe = FindCompatibleBaseScreenshotRecipe(so);
            if (baseRecipe == null)
            {
                Debug.LogWarning($"[ThumbnailGenerator] No compatible base screenshot recipe found for '{so.name}' — falling back to isolated item render.");
                return null;
            }

            var studioSettings = Resources.Load<ThumbnailStudioSettingSO>("ThumbnailStudioSetting");
            if (studioSettings == null || studioSettings.studioPrefab == null)
            {
                Debug.LogWarning("[ThumbnailGenerator] No ThumbnailStudioSetting/studioPrefab configured — falling back to isolated item render.");
                return null;
            }

            GameObject rig = null;
            CharacterRecipeSO recipeClone = null;
            try
            {
                // Park the whole rig (lights/camera/points) out at the staging spot too — its lights
                // are directional so position doesn't affect them, but this keeps everything well away
                // from whatever's in the currently open scene.
                rig = (GameObject)PrefabUtility.InstantiatePrefab(studioSettings.studioPrefab);
                rig.transform.position = new Vector3(StagingPositionX, 0, 0);

                var spawner = rig.GetComponentInChildren<CharacterSpawner>();
                if (spawner == null)
                    throw new InvalidOperationException("Studio prefab has no CharacterSpawner.");

                recipeClone = baseRecipe.CloneRuntime();
                if (!SwapSlotInRecipe(recipeClone, so))
                    throw new InvalidOperationException($"Couldn't resolve a recipe slot for '{so.name}'.");

                spawner.DeleteCharacter();
                spawner.PhysicsMode = CharacterPhysicsMode.Disabled;
                spawner.SpawnCharacter(recipeClone);

                // The CharacterSpawner (and therefore the spawned character) sits at a nontrivial local
                // offset within the studio prefab, authored for the studio's own fixed camera/anchor
                // points — not at the rig root. Re-anchor the actual character (found via its Animator,
                // the character root) to the exact staging position/rotation FrameCamera expects.
                var characterAnimator = rig.GetComponentInChildren<Animator>();
                if (characterAnimator == null)
                    throw new InvalidOperationException("Spawned character has no Animator to anchor positioning.");

                characterAnimator.transform.SetPositionAndRotation(new Vector3(StagingPositionX, 0, 0), rotation);

                return new ThumbnailRig(rig, recipeClone);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ThumbnailGenerator] Full-character render setup failed for '{so.name}', falling back to isolated item render: {ex.Message}\n{ex.StackTrace}");
                var incomplete = new ThumbnailRig(rig, recipeClone);
                incomplete.Dispose();
                return null;
            }
        }

        // Rebinds and poses the rig's Animator (if any) to its "Idle" state — a bare clothing/hair
        // prefab has no Animator so this is a no-op for the isolated-item fallback, but a full
        // character rig always has one on its body.
        public static void PlayIdlePose(GameObject rigInstance)
        {
            var animator = rigInstance.GetComponentInChildren<Animator>();
            if (animator == null) return;

            animator.Rebind();
            animator.Update(0f);
            animator.Play("Idle", 0, 0f);
            animator.Update(0.1f);
        }

        public static CharacterRecipeSO FindCompatibleBaseScreenshotRecipe(DefinitionBaseSO so)
        {
            bool Compatible(CharacterRecipeSO r) =>
                r != null && r.BodyDefinitionData != null && !so.ExcludeFromBody.Contains(r.BodyDefinitionData);

            return DefinitionsManager.Instance.GetBaseCharacterForScreenshots()?.FirstOrDefault(Compatible)
                ?? DefinitionsManager.Instance.GetDefaultArchetypes()?.FirstOrDefault(Compatible);
        }

        // Replaces the recipe's slot/accessory for so's category with a single option pointing at
        // so, so SpawnCharacter builds the rest of the recipe as-is and only that one part
        // differs. Hair bangs and facial hair live in a slot's SupportingOptions, not its main
        // AvailableOptions — matches CharacterRecipeSO.GetAppearanceOptionsOfType's own branching.
        private static bool SwapSlotInRecipe(CharacterRecipeSO recipe, DefinitionBaseSO so)
        {
            if (so is AccessoryDefinitionSO accessorySo)
            {
                var accessoryData = recipe.GetAccessoryData(accessorySo.AccessoryType);
                if (accessoryData == null) return false;

                accessoryData.AvailableOptions.SlotOptions.Clear();
                accessoryData.AvailableOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(accessoryData, so));
                return true;
            }

            var bodySlot = so.ReferenceSlot?.BodySlot ?? Slots.None;
            var slotData = recipe.GetSlot(bodySlot);
            if (slotData == null) return false;

            bool isSupport = (so is HairDefinitionSO hairSo && hairSo.IsHairBang) || so is FacialHairDefinitionSO;
            var options = isSupport ? slotData.SupportingOptions : slotData.AvailableOptions;
            options.SlotOptions.Clear();
            options.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(slotData, so));
            return true;
        }
#endif

        private static Renderer FindRendererByAnchorName(Renderer[] renderers, string anchorName)
        {
            foreach (var r in renderers)
            {
                if (r.gameObject.name == anchorName)
                    return r;
            }
            return null;
        }
        private static void SaveTexture(Texture2D texture, string path)
        {
            var png = texture.EncodeToPNG();
            File.WriteAllBytes(path, png);
        }
        private static void ConfigureTextureImport(string path, bool alphaIsTransparency)
        {
#if UNITY_EDITOR
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;

            importer.isReadable = false;
            importer.textureType = TextureImporterType.Default;
            importer.alphaIsTransparency = alphaIsTransparency;
            importer.maxTextureSize = TextureSize;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
#endif
        }
        private static void DeleteOldMaskFile(string folder, string soName)
        {
#if UNITY_EDITOR
            var oldPath = Path.Combine(folder, soName + "_thumb_mask.png").Replace("\\", "/");
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(oldPath) != null)
                AssetDatabase.DeleteAsset(oldPath);
#endif
        }

        private static void ApplyChannelColor(SkinnedMeshRenderer renderer, IReadOnlyList<Color?> overrides, int index,
            List<InlineColorData> paletteColors, ColorPresetInfo.PaintChannelEnum channel, int materialIndex = 0)
        {
            var overrideColor = overrides != null && overrides.Count > index ? overrides[index] : null;
            if (overrideColor.HasValue)
            {
                // Fixed metallic/smoothness for overrides — this path is a cosmetic, thumbnail-only
                // preview color, not tied to any ColorPresetSO's PBR values.
                SetMaterialChannelColor(renderer, overrideColor.Value, 0f, 0f, channel, materialIndex);
                return;
            }

            if (paletteColors.Count > index)
                SetMaterialChannelColor(renderer, paletteColors[index].Color, paletteColors[index].Metalic, paletteColors[index].Smoothness, channel, materialIndex);
        }

        private static void SetMaterialChannelColor(SkinnedMeshRenderer renderer, UnityEngine.Color color, float metallic, float smoothness, ColorPresetInfo.PaintChannelEnum channel, int materialIndex = 0)
        {
            //note I do not save which color preset was applied. Need to see if required later

            if (renderer == null)
                return;
            if (renderer.sharedMaterials.Length <= materialIndex)
                return;

            // Create or reuse a property block
            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb, materialIndex);

            switch (channel)
            {
                case ColorPresetInfo.PaintChannelEnum.Base:
                    mpb.SetColor(CharacterAPI.GetMaterialShaderColorPropertyName(ColorPresetInfo.PaintChannelEnum.Base), color);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderMetallicPropertyName(ColorPresetInfo.PaintChannelEnum.Base), metallic);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderSmoothnessPropertyName(ColorPresetInfo.PaintChannelEnum.Base), smoothness);
                    break;
                case ColorPresetInfo.PaintChannelEnum.R:
                    mpb.SetColor(CharacterAPI.GetMaterialShaderColorPropertyName(ColorPresetInfo.PaintChannelEnum.R), color);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderMetallicPropertyName(ColorPresetInfo.PaintChannelEnum.R), metallic);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderSmoothnessPropertyName(ColorPresetInfo.PaintChannelEnum.R), smoothness);
                    break;
                case ColorPresetInfo.PaintChannelEnum.G:
                    mpb.SetColor(CharacterAPI.GetMaterialShaderColorPropertyName(ColorPresetInfo.PaintChannelEnum.G), color);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderMetallicPropertyName(ColorPresetInfo.PaintChannelEnum.G), metallic);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderSmoothnessPropertyName(ColorPresetInfo.PaintChannelEnum.G), smoothness);
                    break;
                case ColorPresetInfo.PaintChannelEnum.B:
                    mpb.SetColor(CharacterAPI.GetMaterialShaderColorPropertyName(ColorPresetInfo.PaintChannelEnum.B), color);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderMetallicPropertyName(ColorPresetInfo.PaintChannelEnum.B), metallic);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderSmoothnessPropertyName(ColorPresetInfo.PaintChannelEnum.B), smoothness);
                    break;
                case ColorPresetInfo.PaintChannelEnum.A:
                    mpb.SetColor(CharacterAPI.GetMaterialShaderColorPropertyName(ColorPresetInfo.PaintChannelEnum.A), color);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderMetallicPropertyName(ColorPresetInfo.PaintChannelEnum.A), metallic);
                    mpb.SetFloat(CharacterAPI.GetMaterialShaderSmoothnessPropertyName(ColorPresetInfo.PaintChannelEnum.A), smoothness);
                    break;
                default:
                    break;
            }

            // Apply the changes to this renderer only
            renderer.SetPropertyBlock(mpb, materialIndex);
        }
        
        #endregion
    }
}
