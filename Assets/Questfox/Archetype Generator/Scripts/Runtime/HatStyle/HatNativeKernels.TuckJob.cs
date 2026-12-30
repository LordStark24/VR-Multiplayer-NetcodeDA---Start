using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatNativeKernels
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal struct TuckJob : IJob
        {
            public NativeArray<float> Grid, Scratch;
            [ReadOnly] public NativeArray<float> Across;
            public float CellAngle, CellAngleSquared;

            static double Factor(float step) => 1.0 + (double)HatSkinTuck.EdgeSlope * step;

            static float Carried(float neighbour, double factor, float value)
            {
                float carried = (float)(neighbour * factor);
                return carried < value ? carried : value;
            }

            static float4 West(float4 row, float previous) => new float4(previous, row.x, row.y, row.z);
            static float4 East(float4 row, float next) => new float4(row.y, row.z, row.w, next);

            void Dilate(NativeArray<float4> grid, NativeArray<float4> rows)
            {
                const int count = DirectionGrid.Width / 4;
                for (int y = 0; y < DirectionGrid.Height; y++)
                    for (int i = 0, first = y * count; i < count; i++)
                    {
                        var value = grid[first + i];
                        rows[first + i] = math.min(value, math.min(West(value, grid[first + (i + count - 1) % count].w), East(value, grid[first + (i + 1) % count].x)));
                    }
                for (int y = 0; y < DirectionGrid.Height; y++)
                {
                    int centre = y * count, top = math.max(0, y - 1) * count, bottom = math.min(DirectionGrid.Height - 1, y + 1) * count;
                    for (int i = 0; i < count; i++)
                    {
                        var value = grid[centre + i];
                        var low = math.min(DirectionGrid.Open, math.min(rows[centre + i], math.min(rows[top + i], rows[bottom + i])));
                        grid[centre + i] = math.select(low, value, value < DirectionGrid.Open);
                    }
                }
            }

            static float2 Range(NativeArray<float4> grid, int row)
            {
                const int count = DirectionGrid.Width / 4;
                int at = row * count; var low = grid[at]; var high = low;
                for (int i = 1; i < count; i++) { var v = grid[at + i]; low = math.min(low, v); high = math.max(high, v); }
                return new float2(math.cmin(low), math.cmax(high));
            }

            void Sweep(NativeArray<float4> grid, NativeArray<float2> range, int row, int direction, double upward)
            {
                const int width = DirectionGrid.Width, count = width / 4;
                int from = row - direction;
                bool adjacent = (uint)from < DirectionGrid.Height;
                var span = range[row];
                if (span.x >= 0f && span.x == span.y && (!adjacent || range[from].x >= span.x)) return;
                double across = Factor(Across[row]);
                int first = row * width;
                Grid[first] = Carried(Grid[first + (direction > 0 ? width - 1 : 1)], across, Grid[first]);
                if (adjacent)
                {
                    double diagonal = Factor(Mathf.Sqrt((float)((double)Across[row] * Across[row] + CellAngleSquared)));
                    int source = from * count, target = row * count;
                    for (int i = 0; i < count; i++)
                    {
                        var mid = grid[source + i];
                        var side = math.min(West(mid, grid[source + (i + count - 1) % count].w), East(mid, grid[source + (i + 1) % count].x));
                        grid[target + i] = math.min(grid[target + i], math.min((float4)((double4)mid * upward), (float4)((double4)side * diagonal)));
                    }
                }
                float last = Grid[first];
                if (direction > 0)
                    for (int i = 1; i < width; i++) { last = Carried(last, across, Grid[first + i]); Grid[first + i] = last; }
                else
                    for (int i = width - 1; i > 0; i--) { last = Carried(last, across, Grid[first + i]); Grid[first + i] = last; }
                Grid[first] = Carried(last, across, Grid[first]);
                range[row] = Range(grid, row);
            }

            public void Execute()
            {
                var grid = Grid.Reinterpret<float4>(sizeof(float)); var rows = Scratch.Reinterpret<float4>(sizeof(float));
                for (int ring = 0; ring < HatSkinTuck.EdgeCells; ring++) Dilate(grid, rows);
                var range = new NativeArray<float2>(DirectionGrid.Height, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int row = 0; row < range.Length; row++) range[row] = Range(grid, row);
                double upward = Factor(CellAngle);
                for (int sweep = 0; sweep < 2; sweep++)
                {
                    for (int row = 0; row < range.Length; row++) Sweep(grid, range, row, 1, upward);
                    for (int row = range.Length - 1; row >= 0; row--) Sweep(grid, range, row, -1, upward);
                }
                range.Dispose();
            }
        }
    }
}
