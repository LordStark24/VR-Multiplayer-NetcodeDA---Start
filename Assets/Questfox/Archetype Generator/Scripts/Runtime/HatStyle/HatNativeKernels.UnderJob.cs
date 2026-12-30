using System;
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
        internal struct UnderJob : IJob
        {
            public NativeArray<Vector3> Points;
            [ReadOnly] public NativeArray<int> Indices;
            public NativeArray<float> Output;
            public Matrix4x4 ToMade;
            public Vector3 Pivot;
            public float Flat;
            public void Execute()
            {
                int n = HatOverhead.Cells; float cell = 2f * HatOverhead.Half / n;
                for (int i = 0; i < Points.Length; i++) Points[i] = Place(ToMade, Points[i]) - Pivot;
                for (int t = 0; t + 2 < Indices.Length; t += 3)
                {
                    Vector3 a = Points[Indices[t]], b = Points[Indices[t + 1]], c = Points[Indices[t + 2]];
                    var normal = Cross(b - a, c - a); float length = Length(normal);
                    if (length < 1e-12f || Math.Abs(normal.y) < (double)Flat * length) continue;
                    double area = ((double)b.x - a.x) * ((double)c.z - a.z) - ((double)c.x - a.x) * ((double)b.z - a.z);
                    if (Math.Abs(area) < 1e-12) continue;
                    double slopeX = (((double)b.y - a.y) * ((double)c.z - a.z) - ((double)c.y - a.y) * ((double)b.z - a.z)) / area;
                    double slopeZ = (((double)b.x - a.x) * ((double)c.y - a.y) - ((double)c.x - a.x) * ((double)b.y - a.y)) / area;
                    Vector3 p0 = a, p1 = b, p2 = c;
                    if (p0.z > p1.z) (p0, p1) = (p1, p0);
                    if (p1.z > p2.z) (p1, p2) = (p2, p1);
                    if (p0.z > p1.z) (p0, p1) = (p1, p0);
                    int low = Cut(p0.z, cell, n), middle = Cut(p1.z, cell, n), high = Cut(p2.z, cell, n);
                    double longSlope = ((double)p2.x - p0.x) / ((double)p2.z - p0.z);
                    for (int half = 0; half < 2; half++)
                    {
                        int z = half == 0 ? low : middle, end = half == 0 ? middle : high;
                        if (z >= end) continue;
                        Vector3 from = half == 0 ? p0 : p1, to = half == 0 ? p1 : p2;
                        double shortSlope = ((double)to.x - from.x) / ((double)to.z - from.z);
                        for (; z < end; z++)
                        {
                            double pz = Center(z, cell);
                            double along = p0.x + (pz - p0.z) * longSlope, across = from.x + (pz - from.z) * shortSlope;
                            int x0 = Cut(Math.Min(along, across), cell, n), x1 = Cut(Math.Max(along, across), cell, n);
                            double row = a.y + (pz - a.z) * slopeZ;
                            for (int x = x0; x < x1; x++)
                            {
                                float y = (float)(row + (Center(x, cell) - a.x) * slopeX);
                                int at = z * n + x;
                                if (y < Output[at]) Output[at] = y;
                            }
                        }
                    }
                }
            }

            static double Center(int index, float cell) => (index + 0.5) * cell - HatOverhead.Half;
            static int Cut(double value, float cell, int n) => Math.Max(0, Math.Min(n, (int)Math.Ceiling((value + HatOverhead.Half) / cell - 0.5)));
        }
    }
}
