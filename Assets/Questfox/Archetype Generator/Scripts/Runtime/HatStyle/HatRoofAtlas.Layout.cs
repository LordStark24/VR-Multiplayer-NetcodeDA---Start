using System;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class HatRoofAtlas
    {
        struct Layout
        {
            internal float CellSize, HatFloor;
            internal float2 Origin;
            internal int2 Size, First, Last;
            internal int2 Covered => math.max(0, Last - First + 1);

            internal static Layout Measure(ReadOnlySpan<float3> points, ReadOnlySpan<int> indices, ReadOnlySpan<int4> segments, float minimumSpacing)
            {
                var min = new float2(float.PositiveInfinity);
                var max = new float2(float.NegativeInfinity);
                float floor = float.PositiveInfinity, magnitude = 0f;
                foreach (var segment in segments)
                {
                    if (segment.w == 0) continue;
                    for (int f = segment.y; f < segment.y + segment.z; f++)
                    {
                        float3 point = points[segment.x + indices[f]];
                        min = math.min(min, point.xz);
                        max = math.max(max, point.xz);
                        floor = math.min(floor, point.y);
                        magnitude = math.max(magnitude, math.abs(point.y));
                    }
                }
                if (!math.all(math.isfinite(max - min))) return new Layout();

                float spacing = math.max(minimumSpacing, math.cmax(max - min) / MaxInteriorSamples);
                int border = (int)math.ceil(Border / spacing);
                float2 origin = math.floor(min / spacing) * spacing - border * spacing;
                int2 size = (int2)math.ceil((max - origin) / spacing) + border + 1;
                return new Layout
                {
                    CellSize = spacing, Origin = origin, Size = size, HatFloor = floor - magnitude * 3.8146973e-6f,
                    First = math.max(0, (int2)math.ceil((min - origin) / spacing)),
                    Last = math.min(size - 1, (int2)math.floor((max - origin) / spacing))
                };
            }
        }
    }
}
