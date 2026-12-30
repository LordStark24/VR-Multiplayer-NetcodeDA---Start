using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile]
        struct CopyPointsJob : IJob
        {
            [ReadOnly] public NativeArray<float3> From;
            [WriteOnly] public NativeArray<float3> To;
            public void Execute() => To.CopyFrom(From);
        }
    }
}
