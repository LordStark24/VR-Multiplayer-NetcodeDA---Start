using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class TuckFrame
        {
            public bool Wink;
            public Vector3[] Smirk, P;
            public int[] Shut;
            public bool[] Candidate, Moves, InShut;
            Vector3 min, max;

            public void BoundQueries(Vector3 forward, float reach)
            {
                min = Vector3.positiveInfinity; max = Vector3.negativeInfinity;
                foreach (int i in Shut) { min = Vector3.Min(min, P[i]); max = Vector3.Max(max, P[i]); }
                var length = forward * reach;
                var slack = (Vector3.Max(-min, max) + Vector3.one) * 0.00001f;
                min += Vector3.Min(Vector3.zero, length) - slack;
                max += Vector3.Max(Vector3.zero, length) + slack;
            }

            public bool CanReach(Vector3 p) => p.x >= min.x && p.x <= max.x && p.y >= min.y && p.y <= max.y && p.z >= min.z && p.z <= max.z;
        }
    }
}
