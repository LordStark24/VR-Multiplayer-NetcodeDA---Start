using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class TuckSet
        {
            public int[] Weld, Roots, Triangles, TriStart, TriList;
            public int WeldCount;
            public LidTucks.Neighbours Neighbours;
            public Vector3[] Smile;
            public Vector3[][] Smirks;
            public Vector3 Forward;
            public float Reach, Margin, Spacing;
            public TuckFrame[] Frames;
        }
    }
}
