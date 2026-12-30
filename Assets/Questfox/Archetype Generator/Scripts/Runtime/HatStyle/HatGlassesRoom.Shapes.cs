using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static partial class HatGlassesRoom
    {
        sealed class Shapes
        {
            public List<ResolvedMorph> Morphs;
            public float Set;
            public bool Back;
            public List<Vector3> Glasses, Made;
            public Vector3 Pivot;
            public float Allowed;
            public Vector3[] Placed;
            public Rim Start;
            public readonly Rim[] Rims = new Rim[1 << Steps];
            public bool Touches(int node, GlassesPlacement.Analysis analysis, float down) =>
                (Rims[node] ??= new Rim(Glasses, analysis, down)).Reach(Placed, Allowed) > Allowed;
        }
    }
}
