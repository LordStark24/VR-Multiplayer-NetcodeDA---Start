using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class HatRoofAtlas
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct BuildJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Points;
            [ReadOnly] public NativeArray<int> Indices;
            [ReadOnly] public NativeArray<int4> Segments;
            [ReadOnly] public NativeArray<float> Filter;
            public Layout Layout;
            public NativeArray<float> Heights, Floors;
            public NativeArray<bool> Valid;
            public bool Supported;

            public void Execute()
            {
                var covered = Layout.Covered;
                int supportCells = Supported ? covered.x * covered.y : 0;
                using var skull = new NativeArray<float>(supportCells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                using var highest = new NativeArray<float>(supportCells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var heights = Heights.AsSpan();
                var grid = new Grid
                {
                    Points = Points.AsReadOnlySpan(), Indices = Indices.AsReadOnlySpan(), Segments = Segments.AsReadOnlySpan(),
                    Origin = Layout.Origin, Size = Layout.Size, Spacing = Layout.CellSize, Supported = Supported,
                    Lowest = heights, Skull = skull.AsSpan(), Highest = highest.AsSpan(),
                    First = Layout.First, Last = Layout.Last, Stride = covered.x, HatFloor = Layout.HatFloor
                };
                bool valid = grid.Build();
                if (valid)
                {
                    Smooth(heights, Layout.Size);
                    Block(heights, Layout.Size);
                }
                Valid[0] = valid;
            }

            void Block(ReadOnlySpan<float> heights, int2 size)
            {
                int2 blocks = DirectionalMap.BlocksOf(size);
                var floors = Floors.AsSpan();
                for (int i = 0; i < floors.Length; i++) floors[i] = float.PositiveInfinity;
                for (int z = 0; z < size.y; z++)
                    for (int x = 0; x < size.x; x++)
                    {
                        int block = z / DirectionalMap.BlockCells * blocks.x + x / DirectionalMap.BlockCells;
                        floors[block] = math.min(floors[block], heights[z * size.x + x]);
                    }
            }

            void Smooth(Span<float> heights, int2 size)
            {
                using var buffer = new NativeArray<float>(heights.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var rows = buffer.AsSpan();
                var filter = Filter.AsReadOnlySpan();
                int radius = filter.Length / 2;
                for (int z = 0; z < size.y; z++)
                {
                    int row = z * size.x;
                    for (int x = 0; x < size.x; x++)
                    {
                        float sum = 0f;
                        for (int d = -radius; d <= radius; d++) sum += filter[d + radius] * heights[row + math.clamp(x + d, 0, size.x - 1)];
                        rows[row + x] = sum;
                    }
                }
                for (int z = 0; z < size.y; z++)
                    for (int x = 0; x < size.x; x++)
                    {
                        float sum = 0f;
                        for (int d = -radius; d <= radius; d++) sum += rows[math.clamp(z + d, 0, size.y - 1) * size.x + x] * filter[d + radius];
                        heights[z * size.x + x] = sum;
                    }
            }
        }
    }
}
