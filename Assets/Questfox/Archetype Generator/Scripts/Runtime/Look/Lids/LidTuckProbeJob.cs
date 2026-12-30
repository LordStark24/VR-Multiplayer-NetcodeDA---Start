using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct LidTuckProbeJob : IJob
    {
        [ReadOnly] public NativeArray<float3> P, Queries;
        [ReadOnly] public NativeArray<int> Shut;
        public float3 Forward;
        public float Spacing, Reach, Margin;
        public NativeArray<float> Results;

        public void Execute()
        {
            var over = ShutGrid.Build(Shut, Shut.Length, P, Forward, Spacing);
            for (int i = 0; i < Queries.Length; i++)
            {
                float first = over.First(Queries[i], -Forward, Shut, P);
                Results[i] = first <= Reach ? first + Margin : 0f;
            }
        }
    }
}
