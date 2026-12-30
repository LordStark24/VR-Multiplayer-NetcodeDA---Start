using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static partial class HatGlassesRoom
    {
        sealed class Rim
        {
            readonly float left, right, from, to;
            readonly float[] top;

            public Rim(List<Vector3> glassesMade, GlassesPlacement.Analysis analysis, float down)
            {
                var move = down > 0f ? analysis.Matrix(down) : Matrix4x4.identity;
                var glasses = new Vector3[glassesMade.Count];
                float front = float.NegativeInfinity;
                for (int i = 0; i < glasses.Length; i++) { glasses[i] = move.MultiplyPoint3x4(glassesMade[i]); front = Mathf.Max(front, glasses[i].z); }
                left = float.PositiveInfinity; right = float.NegativeInfinity;
                foreach (var p in glasses) if (p.z >= front - FrontDepth) { left = Mathf.Min(left, p.x); right = Mathf.Max(right, p.x); }
                int strips = Mathf.Max(1, Mathf.CeilToInt((right - left) / Strip));
                top = new float[strips];
                for (int i = 0; i < strips; i++) top[i] = float.NegativeInfinity;
                foreach (var p in glasses)
                    if (p.z >= front - FrontDepth) { int i = Mathf.Clamp((int)((p.x - left) / Strip), 0, strips - 1); top[i] = Mathf.Max(top[i], p.y); }
                from = front - FrontDepth - Behind;
                to = front + Ahead;
            }

            public float Reach(Vector3[] hat, float allowed)
            {
                float worst = 0f;
                foreach (var q in hat)
                {
                    if (q.z < from || q.z > to || q.x < left || q.x > right) continue;
                    int i = Mathf.Clamp((int)((q.x - left) / Strip), 0, top.Length - 1);
                    worst = Mathf.Max(worst, top[i] + Gap - q.y);
                    if (worst > allowed) break;
                }
                return worst;
            }
        }
    }
}
