using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal struct ShutGrid
    {
        const int Size = 32;
        NativeArray<int> _start, _list, _edgeOn;
        int _edgeOnCount;
        float3 _x, _y;
        float _minX, _minY, _maxX, _maxY, _cellX, _cellY;

        internal static ShutGrid Build(NativeArray<int> shut, int count, NativeArray<float3> p, float3 forward, float spacing)
        {
            var grid = new ShutGrid();
            float3 ahead = math.normalize(forward);
            grid._x = math.normalize(math.cross(ahead, math.abs(ahead.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f)));
            grid._y = math.cross(ahead, grid._x);
            float widen = 0.002f * spacing;
            int triangles = count / 3;
            var boxes = new NativeArray<float4>(triangles, Allocator.Temp);
            var flat = new NativeArray<bool>(triangles, Allocator.Temp);
            grid._edgeOn = new NativeArray<int>(math.max(triangles, 1), Allocator.Temp);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int t = 0; t < triangles; t++)
            {
                float3 a = p[shut[3 * t]], b = p[shut[3 * t + 1]], c = p[shut[3 * t + 2]];
                float3 normal = math.cross(b - a, c - a);
                if (math.abs(math.dot(normal, ahead)) <= 0.01f * math.length(normal)) { flat[t] = true; grid._edgeOn[grid._edgeOnCount++] = 3 * t; continue; }
                float ax = math.dot(a, grid._x), bx = math.dot(b, grid._x), cx = math.dot(c, grid._x);
                float ay = math.dot(a, grid._y), by = math.dot(b, grid._y), cy = math.dot(c, grid._y);
                var box = new float4(math.min(ax, math.min(bx, cx)) - widen, math.min(ay, math.min(by, cy)) - widen,
                                     math.max(ax, math.max(bx, cx)) + widen, math.max(ay, math.max(by, cy)) + widen);
                boxes[t] = box;
                minX = math.min(minX, box.x); minY = math.min(minY, box.y); maxX = math.max(maxX, box.z); maxY = math.max(maxY, box.w);
            }
            grid._minX = minX; grid._minY = minY; grid._maxX = maxX; grid._maxY = maxY;
            grid._cellX = math.max((maxX - minX) / Size, 1e-9f); grid._cellY = math.max((maxY - minY) / Size, 1e-9f);
            grid._start = new NativeArray<int>(Size * Size + 1, Allocator.Temp);
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    int sum = 0;
                    for (int cell = 0; cell <= Size * Size; cell++) { int n = grid._start[cell]; grid._start[cell] = sum; sum += n; }
                    grid._list = new NativeArray<int>(math.max(sum, 1), Allocator.Temp);
                }
                var fill = pass == 1 ? new NativeArray<int>(grid._start, Allocator.Temp) : default;
                for (int t = 0; t < triangles; t++)
                {
                    if (flat[t]) continue;
                    var box = boxes[t];
                    int x0 = grid.Cell(box.x, grid._minX, grid._cellX), x1 = grid.Cell(box.z, grid._minX, grid._cellX);
                    int y0 = grid.Cell(box.y, grid._minY, grid._cellY), y1 = grid.Cell(box.w, grid._minY, grid._cellY);
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            if (pass == 0) grid._start[y * Size + x]++;
                            else grid._list[fill[y * Size + x]++] = 3 * t;
                        }
                }
            }
            return grid;
        }

        int Cell(float at, float min, float size) => math.clamp((int)((at - min) / size), 0, Size - 1);

        internal float First(float3 point, float3 direction, NativeArray<int> shut, NativeArray<float3> positions)
        {
            float first = float.MaxValue;
            for (int i = 0; i < _edgeOnCount; i++) Try(_edgeOn[i], point, direction, shut, positions, ref first);
            float x = math.dot(point, _x), y = math.dot(point, _y);
            if (x >= _minX && y >= _minY && x <= _maxX && y <= _maxY)
            {
                int cell = Cell(y, _minY, _cellY) * Size + Cell(x, _minX, _cellX);
                for (int i = _start[cell]; i < _start[cell + 1]; i++) Try(_list[i], point, direction, shut, positions, ref first);
            }
            return first;
        }

        static void Try(int k, float3 origin, float3 dir, NativeArray<int> shut, NativeArray<float3> positions, ref float first)
        {
            float3 a = positions[shut[k]], e1 = positions[shut[k + 1]] - a, e2 = positions[shut[k + 2]] - a, p = math.cross(dir, e2);
            float det = math.dot(e1, p);
            if (math.abs(det) < 1e-12f) return;
            float inv = 1f / det;
            float3 s = origin - a;
            float u = math.dot(s, p) * inv;
            if (u < 0f || u > 1f) return;
            float3 q = math.cross(s, e1);
            float w = math.dot(dir, q) * inv;
            if (w < 0f || u + w > 1f) return;
            float t = math.dot(e2, q) * inv;
            if (t >= 0f && t < first) first = t;
        }
    }
}
