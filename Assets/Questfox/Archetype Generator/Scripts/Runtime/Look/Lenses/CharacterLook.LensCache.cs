using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class LensCache
        {
            public SkinnedMeshRenderer Renderer;
            public Mesh Mesh;
            public ulong Revision;
            public int Vertices, Influences, Frames;
            public GeometryArtifact Artifact;
            public string Signature;
            public float[] Inputs;
            public readonly List<Vector3> Triangles = new List<Vector3>();
            public bool Filled;
        }
    }
}
