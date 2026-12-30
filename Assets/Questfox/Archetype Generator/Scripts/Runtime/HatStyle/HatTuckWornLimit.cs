using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    // (HatSkinTuck): where the worn hat's cloth does not lie on a skin point's own line (ears, temples, the nape), the
    // tuck's limit is the worn hat's map, as 1.4.0 made it for every hat style: the worn cloth cast on the direction
    // grid, its edge carried outwards, rising with the angle past it. Jobs make it from the cloth the tuck has placed.
    internal static class HatTuckWornLimit
    {
        internal static JobHandle Schedule(HatContactMesh.Surface cloth, ref NativeArray<float> limit, JobHandle placed, JobHandle read)
        {
            if (!limit.IsCreated) limit = new NativeArray<float>(DirectionGrid.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            var tables = HatPrep.Meridians;
            var cast = HatHairReaction.Raster(cloth.Points, cloth.Faces.Reinterpret<int>(12), tables.Directions, tables.Anywhere, limit, float3.zero)
                .Schedule(JobHandle.CombineDependencies(placed, new Fill { Grid = limit }.Schedule(read)));
            var scratch = new NativeArray<float>(limit.Length, Allocator.TempJob);
            const float cellAngle = Mathf.PI / DirectionGrid.Height;
            var risen = new HatNativeKernels.TuckJob { Grid = limit, Scratch = scratch, Across = tables.TuckRows, CellAngle = cellAngle, CellAngleSquared = cellAngle * cellAngle }
                .Schedule(new Limits { Grid = limit }.Schedule(cast));
            return scratch.Dispose(risen);
        }

        [BurstCompile]
        struct Fill : IJob
        {
            [WriteOnly] public NativeArray<float> Grid;
            public void Execute() { for (int i = 0; i < Grid.Length; i++) Grid[i] = float.PositiveInfinity; }
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct Limits : IJob
        {
            public NativeArray<float> Grid;
            public void Execute() { for (int i = 0; i < Grid.Length; i++) Grid[i] = math.isinf(Grid[i]) ? DirectionGrid.Open : Grid[i] - HatSkinTuck.Margin; }
        }
    }
}
