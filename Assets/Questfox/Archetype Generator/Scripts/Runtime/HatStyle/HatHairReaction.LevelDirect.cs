using Unity.Burst;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        // A hat map job (HatPrep) may not schedule jobs of its own: there a hat level's jobs are called directly, one
        // after the other (HatLevel.Schedule). The same compiled code either way.
        [BurstCompile]
        static class LevelDirect
        {
            [BurstCompile(CompileSynchronously = true)]
            public static void Copy(ref CopyPointsJob job, int dry = 0) { if (dry == 0) job.Execute(); }
            [BurstCompile(CompileSynchronously = true)]
            public static void Fill(ref FillJob job, int dry = 0) { if (dry == 0) job.Execute(); }
            [BurstCompile(CompileSynchronously = true)]
            public static void GridCopy(ref HatGridCopyJob job, int dry = 0) { if (dry == 0) job.Execute(); }
            [BurstCompile(CompileSynchronously = true)]
            public static void Local(ref LocalPointsJob job, int dry = 0) { if (dry == 0) job.Execute(); }
            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void RimWedge(ref RimWedgeJob job, int dry = 0) { if (dry == 0) job.Execute(); }
        }

        // See HatPrep.FirstCalls.
        internal static void FirstCalls()
        {
            var copy = default(CopyPointsJob); LevelDirect.Copy(ref copy, 1);
            var fill = default(FillJob); LevelDirect.Fill(ref fill, 1);
            var grid = default(HatGridCopyJob); LevelDirect.GridCopy(ref grid, 1);
            var local = default(LocalPointsJob); LevelDirect.Local(ref local, 1);
            var wedge = default(RimWedgeJob); LevelDirect.RimWedge(ref wedge, 1);
            var low = default(LowPoints); LowPoints.Apply(ref low, 1);
            var crossings = default(PieceCrossings); PieceCrossings.Count(ref crossings, 1);
        }
    }
}
