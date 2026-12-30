using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal struct SurfaceBinding
    {
        public int A;
        public int B;
        public int C;
        public Vector3 Weights;
        public float Distance;

        public Vector3 Blend(Vector3[] dense) => dense[A] * Weights.x + dense[B] * Weights.y + dense[C] * Weights.z;
    }

    internal static class SurfaceTransfer
    {
        public static SurfaceBinding[] Bind(Vector3[] surfaceVertices, int[] surfaceTriangles, Vector3[] queries, bool outward = false)
        {
            using var surface = SurfaceTransferSurface.Build(surfaceVertices, surfaceTriangles);
            return surface.Bind(queries, outward);
        }

        public static SurfaceBinding[] Bind(Vector3[] surfaceVertices, int[] surfaceTriangles, Vector3[] surfaceNormals, Vector3[] queries, bool outward = false)
        {
            using var surface = SurfaceTransferSurface.Build(surfaceVertices, surfaceTriangles, surfaceNormals);
            return surface.Bind(queries, outward);
        }

        public static int[] Triangles(Mesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            var all = new List<int>();
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                if (mesh.GetTopology(submesh) == MeshTopology.Triangles) all.AddRange(mesh.GetTriangles(submesh));
            return all.ToArray();
        }

        internal static bool Intersect(float3 origin, float3 direction, float3 a, float3 b, float3 c, bool cull, out float distance)
        {
            distance = 0f;
            float3 edge1 = b - a, edge2 = c - a;
            float3 p = math.cross(direction, edge2);
            float determinant = math.dot(edge1, p);
            if (cull ? determinant <= 1e-14f : math.abs(determinant) <= 1e-14f)
                return false;
            float inverse = 1f / determinant;
            float3 s = origin - a;
            float u = math.dot(s, p) * inverse;
            if (u < 0f || u > 1f)
                return false;
            float3 q = math.cross(s, edge1);
            float v = math.dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f)
                return false;
            distance = math.dot(edge2, q) * inverse;
            return distance > 0f;
        }

        public static void Dense(SparseMorphFrame frame, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            Array.Clear(positions, 0, positions.Length);
            Array.Clear(normals, 0, normals.Length);
            Array.Clear(tangents, 0, tangents.Length);
            for (int sample = 0; sample < frame.Count; sample++)
            {
                int vertex = frame.Vertices[sample];
                positions[vertex] = frame.DeltaPositions[sample];
                normals[vertex] = frame.DeltaNormals[sample];
                tangents[vertex] = frame.DeltaTangents[sample];
            }
        }
    }

    internal sealed class SurfaceTransferSurface : IDisposable
    {
        private const int MaxLeafTriangles = 8;
        private const float MinimumAreaSquared = 1e-20f;

        private NativeArray<float3> _vertices;
        private NativeArray<float3> _normals;
        private NativeArray<int3> _triangles;
        private NativeArray<int> _order;
        private NativeArray<SurfaceNode> _nodes;
        private bool _disposed;

        public int TriangleCount => _triangles.Length;
        public int NodeCount => _nodes.Length;

        private SurfaceTransferSurface(NativeArray<float3> vertices, NativeArray<float3> normals, NativeArray<int3> triangles, NativeArray<int> order, NativeArray<SurfaceNode> nodes)
        {
            _vertices = vertices;
            _normals = normals;
            _triangles = triangles;
            _order = order;
            _nodes = nodes;
        }

        public static SurfaceTransferSurface Build(Vector3[] vertices, int[] triangles) => Build(vertices, triangles, null);

        public static SurfaceTransferSurface Build(Vector3[] vertices, int[] triangles, Vector3[] normals)
        {
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            if (triangles == null) throw new ArgumentNullException(nameof(triangles));
            if (normals != null && normals.Length != 0 && normals.Length != vertices.Length) throw new ArgumentException("Surface normals must have one entry per vertex", nameof(normals));
            if (triangles.Length % 3 != 0) throw new ArgumentException("Triangle index count must be a multiple of three", nameof(triangles));
            int triangleCount = triangles.Length / 3;
            if (triangleCount == 0 || vertices.Length == 0) throw new InvalidOperationException("Surface transfer requires a non-empty source surface");

            var nativeVertices = new NativeArray<float3>(vertices.Length, Allocator.Persistent);
            var nativeNormals = new NativeArray<float3>(normals != null ? normals.Length : 0, Allocator.Persistent);
            var nativeTriangles = new NativeArray<int3>(triangleCount, Allocator.Persistent);
            var order = new int[triangleCount];
            var centroids = new float3[triangleCount];
            try
            {
                for (int i = 0; i < vertices.Length; i++) nativeVertices[i] = vertices[i];
                if (normals != null)
                    for (int i = 0; i < normals.Length; i++) nativeNormals[i] = normals[i];
                int valid = 0;
                for (int i = 0; i < triangleCount; i++)
                {
                    int a = triangles[i * 3], b = triangles[i * 3 + 1], c = triangles[i * 3 + 2];
                    if (a < 0 || b < 0 || c < 0 || a >= vertices.Length || b >= vertices.Length || c >= vertices.Length)
                        throw new ArgumentException("Triangle " + i + " references a vertex outside the source surface", nameof(triangles));
                    nativeTriangles[i] = new int3(a, b, c);
                    centroids[i] = (nativeVertices[a] + nativeVertices[b] + nativeVertices[c]) / 3f;
                    if (math.lengthsq(math.cross(nativeVertices[b] - nativeVertices[a], nativeVertices[c] - nativeVertices[a])) >= MinimumAreaSquared) valid++;
                    order[i] = i;
                }
                if (valid == 0) throw new InvalidOperationException("Surface transfer requires at least one non-degenerate triangle");

                var nodes = BuildNodes(nativeVertices, nativeTriangles, order, centroids);
                var nativeOrder = new NativeArray<int>(order.Length, Allocator.Persistent);
                try
                {
                    for (int i = 0; i < order.Length; i++) nativeOrder[i] = order[i];
                }
                catch
                {
                    nativeOrder.Dispose();
                    throw;
                }
                var surface = new SurfaceTransferSurface(nativeVertices, nativeNormals, nativeTriangles, nativeOrder, nodes);
                nativeVertices = default;
                nativeNormals = default;
                nativeTriangles = default;
                return surface;
            }
            finally
            {
                if (nativeVertices.IsCreated) nativeVertices.Dispose();
                if (nativeNormals.IsCreated) nativeNormals.Dispose();
                if (nativeTriangles.IsCreated) nativeTriangles.Dispose();
            }
        }

        private static NativeArray<SurfaceNode> BuildNodes(NativeArray<float3> vertices, NativeArray<int3> triangles, int[] order, float3[] centroids)
        {
            var nodes = new List<SurfaceNode>(Math.Max(1, order.Length / MaxLeafTriangles * 2));
            var pending = new List<int3>(64);
            nodes.Add(new SurfaceNode { Parent = -1, Left = -1, Right = -1, Start = 0, Count = order.Length });
            pending.Add(new int3(0, 0, order.Length));
            while (pending.Count > 0)
            {
                int3 item = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                int nodeIndex = item.x, start = item.y, end = item.z;
                int count = end - start;
                ComputeBounds(vertices, triangles, order, start, count, out float3 min, out float3 max);
                var node = nodes[nodeIndex];
                node.Min = min;
                node.Max = max;
                if (count <= MaxLeafTriangles)
                {
                    node.Start = start;
                    node.Count = count;
                    nodes[nodeIndex] = node;
                    continue;
                }
                int axis = LongestAxis(centroids, order, start, count);
                Array.Sort(order, start, count, new CentroidComparer(centroids, axis));
                int middle = start + count / 2;
                int left = nodes.Count;
                nodes.Add(new SurfaceNode { Parent = nodeIndex, Left = -1, Right = -1, Start = start, Count = middle - start });
                nodes.Add(new SurfaceNode { Parent = nodeIndex, Left = -1, Right = -1, Start = middle, Count = end - middle });
                node.Left = left;
                node.Right = left + 1;
                node.Start = start;
                node.Count = 0;
                nodes[nodeIndex] = node;
                pending.Add(new int3(left, start, middle));
                pending.Add(new int3(left + 1, middle, end));
            }
            var result = new NativeArray<SurfaceNode>(nodes.Count, Allocator.Persistent);
            for (int i = 0; i < nodes.Count; i++) result[i] = nodes[i];
            return result;
        }

        private static int LongestAxis(float3[] centroids, int[] order, int start, int count)
        {
            float3 min = new float3(float.MaxValue), max = new float3(float.MinValue);
            for (int i = start; i < start + count; i++)
            {
                float3 c = centroids[order[i]];
                min = math.min(min, c);
                max = math.max(max, c);
            }
            float3 extent = max - min;
            int axis = 0;
            float longest = extent.x;
            if (extent.y > longest) { axis = 1; longest = extent.y; }
            if (extent.z > longest) axis = 2;
            return axis;
        }

        private static float Component(float3 value, int axis) => axis == 0 ? value.x : axis == 1 ? value.y : value.z;

        private readonly struct CentroidComparer : IComparer<int>
        {
            private readonly float3[] _centroids;
            private readonly int _axis;

            public CentroidComparer(float3[] centroids, int axis)
            {
                _centroids = centroids;
                _axis = axis;
            }

            public int Compare(int a, int b)
            {
                float left = Component(_centroids[a], _axis), right = Component(_centroids[b], _axis);
                if (left != right) return left < right ? -1 : 1;
                return a.CompareTo(b);
            }
        }

        private static void ComputeBounds(NativeArray<float3> vertices, NativeArray<int3> triangles, int[] order, int start, int count,
            out float3 min, out float3 max)
        {
            min = new float3(float.MaxValue);
            max = new float3(float.MinValue);
            for (int i = start; i < start + count; i++)
            {
                int3 triangle = triangles[order[i]];
                for (int corner = 0; corner < 3; corner++)
                {
                    float3 vertex = vertices[triangle[corner]];
                    min = math.min(min, vertex);
                    max = math.max(max, vertex);
                }
            }
            if (min.x > max.x)
            {
                min = float3.zero;
                max = float3.zero;
            }
        }

        public void Refit()
        {
            EnsureAlive();
            for (int nodeIndex = _nodes.Length - 1; nodeIndex >= 0; nodeIndex--)
            {
                var node = _nodes[nodeIndex];
                if (node.Left < 0)
                {
                    if (node.Count == 0) continue;
                    ComputeOrderBounds(node.Start, node.Count, out float3 min, out float3 max);
                    node.Min = min;
                    node.Max = max;
                }
                else
                {
                    SurfaceNode left = _nodes[node.Left], right = _nodes[node.Right];
                    node.Min = math.min(left.Min, right.Min);
                    node.Max = math.max(left.Max, right.Max);
                }
                _nodes[nodeIndex] = node;
            }
        }

        private void ComputeOrderBounds(int start, int count, out float3 min, out float3 max)
        {
            min = new float3(float.MaxValue);
            max = new float3(float.MinValue);
            for (int i = start; i < start + count; i++)
            {
                int3 triangle = _triangles[_order[i]];
                for (int corner = 0; corner < 3; corner++)
                {
                    float3 vertex = _vertices[triangle[corner]];
                    min = math.min(min, vertex);
                    max = math.max(max, vertex);
                }
            }
            if (min.x > max.x)
            {
                min = float3.zero;
                max = float3.zero;
            }
        }

        public void UpdateVertices(Vector3[] vertices)
        {
            EnsureAlive();
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            if (vertices.Length != _vertices.Length) throw new ArgumentException("Vertex count does not match the source surface", nameof(vertices));
            for (int i = 0; i < vertices.Length; i++) _vertices[i] = vertices[i];
            Refit();
        }

        public void Query(NativeArray<float3> queries, NativeArray<int> triangles, NativeArray<float3> weights, NativeArray<float> distance, bool outward, int batchSize = 64)
        {
            EnsureAlive();
            if (queries.Length != triangles.Length || queries.Length != weights.Length || queries.Length != distance.Length)
                throw new ArgumentException("Query buffers must have one entry per query");
            if (queries.Length == 0) return;
            var job = new ClosestSurfaceJob
            {
                Vertices = _vertices,
                Normals = _normals,
                HasNormals = _normals.Length != 0,
                Triangles = _triangles,
                Order = _order,
                Nodes = _nodes,
                Queries = queries,
                Triangle = triangles,
                Weights = weights,
                Distance = distance,
                Outward = outward
            }.Schedule(queries.Length, Math.Max(1, batchSize));
            job.Complete();
        }

        public SurfaceBinding[] Bind(Vector3[] queries, bool outward)
        {
            EnsureAlive();
            if (queries == null) throw new ArgumentNullException(nameof(queries));
            if (queries.Length == 0) return Array.Empty<SurfaceBinding>();
            var points = new NativeArray<float3>(queries.Length, Allocator.TempJob);
            var triangles = new NativeArray<int>(queries.Length, Allocator.TempJob);
            var weights = new NativeArray<float3>(queries.Length, Allocator.TempJob);
            var distance = new NativeArray<float>(queries.Length, Allocator.TempJob);
            try
            {
                for (int i = 0; i < queries.Length; i++) points[i] = queries[i];
                Query(points, triangles, weights, distance, outward);
                var bindings = new SurfaceBinding[queries.Length];
                for (int i = 0; i < bindings.Length; i++)
                {
                    if (triangles[i] < 0) throw new InvalidOperationException("Surface transfer target has no valid triangle");
                    int3 triangle = _triangles[triangles[i]];
                    bindings[i] = new SurfaceBinding
                    {
                        A = triangle.x,
                        B = triangle.y,
                        C = triangle.z,
                        Weights = weights[i],
                        Distance = distance[i]
                    };
                }
                return bindings;
            }
            finally
            {
                points.Dispose();
                triangles.Dispose();
                weights.Dispose();
                distance.Dispose();
            }
        }

        public void FirstHits(NativeArray<float3> origins, NativeArray<float3> directions, float maxDistance, bool cullBackFaces,
            NativeArray<float> result, int batchSize = 64)
        {
            EnsureAlive();
            if (origins.Length != directions.Length || origins.Length != result.Length)
                throw new ArgumentException("First-hit buffers must have one entry per ray");
            if (origins.Length == 0) return;
            new FirstHitSurfaceJob
            {
                Vertices = _vertices,
                Triangles = _triangles,
                Order = _order,
                Nodes = _nodes,
                Origins = origins,
                Directions = directions,
                MaxDistance = maxDistance,
                Cull = cullBackFaces,
                Result = result
            }.Schedule(origins.Length, Math.Max(1, batchSize)).Complete();
        }

        public void Crossings(NativeArray<float3> starts, NativeArray<float3> ends, NativeArray<int> vertexIds,
            NativeArray<int> skipA, NativeArray<int> skipB, float skipRadius, NativeArray<int> result, int batchSize = 64)
        {
            EnsureAlive();
            if (starts.Length != ends.Length || starts.Length != skipA.Length || starts.Length != skipB.Length || starts.Length != result.Length)
                throw new ArgumentException("Crossing buffers must have one entry per segment");
            if (vertexIds.Length != _vertices.Length) throw new ArgumentException("Crossing ids must have one entry per vertex");
            if (starts.Length == 0) return;
            new CrossingSurfaceJob
            {
                Vertices = _vertices,
                Triangles = _triangles,
                Order = _order,
                Nodes = _nodes,
                Ids = vertexIds,
                Starts = starts,
                Ends = ends,
                SkipA = skipA,
                SkipB = skipB,
                SkipRadius = skipRadius,
                Result = result
            }.Schedule(starts.Length, Math.Max(1, batchSize)).Complete();
        }

        private void EnsureAlive()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SurfaceTransferSurface));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_vertices.IsCreated) _vertices.Dispose();
            if (_normals.IsCreated) _normals.Dispose();
            if (_triangles.IsCreated) _triangles.Dispose();
            if (_order.IsCreated) _order.Dispose();
            if (_nodes.IsCreated) _nodes.Dispose();
            _vertices = default;
            _normals = default;
            _triangles = default;
            _order = default;
            _nodes = default;
        }
    }

    internal struct SurfaceNode
    {
        public float3 Min;
        public float3 Max;
        public int Parent;
        public int Left;
        public int Right;
        public int Start;
        public int Count;
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct FirstHitSurfaceJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float3> Vertices;
        [ReadOnly] public NativeArray<int3> Triangles;
        [ReadOnly] public NativeArray<int> Order;
        [ReadOnly] public NativeArray<SurfaceNode> Nodes;
        [ReadOnly] public NativeArray<float3> Origins;
        [ReadOnly] public NativeArray<float3> Directions;
        public float MaxDistance;
        public bool Cull;
        public NativeArray<float> Result;

        public void Execute(int index)
        {
            float3 origin = Origins[index];
            float3 direction = math.normalize(Directions[index]);
            if (!math.all(math.isfinite(direction)))
            {
                Result[index] = float.PositiveInfinity;
                return;
            }
            float best = float.PositiveInfinity;
            int current = 0, previous = -1;
            while (current >= 0)
            {
                SurfaceNode node = Nodes[current];
                bool entering = previous == node.Parent;
                if (entering && !RayBox(origin, direction, node.Min, node.Max, best, out _, out _))
                {
                    previous = current;
                    current = node.Parent;
                    continue;
                }
                if (node.Left < 0)
                {
                    int end = node.Start + node.Count;
                    for (int i = node.Start; i < end; i++)
                    {
                        int3 triangle = Triangles[Order[i]];
                        if (SurfaceTransfer.Intersect(origin, direction, Vertices[triangle.x], Vertices[triangle.y], Vertices[triangle.z], Cull, out float distance)
                            && distance <= best)
                            best = distance;
                    }
                    previous = current;
                    current = node.Parent;
                    continue;
                }
                int next = entering ? node.Left : previous == node.Left ? node.Right : node.Parent;
                previous = current;
                current = next;
            }
            Result[index] = math.isfinite(best) && best <= MaxDistance ? best : float.PositiveInfinity;
        }

        internal static bool RayBox(float3 origin, float3 direction, float3 min, float3 max, float maxDistance, out float entry, out float exit)
        {
            entry = 0f;
            exit = maxDistance;
            for (int axis = 0; axis < 3; axis++)
            {
                float start = origin[axis], delta = direction[axis];
                if (math.abs(delta) < 1e-20f)
                {
                    if (start < min[axis] || start > max[axis]) return false;
                    continue;
                }
                float inverse = 1f / delta;
                float first = (min[axis] - start) * inverse, second = (max[axis] - start) * inverse;
                if (first > second) { float swap = first; first = second; second = swap; }
                entry = math.max(entry, first);
                exit = math.min(exit, second);
                if (entry > exit) return false;
            }
            return exit >= 0f;
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct CrossingSurfaceJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float3> Vertices;
        [ReadOnly] public NativeArray<int3> Triangles;
        [ReadOnly] public NativeArray<int> Order;
        [ReadOnly] public NativeArray<SurfaceNode> Nodes;
        [ReadOnly] public NativeArray<int> Ids;
        [ReadOnly] public NativeArray<float3> Starts;
        [ReadOnly] public NativeArray<float3> Ends;
        [ReadOnly] public NativeArray<int> SkipA;
        [ReadOnly] public NativeArray<int> SkipB;
        public float SkipRadius;
        public NativeArray<int> Result;

        public void Execute(int index)
        {
            float3 start = Starts[index];
            float3 segment = Ends[index] - start;
            float length = math.length(segment);
            Result[index] = 0;
            if (length <= 1e-9f) return;
            float3 direction = segment / length;
            if (!math.all(math.isfinite(direction))) return;
            float radius = SkipRadius * SkipRadius;
            int skipA = SkipA[index], skipB = SkipB[index];
            int current = 0, previous = -1;
            while (current >= 0)
            {
                SurfaceNode node = Nodes[current];
                bool entering = previous == node.Parent;
                if (entering && !FirstHitSurfaceJob.RayBox(start, direction, node.Min, node.Max, length, out _, out _))
                {
                    previous = current;
                    current = node.Parent;
                    continue;
                }
                if (node.Left < 0)
                {
                    int end = node.Start + node.Count;
                    for (int i = node.Start; i < end; i++)
                    {
                        int3 triangle = Triangles[Order[i]];
                        int a = triangle.x, b = triangle.y, c = triangle.z;
                        int idA = Ids[a], idB = Ids[b], idC = Ids[c];
                        if (idA == skipA || idA == skipB || idB == skipA || idB == skipB || idC == skipA || idC == skipB) continue;
                        if (radius > 0f && (math.distancesq(Vertices[a], start) < radius || math.distancesq(Vertices[b], start) < radius
                            || math.distancesq(Vertices[c], start) < radius)) continue;
                        if (SurfaceTransfer.Intersect(start, direction, Vertices[a], Vertices[b], Vertices[c], false, out float distance) && distance <= length)
                        {
                            Result[index] = 1;
                            return;
                        }
                    }
                    previous = current;
                    current = node.Parent;
                    continue;
                }
                int next = entering ? node.Left : previous == node.Left ? node.Right : node.Parent;
                previous = current;
                current = next;
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct ClosestSurfaceJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float3> Vertices;
        [ReadOnly] public NativeArray<float3> Normals;
        public bool HasNormals;
        [ReadOnly] public NativeArray<int3> Triangles;
        [ReadOnly] public NativeArray<int> Order;
        [ReadOnly] public NativeArray<SurfaceNode> Nodes;
        [ReadOnly] public NativeArray<float3> Queries;
        public NativeArray<int> Triangle;
        public NativeArray<float3> Weights;
        public NativeArray<float> Distance;
        public bool Outward;

        public void Execute(int index)
        {
            float3 point = Queries[index];
            float best = float.MaxValue;
            int bestTriangle = -1;
            float3 bestWeights = default;
            float bestOutward = float.MaxValue;
            int outwardTriangle = -1;
            float3 outwardWeights = default;
            int current = 0;
            int previous = -1;
            while (current >= 0)
            {
                SurfaceNode node = Nodes[current];
                bool entering = previous == node.Parent;
                float bound = best;
                if (Outward && HasNormals) bound = outwardTriangle >= 0 ? bestOutward : float.MaxValue;
                float tolerance = bound * 1e-6f;
                if (entering && BoxDistanceSquared(point, node.Min, node.Max) > bound + tolerance)
                {
                    previous = current;
                    current = node.Parent;
                    continue;
                }
                if (node.Left < 0)
                {
                    int end = node.Start + node.Count;
                    for (int i = node.Start; i < end; i++)
                    {
                        int id = Order[i];
                        int3 triangle = Triangles[id];
                        float3 a = Vertices[triangle.x], b = Vertices[triangle.y], c = Vertices[triangle.z];
                        if (math.lengthsq(math.cross(b - a, c - a)) < 1e-20f) continue;
                        float3 candidate = Closest(point, a, b, c, out float3 weights);
                        float distance = math.lengthsq(candidate - point);
                        float tie = best * 1e-6f;
                        if (bestTriangle < 0 || distance < best - tie || (distance <= best + tie && id < bestTriangle))
                        {
                            best = distance;
                            bestTriangle = id;
                            bestWeights = weights;
                        }
                        if (Outward && HasNormals && math.dot(Normal(Normals, triangle, weights), point - candidate) > 0f)
                        {
                            float outwardTie = bestOutward * 1e-6f;
                            if (outwardTriangle < 0 || distance < bestOutward - outwardTie || (distance <= bestOutward + outwardTie && id < outwardTriangle))
                            {
                                bestOutward = distance;
                                outwardTriangle = id;
                                outwardWeights = weights;
                            }
                        }
                    }
                    previous = current;
                    current = node.Parent;
                    continue;
                }
                int first = BoxDistanceSquared(point, Nodes[node.Left].Min, Nodes[node.Left].Max)
                            <= BoxDistanceSquared(point, Nodes[node.Right].Min, Nodes[node.Right].Max) ? node.Left : node.Right;
                if (entering)
                {
                    previous = current;
                    current = first;
                    continue;
                }
                int second = first == node.Left ? node.Right : node.Left;
                if (previous == first && BoxDistanceSquared(point, Nodes[second].Min, Nodes[second].Max) <= bound + tolerance)
                {
                    previous = current;
                    current = second;
                    continue;
                }
                previous = current;
                current = node.Parent;
            }
            if (Outward && outwardTriangle >= 0)
            {
                bestTriangle = outwardTriangle;
                bestWeights = outwardWeights;
                best = bestOutward;
            }
            Triangle[index] = bestTriangle;
            Weights[index] = bestWeights;
            Distance[index] = bestTriangle < 0 ? float.MaxValue : math.sqrt(best);
        }

        private static float3 Normal(NativeArray<float3> normals, int3 triangle, float3 weights)
        {
            return normals[triangle.x] * weights.x + normals[triangle.y] * weights.y + normals[triangle.z] * weights.z;
        }

        private static float BoxDistanceSquared(float3 point, float3 min, float3 max)
        {
            float3 offset = math.max(math.max(min - point, point - max), float3.zero);
            return math.dot(offset, offset);
        }

        private static float3 Closest(float3 p, float3 a, float3 b, float3 c, out float3 weights)
        {
            float3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = math.dot(ab, ap), d2 = math.dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { weights = new float3(1f, 0f, 0f); return a; }
            float3 bp = p - b;
            float d3 = math.dot(ab, bp), d4 = math.dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { weights = new float3(0f, 1f, 0f); return b; }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float v = d1 / (d1 - d3);
                weights = new float3(1f - v, v, 0f);
                return a + v * ab;
            }
            float3 cp = p - c;
            float d5 = math.dot(ab, cp), d6 = math.dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { weights = new float3(0f, 0f, 1f); return c; }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float w = d2 / (d2 - d6);
                weights = new float3(1f - w, 0f, w);
                return a + w * ac;
            }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            {
                float w = (d4 - d3) / (d4 - d3 + (d5 - d6));
                weights = new float3(0f, 1f - w, w);
                return b + w * (c - b);
            }
            float denominator = 1f / (va + vb + vc);
            float sv = vb * denominator, sw = vc * denominator;
            weights = new float3(1f - sv - sw, sv, sw);
            return a + ab * sv + ac * sw;
        }
    }
}
