using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal struct RasterJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Points;
            [ReadOnly] public NativeArray<int> Triangles;
            [ReadOnly] public NativeArray<float3> Directions;
            [ReadOnly] public NativeArray<int2> Edges;
            [ReadOnly] public NativeArray<int> FaceEdges;
            [ReadOnly] public NativeArray<float> AtLeast;
            public NativeArray<float> Grid;
            public float3 Center;
            [ReadOnly] public NativeArray<float> Across, Along, TanRow, Secant;
            [ReadOnly] public NativeArray<byte> RowLookup;

            const int Width = DirectionGrid.Width, Height = DirectionGrid.Height;

            public void Execute()
            {
                int count = Points.Length;
                bool slices = Edges.Length > 0 && FaceEdges.Length == Triangles.Length;
                var relative = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var lengths = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var longitudes = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var columns = new NativeArray<int>(slices ? count : 0, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var looseVertex = new NativeArray<bool>(slices ? count : 0, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int v = 0; v < count; v++)
                {
                    float3 p = Points[v] - Center;
                    relative[v] = p; lengths[v] = math.length(p); longitudes[v] = math.atan2(p.x, p.z);
                    if (!slices) continue;
                    int column = (int)math.ceil(longitudes[v] * (Width / (2f * math.PI)) + Width * 0.5f - 0.5f) & (Width - 1);
                    float h = math.abs(p.x) + math.abs(p.z);
                    columns[v] = column;
                    looseVertex[v] = h < 1e-7f || OnMeridian(p, column, h) || OnMeridian(p, (column - 1) & (Width - 1), h);
                }
                var cutLeft = new NativeArray<int>(slices ? Edges.Length : 0, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var cutAt = new NativeArray<int>(slices ? Edges.Length : 0, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var looseEdge = new NativeArray<bool>(slices ? Edges.Length : 0, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var cuts = new NativeArray<byte>(slices ? Edges.Length * (Width / 2) : 0, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                int used = 0;
                for (int i = 0; slices && i < Edges.Length; i++)
                {
                    int a = Edges[i].x, b = Edges[i].y;
                    float3 ra = relative[a], rb = relative[b], e = math.cross(ra, rb);
                    bool rising = e.y >= 0f;
                    int start = columns[rising ? a : b], span = (columns[rising ? b : a] - start) & (Width - 1);
                    cutLeft[i] = start; cutAt[i] = used;
                    bool loose = looseVertex[a] || looseVertex[b] || span >= Width / 2
                        || math.abs(e.y) <= 1e-7f * (math.abs(ra.x * rb.z) + math.abs(ra.z * rb.x));
                    if (!loose)
                    {
                        float kx = -e.x / e.y, kz = -e.z / e.y;
                        for (int j = 0; j < span; j++)
                        {
                            int x = (start + j) & (Width - 1);
                            float t = kx * Across[x] + kz * Along[x];
                            int row = FirstAbove(t);
                            float eps = 8e-7f * (math.abs(kx) + math.abs(kz) + math.abs(t));
                            if ((row > 0 && t - TanRow[row - 1] <= eps) || (row < Height && TanRow[row] - t <= eps)) { loose = true; break; }
                            cuts[used + j] = (byte)row;
                        }
                    }
                    looseEdge[i] = loose;
                    if (!loose) used += span;
                }
                for (int t = 0; t + 2 < Triangles.Length; t += 3)
                {
                    int ia = Triangles[t], ib = Triangles[t + 1], ic = Triangles[t + 2];
                    float3 a = relative[ia], b = relative[ib], c = relative[ic];
                    if (lengths[ia] < 1e-6f || lengths[ib] < 1e-6f || lengths[ic] < 1e-6f) continue;
                    float3 normal = math.cross(b - a, c - a);
                    if (math.lengthsq(normal) < 1e-16f) continue;
                    float volume = math.dot(a, math.cross(b, c));
                    if (volume == 0f) continue;
                    float plane = math.dot(normal, a);
                    if (slices && !looseEdge[FaceEdges[t]] && !looseEdge[FaceEdges[t + 1]] && !looseEdge[FaceEdges[t + 2]])
                        Slice(t, new int3(columns[ia], columns[ib], columns[ic]), a, b, c, normal, volume, plane, cuts, cutLeft, cutAt);
                    else Cone(a, b, c, longitudes[ia], longitudes[ib], longitudes[ic], normal, volume, plane);
                }
                cuts.Dispose();
                looseEdge.Dispose();
                cutAt.Dispose();
                cutLeft.Dispose();
                looseVertex.Dispose();
                columns.Dispose();
                longitudes.Dispose();
                lengths.Dispose();
                relative.Dispose();
            }

            bool OnMeridian(float3 p, int column, float h) => math.abs(p.x * Along[column] - p.z * Across[column]) <= 1e-6f * h;

            void Slice(int t, int3 column, float3 a, float3 b, float3 c, float3 normal, float volume, float plane,
                NativeArray<byte> cuts, NativeArray<int> cutLeft, NativeArray<int> cutAt)
            {
                float eab = math.cross(a, b).y, ebc = math.cross(b, c).y, eca = math.cross(c, a).y;
                float least = math.min(eab, math.min(ebc, eca)), most = math.max(eab, math.max(ebc, eca));
                bool north = volume > 0f ? least >= 0f : most <= 0f, south = volume > 0f ? most <= 0f : least >= 0f;
                int3 order = new int3(0, 1, 2);
                if (column[order.x] > column[order.y]) order.xy = order.yx;
                if (column[order.y] > column[order.z]) order.yz = order.zy;
                if (column[order.x] > column[order.y]) order.xy = order.yx;
                int3 gap = new int3(column[order.y] - column[order.x], column[order.z] - column[order.y], column[order.x] + Width - column[order.z]);
                int large = gap.y > gap.x ? 1 : 0;
                if (gap.z > gap[large]) large = 2;
                int across = FaceEdges[t + (3 - order[large] - order[(large + 1) % 3] + 1) % 3];
                for (int k = 0; k < 3; k++)
                {
                    if (!north && !south && k == large) continue;
                    int edge = FaceEdges[t + (3 - order[k] - order[(k + 1) % 3] + 1) % 3], left = column[order[k]];
                    for (int j = 0; j < gap[k]; j++)
                    {
                        int x = (left + j) & (Width - 1);
                        int p = cuts[cutAt[edge] + ((x - cutLeft[edge]) & (Width - 1))];
                        int q = north ? Height : south ? 0 : cuts[cutAt[across] + ((x - cutLeft[across]) & (Width - 1))];
                        Fill(x, math.min(p, q), math.max(p, q), normal, plane);
                    }
                }
            }

            void Fill(int x, int lo, int hi, float3 normal, float plane)
            {
                float level = normal.x * Across[x] + normal.z * Along[x];
                for (int j = lo; j < hi; j++)
                {
                    float along = level + normal.y * TanRow[j];
                    if (along == 0f) continue;
                    int cell = j * Width + x;
                    float distance = plane * Secant[j] / along;
                    if (!(distance > 0f) || distance < AtLeast[cell] || distance >= Grid[cell]) continue;
                    Grid[cell] = distance;
                }
            }

            void Cone(float3 a, float3 b, float3 c, float longitudeA, float longitudeB, float longitudeC, float3 normal, float volume, float plane)
            {
                const int width = Width, height = Height;
                {
                    float side = volume > 0f ? 1f : -1f;
                    float3 ab = math.cross(a, b) * side, bc = math.cross(b, c) * side, ca = math.cross(c, a) * side;
                    int i0 = 0, i1 = width - 1;
                    bool north = ab.y >= 0f && bc.y >= 0f && ca.y >= 0f, south = !north && ab.y <= 0f && bc.y <= 0f && ca.y <= 0f;
                    if (!north && !south)
                    {
                        float lonA = longitudeA, lonB = lonA + Wrap(longitudeB - lonA), lonC = lonA + Wrap(longitudeC - lonA);
                        float lonMin = math.min(lonA, math.min(lonB, lonC)), lonMax = math.max(lonA, math.max(lonB, lonC));
                        int from = (int)math.floor((lonMin / (2f * math.PI) + 0.5f) * width - 0.5f) - 1;
                        int to = (int)math.ceil((lonMax / (2f * math.PI) + 0.5f) * width - 0.5f) + 1;
                        if (to - from < width && lonMax - lonMin <= 2.8f) { i0 = from; i1 = to; }
                    }
                    for (int i = i0; i <= i1; i++)
                    {
                        int x = i & (width - 1);
                        int lo = 0, hi = height - 1;
                        Bound(ab, x, ref lo, ref hi); Bound(bc, x, ref lo, ref hi); Bound(ca, x, ref lo, ref hi);
                        for (int j = lo; j <= hi; j++)
                        {
                            int cell = j * width + x;
                            float3 direction = Directions[cell];
                            if (math.dot(direction, ab) < 0f || math.dot(direction, bc) < 0f || math.dot(direction, ca) < 0f) continue;
                            float along = math.dot(normal, direction);
                            if (along == 0f) continue;
                            float distance = plane / along;
                            if (!(distance > 0f) || distance < AtLeast[cell] || distance >= Grid[cell]) continue;
                            Grid[cell] = distance;
                        }
                    }
                }
            }

            void Bound(float3 edge, int x, ref int lo, ref int hi)
            {
                float beta = edge.x * Across[x] + edge.z * Along[x];
                if (math.abs(edge.y) <= 1e-4f * (math.abs(edge.x) + math.abs(edge.z))) return;
                int first = FirstAbove(-beta / edge.y);
                if (edge.y > 0f) lo = math.max(lo, first - 1); else hi = math.min(hi, first);
            }

            int FirstAbove(float t)
            {
                const int height = DirectionGrid.Height;
                int row = RowLookup[(int)(math.asuint(t) >> 16)];
                while (row < height && TanRow[row] < t) row++;
                while (row > 0 && TanRow[row - 1] >= t) row--;
                return row;
            }

            static float Wrap(float angle) => angle - 2f * math.PI * math.round(angle / (2f * math.PI));
        }
    }
}
