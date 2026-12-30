using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile]
        struct FillJob : IJob
        {
            [WriteOnly] public NativeArray<float> Values;
            public float Value;
            public void Execute() { for (int i = 0; i < Values.Length; i++) Values[i] = Value; }
        }
    }
}
