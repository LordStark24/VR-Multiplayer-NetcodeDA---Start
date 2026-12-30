using UnityEngine;

namespace QFS
{
    internal sealed partial class FaceTriangleIndex
    {
        struct Node
        {
            internal Vector3 Min, Max;
            internal int Start, Count, Left, Right;
        }
    }
}
