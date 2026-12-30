using UnityEngine;

namespace QFS
{
    internal static partial class CharacterLodBounds
    {
        internal sealed class CacheEntry
        {
            public GeometryArtifact Artifact;
            public ulong Revision;
            public float Scale;
            public Vector3 Min, Max;
        }
    }
}
