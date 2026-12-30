using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    // (see HatFit). Where a point of the hat as made ends up on the head once the hat is turned, tipped,
    // sunk or sized, and the way back. Plain data, so the geometry build's jobs can use it: the hat's own vertices go
    // through MadeToWorn, and anything that has to know where the hat's inside is now (the hair pressed under it)
    // uses the same two functions.
    //
    // All points are in the rig's space at bind time (x her right, y up, z her front, metres).
    internal struct HatFitMap
    {
        // Distance per direction from the skull's middle (DirectionGrid layout):
        //   Wear       the surface the hat rests on: the smoothed skull plus the room the hat's own band leaves there
        //   FirstHit   the hat's first surface as made (open directions filled from their neighbours)
        //   RigidZone  0..1, how rigid the hat is in that direction: 1 around the parts that stand off the head (a brim)
        //   Skull      the head itself without the ears: what no part of the hat may be pushed into
        [ReadOnly] public NativeArray<float> Wear;
        [ReadOnly] public NativeArray<float> FirstHit;
        [ReadOnly] public NativeArray<float> RigidZone;
        [ReadOnly] public NativeArray<float> Skull;
        [ReadOnly] public NativeArray<float> Scalp;
        // Around the turn axis: the length along the head's outline per azimuth and back (TableSize + 1 entries each,
        // both running from -pi to pi), so a turn moves the band by equal lengths, not equal angles.
        [ReadOnly] public NativeArray<float> LengthOfAzimuth;
        [ReadOnly] public NativeArray<float> AzimuthOfLength;
        public int Width, Height, TableSize;

        public float3 Pivot;
        // The hat style, taken apart: size and width, the turn (radians, about the leaning axis), the tips, the raise.
        public float3 Scale;
        public float Turn;
        public float3x3 Tips;
        public float3 Raise;
        // The whole rotation (tips after turn), for the rigid parts.
        public float3x3 Rotation;
        // The turn axis' frame: its columns are the frame's right, up (the axis) and front in rig space.
        public float3x3 Axis;
        // What carries the rigid parts on top of the plain hat style, so they stay on the part of the hat they are
        // sewn to: a small rotation and a shift (about the skull's middle).
        public float3x3 Carry;
        public float3 CarryShift;
        // How much of the head's shape the layer lying on the head takes on inside the rigid zone (0 none, 1 all),
        // and how far off the hat's first surface a point is fully rigid (metres).
        public float BandFollow;
        public float StandFrom, StandTo;
        // The equal-length turn fades to a plain turn towards the top of the head (latitudes about the axis, radians).
        public float PoleFrom, PoleTo;
        public HatYield Yield;

        float Read(in NativeArray<float> grid, float3 direction) => DirectionLookup.Read(grid, DirectionLookup.Find(direction, Width, Height));

        static float Wrap(float angle) => angle - 2f * math.PI * math.floor((angle + math.PI) / (2f * math.PI));

        float Table(in NativeArray<float> table, float angle)
        {
            float u = math.clamp((Wrap(angle) + math.PI) / (2f * math.PI) * TableSize, 0f, TableSize - 0.0001f);
            int i = (int)u;
            return math.lerp(table[i], table[i + 1], u - i);
        }

        // A direction turned about the axis by "turn" along the head's outline.
        float3 Turned(float3 direction, float turn)
        {
            float3 local = math.mul(math.transpose(Axis), direction);
            float azimuth = math.atan2(local.x, local.z), latitude = math.asin(math.clamp(local.y, -1f, 1f));
            float plain = azimuth + turn;
            float along = Table(AzimuthOfLength, Table(LengthOfAzimuth, azimuth) + turn);
            float turned = plain + Wrap(along - plain) * (1f - math.smoothstep(PoleFrom, PoleTo, latitude));
            float c = math.cos(latitude);
            return math.mul(Axis, new float3(math.sin(turned) * c, math.sin(latitude), math.cos(turned) * c));
        }

        // The way back: the direction that Turned(.., turn) sends to this one.
        float3 TurnedBack(float3 direction, float turn)
        {
            float3 local = math.mul(math.transpose(Axis), direction);
            float turned = math.atan2(local.x, local.z), latitude = math.asin(math.clamp(local.y, -1f, 1f));
            float fade = 1f - math.smoothstep(PoleFrom, PoleTo, latitude);
            float azimuth = turned - turn;
            if (fade > 0f)
            {
                // Exact where the turn runs fully along the outline; a first guess where it is fading out.
                azimuth += Wrap(Table(AzimuthOfLength, Table(LengthOfAzimuth, turned) - turn) - azimuth) * fade;
                if (fade < 1f)
                    for (int round = 0; round < 2; round++)
                    {
                        float plain = azimuth + turn;
                        azimuth = turned - turn - Wrap(Table(AzimuthOfLength, Table(LengthOfAzimuth, azimuth) + turn) - plain) * fade;
                    }
            }
            float c = math.cos(latitude);
            return math.mul(Axis, new float3(math.sin(azimuth) * c, math.sin(latitude), math.cos(azimuth) * c));
        }

        // A point keeps its height over the wearing surface as it slides: its distance from the skull's middle changes
        // by what the surface's does. Deep inside the head (a hidden floor that closes a crown) that would turn a
        // point inside out, so there the change shrinks with the distance. "from" and "to" are the surface's
        // distances where the point starts and where it goes.
        const float Inside = 0.5f;
        static float Slid(float radius, float from, float to)
        {
            float inside = Inside * from;
            return radius >= inside ? radius + to - from : radius * math.max(1f + (to - from) / inside, 0.2f);
        }

        static float SlidBack(float radius, float from, float to)
        {
            float inside = Inside * from, back = radius - (to - from);
            return back >= inside ? back : radius / math.max(1f + (to - from) / inside, 0.2f);
        }

        // How rigid the hat is at a point of the hat as made (relative to the skull's middle).
        float Rigidity(float3 fromPivot)
        {
            float radius = math.length(fromPivot);
            if (radius < 1e-5f) return 0f;
            return Rigidity(radius, DirectionLookup.Find(fromPivot / radius, Width, Height));
        }

        float Rigidity(float radius, in DirectionLookup at)
        {
            // Around the skull's middle every direction meets, so nothing there is rigid (only a hidden floor that
            // closes a crown reaches that deep).
            float zone = DirectionLookup.Read(RigidZone, at) * math.smoothstep(0.02f, 0.05f, radius);
            if (zone <= 0f) return 0f;
            return zone * (1f - BandFollow * (1f - math.smoothstep(StandFrom, StandTo, radius - DirectionLookup.Read(FirstHit, at))));
        }

        // The plain hat style's turn, tips and size on a point of the hat as made (relative to the skull's middle).
        public float3 RigidFromPivot(float3 made) => math.mul(Rotation, made * Scale);

        public float3 SlidFromPivot(float3 made)
        {
            float3 sized = made * Scale;
            float radius = math.length(sized);
            if (radius < 1e-5f) return math.mul(Rotation, sized);
            float3 from = sized / radius;
            float3 to = math.mul(Tips, Turn != 0f ? Turned(from, Turn) : from);
            return to * Slid(radius, Read(Wear, from), Read(Wear, to));
        }

        // A point of the hat as made -> where it is worn. The part that lies on the head slides over the wearing
        // surface; what stands off the head keeps its shape and is carried along.
        public float3 MadeToWorn(float3 point)
        {
            float3 made = point - Pivot;
            return WornFromPivot(made, Rigidity(made));
        }

        float3 WornFromPivot(float3 made, float rigidity)
        {
            float3 worn = SlidFromPivot(made);
            if (rigidity > 0f) worn = math.lerp(worn, math.mul(Carry, RigidFromPivot(made)) + CarryShift, rigidity);
            return Pivot + Raise + worn;
        }

        // A point on the head -> where it lies in the hat's as-made frame: the way back from MadeToWorn (to a fraction
        // of a millimetre; the lift out of the head, Placed, is not undone).
        public float3 WornToMade(float3 point)
        {
            float3 worn = point - Pivot - Raise;
            float radius = math.length(worn);
            // The way back of a rigid point, and of one that slid over the head.
            float3 rigid = StepBack(worn - CarryShift);
            if (radius < 1e-5f) return Pivot + rigid;
            float3 to = worn / radius;
            float3 from = math.mul(math.transpose(Tips), to);
            if (Turn != 0f) from = TurnedBack(from, Turn);
            float3 slid = from * SlidBack(radius, Read(Wear, from), Read(Wear, to)) / Scale;
            float atSlid = Rigidity(slid), atRigid = Rigidity(rigid);
            if (atSlid <= 0.01f && atRigid <= 0.01f) return Pivot + slid;
            if (atSlid >= 0.99f && atRigid >= 0.99f) return Pivot + rigid;
            // In and around the rim of the rigid zone the hat is part rigid, part following the head, and neither way
            // back is the true one. Start between them and step towards the point that MadeToWorn really sends here.
            float3 made = Pivot + math.lerp(slid, rigid, 0.5f * (atSlid + atRigid));
            for (int round = 0; round < BackRounds; round++) made += StepBack(point - MadeToWorn(made));
            return made;
        }

        const int BackRounds = 4;

        // A step on the head taken back into the hat's as-made frame, as the rigid parts turn it.
        internal float3 StepBack(float3 step) => math.mul(math.transpose(Rotation), math.mul(math.transpose(Carry), step)) / Scale;

        public float3 Lifted(float3 worn, float3 made)
        {
            float3 madeFromPivot = made - Pivot;
            float madeRadius = math.length(madeFromPivot);
            if (madeRadius < 1e-4f) return worn;
            return Lifted(worn, madeRadius, DirectionLookup.Find(madeFromPivot / madeRadius, Width, Height));
        }

        float3 Lifted(float3 worn, float madeRadius, in DirectionLookup madeSample)
        {
            float3 fromPivot = worn - Pivot;
            float radius = math.length(fromPivot);
            if (radius < 1e-4f) return worn;
            // The map is read between directions, so beside the hat's opening it can lie beyond the point itself:
            // a point nearer than the mapped surface is the first surface.
            float first = math.min(DirectionLookup.Read(FirstHit, madeSample), madeRadius);
            float3 surface = Raise + (fromPivot - Raise) * (first / madeRadius);
            float surfaceRadius = math.length(surface);
            if (surfaceRadius < 1e-4f) return worn;
            float support = DirectionLookup.Read(Skull, madeSample) + Yield.Clearance;
            float lift = Yield.Lift(Read(Skull, surface / surfaceRadius) + Yield.Clearance - surfaceRadius) - Yield.Lift(support - first);
            if (lift > 0f) lift *= math.saturate(1f - math.max(0f, madeRadius - first) / (2f * lift));
            if (lift <= 0f) return worn;
            return worn + fromPivot / radius * lift;
        }

        // Where a point of the hat as made really ends up: worn, then lifted out of the head.
        public float3 Placed(float3 point)
        {
            float3 made = point - Pivot;
            float radius = math.length(made);
            if (radius < 1e-5f) return WornFromPivot(made, 0f);
            var sample = DirectionLookup.Find(made / radius, Width, Height);
            float3 worn = WornFromPivot(made, Rigidity(radius, sample));
            return radius < 1e-4f ? worn : Lifted(worn, radius, sample);
        }
    }

    // (see HatFit). Moves the worn hat's vertices to where the fit puts them, in the part's own vertex
    // space, after its baked shape keys. The hat style's matrix is applied afterwards as always, so each vertex is
    // stored where that matrix will carry it to its fitted place. Normals and tangents follow the change of shape.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatFitJob : IJob
    {
        public NativeArray<float3> Positions;
        public NativeArray<float3> Normals;
        public NativeArray<float4> Tangents;
        public HatFitMap Map;
        // The part's vertex space -> the rig at bind time (the hat as made).
        public float4x4 SourceToRig;
        // The rig, hat style applied -> the part's vertex space: the inverse of what the build applies afterwards.
        public float4x4 WornToSource;
        // A small step in the part's own units, for reading how the fit bends the surface around a vertex.
        public float Step;
        public NativeArray<float3> Before;

        float3 Move(float3 source) => math.transform(WornToSource, Map.Placed(math.transform(SourceToRig, source)));

        public void Execute()
        {
            if (Before.Length == Positions.Length)
            {
                for (int vertex = 0; vertex < Positions.Length; vertex++)
                {
                    Before[vertex] = Positions[vertex];
                    Positions[vertex] = Move(Positions[vertex]);
                }
                return;
            }
            for (int vertex = 0; vertex < Positions.Length; vertex++)
            {
                float3 source = Positions[vertex];
                float3 moved = Move(source);
                float3 a = Move(source + new float3(Step, 0f, 0f)) - moved;
                float3 b = Move(source + new float3(0f, Step, 0f)) - moved;
                float3 c = Move(source + new float3(0f, 0f, Step)) - moved;
                float3 normal = Normals[vertex];
                float3 turned = normal.x * math.cross(b, c) + normal.y * math.cross(c, a) + normal.z * math.cross(a, b);
                float length = math.length(turned);
                if (length > 1e-20f && math.lengthsq(normal) > 0f) Normals[vertex] = turned / length * math.length(normal);
                float4 tangent = Tangents[vertex];
                float3 along = tangent.x * a + tangent.y * b + tangent.z * c;
                length = math.length(along);
                if (length > 1e-20f && math.lengthsq(tangent.xyz) > 0f) Tangents[vertex] = new float4(along / length * math.length(tangent.xyz), tangent.w);
                Positions[vertex] = moved;
            }
        }
    }
}
