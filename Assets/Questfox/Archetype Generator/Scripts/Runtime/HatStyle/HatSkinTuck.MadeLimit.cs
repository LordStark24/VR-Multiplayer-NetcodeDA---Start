using UnityEngine;

namespace QFS
{
    internal static partial class HatSkinTuck
    {
        sealed class MadeLimit
        {
            public float[] Limit, Covered, Foot, FootHeight;
            public Vector3[] Samples, Points;
            public int[] Triangles, TriangleOf, Largest;
            public Vector3 Axis;
            public WrappingMeshes Meshes;
        }
    }
}
