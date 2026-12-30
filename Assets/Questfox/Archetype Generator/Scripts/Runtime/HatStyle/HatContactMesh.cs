using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal sealed class HatContactMesh : IDisposable
    {
        internal struct Node
        {
            public float3 Min, Max;
            public int End, Start, Count;
        }

        internal struct Triangles
        {
            [ReadOnly] public NativeArray<int3> Faces;
            [ReadOnly] public NativeArray<float3> Points;
        }

        internal readonly struct OrderedTriangles
        {
            internal readonly float3[] Vertices;
            internal readonly int3[] Faces;

            internal OrderedTriangles(float3[] vertices, int3[] faces)
            {
                Vertices = vertices;
                Faces = faces;
            }
        }

        readonly struct FaceBounds
        {
            internal readonly float3 Min, Max;

            internal FaceBounds(float3 a, float3 b, float3 c)
            {
                Min = math.min(a, math.min(b, c));
                Max = math.max(a, math.max(b, c));
            }
        }

        internal struct Surface
        {
            [ReadOnly] public NativeArray<Node> Nodes;
            [ReadOnly] public NativeArray<int3> Faces;
            [ReadOnly] public NativeArray<float3> Points;
            [ReadOnly] public NativeArray<float3x3> AuthoredFaceCoordinates;

            internal Triangles TriangleView => new Triangles { Faces = Faces, Points = Points };

            internal float FirstHit(float3 direction, float minRadius, float maxRadius)
            {
                var parallel = direction == 0f;
                bool hasParallelAxis = math.any(parallel);
                var inv = math.rcp(math.select(direction, 1f, parallel));
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < Nodes.Length;)
                {
                    var node = Nodes[i];
                    var a = node.Min * inv; var b = node.Max * inv;
                    var near = math.min(a, b); var far = math.max(a, b);
                    if (hasParallelAxis)
                    {
                        if (math.any(parallel & ((node.Min > 0f) | (node.Max < 0f)))) { i = node.End; continue; }
                        near = math.select(near, float.NegativeInfinity, parallel);
                        far = math.select(far, float.PositiveInfinity, parallel);
                    }
                    float enter = math.max(minRadius, math.cmax(near));
                    float exit = math.min(math.min(maxRadius, nearest), math.cmin(far));
                    if (enter > exit) { i = node.End; continue; }
                    i++;
                    for (int j = node.Start; j < node.Start + node.Count; j++)
                    {
                        var f = Faces[j];
                        if (HatNativeKernels.ChordCellsJob.Crosses(Points[f.x], Points[f.y], Points[f.z], direction, out float distance)
                            && distance >= minRadius && distance <= maxRadius) nearest = math.min(nearest, distance);
                    }
                }
                return nearest;
            }
        }

        readonly NativeArray<float3> rest;
        readonly bool movable;
        internal Surface Drawn;

        internal sealed class Topology
        {
            internal readonly float3[] Vertices;
            internal readonly int3[] Faces;
            internal readonly Node[] Nodes;

            internal Topology(List<Vector3> points, List<int> indices, Vector3 pivot)
            {
                var nodes = new List<Node>();
                var ordered = OrderTriangles(points, indices, pivot, nodes);
                Vertices = ordered.Vertices;
                Faces = ordered.Faces;
                Nodes = nodes.ToArray();
            }

            internal HatContactMesh CreateWrappingMesh() => new HatContactMesh(this, true, false);
        }

        internal HatContactMesh(List<Vector3> points, List<int> indices, Vector3 pivot, bool movable)
            : this(new Topology(points, indices, pivot), movable, movable) { }

        HatContactMesh(Topology topology, bool movable, bool authoredCoordinates)
        {
            this.movable = movable;
            var vertices = topology.Vertices;
            var faces = topology.Faces;
            rest = new NativeArray<float3>(vertices, Allocator.Persistent);
            Drawn = new Surface { Points = movable ? new NativeArray<float3>(rest, Allocator.Persistent) : rest,
                Nodes = new NativeArray<Node>(topology.Nodes, Allocator.Persistent), Faces = new NativeArray<int3>(faces, Allocator.Persistent),
                AuthoredFaceCoordinates = new NativeArray<float3x3>(authoredCoordinates ? faces.Length : 0, Allocator.Persistent) };
            for (int i = 0; i < Drawn.AuthoredFaceCoordinates.Length; i++)
            {
                var f = faces[i];
                var triangle = new float3x3(vertices[f.x], vertices[f.y], vertices[f.z]);
                if (math.abs(math.determinant(triangle)) > 1e-14f) Drawn.AuthoredFaceCoordinates[i] = math.inverse(triangle);
            }
        }

        internal static OrderedTriangles OrderTriangles(List<Vector3> points, List<int> indices, Vector3 pivot, List<Node> nodes = null)
        {
            var vertices = new float3[points.Count];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = points[i] - pivot;
            var faces = new int3[indices.Count / 3];
            if (faces.Length == 0) return new OrderedTriangles(vertices, faces);

            var order = new int[faces.Length];
            var bounds = new FaceBounds[faces.Length];
            var centres = new float3[faces.Length];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
                var a = vertices[indices[i * 3]];
                var b = vertices[indices[i * 3 + 1]];
                var c = vertices[indices[i * 3 + 2]];
                bounds[i] = new FaceBounds(a, b, c);
                centres[i] = a + b + c;
            }
            var axes = new[]
            {
                Comparer<int>.Create((a, b) => centres[a].x.CompareTo(centres[b].x)),
                Comparer<int>.Create((a, b) => centres[a].y.CompareTo(centres[b].y)),
                Comparer<int>.Create((a, b) => centres[a].z.CompareTo(centres[b].z))
            };
            Split(nodes, order, bounds, axes, 0, order.Length);
            for (int i = 0; i < faces.Length; i++)
            {
                int source = order[i] * 3;
                faces[i] = new int3(indices[source], indices[source + 1], indices[source + 2]);
            }
            return new OrderedTriangles(vertices, faces);
        }

        static void Split(List<Node> nodes, int[] order, FaceBounds[] bounds, Comparer<int>[] axes, int start, int count)
        {
            if (nodes == null && count <= 5) return;
            var lo = new float3(float.PositiveInfinity);
            var hi = -lo;
            for (int i = start; i < start + count; i++)
            {
                var face = bounds[order[i]];
                lo = math.min(lo, face.Min);
                hi = math.max(hi, face.Max);
            }
            int id = nodes?.Count ?? 0;
            nodes?.Add(default);
            if (count > 5)
            {
                var d = hi - lo;
                int axis = d.x > d.y && d.x > d.z ? 0 : d.y > d.z ? 1 : 2;
                Array.Sort(order, start, count, axes[axis]);
                int half = count / 2;
                Split(nodes, order, bounds, axes, start, half);
                Split(nodes, order, bounds, axes, start + half, count - half);
                count = 0;
            }
            if (nodes != null) nodes[id] = new Node { Min = lo, Max = hi, Start = start, Count = count, End = nodes.Count };
        }

        internal JobHandle Place(HatFitMap fit, float4x4 toRig, float3 pivot, bool fitted = true) => RefitAfter(new PlaceCrown { Fit = fit, ToRig = toRig, Pivot = pivot, Fitted = fitted,
            Rest = rest, Points = Drawn.Points }.Schedule());

        JobHandle RefitAfter(JobHandle after) => new Refit { Points = Drawn.Points, Faces = Drawn.Faces, Nodes = Drawn.Nodes }.Schedule(after);

        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct PlaceCrown : IJob
        {
            public bool Fitted;
            public HatFitMap Fit;
            public float4x4 ToRig;
            public float3 Pivot;
            [ReadOnly] public NativeArray<float3> Rest;
            [WriteOnly] public NativeArray<float3> Points;

            public void Execute()
            {
                for (int i = 0; i < Rest.Length; i++)
                {
                    var made = Rest[i] + Pivot;
                    Points[i] = math.transform(ToRig, Fitted ? Fit.Placed(made) : made) - Pivot;
                }
            }
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct Refit : IJob
        {
            [ReadOnly] public NativeArray<int3> Faces;
            [ReadOnly] public NativeArray<float3> Points;
            public NativeArray<Node> Nodes;

            public void Execute()
            {
                for (int i = Nodes.Length - 1; i >= 0; i--)
                {
                    var node = Nodes[i];
                    if (node.Count == 0)
                    {
                        var left = Nodes[i + 1]; var right = Nodes[left.End];
                        node.Min = math.min(left.Min, right.Min); node.Max = math.max(left.Max, right.Max);
                    }
                    else
                    {
                        node.Min = new float3(float.PositiveInfinity); node.Max = -node.Min;
                        for (int t = node.Start; t < node.Start + node.Count; t++)
                        {
                            var f = Faces[t]; var a = Points[f.x]; var b = Points[f.y]; var c = Points[f.z];
                            node.Min = math.min(node.Min, math.min(a, math.min(b, c)));
                            node.Max = math.max(node.Max, math.max(a, math.max(b, c)));
                        }
                    }
                    Nodes[i] = node;
                }
            }
        }

        public void Dispose()
        {
            if (movable) Drawn.Points.Dispose();
            Drawn.AuthoredFaceCoordinates.Dispose();
            Drawn.Nodes.Dispose(); Drawn.Faces.Dispose(); rest.Dispose();
        }
    }
}
