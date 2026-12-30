using System;
using Unity.Collections;
using UnityEngine;

namespace QFS
{
    internal sealed class HatMeridians : IDisposable
    {
        public NativeArray<float> Across, Along, TanRow, Secant;
        public NativeArray<byte> RowLookup;
        // For casting a hat on the whole grid: every cell's direction, no nearest distance, and each row's cell width.
        public NativeArray<Unity.Mathematics.float3> Directions;
        public NativeArray<float> Anywhere, TuckRows;
        public NativeArray<Unity.Mathematics.int2> NoEdges = new NativeArray<Unity.Mathematics.int2>(0, Allocator.Persistent);
        public NativeArray<int> NoFaceEdges = new NativeArray<int>(0, Allocator.Persistent);

        public HatMeridians()
        {
            const int width = DirectionGrid.Width, height = DirectionGrid.Height;
            var directions = DirectionGrid.Directions;
            var across = new float[width]; var along = new float[width]; var tanRow = new float[height]; var secant = new float[height];
            for (int x = 0; x < width; x++)
            {
                var d = directions[height / 2 * width + x];
                float r = Mathf.Sqrt(d.x * d.x + d.z * d.z);
                across[x] = d.x / r; along[x] = d.z / r;
            }
            for (int y = 0; y < height; y++)
            {
                var d = directions[y * width];
                tanRow[y] = d.y / Mathf.Sqrt(d.x * d.x + d.z * d.z);
                secant[y] = 1f / Mathf.Sqrt(d.x * d.x + d.z * d.z);
            }
            var lookup = new byte[65536];
            for (int k = 0; k < lookup.Length; k++)
            {
                float t = BitConverter.Int32BitsToSingle(k << 16);
                if (float.IsNaN(t)) continue;
                int lo = 0, hi = height;
                while (lo < hi) { int m = (lo + hi) >> 1; if (tanRow[m] < t) lo = m + 1; else hi = m; }
                lookup[k] = (byte)lo;
            }
            Across = new NativeArray<float>(across, Allocator.Persistent);
            Along = new NativeArray<float>(along, Allocator.Persistent);
            TanRow = new NativeArray<float>(tanRow, Allocator.Persistent);
            Secant = new NativeArray<float>(secant, Allocator.Persistent);
            RowLookup = new NativeArray<byte>(lookup, Allocator.Persistent);
            Directions = new NativeArray<Vector3>(directions, Allocator.Persistent).Reinterpret<Unity.Mathematics.float3>();
            Anywhere = new NativeArray<float>(directions.Length, Allocator.Persistent);
            TuckRows = new NativeArray<float>(height, Allocator.Persistent);
            for (int y = 0; y < height; y++) TuckRows[y] = 2f * Mathf.PI / width * Mathf.Cos(((y + 0.5f) / height - 0.5f) * Mathf.PI);
        }

        public void Dispose()
        {
            if (Across.IsCreated) Across.Dispose();
            if (Along.IsCreated) Along.Dispose();
            if (TanRow.IsCreated) TanRow.Dispose();
            if (Secant.IsCreated) Secant.Dispose();
            if (RowLookup.IsCreated) RowLookup.Dispose();
            if (Directions.IsCreated) Directions.Dispose();
            if (Anywhere.IsCreated) Anywhere.Dispose();
            if (TuckRows.IsCreated) TuckRows.Dispose();
            if (NoEdges.IsCreated) NoEdges.Dispose();
            if (NoFaceEdges.IsCreated) NoFaceEdges.Dispose();
        }
    }
}
