using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatTuckBoundsJob : IJob
    {
        public HatFitMap Fit;
        public bool Fitted;
        public float4x4 Move;
        public float3 Pivot;
        [ReadOnly] public NativeArray<float3> Samples;
        [ReadOnly] public NativeArray<float> Made;
        public int Width, Height;
        public float3 MadeAxis;
        [WriteOnly] public NativeArray<float> Bounds;

        internal struct Batch
        {
            readonly bool _share;
            bool _ready;
            float4 _cone, _limits;

            internal Batch(bool share) : this() { _share = share; }

            internal bool CopyTo(NativeArray<float> bounds)
            {
                if (!_ready) return false;
                var vectors = bounds.Reinterpret<float4>(sizeof(float));
                vectors[0] = _cone;
                vectors[1] = _limits;
                return true;
            }

            internal JobHandle Calculate(HatTuckBoundsJob job)
            {
                if (!_share) return job.Schedule();
                job.Run();
                var vectors = job.Bounds.Reinterpret<float4>(sizeof(float));
                _cone = vectors[0];
                _limits = vectors[1];
                _ready = true;
                return default;
            }
        }

        public void Execute()
        {
            var worn = new NativeArray<float3>(Samples.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            float3 sum = float3.zero;
            float least = float.PositiveInfinity, most = 0f, drop = 0f;
            for (int i = 0; i < Samples.Length; i++)
            {
                float3 fromPivot = HatTuckTransport.Worn(Fit, Fitted, Move, Samples[i]) - Pivot;
                worn[i] = fromPivot;
                float length = math.length(fromPivot);
                if (length < 1e-4f) continue;
                sum += fromPivot / length;
                least = math.min(least, length); most = math.max(most, length);
                float made = DirectionLookup.Read(Made, DirectionLookup.Find(fromPivot / length, Width, Height));
                if (made < DirectionGrid.Open) drop = math.max(drop, made - length);
            }
            float3 axis = math.normalizesafe(sum, MadeAxis);
            float leastFacing = 1f;
            for (int i = 0; i < Samples.Length; i++)
            {
                if (math.lengthsq(worn[i]) < 1e-8f) continue;
                leastFacing = math.min(leastFacing, math.dot(math.normalize(worn[i]), axis));
            }
            Bounds[0] = axis.x; Bounds[1] = axis.y; Bounds[2] = axis.z; Bounds[3] = math.acos(math.clamp(leastFacing, -1f, 1f));
            Bounds[4] = least; Bounds[5] = most; Bounds[6] = math.acos(math.clamp(math.dot(axis, MadeAxis), -1f, 1f));
            Bounds[7] = drop;
        }
    }
}
