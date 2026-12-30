using System;
using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class AdaptedShapeStore
    {
        internal sealed class Shape : IDisposable
        {
            public NativeArray<float3> Positions, Normals;
            public NativeArray<float4> Tangents;
            public NativeArray<float> Hold;
            public HatHairReaction.BodySlab Slab;
            public ulong LastUse;

            public long Bytes => Positions.Length * 40L + Hold.Length * 4L;

            public void Dispose()
            {
                Positions.Dispose(); Normals.Dispose(); Tangents.Dispose();
                if (Hold.IsCreated) Hold.Dispose();
            }
        }
    }
}
