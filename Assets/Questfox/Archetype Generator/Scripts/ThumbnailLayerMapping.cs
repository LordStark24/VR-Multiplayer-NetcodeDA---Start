using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class ThumbnailLayerMapping
    {
        public const int MaxLayers = 4;

        public static readonly int BaseTexID = Shader.PropertyToID("_BaseTex");
        public static readonly int LayerCountID = Shader.PropertyToID("_LayerCount");

        public static readonly int[] MaskTexIDs =
        {
            Shader.PropertyToID("_MaskTex0"),
            Shader.PropertyToID("_MaskTex1"),
            Shader.PropertyToID("_MaskTex2"),
            Shader.PropertyToID("_MaskTex3"),
        };

        public static readonly int[] BaseTintIDs =
        {
            Shader.PropertyToID("_BaseTint0"),
            Shader.PropertyToID("_BaseTint1"),
            Shader.PropertyToID("_BaseTint2"),
            Shader.PropertyToID("_BaseTint3"),
        };

        public static readonly int[] TintRIDs =
        {
            Shader.PropertyToID("_TintR0"),
            Shader.PropertyToID("_TintR1"),
            Shader.PropertyToID("_TintR2"),
            Shader.PropertyToID("_TintR3"),
        };

        public static readonly int[] TintGIDs =
        {
            Shader.PropertyToID("_TintG0"),
            Shader.PropertyToID("_TintG1"),
            Shader.PropertyToID("_TintG2"),
            Shader.PropertyToID("_TintG3"),
        };

        public static readonly int[] TintBIDs =
        {
            Shader.PropertyToID("_TintB0"),
            Shader.PropertyToID("_TintB1"),
            Shader.PropertyToID("_TintB2"),
            Shader.PropertyToID("_TintB3"),
        };

        public static List<SlotTint> GetOrderedLayerTints(DefinitionBaseSO so)
        {
            var result = new List<SlotTint>();
            if (so.Slots == null) return result;

            var seen = new HashSet<string>();
            foreach (var slot in so.Slots)
            {
                if (slot.SlotTints == null) continue;
                foreach (var tint in slot.SlotTints)
                {
                    if (seen.Add(tint.SlotAnchorName))
                        result.Add(tint);
                    if (result.Count >= MaxLayers) return result;
                }
            }

            return result;
        }

        public static void SetupMaterial(Material material, DefinitionBaseSO so)
        {
            material.SetTexture(BaseTexID, so.Thumbnail.Base);
            var layerCount = Mathf.Min(so.Thumbnail.Masks.Length, MaxLayers);
            material.SetFloat(LayerCountID, layerCount);
            for (var i = 0; i < layerCount; i++)
                material.SetTexture(MaskTexIDs[i], so.Thumbnail.Masks[i]);
            ApplyLayerTints(material, so);
        }

        public static void ApplyLayerTints(Material material, DefinitionBaseSO so)
        {
            //var layerTints = GetOrderedLayerTints(so);
            //for (var i = 0; i < layerTints.Count; i++)
            //{
            //    var tint = layerTints[i];
            //    material.SetColor(BaseTintIDs[i], tint.BaseColorPreset != null ? tint.BaseColorPreset.Color : Color.white);
            //    material.SetColor(TintRIDs[i], tint.RUsed && tint.RColorPreset != null ? tint.RColorPreset.Color : Color.white);
            //    material.SetColor(TintGIDs[i], tint.GUsed && tint.GColorPreset != null ? tint.GColorPreset.Color : Color.white);
            //    material.SetColor(TintBIDs[i], tint.BUsed && tint.BColorPreset != null ? tint.BColorPreset.Color : Color.white);
            //}
        }
    }
}
