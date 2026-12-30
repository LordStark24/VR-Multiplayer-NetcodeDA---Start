using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal readonly struct GlassesGeometry
    {
        public readonly SkinnedMeshRenderer Renderer;
        public readonly Mesh Mesh;
        public readonly List<TriangleRange> Ranges;

        public GlassesGeometry(SkinnedMeshRenderer renderer, Mesh mesh, List<TriangleRange> ranges)
        {
            Renderer = renderer;
            Mesh = mesh;
            Ranges = ranges;
        }
    }
}
