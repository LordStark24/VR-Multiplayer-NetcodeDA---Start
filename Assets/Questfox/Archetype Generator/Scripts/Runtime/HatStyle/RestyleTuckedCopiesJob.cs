using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct RestyleTuckedCopiesJob : IJob
    {
        public HatTuckTransport Hat;
        [ReadOnly] public NativeArray<float3> Rest, Direction;
        [ReadOnly] public NativeArray<float> Radius, Extra, Angle, Reaching, Inside;
        [ReadOnly] public NativeArray<int> Copies;
        public int First;
        public float4x4 Matrix, RigToSource;
        public NativeArray<float3> Output;
        public NativeArray<GeometryVertex> Packed;
        public NativeArray<byte> Changes;

        public void Execute()
        {
            Hat.Load();
            for (int c = 0; c < Copies.Length; c++)
            {
                int v = Copies[c], dst = First + c;
                float3 p = Rest[v];
                float r = Radius[v];
                if (r >= 1e-4f) p = Hat.Tucked(p, r, Direction[v], Angle[v], Reaching[v], Inside[v], Extra[v], RigToSource);
                p = math.transform(Matrix, p);
                bool moved = math.any(math.asint(p) != math.asint(Output[dst]));
                Changes[dst] = (byte)(moved ? 1 : 0);
                if (!moved) continue;
                Output[dst] = p;
                var packed = Packed[dst]; packed.Position = p; Packed[dst] = packed;
            }
        }
    }
}
