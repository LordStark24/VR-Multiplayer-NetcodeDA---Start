using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile]
        struct LocalPointsJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Worn;
            [WriteOnly] public NativeArray<Vector3> Local;
            public Matrix4x4 WornToMade;
            public Vector3 Pivot;
            public Quaternion ToAxis;
            public void Execute() { for (int v = 0; v < Worn.Length; v++) Local[v] = ToAxis * (WornToMade.MultiplyPoint3x4(Worn[v]) - Pivot); }
        }
    }
}
