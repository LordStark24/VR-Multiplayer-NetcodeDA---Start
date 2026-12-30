using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace QFS
{
    [BurstCompile]
    internal struct HatGridCopyJob : IJob
    {
        [ReadOnly] public NativeArray<float> From;
        [WriteOnly] public NativeArray<float> To;
        public void Execute() => To.CopyFrom(From);
    }
}
