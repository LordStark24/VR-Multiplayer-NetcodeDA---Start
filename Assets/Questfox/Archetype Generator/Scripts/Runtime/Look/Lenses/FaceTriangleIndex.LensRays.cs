using System;
using Unity.Burst;
using Unity.Collections;
using UnityEngine;

namespace QFS
{
    internal sealed partial class FaceTriangleIndex
    {
        // See HatPrep.FirstCalls.
        internal static void FirstCalls() { var rays = default(LensRays); LensRays.Run(ref rays, 1); }

        [BurstCompile]
        struct LensRays
        {
            public NativeArray<Vector3> Triangles, Positions, Values, Rest;
            public NativeArray<int> Indices;
            public NativeArray<int> Starts, Candidates;
            public Vector2 Origin, Scale;
            public NativeArray<Node> Tree;
            public NativeArray<float> Weights, Sides, Shares;
            public NativeArray<byte> Active;
            public Vector3 Forward;
            public float Margin, Deepest, Least;
            public int Hits;

            float First(Vector3 from, Vector3 dir, float length)
            {
                var end = from + dir * length; var lo = Vector3.Min(from, end); var hi = Vector3.Max(from, end);
                if (Starts.Length != 0)
                {
                    var root = Tree[0];
                    if (root.Min.x > hi.x || root.Min.y > hi.y || root.Min.z > hi.z || root.Max.x < lo.x || root.Max.y < lo.y || root.Max.z < lo.z) return float.MaxValue;
                    int x = Cell(lo.x, Origin.x, Scale.x), y = Cell(lo.y, Origin.y, Scale.y);
                    if (x == Cell(hi.x, Origin.x, Scale.x) && y == Cell(hi.y, Origin.y, Scale.y))
                    {
                        int cell = y * Width + x; float best = float.MaxValue;
                        for (int i = Starts[cell]; i < Starts[cell + 1]; i++)
                        {
                            int k = Candidates[i]; var a = Triangles[k]; var b = Triangles[k + 1]; var c = Triangles[k + 2];
                            var min = Vector3.Min(a, Vector3.Min(b, c)); var max = Vector3.Max(a, Vector3.Max(b, c));
                            if (min.x > hi.x || min.y > hi.y || min.z > hi.z || max.x < lo.x || max.y < lo.y || max.z < lo.z) continue;
                            if (Hit(from, dir, a, b, c, out float d) && d < best) best = d;
                        }
                        return best;
                    }
                }
                Span<int> stack = stackalloc int[64];
                int count = 1;
                stack[0] = 0;
                float first = float.MaxValue;
                while (count > 0)
                {
                    var node = Tree[stack[--count]];
                    if (node.Min.x > hi.x || node.Min.y > hi.y || node.Min.z > hi.z || node.Max.x < lo.x || node.Max.y < lo.y || node.Max.z < lo.z) continue;
                    if (node.Left >= 0) { stack[count++] = node.Right; stack[count++] = node.Left; continue; }
                    for (int i = node.Start; i < node.Start + node.Count; i++)
                    {
                        int k = Indices[i] * 3; var a = Triangles[k]; var b = Triangles[k + 1]; var c = Triangles[k + 2];
                        var min = Vector3.Min(a, Vector3.Min(b, c)); var max = Vector3.Max(a, Vector3.Max(b, c));
                        if (min.x > hi.x || min.y > hi.y || min.z > hi.z || max.x < lo.x || max.y < lo.y || max.z < lo.z) continue;
                        if (Hit(from, dir, a, b, c, out float d) && d < first) first = d;
                    }
                }
                return first;
            }

            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Run(ref LensRays batch, int dry = 0) { if (dry == 0) batch.PressAll(); }

            void PressAll()
            {
                float left = 1f, right = 1f;
                for (int i = 0; i < Values.Length; i++)
                {
                    float w = Weights.Length == 0 ? 1f : Weights[i]; var delta = Values[i]; var move = delta * w;
                    bool active = !(move.magnitude < 1e-6f || w < 1e-3f);
                    Active[i] = (byte)(active ? 1 : 0); float share = 1f;
                    if (active)
                    {
                        var p = Positions[i]; float back = Mathf.Max(0f, Vector3.Dot(move, Forward)) + Margin;
                        float at = First(p + move - Forward * back, Forward, back + Margin);
                        if (at <= back + Margin)
                        {
                            float need = Margin - (at - back); delta -= Forward * (need / w);
                            Values[i] = delta; Hits++; Deepest = Mathf.Max(Deepest, need);
                        }
                        move = delta * w; float length = move.magnitude;
                        if (length >= 1e-6f && First(p, -Forward, length) > length)
                        {
                            float crossing = First(p, move / length, length);
                            if (crossing <= length) share = Mathf.Clamp01((crossing - Margin) / length);
                        }
                        if (Sides[i] > 0.5f) right = Mathf.Min(right, share); else left = Mathf.Min(left, share);
                    }
                    Shares[i] = share;
                    if (Rest.Length != 0) Rest[i] = delta;
                }
                Least = Mathf.Min(right, left);
                if (Least < 1f) for (int i = 0; i < Values.Length; i++) if (Active[i] != 0) Values[i] *= Sides[i] > 0.5f ? right : left;
            }
        }
    }
}
