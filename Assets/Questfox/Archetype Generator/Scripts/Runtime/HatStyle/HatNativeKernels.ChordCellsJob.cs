using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatNativeKernels
    {
        internal static int[] ChordCells(Vector3[] points, int[] triangles, Vector3 pivot, float[] limit)
        {
            using var p = new NativeArray<Vector3>(points, Scratch);
            using var indices = new NativeArray<int>(triangles, Scratch);
            using var directions = new NativeArray<Vector3>(DirectionGrid.Directions, Scratch);
            using var limits = new NativeArray<float>(limit, Scratch);
            using var of = new NativeArray<int>(DirectionGrid.Count, Scratch);
            var job = new ChordCellsJob { Points = p.Reinterpret<float3>(), Triangles = indices, Directions = directions.Reinterpret<float3>(), Limit = limits, Of = of, Pivot = pivot };
            if (HatPrep.OnWorker) HatMapsDirect.Chords(ref job); else job.Run();
            return of.ToArray();
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal struct ChordCellsJob : IJob
        {
            const int Width = DirectionGrid.Width, Height = DirectionGrid.Height, EdgeSamples = 8, Rings = 4;

            [ReadOnly] public NativeArray<float3> Points, Directions;
            [ReadOnly] public NativeArray<int> Triangles;
            [ReadOnly] public NativeArray<float> Limit;
            public NativeArray<int> Of;
            public float3 Pivot;

            public void Execute()
            {
                var nearest = new NativeArray<float>(DirectionGrid.Count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int cell = 0; cell < DirectionGrid.Count; cell++) { nearest[cell] = float.PositiveInfinity; Of[cell] = -1; }
                for (int first = 0; first + 2 < Triangles.Length; first += 3)
                {
                    float3 a = Points[Triangles[first]] - Pivot, b = Points[Triangles[first + 1]] - Pivot, c = Points[Triangles[first + 2]] - Pivot;
                    if (math.lengthsq(math.cross(b - a, c - a)) < 1e-16f) continue;
                    float lowLat = float.PositiveInfinity, highLat = float.NegativeInfinity, lowLon = float.PositiveInfinity, highLon = float.NegativeInfinity;
                    float origin = math.atan2(a.x, a.z);
                    Span(a, b, origin, ref lowLat, ref highLat, ref lowLon, ref highLon);
                    Span(b, c, origin, ref lowLat, ref highLat, ref lowLon, ref highLon);
                    Span(c, a, origin, ref lowLat, ref highLat, ref lowLon, ref highLon);
                    bool around = highLon - lowLon > math.PI;
                    if (Crosses(a, b, c, new float3(0f, 1f, 0f), out _)) { highLat = math.PI / 2f; around = true; }
                    if (Crosses(a, b, c, new float3(0f, -1f, 0f), out _)) { lowLat = -math.PI / 2f; around = true; }
                    int top = math.min(Height - 1, (int)math.floor((highLat / math.PI + .5f) * Height) + 1);
                    int bottom = math.max(0, (int)math.floor((lowLat / math.PI + .5f) * Height) - 1);
                    int left = around ? 0 : (int)math.floor((lowLon / (2f * math.PI) + .5f) * Width) - 1;
                    int right = around ? Width - 1 : (int)math.floor((highLon / (2f * math.PI) + .5f) * Width) + 1;
                    for (int j = bottom; j <= top; j++)
                        for (int i = left; i <= right; i++)
                        {
                            int cell = j * Width + ((i % Width) + Width) % Width;
                            if (!Crosses(a, b, c, Directions[cell], out float distance) || distance >= nearest[cell]) continue;
                            nearest[cell] = distance;
                            Of[cell] = first / 3;
                        }
                }
                Carry();
                nearest.Dispose();
            }

            static void Span(float3 from, float3 to, float origin, ref float lowLat, ref float highLat, ref float lowLon, ref float highLon)
            {
                for (int k = 0; k < EdgeSamples; k++)
                {
                    var d = math.normalize(math.lerp(from, to, k / (float)EdgeSamples));
                    float lat = math.asin(math.clamp(d.y, -1f, 1f));
                    float lon = math.atan2(d.x, d.z) - origin;
                    lon = origin + lon - 2f * math.PI * math.round(lon / (2f * math.PI));
                    lowLat = math.min(lowLat, lat); highLat = math.max(highLat, lat);
                    lowLon = math.min(lowLon, lon); highLon = math.max(highLon, lon);
                }
            }

            internal static bool Crosses(float3 a, float3 b, float3 c, float3 direction, out float distance)
            {
                distance = 0f;
                float3 e1 = b - a, e2 = c - a, p = math.cross(direction, e2);
                float det = math.dot(e1, p);
                if (math.abs(det) < 1e-12f) return false;
                float u = -math.dot(a, p) / det;
                if (u < -1e-5f || u > 1f + 1e-5f) return false;
                var q = math.cross(-a, e1);
                float v = math.dot(direction, q) / det;
                if (v < -1e-5f || u + v > 1f + 1e-5f) return false;
                distance = math.dot(e2, q) / det;
                return distance > 0f;
            }

            void Carry()
            {
                var queue = new NativeArray<int>(DirectionGrid.Count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var ring = new NativeArray<byte>(DirectionGrid.Count, Allocator.Temp);
                int head = 0, tail = 0;
                for (int cell = 0; cell < DirectionGrid.Count; cell++) if (Of[cell] >= 0) queue[tail++] = cell;
                while (head < tail)
                {
                    int cell = queue[head++];
                    if (ring[cell] >= Rings) continue;
                    int i = cell % Width, j = cell / Width;
                    Reach(cell, j * Width + (i + 1) % Width, queue, ring, ref tail);
                    Reach(cell, j * Width + (i + Width - 1) % Width, queue, ring, ref tail);
                    if (j + 1 < Height) Reach(cell, cell + Width, queue, ring, ref tail);
                    if (j > 0) Reach(cell, cell - Width, queue, ring, ref tail);
                }
                queue.Dispose();
                ring.Dispose();
            }

            void Reach(int from, int to, NativeArray<int> queue, NativeArray<byte> ring, ref int tail)
            {
                if (Of[to] >= 0 || Limit[to] >= DirectionGrid.Open) return;
                Of[to] = Of[from];
                ring[to] = (byte)(ring[from] + 1);
                queue[tail++] = to;
            }
        }
    }
}
