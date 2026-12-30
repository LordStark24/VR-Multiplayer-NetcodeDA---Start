using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public enum CharacterPhysicsMode
    {
        Authored = 0,
        Disabled = 1,
        All = 2
    }

    [Serializable]
    public sealed class ResolvedMaterialRecord
    {
        public int DescriptorIndex;
        [NonSerialized] public AppearanceRecord Record = new AppearanceRecord();
        public bool UseUniformRecord;

        public ResolvedMaterialRecord Clone()
        {
            var clone = new ResolvedMaterialRecord { DescriptorIndex = DescriptorIndex, UseUniformRecord = UseUniformRecord };
            clone.Record = CloneRecord(Record);
            return clone;
        }

        private static AppearanceRecord CloneRecord(AppearanceRecord source)
        {
            return new AppearanceRecord
            {
                BaseTint = source.BaseTint,
                RTint = source.RTint,
                GTint = source.GTint,
                BTint = source.BTint,
                ATint = source.ATint,
                BaseMetallic = source.BaseMetallic,
                RMetallic = source.RMetallic,
                GMetallic = source.GMetallic,
                BMetallic = source.BMetallic,
                AMetallic = source.AMetallic,
                BaseSmoothness = source.BaseSmoothness,
                RSmoothness = source.RSmoothness,
                GSmoothness = source.GSmoothness,
                BSmoothness = source.BSmoothness,
                ASmoothness = source.ASmoothness,
                LayerCount = source.LayerCount,
                BaseAddress = source.BaseAddress,
                MaskAddress = source.MaskAddress,
                NormalAddress = source.NormalAddress,
                SkinDetails = source.SkinDetails,
                SkinDetailBodyIndex = source.SkinDetailBodyIndex,
                SkinDetailFace = source.SkinDetailFace,
                SkinDetailBodyUvCode = source.SkinDetailBodyUvCode
            };
        }
    }

    [Serializable]
    public sealed class ResolvedPart
    {
        public int PartIndex;
        public int DefinitionIndex;
        public string DefinitionId;
        public int Category;
        public int Role;
        public int Slot;
        public bool IsHatAdapted;
        public List<ResolvedMaterialRecord> Materials = new List<ResolvedMaterialRecord>();
        public int PhysicsDefinitionIndex = -1;
        public bool CarriesForeignComponents;
        public int RecordChannel;
    }

    [Serializable]
    public sealed class ResolvedMorph
    {
        public int MorphIndex;
        public string Name;
        public float Value;
        public int ChannelClass;
    }

    internal sealed partial class ResolvedCharacter
    {
        public string BodyDefinitionId;
        public int BodyIndex = -1;

        public List<ResolvedPart> Parts = new List<ResolvedPart>();
        public List<int> ActiveCutAnchorIndices = new List<int>();

        public List<ResolvedMorph> Morphs = new List<ResolvedMorph>();

        public SnapshotEyeState Eyes = new SnapshotEyeState();

        public float Height;
        public float HeadSize;
        public float Shoulders;
        public Vector2 ExpressionPoint;
        public float MouthOpen;
        public bool WanderEnabled = true;

        public CharacterPhysicsMode PhysicsMode = CharacterPhysicsMode.Authored;
        public bool ClothingPhysicsEnabled;
        public List<int> PhysicsDefinitionIndices = new List<int>();

        public string CatalogHash;

        public FaceCaptureBuild FaceCapture;

        public bool Captures(int morphIndex) =>
            FaceCapture != null && morphIndex >= 0 && morphIndex < Morphs.Count && Morphs[morphIndex].ChannelClass == (int)MorphChannelClass.FaceCapture;

        // The worn hat and how it sits, already held to that hat's limits. Only the worn hat's parts are moved.
        public string HatDefinitionId;
        public HatStyle HatStyle;
        public HatStyle HatStyleFor(string definitionId) => !HatStyle.IsDefault && definitionId != null && definitionId == HatDefinitionId ? HatStyle : default;
        // The same character wearing the hat another way (shares the part and morph lists; read only).
        internal ResolvedCharacter WithHatStyle(HatStyle style) { var copy = (ResolvedCharacter)MemberwiseClone(); copy.HatStyle = style; return copy; }
        internal ResolvedCharacter CopyForStyle()
        {
            var copy = (ResolvedCharacter)MemberwiseClone();
            copy.MapSource = null; copy.TuckSource = null; copy.HatMapsFromTop = false;
            copy._glassesRoom = null; copy._glassesDown = GlassesChinDown;
            return copy;
        }
        internal bool ShapesHatAs(ResolvedCharacter other) =>
            ReferenceEquals(Parts, other.Parts) && ReferenceEquals(Morphs, other.Morphs) && HatDefinitionId == other.HatDefinitionId
            && HatStyle == other.HatStyle && HatFits == other.HatFits && HairReaction == other.HairReaction && HatBack130 == other.HatBack130
            && MapSource == null && other.MapSource == null && TuckSource == null && other.TuckSource == null && !HatMapsFromTop && !other.HatMapsFromTop;

        // The worn glasses and how far down the nose they sit (0 as made, 1 as low as they go on this face).
        // Only the worn glasses' parts are moved (GlassesPlacement).
        public string GlassesDefinitionId;
        public float GlassesDown
        {
            get { var room = _glassesRoom; return room == null ? _glassesDown : room.Down(); }
            set { _glassesDown = value; _glassesRoom = null; }
        }
        float _glassesDown;
        // The glasses style that was set, for the chin: GlassesDown can be lower than it when a low hat pushes the glasses
        // down the nose (HatGlassesRoom), and that push does not lower the chin.
        public float GlassesChinDown;
        public float GlassesDownFor(string definitionId) => definitionId != null && definitionId == GlassesDefinitionId && GlassesDown != 0f ? GlassesDown : 0f;

        // A styled hat that may push the glasses down the nose (HatGlassesRoom.MayPush): whether it does, and how far, is
        // worked out when GlassesDown is first read, on the character's hat map job when its build has one (HatPrep). The
        // geometry keys hold what that comes from (GlassesPlacement.AppendKey), so they need no answer. Copies of the
        // character (MemberwiseClone) share it, and so read the answer worked out for this character's hat style.
        internal sealed class GlassesRoom
        {
            public ResolvedCharacter Owner;
            public CharacterCatalogSO Catalog;
            volatile bool _done;
            float _down;

            public bool Done => _done;
            public float Down()
            {
                if (_done) return _down;
                // Made on this character's job: wait for it rather than make it a second time.
                if (!HatPrep.OnWorker) HatPrep.Wait(Owner);
                lock (this)
                {
                    if (!_done) { _down = HatGlassesRoom.GlassesDownFor(Owner, Catalog); _done = true; }
                    return _down;
                }
            }
        }
        GlassesRoom _glassesRoom;
        internal GlassesRoom GlassesRoomAsked => _glassesRoom;
        internal void AskGlassesRoom(CharacterCatalogSO catalog) => _glassesRoom = new GlassesRoom { Owner = this, Catalog = catalog };

        // How this character's hair reacts to the worn hat (Off without a hat, or under a hat hair ignores).
        public HatHairReactionMode HairReaction;
        public bool HairReacts => HairReaction != HatHairReactionMode.Off;

        // The worn hat is re-seated on the head as it is turned, tipped, sunk or sized (see HatFit).
        public bool HatFits;

        // Hat fit off and a hat whose mesh has moved since 1.3.0: it is put back where 1.3.0 had it
        // (HatStylePlacement.Back130).
        public bool HatBack130;

        // (CharacterAssembly.DragPreview): while a shape the hat and the hair follow is dragged, the hat's and
        // hair's maps (HatFit, HatHairReaction) are read from this character instead: the same one with those shape keys
        // at the values last built in full. Its geometry has keys of its own. Null: built in full.
        internal ResolvedCharacter MapSource;

        // (CharacterAssembly.HatStylePreview): while the hat style is dragged, the hair of the lower LOD levels
        // is pressed under the top level's hat map instead of its own level's (HatHairReaction.FieldFor). The top level is
        // built exactly as always; the lower levels' hair has keys of its own.
        internal bool HatMapsFromTop;

        // (CharacterAssembly.HatStyleTuckPreview): while the hat style is dragged, the skin is tucked under the hat as it
        // sat in this character (the same one with the hat style last built in full), so the head stays the one on show.
        // Null: tucked under this character's own hat.
        internal ResolvedCharacter TuckSource;

        // A copy with the given shape keys at the other character's values (absent there: absent here).
        internal ResolvedCharacter WithShapesOf(ResolvedCharacter other, HashSet<int> morphIndices)
        {
            var copy = (ResolvedCharacter)MemberwiseClone();
            copy.MapSource = null;
            copy.Morphs = new List<ResolvedMorph>(Morphs.Count);
            foreach (var morph in Morphs) if (!morphIndices.Contains(morph.MorphIndex)) copy.Morphs.Add(morph);
            foreach (var morph in other.Morphs) if (morphIndices.Contains(morph.MorphIndex)) copy.Morphs.Add(morph);
            return copy;
        }

        public bool AppearanceEquals(ResolvedCharacter other)
        {
            if (Parts.Count != other.Parts.Count) return false;
            for (int part = 0; part < Parts.Count; part++)
            {
                var left = Parts[part]; var right = other.Parts[part];
                if (left.PartIndex != right.PartIndex || left.Materials.Count != right.Materials.Count) return false;
                for (int material = 0; material < left.Materials.Count; material++)
                    if (left.Materials[material].DescriptorIndex != right.Materials[material].DescriptorIndex
                        || !left.Materials[material].Record.ValueEquals(right.Materials[material].Record)) return false;
            }
            return true;
        }

        public string RigRestSignature() => BodyIndex + ":" + Height.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            + ":" + HeadSize.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            + ":" + Shoulders.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
            + ":" + (TryFindMorph("BC_Fatness", out var fatness) ? fatness.Value : 0f).ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        public bool TryFindPart(int partIndex, out ResolvedPart part)
        {
            for (int i = 0; i < Parts.Count; i++)
            {
                if (Parts[i].PartIndex == partIndex)
                {
                    part = Parts[i];
                    return true;
                }
            }
            part = null;
            return false;
        }

        public bool TryFindMorph(string name, out ResolvedMorph morph)
        {
            for (int i = 0; i < Morphs.Count; i++)
            {
                if (string.Equals(Morphs[i].Name, name, StringComparison.Ordinal))
                {
                    morph = Morphs[i];
                    return true;
                }
            }
            morph = null;
            return false;
        }

        public float MorphValue(int morphIndex, float fallback = 0f)
        {
            var lookup = _morphLookup;
            if (lookup == null || lookup.List != Morphs || lookup.Count != Morphs.Count) _morphLookup = lookup = new MorphLookup(Morphs);
            int at = (uint)morphIndex < (uint)lookup.At.Length ? lookup.At[morphIndex] : -1;
            return at >= 0 ? Morphs[at].Value : fallback;
        }

        private MorphLookup _morphLookup;

        public string CompositionSignature()
        {
            var order = new List<ResolvedPart>(Parts);
            order.Sort((a, b) => a.PartIndex != b.PartIndex ? a.PartIndex.CompareTo(b.PartIndex) : 0);
            var builder = new System.Text.StringBuilder(256);
            builder.Append(CatalogHash).Append('|').Append(BodyIndex).Append('|').Append((int)PhysicsMode).Append('|').Append(ClothingPhysicsEnabled).Append('|');
            if (FaceCapture != null) builder.Append(FaceCapture.Signature).Append('|');
            if (PhysicsDefinitionIndices.Count > 0)
                builder.Append(Height.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                    .Append(HeadSize.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                    .Append(Shoulders.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|');
            foreach (var morph in Morphs)
                if (morph.ChannelClass != (int)MorphChannelClass.LiveExpression && morph.ChannelClass != (int)MorphChannelClass.FaceCapture)
                    builder.Append(morph.MorphIndex).Append(':').Append(GeometryKey.CanonicalFloat(morph.Value).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            for (int i = 0; i < order.Count; i++)
            {
                builder.Append(order[i].PartIndex).Append(':').Append(order[i].Role).Append(':').Append(order[i].Slot).Append(',');
                foreach (var material in order[i].Materials)
                    builder.Append(material.Record.BaseAddress.Page).Append('/').Append(material.Record.MaskAddress.Page).Append('/').Append(material.Record.NormalAddress.Page).Append(';');
            }
            if (!HatStyle.IsDefault) builder.Append("#hat:").Append(HatDefinitionId).Append(':').Append(HatStyle.ToString());
            if (HairReacts) builder.Append("#hair:").Append(HatDefinitionId).Append(':').Append((int)HairReaction);
            if (HatFits) builder.Append("#fit");
            // What the glasses' place comes from: the style that was set and, under a styled hat that may push them, the
            // hat (its style is above); the place itself may still be worked out on a job (GlassesRoom).
            if (_glassesRoom != null) builder.Append("#glasses:").Append(GlassesDefinitionId).Append(':').Append(GlassesChinDown.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(":room");
            else if (GlassesDown != 0f) builder.Append("#glasses:").Append(GlassesDefinitionId).Append(':').Append(GlassesDown.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            builder.Append("#cuts:");
            for (int i = 0; i < ActiveCutAnchorIndices.Count; i++)
                builder.Append(ActiveCutAnchorIndices[i]).Append(',');
            return builder.ToString();
        }

        public string ColorSignature()
        {
            var builder = new System.Text.StringBuilder(512);
            for (int i = 0; i < Parts.Count; i++)
            {
                var part = Parts[i];
                builder.Append(part.PartIndex).Append(':');
                for (int m = 0; m < part.Materials.Count; m++)
                {
                    var record = part.Materials[m].Record;
                    var texels = new Color[AppearanceRecord.TexelsPerRecord];
                    record.WriteTexels(texels);
                    foreach (var texel in texels)
                        for (int component = 0; component < 4; component++)
                            builder.Append(texel[component].ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
                    builder.Append(';');
                }
            }
            return builder.ToString();
        }
    }
}
