using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal partial struct HatHairContactJob
    {
        enum FootSide : byte { Free = 0, Band = 1, Brim = 2 }

        float Underneath(int i, float3 position, float3 offset, float guard, bool radial, float3 pressed, float pressHold, float contact, ref float3 shift, ref float hold)
        {
            var start = position + shift;
            var lowered = start;
            var normal = Normals[i];
            var tangent = Tangents[i];
            bool down = Fitted
                ? Brim.ApplyFitted(Fit, SourceToSpace, SpaceToSource, guard, ref lowered, ref normal, ref tangent, offset, out float brimHold)
                : Brim.Apply(ref lowered, ref normal, ref tangent, offset, out brimHold);
            if (!down) return 1f;
            var drop = lowered - position;
            float brim = radial ? math.saturate(.5f + (math.length(pressed) - math.length(drop)) / (2f * PressBlendDistance)) : 1f;
            float settled = math.saturate(math.length(lowered - start) / Softness);
            shift = math.lerp(shift, math.lerp(pressed, drop, brim), settled);
            hold = math.lerp(hold, math.lerp(pressHold, brimHold, brim), settled);
            if (!Shade) return brim;
            float turn = brim * settled * contact;
            Normals[i] = math.normalizesafe(math.lerp(Normals[i], normal, turn), normal);
            Tangents[i] = new float4(math.normalizesafe(math.lerp(Tangents[i].xyz, tangent.xyz, turn), tangent.xyz), tangent.w);
            return brim;
        }

        void PassBeneathFoot(NativeArray<FootSide> sides)
        {
            var made = new NativeArray<float3>(Positions.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var known = new NativeArray<bool>(Positions.Length, Allocator.Temp);
            var ceiling = new NativeArray<float>(Positions.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < ceiling.Length; i++) ceiling[i] = float.PositiveInfinity;
            for (int t = 0; t < Indices.Length; t += 3)
            {
                int a = Indices[t], b = Indices[t + 1], c = Indices[t + 2];
                if ((sides[a] | sides[b] | sides[c]) != (FootSide.Band | FootSide.Brim)) continue;
                Below(a, b, sides, made, known, ceiling);
                Below(b, c, sides, made, known, ceiling);
                Below(c, a, sides, made, known, ceiling);
            }
            for (int i = 0; i < Positions.Length; i++)
            {
                if (!known[i] || made[i].y <= ceiling[i]) continue;
                var lowered = new float3(made[i].x, ceiling[i], made[i].z);
                Positions[i] += math.mul(SpaceToSource, Fit.MadeToWorn(lowered) - Fit.MadeToWorn(made[i])) * ContactShare(i);
            }
            ceiling.Dispose();
            known.Dispose();
            made.Dispose();
        }

        void Below(int first, int second, NativeArray<FootSide> sides, NativeArray<float3> made, NativeArray<bool> known, NativeArray<float> ceiling)
        {
            var side = sides[first];
            if ((side | sides[second]) != (FootSide.Band | FootSide.Brim)) return;
            int beside = side == FootSide.Band ? first : second, below = side == FootSide.Brim ? first : second;
            var near = MadeNow(beside, made, known);
            var far = MadeNow(below, made, known);
            float from = math.length(near.xz - Pivot.xz), to = math.length(far.xz - Pivot.xz);
            if (from < 1e-5f) return;

            var band = BandAt(near);
            float foot = band.x;
            if (float.IsPositiveInfinity(foot)) return;
            var atFoot = near;
            atFoot.xz = Pivot.xz + (near.xz - Pivot.xz) * (math.max(from, foot) + BrimSampleOffset) / from;
            if (Brim.FittedUnderside(Fit, atFoot, out float underside))
                ceiling[beside] = math.min(ceiling[beside], underside + BrimRiseInward * math.max(0f, foot - from));

            if (from >= foot || to <= foot) return;
            float corner = Pivot.y + band.y - Margin;
            float edgeCeiling = corner + math.max(0f, corner - far.y) * ((foot - from) / (to - foot));
            ceiling[beside] = math.min(ceiling[beside], edgeCeiling);
        }

        float3 MadeNow(int i, NativeArray<float3> made, NativeArray<bool> known)
        {
            if (known[i]) return made[i];
            var offset = Offsets.Length == 0 ? float3.zero : Offsets[i];
            made[i] = Fit.WornToMade(math.transform(SourceToSpace, Positions[i] + offset));
            known[i] = true;
            return made[i];
        }
    }
}
