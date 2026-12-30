using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
    internal struct HatFinishConstantsJob : IJob
    {
        public NativeArray<int> Constants;
        public int Width, Height;
        public float Edge, Reach;

        public void Execute()
        {
            Constants[0] = math.asint(math.PI / Height);
            Constants[1] = math.asint(Edge);
            Constants[2] = math.asint(Reach);
            for (int j = 0; j < Height; j++)
            {
                HatMapFinishJob.RowSteps(j, Width, Height, out float across, out float diagonal);
                int start = HatFinishStencil.FirstRowCost + 2 * j;
                Constants[start] = math.asint(across);
                Constants[start + 1] = math.asint(diagonal);
            }
        }
    }
}
