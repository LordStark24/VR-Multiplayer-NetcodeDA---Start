using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal partial struct HatChords
    {
        const float SagPadding = 1.5f;

        [ReadOnly] public NativeArray<float3> Points;
        [ReadOnly] public NativeArray<int> Triangles, Of;
        [ReadOnly] public NativeArray<float3> Worn;
        [ReadOnly] public NativeArray<float> Bound;
        public bool On;

        public float Most => On ? Bound[0] : 0f;

        public bool Find(in DirectionLookup at, float3 pivot, float3 direction, out int face, out float3 weights)
        {
            face = -1; weights = default;
            if (!On) return false;
            float best = float.NegativeInfinity;
            Try(Of[at.C00], pivot, direction, ref face, ref weights, ref best);
            Try(Of[at.C10], pivot, direction, ref face, ref weights, ref best);
            Try(Of[at.C01], pivot, direction, ref face, ref weights, ref best);
            Try(Of[at.C11], pivot, direction, ref face, ref weights, ref best);
            if (face < 0) return false;
            weights = math.max(weights, 0f);
            weights /= math.csum(weights);
            return true;
        }

        public float Sag(in HatFitMap fit, int face, float3 weights, float3 centre) => SagOf(fit, Points, Triangles, Worn, face, weights, centre);

        void Try(int candidate, float3 pivot, float3 direction, ref int face, ref float3 weights, ref float best)
        {
            if (candidate < 0 || candidate == face) return;
            int first = candidate * 3;
            var a = Points[Triangles[first]];
            var e1 = Points[Triangles[first + 1]] - a;
            var e2 = Points[Triangles[first + 2]] - a;
            var p = math.cross(direction, e2);
            float det = math.dot(e1, p);
            if (math.abs(det) < 1e-12f) return;
            var s = pivot - a;
            float u = math.dot(s, p) / det;
            var q = math.cross(s, e1);
            float v = math.dot(direction, q) / det;
            if (math.dot(e2, q) / det <= 0f) return;
            var found = new float3(1f - u - v, u, v);
            float inside = math.cmin(found);
            if (inside <= best) return;
            best = inside; face = candidate; weights = found;
        }

        static float SagOf(in HatFitMap fit, NativeArray<float3> points, NativeArray<int> triangles, NativeArray<float3> worn, int face, float3 weights, float3 centre)
        {
            int first = face * 3;
            int a = triangles[first], b = triangles[first + 1], c = triangles[first + 2];
            var made = weights.x * points[a] + weights.y * points[b] + weights.z * points[c];
            var drawn = weights.x * worn[a] + weights.y * worn[b] + weights.z * worn[c];
            var bent = fit.Placed(made);
            return math.max(0f, math.dot(bent - drawn, math.normalizesafe(bent - centre)));
        }
    }
}
