using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairSolveJob : IJob
    {
        public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> LiveOffsets;
        [ReadOnly] public NativeArray<int> Indices;
        // The first vertex at each place: copies of one point (a UV seam) move together, or the seam opens.
        [ReadOnly] public NativeArray<int> Weld;
        [ReadOnly] public NativeArray<float> Press, HatRaw, HatHard, Scalp, Skull, HairTop;
        public float4x4 SourceToRig, RigToSource;
        public HatRoom Room;
        public HatRim Rim;
        public float3 Pivot;
        public float Keep, MinLayer, Shell, Open, HeldOver, FloorLift, Margin, Layer, Feature, FeatureSoft;
        public int Width, Height, PressWidth, PressHeight;
        public bool OnlyCovered, Surface, Skin;
        public NativeArray<float> Hold;
        public NativeArray<float3> Before;
        public NativeArray<float3> Rest, Direction, RestPlace;
        public NativeArray<DirectionLookup> At, Coarse;
        [ReadOnly] public NativeArray<int> RayStart;
        public NativeArray<float3> RayShare;
        public NativeArray<DirectionLookup> RayAt;

        public void Execute()
        {
            int count = Positions.Length, triangles = Surface || Skin ? Indices.Length / 3 : 0;
            if (count == 0) return;
            bool live = LiveOffsets.Length == count, holds = Hold.Length == count;
            if (!Same(RestPlace[0], Pivot) || !Same(RestPlace[1], SourceToRig.c0.xyz) || !Same(RestPlace[2], SourceToRig.c1.xyz) || !Same(RestPlace[3], SourceToRig.c2.xyz) || !Same(RestPlace[4], SourceToRig.c3.xyz))
            {
                RestPlace[0] = Pivot;
                RestPlace[1] = SourceToRig.c0.xyz; RestPlace[2] = SourceToRig.c1.xyz; RestPlace[3] = SourceToRig.c2.xyz; RestPlace[4] = SourceToRig.c3.xyz;
                for (int v = 0; v < count; v++) Rest[v] = new float3(float.NaN);
            }
            var rig = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var made = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var radius = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var fresh = new NativeArray<bool>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            for (int v = 0; v < count; v++)
            {
                if (holds) Hold[v] = 0f;
                float3 baked = Positions[v];
                Before[v] = baked;
                float3 shaped = live ? baked + LiveOffsets[v] : baked;
                rig[v] = math.transform(SourceToRig, shaped);
                float3 from = rig[v] - Pivot;
                float r = math.length(from);
                made[v] = radius[v] = r;
                if (!Same(shaped, Rest[v]))
                {
                    Rest[v] = shaped;
                    fresh[v] = true;
                    if (r >= 1e-4f)
                    {
                        Direction[v] = from / r;
                        At[v] = DirectionLookup.Find(Direction[v], Width, Height);
                        Coarse[v] = DirectionLookup.Find(Direction[v], PressWidth, PressHeight);
                    }
                }
                if (r < 1e-4f) continue;
                radius[v] = Pressed(v, r);
            }

            if (triangles > 0)
            {
                for (int t = 0; t < triangles; t++)
                {
                    int a = Indices[t * 3], b = Indices[t * 3 + 1], c = Indices[t * 3 + 2];
                    if (fresh[a] || fresh[b] || fresh[c]) MakeRays(t, rig[a], rig[b], rig[c], made[a], made[b], made[c]);
                }
                if (Surface) HoldUnderSurface(radius, made, default);
                if (Skin)
                {
                    var lifted = Surface ? new NativeArray<float>(radius, Allocator.Temp) : default;
                    KeepOverSkin(radius, made);
                    if (Surface) HoldUnderSurface(radius, made, lifted);
                }
            }

            for (int v = 0; v < count; v++)
            {
                if (radius[v] == made[v]) continue;
                float3 baked = Before[v];
                float3 shaped = live ? baked + LiveOffsets[v] : baked;
                float3 moved = rig[v] + Direction[v] * (radius[v] - made[v]);
                Positions[v] = baked + (math.transform(RigToSource, moved) - shaped);
            }
        }

        float Pressed(int v, float radius)
        {
            var at = At[v];
            float floor = DirectionLookup.Read(Scalp, at) + FloorLift;
            float hairTop = DirectionLookup.Read(HairTop, at);
            float height = radius - floor;
            float top = math.max(hairTop - floor, height);
            float carried = DirectionLookup.Read(Press, Coarse[v]);
            float limit = DirectionLookup.Read(Press, Coarse[v], PressWidth * PressHeight);
            float own = 0f;
            float inside = DirectionLookup.ReadCovered(HatRaw, at, Open);
            if (inside < Open)
            {
                float under = RoomUnder(at, inside, floor, out float lowered);
                if (lowered < floor)
                {
                    carried += floor - lowered;
                    limit += floor - lowered;
                    floor = lowered;
                    height = radius - floor;
                    top = math.max(hairTop - floor, height);
                }
                own = top - under;
            }
            float press = math.max(own, math.min(carried, top - limit));
            if (press <= 0f) return radius;
            press *= Rim.Inside(Pivot + Direction[v] * radius);
            if (press <= 0f) return radius;
            float room = math.max(top - press, MinLayer);
            if (top <= room) return radius;
            if (Hold.Length == Positions.Length) Hold[v] = math.saturate(press / HeldOver);
            float kept = Keep * room;
            if (height <= kept) return radius;
            float shell = math.min(Shell, 0.6f * (room - kept));
            float depth = top - height;
            float pressed = depth <= shell ? room - depth : kept + (height - kept) * (room - shell - kept) / (top - shell - kept);
            return radius + (pressed - height);
        }

        float RoomUnder(DirectionLookup at, float inside, float scalp, out float floor)
        {
            floor = scalp;
            float room = inside - Room.Margin - scalp;
            if (room >= Room.MinGap) return room;
            float bone = DirectionLookup.Read(Skull, at);
            float hat = inside;
            floor = math.min(scalp, math.max(bone, hat - Room.Margin - Room.MinGap));
            if (Room.KeepFloor) floor = scalp;
            float gap = hat - floor;
            float thinnest = gap < 0f ? math.lerp(Room.MinLayer, Room.MinGap, math.saturate(-gap / Room.MinGap)) : math.clamp(gap - Room.Margin, Room.MinLayer, Room.MinGap);
            return math.max(inside - Room.Margin - floor, thinnest);
        }

        void MakeRays(int t, float3 pa, float3 pb, float3 pc, float ra, float rb, float rc)
        {
            int first = RayStart[t], rays = RayStart[t + 1] - first, steps = 0;
            while ((steps + 1) * (steps + 2) / 2 < rays) steps++;
            int k = first;
            for (int i = 0; i <= steps; i++)
                for (int j = 0; i + j <= steps && k < first + rays; j++, k++)
                {
                    float u = steps == 0 ? 0f : i / (float)steps, w = steps == 0 ? 0f : j / (float)steps, f = 1f - u - w;
                    float3 p = pa * f + pb * u + pc * w - Pivot;
                    float length = math.length(p);
                    if (length < 1e-4f || ra < 1e-4f || rb < 1e-4f || rc < 1e-4f) { RayShare[k] = float3.zero; continue; }
                    RayShare[k] = new float3(f * ra, u * rb, w * rc) / length;
                    RayAt[k] = DirectionLookup.Find(p / length, Width, Height);
                }
        }

        void HoldUnderSurface(NativeArray<float> radius, NativeArray<float> made, NativeArray<float> lifted)
        {
            int count = Positions.Length, triangles = Indices.Length / 3;
            var s = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var room = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var inHat = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var covered = new NativeArray<bool>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var add = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            for (int v = 0; v < count; v++)
            {
                s[v] = radius[v] < 1e-4f ? 0f : 1f / radius[v];
                inHat[v] = float.NaN;
                room[v] = float.NaN;
                covered[v] = made[v] >= 1e-4f && DirectionLookup.ReadCovered(HatHard, At[v], Open) < Open;
            }
            for (int t = 0; t < triangles; t++)
            {
                int a = Indices[t * 3], b = Indices[t * 3 + 1], c = Indices[t * 3 + 2];
                bool raised = Lifted(a, lifted, radius) || Lifted(b, lifted, radius) || Lifted(c, lifted, radius);
                if (lifted.IsCreated ? !raised : !covered[a] && !covered[b] && !covered[c]) continue;
                float3 sc = new float3(s[a], s[b], s[c]);
                for (int k = RayStart[t]; k < RayStart[t + 1]; k++)
                {
                    float3 share = RayShare[k];
                    float sum = math.dot(share, sc);
                    if (sum <= 0f) continue;
                    float inside = DirectionLookup.ReadCovered(HatHard, RayAt[k], Open);
                    if (inside >= Open) continue;
                    float r = 1f / sum;
                    float excess = r - (inside - Margin);
                    if (excess <= 0f) continue;
                    float3 ray = math.normalize(share.x * Direction[a] + share.y * Direction[b] + share.z * Direction[c]);
                    excess *= Rim.Inside(Pivot + ray * r);
                    if (excess <= 0f) continue;
                    float need = 1f / (r - excess) - sum;
                    if (need <= 0f) continue;
                    float3 weight = new float3(Weight(a, covered, inHat, radius, lifted), Weight(b, covered, inHat, radius, lifted), Weight(c, covered, inHat, radius, lifted));
                    float3 capacity = new float3(Capacity(a, s, room, radius, covered, lifted), Capacity(b, s, room, radius, covered, lifted), Capacity(c, s, room, radius, covered, lifted));
                    float3 lean = share * weight, move = float3.zero;
                    bool3 free = lean > 0f & capacity > 0f;
                    float rest = need;
                    for (int round = 0; round < 3 && rest > 0f; round++)
                    {
                        float3 part = math.select(float3.zero, lean, free);
                        float across = math.dot(share, part);
                        if (across < 1e-12f) break;
                        float3 next = move + part * (rest / across);
                        bool3 full = free & next > capacity;
                        if (!math.any(full)) { move = next; break; }
                        move = math.select(move, capacity, full);
                        free &= !full;
                        rest = need - math.dot(share, move);
                    }
                    add[a] = math.max(add[a], move.x);
                    add[b] = math.max(add[b], move.y);
                    add[c] = math.max(add[c], move.z);
                }
            }
            Together(add, radius, made);
            bool holds = Hold.Length == count;
            for (int v = 0; v < count; v++)
            {
                if (add[v] <= 0f) continue;
                float before = radius[v];
                radius[v] = 1f / (s[v] + add[v]);
                if (holds && before - radius[v] > 1e-6f) Hold[v] = math.max(Hold[v], math.saturate((made[v] - radius[v]) / HeldOver));
            }
        }

        static bool Lifted(int v, NativeArray<float> lifted, NativeArray<float> radius) => lifted.IsCreated && radius[v] > lifted[v];

        float Weight(int v, NativeArray<bool> covered, NativeArray<float> inHat, NativeArray<float> radius, NativeArray<float> lifted)
        {
            if (OnlyCovered && !covered[v] && !Lifted(v, lifted, radius)) return 0f;
            if (float.IsNaN(inHat[v])) inHat[v] = Rim.Inside(Pivot + Direction[v] * radius[v]);
            return inHat[v];
        }

        float Capacity(int v, NativeArray<float> s, NativeArray<float> room, NativeArray<float> radius, NativeArray<bool> covered, NativeArray<float> lifted)
        {
            if (!covered[v] && Lifted(v, lifted, radius)) return 1f / lifted[v] - s[v];
            if (float.IsNaN(room[v]))
            {
                var at = At[v];
                float floor = DirectionLookup.Read(Scalp, at);
                float inside = DirectionLookup.ReadCovered(HatHard, at, Open);
                if (inside < Open && inside - Margin < floor + MinLayer) floor = math.min(floor, math.max(DirectionLookup.Read(Skull, at), inside - Margin - MinLayer));
                floor += MinLayer;
                room[v] = floor < radius[v] && floor > 1e-4f ? 1f / floor - s[v] : 0f;
            }
            return room[v];
        }

        void KeepOverSkin(NativeArray<float> radius, NativeArray<float> made)
        {
            int count = Positions.Length, triangles = Indices.Length / 3;
            var s = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var sMade = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var cut = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            for (int v = 0; v < count; v++)
            {
                s[v] = radius[v] < 1e-4f ? 0f : 1f / radius[v];
                sMade[v] = made[v] < 1e-4f ? 0f : 1f / made[v];
            }
            for (int t = 0; t < triangles; t++)
            {
                int a = Indices[t * 3], b = Indices[t * 3 + 1], c = Indices[t * 3 + 2];
                if (math.abs(radius[a] - made[a]) <= 1e-5f && math.abs(radius[b] - made[b]) <= 1e-5f && math.abs(radius[c] - made[c]) <= 1e-5f) continue;
                float3 sc = new float3(s[a], s[b], s[c]), sm = new float3(sMade[a], sMade[b], sMade[c]);
                for (int k = RayStart[t]; k < RayStart[t + 1]; k++)
                {
                    float3 share = RayShare[k];
                    float sum = math.dot(share, sc), madeSum = math.dot(share, sm);
                    if (sum <= 0f || madeSum <= 0f) continue;
                    var at = RayAt[k];
                    float scalp = DirectionLookup.Read(Scalp, at);
                    float off = scalp - DirectionLookup.Read(Skull, at);
                    float floor = scalp - off * math.smoothstep(Feature, Feature + FeatureSoft, off);
                    float r = 1f / sum;
                    float want = math.min(Layer, 1f / madeSum - floor) - (r - floor);
                    if (want <= 1e-5f) continue;
                    float over = sum - 1f / (r + want);
                    float across = math.lengthsq(share);
                    if (over <= 0f || across < 1e-12f) continue;
                    float3 move = share * (over / across);
                    cut[a] = math.max(cut[a], move.x);
                    cut[b] = math.max(cut[b], move.y);
                    cut[c] = math.max(cut[c], move.z);
                }
            }
            Together(cut, radius, made);
            for (int v = 0; v < count; v++)
            {
                if (cut[v] <= 0f) continue;
                float lifted = 1f / math.max(s[v] - cut[v], 0.25f * s[v]);
                float inside = DirectionLookup.ReadCovered(HatRaw, At[v], Open);
                if (inside < Open) lifted = math.min(lifted, math.max(radius[v], inside - Margin));
                radius[v] = lifted;
            }
        }

        void Together(NativeArray<float> move, NativeArray<float> radius, NativeArray<float> made)
        {
            if (Weld.Length != move.Length) return;
            for (int v = 0; v < move.Length; v++)
            {
                int first = Weld[v];
                if (first != v && Joined(v, first, radius, made) && move[v] > move[first]) move[first] = move[v];
            }
            for (int v = 0; v < move.Length; v++)
            {
                int first = Weld[v];
                if (first != v && Joined(v, first, radius, made)) move[v] = move[first];
            }
        }

        static bool Joined(int v, int first, NativeArray<float> radius, NativeArray<float> made) => radius[v] == radius[first] && made[v] == made[first];

        static bool Same(float3 a, float3 b) => math.all(math.asint(a) == math.asint(b));
    }
}
