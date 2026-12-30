using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class SnapshotMorph
    {
        public string Name;
        public float Value;
    }

    [Serializable]
    public sealed class SnapshotSelection
    {
        public int Slot;
        public int Category;
        public int Role;
        public string AccessoryType;
        public List<string> OptionIds = new List<string>();
        public int SelectedIndex = -1;
    }

    [Serializable]
    public sealed class SnapshotSkinChannel
    {
        public string Category;
        public Color Color = Color.white;
        public float Metallic;
        public float Smoothness;
        public int UsedTextureIndex;
        public List<Texture> Textures = new List<Texture>();
        public List<string> TextureIds = new List<string>();
        public bool HasPalette;
        public float PaletteWeight = 1f;
    }

    [Serializable]
    public sealed class SnapshotColorOverride
    {
        public string DefinitionId;
        public int Slot = -1;
        public string AnchorRendererName;
        public string MaterialName;
        public int Channel;
        public Color Color = Color.white;
        public float Metallic;
        public float Smoothness;
        public Texture Texture;
        public string TextureId;
        public bool HasTexture;
    }

    [Serializable]
    public sealed class SnapshotEyeState
    {
        public Color IrisColor = Color.white;
        public Color ScleraColor = Color.white;
        public Color PupilColor = Color.black;
        public float IrisRadius;
        public float IrisSoftness;
        public float IrisDepth;
        public float IrisDetail;
        public float IrisDetailDensity;
        public float PupilRadius;
        public float PupilSoftness;
        public float SpecRadius;
        public float SpecSoftness;
        public float ShadowRadius;
        public float ShadowOffset;
        public float ShadowSoftness;
        public float ShadowLightness;

        public SnapshotEyeState Clone() => (SnapshotEyeState)MemberwiseClone();
        internal bool ValueEquals(SnapshotEyeState other) => IrisColor == other.IrisColor && ScleraColor == other.ScleraColor && PupilColor == other.PupilColor
            && IrisRadius == other.IrisRadius && IrisSoftness == other.IrisSoftness && IrisDepth == other.IrisDepth && IrisDetail == other.IrisDetail
            && IrisDetailDensity == other.IrisDetailDensity && PupilRadius == other.PupilRadius && PupilSoftness == other.PupilSoftness
            && SpecRadius == other.SpecRadius && SpecSoftness == other.SpecSoftness && ShadowRadius == other.ShadowRadius && ShadowOffset == other.ShadowOffset
            && ShadowSoftness == other.ShadowSoftness && ShadowLightness == other.ShadowLightness;
    }

    [Serializable]
    public sealed class RecipeSnapshot
    {
        public string BodyDefinitionId;
        public string SourceRecipeName;
        public string SourceRecipeJson;
        public string[] DirectLiveMorphNames = Array.Empty<string>();
        internal AuthoredExpression AuthoredExpression = AuthoredExpression.None;

        public List<SnapshotSelection> Selections = new List<SnapshotSelection>();

        public List<SnapshotMorph> Morphs = new List<SnapshotMorph>();

        public List<SnapshotSkinChannel> SkinChannels = new List<SnapshotSkinChannel>();
        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Skin details of the snapshot.
        /// </summary>
        public SkinDetailSettings SkinDetails;
        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Seed used to sample the snapshot's skin details.
        /// </summary>
        public int? SkinSamplingSeed;
        public List<SnapshotColorOverride> ColorOverrides = new List<SnapshotColorOverride>();

        public SnapshotEyeState Eyes = new SnapshotEyeState();

        public float Height;
        public float HeadSize;
        public float Shoulders;
        public Vector2 ExpressionPoint;
        public float MouthOpen;
        public bool WanderEnabled = true;
        /// <summary>
        /// How the worn hat sits. Default: as the hat was made.
        /// </summary>
        public HatStyle HatStyle;
        /// <summary>
        /// How far down the nose the worn glasses sit: 0 as made, 1 as low as they go on this face.
        /// </summary>
        public float GlassesDown;
        // Set by the character's GeneratorManager at every build (CharacterAssembly.TryReconcile), from its spawner's or
        // spawn request's Hat Fit Enabled and Glasses Style Enabled: true switches that feature off for this character.
        internal bool HatFitOff, GlassesStyleOff;

        public int PhysicsMode;
        public bool ClothingPhysicsEnabled;
        public bool HasSkinColor = true;

        public string UsedSkinTextureGuid;

        internal RecipeSnapshot WithHatStyle(HatStyle style)
        {
            var copy = (RecipeSnapshot)MemberwiseClone();
            copy.HatStyle = style;
            return copy;
        }

        internal RecipeSnapshot WithGlassesDown(float down)
        {
            var copy = (RecipeSnapshot)MemberwiseClone();
            copy.GlassesDown = down;
            return copy;
        }

        public RecipeSnapshot Clone()
        {
            var copy = (RecipeSnapshot)MemberwiseClone();
            copy.DirectLiveMorphNames = (string[])DirectLiveMorphNames.Clone();
            copy.Selections = Selections.ConvertAll(selection => new SnapshotSelection
            {
                Slot = selection.Slot, Category = selection.Category, Role = selection.Role, AccessoryType = selection.AccessoryType,
                SelectedIndex = selection.SelectedIndex, OptionIds = new List<string>(selection.OptionIds)
            });
            copy.Morphs = Morphs.ConvertAll(morph => new SnapshotMorph { Name = morph.Name, Value = morph.Value });
            copy.SkinChannels = SkinChannels.ConvertAll(channel => new SnapshotSkinChannel
            {
                Category = channel.Category, Color = channel.Color, Metallic = channel.Metallic, Smoothness = channel.Smoothness,
                UsedTextureIndex = channel.UsedTextureIndex, HasPalette = channel.HasPalette, PaletteWeight = channel.PaletteWeight,
                Textures = new List<Texture>(channel.Textures), TextureIds = new List<string>(channel.TextureIds)
            });
            copy.ColorOverrides = ColorOverrides.ConvertAll(channel => new SnapshotColorOverride
            {
                DefinitionId = channel.DefinitionId, Slot = channel.Slot, AnchorRendererName = channel.AnchorRendererName,
                MaterialName = channel.MaterialName, Channel = channel.Channel, Color = channel.Color, Metallic = channel.Metallic,
                Smoothness = channel.Smoothness, Texture = channel.Texture, TextureId = channel.TextureId, HasTexture = channel.HasTexture
            });
            copy.Eyes = Eyes.Clone();
            return copy;
        }

        public bool Validate(out string error)
        {
            error = null;
            if (!SkinDetails.Validate(out error)) return false;
            bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
            bool FiniteColor(Color value) => Finite(value.r) && Finite(value.g) && Finite(value.b) && Finite(value.a);
            if (!Finite(Height) || !Finite(HeadSize) || !Finite(Shoulders) || !Finite(ExpressionPoint.x) || !Finite(ExpressionPoint.y) || !Finite(MouthOpen))
                error = BodyDefinitionId + ": nonfinite rig/expression state";
            foreach (var morph in Morphs)
                if (!Finite(morph.Value)) { error = BodyDefinitionId + "/" + morph.Name + ": nonfinite morph weight"; break; }
            foreach (var color in ColorOverrides)
                if (!FiniteColor(color.Color) || !Finite(color.Metallic) || !Finite(color.Smoothness))
                { error = color.DefinitionId + "/channel" + color.Channel + ": nonfinite appearance values"; break; }
            foreach (var color in SkinChannels)
                if (!FiniteColor(color.Color) || !Finite(color.Metallic) || !Finite(color.Smoothness))
                { error = BodyDefinitionId + "/" + color.Category + ": nonfinite skin values"; break; }
            foreach (var value in new[] { Eyes.IrisRadius, Eyes.IrisSoftness, Eyes.IrisDepth, Eyes.IrisDetail, Eyes.IrisDetailDensity,
                Eyes.PupilRadius, Eyes.PupilSoftness, Eyes.SpecRadius, Eyes.SpecSoftness, Eyes.ShadowRadius, Eyes.ShadowOffset, Eyes.ShadowSoftness, Eyes.ShadowLightness })
                if (!Finite(value)) { error = BodyDefinitionId + ": nonfinite eye values"; break; }
            if (!FiniteColor(Eyes.IrisColor) || !FiniteColor(Eyes.ScleraColor) || !FiniteColor(Eyes.PupilColor)) error = BodyDefinitionId + ": nonfinite eye color";
            if (!HatStyle.IsFinite) error = BodyDefinitionId + ": nonfinite hat style";
            if (!Finite(GlassesDown)) error = BodyDefinitionId + ": nonfinite glasses style";
            return error == null;
        }

        public bool TryFindMorph(string name, out float value)
        {
            for (int i = 0; i < Morphs.Count; i++)
            {
                if (string.Equals(Morphs[i].Name, name, StringComparison.Ordinal))
                {
                    value = Morphs[i].Value;
                    return true;
                }
            }
            value = 0f;
            return false;
        }

        public SnapshotSelection FindSelection(int slot)
        {
            for (int i = 0; i < Selections.Count; i++)
                if (Selections[i].Slot == slot)
                    return Selections[i];
            return null;
        }

        public SnapshotSkinChannel FindSkinChannel(string category)
        {
            for (int i = 0; i < SkinChannels.Count; i++)
                if (string.Equals(SkinChannels[i].Category, category, StringComparison.Ordinal))
                    return SkinChannels[i];
            return null;
        }
    }
}
