using UnityEngine;

namespace QFS
{
    public sealed class AppearanceRecord
    {
        public const int RecordsPerGroup = 32;
        public const int TexelsPerRecord = 15;
        public const int TableWidth = RecordsPerGroup;
        public const int TableHeight = TexelsPerRecord;

        public Color BaseTint = Color.white;
        public Color RTint = Color.white;
        public Color GTint = Color.white;
        public Color BTint = Color.white;
        public Color ATint = Color.white;

        public float BaseMetallic;
        public float RMetallic;
        public float GMetallic;
        public float BMetallic;
        public float AMetallic;

        public float BaseSmoothness = 0.5f;
        public float RSmoothness = 0.5f;
        public float GSmoothness = 0.5f;
        public float BSmoothness = 0.5f;
        public float ASmoothness = 0.5f;

        public int LayerCount;

        public TextureAddress BaseAddress = TextureAddress.Invalid;
        public TextureAddress MaskAddress = TextureAddress.Invalid;
        public TextureAddress NormalAddress = TextureAddress.Invalid;
        public SkinDetailSettings SkinDetails;
        public int SkinDetailBodyIndex = -1;
        public bool SkinDetailFace;
        public int SkinDetailBodyUvCode;
        // A face kept on for the creator's preview on the skin (SkinDetailFeature.FacePreview), even with nothing to draw.
        public bool SkinDetailPreview;

        public bool HasSkinDetails
        {
            get
            {
                if (SkinDetailBodyIndex < 0) return false;
                var freckles = SkinDetails.FreckleMode == FreckleMode.Procedural && SkinDetails.Freckles > 0f;
                var freckleRegions = SkinDetails.GetFreckleRegions();
                var ageRegions = SkinDetails.Regions;
                var faceFreckles = freckles && freckleRegions.x > 0f || SkinDetails.HasFrecklePaint;
                var faceAge = (SkinDetails.Age > 0f || SkinDetails.ExpressionLines > 0f) && ageRegions.x > 0f;
                var bodyFreckles = freckles && (freckleRegions.y > 0f || freckleRegions.z > 0f || freckleRegions.w > 0f || SkinDetails.GetFreckleLegs() > 0f);
                var bodyAge = SkinDetails.Age > 0f && (ageRegions.y > 0f || ageRegions.z > 0f || ageRegions.w > 0f);
                return SkinDetailFace && (faceFreckles || faceAge || SkinDetailPreview) || SkinDetailBodyUvCode > 0 && (bodyFreckles || bodyAge);
            }
        }
        internal float SkinSurfaceCode
        {
            get
            {
                if (!SkinDetailFace) return -SkinDetailBodyUvCode;
                return SkinDetailBodyUvCode > 0 ? 4 + SkinDetailBodyUvCode : 1;
            }
        }

        public bool HasBaseTexture => BaseAddress.IsValid;
        public bool HasMaskTexture => MaskAddress.IsValid;
        public bool HasNormalTexture => NormalAddress.IsValid;
        public AppearanceRecord Copy() => (AppearanceRecord)MemberwiseClone();

        public bool ValueEquals(AppearanceRecord other) => BaseTint.Equals(other.BaseTint) && RTint.Equals(other.RTint)
            && GTint.Equals(other.GTint) && BTint.Equals(other.BTint) && ATint.Equals(other.ATint)
            && BaseMetallic.Equals(other.BaseMetallic) && RMetallic.Equals(other.RMetallic) && GMetallic.Equals(other.GMetallic)
            && BMetallic.Equals(other.BMetallic) && AMetallic.Equals(other.AMetallic)
            && BaseSmoothness.Equals(other.BaseSmoothness) && RSmoothness.Equals(other.RSmoothness) && GSmoothness.Equals(other.GSmoothness)
            && BSmoothness.Equals(other.BSmoothness) && ASmoothness.Equals(other.ASmoothness) && LayerCount == other.LayerCount
            && BaseAddress.Equals(other.BaseAddress) && MaskAddress.Equals(other.MaskAddress) && NormalAddress.Equals(other.NormalAddress)
            && SkinDetails.Equals(other.SkinDetails) && SkinDetailBodyIndex == other.SkinDetailBodyIndex && SkinDetailFace == other.SkinDetailFace
            && SkinDetailBodyUvCode == other.SkinDetailBodyUvCode && SkinDetailPreview == other.SkinDetailPreview;

