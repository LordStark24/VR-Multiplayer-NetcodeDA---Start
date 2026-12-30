using System;
using UnityEngine;
using UnityEngine.Rendering;
#if QFS_URP
using UnityEngine.Rendering.Universal;
#endif
#if QFS_HDRP
using UnityEngine.Rendering.HighDefinition;
#endif

namespace QFS
{
    public enum CharacterPipelineKind { Unsupported, Universal, HighDefinition }
    internal enum CharacterCapturePolicy { Transparent, Opaque, Silhouette }

    internal static class CharacterRenderPipeline
    {
        internal static CharacterPipelineKind Kind => Identify(GraphicsSettings.currentRenderPipeline);

        internal static CharacterPipelineKind Identify(RenderPipelineAsset asset)
        {
#if QFS_URP
            if (asset is UniversalRenderPipelineAsset) return CharacterPipelineKind.Universal;
#endif
#if QFS_HDRP
            if (asset is HDRenderPipelineAsset) return CharacterPipelineKind.HighDefinition;
#endif
            return CharacterPipelineKind.Unsupported;
        }

        internal static void RequireSupported()
        {
            if (Kind == CharacterPipelineKind.Unsupported)
                throw new InvalidOperationException("Archetype Generator requires an active Universal or High Definition render pipeline.");
        }

        internal static bool HasPreviewAlpha
        {
            get
            {
#if QFS_HDRP
                if (GraphicsSettings.currentRenderPipeline is HDRenderPipelineAsset asset)
                    return asset.currentPlatformRenderPipelineSettings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
#endif
                return Kind == CharacterPipelineKind.Universal;
            }
        }

        internal static RenderTexture CreateTarget(int width, int height) => Kind == CharacterPipelineKind.HighDefinition
            ? new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            : new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);

        internal static void Configure(Camera camera, CharacterCapturePolicy policy, bool skyClear = false)
        {
            RequireSupported();
            camera.allowMSAA = false;
            camera.allowHDR = Kind == CharacterPipelineKind.HighDefinition;
            camera.allowDynamicResolution = false;
#if QFS_URP
            if (Kind == CharacterPipelineKind.Universal)
            {
                var data = camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = false;
                data.renderShadows = policy != CharacterCapturePolicy.Silhouette;
                data.antialiasing = AntialiasingMode.None;
            }
#endif
#if QFS_HDRP
            if (Kind == CharacterPipelineKind.HighDefinition)
            {
                var data = camera.GetComponent<HDAdditionalCameraData>() ?? camera.gameObject.AddComponent<HDAdditionalCameraData>();
                data.clearColorMode = skyClear ? HDAdditionalCameraData.ClearColorMode.Sky : HDAdditionalCameraData.ClearColorMode.Color;
                data.backgroundColorHDR = camera.backgroundColor.linear;
                data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                data.allowDynamicResolution = false;
                data.customRenderingSettings = true;
                foreach (var field in new[] {
                    FrameSettingsField.Postprocess, FrameSettingsField.ExposureControl, FrameSettingsField.SSR,
                    FrameSettingsField.TransparentSSR, FrameSettingsField.SSAO, FrameSettingsField.SSGI,
                    FrameSettingsField.Volumetrics, FrameSettingsField.ReprojectionForVolumetrics,
                    FrameSettingsField.VolumetricClouds, FrameSettingsField.MotionVectors, FrameSettingsField.ContactShadows,
                    FrameSettingsField.SubsurfaceScattering, FrameSettingsField.Transmission, FrameSettingsField.Refraction,
                    FrameSettingsField.Distortion, FrameSettingsField.Decals, FrameSettingsField.TransparentPrepass,
                    FrameSettingsField.TransparentPostpass, FrameSettingsField.LowResTransparent,
                    FrameSettingsField.ScreenSpaceShadows, FrameSettingsField.AtmosphericScattering,
                    FrameSettingsField.ReflectionProbe, FrameSettingsField.PlanarProbe, FrameSettingsField.SkyReflection,
#if QFS_HDRP_17
                    FrameSettingsField.AdaptiveProbeVolume,
#else
                    FrameSettingsField.ProbeVolume,
#endif
                    FrameSettingsField.CustomPass, FrameSettingsField.RayTracing, FrameSettingsField.Water })
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.ShadowMaps, policy != CharacterCapturePolicy.Silhouette);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.ShadowMaps] = true;
            }
