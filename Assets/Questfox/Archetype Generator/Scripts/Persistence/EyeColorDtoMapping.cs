namespace QFS
{
    // Shared by RecipeSerializer (CharacterRecipeSO.EyeColor) and RuntimeBlendShapePresetStore
    // (BlendShapeListSO.EyeColor), so both JSON formats encode eye color the same way.
    internal static class EyeColorDtoMapping
    {
        public static EyeColorDto ToDto(EyeColorPreset eye)
        {
            var dto = new EyeColorDto();
            if (eye == null) return dto;
            dto.IrisRadius        = ToRangeDto(eye.IrisRadius);
            dto.IrisSoftness      = ToRangeDto(eye.IrisSoftness);
            dto.IrisDepth         = ToRangeDto(eye.IrisDepth);
            dto.IrisDetail        = ToRangeDto(eye.IrisDetail);
            dto.IrisDetailDensity = ToRangeDto(eye.IrisDetailDensity);
            dto.PupilRadius       = ToRangeDto(eye.PupilRadius);
            dto.PupilSoftness     = ToRangeDto(eye.PupilSoftness);
            dto.SpecRadius        = ToRangeDto(eye.SpecRadius);
            dto.SpecSoftness      = ToRangeDto(eye.SpecSoftness);
            dto.ShadowRadius      = ToRangeDto(eye.ShadowRadius);
            dto.ShadowOffset      = ToRangeDto(eye.ShadowOffset);
            dto.ShadowSoftness    = ToRangeDto(eye.ShadowSoftness);
            dto.ShadowLightness   = ToRangeDto(eye.ShadowLightness);
            return dto;
        }

        public static EyeColorPreset FromDto(EyeColorDto dto)
        {
            var eye = new EyeColorPreset();
            if (dto != null) ApplyTo(dto, eye);
            return eye;
        }

        public static void ApplyTo(EyeColorDto dto, EyeColorPreset eye)
        {
            if (dto.IrisRadius        != null) eye.IrisRadius        = new RangedFloat(dto.IrisRadius.Min,        dto.IrisRadius.Max);
            if (dto.IrisSoftness      != null) eye.IrisSoftness      = new RangedFloat(dto.IrisSoftness.Min,      dto.IrisSoftness.Max);
            if (dto.IrisDepth         != null) eye.IrisDepth         = new RangedFloat(dto.IrisDepth.Min,         dto.IrisDepth.Max);
            if (dto.IrisDetail        != null) eye.IrisDetail        = new RangedFloat(dto.IrisDetail.Min,        dto.IrisDetail.Max);
            if (dto.IrisDetailDensity != null) eye.IrisDetailDensity = new RangedFloat(dto.IrisDetailDensity.Min, dto.IrisDetailDensity.Max);
            if (dto.PupilRadius       != null) eye.PupilRadius       = new RangedFloat(dto.PupilRadius.Min,       dto.PupilRadius.Max);
            if (dto.PupilSoftness     != null) eye.PupilSoftness     = new RangedFloat(dto.PupilSoftness.Min,     dto.PupilSoftness.Max);
            if (dto.SpecRadius        != null) eye.SpecRadius        = new RangedFloat(dto.SpecRadius.Min,        dto.SpecRadius.Max);
            if (dto.SpecSoftness      != null) eye.SpecSoftness      = new RangedFloat(dto.SpecSoftness.Min,      dto.SpecSoftness.Max);
            if (dto.ShadowRadius      != null) eye.ShadowRadius      = new RangedFloat(dto.ShadowRadius.Min,      dto.ShadowRadius.Max);
            if (dto.ShadowOffset      != null) eye.ShadowOffset      = new RangedFloat(dto.ShadowOffset.Min,      dto.ShadowOffset.Max);
            if (dto.ShadowSoftness    != null) eye.ShadowSoftness    = new RangedFloat(dto.ShadowSoftness.Min,    dto.ShadowSoftness.Max);
            if (dto.ShadowLightness   != null) eye.ShadowLightness   = new RangedFloat(dto.ShadowLightness.Min,   dto.ShadowLightness.Max);
        }

        private static RangeDto ToRangeDto(RangedFloat range) => new RangeDto
        {
            Min = range != null ? range.Min : 0f,
            Max = range != null ? range.Max : 0f
        };
    }
}
