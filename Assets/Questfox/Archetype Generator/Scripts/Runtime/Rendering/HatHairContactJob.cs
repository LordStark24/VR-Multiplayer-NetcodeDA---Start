using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal partial struct HatHairContactJob : IJob
    {
        const float Margin = .0015f, Softness = .003f, Slack = .002f;
        const float BandFadeDistance = .01f, BandFadeHeight = .003f, PressBlendDistance = .005f;
        const float BrimRiseInward = .5f, BrimSampleOffset = .003f;

        [ReadOnly] public NativeArray<float> Made, Covered, Foot, FootHeight, Guard;
        public HatChords Chords;
        public float3 Pivot;
        public HatFitMap Fit;
        public bool Fitted, Brimmed, Shade, AfterFree;
        public DirectionalMap Brim;
        public float4x4 SourceToSpace;
        public float3x3 SpaceToSource;
        [ReadOnly] public NativeArray<float3> Offsets;
        [ReadOnly] public NativeArray<int> Indices, Groups;
        [ReadOnly] public NativeArray<float> Free, GroupPress;
        public NativeArray<float3> Positions, Normals, Before;
        public NativeArray<float4> Tangents;
        public NativeArray<float> Hold;

        public void Execute()
        {
            float guard = Brimmed && Fitted ? Guard[0] : 0f;
            var centre = Fitted ? Fit.Placed(Pivot) : Pivot;
            bool passes = Fitted && Brimmed && Indices.Length != 0;
            var sides = passes ? new NativeArray<FootSide>(Positions.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory) : default;
            FootSide seen = FootSide.Free;
            for (int i = 0; i < Positions.Length; i++)
            {
                var position = Positions[i];
                if (!AfterFree && Before.Length != 0) Before[i] = position;
                float contact = ContactShare(i);
                if (contact == 0f)
                {
                    if (passes) sides[i] = FootSide.Free;
                    if (Hold.Length != 0) Hold[i] = 0f;
                    continue;
                }
                var offset = Offsets.Length == 0 ? float3.zero : Offsets[i];
                var worn = math.transform(SourceToSpace, position + offset);
                var made = Fitted ? Fit.WornToMade(worn) : worn;
                bool wrapped = Wrapped(made, out var at, out var direction, out float radius);
                var band = BandAt(made);
                float outside = math.length(made.xz - Pivot.xz) - band.x;
                float limit = LimitAt(at, wrapped);
                bool radial = Pressed(worn, centre, at, direction, radius, limit, out var moved, out float pressHold);
                var pressed = radial ? math.mul(SpaceToSource, moved) : float3.zero;
                float share = radial ? RadialShare(outside, band.y - (made.y - Pivot.y), wrapped) : 0f;
                var shift = pressed * share;
                float hold = pressHold * share;
                float brim = 1f;
                if (Brimmed && outside > -Margin) brim = Underneath(i, position, offset, guard, radial, pressed, pressHold, contact, ref shift, ref hold);
                if (passes)
                {
                    var side = outside > 0f && brim >= .5f ? FootSide.Brim : FootSide.Band;
                    sides[i] = side;
                    seen |= side;
                }
                if (math.any(shift != 0f)) Positions[i] = position + shift * contact;
                if (Hold.Length != 0) Hold[i] = hold * contact;
            }
            if (passes)
            {
                if (seen == (FootSide.Band | FootSide.Brim)) PassBeneathFoot(sides);
                sides.Dispose();
            }
        }

        float ContactShare(int i) => AfterFree ? PressableShare(i, Free, Groups, GroupPress) : 1f;

        internal static float PressableShare(int i, in NativeArray<float> free, in NativeArray<int> groups, in NativeArray<float> press)
        {
            if (free.Length == 0 || free[i] <= 0f) return 1f;
            int group = groups.Length == 0 ? -1 : groups[i];
            return 1f - free[i] * (1f - (group < 0 ? 0f : press[group]));
        }

        bool Wrapped(float3 made, out DirectionLookup at, out float3 direction, out float radius)
        {
            var fromPivot = made - Pivot;
            radius = math.length(fromPivot);
            direction = radius < 1e-5f ? new float3(0f, 1f, 0f) : fromPivot / radius;
            at = DirectionLookup.Find(direction, DirectionGrid.Width, DirectionGrid.Height);
            return radius >= 1e-5f && (Covered[at.C00] >= 1f || Covered[at.C10] >= 1f || Covered[at.C01] >= 1f || Covered[at.C11] >= 1f);
        }

        float LimitAt(DirectionLookup at, bool wrapped)
        {
            var covered = new float4(Covered[at.C00], Covered[at.C10], Covered[at.C01], Covered[at.C11]) >= 1f | !wrapped;
            var corners = new float4((1f - at.U) * (1f - at.V), at.U * (1f - at.V), (1f - at.U) * at.V, at.U * at.V);
            var weights = math.select(float4.zero, corners, covered);
            var limits = math.select(float4.zero, new float4(Made[at.C00], Made[at.C10], Made[at.C01], Made[at.C11]), covered);
            float total = math.csum(weights);
            return total > 1e-6f ? math.dot(weights, limits) / total : math.cmax(limits);
        }

        bool Pressed(float3 worn, float3 centre, DirectionLookup at, float3 direction, float radius, float limit, out float3 moved, out float hold)
        {
            moved = float3.zero;
            hold = 0f;
            if (radius < 1e-5f) return false;
            float reach = radius - (limit - Margin) + Softness + Slack;
            if (reach <= -Chords.Most) return false;
            bool chord = Chords.Find(at, Pivot, direction, out int face, out var weights);
            var made = Pivot + direction * limit;
            var surface = Fitted ? Fit.Placed(made) : made;
            var outward = math.normalizesafe(surface - centre, direction);
            if (chord) surface -= outward * Chords.Sag(Fit, face, weights, centre);
            float penetration = math.dot(worn - surface, outward) + Margin;
            if (penetration <= -Softness) return false;
            float band = penetration + 2f * Softness, ratio = Softness / band, depth = penetration + Softness;
            moved = -outward * (depth * depth / band);
            hold = math.saturate(1f - ratio * ratio);
            return true;
        }
    }
}