#endif
        }

        internal static void ApplyLight(CharacterStudioRig.LightBaseline baseline)
        {
            var light = baseline.Light;
#if QFS_HDRP
            if (Kind == CharacterPipelineKind.HighDefinition)
            {
                // HDRP adds its own light data to lights loaded with a scene before this runs, so the data
                // being there doesn't mean the light was converted. A converted light is in Lux; the data
                // HDRP adds by itself isn't, and those lights stayed about 2.8x too dark.
                float intensity = light.intensity;
                var data = light.GetComponent<HDAdditionalLightData>();
#if QFS_HDRP_17
                bool converted = data != null && light.lightUnit == LightUnit.Lux;
#else
                bool converted = data != null && data.lightUnit == LightUnit.Lux;
#endif
                if (data == null) data = light.gameObject.AddComponent<HDAdditionalLightData>();
                // HDRP reads shadow bias from its own light data, not the Light. At its default 512 px the key
                // light's shadows broke into blocks on face and neck that crawled as the character moved. HDRP's
                // High shadow filter (PCSS) draws near shadows almost sharp and leaves its noise to TAA, which the
                // character cameras turn off; under High, a minimum blur and more samples leave a faint dot pattern
                // up close. Once CameraRig fitted the clip range, a bias of 2 (on a 2048 px map) only lifted shadows
                // a few centimetres off their casters, so a hat brim lit the forehead below it.
                // Where hair lies on the skin (the hairline), the caster is too close for PCSS to blur, so a hair
                // shadow's edge is drawn one map pixel at a time; at 2048 px those steps showed on the forehead and
                // around the eyes in the Face view. The map is 4096 px for half-size steps. HDRP measures bias and
                // the PCSS minimum blur in map pixels, so both are doubled to keep the look of 2048 px with HDRP's
                // default bias (0.75/0.5) and a 3 pixel blur: the same shadows, only finer edges.
                if (baseline.UseOwnShadowBias)
                {
                    data.normalBias = 1.5f;
                    data.slopeBias = 1f;
                    data.shadowResolution.useOverride = true;
                    data.shadowResolution.@override = 4096;
#if QFS_HDRP_17
                    data.dirLightPCSSMinFilterSizeTexels = 6f;
                    data.dirLightPCSSFilterSampleCount = 64;
                    data.dirLightPCSSBlockerSampleCount = 64;
#else
                    // HDRP 14 has the same settings under older names. Its minimum blur is in thousandths of a
                    // 4096 px map, so 0.73 is the same 3 texels. Without it, hair shadows on Unity 2022 were
                    // hard, stepped and speckled under High.
                    data.minFilterSize = 0.73f;
                    data.filterSampleCount = 64;
                    data.blockerSampleCount = 64;
#endif
                }
                if (converted) return;
#if QFS_HDRP_17
                light.lightUnit = LightUnit.Lux;
                light.intensity = intensity * Mathf.PI * 0.889f;
#else
                data.SetIntensity(intensity * Mathf.PI * 0.889f, LightUnit.Lux);
#endif
            }
#endif
#if QFS_URP
            if (Kind == CharacterPipelineKind.Universal && light.GetComponent<UniversalAdditionalLightData>() == null)
                light.gameObject.AddComponent<UniversalAdditionalLightData>().usePipelineSettings = !baseline.UseOwnShadowBias;
#endif
        }

#if QFS_SRP_CORE
        internal static VolumeProfile CreateEnvironment(Color top, Color middle, Color bottom)
        {
#if QFS_HDRP
            if (Kind == CharacterPipelineKind.HighDefinition)
            {
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.hideFlags = HideFlags.HideAndDontSave;
                var environment = profile.Add<VisualEnvironment>(true);
                environment.skyType.Override((int)SkyType.Gradient);
                environment.cloudType.Override(0);
                environment.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
                var sky = profile.Add<GradientSky>(true);
                sky.top.Override(top); sky.middle.Override(middle); sky.bottom.Override(bottom);
                var indirect = profile.Add<IndirectLightingController>(true);
                indirect.indirectDiffuseLightingMultiplier.Override(0.952f);
                indirect.reflectionLightingMultiplier.Override(0f);
                indirect.reflectionProbeIntensityMultiplier.Override(0f);
#if QFS_HDRP_17
                indirect.indirectDiffuseLightingLayers.Override(UnityEngine.Rendering.HighDefinition.RenderingLayerMask.Everything);
                indirect.reflectionLightingLayers.Override(UnityEngine.Rendering.HighDefinition.RenderingLayerMask.Everything);
#else
                indirect.indirectDiffuseLightingLayers.Override(LightLayerEnum.Everything);
                indirect.reflectionLightingLayers.Override(LightLayerEnum.Everything);
#endif
                profile.Add<MicroShadowing>(true).enable.Override(false);
                var shadows = profile.Add<HDShadowSettings>(true);
                // The studio cameras see 5-15 m (generator) and up to 20 m (thumbnails). Over 30 m in four
                // cascades the character fell into the third, coarse one; one cascade over 20 m keeps the
                // whole shadow map on the character.
                shadows.maxShadowDistance.Override(20f);
                shadows.cascadeShadowSplitCount.Override(1);
                foreach (var component in profile.components) component.hideFlags = HideFlags.HideAndDontSave;
                return profile;
            }
#endif
            return null;
        }

        internal static void DestroyEnvironment(VolumeProfile profile)
        {
            if (profile == null) return;
            foreach (var component in profile.components) RuntimeObjects.Destroy(component);
            RuntimeObjects.Destroy(profile);
        }
