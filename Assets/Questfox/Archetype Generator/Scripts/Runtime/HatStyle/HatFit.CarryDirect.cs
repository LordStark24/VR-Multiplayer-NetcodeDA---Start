using Unity.Burst;

namespace QFS
{
    internal static partial class HatFit
    {
        // A hat map job (HatPrep) may not run a job of its own: there the same compiled code is called directly, so the
        // fit field is the same wherever it is made.
        [BurstCompile]
        static class CarryDirect
        {
            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Run(ref CarryJob job, int dry = 0) { if (dry == 0) job.Execute(); }
        }

        // See HatPrep.FirstCalls.
        internal static void FirstCalls()
        {
            var carry = default(CarryJob); CarryDirect.Run(ref carry, 1);
        }
    }
}
