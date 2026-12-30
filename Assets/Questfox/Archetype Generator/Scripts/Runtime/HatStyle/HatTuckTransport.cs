using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal struct HatTuckTransport
    {
        const float AngleSlack = .12f, Reach = .004f;
        const float DropSlack = .003f;
        const float StepSpread = 1.2f;
        [ReadOnly] public NativeArray<float> Made;
        [ReadOnly] public NativeArray<float> Covered;
        [ReadOnly] public NativeArray<float> Bounds;
        // The worn hat's limit on the direction grid, for skin whose own line misses the worn cloth (HatTuckWornLimit).
        [ReadOnly] public NativeArray<float> WornLimit;
        public HatContactMesh.Surface Fabric;
        public HatFitMap Fit;
        public bool Fitted;
        public float4x4 Move;
        public float3 Pivot;
        public int Width, Height;
        float3 _axis;
        float _half, _least, _most, _turn, _logMost, _drop, _core;

        public float3 Worn(float3 made) => Worn(Fit, Fitted, Move, made);

        public static float3 Worn(in HatFitMap fit, bool fitted, float4x4 move, float3 made) => fitted ? fit.Placed(made) : math.transform(move, made);

        public void Load()
        {
            _axis = new float3(Bounds[0], Bounds[1], Bounds[2]); _half = Bounds[3];
            _least = Bounds[4] - Reach; _most = Bounds[5] + Reach; _turn = Bounds[6];
            _logMost = math.log(math.max(_most, 1e-6f));
            _drop = Bounds[7] + DropSlack;
            _core = math.cos(math.max(0f, _half - AngleSlack)) + 1e-6f;
        }

        public float Inside(float radius, in DirectionLookup at, float extra) =>
            Inside(radius, at, extra, Made, Covered);

        internal static float Inside(float radius, in DirectionLookup at, float extra, NativeArray<float> made, NativeArray<float> covered) =>
            math.min(math.min(covered[at.C00], covered[at.C10]), math.min(covered[at.C01], covered[at.C11])) < 1f
                ? float.NegativeInfinity : DirectionLookup.Read(made, at) + extra - radius;

        public static float Reaching(float radius, float angle) =>
            math.log(math.max(radius - HatSkinTuck.MaxOut, 1e-6f)) - StepSpread * HatSkinTuck.EdgeSlope * angle;

        public float3 Tucked(float3 original, float radius, float3 direction, float angle, float reaching, float inside, float extra, float4x4 rigToSource)
        {
            if (!Near(radius, direction, angle, reaching)) return original;
            // Skin too deep for the worn cloth on its own line can still lie past the hat's edge, where the map is the limit.
            float past = DirectionLookup.Read(WornLimit, DirectionLookup.Find(direction, Width, Height)) + extra;
            if (inside - HatSkinTuck.Soft >= _drop && radius <= past - HatSkinTuck.Soft) return original;
            float hit = Fabric.FirstHit(direction, radius - extra - HatSkinTuck.MaxOut + HatSkinTuck.Margin, radius - extra + HatSkinTuck.Soft + HatSkinTuck.Margin);
            float limit = math.isfinite(hit) ? hit - HatSkinTuck.Margin + extra : past;
            if (radius <= limit - HatSkinTuck.Soft || radius - limit > HatSkinTuck.MaxOut) return original;
            return HatSkinTuckJob.PositionAt(original, radius, direction, limit, HatSkinTuck.Soft, HatSkinTuck.MaxOut, rigToSource, Pivot);
        }

        bool Near(float radius, float3 direction, float angle, float reaching)
        {
            if (_least > _most) return false;
            float slope = StepSpread * HatSkinTuck.EdgeSlope;
            if (radius > HatSkinTuck.MaxOut && reaching + slope * angle > _logMost && reaching > _logMost + slope * (_turn - _half + AngleSlack)) return false;
            if (radius + HatSkinTuck.Soft < _least * (1f + HatSkinTuck.EdgeSlope * math.max(0f, angle - _turn - _half - AngleSlack))) return false;
            float facing = math.clamp(math.dot(direction, _axis), -1f, 1f);
            if (facing > _core && radius + HatSkinTuck.Soft >= _least) return radius - HatSkinTuck.MaxOut <= _most;
            float worn = math.acos(facing);
            if (radius + HatSkinTuck.Soft < _least * (1f + HatSkinTuck.EdgeSlope * math.max(0f, worn - _half - AngleSlack))) return false;
            return radius - HatSkinTuck.MaxOut <= _most * math.exp(slope * math.max(0f, worn - _half + AngleSlack));
        }
    }
}
