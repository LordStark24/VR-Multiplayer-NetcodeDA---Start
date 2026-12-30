using System;
using System.Collections.Generic;
using UnityEngine;
using static QFS.ColorPresetInfo;

namespace QFS
{
    internal static class CharacterAPI
    {
        public static string BASE_COLOR_NAME = "_BaseTint";
        public static string R_COLOR_NAME = "_L1Tint";
        public static string G_COLOR_NAME = "_L2Tint";
        public static string B_COLOR_NAME = "_L3Tint";
        public static string A_COLOR_NAME = "_L4Tint";
        public static string BASE_METALLIC_NAME = "_BaseMetallic";
        public static string R_METALLIC_NAME = "_L1Metallic";
        public static string G_METALLIC_NAME = "_L2Metallic";
        public static string B_METALLIC_NAME = "_L3Metallic";
        public static string A_METALLIC_NAME = "_L4Metallic";
        public static string BASE_SMOOTHNESS_NAME = "_BaseSmoothness";
        public static string R_SMOOTHNESS_NAME = "_L1Smoothness";
        public static string G_SMOOTHNESS_NAME = "_L2Smoothness";
        public static string B_SMOOTHNESS_NAME = "_L3Smoothness";
        public static string A_SMOOTHNESS_NAME = "_L4Smoothness";

        public static string BLENDSHAPE_PREFIX_EXPRESSIONS = "EX_";
        public static string BLENDSHAPE_PREFIX_FACE = "FC_";
        public static string BLENDSHAPE_PREFIX_BODY = "BC_";
        public static string BLENDSHAPE_PREFIX_ADAPT = "Adpt_";
        public static string BLENDSHAPE_PREFIX_CORRECTIVE = "Corretive_";

        public static Transform FindChildByNameRecursive(Transform parent, string name)
        {
            if (parent == null) return null;

            foreach (Transform child in parent)
            {
                if (child.name == name)
                    return child;

                Transform found = FindChildByNameRecursive(child, name);
                if (found != null)
                    return found;
            }

            return null;
        }

        public static int FindMaterialIndexByName(Renderer renderer, string materialName)
        {
            if (renderer == null || string.IsNullOrEmpty(materialName)) return -1;

            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && materials[i].name == materialName)
                    return i;
            }

            return -1;
        }

        public static string GetMaterialShaderColorPropertyName(PaintChannelEnum forChannel)
        {
            switch (forChannel)
            {
                case PaintChannelEnum.Base: return BASE_COLOR_NAME;
                case PaintChannelEnum.R: return R_COLOR_NAME;
                case PaintChannelEnum.G: return G_COLOR_NAME;
                case PaintChannelEnum.B: return B_COLOR_NAME;
                case PaintChannelEnum.A: return A_COLOR_NAME;
                default: return string.Empty;
            }
        }

        public static string GetMaterialShaderMetallicPropertyName(PaintChannelEnum forChannel)
        {
            switch (forChannel)
            {
                case PaintChannelEnum.Base: return BASE_METALLIC_NAME;
                case PaintChannelEnum.R: return R_METALLIC_NAME;
                case PaintChannelEnum.G: return G_METALLIC_NAME;
                case PaintChannelEnum.B: return B_METALLIC_NAME;
                case PaintChannelEnum.A: return A_METALLIC_NAME;
                default: return string.Empty;
            }
        }

        public static string GetMaterialShaderSmoothnessPropertyName(PaintChannelEnum forChannel)
        {
            switch (forChannel)
            {
                case PaintChannelEnum.Base: return BASE_SMOOTHNESS_NAME;
                case PaintChannelEnum.R: return R_SMOOTHNESS_NAME;
                case PaintChannelEnum.G: return G_SMOOTHNESS_NAME;
                case PaintChannelEnum.B: return B_SMOOTHNESS_NAME;
                case PaintChannelEnum.A: return A_SMOOTHNESS_NAME;
                default: return string.Empty;
            }
        }

        public static void SetEyeMaterialColor(SkinnedMeshRenderer renderer, Color irisColor, int materialIndex = 0)
        {
            if (renderer == null || renderer.sharedMaterials.Length <= materialIndex)
                return;

            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb, materialIndex);
            mpb.SetColor("_IrisColor", irisColor);
            renderer.SetPropertyBlock(mpb, materialIndex);
        }

        public static void SetMaterialTexture(SkinnedMeshRenderer renderer, Texture texture, int materialIndex = 0)
        {
            if (renderer == null || renderer.sharedMaterials.Length <= materialIndex)
                return;

            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb, materialIndex);
            mpb.SetTexture("_BaseMap", texture);
            renderer.SetPropertyBlock(mpb, materialIndex);
        }

        public static void SetMaterialTextureOrChannelColor(SkinnedMeshRenderer renderer, Texture texture, Color color, float metallic, float smoothness, PaintChannelEnum channel, int materialIndex = 0)
        {
            if (texture != null)
            {
                SetMaterialTexture(renderer, texture, materialIndex);
                SetMaterialChannelColor(renderer, Color.white, 0f, 0f, channel, materialIndex);
                return;
            }

            SetMaterialChannelColor(renderer, color, metallic, smoothness, channel, materialIndex);
        }

        public static bool DoesRendererHaveBlendshape(SkinnedMeshRenderer renderer, string blendshapeName)
        {
            return renderer.sharedMesh.GetBlendShapeIndex(blendshapeName) >= 0;
        }

        public static void SetRendererBlendshapeValue(SkinnedMeshRenderer renderer, string blendshapeName, float blendshapeValue)
        {
            if (renderer == null) return;
            if (string.IsNullOrEmpty(blendshapeName)) return;

            int idx = renderer.sharedMesh.GetBlendShapeIndex(blendshapeName);
            if (idx >= 0)
            {
                try
                {
                    renderer.SetBlendShapeWeight(idx, blendshapeValue);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error setting blendshape value on {renderer.name} bs name: {blendshapeName} bs value: {blendshapeValue}");
                    Debug.Log(ex.Message + ex.InnerException);
                }
            }
        }

        public static void SetMaterialChannelColor(SkinnedMeshRenderer renderer, Color color, float metallic, float smoothness, PaintChannelEnum channel, int materialIndex = 0)
        {
            if (renderer == null || renderer.sharedMaterials.Length <= materialIndex)
                return;

            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb, materialIndex);
            mpb.SetColor(GetMaterialShaderColorPropertyName(channel), color);
            mpb.SetFloat(GetMaterialShaderMetallicPropertyName(channel), metallic);
            mpb.SetFloat(GetMaterialShaderSmoothnessPropertyName(channel), smoothness);
            renderer.SetPropertyBlock(mpb, materialIndex);
        }

        public static void ClearPropertyBlock(Renderer renderer)
        {
            if (renderer != null)
            {
                renderer.SetPropertyBlock(null);
                for (int material = 0; material < renderer.sharedMaterials.Length; material++) renderer.SetPropertyBlock(null, material);
            }
        }
    }
}
