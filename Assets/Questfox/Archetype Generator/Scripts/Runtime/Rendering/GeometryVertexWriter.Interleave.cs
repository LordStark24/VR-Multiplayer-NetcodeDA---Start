using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class GeometryVertexWriter
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal struct Interleave : IJob
        {
            [ReadOnly] public NativeArray<float3> Positions, Normals;
            [ReadOnly] public NativeArray<float4> Tangents;
            public NativeArray<GeometryVertex> Vertices;

            public void Execute()
            {
                for (int i = 0; i < Vertices.Length; i++)
                    Vertices[i] = new GeometryVertex { Position = Positions[i], Normal = Normals[i], Tangent = Tangents[i] };
            }
        }
    }
}
