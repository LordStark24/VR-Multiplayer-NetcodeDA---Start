using UnityEngine;

namespace QFS
{
    internal static partial class LidTucks
    {
        internal sealed class Frames
        {
            public Vector3[][] P, D;
            public int[][] Shut;
            public bool[][] Candidate, InShut, Moves;
        }
    }
}
