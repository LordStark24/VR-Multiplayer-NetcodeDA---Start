using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    [Unity.Burst.BurstCompile(FloatMode = Unity.Burst.FloatMode.Strict)]
    internal struct HatRoofGuardJob : Unity.Jobs.IJob
    {
        const float Room = .005f;
        public HatFitMap Fit;
        [ReadOnly] public NativeArray<float3> Made;
        [WriteOnly] public NativeArray<float> Guard;

        public void Execute()
        {
            float guard = 0f;
            for (int i = 0; i < Made.Length; i++)
            {
                float3 rigid = Fit.Pivot + Fit.StepBack(Fit.Placed(Made[i]) - Fit.Pivot - Fit.Raise - Fit.CarryShift);
                guard = math.max(guard, math.distance(rigid, Made[i]));
            }
            Guard[0] = guard + Room;
        }
    }
}
