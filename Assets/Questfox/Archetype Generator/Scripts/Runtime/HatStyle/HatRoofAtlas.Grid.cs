using System;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class HatRoofAtlas
    {
        ref struct Grid
        {
            internal ReadOnlySpan<float3> Points;
            internal ReadOnlySpan<int> Indices;
            internal ReadOnlySpan<int4> Segments;
            internal Span<float> Lowest, Skull, Highest;
            internal float HatFloor;
            internal int2 First, Last;
            internal int Stride;
            internal float2 Origin;
            internal int2 Size;
            internal float Spacing;
            internal bool Supported;

            internal bool Build()
            {
                for (int i = 0; i < Lowest.Length; i++) Lowest[i] = float.PositiveInfinity;
                for (int i = 0; i < Skull.Length; i++)
                {
                    Skull[i] = float.NegativeInfinity;
                    Highest[i] = float.NegativeInfinity;
                }
                if (Supported) Raster(false);
                Raster(true);
                float tallest = float.NegativeInfinity;
                for (int z = First.y; z <= Last.y; z++)
                    for (int x = First.x; x <= Last.x; x++)
                    {
                        int i = z * Size.x + x;
                        float y = Lowest[i];
                        if (!math.isfinite(y))
                        {
                            if (!Supported) continue;
                            y = Highest[(z - First.y) * Stride + x - First.x];
                            if (!math.isfinite(y)) continue;
                            Lowest[i] = y;
                        }
                        tallest = math.max(tallest, y);
                    }
                if (!math.isfinite(tallest)) return false;
                float ceiling = tallest + .16f;
                for (int i = 0; i < Lowest.Length; i++) Lowest[i] = math.min(Lowest[i], ceiling);
                Extend();
                return true;
            }

            void Raster(bool hat)
            {
                for (int s = 0; s < Segments.Length; s++)
                {
                    int4 segment = Segments[s];
                    if ((segment.w != 0) != hat) continue;
                    for (int f = segment.y, end = segment.y + segment.z; f + 2 < end; f += 3)
                        Triangle(Points[segment.x + Indices[f]], Points[segment.x + Indices[f + 1]], Points[segment.x + Indices[f + 2]], hat);
                }
            }

            void Triangle(float3 p, float3 q, float3 r, bool hat)
            {
                if (!hat)
                {
                    float high = math.max(p.y, math.max(q.y, r.y));
                    float span = math.max(math.abs(p.y), math.max(math.abs(q.y), math.abs(r.y)));
                    if (high + span * 3.8146973e-6f < HatFloor) return;
                }
                float3 a = q - p, b = r - p;
                float determinant = a.x * b.z - a.z * b.x;
                if (math.abs(determinant) < 1e-18f) return;
                var start = math.max(First, (int2)math.ceil((math.min(p.xz, math.min(q.xz, r.xz)) - Origin) / Spacing));
                var end = math.min(Last, (int2)math.floor((math.max(p.xz, math.max(q.xz, r.xz)) - Origin) / Spacing));
                for (int z = start.y; z <= end.y; z++)
                {
                    float dz = Origin.y + z * Spacing - p.z;
                    int x = start.x;
                    int row = z * Size.x, window = (z - First.y) * Stride - First.x;
                    for (; x + 3 <= end.x; x += 4)
                    {
                        float4 dx = Origin.x + (new float4(0, 1, 2, 3) + x) * Spacing - p.x;
                        float4 u = (dx * b.z - dz * b.x) / determinant;
                        float4 v = (a.x * dz - a.z * dx) / determinant;
                        bool4 inside = (u >= -1e-7f) & (v >= -1e-7f) & (u + v <= 1.0000001f);
                        if (!math.any(inside)) continue;
                        float4 y = p.y + u * a.y + v * b.y;
                        if (!hat)
                            Raise(Skull, window + x, math.select(new float4(float.NegativeInfinity), y, inside));
                        else
                        {
                            if (Supported)
                            {
                                Raise(Highest, window + x, math.select(new float4(float.NegativeInfinity), y, inside));
                                inside &= y >= Four(Skull, window + x) - .003f;
                            }
                            Store(Lowest, row + x, math.min(Four(Lowest, row + x), math.select(new float4(float.PositiveInfinity), y, inside)));
                        }
                    }
                    for (; x <= end.x; x++)
                    {
                        float dx = Origin.x + x * Spacing - p.x;
                        float u = (dx * b.z - dz * b.x) / determinant;
                        float v = (a.x * dz - a.z * dx) / determinant;
                        if (u < -1e-7f || v < -1e-7f || u + v > 1.0000001f) continue;
                        float y = p.y + u * a.y + v * b.y;
                        if (!hat) Skull[window + x] = math.max(Skull[window + x], y);
                        else
                        {
                            if (Supported)
                            {
                                Highest[window + x] = math.max(Highest[window + x], y);
                                if (y < Skull[window + x] - .003f) continue;
                            }
                            Lowest[row + x] = math.min(Lowest[row + x], y);
                        }
                    }
                }
            }

            static float4 Four(Span<float> values, int i) => new float4(values[i], values[i + 1], values[i + 2], values[i + 3]);

            static void Raise(Span<float> values, int i, float4 v) => Store(values, i, math.max(Four(values, i), v));

            static void Store(Span<float> values, int i, float4 v)
            {
                values[i] = v.x; values[i + 1] = v.y; values[i + 2] = v.z; values[i + 3] = v.w;
            }

            void Extend()
            {
                float along = Spacing * ExtensionSlope, diagonal = along * math.sqrt(2f);
                int width = Size.x;
                for (int z = 0; z < Size.y; z++)
                {
                    int row = z * width;
                    if (z > 0) Rise(row, row - width, along, diagonal);
                    for (int i = row + 1; i < row + width; i++) Lowest[i] = math.min(Lowest[i], Lowest[i - 1] + along);
                }
                for (int z = Size.y - 1; z >= 0; z--)
                {
                    int row = z * width;
                    if (z + 1 < Size.y) Rise(row, row + width, along, diagonal);
                    for (int i = row + width - 2; i >= row; i--) Lowest[i] = math.min(Lowest[i], Lowest[i + 1] + along);
                }
            }

            void Rise(int row, int previous, float along, float diagonal)
            {
                int last = Size.x - 1;
                Lowest[row] = math.min(Lowest[row], Lowest[previous] + along);
                if (last == 0) return;
                Lowest[row] = math.min(Lowest[row], Lowest[previous + 1] + diagonal);
                for (int x = 1; x < last; x++)
                    Lowest[row + x] = math.min(math.min(Lowest[row + x], Lowest[previous + x] + along),
                        math.min(Lowest[previous + x - 1] + diagonal, Lowest[previous + x + 1] + diagonal));
                Lowest[row + last] = math.min(math.min(Lowest[row + last], Lowest[previous + last] + along), Lowest[previous + last - 1] + diagonal);
            }

        }
    }
}
