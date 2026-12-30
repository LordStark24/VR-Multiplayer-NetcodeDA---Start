using System.Collections.Generic;

namespace QFS
{
    [System.Serializable]
    internal class RecipeDto
    {
        public int SchemaVersion = 1;
        public string Id;
        // Deprecated — no longer written (see RecipeSerializer.ToDto). Kept only so older saved
        // files with a "Name" field still deserialize without error; nothing reads this anymore.
        public string Name;
        public long CreatedDate; // Unix seconds (UTC)
        public int? SkinSamplingSeed;
        public string BodyDefinitionId;
        public string BaseArchetypeId;
        // Added alongside BaseArchetypeId as an extra disambiguator for an id collision between two
        // archetypes — absent on files saved before this existed, in which case resolution falls back
        // to id-only matching (see RecipeSerializer.FromDto / DefinitionResolver.ResolveRecipe).
        public string BaseArchetypeName;
        public bool IsArchetype;
        public List<BlendShapeDto> GlobalBlendShapes = new();
        [UnityEngine.SerializeField] internal List<BlendShapeDto> ExpressionBlendShapes = new();
        public float ExpressionPositionX;
        public float ExpressionPositionY;
        public float ExpressionRadius;
        public float MouthOpen = 1f;
        public List<SlotDto> Slots = new();
        public List<SlotDto> Accessories = new();
        public SkinColorDto SkinColor = new();
        public EyeColorDto EyeColor;
        public HeightDto Height = new();
        public List<OverrideDto> Overrides = new();
        // Left out of the file when the hat sits as made and no archetype setting is changed.
        public HatStyleDto HatStyle;
        // Left out of the file when the glasses sit as made.
        public GlassesStyleDto GlassesStyle;

        public RecipeDto Copy() => new RecipeDto { SchemaVersion = SchemaVersion, Id = Id, Name = Name, CreatedDate = CreatedDate, SkinSamplingSeed = SkinSamplingSeed,
            BodyDefinitionId = BodyDefinitionId, BaseArchetypeId = BaseArchetypeId, BaseArchetypeName = BaseArchetypeName, IsArchetype = IsArchetype,
            GlobalBlendShapes = GlobalBlendShapes.ConvertAll(shape => shape.Copy()), ExpressionPositionX = ExpressionPositionX, ExpressionPositionY = ExpressionPositionY,
            ExpressionBlendShapes = ExpressionBlendShapes.ConvertAll(shape => shape.Copy()),
            ExpressionRadius = ExpressionRadius, MouthOpen = MouthOpen, Slots = Slots.ConvertAll(slot => slot.Copy()), Accessories = Accessories.ConvertAll(slot => slot.Copy()),
            SkinColor = new SkinColorDto { Colors = SkinColor.Colors.ConvertAll(color => new SkinColorEntryDto { Type = color.Type, Weight = color.Weight, Color = color.Color.Copy() }),
                UsedTextures = new List<int>(SkinColor.UsedTextures), Details = SkinColor.Details }, Height = new HeightDto { Height = Height.Height.Copy(), HeadSize = Height.HeadSize.Copy(), Shoulders = Height.Shoulders.Copy() },
            EyeColor = EyeColor?.Copy(), Overrides = Overrides.ConvertAll(value => new OverrideDto { Category = value.Category, Override = value.Override, ColorOverride = value.ColorOverride }),
            HatStyle = HatStyle?.Copy(), GlassesStyle = GlassesStyle?.Copy() };
    }

    [System.Serializable]
    internal class SlotDto
    {
        public Slots Slot;
        public AccessoryTypeEnum AccessoryType;
        public List<OptionDto> Available = new();
        public List<OptionDto> Supporting = new();
        public List<BlendShapeDto> BlendShapes = new();
        public ColorPresetDto CategoryWideColor;
        public SlotDto Copy() => new SlotDto { Slot = Slot, AccessoryType = AccessoryType, Available = Available.ConvertAll(option => option.Copy()),
            Supporting = Supporting.ConvertAll(option => option.Copy()), BlendShapes = BlendShapes.ConvertAll(shape => shape.Copy()), CategoryWideColor = CategoryWideColor?.Copy() };
    }

