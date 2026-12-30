using UnityEngine;

namespace QFS
{
    internal sealed class OriginalMaterialProgram
    {
        public static Material CreateDerived(Material source)
        {
            var derived = new Material(source);
            derived.name = source.name + " (QFSRuntime)";
            return derived;
        }

        public static void ApplyEyeState(Material material, SnapshotEyeState eyes)
        {
            if (material == null || eyes == null)
                return;
            material.SetColor("_IrisColor", eyes.IrisColor);
            material.SetColor("_ScleraColor", eyes.ScleraColor);
            material.SetColor("_PupilColor", eyes.PupilColor);
            material.SetFloat("_IrisRadius", eyes.IrisRadius);
            material.SetFloat("_IrisSoftness", eyes.IrisSoftness);
            material.SetFloat("_IrisDepth", eyes.IrisDepth);
            material.SetFloat("_IrisDetail", eyes.IrisDetail);
            material.SetFloat("_IrisDetailDensity", eyes.IrisDetailDensity);
            material.SetFloat("_PupilRadius", eyes.PupilRadius);
            material.SetFloat("_PupilSoftness", eyes.PupilSoftness);
            material.SetFloat("_SpecRadius", eyes.SpecRadius);
            material.SetFloat("_SpecSoftness", eyes.SpecSoftness);
            material.SetFloat("_ShadowRadius", eyes.ShadowRadius);
            material.SetFloat("_ShadowOffset", eyes.ShadowOffset);
            material.SetFloat("_ShadowSoftness", eyes.ShadowSoftness);
            material.SetFloat("_ShadowLightness", eyes.ShadowLightness);
        }

        public static void ApplyChannelColor(Material material, SnapshotColorOverride channel)
        {
            if (material == null || channel == null)
                return;
            string colorName = ChannelColorProperty(channel.Channel);
            string metallicName = ChannelMetallicProperty(channel.Channel);
            string smoothnessName = ChannelSmoothnessProperty(channel.Channel);
            if (channel.HasTexture && channel.Texture != null)
            {
                material.SetTexture("_BaseMap", channel.Texture);
                material.SetColor(colorName, Color.white);
                material.SetFloat(metallicName, 0f);
                material.SetFloat(smoothnessName, 0f);
                return;
            }
            material.SetColor(colorName, channel.Color);
            material.SetFloat(metallicName, channel.Metallic);
            material.SetFloat(smoothnessName, channel.Smoothness);
        }

        public static void ApplyRecord(Material material, AppearanceRecord record, TextureLibrarySO library)
        {
            var tints = new[] { record.BaseTint, record.RTint, record.GTint, record.BTint, record.ATint };
            var metallic = new[] { record.BaseMetallic, record.RMetallic, record.GMetallic, record.BMetallic, record.AMetallic };
            var smoothness = new[] { record.BaseSmoothness, record.RSmoothness, record.GSmoothness, record.BSmoothness, record.ASmoothness };
            for (int i = 0; i < 5; i++)
            {
                material.SetColor(ChannelColorProperty(i), tints[i]);
                material.SetFloat(ChannelMetallicProperty(i), metallic[i]);
                material.SetFloat(ChannelSmoothnessProperty(i), smoothness[i]);
            }
            if (record.BaseAddress.IsValid) material.SetTexture("_BaseMap", library.SourceAt(record.BaseAddress));
            if (record.MaskAddress.IsValid) material.SetTexture("_MaskMap", library.SourceAt(record.MaskAddress));
            if (record.NormalAddress.IsValid) material.SetTexture("_NormalMap", library.SourceAt(record.NormalAddress));
            SetLayerCount(material, record.LayerCount);
        }

        public static void SetLayerCount(Material material, int layerCount)
        {
            foreach (string layer in new[] { "ZERO", "ONE", "TWO", "THREE", "FOUR" }) material.DisableKeyword("_NUMBEROFLAYERS_" + layer);
            material.EnableKeyword("_NUMBEROFLAYERS_" + new[] { "ZERO", "ONE", "TWO", "THREE", "FOUR" }[layerCount]);
        }

        public static string ChannelColorProperty(int channel)
        {
            switch (channel)
            {
                case 0: return "_BaseTint";
                case 1: return "_L1Tint";
                case 2: return "_L2Tint";
                case 3: return "_L3Tint";
                case 4: return "_L4Tint";
                default: return "_BaseTint";
            }
        }

        public static string ChannelMetallicProperty(int channel)
        {
            switch (channel)
            {
                case 0: return "_BaseMetallic";
                case 1: return "_L1Metallic";
                case 2: return "_L2Metallic";
                case 3: return "_L3Metallic";
                case 4: return "_L4Metallic";
                default: return "_BaseMetallic";
            }
        }

        public static string ChannelSmoothnessProperty(int channel)
        {
            switch (channel)
            {
                case 0: return "_BaseSmoothness";
                case 1: return "_L1Smoothness";
                case 2: return "_L2Smoothness";
                case 3: return "_L3Smoothness";
                case 4: return "_L4Smoothness";
                default: return "_BaseSmoothness";
            }
        }
    }
}