#endif

        internal static Texture2D Capture(Camera camera, CharacterCapturePolicy policy)
        {
            var target = camera.targetTexture;
            var previous = RenderTexture.active;
            var clear = camera.backgroundColor;
            var flags = camera.clearFlags;
            bool enabled = camera.enabled;
#if QFS_HDRP
            var hd = camera.GetComponent<HDAdditionalCameraData>();
            var hdClear = hd != null ? hd.clearColorMode : HDAdditionalCameraData.ClearColorMode.Color;
            var hdBackground = hd != null ? hd.backgroundColorHDR : Color.clear;
#endif
            Texture2D black = null, white = null, result = null;
            // The Start point preview of the skin panel never ends up in a picture.
            var startPreview = FreckleStartPreview.Suspend();
            try
            {
                Configure(camera, policy);
                camera.clearFlags = CameraClearFlags.SolidColor;
                if (policy == CharacterCapturePolicy.Silhouette) SetBackground(camera, Color.black);
                else if (Kind == CharacterPipelineKind.HighDefinition)
                {
                    camera.enabled = true;
                    camera.Render();
                    AsyncGPUReadback.WaitAllRequests();
                }
                bool recover = Kind == CharacterPipelineKind.HighDefinition && policy == CharacterCapturePolicy.Transparent;
                if (recover) SetBackground(camera, Color.black);
                camera.Render();
                if (recover)
                {
                    black = Read(target, true);
                    SetBackground(camera, Color.white);
                    camera.Render();
                    white = Read(target, true);
                    var pixels = black.GetPixels();
                    var whitePixels = white.GetPixels();
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        var difference = whitePixels[i] - pixels[i];
                        float alpha = Mathf.Clamp01(1f - (difference.r + difference.g + difference.b) / 3f);
                        var color = alpha > 0f ? pixels[i] / alpha : Color.clear;
                        color = color.gamma;
                        color.a = alpha;
                        pixels[i] = color;
                    }
                    result = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                    result.SetPixels(pixels);
                    result.Apply();
                }
                else
                {
                    result = Read(target, Kind == CharacterPipelineKind.HighDefinition);
                    if (policy == CharacterCapturePolicy.Silhouette || Kind == CharacterPipelineKind.HighDefinition)
                    {
                        var pixels = result.GetPixels();
                        for (int i = 0; i < pixels.Length; i++)
                            pixels[i] = policy == CharacterCapturePolicy.Silhouette
                                ? new Color(1f, 1f, 1f, Mathf.Clamp01(pixels[i].r)) : pixels[i].gamma;
                        var encoded = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                        encoded.SetPixels(pixels);
                        encoded.Apply();
                        RuntimeObjects.Destroy(result);
                        result = encoded;
                    }
                }
                return result;
            }
            catch
            {
                if (result != null) RuntimeObjects.Destroy(result);
                throw;
            }
            finally
            {
                if (black != null) RuntimeObjects.Destroy(black);
                if (white != null) RuntimeObjects.Destroy(white);
                FreckleStartPreview.Restore(startPreview);
                camera.enabled = enabled;
                camera.backgroundColor = clear;
                camera.clearFlags = flags;
                RenderTexture.active = previous;
#if QFS_HDRP
                hd = camera.GetComponent<HDAdditionalCameraData>();
                if (hd != null) { hd.clearColorMode = hdClear; hd.backgroundColorHDR = hdBackground; }
#endif
            }
        }

        private static void SetBackground(Camera camera, Color color)
        {
            camera.backgroundColor = color;
#if QFS_HDRP
            if (Kind == CharacterPipelineKind.HighDefinition)
                camera.GetComponent<HDAdditionalCameraData>().backgroundColorHDR = color;
#endif
        }

        private static Texture2D Read(RenderTexture target, bool linear)
        {
            var texture = new Texture2D(target.width, target.height, linear ? TextureFormat.RGBAFloat : TextureFormat.RGBA32, false, linear);
            try
            {
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                texture.Apply();
                return texture;
            }
            catch { RuntimeObjects.Destroy(texture); throw; }
        }
    }
}
