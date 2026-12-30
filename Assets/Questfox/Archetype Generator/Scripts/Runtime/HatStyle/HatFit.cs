using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    // A hat that is turned, tipped, sunk or sized sits on the head like a worn hat. The plain hat style moves the hat
    // rigidly about the middle of the skull; a head is not round (longer than wide, the back further out than the
    // forehead), so a turned cap ends up inside the head in places and floating off it in others. The fit keeps what
    // the hat style means (which way the hat faces, how far it is tipped) and re-seats the hat on the head:
    //
    //   - The hat slides over a "wearing surface": the smoothed skull plus the room the hat's own band leaves around
    //     the head as made (more at the back, where hair is, less on the forehead). Every point of the hat keeps its
    //     height over that surface while its direction from the skull's middle is turned and tipped. So the band
    //     rests where a band rests at that place of the head, and a cap worn backwards has its strap on the forehead.
    //   - Around the turn axis the turn runs along the head's outline in equal lengths, not equal angles, so a
    //     panel of the hat keeps its width wherever it ends up.
    //   - What stands off the head (a brim) keeps its shape: it is held rigid, together with the piece of band and
    //     crown it is sewn to, and carried by that piece (its best rigid fit to where it would slide). Away from the
    //     brim the hat goes over smoothly to following the head.
    //   - Last, nothing is left inside the skull: what the fit still leaves under it is lifted out (the old "hat
    //     yields to the head", now only a safety net).
    //
    // The hat as made is never touched (no hat style, no fit), and with the switch off nothing here runs.
    // Everything is computed from the hat's mesh and the head; nothing is authored per hat.
    internal static partial class HatFit
    {
        // The switch. The same for every character built from now on, wherever it is built (the creator, a Character
        // Spawner, the Paint Tool, Export as Prefab, a build); no recipe carries it. It starts on and is never read
        // from a saved value. The fit only moves a hat while the hair reaction is on:
        // a re-seated hat sits closer to the head, and hair nothing presses would come through it. Buyers' code sets
        // both at once with ArchetypeGenerator.HatFitEnabled (not saved).
        public static bool Enabled = CreatorDefault;
        // What the switch starts on.
        public const bool CreatorDefault = true;

        // ---------- the few numbers ----------

        // The skull map the hat follows is blurred by this angle (seen from the skull's middle; 5 degrees is about
        // 9 mm on the head), so the hat takes the head's shape, not its small relief.
        public const float SmoothDegrees = 5f;
        // The band: per slice around the turn axis, the hat's vertices nearer the skull than BandNear that lie in the
        // lowest BandRim (metres). Its nearest quarter gives the room the band leaves at that place of the head. What
        // lies deeper under the skin than BandSunk is no band (a hidden floor that closes a crown).
        public const float BandNear = 0.03f;
        public const float BandRim = 0.015f;
        public const float BandSunk = 0.02f;
        // The band's room is smoothed around the head by this angle, and fades out towards the top of the head.
        public const float BandSmoothDegrees = 18f;
        public const float BandFadeFromDegrees = 15f, BandFadeToDegrees = 70f;
        // The head's outline for the equal-length turn is read at these heights (latitudes about the turn axis), and
        // the equal-length turn fades to a plain turn towards the top of the head.
        public const float OutlineFromDegrees = -12f, OutlineToDegrees = 6f;
        public const float PoleFromDegrees = 35f, PoleToDegrees = 75f;
        // A part of the hat stands off the head when it lies this far outside the hat's own first surface, seen from
        // the skull's middle (metres): a brim does, a crown doesn't, however tall it is.
        public const float StandsOff = 0.025f;
        // Directions within RigidFrom of such a part are fully rigid; beyond RigidTo the hat fully follows the head.
        public const float RigidFromDegrees = 8f, RigidToDegrees = 38f;
        // Inside the rigid zone the layer that lies on the head (the band under a brim) may take on this share of the
        // head's shape; what stands StandTo off the hat's first surface stays fully rigid (metres). Left at none:
        // measured on the cap, a share of 0.5 or 1 bent the brim by 4 and 8.5 mm and brought the band no closer. A
        // number for trying things out (the lab sets it); it is not part of any geometry key.
        public static float BandFollow = 0f;
        public const float StandFrom = 0.008f, StandTo = 0.05f;

        // In the worn hat's key (and the pressed hair's) while the fit moves it: a fitted hat is different geometry.
        public const float KeyMark = -987657f;

        const int TableSize = 256;

        // True when the fit moves this character's hat: switched on, a hat is worn and it has a hat style. Headphones
        // are left to the plain hat style: a stiff band that swings about the ears has no band around the head to
        // rest on, and they looked right as they were.
        public static bool AppliesTo(CharacterCatalogSO catalog, string hatDefinitionId, HatStyle style)
        {
            return !style.IsDefault && CanFit(catalog, hatDefinitionId);
        }

        internal static bool CanFit(CharacterCatalogSO catalog, string hatDefinitionId)
        {
            if (!Enabled || string.IsNullOrEmpty(hatDefinitionId)) return false;
            if (HatHairReaction.ModeFor(catalog, hatDefinitionId) == HatHairReactionMode.Off) return false;
            if (!HatProfiles.For(hatDefinitionId).Fits) return false;
            return catalog.TryGetDefinition(hatDefinitionId, out var hat) && !hat.IgnoreHatAdaptations && hat.PartIndices.Count > 0;
        }

        // ---------- one character's fit ----------

        internal sealed class Field
        {
            public float[] Wear, FirstHit, RigidZone, Skull, Scalp, LengthOfAzimuth, AzimuthOfLength;
            public Vector3 Pivot;
            // The plain hat style (rig space): what the geometry build applies to the hat's vertices after the fit.
            public Matrix4x4 HatToRig;
            // Everything of the map but its arrays.
            public HatFitMap Settings;

            // The map with its arrays, for the caller to own and dispose (jobs need native memory).
            public HatFitMap Allocate(Allocator allocator)
            {
                var map = Settings;
                map.Wear = new NativeArray<float>(Wear, allocator);
                map.FirstHit = new NativeArray<float>(FirstHit, allocator);
                map.RigidZone = new NativeArray<float>(RigidZone, allocator);
                map.Skull = new NativeArray<float>(Skull, allocator);
                map.Scalp = new NativeArray<float>(Scalp, allocator);
                map.LengthOfAzimuth = new NativeArray<float>(LengthOfAzimuth, allocator);
                map.AzimuthOfLength = new NativeArray<float>(AzimuthOfLength, allocator);
                return map;
            }

            public static void Dispose(ref HatFitMap map)
            {
                if (map.Wear.IsCreated) map.Wear.Dispose();
                if (map.FirstHit.IsCreated) map.FirstHit.Dispose();
                if (map.RigidZone.IsCreated) map.RigidZone.Dispose();
                if (map.Skull.IsCreated) map.Skull.Dispose();
                if (map.Scalp.IsCreated) map.Scalp.Dispose();
                if (map.LengthOfAzimuth.IsCreated) map.LengthOfAzimuth.Dispose();
                if (map.AzimuthOfLength.IsCreated) map.AzimuthOfLength.Dispose();
            }
        }

        // One character's fit for code on the main thread (tools, checks): the same two ways the jobs use, on plain
        // vectors. Holds native memory: dispose it.
        internal sealed class Probe : IDisposable
        {
            HatFitMap _map;

            public Probe(Field field, int level = 0)
            {
                // A hat map job (HatPrep) keeps it on its own thread's scratch memory.
                _map = field.Allocate(HatPrep.OnWorker ? Allocator.Temp : Allocator.Persistent);
                _map.Yield = new HatYield { Clearance = HatHairReaction.HatClearance, Soft = HatHairReaction.HatSoft, Extra = HatHairReaction.HatExtra * (1 + level), ExtraOver = HatHairReaction.HatExtraOver };
            }

            public Vector3 Pivot => _map.Pivot;
            // A point of the hat as made -> where it is worn (before the lift out of the head).
            public Vector3 MadeToWorn(Vector3 point) => _map.MadeToWorn(point);
            // A point on the head -> where it lies in the hat's as-made frame.
            public Vector3 WornToMade(Vector3 point) => _map.WornToMade(point);
            // A point of the hat as made -> where it really ends up (worn, then lifted out of the head).
            public Vector3 Placed(Vector3 point) => _map.Placed(point);
            public Vector3[] Placed(Vector3[] points)
            {
                var moved = new NativeArray<Vector3>(points, HatPrep.OnWorker ? Allocator.Temp : Allocator.TempJob);
                var job = new HatPlacedPointsJob { Map = _map, Points = moved.Reinterpret<Unity.Mathematics.float3>() };
                if (HatPrep.OnWorker) HatMapsDirect.Placed(ref job); else Unity.Jobs.IJobExtensions.Run(job);
                var placed = moved.ToArray();
                moved.Dispose();
                return placed;
            }
            public void Dispose() => Field.Dispose(ref _map);
        }

        sealed class FieldBox
        {
            public Field Value; public bool Built;
            // The skull, its smoothed map and the hat's own data this character's field was made from, held so that the
            // same character in another hat style (the hat as made, HatHairReaction.PiecesFor) does not make them again
            // once other characters have pushed them out of the caches: the same key always gives the same maps.
            public string HeldKey; public float[] Skull, Scalp, Smooth; public HatData Hat;
        }
        static readonly ConditionalWeakTable<ResolvedCharacter, FieldBox> Fields = new ConditionalWeakTable<ResolvedCharacter, FieldBox>();

        // Null when nothing is fitted (switch off, no hat style, or a hat that isn't on the head bone). The same field
        // serves every LOD level: the fit is one move of space, so a reduced hat lands where the full one does.
        public static Field FieldFor(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!resolved.HatFits) return null;
            HatPrep.Wait(resolved);
            var box = Fields.GetValue(resolved, _ => new FieldBox());
            if (!box.Built) { box.Value = BuildField(resolved, catalog, box); box.Built = true; }
            return box.Value;
        }

        // The same character in another hat style (a clone, ResolvedCharacter.WithHatStyle) reads the head maps and hat data
        // this one's field was made from. Main thread, after this one's field is made.
        internal static void ShareHeld(ResolvedCharacter from, ResolvedCharacter to)
        {
            if (from == null || to == null || !Fields.TryGetValue(from, out var held) || held.HeldKey == null) return;
            var box = Fields.GetValue(to, _ => new FieldBox());
            if (box.Built || box.HeldKey != null) return;
            box.HeldKey = held.HeldKey; box.Skull = held.Skull; box.Smooth = held.Smooth; box.Hat = held.Hat;
            box.Scalp = held.Scalp;
        }

        internal static bool HasField(ResolvedCharacter resolved) => Fields.TryGetValue(resolved, out var box) && box.Built;

        // Once no level of the character is left to build (HatPrep.LetGo); made again, the same, if read later.
        internal static void LetGo(ResolvedCharacter resolved) => Fields.Remove(resolved);

        // What is worked out once per hat on a head, as made.
        sealed class HatData
        {
            public float[] FirstHit, RigidZone, Wear, LengthOfAzimuth, AzimuthOfLength;
            // The vertices the rigid parts are sewn to, with their weights.
            public Vector3[] Attach;
            public float[] AttachWeight;
        }

        static readonly Dictionary<string, HatData> Hats = new Dictionary<string, HatData>(StringComparer.Ordinal);
        internal static void ClearCaches() { lock (HatHairReaction.CacheGate) Hats.Clear(); }

        static Field BuildField(ResolvedCharacter resolved, CharacterCatalogSO catalog, FieldBox box)
        {
            var body = HatPrep.Body(catalog, resolved.BodyIndex);
            if (!HatStylePlacement.TryHeadRest(body, out var headRest)) return null;
            var profile = HatProfiles.For(resolved.HatDefinitionId);
            var pivot = HatStylePlacement.Pivot(resolved.BodyDefinitionId, headRest.MultiplyPoint3x4(Vector3.zero), profile);

            var hatParts = new List<int>(); var bodyParts = new List<int>();
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId == resolved.HatDefinitionId) hatParts.Add(part.PartIndex);
                else if (part.Role == (int)PartRole.BodyPart) bodyParts.Add(part.PartIndex);
            }
            if (hatParts.Count == 0) return null;
            // The head follows the hat's shape keys only, as for the hair pressed under the hat: the two share the maps.
            var hatMorphs = new HashSet<int>();
            foreach (int part in hatParts)
                foreach (var channel in catalog.Parts[part].StableChannels) hatMorphs.Add(channel.MorphIndex);

            string place = HatHairReaction.PlaceKey(catalog, resolved.BodyIndex, pivot);
            string scalpKey = place + "|scalp" + HatHairReaction.PartsKey(resolved, catalog, bodyParts, hatMorphs);
            var axis = Quaternion.Euler(-HatStylePlacement.TurnAxisLean, 0f, 0f);
            string hatKey = scalpKey + "|fit" + HatHairReaction.PartsKey(resolved, catalog, hatParts, null);
            if (box.HeldKey != hatKey)
            {
                var scalp = HatHairReaction.Cached(HatHairReaction.ScalpMaps, scalpKey, () => HatHairReaction.BuildScalp(resolved, catalog, body, headRest, pivot, bodyParts, hatMorphs));
                var skullMap = HatHairReaction.Cached(HatHairReaction.ScalpMaps, scalpKey + "|skull", () =>
                {
                    var skullOnly = (float[])scalp.Clone();
                    DirectionGrid.RemoveNarrow(skullOnly, HatHairReaction.SkullFeatureDegrees * Mathf.Deg2Rad);
                    return skullOnly;
                });
                var smoothMap = HatHairReaction.Cached(HatHairReaction.ScalpMaps, scalpKey + "|skull|smooth", () => Smoothed(skullMap, SmoothDegrees * Mathf.Deg2Rad));
                var hatData = HatHairReaction.Cached(Hats, hatKey, () => BuildHat(resolved, catalog, body, headRest, pivot, hatParts, smoothMap, axis));
                box.Skull = skullMap; box.Smooth = smoothMap; box.Hat = hatData; box.HeldKey = hatKey;
                box.Scalp = scalp;
            }
            var skull = box.Skull; var hat = box.Hat;
            if (hat == null) return null;

            HatStylePlacement.Parts(resolved.HatStyle, out var scale, out var turn, out var tips, out float raise);
            var settings = new HatFitMap
            {
                Width = DirectionGrid.Width, Height = DirectionGrid.Height, TableSize = TableSize,
                Pivot = pivot, Scale = scale, Turn = resolved.HatStyle.Turn * Mathf.Deg2Rad, Tips = Rotation(tips), Raise = new float3(0f, raise, 0f),
                Rotation = Rotation(tips * turn), Axis = Rotation(axis), Carry = float3x3.identity, CarryShift = float3.zero,
                BandFollow = BandFollow, StandFrom = StandFrom, StandTo = StandTo,
                PoleFrom = PoleFromDegrees * Mathf.Deg2Rad, PoleTo = PoleToDegrees * Mathf.Deg2Rad
            };
            var field = new Field
            {
                Wear = hat.Wear, FirstHit = hat.FirstHit, RigidZone = hat.RigidZone, Skull = skull, Scalp = box.Scalp, LengthOfAzimuth = hat.LengthOfAzimuth, AzimuthOfLength = hat.AzimuthOfLength,
                Pivot = pivot, HatToRig = HatStylePlacement.RigMatrix(resolved.HatStyle, pivot), Settings = settings
            };
            Carry(field, hat);
            return field;
        }

        static float3x3 Rotation(Quaternion q) => new float3x3(new quaternion(q.x, q.y, q.z, q.w));

        // The rigid parts are carried by the vertices they are sewn to: the small rotation and shift that bring those
        // vertices, moved rigidly by the hat style, closest to where the fit slides them over the head. Solved a few
        // steps at a time; a turn the vertices cannot tell (they lie on one line) stays at none.
        static void Carry(Field field, HatData hat)
        {
            if (hat.Attach.Length == 0) return;
            var allocator = HatPrep.OnWorker ? Allocator.Temp : Allocator.TempJob;
            var map = field.Settings;
            map.Wear = new NativeArray<float>(field.Wear, allocator);
            map.LengthOfAzimuth = new NativeArray<float>(field.LengthOfAzimuth, allocator);
            map.AzimuthOfLength = new NativeArray<float>(field.AzimuthOfLength, allocator);
            map.FirstHit = map.RigidZone = map.Skull = map.Scalp = new NativeArray<float>(0, allocator);
            var job = new CarryJob
            {
                Map = map, Attach = new NativeArray<Vector3>(hat.Attach, allocator).Reinterpret<float3>(), Weight = new NativeArray<float>(hat.AttachWeight, allocator),
                Turn = new NativeArray<float3x3>(1, allocator), Shift = new NativeArray<float4>(1, allocator)
            };
            try
            {
                if (HatPrep.OnWorker) CarryDirect.Run(ref job); else job.Run();
                if (job.Shift[0].w == 0f) return;
                field.Settings.Carry = job.Turn[0];
                field.Settings.CarryShift = job.Shift[0].xyz;
            }
            finally
            {
                map.Wear.Dispose(); map.LengthOfAzimuth.Dispose(); map.AzimuthOfLength.Dispose(); map.FirstHit.Dispose();
                job.Attach.Dispose(); job.Weight.Dispose(); job.Turn.Dispose(); job.Shift.Dispose();
            }
        }

        // ---------- the hat as made, on this head ----------

        static HatData BuildHat(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, float[] smooth, Quaternion axis)
        {
            var surface = HatHairReaction.SurfaceFor(resolved, catalog, body, headRest, pivot, parts, 0);
            var points = new List<Vector3>();
            var triangles = new List<int>();
            for (int part = 0; part < surface.Points.Count; part++)
            {
                foreach (int index in surface.Triangles[part]) triangles.Add(index + points.Count);
                points.AddRange(surface.Points[part]);
            }
            if (points.Count == 0) return null;
            var firstHit = surface.Nearest(null);
            FillAround(firstHit);

            int count = points.Count;
            var direction = new Vector3[count]; var radius = new float[count]; var stand = new float[count];
            var azimuth = new float[count]; var height = new float[count]; var over = new float[count];
            var toAxis = Quaternion.Inverse(axis);
            for (int i = 0; i < count; i++)
            {
                var fromPivot = points[i] - pivot;
                radius[i] = fromPivot.magnitude;
                direction[i] = radius[i] > 1e-6f ? fromPivot / radius[i] : Vector3.up;
                stand[i] = radius[i] - Read(firstHit, direction[i]);
                over[i] = radius[i] - Read(smooth, direction[i]);
                var local = toAxis * fromPivot;
                azimuth[i] = Mathf.Atan2(local.x, local.z);
                height[i] = local.y;
            }

            var data = new HatData { FirstHit = firstHit };
            data.RigidZone = RigidZone(points, triangles, pivot, stand);
            var room = BandRoom(azimuth, height, over);
            data.Wear = WearingSurface(smooth, room);
            Outline(data, axis);

            // What the rigid parts are sewn to: the layer on the head inside the rigid zone.
            var attach = new List<Vector3>(); var weights = new List<float>();
            float total = 0f;
            for (int pass = 0; pass < 2 && total < 3f; pass++)
            {
                attach.Clear(); weights.Clear(); total = 0f;
                for (int i = 0; i < count; i++)
                {
                    float weight = Read(data.RigidZone, direction[i]);
                    // Too few on the head (a hat that is all brim): every vertex of the rigid zone carries.
                    if (pass == 0) weight *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StandFrom, StandTo, stand[i]));
                    if (weight <= 0.01f) continue;
                    attach.Add(points[i]); weights.Add(weight); total += weight;
                }
            }
            data.Attach = attach.ToArray(); data.AttachWeight = weights.ToArray();
            return data;
        }

        // Open directions next to the hat take their neighbours' value, a few rings out, so every point of the hat has
        // a first surface to stand off (a vertex on an edge reads four cells, some of them open). Beyond those rings
        // nothing of the hat lies; they take a plain value.
        static void FillAround(float[] grid)
        {
            int width = DirectionGrid.Width, height = DirectionGrid.Height;
            var filled = new List<(int Cell, float Value)>();
            // The first ring looks at every open direction; a later ring only at the open neighbours of what the ring
            // before it filled (no other open direction can have gained a neighbour with a value). Each cell is worked out
            // from the grid as the ring before left it, its neighbours summed in the same order: the plain scan's result.
            var candidates = new List<int>(); var marked = new int[grid.Length];
            for (int cell = 0; cell < grid.Length; cell++) candidates.Add(cell);
            for (int ring = 0; ring < 6; ring++)
            {
                filled.Clear();
                foreach (int cell in candidates)
                {
                    if (!float.IsInfinity(grid[cell])) continue;
                    int i = cell % width, j = cell / width;
                    float sum = 0f; int count = 0;
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        int nj = j + dj;
                        if (nj < 0 || nj >= height) continue;
                        for (int di = -1; di <= 1; di++)
                        {
                            float value = grid[nj * width + (i + di + width) % width];
                            if (!float.IsInfinity(value)) { sum += value; count++; }
                        }
                    }
                    if (count > 0) filled.Add((cell, sum / count));
                }
                if (filled.Count == 0) break;
                foreach (var (cell, value) in filled) grid[cell] = value;
                candidates.Clear();
                int stamp = ring + 1;
                foreach (var (cell, _) in filled)
                {
                    int i = cell % width, j = cell / width;
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        int nj = j + dj;
                        if (nj < 0 || nj >= height) continue;
                        for (int di = -1; di <= 1; di++)
                        {
                            int next = nj * width + (i + di + width) % width;
                            if (marked[next] == stamp || !float.IsInfinity(grid[next])) continue;
                            marked[next] = stamp;
                            candidates.Add(next);
                        }
                    }
                }
            }
            for (int cell = 0; cell < grid.Length; cell++) if (float.IsInfinity(grid[cell])) grid[cell] = 0.1f;
        }

        // 1 in the directions of what stands off the head, falling to 0 between RigidFrom and RigidTo away from it.
        static float[] RigidZone(List<Vector3> points, List<int> triangles, Vector3 pivot, float[] stand)
        {
            var angle = DirectionGrid.New(1e6f);
            bool any = false;
            void Mark(Vector3 point)
            {
                var d = point - pivot;
                float length = d.magnitude;
                if (length < 1e-6f) return;
                angle[Cell(d / length)] = 0f;
                any = true;
            }
            for (int i = 0; i < stand.Length; i++) if (stand[i] > StandsOff) Mark(points[i]);
            // A face that stands off as a whole is marked all over, so a large flat brim leaves no holes.
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                int ia = triangles[t], ib = triangles[t + 1], ic = triangles[t + 2];
                if (stand[ia] <= StandsOff || stand[ib] <= StandsOff || stand[ic] <= StandsOff) continue;
                Vector3 a = points[ia], b = points[ib], c = points[ic];
                float longest = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
                int steps = Mathf.Clamp(Mathf.CeilToInt(longest / 0.004f), 1, 24);
                for (int u = 0; u <= steps; u++)
                    for (int v = 0; u + v <= steps; v++)
                        Mark(a + (b - a) * (u / (float)steps) + (c - a) * (v / (float)steps));
            }
            var zone = new float[DirectionGrid.Count];
            if (!any) return zone;
            DirectionGrid.LimitRise(new float[DirectionGrid.Count], angle, 0f);
            float from = RigidFromDegrees * Mathf.Deg2Rad, to = RigidToDegrees * Mathf.Deg2Rad;
            for (int cell = 0; cell < zone.Length; cell++) zone[cell] = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, angle[cell]));
            return zone;
        }

        // The room the band leaves over the skull as made, per azimuth around the turn axis (TableSize entries from
        // -pi to pi, smoothed around the head).
        static float[] BandRoom(float[] azimuth, float[] height, float[] over)
        {
            const int slices = 24;
            var lowest = new float[slices];
            for (int s = 0; s < slices; s++) lowest[s] = float.PositiveInfinity;
            int Slice(float a) => Mathf.Clamp(Mathf.FloorToInt((a + Mathf.PI) / (2f * Mathf.PI) * slices), 0, slices - 1);
            bool Near(int i) => over[i] < BandNear && over[i] > -BandSunk;
            for (int i = 0; i < over.Length; i++)
                if (Near(i)) lowest[Slice(azimuth[i])] = Mathf.Min(lowest[Slice(azimuth[i])], height[i]);
            var rooms = new List<float>[slices];
            for (int s = 0; s < slices; s++) rooms[s] = new List<float>();
            for (int i = 0; i < over.Length; i++)
            {
                int s = Slice(azimuth[i]);
                if (Near(i) && height[i] <= lowest[s] + BandRim) rooms[s].Add(over[i]);
            }
            var room = new float[slices]; var known = new bool[slices];
            int knownCount = 0;
            for (int s = 0; s < slices; s++)
            {
                if (rooms[s].Count == 0) continue;
                rooms[s].Sort();
                int nearest = Mathf.Max(1, rooms[s].Count / 4);
                float sum = 0f;
                for (int n = 0; n < nearest; n++) sum += rooms[s][n];
                room[s] = sum / nearest; known[s] = true; knownCount++;
            }
            var table = new float[TableSize];
            if (knownCount == 0) return table;
            // A slice without a band (an open back) takes what lies between its neighbours.
            for (int s = 0; s < slices; s++)
            {
                if (known[s]) continue;
                int before = 1, after = 1;
                while (!known[(s - before + slices * 2) % slices]) before++;
                while (!known[(s + after) % slices]) after++;
                room[s] = Mathf.Lerp(room[(s - before + slices * 2) % slices], room[(s + after) % slices], before / (float)(before + after));
            }
            for (int i = 0; i < TableSize; i++)
            {
                float at = (i + 0.5f) / TableSize * slices - 0.5f;
                int s0 = Mathf.FloorToInt(at);
                table[i] = Mathf.Lerp(room[(s0 + slices) % slices], room[(s0 + 1) % slices], at - s0);
            }
            // Three box blurs come close to a bell curve of the wanted width.
            float cells = BandSmoothDegrees / (360f / TableSize);
            int reach = Mathf.Max(1, Mathf.RoundToInt((Mathf.Sqrt(4f * cells * cells + 1f) - 1f) * 0.5f));
            var scratch = new float[TableSize];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < TableSize; i++)
                {
                    float sum = 0f;
                    for (int d = -reach; d <= reach; d++) sum += table[(i + d + TableSize * 4) % TableSize];
                    scratch[i] = sum / (2 * reach + 1);
                }
                Array.Copy(scratch, table, TableSize);
            }
            return table;
        }

        static float[] WearingSurface(float[] smooth, float[] room)
        {
            var cells = WearingCells.Values;
            var wear = new float[DirectionGrid.Count];
            for (int cell = 0; cell < wear.Length; cell++)
            {
                var (fade, place) = cells[cell];
                int left = Mathf.FloorToInt(place);
                float clearance = Mathf.Lerp(room[(left + TableSize) % TableSize], room[(left + 1) % TableSize], place - left);
                wear[cell] = smooth[cell] + fade * clearance;
            }
            return wear;
        }

        static class WearingCells
        {
            internal static readonly (float Fade, float Place)[] Values = Build();

            static (float Fade, float Place)[] Build()
            {
                var cells = new (float Fade, float Place)[DirectionGrid.Count];
                var toAxis = Quaternion.Inverse(Quaternion.Euler(-HatStylePlacement.TurnAxisLean, 0f, 0f));
                float from = BandFadeFromDegrees * Mathf.Deg2Rad, to = BandFadeToDegrees * Mathf.Deg2Rad;
                for (int j = 0; j < DirectionGrid.Height; j++)
                    for (int i = 0; i < DirectionGrid.Width; i++)
                    {
                        var local = toAxis * CellDirection(i, j);
                        float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, Mathf.Asin(Mathf.Clamp(local.y, -1f, 1f))));
                        float place = (Mathf.Atan2(local.x, local.z) + Mathf.PI) / (2f * Mathf.PI) * TableSize - 0.5f;
                        cells[j * DirectionGrid.Width + i] = (fade, place);
                    }
                return cells;
            }
        }

        // The length along the wearing surface's outline around the turn axis, per azimuth, and the way back.
        static void Outline(HatData data, Quaternion axis)
        {
            const int heights = 5;
            var around = new float[TableSize];
            for (int i = 0; i < TableSize; i++)
            {
                float azimuth = (i + 0.5f) / TableSize * 2f * Mathf.PI - Mathf.PI, sum = 0f;
                for (int h = 0; h < heights; h++)
                {
                    float latitude = Mathf.Lerp(OutlineFromDegrees, OutlineToDegrees, h / (heights - 1f)) * Mathf.Deg2Rad, c = Mathf.Cos(latitude);
                    sum += Read(data.Wear, axis * new Vector3(Mathf.Sin(azimuth) * c, Mathf.Sin(latitude), Mathf.Cos(azimuth) * c)) * c;
                }
                around[i] = sum / heights;
            }
            float step = 2f * Mathf.PI / TableSize;
            var length = new float[TableSize + 1];
            for (int i = 0; i < TableSize; i++)
            {
                float slope = (around[(i + 1) % TableSize] - around[(i + TableSize - 1) % TableSize]) / (2f * step);
                length[i + 1] = length[i] + Mathf.Sqrt(around[i] * around[i] + slope * slope) * step;
            }
            data.LengthOfAzimuth = new float[TableSize + 1];
            for (int i = 0; i <= TableSize; i++) data.LengthOfAzimuth[i] = length[i] / length[TableSize] * 2f * Mathf.PI - Mathf.PI;
            data.LengthOfAzimuth[0] = -Mathf.PI; data.LengthOfAzimuth[TableSize] = Mathf.PI;
            data.AzimuthOfLength = new float[TableSize + 1];
            int segment = 0;
            for (int k = 0; k <= TableSize; k++)
            {
                float wanted = -Mathf.PI + k * step;
                while (segment < TableSize - 1 && data.LengthOfAzimuth[segment + 1] < wanted) segment++;
                float span = data.LengthOfAzimuth[segment + 1] - data.LengthOfAzimuth[segment];
                data.AzimuthOfLength[k] = -Mathf.PI + (segment + (span > 1e-9f ? Mathf.Clamp01((wanted - data.LengthOfAzimuth[segment]) / span) : 0f)) * step;
            }
            data.AzimuthOfLength[0] = -Mathf.PI; data.AzimuthOfLength[TableSize] = Mathf.PI;
        }

        // ---------- direction grids, on the main thread ----------

        static Vector3 CellDirection(int i, int j)
        {
            float latitude = ((j + 0.5f) / DirectionGrid.Height - 0.5f) * Mathf.PI, longitude = ((i + 0.5f) / DirectionGrid.Width - 0.5f) * 2f * Mathf.PI;
            float c = Mathf.Cos(latitude);
            return new Vector3(Mathf.Sin(longitude) * c, Mathf.Sin(latitude), Mathf.Cos(longitude) * c);
        }

        static int Cell(Vector3 direction)
        {
            int width = DirectionGrid.Width, height = DirectionGrid.Height;
            int i = Mathf.FloorToInt((Mathf.Atan2(direction.x, direction.z) / (2f * Mathf.PI) + 0.5f) * width);
            int j = Mathf.Clamp(Mathf.FloorToInt((Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) / Mathf.PI + 0.5f) * height), 0, height - 1);
            return j * width + ((i % width) + width) % width;
        }

        // The same reading as DirectionLookup, for a managed map.
        internal static float Read(float[] grid, Vector3 direction)
        {
            int width = DirectionGrid.Width, height = DirectionGrid.Height;
            float u = (Mathf.Atan2(direction.x, direction.z) / (2f * Mathf.PI) + 0.5f) * width - 0.5f;
            float v = Mathf.Clamp((Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) / Mathf.PI + 0.5f) * height - 0.5f, 0f, height - 1f);
            float fu = Mathf.Floor(u), fv = Mathf.Floor(v);
            int i0 = (((int)fu % width) + width) % width, i1 = (i0 + 1) % width;
            int j0 = (int)fv, j1 = Mathf.Min(j0 + 1, height - 1);
            float a = u - fu, b = v - fv;
            return Mathf.Lerp(Mathf.Lerp(grid[j0 * width + i0], grid[j0 * width + i1], a), Mathf.Lerp(grid[j1 * width + i0], grid[j1 * width + i1], a), b);
        }

        // A map blurred by about the same angle everywhere (three box blurs up and down, three along each row; a
        // row's cells are narrower towards the poles, so its box is wider there).
        static float[] Smoothed(float[] grid, float radians)
        {
            int width = DirectionGrid.Width, height = DirectionGrid.Height;
            float cells = radians / (Mathf.PI / height);
            var result = (float[])grid.Clone();
            var scratch = new float[result.Length];
            int up = Mathf.Max(1, Mathf.RoundToInt((Mathf.Sqrt(4f * cells * cells + 1f) - 1f) * 0.5f));
            // Each row of a blur is its own work (the same sums as one after the other), done side by side on the workers.
            for (int pass = 0; pass < 3; pass++)
            {
                DirectionGridWork.For(height, 4, j =>
                {
                    for (int i = 0; i < width; i++)
                    {
                        float sum = 0f;
                        for (int d = -up; d <= up; d++) sum += result[Mathf.Clamp(j + d, 0, height - 1) * width + i];
                        scratch[j * width + i] = sum / (2 * up + 1);
                    }
                });
                DirectionGridWork.For(height, 4, j =>
                {
                    float across = Mathf.Max(Mathf.Cos(((j + 0.5f) / height - 0.5f) * Mathf.PI), 0.05f);
                    float rowCells = cells / across;
                    int reach = Mathf.Clamp(Mathf.RoundToInt((Mathf.Sqrt(4f * rowCells * rowCells + 1f) - 1f) * 0.5f), 1, width / 4);
                    // A running sum along the row, which wraps around.
                    float sum = 0f;
                    for (int d = -reach; d <= reach; d++) sum += scratch[j * width + (d + width) % width];
                    for (int i = 0; i < width; i++)
                    {
                        result[j * width + i] = sum / (2 * reach + 1);
                        sum += scratch[j * width + (i + reach + 1) % width] - scratch[j * width + (i - reach + width) % width];
                    }
                });
            }
            return result;
        }
    }
}
