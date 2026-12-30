using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal partial struct HatChords
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal struct BoundsJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Points;
            [ReadOnly] public NativeArray<int> Triangles, Largest;
            public NativeArray<float3> Worn;
            public NativeArray<float> Bound;
            public HatFitMap Fit;
            public float3 Pivot;

            public void Execute()
            {
                for (int i = 0; i < Points.Length; i++) Worn[i] = Fit.Placed(Points[i]);
                var centre = Fit.Placed(Pivot);
                float most = 0f;
                foreach (int face in Largest)
                {
                    most = math.max(most, SagOf(Fit, Points, Triangles, Worn, face, new float3(1f / 3f), centre));
                    most = math.max(most, SagOf(Fit, Points, Triangles, Worn, face, new float3(.5f, .5f, 0f), centre));
                    most = math.max(most, SagOf(Fit, Points, Triangles, Worn, face, new float3(0f, .5f, .5f), centre));
                    most = math.max(most, SagOf(Fit, Points, Triangles, Worn, face, new float3(.5f, 0f, .5f), centre));
                }
                Bound[0] = SagPadding * most;
            }
        }
    }
}
