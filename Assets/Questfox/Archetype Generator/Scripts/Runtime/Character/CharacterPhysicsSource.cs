using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterPhysicsSource
    {
        internal int PartIndex;
        internal int LevelIndex;
        internal string LevelKey;
        internal int VariantIndex;
        internal string GeometrySignature;
        internal Mesh SourceMesh;
        internal SkinnedMeshRenderer Renderer;
        internal Func<IDisposable> AcquireGeometry;
        internal Mesh RestMesh;
    }

    internal readonly struct CharacterPhysicsRenderer
    {
        internal readonly int PartIndex;
        internal readonly int LevelIndex;
        internal readonly SkinnedMeshRenderer Renderer;
        internal CharacterPhysicsRenderer(int part, int level, SkinnedMeshRenderer renderer) { PartIndex = part; LevelIndex = level; Renderer = renderer; }
    }

    [Serializable]
    internal sealed class CharacterClothDistanceOverride
    {
        public string ClothIdentity;
        public bool Enabled;
        public float Length;
        public float FadeRatio;
    }

    internal interface ICharacterClothLease
    {
        IEnumerable<CharacterPhysicsRenderer> OwnedBindings { get; }
        void CaptureDistanceOverrides(List<CharacterClothDistanceOverride> destination);
        void ResetDistanceOverrides();
        void PauseUndrawnCloth();
        bool HoldForHandover(SkinnedMeshRenderer renderer, GameObject root);
        bool AwaitsHandover(int partIndex);
        bool HideForRest(SkinnedMeshRenderer renderer, GameObject root);
    }
}
