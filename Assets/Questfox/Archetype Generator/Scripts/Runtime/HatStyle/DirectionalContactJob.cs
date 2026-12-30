using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal struct DirectionalMap
    {
        [ReadOnly] public NativeArray<float> Roof;
        [ReadOnly] public NativeArray<float> Floors;
        public float4x4 ToField;
        public float3 Direction;
        public float4 ScalpPlane;
        public int2 Size;
        public float2 Origin;
        public float CellSize;

        internal const int BlockCells = 8;
        internal static int2 BlocksOf(int2 size) => (size + BlockCells - 1) / BlockCells;

        internal float4 FilteredQuad(int2 cell)
        {
            int i = cell.y * Size.x + cell.x;
            return new float4(Roof[i], Roof[i + 1], Roof[i + Size.x], Roof[i + Size.x + 1]);
        }

        const float Margin = .0015f, Softness = .006f;

        internal bool Apply(ref float3 p, ref float3 n, ref float4 t, float3 offset, out float hold)
        {
            hold = 0;
            float3 query = math.transform(ToField, p + offset);
            if (!Sample(query, out float height, out var slope)
                || !Press(query, height, slope, p, out float drop, out var gradient, out float derivative)) return false;
            p -= Direction * drop;
            Shade(ref n, ref t, gradient, derivative, out hold);
            return true;
        }

        internal bool ApplyFitted(in HatFitMap fit, float4x4 sourceToRig, float3x3 rigToSource, float guard, ref float3 p, ref float3 n, ref float4 t, float3 offset, out float hold)
        {
            hold = 0;
            float3 worn = math.transform(sourceToRig, p + offset);
            if (Clear(fit.Pivot + fit.StepBack(worn - fit.Pivot - fit.Raise - fit.CarryShift), guard)) return false;
            float3 query = fit.WornToMade(worn);
            if (!Sample(query, out float height, out var slope) || query.y - (height - Margin) <= -Softness) return false;
            height += Lift(fit, query, height);
            if (!Press(query, height, slope, p, out float drop, out var gradient, out float derivative)) return false;
            p += math.mul(rigToSource, fit.MadeToWorn(query - new float3(0f, drop, 0f)) - fit.MadeToWorn(query));
            Shade(ref n, ref t, gradient, derivative, out hold);
            return true;
        }

        internal bool FittedUnderside(in HatFitMap fit, float3 query, out float height)
        {
            if (!Sample(query, out height, out _)) return false;
            height += Lift(fit, query, height) - Margin;
            return true;
        }

        static float Lift(in HatFitMap fit, float3 query, float height)
        {
            var roof = new float3(query.x, height, query.z);
            float3 roofWorn = fit.MadeToWorn(roof);
            return fit.StepBack(fit.Lifted(roofWorn, roof) - roofWorn).y;
        }

        internal bool Clear(float3 near, float guard)
        {
            float2 uv = (near.xz - Origin) / CellSize;
            float reach = guard / CellSize;
            int2 low = math.max((int2)math.floor(uv - reach), 0), high = math.min((int2)math.floor(uv + reach) + 1, Size - 1);
            if (math.any(low > high)) return true;
            int2 blocks = BlocksOf(Size), first = low / BlockCells, last = high / BlockCells;
            float floor = float.PositiveInfinity;
            for (int z = first.y; z <= last.y; z++)
                for (int x = first.x; x <= last.x; x++) floor = math.min(floor, Floors[z * blocks.x + x]);
            return near.y + guard <= floor - Margin - Softness;
        }

        internal bool Sample(float3 query, out float height, out float2 slope)
        {
            height = 0; slope = default;
            float2 uv = (query.xz - Origin) / CellSize;
            if (math.any(uv < 0) || math.any(uv >= Size - 1)) return false;
            var cell = (int2)uv;
            uv -= cell;
            float4 heights = FilteredQuad(cell);
            float a = heights.x, b = heights.y, c = heights.z, d = heights.w;
            float lo = math.lerp(a, b, uv.x), hi = math.lerp(c, d, uv.x);
            height = math.lerp(lo, hi, uv.y);
            slope = new float2(math.lerp(b - a, d - c, uv.y), hi - lo) / CellSize;
            return true;
        }

        bool Press(float3 query, float height, float2 slope, float3 p, out float drop, out float3 gradient, out float derivative)
        {
            drop = 0; gradient = default; derivative = 0;
            float penetration = query.y - (height - Margin);
            if (penetration <= -Softness) return false;
            float band = penetration + 2 * Softness;
            float ratio = Softness / band;
            derivative = ratio * ratio;
            float depth = penetration + Softness;
            drop = depth * depth / band;
            float3 fieldGradient = new float3(slope.x, -1, slope.y) * (1 - derivative);
            gradient = math.mul(math.transpose(new float3x3(ToField.c0.xyz, ToField.c1.xyz, ToField.c2.xyz)), fieldGradient);
            if (math.any(ScalpPlane.xyz != 0f))
            {
                float h = math.dot(ScalpPlane, new float4(p, 1f));
                if (h <= 0) return false;
                float fade = h / (h + .012f), allowance = h * fade;
                float kept = allowance / (allowance + drop), capped = drop / (allowance + drop);
                gradient = kept * kept * gradient - capped * capped * fade * (2 - fade) * ScalpPlane.xyz;
                drop *= kept;
                derivative = 1 + math.dot(Direction, gradient);
            }
            return true;
        }

        void Shade(ref float3 n, ref float4 t, float3 gradient, float derivative, out float hold)
        {
            n = math.normalizesafe(derivative * n - gradient * math.dot(Direction, n), n);
            t = new float4(math.normalizesafe(t.xyz + Direction * math.dot(gradient, t.xyz), t.xyz), t.w);
            hold = math.saturate(1 - derivative);
        }
    }
}
