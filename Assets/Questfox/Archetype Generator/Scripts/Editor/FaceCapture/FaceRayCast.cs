using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static class FaceRayCast
    {
        internal static float[] FirstHits(Vector3[] vertices, int[] triangles, Vector3[] origins, Vector3[] directions, float maxDistance, bool cullBackFaces)
        {
            using var index = new FaceRayIndex(vertices, triangles);
            return index.FirstHits(origins, directions, maxDistance, cullBackFaces);
        }

        internal static int[] Crossings(Vector3[] vertices, int[] triangles, int[] vertexIds, Vector3[] starts, Vector3[] ends, int[] skipA, int[] skipB, float skipRadius)
        {
            using var index = new FaceRayIndex(vertices, triangles, vertexIds);
            return index.Crossings(starts, ends, skipA, skipB, skipRadius);
        }

        internal static bool Intersect(float3 origin, float3 direction, float3 a, float3 b, float3 c, bool cull, out float distance) =>
            SurfaceTransfer.Intersect(origin, direction, a, b, c, cull, out distance);

        internal static float[] FirstHitsExhaustive(Vector3[] vertices, int[] triangles, Vector3[] origins, Vector3[] directions, float maxDistance, bool cullBackFaces)
        {
            var hits = new float[origins.Length];
            if (origins.Length == 0) return hits;
            using var vertexBuffer = Float3(vertices);
            using var triangleBuffer = new NativeArray<int>(triangles, Allocator.TempJob);
            using var originBuffer = Float3(origins);
            using var directionBuffer = Float3(directions);
            using var result = new NativeArray<float>(origins.Length, Allocator.TempJob);
            new ExhaustiveFirstHitJob
            {
                Vertices = vertexBuffer,
                Triangles = triangleBuffer,
                Origins = originBuffer,
                Directions = directionBuffer,
                MaxDistance = maxDistance,
                Cull = cullBackFaces,
                Result = result
            }.Schedule(origins.Length, 16).Complete();
            result.CopyTo(hits);
            return hits;
        }

        internal static int[] CrossingsExhaustive(Vector3[] vertices, int[] triangles, int[] vertexIds, Vector3[] starts, Vector3[] ends, int[] skipA, int[] skipB, float skipRadius)
        {
            var crossed = new int[starts.Length];
            if (starts.Length == 0) return crossed;
            using var vertexBuffer = Float3(vertices);
            using var triangleBuffer = new NativeArray<int>(triangles, Allocator.TempJob);
            using var idBuffer = new NativeArray<int>(vertexIds, Allocator.TempJob);
            using var startBuffer = Float3(starts);
            using var endBuffer = Float3(ends);
            using var skipABuffer = new NativeArray<int>(skipA, Allocator.TempJob);
            using var skipBBuffer = new NativeArray<int>(skipB, Allocator.TempJob);
            using var result = new NativeArray<int>(starts.Length, Allocator.TempJob);
            new ExhaustiveCrossingJob
            {
                Vertices = vertexBuffer,
                Triangles = triangleBuffer,
                Ids = idBuffer,
                Starts = startBuffer,
                Ends = endBuffer,
                SkipA = skipABuffer,
                SkipB = skipBBuffer,
                SkipRadius = skipRadius,
                Result = result
            }.Schedule(starts.Length, 16).Complete();
            result.CopyTo(crossed);
            return crossed;
        }

        internal static NativeArray<float3> Float3(Vector3[] source)
        {
            var result = new NativeArray<float3>(source.Length, Allocator.TempJob);
            for (int i = 0; i < source.Length; i++) result[i] = source[i];
            return result;
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        private struct ExhaustiveFirstHitJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> Vertices;
            [ReadOnly] public NativeArray<int> Triangles;
            [ReadOnly] public NativeArray<float3> Origins;
            [ReadOnly] public NativeArray<float3> Directions;
            public float MaxDistance;
            public bool Cull;
            public NativeArray<float> Result;

            public void Execute(int index)
            {
                float3 origin = Origins[index];
                float3 direction = math.normalize(Directions[index]);
                float best = float.PositiveInfinity;
                for (int t = 0; t + 2 < Triangles.Length; t += 3)
                {
                    if (SurfaceTransfer.Intersect(origin, direction, Vertices[Triangles[t]], Vertices[Triangles[t + 1]], Vertices[Triangles[t + 2]], Cull, out float distance)
                        && distance <= MaxDistance && distance < best)
                        best = distance;
                }
                Result[index] = best;
            }
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        private struct ExhaustiveCrossingJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> Vertices;
            [ReadOnly] public NativeArray<int> Triangles;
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
                float radius = SkipRadius * SkipRadius;
                for (int t = 0; t + 2 < Triangles.Length; t += 3)
                {
                    int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
                    if (Skips(Ids[a], index) || Skips(Ids[b], index) || Skips(Ids[c], index)) continue;
                    if (radius > 0f && (math.distancesq(Vertices[a], start) < radius || math.distancesq(Vertices[b], start) < radius || math.distancesq(Vertices[c], start) < radius)) continue;
                    if (SurfaceTransfer.Intersect(start, direction, Vertices[a], Vertices[b], Vertices[c], false, out float distance) && distance <= length)
                    {
                        Result[index] = 1;
                        return;
                    }
                }
            }

            private bool Skips(int id, int index) => id == SkipA[index] || id == SkipB[index];
        }
    }
}
