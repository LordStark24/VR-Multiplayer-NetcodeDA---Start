using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace QFS
{
    internal sealed partial class FaceTriangleIndex
    {
        const int Width = 24;
        readonly Vector3[] points;
        readonly int[] order;
        readonly Node[] nodes;
        readonly int[] columns = new int[Width * Width + 1], cursor = new int[Width * Width];
        int[] trianglesByColumn = Array.Empty<int>();
        Vector2 origin, scale;
        bool flat;
        int used;

        internal FaceTriangleIndex(List<Vector3> triangles)
        {
            points = triangles.ToArray(); order = new int[points.Length / 3];
            nodes = new Node[Math.Max(1, order.Length * 2)];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Build(0, order.Length);
            FillColumns();
        }

        internal bool Matches(List<Vector3> triangles)
        {
            if (points.Length != triangles.Count) return false;
            for (int i = 0; i < points.Length; i++) if (!points[i].Equals(triangles[i])) return false;
            return true;
        }

        internal bool Refit(List<Vector3> triangles)
        {
            if (points.Length != triangles.Count) return false;
            triangles.CopyTo(points);
            for (int i = used - 1; i >= 0; i--)
            {
                var node = nodes[i];
                if (node.Left >= 0)
                {
                    node.Min = Vector3.Min(nodes[node.Left].Min, nodes[node.Right].Min);
                    node.Max = Vector3.Max(nodes[node.Left].Max, nodes[node.Right].Max);
                }
                else
                {
                    node.Min = Vector3.positiveInfinity; node.Max = Vector3.negativeInfinity;
                    for (int j = node.Start; j < node.Start + node.Count; j++) for (int c = 0; c < 3; c++)
                    {
                        var p = points[order[j] * 3 + c]; node.Min = Vector3.Min(node.Min, p); node.Max = Vector3.Max(node.Max, p);
                    }
                }
                nodes[i] = node;
            }
            FillColumns();
            return true;
        }

        internal int Press(Vector3[] pos, Vector3[] delta, float[] weight, float[] rightSide, Vector3 forward, float margin,
            float[] shares, bool[] moving, Vector3[] pressed, out float deepest, out float least)
        {
            using var triangles = new NativeArray<Vector3>(points, Allocator.Temp);
            using var indices = new NativeArray<int>(order, Allocator.Temp);
            using var tree = new NativeArray<Node>(nodes, Allocator.Temp);
            using var starts = new NativeArray<int>(flat ? columns : Array.Empty<int>(), Allocator.Temp);
            using var candidates = new NativeArray<int>(trianglesByColumn, Allocator.Temp);
            using var positions = new NativeArray<Vector3>(pos, Allocator.Temp);
            using var values = new NativeArray<Vector3>(delta, Allocator.Temp);
            using var weights = new NativeArray<float>(weight ?? Array.Empty<float>(), Allocator.Temp);
            using var sides = new NativeArray<float>(rightSide, Allocator.Temp);
            using var share = new NativeArray<float>(delta.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var active = new NativeArray<byte>(delta.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var rest = new NativeArray<Vector3>(pressed == null ? 0 : delta.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var batch = new LensRays { Triangles = triangles, Indices = indices, Tree = tree, Positions = positions, Values = values,
                Starts = starts, Candidates = candidates, Origin = origin, Scale = scale,
                Weights = weights, Sides = sides, Shares = share, Active = active, Rest = rest, Forward = forward, Margin = margin };
            LensRays.Run(ref batch);
            values.CopyTo(delta);
            if (pressed != null)
            {
                rest.CopyTo(pressed); share.CopyTo(shares);
                NativeArray<bool>.Copy(active.Reinterpret<bool>(), moving, moving.Length);
            }
            deepest = batch.Deepest; least = batch.Least; return batch.Hits;
        }

        internal float First(Vector3 from, Vector3 direction, float length)
        {
            Vector3 end = from + direction * length, lo = Vector3.Min(from, end), hi = Vector3.Max(from, end);
            float first = float.MaxValue;
            Span<int> stack = stackalloc int[64]; int count = 1; stack[0] = 0;
            while (count > 0)
            {
                var node = nodes[stack[--count]];
                if (node.Min.x > hi.x || node.Min.y > hi.y || node.Min.z > hi.z || node.Max.x < lo.x || node.Max.y < lo.y || node.Max.z < lo.z) continue;
                if (node.Left >= 0) { stack[count++] = node.Right; stack[count++] = node.Left; continue; }
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    int t = order[i] * 3;
                    Vector3 a = points[t], b = points[t + 1], c = points[t + 2];
                    Vector3 triangleLo = Vector3.Min(a, Vector3.Min(b, c)), triangleHi = Vector3.Max(a, Vector3.Max(b, c));
                    if (triangleLo.x > hi.x || triangleLo.y > hi.y || triangleLo.z > hi.z || triangleHi.x < lo.x || triangleHi.y < lo.y || triangleHi.z < lo.z) continue;
                    if (Hit(from, direction, a, b, c, out float hit) && hit < first) first = hit;
                }
            }
            return first;
        }

        int Build(int start, int count)
        {
            int id = used++;
            var min = Vector3.positiveInfinity; var max = Vector3.negativeInfinity;
            for (int i = start; i < start + count; i++) for (int c = 0; c < 3; c++)
            { var p = points[order[i] * 3 + c]; min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            var node = new Node { Min = min, Max = max, Start = start, Count = count, Left = -1, Right = -1 };
            if (count > 8)
            {
                var extent = max - min; int axis = extent.x >= extent.y && extent.x >= extent.z ? 0 : extent.y >= extent.z ? 1 : 2;
                var keys = new ulong[count];
                for (int i = 0; i < count; i++)
                {
                    int t = order[start + i];
                    float centre = points[t * 3][axis] + points[t * 3 + 1][axis] + points[t * 3 + 2][axis];
                    keys[i] = (ulong)Ordered(centre) << 32 | (uint)t;
                }
                Array.Sort(keys);
                for (int i = 0; i < count; i++) order[start + i] = (int)(uint)keys[i];
                int half = count / 2;
                node.Left = Build(start, half); node.Right = Build(start + half, count - half);
            }
            nodes[id] = node;
            return id;
        }

        void FillColumns()
        {
            var root = nodes[0]; var extent = root.Max - root.Min;
            flat = order.Length > 0 && extent.x > 0f && extent.y > 0f;
            if (!flat) return;
            origin = root.Min; scale = new Vector2(Width / extent.x, Width / extent.y);
            Array.Clear(columns, 0, columns.Length);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int t = 0; t < order.Length; t++)
                {
                    int k = 3 * t; var a = points[k]; var b = points[k + 1]; var c = points[k + 2];
                    var min = Vector3.Min(a, Vector3.Min(b, c)); var max = Vector3.Max(a, Vector3.Max(b, c));
                    int left = Cell(min.x, origin.x, scale.x), right = Cell(max.x, origin.x, scale.x);
                    int low = Cell(min.y, origin.y, scale.y), high = Cell(max.y, origin.y, scale.y);
                    for (int y = low; y <= high; y++) for (int x = left; x <= right; x++)
                    {
                        int cell = y * Width + x;
                        if (pass == 0) columns[cell + 1]++;
                        else trianglesByColumn[cursor[cell]++] = k;
                    }
                }
                if (pass != 0) break;
                for (int i = 1; i < columns.Length; i++) columns[i] += columns[i - 1];
                if (trianglesByColumn.Length < columns[cursor.Length]) trianglesByColumn = new int[columns[cursor.Length]];
                Array.Copy(columns, cursor, cursor.Length);
            }
        }

        static int Cell(float p, float start, float gain) => Mathf.Clamp((int)((p - start) * gain), 0, Width - 1);

        static uint Ordered(float value)
        {
            uint bits = (uint)BitConverter.SingleToInt32Bits(value == 0f ? 0f : value);
            return (bits & 0x80000000u) != 0 ? ~bits : bits | 0x80000000u;
        }

        internal static bool Hit(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0f;
            Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(direction, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-12f) return false;
            float inverse = 1f / det; Vector3 s = origin - a;
            float u = Vector3.Dot(s, p) * inverse;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(direction, q) * inverse;
            if (w < 0f || u + w > 1f) return false;
            distance = Vector3.Dot(e2, q) * inverse;
            return distance >= 0f;
        }
    }
}