        public static AppearanceRecord FromDescriptorDefaults(MaterialDescriptor descriptor)
        {
            return new AppearanceRecord
            {
                BaseTint = descriptor.BaseTint,
                RTint = descriptor.RTint,
                GTint = descriptor.GTint,
                BTint = descriptor.BTint,
                ATint = descriptor.ATint,
                BaseMetallic = descriptor.BaseMetallic,
                RMetallic = descriptor.RMetallic,
                GMetallic = descriptor.GMetallic,
                BMetallic = descriptor.BMetallic,
                AMetallic = descriptor.AMetallic,
                BaseSmoothness = descriptor.BaseSmoothness,
                RSmoothness = descriptor.RSmoothness,
                GSmoothness = descriptor.GSmoothness,
                BSmoothness = descriptor.BSmoothness,
                ASmoothness = descriptor.ASmoothness,
                LayerCount = descriptor.LayerCount,
                BaseAddress = descriptor.BaseAddress,
                MaskAddress = descriptor.MaskAddress,
                NormalAddress = descriptor.NormalAddress
            };
        }

        public void CopyTextureAddressesFrom(in TextureAddress baseMap, in TextureAddress mask, in TextureAddress normal)
        {
            BaseAddress = baseMap;
            MaskAddress = mask;
            NormalAddress = normal;
        }

        public void SetAllChannelsFlat(Color color)
        {
            BaseTint = color;
            RTint = color;
            GTint = color;
            BTint = color;
            ATint = color;
            BaseMetallic = 0f;
            RMetallic = 0f;
            GMetallic = 0f;
            BMetallic = 0f;
            AMetallic = 0f;
            BaseSmoothness = 0.5f;
            RSmoothness = 0.5f;
            GSmoothness = 0.5f;
            BSmoothness = 0.5f;
            ASmoothness = 0.5f;
        }

        private static Color LinearRgb(Color value)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                return value;
            return new Color(Mathf.GammaToLinearSpace(value.r), Mathf.GammaToLinearSpace(value.g), Mathf.GammaToLinearSpace(value.b), value.a);
        }

        public void WriteTexels(Color[] table)
        {
            Color baseTint = LinearRgb(BaseTint);
            Color rTint = LinearRgb(RTint);
            Color gTint = LinearRgb(GTint);
            Color bTint = LinearRgb(BTint);
            Color aTint = LinearRgb(ATint);

            table[0] = new Color(baseTint.r, baseTint.g, baseTint.b, baseTint.a);
            table[1] = new Color(rTint.r, rTint.g, rTint.b, rTint.a);
            table[2] = new Color(gTint.r, gTint.g, gTint.b, gTint.a);
            table[3] = new Color(bTint.r, bTint.g, bTint.b, bTint.a);
            table[4] = new Color(aTint.r, aTint.g, aTint.b, aTint.a);
            table[5] = new Color(BaseMetallic, RMetallic, GMetallic, BMetallic);
            table[6] = new Color(BaseSmoothness, RSmoothness, GSmoothness, BSmoothness);
            table[7] = new Color(AMetallic, ASmoothness, LayerCount, 0f);
            table[8] = new Color(BaseAddress.Page, BaseAddress.Slice, MaskAddress.Page, MaskAddress.Slice);
            table[9] = new Color(NormalAddress.Page, NormalAddress.Slice, 0f, 0f);
            if (HasSkinDetails)
            {
                var detail = SkinDetails.Normalized();
                // Freckle zones ride in spare channels (row 7 alpha, row 9 blue and alpha, row 10 alpha above its flag),
                // so the table keeps its size and earlier exports keep reading their rows.
                var zones = SkinDetailBinding.PackFreckleZones(detail);
                table[7].a = zones.x;
                table[9].b = zones.y;
                table[9].a = zones.z;
                table[10] = new Color(detail.FreckleMode == FreckleMode.Procedural ? detail.Freckles : 0f, SkinDetailBinding.EncodeSeed(detail.Seed), detail.Size, 1f + zones.w);
                table[11] = new Color(detail.Age, SkinDetailBinding.EncodeSeed(detail.AgeSeed), detail.Pigment, detail.Wrinkles);
                table[12] = new Color(detail.Tone, detail.Form, SkinSurfaceCode, detail.ExpressionLines);
                table[13] = detail.Regions;
                table[14] = detail.FreckleRegions;
            }
            else
                for (int row = 10; row < TexelsPerRecord; row++) table[row] = Color.clear;
        }

        public static void WriteNeutralRecord(Color[] table, int recordIndex)
        {
            table[recordIndex] = Color.white;
            table[TableWidth * 1 + recordIndex] = Color.white;
            table[TableWidth * 2 + recordIndex] = Color.white;
            table[TableWidth * 3 + recordIndex] = Color.white;
            table[TableWidth * 4 + recordIndex] = Color.white;
            table[TableWidth * 5 + recordIndex] = Color.clear;
            table[TableWidth * 6 + recordIndex] = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            table[TableWidth * 7 + recordIndex] = new Color(0f, 0.5f, 0f, 0f);
            table[TableWidth * 8 + recordIndex] = new Color(-1f, 0f, -1f, 0f);
            table[TableWidth * 9 + recordIndex] = new Color(-1f, 0f, 0f, 0f);
            for (int row = 10; row < TexelsPerRecord; row++) table[TableWidth * row + recordIndex] = Color.clear;
        }
    }
}
