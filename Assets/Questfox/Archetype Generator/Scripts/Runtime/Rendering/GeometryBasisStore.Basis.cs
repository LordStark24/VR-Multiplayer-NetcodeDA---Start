using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class GeometryBasisStore
    {
        internal sealed class Basis
        {
            internal NativeArray<float3> Positions, Normals;
            internal NativeArray<float4> Tangents;
            internal JobHandle Fence;
            internal int Users;
            internal string Key;
            internal LinkedListNode<Basis> Idle;
            internal long Bytes => (long)Positions.Length * 40;
            internal void Dispose()
            {
                Fence.Complete();
                Positions.Dispose(); Normals.Dispose(); Tangents.Dispose();
            }
        }
    }
}
