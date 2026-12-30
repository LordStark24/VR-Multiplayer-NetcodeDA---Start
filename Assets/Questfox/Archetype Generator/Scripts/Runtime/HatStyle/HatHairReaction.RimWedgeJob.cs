using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct RimWedgeJob : IJob
        {
            [ReadOnly] public NativeArray<Vector3> Points;
            [ReadOnly] public NativeArray<int> Faces, Indices;
            public NativeArray<float> Output;

            public void Execute()
            {
                const int slices = HatRim.Slices;
                float perRadian = slices / (2f * math.PI);
                for (int n = 0; n < Faces.Length; n++)
                {
                    int f = Faces[n] * 3;
                    for (int k = 0; k < 3; k++)
                    {
                        float3 p = Points[Indices[f + k]], q = Points[Indices[f + (k + 1) % 3]];
                        float sp = (math.atan2(p.x, p.z) + math.PI) * perRadian, sq = (math.atan2(q.x, q.z) + math.PI) * perRadian;
                        Keep(sp, p.y);
                        float span = sq - sp;
                        if (span > slices * 0.5f) span -= slices; else if (span < -slices * 0.5f) span += slices;
                        if (math.abs(span) > slices * 0.25f) continue;
                        int from = (int)math.floor(math.min(sp, sp + span)) + 1, to = (int)math.floor(math.max(sp, sp + span));
                        float dx = q.x - p.x, dz = q.z - p.z;
                        for (int m = from; m <= to; m++)
                        {
                            float angle = m / perRadian - math.PI, s = math.sin(angle), c = math.cos(angle);
                            float slope = dx * c - dz * s;
                            if (math.abs(slope) < 1e-12f) continue;
                            float y = p.y + (q.y - p.y) * math.saturate(-(p.x * c - p.z * s) / slope);
                            int right = ((m % slices) + slices) % slices, left = (right + slices - 1) % slices;
                            if (y < Output[right]) Output[right] = y;
                            if (y < Output[left]) Output[left] = y;
                        }
                    }
                }
            }

            void Keep(float slice, float y)
            {
                int s = math.clamp((int)math.floor(slice), 0, HatRim.Slices - 1);
                if (y < Output[s]) Output[s] = y;
            }
        }
    }
}
