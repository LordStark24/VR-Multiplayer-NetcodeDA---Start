using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace QFS
{
    internal static partial class HatNativeKernels
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal struct RimJob : IJob
        {
            [ReadOnly] public NativeArray<Vector3> Points;
            [ReadOnly] public NativeArray<int> Weld;
            public int Welds;
            [ReadOnly] public NativeArray<byte> OnHead;
            [ReadOnly] public NativeArray<int> Indices;
            public NativeArray<float> Output;
            public float Flat;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)] public bool Connect;
            int Root(NativeArray<int> parent, int v)
            {
                while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
                return v;
            }
            public void Execute()
            {
                int faces = Indices.Length / 3;
                var parents = new NativeArray<int>(faces, Allocator.Temp);
                var seed = new NativeArray<byte>(faces, Allocator.Temp);
                var eligible = new NativeArray<byte>(faces, Allocator.Temp);
                var hasSeed = new NativeArray<byte>(faces, Allocator.Temp);
                var owners = new NativeArray<int>(Math.Max(1, Welds), Allocator.Temp);
                for (int w = 0; w < owners.Length; w++) owners[w] = -1;
                for (int f = 0; f < faces; f++)
                {
                    parents[f] = f;
                    int a = Indices[f * 3], b = Indices[f * 3 + 1], c = Indices[f * 3 + 2];
                    seed[f] = (byte)(OnHead[a] != 0 && OnHead[b] != 0 && OnHead[c] != 0 ? 1 : 0);
                    bool steep = false;
                    if (Connect && seed[f] == 0)
                    {
                        var normal = Cross(Points[b] - Points[a], Points[c] - Points[a]); float length = Length(normal);
                        steep = length > 1e-12f && Math.Abs(normal.y) / (double)length < Flat;
                    }
                    eligible[f] = (byte)(seed[f] != 0 || steep ? 1 : 0);
                    if (eligible[f] == 0 || !Connect) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int key = Weld[Indices[f * 3 + k]], owner = owners[key];
                        if (owner >= 0) parents[Root(parents, f)] = Root(parents, owner);
                        else owners[key] = f;
                    }
                }
                for (int f = 0; f < faces; f++) if (seed[f] != 0) hasSeed[Root(parents, f)] = 1;
                for (int f = 0; f < faces; f++)
                {
                    if (eligible[f] == 0 || hasSeed[Root(parents, f)] == 0) continue;
                    Vector3 a = Points[Indices[f * 3]], b = Points[Indices[f * 3 + 1]], c = Points[Indices[f * 3 + 2]];
                    float longest = Mathf.Max(Length(b - a), Mathf.Max(Length(c - b), Length(a - c)));
                    int steps = Mathf.Clamp(Mathf.CeilToInt(longest / .004f), 1, 32);
                    for (int u = 0; u <= steps; u++) for (int w = 0; u + w <= steps; w++)
                    {
                        var point = a + (b - a) * (u / (float)steps) + (c - a) * (w / (float)steps);
                        float angle = (float)Math.Atan2(point.x, point.z);
                        int slice = Mathf.Clamp(Mathf.FloorToInt((float)(((double)angle + Mathf.PI) / (2f * Mathf.PI) * HatRim.Slices)), 0, HatRim.Slices - 1);
                        if (point.y < Output[slice]) Output[slice] = point.y;
                    }
                }
                owners.Dispose(); parents.Dispose(); seed.Dispose(); eligible.Dispose(); hasSeed.Dispose();
            }
        }
    }
}
