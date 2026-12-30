using System;
using UnityEngine;

namespace QFS
{
    internal readonly struct FaceChannel : IEquatable<FaceChannel>
    {
        public readonly SkinnedMeshRenderer Renderer;
        public readonly int Index;
        public readonly string Name;

        public FaceChannel(SkinnedMeshRenderer renderer, int index, string name)
        {
            Renderer = renderer;
            Index = index;
            Name = name;
        }

        public bool Equals(FaceChannel other) => Renderer == other.Renderer && Index == other.Index;
        public override bool Equals(object other) => other is FaceChannel channel && Equals(channel);
        public override int GetHashCode() => HashCode.Combine(UnityObjectId.Of(Renderer), Index);
    }
}
