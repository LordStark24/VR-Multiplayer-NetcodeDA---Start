using System;

namespace QFS
{
    public enum PartCategory
    {
        Body = 0,
        Top = 1,
        Bottom = 2,
        TopBottom = 3,
        Hair = 4,
        FacialHair = 5,
        Feet = 6,
        Hands = 7,
        Accessory = 8,
        Eyes = 9
    }

    public enum PartRole
    {
        BodyPart = 0,
        Main = 1,
        Support = 2,
        AccessoryItem = 3
    }

    public enum MorphChannelClass
    {
        Stable = 0,
        LiveExpression = 1,
        Protected = 2,
        FaceCapture = 3
    }

    public enum ClothMorphVariance
    {
        Invariant = 0,
        Variant = 1
    }

    [Serializable]
    public readonly struct BodyId : IEquatable<BodyId>
    {
        public readonly int Value;
        public BodyId(int value) { Value = value; }
        public bool IsValid => Value >= 0;
        public bool Equals(BodyId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is BodyId other && Equals(other);
        public override int GetHashCode() => Value;
        public static bool operator ==(BodyId left, BodyId right) => left.Value == right.Value;
        public static bool operator !=(BodyId left, BodyId right) => left.Value != right.Value;
        public static readonly BodyId Invalid = new BodyId(-1);
        public override string ToString() => "body:" + Value;
    }

    [Serializable]
    public readonly struct PartId : IEquatable<PartId>
    {
        public readonly int Value;
        public PartId(int value) { Value = value; }
        public bool IsValid => Value >= 0;
        public bool Equals(PartId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is PartId other && Equals(other);
        public override int GetHashCode() => Value;
        public static bool operator ==(PartId left, PartId right) => left.Value == right.Value;
        public static bool operator !=(PartId left, PartId right) => left.Value != right.Value;
        public static readonly PartId Invalid = new PartId(-1);
        public override string ToString() => "part:" + Value;
    }

    [Serializable]
    public readonly struct MorphId : IEquatable<MorphId>
    {
        public readonly int Value;
        public MorphId(int value) { Value = value; }
        public bool IsValid => Value >= 0;
        public bool Equals(MorphId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is MorphId other && Equals(other);
        public override int GetHashCode() => Value;
        public static bool operator ==(MorphId left, MorphId right) => left.Value == right.Value;
        public static bool operator !=(MorphId left, MorphId right) => left.Value != right.Value;
        public static readonly MorphId Invalid = new MorphId(-1);
        public override string ToString() => "morph:" + Value;
    }

    [Serializable]
    public readonly struct TexturePageId : IEquatable<TexturePageId>
    {
        public readonly int Value;
        public TexturePageId(int value) { Value = value; }
        public bool IsValid => Value >= 0;
        public bool Equals(TexturePageId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is TexturePageId other && Equals(other);
        public override int GetHashCode() => Value;
        public static bool operator ==(TexturePageId left, TexturePageId right) => left.Value == right.Value;
        public static bool operator !=(TexturePageId left, TexturePageId right) => left.Value != right.Value;
        public static readonly TexturePageId Invalid = new TexturePageId(-1);
        public override string ToString() => "page:" + Value;
    }

    [Serializable]
    public readonly struct MaterialDescriptorId : IEquatable<MaterialDescriptorId>
    {
        public readonly int Value;
        public MaterialDescriptorId(int value) { Value = value; }
        public bool IsValid => Value >= 0;
        public bool Equals(MaterialDescriptorId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is MaterialDescriptorId other && Equals(other);
        public override int GetHashCode() => Value;
        public static bool operator ==(MaterialDescriptorId left, MaterialDescriptorId right) => left.Value == right.Value;
        public static bool operator !=(MaterialDescriptorId left, MaterialDescriptorId right) => left.Value != right.Value;
        public static readonly MaterialDescriptorId Invalid = new MaterialDescriptorId(-1);
        public override string ToString() => "matdesc:" + Value;
    }

    [Serializable]
    public readonly struct PhysicsDefinitionId : IEquatable<PhysicsDefinitionId>
    {
        public readonly int Value;
        public PhysicsDefinitionId(int value) { Value = value; }
        public bool IsValid => Value >= 0;
        public bool Equals(PhysicsDefinitionId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is PhysicsDefinitionId other && Equals(other);
        public override int GetHashCode() => Value;
        public static bool operator ==(PhysicsDefinitionId left, PhysicsDefinitionId right) => left.Value == right.Value;
        public static bool operator !=(PhysicsDefinitionId left, PhysicsDefinitionId right) => left.Value != right.Value;
        public static readonly PhysicsDefinitionId Invalid = new PhysicsDefinitionId(-1);
        public override string ToString() => "physdef:" + Value;
    }

    [Serializable]
    public struct TextureAddress : IEquatable<TextureAddress>
    {
        public int Page;
        public int Slice;
        public TextureAddress(int page, int slice) { Page = page; Slice = slice; }
        public bool IsValid => Page >= 0 && Slice >= 0;
        public bool Equals(TextureAddress other) => Page == other.Page && Slice == other.Slice;
        public override bool Equals(object obj) => obj is TextureAddress other && Equals(other);
        public override int GetHashCode() => unchecked(Page * 397 ^ Slice);
        public static bool operator ==(TextureAddress left, TextureAddress right) => left.Equals(right);
        public static bool operator !=(TextureAddress left, TextureAddress right) => !left.Equals(right);
        public static readonly TextureAddress Invalid = new TextureAddress(-1, -1);
        public override string ToString() => "tex:" + Page + ":" + Slice;
    }
}