    [System.Serializable]
    internal class OptionDto
    {
        public string DefinitionId;
        [UnityEngine.SerializeField] internal string ResolvedDefinitionId;
        public float Weight = 1f;
        public ColorPresetDto Color = new();
        public OptionDto Copy() => new OptionDto { DefinitionId = DefinitionId, ResolvedDefinitionId = ResolvedDefinitionId, Weight = Weight, Color = Color.Copy() };
    }

    [System.Serializable]
    internal class ColorPresetDto
    {
        public List<ColorPresetItemDto> Presets = new();
        public ColorPresetDto Copy() => new ColorPresetDto { Presets = Presets.ConvertAll(preset => preset.Copy()) };
    }

    [System.Serializable]
    internal class ColorPresetItemDto
    {
        public float Weight = 1f;
        public List<ColorChannelDto> Colors = new();
        public ColorPresetItemDto Copy() => new ColorPresetItemDto { Weight = Weight, Colors = Colors.ConvertAll(color => new ColorChannelDto { Channel = color.Channel, Color = color.Color.Copy() }) };
    }

    [System.Serializable]
    internal class ColorChannelDto
    {
        public ColorPresetInfo.PaintChannelEnum Channel;
        public ColorDto Color = new();
    }

    [System.Serializable]
    internal class ColorDto
    {
        public float R;
        public float G;
        public float B;
        public float A = 1f;
        public float Smoothness;
        public float Metalic;
        public List<string> TextureIds = new();
        public ColorDto Copy() => new ColorDto { R = R, G = G, B = B, A = A, Smoothness = Smoothness, Metalic = Metalic, TextureIds = new List<string>(TextureIds) };
    }

    [System.Serializable]
    internal class BlendShapeDto
    {
        public string Name;
        public float Min;
        public float Max;
        public BlendShapeDto Copy() => new BlendShapeDto { Name = Name, Min = Min, Max = Max };
    }

    [System.Serializable]
    internal class SkinColorDto
    {
        public List<SkinColorEntryDto> Colors = new();
        public List<int> UsedTextures = new();
        public SkinDetailSettings Details;
    }

    [System.Serializable]
    internal class SkinColorEntryDto
    {
        public ColorCategory Type;
        public float Weight = 1f;
        public ColorDto Color = new();
    }

    [System.Serializable]
    internal class HeightDto
    {
        public RangeDto Height = new();
        public RangeDto HeadSize = new();
        public RangeDto Shoulders = new();
    }

    [System.Serializable]
    internal class RangeDto
    {
        public float Min;
        public float Max;
        public RangeDto Copy() => new RangeDto { Min = Min, Max = Max };
    }

    [System.Serializable]
    internal class OverrideDto
    {
        public BlendShapeTranslationSO.Categories Category;
        public bool Override;
        public bool ColorOverride;
    }

    [System.Serializable]
    internal class EyeColorDto
    {
        public RangeDto IrisRadius;
        public RangeDto IrisSoftness;
        public RangeDto IrisDepth;
        public RangeDto IrisDetail;
        public RangeDto IrisDetailDensity;
        public RangeDto PupilRadius;
        public RangeDto PupilSoftness;
        public RangeDto SpecRadius;
        public RangeDto SpecSoftness;
        public RangeDto ShadowRadius;
        public RangeDto ShadowOffset;
        public RangeDto ShadowSoftness;
        public RangeDto ShadowLightness;
        public EyeColorDto Copy() => new EyeColorDto { IrisRadius = IrisRadius?.Copy(), IrisSoftness = IrisSoftness?.Copy(), IrisDepth = IrisDepth?.Copy(), IrisDetail = IrisDetail?.Copy(),
            IrisDetailDensity = IrisDetailDensity?.Copy(), PupilRadius = PupilRadius?.Copy(), PupilSoftness = PupilSoftness?.Copy(), SpecRadius = SpecRadius?.Copy(), SpecSoftness = SpecSoftness?.Copy(),
            ShadowRadius = ShadowRadius?.Copy(), ShadowOffset = ShadowOffset?.Copy(), ShadowSoftness = ShadowSoftness?.Copy(), ShadowLightness = ShadowLightness?.Copy() };
    }
}
