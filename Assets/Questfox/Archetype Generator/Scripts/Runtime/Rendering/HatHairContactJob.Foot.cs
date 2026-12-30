using Unity.Mathematics;

namespace QFS
{
    internal partial struct HatHairContactJob
    {
        static float RadialShare(float outside, float below, bool wrapped)
        {
            float beyond = math.saturate(outside / BandFadeDistance);
            float low = math.saturate((wrapped ? 1f : 2f) + below / BandFadeHeight);
            return 1f - beyond * low;
        }

        float2 BandAt(float3 made)
        {
            var columns = HatSkinTuck.FootColumns(made.xz - Pivot.xz);
            return new float2(math.max(Foot[columns.x], Foot[columns.y]), math.min(FootHeight[columns.x], FootHeight[columns.y]));
        }
    }
}
