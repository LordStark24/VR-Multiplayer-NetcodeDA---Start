using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    // (see HatHairReaction). What the hat does to a character's hairstyle, per direction on the head. Run
    // once per character, for the hat as it sits now. Two maps, one after the other in Press:
    //
    //   the press   Where the hat covers a direction: the room between the scalp and the hat's inside (less a margin),
    //               and by how much the hairstyle's top reaches past it. That pressing is carried on past every rim
    //               and fades there at a fixed rate, so hair outside a rim is pressed only as far as the hair at the
    //               rim was (a bun below the rim of a cap is not flattened by a limit that belongs to the hair above it).
    //   the limit   How low pressing that is carried on from elsewhere may bring the hairstyle's top on a line (a
    //               height over the scalp). Where the hat covers the line: the room the hat leaves there, at least a
    //               thin layer. From there it rises at the same rate. So hair the hat does not reach is never pressed
    //               lower than the hat's own rim holds the hair at the rim, plus a slope: hair below a rim that is
    //               thinner than that stays as it was made, and none of it ends on the scalp or under the skin
    //               because a thick tail or bun next to it is pressed hard.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairFieldJob : IJob
    {
        // The hat's inside in its as-made frame (infinity or Open = nothing there).
        [ReadOnly] public NativeArray<float> HatRaw;
        [ReadOnly] public NativeArray<float> Scalp;
        // The scalp without the ears: what the hat itself yields to (HatHeadClearanceJob).
        [ReadOnly] public NativeArray<float> Skull;
        [ReadOnly] public NativeArray<float> HairTop;
        public NativeArray<float> Press;
        public HatFrame Frame;
        public float3 Pivot;
        public HatRoom Room;
        public float Fade;
        public int Width;
        public int Height;
        public int PressWidth;
        public int PressHeight;

        public void Execute()
        {
            const float open = 5f;
            int cells = PressWidth * PressHeight;
            var reach = new NativeArray<float>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            bool identity = Frame.RigToHat.Equals(float4x4.identity);
            var lonSin = new NativeArray<float>(PressWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var lonCos = new NativeArray<float>(PressWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < PressWidth; i++)
            {
                float longitude = ((i + 0.5f) / PressWidth - 0.5f) * 2f * math.PI;
                lonSin[i] = math.sin(longitude); lonCos[i] = math.cos(longitude);
            }
            float leastReach = float.PositiveInfinity, mostPress = open;
            for (int j = 0; j < PressHeight; j++)
            {
                float latitude = ((j + 0.5f) / PressHeight - 0.5f) * math.PI;
                float latSin = math.sin(latitude), latCos = math.cos(latitude);
                float v = math.clamp((j + 0.5f) * Height / PressHeight - 0.5f, 0f, Height - 1f);
                for (int i = 0; i < PressWidth; i++)
                {
                    int cell = j * PressWidth + i;
                    float3 direction = new float3(lonSin[i] * latCos, latSin, lonCos[i] * latCos);
                    var at = identity ? Lookup((i + 0.5f) * Width / PressWidth - 0.5f, v) : DirectionLookup.Find(direction, Width, Height);
                    float scalp = DirectionLookup.Read(Scalp, at);
                    reach[cell] = scalp;
                    leastReach = math.min(leastReach, scalp);
                    Press[cell] = 0f;
                    // No limit yet: it comes from the directions the hat covers.
                    Press[cells + cell] = open;
                    float top = DirectionLookup.Read(HairTop, at) - scalp;
                    // Where the hat's inside crosses this line on the head: step along the line until the point's
                    // place in the hat's as-made frame lies on the hat's inside.
                    float radius = scalp + 0.02f, inside = open;
                    float3 hatDirection = direction;
                    if (identity)
                    {
                        inside = DirectionLookup.ReadCovered(HatRaw, at, open);
                        if (inside < open) radius = inside;
                    }
                    else
                        for (int step = 0; step < 3; step++)
                        {
                            float3 made = Frame.ToMade(Pivot + direction * radius) - Pivot;
                            float madeRadius = math.length(made);
                            if (madeRadius < 1e-4f) { inside = open; break; }
                            hatDirection = made / madeRadius;
                            inside = DirectionLookup.ReadCovered(HatRaw, DirectionLookup.Find(hatDirection, Width, Height), open);
                            if (inside >= open) break;
                            radius += (inside - madeRadius) * Frame.Scale;
                        }
                    if (inside >= open) continue;
                    float room = Room.Under(Skull, direction, hatDirection, radius, inside, scalp, Width, Height, out float floor);
                    // The room the hat leaves over the scalp here, hair or no hair on this line: a rim holds the hair
                    // next to it that low and no lower.
                    Press[cells + cell] = math.max(Room.MinGap, floor + room - scalp);
                    if (top > 0f) Press[cell] = math.max(0f, top + (scalp - floor) - room);
                    mostPress = math.max(mostPress, Press[cell]);
                }
            }

            float leastAngle = math.min(math.PI / PressHeight, 2f * math.PI / PressWidth * math.cos((0.5f / PressHeight - 0.5f) * math.PI));
            if (Fade * leastAngle * leastReach >= mostPress) return;

            // Carried on past the rims, fading: each direction takes the most of its own pressing and its neighbours'
            // less what fades on the way, and the least of its own limit and its neighbours' plus the same (two sweeps
            // each way, run twice for the seam in longitude).
            float cellAngle = math.PI / PressHeight;
            for (int sweep = 0; sweep < 2; sweep++)
            {
                for (int j = 0; j < PressHeight; j++)
                {
                    float across = 2f * math.PI / PressWidth * math.cos(((j + 0.5f) / PressHeight - 0.5f) * math.PI);
                    float diagonal = math.sqrt(across * across + cellAngle * cellAngle);
                    for (int n = 0; n < PressWidth + 1; n++)
                    {
                        int i = n % PressWidth, cell = j * PressWidth + i, before = (i + PressWidth - 1) % PressWidth, after = (i + 1) % PressWidth;
                        Carry(cell, j * PressWidth + before, across, reach);
                        if (j == 0) continue;
                        Carry(cell, cell - PressWidth, cellAngle, reach);
                        Carry(cell, (j - 1) * PressWidth + before, diagonal, reach);
                        Carry(cell, (j - 1) * PressWidth + after, diagonal, reach);
                    }
                }
                for (int j = PressHeight - 1; j >= 0; j--)
                {
                    float across = 2f * math.PI / PressWidth * math.cos(((j + 0.5f) / PressHeight - 0.5f) * math.PI);
                    float diagonal = math.sqrt(across * across + cellAngle * cellAngle);
                    for (int n = PressWidth; n >= 0; n--)
                    {
                        int i = n % PressWidth, cell = j * PressWidth + i, before = (i + PressWidth - 1) % PressWidth, after = (i + 1) % PressWidth;
                        Carry(cell, j * PressWidth + after, across, reach);
                        if (j == PressHeight - 1) continue;
                        Carry(cell, cell + PressWidth, cellAngle, reach);
                        Carry(cell, (j + 1) * PressWidth + before, diagonal, reach);
                        Carry(cell, (j + 1) * PressWidth + after, diagonal, reach);
                    }
                }
            }
        }

        DirectionLookup Lookup(float u, float v)
        {
            float fu = math.floor(u), fv = math.floor(v);
            int i0 = (((int)fu % Width) + Width) % Width, i1 = (i0 + 1) % Width;
            int j0 = (int)fv, j1 = math.min(j0 + 1, Height - 1);
            return new DirectionLookup { C00 = j0 * Width + i0, C10 = j0 * Width + i1, C01 = j1 * Width + i0, C11 = j1 * Width + i1, U = u - fu, V = v - fv };
        }

        void Carry(int cell, int neighbour, float angle, in NativeArray<float> reach)
        {
            int cells = PressWidth * PressHeight;
            float fade = Fade * angle * reach[cell];
            float carried = Press[neighbour] - fade;
            if (carried > Press[cell]) Press[cell] = carried;
            float limit = Press[cells + neighbour] + fade;
            if (limit < Press[cells + cell]) Press[cells + cell] = limit;
        }
    }

    // (see HatHairReaction). Hair under a brim or a visor is not hair through the hat. Seen from the skull's
    // middle, a line to a point that hangs under a brim, outside the crown, crosses the crown's wall first, so by its
    // line alone the point lies past the hat's inside and would be pulled in towards the head (a dent, bare skin under
    // the brim). The hat seen from above in its as-made frame tells the two apart: a point past the hat's inside with
    // hat over it, clear of it, is sheltered and not pressed; one with nothing over it, or the hat right on it, is.
    // Used only with the lab switch HatHairReaction.LabBrim = 1 (2026-11-19): it also shelters hair beside a crown's
    // wall (a cell on the wall holds the crown's top), so hair came through crown walls. Not a rule yet.
    internal struct HatOverhead
    {
        public const int Cells = 192;
        public const float Half = 0.32f;
        // From fully pressed (the hat this close over the point) to not pressed at all (this far or farther).
        public const float Near = 0.005f, Far = 0.015f;
        // The highest hat surface over each cell (y over the pivot, as-made frame); empty: no sheltering.
        [ReadOnly] public NativeArray<float> Map;
        public float4x4 ToMade;
        public float3 Pivot;

        // 0: not sheltered (pressed as before); 1: sheltered (left as made).
        public float Shelter(float3 inRig)
        {
            if (Map.Length != Cells * Cells) return 0f;
            float3 made = math.transform(ToMade, inRig) - Pivot;
            float size = 2f * Half / Cells;
            int x = (int)math.floor((made.x + Half) / size), z = (int)math.floor((made.z + Half) / size);
            if (x < 0 || z < 0 || x >= Cells || z >= Cells) return 0f;
            float over = Map[z * Cells + x];
            if (float.IsNegativeInfinity(over)) return 0f;
            return math.saturate((over - made.y - Near) / (Far - Near));
        }
    }

    // (see HatHairReaction). A hat's crown is a bowl turned over the head, and hair leaves it through its
    // opening: the rim, the lower edge of the band all the way round (on a cap the lower edge of the crown, the strap
    // included). A hair point is in the hat only above the rim at its side of the head, measured in the hat's own frame
    // as worn, so the rim tilts with the hat. A point below the rim has come out through the opening: the press and the
    // surface pass leave it alone, whatever its line from the skull's middle crosses (a line to hair that hangs under a
    // tipped brim crosses the crown's wall first and took it for hair through the hat: bare skin under the brim).
    // The rim is found from the hat itself (HatHairReaction.AddRim): per direction around the hat's turn axis, the
    // lowest of the hat's faces that lie on the head, as HatFit finds its band.
    // On by default since 2026-11-19 (the requester's decision); lab switch HatHairReaction.LabRim = 1 turns it off.
    // Known leftover: hair below the rim that comes up through a brim is left through it.
    // The band (2026-11-24): a hat worn tipped forward or pulled down brings the front of its brim down below the rim (a
    // snap brim droops in front). A fringe strand pressed in under the band then kept its lower end out past the band,
    // in or over the brim, and the strand between showed on the band: a tip of hair. Under such a hat
    // (HatHairReaction.BandRule), below the rim is out through the opening only under the hat's lowest flat face (a
    // brim, a visor): a point below the rim that lies over that face is in the hat as before (eased in over Soft from
    // the face up), so the surface pass takes the strand in under the band. Hair under the brim is left as it was; any
    // other hat, or a brimmed hat worn straight, back or up, has no such map and keeps every mesh it had.
    internal struct HatRim
    {
        public const int Slices = 64;
        // From judged as before (at the rim) to left alone (this far below it, metres).
        public const float Soft = 0.005f;
        // Per slice around the turn axis (from -pi to pi), the rim's height over the pivot; empty: no rim rule.
        [ReadOnly] public NativeArray<float> Heights;
        // The hat seen from below in its as-made frame (HatOverhead's grid, HatHairReaction.Field.Under of the full-detail
        // hat): per cell, the height of the lowest flat face over it; empty: no band rule.
        [ReadOnly] public NativeArray<float> Under;
        public float4x4 ToMade;
        public float3 Pivot;
        // From the hat's as-made frame to the turn axis's frame (y along the axis).
        public quaternion ToAxis;

        // 1: above the rim, in the hat (judged as before); 0: below it by Soft or more, out through the opening.
        public float Inside(float3 inRig)
        {
            if (Heights.Length != Slices) return 1f;
            float3 local = math.mul(ToAxis, math.transform(ToMade, inRig) - Pivot);
            float at = (math.atan2(local.x, local.z) + math.PI) / (2f * math.PI) * Slices - 0.5f;
            int s0 = (int)math.floor(at);
            float rim = math.lerp(Heights[(s0 + Slices) % Slices], Heights[(s0 + 1 + Slices) % Slices], at - s0);
            float inside = math.saturate((local.y - rim + Soft) / Soft);
            if (inside >= 1f || Under.Length != HatOverhead.Cells * HatOverhead.Cells) return inside;
            // Over the brim, not under it: in the hat (see the band, above).
            float3 made = math.transform(ToMade, inRig) - Pivot;
            float size = 2f * HatOverhead.Half / HatOverhead.Cells;
            int x = (int)math.floor((made.x + HatOverhead.Half) / size), z = (int)math.floor((made.z + HatOverhead.Half) / size);
            if (x < 0 || z < 0 || x >= HatOverhead.Cells || z >= HatOverhead.Cells) return inside;
            float under = Under[z * HatOverhead.Cells + x];
            if (math.isinf(under)) return inside;
            return math.max(inside, math.saturate((made.y - under) / Soft));
        }
    }

    // (see HatHairReaction). The room hair has under the hat on one line from the skull's middle: from the
    // floor to the hat's inside, less a margin. The floor is the scalp. Where the hat leaves less than the thinnest
    // layer, the hair keeps what the hat really leaves once it has yielded to the head (the hat's inside on that line
    // is lifted the way the hat itself is lifted): a full thin layer (MinGap) under a hat with room, less under a hat
    // that sits closer (down to MinLayer, so the hair never reaches through it), and a full thin layer again where the
    // hat has sunk under the skin and covers nothing.
    // One more case: a hat pushed down over an ear. The hat does not yield to ears, so there its inside lies under the
    // ear's skin but over the skull. Hair cannot lie between the two; left on the ear it would show on the outside of
    // the hat. There the floor drops from the ear to the skull, and the hair goes under the hat with it.
    internal struct HatRoom
    {
        public float Margin;
        public float MinGap;
        public float MinLayer;
        // Measuring only (HatHairReaction.LabKeepFloor): the floor never drops under the scalp.
        // One byte, as a job lays it out; said outright so the direct call (HatMapsDirect) may take the struct.
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)] public bool KeepFloor;
        // How the hat yields to the head, to know where its inside really ends up.
        public HatYield Yield;

        // direction, wornRadius: the line on the head and where the hat's inside crosses it (as the hat style puts it).
        // hatDirection, inside: the same in the hat's as-made frame. skull: the scalp without the ears.
        // floor: what the hair is pressed towards on this line (the scalp, or lower under a hat that is under an ear).
        public float Under(in NativeArray<float> skull, float3 direction, float3 hatDirection, float wornRadius, float inside, float scalp, int width, int height, out float floor)
        {
            floor = scalp;
            float room = wornRadius - Margin - scalp;
            if (room >= MinGap) return room;
            float bone = DirectionLookup.Read(skull, DirectionLookup.Find(direction, width, height));
            float lift = Yield.Lift(bone + Yield.Clearance - wornRadius)
                - Yield.Lift(DirectionLookup.Read(skull, DirectionLookup.Find(hatDirection, width, height)) + Yield.Clearance - inside);
            float hat = wornRadius + math.max(lift, 0f);
            floor = math.min(scalp, math.max(bone, hat - Margin - MinGap));
            if (KeepFloor) floor = scalp;
            float gap = hat - floor;
            float thinnest = gap < 0f ? math.lerp(MinLayer, MinGap, math.saturate(-gap / MinGap)) : math.clamp(gap - Margin, MinLayer, MinGap);
            return math.max(wornRadius - Margin - floor, thinnest);
        }
    }

    // (see HatHairReaction). Presses one hair part's vertices to the head's side of the hat, in the part's own
    // vertex space, after its baked shape keys and before it is copied into the group's mesh.
    //
    // Per vertex, along its line from the middle of the skull: how high it sits above the scalp, how high the hairstyle
    // reaches there, and how far the hairstyle's top is pressed down on that line: by the hat's own inside where the
    // hat covers the line (this LOD level's hat), and by what is carried on past the rims, down to that pressing's
    // limit and no lower (HatHairFieldJob). The outer shell of the hairstyle moves down in one piece, so its strands
    // keep their relief; the hair between that shell and the kept part of the room is squeezed evenly into what is
    // left, so layers keep their order.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairReactionJob : IJob
    {
        public NativeArray<float3> Positions;
        // What the part's live shape keys add at the character's values (cloth hair keeps its keys live); empty: nothing.
        [ReadOnly] public NativeArray<float3> LiveOffsets;
        // HatHairFieldJob's two maps, one after the other: the press carried on, and its limit.
        [ReadOnly] public NativeArray<float> Press;
        // The hat's inside in its as-made frame (infinity = nothing there), from this level's hat mesh.
        [ReadOnly] public NativeArray<float> HatRaw;
        [ReadOnly] public NativeArray<float> Scalp;
        // The scalp without the ears: what the hat itself yields to (HatHeadClearanceJob).
        [ReadOnly] public NativeArray<float> Skull;
        [ReadOnly] public NativeArray<float> HairTop;
        public float4x4 SourceToRig;
        public float4x4 RigToSource;
        public HatFrame Frame;
        public HatRoom Room;
        public float3 Pivot;
        public float Keep;
        public float MinLayer;
        public float Shell;
        public float Open;
        public int Width;
        public int Height;
        public int PressWidth;
        public int PressHeight;
        // Per vertex, how firmly the hat holds the hair there (0 free, 1 held): the hairstyle is pressed down on that
        // line by HeldOver or more. Held hair is made to move with the head (HatHeldWeightsJob). Empty: not wanted.
        public NativeArray<float> Hold;
        public float HeldOver;
        // The part's positions before the pressing, for its normals afterwards (HatHairNormalsJob). Empty: not wanted.
        public NativeArray<float3> Before;
        // Hair under a brim or visor is left alone (see HatOverhead).
        public HatOverhead Overhead;
        // Hair below the hat's rim is out through its opening and left alone (see HatRim).
        public HatRim Rim;
        // Measuring only (HatHairReaction.LabFloor): the scalp map is read this much higher (metres).
        public float FloorLift;

        public void Execute()
        {
            bool live = LiveOffsets.Length == Positions.Length;
            bool holds = Hold.Length == Positions.Length;
            bool keeps = Before.Length == Positions.Length;
            for (int vertex = 0; vertex < Positions.Length; vertex++)
            {
                if (holds) Hold[vertex] = 0f;
                float3 baked = Positions[vertex];
                if (keeps) Before[vertex] = baked;
                float3 shaped = live ? baked + LiveOffsets[vertex] : baked;
                float3 inRig = math.transform(SourceToRig, shaped);
                float3 fromPivot = inRig - Pivot;
                float radius = math.length(fromPivot);
                if (radius < 1e-4f) continue;
                float3 direction = fromPivot / radius;

                var at = DirectionLookup.Find(direction, Width, Height);
                float floor = DirectionLookup.Read(Scalp, at) + FloorLift;
                float hairTop = DirectionLookup.Read(HairTop, at);
                float height = radius - floor;
                float top = math.max(hairTop - floor, height);
                // Carried on from the hair the hat presses nearby, and how low that may bring the hairstyle's top here.
                var coarse = DirectionLookup.Find(direction, PressWidth, PressHeight);
                float carried = DirectionLookup.Read(Press, coarse);
                float limit = DirectionLookup.Read(Press, coarse, PressWidth * PressHeight);
                // The hat's own inside on this line, where it covers it: what the hat itself asks for.
                float own = 0f;
                bool past = true;
                float3 inHat = Frame.ToMade(inRig) - Pivot;
                float hatRadius = math.length(inHat);
                if (hatRadius > 1e-4f)
                {
                    float3 hatDirection = inHat / hatRadius;
                    float inside = DirectionLookup.ReadCovered(HatRaw, DirectionLookup.Find(hatDirection, Width, Height), Open);
                    if (inside < Open)
                    {
                        past = hatRadius > inside;
                        float under = Room.Under(Skull, direction, hatDirection, radius - (hatRadius - inside) * Frame.Scale, inside, floor, Width, Height, out float lowered);
                        if (lowered < floor)
                        {
                            // Under a hat that is under an ear: everything is measured from the skull there.
                            carried += floor - lowered;
                            limit += floor - lowered;
                            floor = lowered;
                            height = radius - floor;
                            top = math.max(hairTop - floor, height);
                        }
                        own = top - under;
                    }
                }
                // What the hat itself asks for on this line; more where pressing is carried on to here from next to
                // it, but that never brings the hairstyle's top under its limit. Hair the hat does not touch, thinner
                // than the limit, is left exactly as it was made.
                float press = math.max(own, math.min(carried, top - limit));
                if (press <= 0f) continue;
                // Past the hat's inside on its line but under a brim or visor, clear of it: not through the hat.
                if (past) press *= 1f - Overhead.Shelter(inRig);
                // Below the hat's rim: out through its opening, not in the hat.
                press *= Rim.Inside(inRig);
                if (press <= 0f) continue;
                float room = math.max(top - press, MinLayer);
                if (top <= room) continue;
                if (holds) Hold[vertex] = math.saturate(press / HeldOver);
                float kept = Keep * room;
                if (height <= kept) continue;
                // The outer shell keeps its shape (as much of it as the room has space for); what lies under it is
                // squeezed between the kept part and the shell.
                float shell = math.min(Shell, 0.6f * (room - kept));
                float depth = top - height;
                float pressed = depth <= shell ? room - depth : kept + (height - kept) * (room - shell - kept) / (top - shell - kept);
                float3 moved = inRig + direction * (pressed - height);
                Positions[vertex] = baked + (math.transform(RigToSource, moved) - shaped);
            }
        }
    }

    // (see HatHairReaction.FreeFor and PiecesFor). Points of pieces that stand off the head are put back where
    // they were before the press and the surface pass, and the hat does not hold them: they keep their bones and cloth.
    // Per free group, as the hat decides (PiecesFor): a group the hat hides, or comes down on and cannot let slide clear,
    // stays pressed (and held); a group the hat comes down on may be slid along the head as one piece (Turn about Pivot,
    // then Shift, in the rig); as made otherwise. (Press between 0 and 1 only in the lab's round-4 state.)
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairFreeJob : IJob
    {
        public NativeArray<float3> Positions;
        public NativeArray<float3> Before;
        [ReadOnly] public NativeArray<float> Free;
        public NativeArray<float> Hold;
        // Per point its group (-1: none); per group how far it is pressed, and its slide. Empty: every group as made.
        [ReadOnly] public NativeArray<int> Group;
        [ReadOnly] public NativeArray<float> GroupPress;
        [ReadOnly] public NativeArray<float3> GroupShift;
        [ReadOnly] public NativeArray<quaternion> GroupTurn;
        // Per group, 1: already moved before the press (HatHairLowJob); empty: none.
        [ReadOnly] public NativeArray<byte> GroupLow;
        [ReadOnly] public NativeArray<float3> LiveOffsets;
        public float4x4 SourceToRig, RigToSource;
        public float3 Pivot;
        public bool BeforeContact;

        public void Execute()
        {
            if (Before.Length != Positions.Length || Free.Length != Positions.Length) return;
            if (BeforeContact) Before.CopyFrom(Positions);
            bool lows = GroupLow.Length == GroupPress.Length;
            bool holds = !BeforeContact && Hold.Length == Positions.Length;
            bool cases = Group.Length == Positions.Length && GroupPress.Length > 0 && GroupShift.Length == GroupPress.Length && GroupTurn.Length == GroupPress.Length;
            bool live = LiveOffsets.Length == Positions.Length;
            for (int v = 0; v < Positions.Length; v++)
            {
                if (Free[v] <= 0f) continue;
                float3 made = Before[v];
                float press = 0f;
                int g = cases ? Group[v] : -1;
                if (g >= 0 && g < GroupPress.Length)
                {
                    press = GroupPress[g];
                    float3 shift = GroupShift[g];
                    quaternion turn = GroupTurn[g];
                    if ((math.lengthsq(shift) > 0f || turn.value.w < 1f) && !(lows && GroupLow[g] != 0))
                    {
                        float3 shaped = live ? made + LiveOffsets[v] : made;
                        float3 inRig = math.transform(SourceToRig, shaped);
                        float3 slid = Pivot + math.mul(turn, inRig - Pivot) + shift;
                        made += math.transform(RigToSource, slid) - shaped;
                    }
                }
                float3 target = math.lerp(made, Positions[v], press);
                Positions[v] = math.lerp(Positions[v], target, Free[v]);
                if (holds) Hold[v] *= 1f - Free[v] * (1f - press);
            }
        }
    }

    // (see HatHairReaction.PieceLow). A hanging piece the hat comes down on is moved to its place on the path to
    // its low place before the press (Turn about Pivot, then Shift, in the rig), its normals and tangents turned with it,
    // so that what of it lies under the hat there is pressed like lying hair; the free job then leaves the rest as moved.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairLowJob : IJob
    {
        public NativeArray<float3> Positions;
        public NativeArray<float3> Normals;
        public NativeArray<float4> Tangents;
        [ReadOnly] public NativeArray<int> Group;
        [ReadOnly] public NativeArray<byte> GroupLow;
        [ReadOnly] public NativeArray<float3> GroupShift;
        [ReadOnly] public NativeArray<quaternion> GroupTurn;
        [ReadOnly] public NativeArray<float3> LiveOffsets;
        public float4x4 SourceToRig, RigToSource;
        public float3 Pivot;

        public void Execute()
        {
            if (Group.Length != Positions.Length || GroupShift.Length != GroupLow.Length || GroupTurn.Length != GroupLow.Length) return;
            bool live = LiveOffsets.Length == Positions.Length;
            bool normals = Normals.Length == Positions.Length, tangents = Tangents.Length == Positions.Length;
            var toRig = new float3x3(SourceToRig.c0.xyz, SourceToRig.c1.xyz, SourceToRig.c2.xyz);
            var toSource = new float3x3(RigToSource.c0.xyz, RigToSource.c1.xyz, RigToSource.c2.xyz);
            for (int v = 0; v < Positions.Length; v++)
            {
                int g = Group[v];
                if (g < 0 || g >= GroupLow.Length || GroupLow[g] == 0) continue;
                quaternion turn = GroupTurn[g];
                float3 shaped = live ? Positions[v] + LiveOffsets[v] : Positions[v];
                float3 inRig = math.transform(SourceToRig, shaped);
                float3 moved = Pivot + math.mul(turn, inRig - Pivot) + GroupShift[g];
                Positions[v] += math.transform(RigToSource, moved) - shaped;
                if (normals) Normals[v] = math.normalizesafe(math.mul(toSource, math.mul(turn, math.mul(toRig, Normals[v]))));
                if (tangents) Tangents[v] = new float4(math.normalizesafe(math.mul(toSource, math.mul(turn, math.mul(toRig, Tangents[v].xyz)))), Tangents[v].w);
            }
        }
    }

    // (see HatHairReaction). Pressed hair is lit as the shape it now has. A vertex's normal is turned by the
    // same turn its surface made: from the normal the mesh's own faces gave it before the pressing to the one they give
    // it after. The offset an artist put between a hair's shading normal and its faces is kept that way, and hair that
    // did not move keeps its normal exactly.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairNormalsJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Before;
        [ReadOnly] public NativeArray<float3> After;
        [ReadOnly] public NativeArray<int> Indices;
        public NativeArray<float3> Normals;
        public NativeArray<float4> Tangents;

        public void Execute()
        {
            int count = After.Length;
            if (Before.Length != count || Normals.Length != count) return;
            var was = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            var now = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            var moved = new NativeArray<bool>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            for (int t = 0; t + 2 < Indices.Length; t += 3)
            {
                int a = Indices[t], b = Indices[t + 1], c = Indices[t + 2];
                bool changed = math.distancesq(Before[a], After[a]) > 1e-12f || math.distancesq(Before[b], After[b]) > 1e-12f || math.distancesq(Before[c], After[c]) > 1e-12f;
                // Faces weigh in by their area, before and after.
                float3 faceWas = math.cross(Before[b] - Before[a], Before[c] - Before[a]);
                float3 faceNow = math.cross(After[b] - After[a], After[c] - After[a]);
                was[a] += faceWas; was[b] += faceWas; was[c] += faceWas;
                now[a] += faceNow; now[b] += faceNow; now[c] += faceNow;
                if (changed) { moved[a] = true; moved[b] = true; moved[c] = true; }
            }
            bool tangents = Tangents.Length == count;
            for (int v = 0; v < count; v++)
            {
                if (!moved[v]) continue;
                float lengthWas = math.length(was[v]), lengthNow = math.length(now[v]);
                if (lengthWas < 1e-12f || lengthNow < 1e-12f) continue;
                float3 from = was[v] / lengthWas, to = now[v] / lengthNow;
                float cosine = math.dot(from, to);
                // The same way, or flipped right over (a face turned inside out by the squeeze): leave the normal.
                if (cosine > 0.99999f || cosine < -0.9f) continue;
                float3 axis = math.cross(from, to);
                quaternion turn = math.normalize(new quaternion(axis.x, axis.y, axis.z, 1f + cosine));
                Normals[v] = math.normalize(math.rotate(turn, Normals[v]));
                if (tangents)
                {
                    float4 tangent = Tangents[v];
                    Tangents[v] = new float4(math.rotate(turn, tangent.xyz), tangent.w);
                }
            }
        }
    }

    // (see HatHairReaction). Where the worn hat sits: from a point on the head (rig space) into the hat's
    // as-made frame, where its maps were measured. Everything the hair asks about the hat goes through ToMade. Today
    // that is one matrix, the hat style; a hat that is fitted to the head and no longer one rigid matrix replaces it here.
    //
    // A fitted hat (HatFit) is not one rigid matrix. For it the maps are measured on the hat as it is worn (its own
    // points moved by the fit, HatPlacedPointsJob), and this frame is then the identity: the hair reads the hat where
    // it really is, lift and bending included, with nothing to map back.
    internal struct HatFrame
    {
        public float4x4 RigToHat;
        // A length on the hat as made, on the head (the hat's size).
        public float Scale;

        public float3 ToMade(float3 rig) => math.transform(RigToHat, rig);

        public static HatFrame From(float4x4 rigToHat) => new HatFrame { RigToHat = rigToHat, Scale = 1f / math.max(1e-6f, math.pow(math.abs(math.determinant((float3x3)rigToHat)), 1f / 3f)) };
    }

    // (see HatHairReaction). The hair's surface stays inside the hat, not only its points. A hair triangle with
    // one corner pressed under a crown and another free below a brim can still cut through the cloth between them:
    // through the corner where brim meets crown, through a dent in a crown, through the flat face of a reduced hat. So
    // points all over each triangle near the hat (its corners, edges and inside) are tested against the hat's inside,
    // and where one lies outside, the triangle's corners are moved towards the skull, each by its share, until it does
    // not. Never below the thin layer on the scalp. Not along a hat's free edges (HatHard leaves them out).
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairSurfaceJob : IJob
    {
        public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> LiveOffsets;
        // The part's triangles, three source vertices each.
        [ReadOnly] public NativeArray<int> Indices;
        [ReadOnly] public NativeArray<float> HatHard;
        [ReadOnly] public NativeArray<float> Scalp;
        // The scalp without the ears: the floor under a hat that has gone under an ear (see HatRoom).
        [ReadOnly] public NativeArray<float> Skull;
        public float4x4 SourceToRig;
        public float4x4 RigToSource;
        public HatFrame Frame;
        public float3 Pivot;
        public float Margin;
        public float MinLayer;
        public float Step;
        public float Open;
        public int Rounds;
        public int Width;
        public int Height;
        // Vertices this pass moves are held by the hat too (see HatHairReactionJob.Hold). Empty: not wanted.
        public NativeArray<float> Hold;
        public float HeldOver;
        // Hair under a brim or visor is left alone (see HatOverhead).
        public HatOverhead Overhead;
        // Hair below the hat's rim is out through its opening and left alone (see HatRim).
        public HatRim Rim;
        // Only the corners whose own line the hat covers are pushed (HatHairReaction.LabEdgePush = 0, the default).
        public bool OnlyCovered;

        public void Execute()
        {
            int count = Positions.Length, triangles = Indices.Length / 3;
            if (count == 0 || triangles == 0) return;
            bool live = LiveOffsets.Length == count;
            var rig = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var start = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var covered = new NativeArray<bool>(count, Allocator.Temp, NativeArrayOptions.ClearMemory);
            // How far each point is in the hat (HatRim), where it was made: one below the rim is never pushed.
            var inHat = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int v = 0; v < count; v++)
            {
                float3 shaped = live ? Positions[v] + LiveOffsets[v] : Positions[v];
                rig[v] = math.transform(SourceToRig, shaped);
                start[v] = math.length(rig[v] - Pivot);
                covered[v] = Inside(rig[v]) < Open;
                inHat[v] = Rim.Inside(rig[v]);
            }
            // Only triangles with a corner in a direction the hat covers can cross it.
            var near = new NativeArray<int>(triangles, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            int nearCount = 0;
            for (int t = 0; t < triangles; t++)
                if (covered[Indices[t * 3]] || covered[Indices[t * 3 + 1]] || covered[Indices[t * 3 + 2]]) near[nearCount++] = t;

            for (int round = 0; round < Rounds && nearCount > 0; round++)
            {
                int kept = 0;
                for (int n = 0; n < nearCount; n++)
                {
                    int t = near[n];
                    int a = Indices[t * 3], b = Indices[t * 3 + 1], c = Indices[t * 3 + 2];
                    float longest = math.max(math.distance(rig[a], rig[b]), math.max(math.distance(rig[b], rig[c]), math.distance(rig[c], rig[a])));
                    int steps = math.clamp((int)math.ceil(longest / Step), 1, 6);
                    bool crossed = false;
                    for (int i = 0; i <= steps; i++)
                        for (int j = 0; i + j <= steps; j++)
                        {
                            float u = i / (float)steps, w = j / (float)steps, first = 1f - u - w;
                            float3 point = rig[a] * first + rig[b] * u + rig[c] * w;
                            float excess = Excess(point);
                            if (excess <= 0f) continue;
                            crossed = true;
                            // Only corners that are themselves under the hat are pushed: a corner outside it (a fringe
                            // strand's lower end) stays, so a strand does not get a step on the hat's edge line.
                            float ma = OnlyCovered && !covered[a] ? 0f : 1f, mb = OnlyCovered && !covered[b] ? 0f : 1f, mc = OnlyCovered && !covered[c] ? 0f : 1f;
                            float weights = ma * first * first + mb * u * u + mc * w * w;
                            if (weights < 1e-6f) continue;
                            float share = excess / weights;
                            Push(ref rig, a, share * first * inHat[a] * ma);
                            Push(ref rig, b, share * u * inHat[b] * mb);
                            Push(ref rig, c, share * w * inHat[c] * mc);
                        }
                    // A triangle that crossed is looked at again next round; one that did not is done unless a
                    // neighbour moves it, which the next round of its neighbours covers well enough.
                    if (crossed) near[kept++] = t;
                }
                nearCount = kept;
            }

            bool holds = Hold.Length == count;
            for (int v = 0; v < count; v++)
            {
                float moved = start[v] - math.length(rig[v] - Pivot);
                if (moved <= 1e-6f) continue;
                float3 baked = Positions[v];
                float3 shaped = live ? baked + LiveOffsets[v] : baked;
                Positions[v] = baked + (math.transform(RigToSource, rig[v]) - shaped);
                if (holds) Hold[v] = math.max(Hold[v], math.saturate(moved / HeldOver));
            }
        }

        // The hat's inside on the point's line, in the hat's as-made frame; Open where the hat does not cover it.
        float Inside(float3 point)
        {
            float3 made = Frame.ToMade(point) - Pivot;
            float radius = math.length(made);
            return radius < 1e-4f ? Open : DirectionLookup.ReadCovered(HatHard, DirectionLookup.Find(made / radius, Width, Height), Open);
        }

        // How far outside the hat's inside the point lies, on the head (metres); 0 or less: inside, or not covered.
        float Excess(float3 point)
        {
            float3 made = Frame.ToMade(point) - Pivot;
            float radius = math.length(made);
            if (radius < 1e-4f) return 0f;
            float inside = DirectionLookup.ReadCovered(HatHard, DirectionLookup.Find(made / radius, Width, Height), Open);
            if (inside >= Open) return 0f;
            float excess = (radius - (inside - Margin)) * Frame.Scale;
            return excess <= 0f ? excess : excess * (1f - Overhead.Shelter(point)) * Rim.Inside(point);
        }

        // Moves a vertex towards the skull's middle, never below the thin layer on the scalp.
        void Push(ref NativeArray<float3> rig, int vertex, float amount)
        {
            if (amount <= 0f) return;
            float3 from = rig[vertex] - Pivot;
            float radius = math.length(from);
            if (radius < 1e-4f) return;
            float3 direction = from / radius;
            var at = DirectionLookup.Find(direction, Width, Height);
            float floor = DirectionLookup.Read(Scalp, at);
            float3 made = Frame.ToMade(rig[vertex]) - Pivot;
            float madeRadius = math.length(made);
            if (madeRadius > 1e-4f)
            {
                float inside = DirectionLookup.ReadCovered(HatHard, DirectionLookup.Find(made / madeRadius, Width, Height), Open);
                float hat = radius - (madeRadius - inside) * Frame.Scale;
                if (inside < Open && hat - Margin < floor + MinLayer) floor = math.min(floor, math.max(DirectionLookup.Read(Skull, at), hat - Margin - MinLayer));
            }
            floor += MinLayer;
            float moved = math.max(radius - amount, math.min(radius, floor));
            rig[vertex] = Pivot + direction * moved;
        }
    }

    // (see HatHairReaction.SkinLayer). Skin never shows through pressed hair. The press and the surface pass
    // hold hair points a thin layer over the scalp, but a hair triangle is flat: one 3 to 4 cm wide with its corners
    // just over the round skull dips 1 to 2 mm under it in its middle, and the floor a hat pushed over an ear drops to
    // (the skull without the ears) also lies a little under the round back of the head. So the last pass holds the hair's
    // surface, points all over each triangle the press moved, at least SkinLayer over the scalp, moving the triangle's
    // corners outwards by their share. It wins over the hold under the hat: where a hat leaves less room than that,
    // the hat sinks into the hair. Never higher than that spot of hair was made, and never over an ear the hat is
    // pushed down over (where the scalp stands far off the skull, the floor stays the skull's).
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHairSkinJob : IJob
    {
        public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> LiveOffsets;
        // The part's positions before the press (HatHairReactionJob.Before).
        [ReadOnly] public NativeArray<float3> Before;
        [ReadOnly] public NativeArray<int> Indices, Weld, Groups;
        [ReadOnly] public NativeArray<float> Free, GroupPress;
        [ReadOnly] public NativeArray<float> Scalp;
        [ReadOnly] public NativeArray<float> Skull;
        // The worn hat's cloth by direction, or empty. Where it is given, hair is left as the pass before made it wherever
        // the cloth lies within Room over the height the hair would be lifted to: under cloth that lies on the head the skin
        // cannot show, and hair lifted there comes out through the hat (a fringe, most of all). Under a brim or a loose
        // crown the cloth stands off, the skin can be seen from the side, and the hair is lifted over it as anywhere else.
        [ReadOnly] public NativeArray<float> Hat;
        public float Open, Room;
        public float4x4 SourceToRig;
        public float4x4 RigToSource;
        public float3 Pivot;
        public float Layer;
        // From this far (metres) between scalp and skull, more than the skull's own round shape gives, the scalp is a
        // feature on the skull (an ear) and the floor is the skull's; fully from Feature + FeatureSoft.
        public float Feature, FeatureSoft;
        public float Step;
        public int Rounds;
        public int Width, Height;

        public void Execute()
        {
            int count = Positions.Length, triangles = Indices.Length / 3;
            if (count == 0 || triangles == 0 || Before.Length != count) return;
            using var rig = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var made = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var moved = new NativeArray<bool>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var start = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var vertices = new NativeArray<int>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var near = new NativeArray<int>(triangles, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            Guard(rig, made, moved, start, vertices, near);
        }

        void Guard(NativeArray<float3> rig, NativeArray<float3> made, NativeArray<bool> moved,
            NativeArray<float3> start, NativeArray<int> vertices, NativeArray<int> near)
        {
            int count = rig.Length;
            bool live = LiveOffsets.Length == count;
            for (int v = 0; v < count; v++)
            {
                float3 offset = live ? LiveOffsets[v] : float3.zero;
                rig[v] = math.transform(SourceToRig, Positions[v] + offset);
                start[v] = rig[v];
                made[v] = math.transform(SourceToRig, Before[v] + offset);
                float pressable = Pressable(v);
                moved[v] = pressable > 0f && math.distancesq(rig[v], made[v]) > 1e-10f;
                int first = Weld[v];
                vertices[v] = math.all(start[v] == start[first]) && math.all(made[v] == made[first]) && pressable == Pressable(first) ? first : v;
            }
            int nearCount = 0;
            for (int t = 0; t < near.Length; t++)
                if (moved[Indices[t * 3]] || moved[Indices[t * 3 + 1]] || moved[Indices[t * 3 + 2]]) near[nearCount++] = t;
            bool any = false;
            for (int round = 0; round < Rounds && nearCount > 0; round++)
            {
                int kept = 0;
                for (int n = 0; n < nearCount; n++)
                {
                    int t = near[n];
                    int a = vertices[Indices[t * 3]], b = vertices[Indices[t * 3 + 1]], c = vertices[Indices[t * 3 + 2]];
                    var pressable = new float3(Pressable(a), Pressable(b), Pressable(c));
                    float longest = math.max(math.distance(rig[a], rig[b]), math.max(math.distance(rig[b], rig[c]), math.distance(rig[c], rig[a])));
                    int steps = math.clamp((int)math.ceil(longest / Step), 1, 10);
                    bool lifted = false;
                    for (int i = 0; i <= steps; i++)
                        for (int j = 0; i + j <= steps; j++)
                        {
                            float u = i / (float)steps, w = j / (float)steps;
                            var bary = new float3(1f - u - w, u, w);
                            var lift = bary * pressable;
                            if (!math.any(lift > 0f)) continue;
                            var from = rig[a] * bary.x + rig[b] * bary.y + rig[c] * bary.z - Pivot;
                            var was = made[a] * bary.x + made[b] * bary.y + made[c] * bary.z - Pivot;
                            float radiusSq = math.lengthsq(from), madeSq = math.lengthsq(was);
                            if (radiusSq < 1e-8f || radiusSq >= madeSq) continue;
                            float radius = math.sqrt(radiusSq);
                            var at = DirectionLookup.Find(from / radius, Width, Height);
                            float scalp = DirectionLookup.Read(Scalp, at);
                            float off = scalp - DirectionLookup.Read(Skull, at);
                            float floor = scalp - off * math.smoothstep(Feature, Feature + FeatureSoft, off);
                            float want = math.min(floor + Layer, math.sqrt(madeSq));
                            if (Hat.Length != 0 && DirectionLookup.ReadCovered(Hat, at, Open) < want + Room) continue;
                            want -= radius;
                            if (want <= 1e-5f) continue;
                            lifted = true;
                            lift *= want / math.max(1f / 3f, math.dot(bary, lift));
                            Lift(rig, a, lift.x);
                            Lift(rig, b, lift.y);
                            Lift(rig, c, lift.z);
                        }
                    if (lifted) near[kept++] = t;
                    any |= lifted;
                }
                nearCount = kept;
            }
            if (!any) return;
            for (int v = 0; v < count; v++)
            {
                var position = rig[vertices[v]];
                if (math.distancesq(position, start[v]) <= 1e-12f) continue;
                float3 offset = live ? LiveOffsets[v] : float3.zero;
                Positions[v] = math.transform(RigToSource, position) - offset;
            }
        }

        float Pressable(int vertex) => HatHairContactJob.PressableShare(vertex, Free, Groups, GroupPress);

        void Lift(NativeArray<float3> rig, int vertex, float amount)
        {
            if (amount <= 0f) return;
            float3 from = rig[vertex] - Pivot;
            float radius = math.length(from);
            if (radius < 1e-4f) return;
            rig[vertex] = Pivot + from / radius * (radius + amount);
        }
    }

    // How the hat yields to the head (see HatHeadClearanceJob): how far a point of the hat is lifted when it sits a
    // given distance under the clearance over the skull.
    // (HatFit). Points of the hat as made (rig space at bind time) moved to where the fit puts the hat,
    // for the maps of the worn hat's inside.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatPlacedPointsJob : IJob
    {
        public HatFitMap Map;
        public NativeArray<float3> Points;

        public void Execute()
        {
            for (int point = 0; point < Points.Length; point++) Points[point] = Map.Placed(Points[point]);
        }
    }

    // The Burst twin of DirectionGrid.Cast for first hits. The map of a fitted hat is cast anew for every hat style
    // value, so while a hat is dragged it runs at every step and for every LOD level.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatCastJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Points;
        [ReadOnly] public NativeArray<int> Triangles;
        // Per cell of the map: its direction, and the distance under which a hit does not count.
        [ReadOnly] public NativeArray<float3> Directions;
        [ReadOnly] public NativeArray<float> AtLeast;
        public NativeArray<float> Grid;
        public float3 Center;
        public int Width, Height;

        public void Execute()
        {
            for (int t = 0; t + 2 < Triangles.Length; t += 3)
            {
                float3 a = Points[Triangles[t]] - Center, b = Points[Triangles[t + 1]] - Center, c = Points[Triangles[t + 2]] - Center;
                float la = math.length(a), lb = math.length(b), lc = math.length(c);
                if (la < 1e-6f || lb < 1e-6f || lc < 1e-6f) continue;
                float3 e1 = b - a, e2 = c - a;
                if (math.lengthsq(math.cross(e1, e2)) < 1e-16f) continue;

                float latA = math.asin(math.clamp(a.y / la, -1f, 1f)), latB = math.asin(math.clamp(b.y / lb, -1f, 1f)), latC = math.asin(math.clamp(c.y / lc, -1f, 1f));
                float latMin = math.min(latA, math.min(latB, latC)), latMax = math.max(latA, math.max(latB, latC));
                int i0, i1;
                bool north = Hit(new float3(0f, 1f, 0f), a, e1, e2, out _), south = !north && Hit(new float3(0f, -1f, 0f), a, e1, e2, out _);
                if (north || south)
                {
                    // The triangle lies over a pole: every longitude, up (or down) to the pole.
                    i0 = 0; i1 = Width - 1;
                    if (north) latMax = math.PI * 0.5f; else latMin = -math.PI * 0.5f;
                }
                else
                {
                    float lonA = math.atan2(a.x, a.z);
                    float lonB = lonA + Wrap(math.atan2(b.x, b.z) - lonA);
                    float lonC = lonA + Wrap(math.atan2(c.x, c.z) - lonA);
                    float lonMin = math.min(lonA, math.min(lonB, lonC)), lonMax = math.max(lonA, math.max(lonB, lonC));
                    // An edge is an arc of a great circle: between two corners it can rise above both.
                    float bulge = 1f / math.max(0.05f, math.cos(math.min(lonMax - lonMin, math.PI) * 0.5f));
                    if (latMax > 0f) latMax = math.atan(math.tan(math.min(latMax, 1.55f)) * bulge);
                    if (latMin < 0f) latMin = math.atan(math.tan(math.max(latMin, -1.55f)) * bulge);
                    i0 = (int)math.floor((lonMin / (2f * math.PI) + 0.5f) * Width - 0.5f) - 1;
                    i1 = (int)math.ceil((lonMax / (2f * math.PI) + 0.5f) * Width - 0.5f) + 1;
                    if (i1 - i0 >= Width) { i0 = 0; i1 = Width - 1; }
                }
                int j0 = math.max(0, (int)math.floor((latMin / math.PI + 0.5f) * Height - 0.5f) - 1);
                int j1 = math.min(Height - 1, (int)math.ceil((latMax / math.PI + 0.5f) * Height - 0.5f) + 1);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int cell = j * Width + ((i % Width) + Width) % Width;
                        if (!Hit(Directions[cell], a, e1, e2, out float distance)) continue;
                        if (distance < AtLeast[cell]) continue;
                        if (distance < Grid[cell]) Grid[cell] = distance;
                    }
            }
        }

        // The short way round from one longitude to another (radians).
        static float Wrap(float angle) => angle - 2f * math.PI * math.round(angle / (2f * math.PI));

        // Möller–Trumbore from the origin, both faces.
        static bool Hit(float3 direction, float3 a, float3 e1, float3 e2, out float distance)
        {
            distance = 0f;
            float3 p = math.cross(direction, e2);
            float det = math.dot(e1, p);
            if (det > -1e-12f && det < 1e-12f) return false;
            float inverse = 1f / det;
            float3 s = -a;
            float u = math.dot(s, p) * inverse;
            if (u < 0f || u > 1f) return false;
            float3 q = math.cross(s, e1);
            float v = math.dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f) return false;
            distance = math.dot(e2, q) * inverse;
            return distance > 0f;
        }
    }

    // The clean-up of a freshly cast hat map in one compiled job: the twin of DirectionGrid.AwayFromEdges, LeastAround
    // and BridgeOpenings (which stay for the maps that are built once and kept). Hard: the map away from its free
    // edges, each cell the least of itself and its neighbours. Raw: the map with its small openings bridged.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatMapFinishJob : IJob
    {
        // In: first hits (infinity = open). Out: the same, small openings bridged.
        public NativeArray<float> Raw;
        public NativeArray<float> Hard;
        public int Width, Height;
        // Open: what an open cell of Hard holds. Edge, Reach: angles (radians), see FreeEdgeDegrees and BridgeDegrees.
        public float Open, Edge, Reach;

        public void Execute()
        {
            int count = Width * Height;
            var angle = new NativeArray<float>(count, Allocator.Temp);
            var kept = new NativeArray<float>(count, Allocator.Temp);
            var state = new NativeArray<byte>(count, Allocator.Temp);
            var queue = new NativeArray<int>(count, Allocator.Temp);
            var patch = new NativeArray<int>(count, Allocator.Temp);
            var fill = new NativeArray<float>(count, Allocator.Temp);

            // Away from the free edges, then the least around.
            for (int cell = 0; cell < count; cell++) angle[cell] = math.isinf(Raw[cell]) ? 0f : 1e6f;
            Sweep(angle, Width, Height);
            for (int cell = 0; cell < count; cell++) kept[cell] = math.isinf(Raw[cell]) || angle[cell] < Edge ? Open : Raw[cell];
            for (int j = 0; j < Height; j++)
                for (int i = 0; i < Width; i++)
                {
                    float value = kept[j * Width + i];
                    if (value < Open)
                        for (int dj = -1; dj <= 1; dj++)
                        {
                            int nj = j + dj;
                            if (nj < 0 || nj >= Height) continue;
                            for (int di = -1; di <= 1; di++) value = math.min(value, kept[nj * Width + (i + di + Width) % Width]);
                        }
                    Hard[j * Width + i] = value;
                }

            // Open directions joined to the open space below the hat (four neighbours): state 1.
            int head = 0, tail = 0;
            for (int i = 0; i < Width; i++)
                if (math.isinf(Raw[i])) { state[i] = 1; queue[tail++] = i; }
            while (head < tail)
            {
                int cell = queue[head++];
                for (int k = 0; k < 4; k++)
                {
                    int next = Neighbour(cell, k);
                    if (next < 0 || state[next] != 0 || !math.isinf(Raw[next])) continue;
                    state[next] = 1;
                    queue[tail++] = next;
                }
            }
            // The angle from every open direction to the hat.
            for (int cell = 0; cell < count; cell++) angle[cell] = math.isinf(Raw[cell]) ? 1e6f : 0f;
            Sweep(angle, Width, Height);
            // Each opening on its own: filled only when all of it is near the hat.
            for (int start = 0; start < count; start++)
            {
                if (state[start] != 0 || !math.isinf(Raw[start])) continue;
                int size = 0;
                float farthest = 0f;
                head = 0; tail = 0;
                queue[tail++] = start; state[start] = 2;
                while (head < tail)
                {
                    int cell = queue[head++];
                    patch[size++] = cell;
                    farthest = math.max(farthest, angle[cell]);
                    for (int k = 0; k < 4; k++)
                    {
                        int next = Neighbour(cell, k);
                        if (next < 0 || state[next] != 0 || !math.isinf(Raw[next])) continue;
                        state[next] = 2;
                        queue[tail++] = next;
                    }
                }
                if (farthest > Reach) continue;
                Bridge(Raw, patch, size, fill, Width, Height);
            }
        }

        internal static void Bridge(NativeArray<float> Raw, NativeArray<int> patch, int size, NativeArray<float> fill, int Width, int Height)
        {
                // From the edge inwards: each cell takes the mean of the neighbours that already hold a value.
                int left = size;
                while (left > 0)
                {
                    int filled = 0;
                    for (int n = 0; n < size; n++)
                    {
                        int cell = patch[n];
                        fill[n] = float.PositiveInfinity;
                        if (!math.isinf(Raw[cell])) continue;
                        int i = cell % Width, j = cell / Width;
                        float sum = 0f; int found = 0;
                        for (int dj = -1; dj <= 1; dj++)
                        {
                            int nj = j + dj;
                            if (nj < 0 || nj >= Height) continue;
                            for (int di = -1; di <= 1; di++)
                            {
                                float value = Raw[nj * Width + (i + di + Width) % Width];
                                if (!math.isinf(value)) { sum += value; found++; }
                            }
                        }
                        if (found > 0) { fill[n] = sum / found; filled++; }
                    }
                    if (filled == 0) break;
                    for (int n = 0; n < size; n++)
                        if (!math.isinf(fill[n])) Raw[patch[n]] = fill[n];
                    left -= filled;
                }
                // Smoothed, the edge held: a membrane across the opening.
                for (int round = 0; round < 24; round++)
                    for (int n = 0; n < size; n++)
                    {
                        int cell = patch[n];
                        if (math.isinf(Raw[cell])) continue;
                        float sum = 0f; int found = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            int next = Neighbour(cell, k, Width, Height);
                            if (next < 0 || math.isinf(Raw[next])) continue;
                            sum += Raw[next]; found++;
                        }
                        if (found > 0) Raw[cell] = sum / found;
                    }
        }

        int Neighbour(int cell, int which) => Neighbour(cell, which, Width, Height);

        // The four neighbours of a cell (longitude wraps; none past the poles: -1).
        internal static int Neighbour(int cell, int which, int Width, int Height)
        {
            int i = cell % Width, j = cell / Width;
            if (which == 0) return j * Width + (i + 1) % Width;
            if (which == 1) return j * Width + (i + Width - 1) % Width;
            if (which == 2) return j > 0 ? cell - Width : -1;
            return j < Height - 1 ? cell + Width : -1;
        }

        // The angle to the nearest cell that holds 0 (two chamfer sweeps, run twice for the longitude seam).
        internal static void Sweep(NativeArray<float> angle, int Width, int Height, NativeArray<int> costs = default, int rowCostUlps = 0)
        {
            float cellAngle = costs.IsCreated ? math.asfloat(costs[0]) : math.PI / Height;
            for (int sweep = 0; sweep < 2; sweep++)
            {
                for (int j = 0; j < Height; j++)
                {
                    SweepRowSteps(j, Width, Height, costs, rowCostUlps, out float across, out float diagonal);
                    for (int n = 0; n < Width + 1; n++)
                    {
                        int i = n % Width, cell = j * Width + i, before = (i + Width - 1) % Width, after = (i + 1) % Width;
                        float value = math.min(angle[cell], angle[j * Width + before] + across);
                        if (j > 0)
                        {
                            value = math.min(value, angle[cell - Width] + cellAngle);
                            value = math.min(value, angle[(j - 1) * Width + before] + diagonal);
                            value = math.min(value, angle[(j - 1) * Width + after] + diagonal);
                        }
                        angle[cell] = value;
                    }
                }
                for (int j = Height - 1; j >= 0; j--)
                {
                    SweepRowSteps(j, Width, Height, costs, rowCostUlps, out float across, out float diagonal);
                    for (int n = Width; n >= 0; n--)
                    {
                        int i = n % Width, cell = j * Width + i, before = (i + Width - 1) % Width, after = (i + 1) % Width;
                        float value = math.min(angle[cell], angle[j * Width + after] + across);
                        if (j < Height - 1)
                        {
                            value = math.min(value, angle[cell + Width] + cellAngle);
                            value = math.min(value, angle[(j + 1) * Width + before] + diagonal);
                            value = math.min(value, angle[(j + 1) * Width + after] + diagonal);
                        }
                        angle[cell] = value;
                    }
                }
            }
        }

        static void SweepRowSteps(int j, int width, int height, NativeArray<int> costs, int rowCostUlps, out float across, out float diagonal)
        {
            if (!costs.IsCreated)
            {
                RowSteps(j, width, height, out across, out diagonal);
                return;
            }
            int row = HatFinishStencil.FirstRowCost + 2 * j;
            across = math.asfloat(costs[row] + rowCostUlps);
            diagonal = math.asfloat(costs[row + 1] + rowCostUlps);
        }

        internal static void RowSteps(int j, int Width, int Height, out float across, out float diagonal)
        {
            float cellAngle = math.PI / Height;
            across = 2f * math.PI / Width * math.cos(((j + 0.5f) / Height - 0.5f) * math.PI);
            diagonal = math.sqrt(across * across + cellAngle * cellAngle);
        }
    }

    internal struct HatYield
    {
        public float Clearance;
        public float Soft;
        public float Extra;
        public float ExtraOver;

        // A smooth start, so the lifted part of the hat joins the rest without a crease.
        public float Lift(float below)
        {
            if (below <= -Soft) return 0f;
            float lift = below >= Soft ? below : (below + Soft) * (below + Soft) / (4f * Soft);
            return lift + Extra * math.smoothstep(0f, ExtraOver, below);
        }
    }

    // (see HatHairReaction). The hat yields to the head: where the hat, as it sits now, would cut into the
    // skull (a cap turned sideways is narrower than the head is long), its vertices are lifted to a small clearance
    // over the scalp, the way a soft hat takes the shape of the head. Only as far as the hat style pushed them in: a
    // vertex is lifted by what it needs now minus what it would need on the hat as made, so the hat as made is never
    // changed and what its maker sank into the head on purpose (the inner edge of a band, a floor that closes the
    // crown) stays as deep as it was made. In the hat part's own vertex space, after its baked shape keys; the hat
    // style's matrix is applied afterwards as always.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHeadClearanceJob : IJob
    {
        public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float> Scalp;
        // From the part's vertex space to where the vertex sits on the head (rig space, hat style applied), and back.
        public float4x4 SourceToWorn;
        public float4x4 WornToSource;
        // The same without the hat style: where the vertex sits on the hat as made.
        public float4x4 SourceToMade;
        public float3 Pivot;
        public HatYield Yield;
        public int Width;
        public int Height;

        public void Execute()
        {
            for (int vertex = 0; vertex < Positions.Length; vertex++)
            {
                float3 worn = math.transform(SourceToWorn, Positions[vertex]);
                float3 fromPivot = worn - Pivot;
                float radius = math.length(fromPivot);
                if (radius < 1e-4f) continue;
                float3 direction = fromPivot / radius;
                float lift = Yield.Lift(DirectionLookup.Read(Scalp, DirectionLookup.Find(direction, Width, Height)) + Yield.Clearance - radius);
                if (lift <= 0f) continue;
                float3 madeFromPivot = math.transform(SourceToMade, Positions[vertex]) - Pivot;
                float madeRadius = math.length(madeFromPivot);
                if (madeRadius < 1e-4f) continue;
                lift -= Yield.Lift(DirectionLookup.Read(Scalp, DirectionLookup.Find(madeFromPivot / madeRadius, Width, Height)) + Yield.Clearance - madeRadius);
                if (lift <= 0f) continue;
                Positions[vertex] = math.transform(WornToSource, worn + direction * lift);
            }
        }
    }

    // (see HatHairReaction). Hair the hat holds moves with the head. Some hairstyles hang on bones of their
    // own (a braid, a ponytail, a bundle of locks) that swing in Play; pressed under a hat, such hair would swing
    // through it. So each copied vertex of a pressed hair part gives its other bones' influence to the head bone, by
    // how firmly the hat holds it; outside the hat nothing changes and the hair swings as before. Runs on the group's
    // weights right after the part's vertices are copied; a vertex keeps its number of influences.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatHeldWeightsJob : IJob
    {
        [ReadOnly] public NativeArray<float> Hold;
        [ReadOnly] public NativeArray<int> CopySourceVertex;
        [ReadOnly] public NativeArray<int> CopyWeightStart;
        [ReadOnly] public NativeArray<byte> SourceBonesPerVertex;
        // The head bone in the group's bone list.
        public int HeadBone;
        public NativeArray<BoneWeight1> Weights;

        public void Execute()
        {
            for (int copy = 0; copy < CopySourceVertex.Length; copy++)
            {
                int source = CopySourceVertex[copy];
                float hold = Hold[source];
                if (hold <= 0f) continue;
                int count = SourceBonesPerVertex[source], start = CopyWeightStart[copy];
                if (count == 0) continue;
                int headSlot = -1, least = 0;
                float other = 0f;
                for (int w = 0; w < count; w++)
                {
                    BoneWeight1 weight = Weights[start + w];
                    if (weight.boneIndex == HeadBone) headSlot = w; else other += weight.weight;
                    if (weight.weight <= Weights[start + least].weight) least = w;
                }
                if (other <= 0f) continue;
                if (headSlot >= 0)
                {
                    // The other bones give the held share of their influence to the head.
                    float moved = 0f;
                    for (int w = 0; w < count; w++)
                    {
                        if (w == headSlot) continue;
                        BoneWeight1 weight = Weights[start + w];
                        float kept = weight.weight * (1f - hold);
                        moved += weight.weight - kept;
                        weight.weight = kept;
                        Weights[start + w] = weight;
                    }
                    BoneWeight1 head = Weights[start + headSlot];
                    head.weight += moved;
                    Weights[start + headSlot] = head;
                }
                else if (count == 1)
                {
                    // One influence can only follow one bone: the head, once the hat holds the vertex by half.
                    if (hold < 0.5f) continue;
                    Weights[start] = new BoneWeight1 { boneIndex = HeadBone, weight = 1f };
                    continue;
                }
                else
                {
                    // No influence of the head to grow: once the hold is worth as much as the least influence, that
                    // one becomes the head's, with the hold as its weight; the others share what is left.
                    float leastWeight = Weights[start + least].weight;
                    if (hold < leastWeight) continue;
                    float rest = other - leastWeight;
                    float scale = rest > 0f ? (1f - hold) / rest : 0f;
                    for (int w = 0; w < count; w++)
                    {
                        if (w == least) continue;
                        BoneWeight1 weight = Weights[start + w];
                        weight.weight *= scale;
                        Weights[start + w] = weight;
                    }
                    Weights[start + least] = new BoneWeight1 { boneIndex = HeadBone, weight = rest > 0f ? hold : 1f };
                }
                // A mesh wants each vertex's influences in falling order.
                for (int w = 1; w < count; w++)
                {
                    BoneWeight1 moving = Weights[start + w];
                    int at = w - 1;
                    while (at >= 0 && Weights[start + at].weight < moving.weight)
                    {
                        Weights[start + at + 1] = Weights[start + at];
                        at--;
                    }
                    Weights[start + at + 1] = moving;
                }
            }
        }
    }

    // Reading a DirectionGrid map inside a job: the four cells around a direction and the blend between them.
    internal struct DirectionLookup
    {
        public int C00, C10, C01, C11;
        public float U, V;

        public static DirectionLookup Find(float3 direction, int width, int height)
        {
            float u = (math.atan2(direction.x, direction.z) / (2f * math.PI) + 0.5f) * width - 0.5f;
            float v = math.clamp((math.asin(math.clamp(direction.y, -1f, 1f)) / math.PI + 0.5f) * height - 0.5f, 0f, height - 1f);
            float fu = math.floor(u), fv = math.floor(v);
            int i0 = (((int)fu % width) + width) % width, i1 = (i0 + 1) % width;
            int j0 = (int)fv, j1 = math.min(j0 + 1, height - 1);
            return new DirectionLookup { C00 = j0 * width + i0, C10 = j0 * width + i1, C01 = j1 * width + i0, C11 = j1 * width + i1, U = u - fu, V = v - fv };
        }

        public static float Read(in NativeArray<float> grid, in DirectionLookup at) =>
            math.lerp(math.lerp(grid[at.C00], grid[at.C10], at.U), math.lerp(grid[at.C01], grid[at.C11], at.U), at.V);

        // The same for a map that starts at "first" in an array that holds several maps one after the other.
        public static float Read(in NativeArray<float> grid, in DirectionLookup at, int first) =>
            math.lerp(math.lerp(grid[first + at.C00], grid[first + at.C10], at.U), math.lerp(grid[first + at.C01], grid[first + at.C11], at.U), at.V);

        // The same for a map with open cells (a value of "open" or more): open when the nearest cell is, else the
        // blend of the cells that are not.
        public static float ReadCovered(in NativeArray<float> grid, in DirectionLookup at, float open)
        {
            float w00 = (1f - at.U) * (1f - at.V), w10 = at.U * (1f - at.V), w01 = (1f - at.U) * at.V, w11 = at.U * at.V;
            float v00 = grid[at.C00], v10 = grid[at.C10], v01 = grid[at.C01], v11 = grid[at.C11];
            float nearest = v00, most = w00;
            if (w10 > most) { most = w10; nearest = v10; }
            if (w01 > most) { most = w01; nearest = v01; }
            if (w11 > most) { nearest = v11; }
            if (nearest >= open) return open;
            float sum = 0f, weight = 0f;
            if (v00 < open) { sum += v00 * w00; weight += w00; }
            if (v10 < open) { sum += v10 * w10; weight += w10; }
            if (v01 < open) { sum += v01 * w01; weight += w01; }
            if (v11 < open) { sum += v11 * w11; weight += w11; }
            return weight > 0f ? sum / weight : open;
        }
    }

    [BurstCompile]
    internal static class HatMapsDirect
    {
        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Placed(ref HatPlacedPointsJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Cast(ref HatCastJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Finish(ref HatMapFinishJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Press(ref HatHairFieldJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Raster(ref HatHairReaction.RasterJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Tuck(ref HatNativeKernels.TuckJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        public static void Chords(ref HatNativeKernels.ChordCellsJob job, int dry = 0) { if (dry == 0) job.Execute(); }

        // See HatPrep.FirstCalls.
        internal static void FirstCalls()
        {
            var placed = default(HatPlacedPointsJob); Placed(ref placed, 1);
            var cast = default(HatCastJob); Cast(ref cast, 1);
            var finish = default(HatMapFinishJob); Finish(ref finish, 1);
            var press = default(HatHairFieldJob); Press(ref press, 1);
            var raster = default(HatHairReaction.RasterJob); Raster(ref raster, 1);
            var tuck = default(HatNativeKernels.TuckJob); Tuck(ref tuck, 1);
            var chords = default(HatNativeKernels.ChordCellsJob); Chords(ref chords, 1);
        }
    }
}
