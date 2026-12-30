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
    // The skin under a hat stays under it. The hat fit seats a styled hat on the head's smoothed skull, a head without
    // its brow ridge and without the character's brow keys (brows forward, higher), so a hat tipped forward until its
    // band sits at brow height cuts through the brows, and they show on the band and brim. A hat pulled down on a real
    // head presses the brows in, so the head does the same here: where the worn hat's inside lies nearer the skull's
    // middle than the skin, the skin is pulled back under it. Nothing is authored per hat or per face, and the hat itself
    // does not move.
    //
    // Runs in the geometry build on the body's parts (after their baked shape keys), at every LOD level, with the same
    // switch as the hair reaction (HatHairReaction.Mode): with it off nothing here runs and every head keys as before.
    internal static partial class HatSkinTuck
    {
        // The skin ends up this far inside the hat's inner surface (metres).
        public const float Margin = 0.0015f;
        // Skin is eased into the limit over this distance, not cut flat at it (metres).
        public const float Soft = 0.003f;
        // Skin farther than this outside the hat is not the hat's to tuck (metres).
        public const float MaxOut = 0.025f;
        // Past the hat's edges the limit rises by this much per radian (as the hair's rim slope).
        public const float EdgeSlope = 1.5f;
        // A triangle of the hat as made wraps the head when a corner lies less than this outside the scalp (metres; big
        // hats leave a few centimetres of room around the band)...
        public const float OnHead = 0.05f;
        // ...and that faces the skull's middle at least this much (the cosine between its normal and the line to it).
        public const float Facing = 0.5f;
        public const int EdgeCells = 2;
        // In a tucked part's geometry key.
        public const float KeyMark = -987661f;
        const int BoundSamples = 256;
        // For measuring only (the dev lab sets it; nothing in the product does): no tuck, every head built and keyed as
        // before it existed.
        internal static bool LabOff;

        // Whether this character's body is tucked under its hat: the reaction is on, a hat is worn that sits on the head
        // (not headphones) and takes part in the hat adaptations, and it has a hat style (as made, nothing would move).
        public static bool AppliesTo(ResolvedCharacter resolved, CharacterCatalogSO catalog) =>
            resolved != null && !resolved.HatStyle.IsDefault && WouldTuck(resolved, catalog);

        static bool WouldTuck(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (LabOff || !resolved.HairReacts || string.IsNullOrEmpty(resolved.HatDefinitionId)) return false;
            if (!HatProfiles.For(resolved.HatDefinitionId).Fits) return false;
            return catalog.TryGetDefinition(resolved.HatDefinitionId, out var hat) && !hat.IgnoreHatAdaptations && hat.PartIndices.Count > 0;
        }

        // The parts tucked: the body's own (head, eyes, hands); only what lies under the hat moves.
        public static bool Tucks(CatalogPartEntry entry) => entry.Category == (int)PartCategory.Body;

        // What makes a tucked part's geometry different: the hat and how it sits (its shape keys and the head's are in
        // the key already).
        public static void AppendKey(List<float> values, ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> offsets = null)
        {
            values.Add(KeyMark);
            values.Add(catalog.FindDefinitionIndex(resolved.HatDefinitionId));
            GeometryKey.AppendHatStyle(values, resolved.HatStyle, offsets);
            values.Add(resolved.HatFits ? 1f : 0f);
        }

        internal sealed class Map
        {
            public float[] Made, Scalp, Foot, FootHeight;
            public float[] Covered;
            public Vector3[] Samples;
            public Vector3[] Points;
            public int[] Triangles, TriangleOf, Largest;
            public Vector3 Axis, Pivot;
            public WrappingMeshes Meshes;
        }

        sealed class Box { public Map Value; public bool Built; }
        static readonly ConditionalWeakTable<ResolvedCharacter, Box> Maps = new ConditionalWeakTable<ResolvedCharacter, Box>();
        static readonly ConditionalWeakTable<ResolvedCharacter, Box> HairMaps = new ConditionalWeakTable<ResolvedCharacter, Box>();
        static readonly Dictionary<string, MadeLimit> Limits = new Dictionary<string, MadeLimit>(StringComparer.Ordinal);
        internal static void ClearCaches() { lock (HatHairReaction.CacheGate) Limits.Clear(); }

        public static Map MapFor(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!AppliesTo(resolved, catalog)) return null;
            HatPrep.Wait(resolved, tuck: true);
            var box = Maps.GetValue(resolved, _ => new Box());
            if (!box.Built) { box.Value = Build(resolved, catalog, null); box.Built = true; }
            return box.Value;
        }

        // On a worker beside the main thread (HatPrep.StartTuck), with the scalp map the main thread found made (the same
        // key's map, so the same map MapFor reads).
        internal static void MapAhead(ResolvedCharacter resolved, CharacterCatalogSO catalog, float[] scalp)
        {
            if (!AppliesTo(resolved, catalog)) return;
            var box = Maps.GetValue(resolved, _ => new Box());
            if (!box.Built) { box.Value = Build(resolved, catalog, scalp); box.Built = true; }
        }

        // The scalp map this character's tuck measures against when it is made already (the hair reaction and the fit
        // measure the same one), else null. Main thread.
        internal static float[] HeldScalp(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!Keys(resolved, catalog, out _, out _, out string scalpKey, out _, out _, out _, out _)) return null;
            lock (HatHairReaction.CacheGate) return HatHairReaction.ScalpMaps.TryGetValue(scalpKey, out var scalp) ? scalp : null;
        }

        internal static void Prepare(ResolvedCharacter resolved, CharacterCatalogSO catalog, IEnumerable<int> levels)
        {
            if (!WouldTuck(resolved, catalog)) return;
            var map = Build(resolved, catalog, null);
            if (map != null)
                foreach (int level in levels) map.Meshes.ForLevel(resolved, catalog, map, level);
        }

        internal static Map LimitsFor(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!WouldTuck(resolved, catalog)) return null;
            HatPrep.Wait(resolved, tuck: true);
            var box = HairMaps.GetValue(resolved, _ => new Box());
            if (!box.Built) { box.Value = Build(resolved, catalog, null, float.PositiveInfinity); box.Built = true; }
            return box.Value;
        }

        internal static bool HasMap(ResolvedCharacter resolved) => Maps.TryGetValue(resolved, out var box) && box.Built;

        // Once no level of the character is left to build (HatPrep.LetGo); made again, the same, if read later.
        internal static void LetGo(ResolvedCharacter resolved) => Maps.Remove(resolved);

        // The head, the hat and the keys of the maps the tuck reads; false without a head rest or a hat part.
        static bool Keys(ResolvedCharacter resolved, CharacterCatalogSO catalog, out CompiledBody body, out Matrix4x4 headRest, out string scalpKey, out Vector3 pivot,
            out List<int> hatParts, out List<int> bodyParts, out HashSet<int> hatMorphs)
        {
            scalpKey = null; pivot = default; hatParts = bodyParts = null; hatMorphs = null;
            body = HatPrep.Body(catalog, resolved.BodyIndex);
            if (!HatStylePlacement.TryHeadRest(body, out headRest)) return false;
            var profile = HatProfiles.For(resolved.HatDefinitionId);
            pivot = HatStylePlacement.Pivot(resolved.BodyDefinitionId, headRest.MultiplyPoint3x4(Vector3.zero), profile);
            hatParts = new List<int>(); bodyParts = new List<int>();
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId == resolved.HatDefinitionId) hatParts.Add(part.PartIndex);
                else if (part.Role == (int)PartRole.BodyPart) bodyParts.Add(part.PartIndex);
            }
            if (hatParts.Count == 0) return false;
            // The scalp as the fit and the hair reaction measure it (the same cache entry).
            hatMorphs = new HashSet<int>();
            foreach (int part in hatParts)
                foreach (var channel in catalog.Parts[part].StableChannels) hatMorphs.Add(channel.MorphIndex);
            string place = HatHairReaction.PlaceKey(catalog, resolved.BodyIndex, pivot);
            scalpKey = place + "|scalp" + HatHairReaction.PartsKey(resolved, catalog, bodyParts, hatMorphs);
            return true;
        }

        // givenScalp: the scalp map of scalpKey, found made by the main thread (HatPrep.StartTuck); null: from the cache.
        static Map Build(ResolvedCharacter resolved, CharacterCatalogSO catalog, float[] givenScalp, float reach = OnHead)
        {
            if (!Keys(resolved, catalog, out var body, out var headRest, out string scalpKey, out var pivot, out var hatParts, out var bodyParts, out var hatMorphs)) return null;
            string purpose = reach < float.PositiveInfinity ? "|tuck" : "|hair";
            string hatKey = scalpKey + purpose + HatHairReaction.PartsKey(resolved, catalog, hatParts, null);
            var scalp = givenScalp ?? HatHairReaction.Cached(HatHairReaction.ScalpMaps, scalpKey, () => HatHairReaction.BuildScalp(resolved, catalog, body, headRest, pivot, bodyParts, hatMorphs));
            var made = HatHairReaction.Cached(Limits, hatKey, () => MadeLimitOf(Wrapping(resolved, catalog, body, headRest, pivot, hatParts, scalp, reach), pivot, reach == OnHead));
            return new Map { Made = made.Limit, Covered = made.Covered, Scalp = scalp, Samples = made.Samples, Axis = made.Axis, Pivot = pivot, Foot = made.Foot, FootHeight = made.FootHeight,
                Points = made.Points, Triangles = made.Triangles, TriangleOf = made.TriangleOf, Largest = made.Largest, Meshes = made.Meshes };
        }

        // The hat as made, per hat part: its points in rig space and the triangles of it that wrap the head.
        sealed class Wrap
        {
            public readonly List<Vector3[]> Points = new List<Vector3[]>();
            public readonly List<int[]> Lying = new List<int[]>();
        }

        internal sealed class WrappingMeshes
        {
            readonly Dictionary<int, HatContactMesh.Topology> levels = new Dictionary<int, HatContactMesh.Topology>();
            internal WrappingMeshes(HatContactMesh.Topology original) => levels.Add(0, original);

            internal HatContactMesh.Topology ForLevel(ResolvedCharacter resolved, CharacterCatalogSO catalog, Map map, int level)
            {
                lock (levels)
                {
                    if (levels.TryGetValue(level, out var topology)) return topology;
                    var body = catalog.BodyAssets[resolved.BodyIndex];
                    HatStylePlacement.TryHeadRest(body, out var headRest);
                    var parts = new List<int>();
                    foreach (var part in resolved.Parts) if (part.DefinitionId == resolved.HatDefinitionId) parts.Add(part.PartIndex);
                    var wrap = Wrapping(resolved, catalog, body, headRest, map.Pivot, parts, map.Scalp, OnHead, level);
                    var vertices = new List<Vector3>();
                    var triangles = new List<int>();
                    for (int i = 0; i < wrap.Points.Count; i++)
                    {
                        foreach (int index in wrap.Lying[i]) triangles.Add(vertices.Count + index);
                        vertices.AddRange(wrap.Points[i]);
                    }
                    topology = new HatContactMesh.Topology(vertices, triangles, map.Pivot);
                    levels.Add(level, topology);
                    return topology;
                }
            }
        }

        static Wrap Wrapping(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> hatParts, float[] scalp, float reach, int level = 0)
        {
            var wrap = new Wrap();
            var surface = HatHairReaction.SurfaceFor(resolved, catalog, body, headRest, pivot, hatParts, level);
            for (int part = 0; part < surface.Points.Count; part++)
            {
                var points = surface.Points[part]; var triangles = surface.Triangles[part];
                // Only the part of the hat that wraps the head as made: a triangle that touches the head (a corner
                // less than OnHead outside the scalp) and faces the skull's middle, as a band or a crown wall does.
                // A brim lies across the line from the skull's middle, so the face under it is never tucked.
                var onHead = new bool[points.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    var fromPivot = points[i] - pivot;
                    float radius = fromPivot.magnitude;
                    onHead[i] = radius > 1e-4f && radius - Read(scalp, fromPivot / radius) < reach;
                }
                var lying = new List<int>(triangles.Length);
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    if (!onHead[a] && !onHead[b] && !onHead[c]) continue;
                    var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                    var toMiddle = (points[a] + points[b] + points[c]) / 3f - pivot;
                    if (normal.sqrMagnitude < 1e-16f || toMiddle.sqrMagnitude < 1e-10f) continue;
                    if (Mathf.Abs(Vector3.Dot(normal.normalized, toMiddle.normalized)) < Facing) continue;
                    lying.Add(a); lying.Add(b); lying.Add(c);
                }
                var kept = new int[points.Length];
                var wrapping = new List<Vector3>();
                for (int k = 0; k < lying.Count; k++)
                {
                    int point = lying[k];
                    if (kept[point] == 0) { wrapping.Add(points[point]); kept[point] = wrapping.Count; }
                    lying[k] = kept[point] - 1;
                }
                wrap.Points.Add(wrapping.ToArray());
                wrap.Lying.Add(lying.ToArray());
            }
            return wrap;
        }

        static MadeLimit MadeLimitOf(Wrap wrap, Vector3 pivot, bool skin)
        {
            var hit = DirectionGrid.New(float.PositiveInfinity);
            var all = new List<Vector3>();
            var triangles = new List<int>();
            for (int part = 0; part < wrap.Points.Count; part++)
            {
                HatNativeKernels.Cast(wrap.Points[part], wrap.Lying[part], pivot, hit);
                foreach (int point in wrap.Lying[part]) triangles.Add(all.Count + point);
                all.AddRange(wrap.Points[part]);
            }
            int stride = Math.Max(1, (all.Count + BoundSamples - 1) / BoundSamples);
            var samples = new List<Vector3>();
            var axis = Vector3.zero;
            for (int i = 0; i < all.Count; i += stride) samples.Add(all[i]);
            foreach (var point in all) axis += (point - pivot).normalized;
            var covered = new float[hit.Length];
            for (int i = 0; i < hit.Length; i++) covered[i] = float.IsPositiveInfinity(hit[i]) ? 0f : 1f;
            var limit = HatNativeKernels.Tuck(hit);
            var made = new MadeLimit { Limit = limit, Covered = covered, Samples = samples.ToArray(), Axis = axis.sqrMagnitude > 0f ? axis.normalized : Vector3.up };
            if (skin)
            {
                made.Meshes = new WrappingMeshes(new HatContactMesh.Topology(all, triangles, pivot));
                return made;
            }
            made.Foot = FootOf(limit, covered, out made.FootHeight);
            var lying = triangles.ToArray();
            var of = HatNativeKernels.ChordCells(all.ToArray(), lying, pivot, limit);
            KeepChords(made, all, lying, of);
            return made;
        }

        internal static float WornLimit(ResolvedCharacter resolved, CharacterCatalogSO catalog, Map map, Vector3 rig)
        {
            var fit = resolved.HatFits ? HatFit.FieldFor(resolved, catalog) : null;
            using var probe = fit != null ? new HatFit.Probe(fit) : null;
            var move = HatStylePlacement.RigMatrix(resolved.HatStyle, map.Pivot);
            var made = probe != null ? probe.WornToMade(rig) : move.inverse.MultiplyPoint3x4(rig);
            var fromPivot = made - map.Pivot;
            if (fromPivot.sqrMagnitude < 1e-8f) return DirectionGrid.Open;
            float edge = Read(map.Made, fromPivot.normalized);
            if (edge >= DirectionGrid.Open) return DirectionGrid.Open;
            var point = map.Pivot + fromPivot.normalized * edge;
            return ((probe != null ? probe.Placed(point) : move.MultiplyPoint3x4(point)) - map.Pivot).magnitude;
        }

        static float Read(float[] grid, Vector3 direction)
        {
            var at = DirectionLookup.Find(direction, DirectionGrid.Width, DirectionGrid.Height);
            return Mathf.Lerp(Mathf.Lerp(grid[at.C00], grid[at.C10], at.U), Mathf.Lerp(grid[at.C01], grid[at.C11], at.U), at.V);
        }
    }

    // (see HatSkinTuck). In the part's own vertex space, after its baked shape keys.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatSkinTuckJob : IJob
    {
        public NativeArray<float3> Positions;
        public HatTuckTransport Hat;
        [ReadOnly] public NativeArray<float> Scalp;
        public float3 MadeAxis;
        public float4x4 SourceToRig;
        public float4x4 RigToSource;
        public bool Reset;
        public NativeArray<float3> Rest, Direction;
        public NativeArray<float> Radius, Extra, Angle, Reaching, Inside;

        public void Execute()
        {
            Hat.Load();
            bool kept = Rest.Length == Positions.Length;
            for (int vertex = 0; vertex < Positions.Length; vertex++)
            {
                float3 position = Positions[vertex];
                if (!kept || Reset || math.any(math.asuint(position) != math.asuint(Rest[vertex])))
                {
                    float3 rig = math.transform(SourceToRig, position);
                    float3 fromPivot = rig - Hat.Pivot;
                    float length = math.length(fromPivot);
                    float3 way = length < 1e-4f ? float3.zero : fromPivot / length;
                    var lookup = length < 1e-4f ? default : DirectionLookup.Find(way, Hat.Width, Hat.Height);
                    float extra = length < 1e-4f ? 0f : math.max(0f, DirectionLookup.Read(Scalp, lookup) - DirectionLookup.Read(Hat.Made, lookup));
                    float angle = math.acos(math.clamp(math.dot(way, MadeAxis), -1f, 1f));
                    float reaching = HatTuckTransport.Reaching(length, angle);
                    float inside = length < 1e-4f ? 0f : Hat.Inside(length, lookup, extra);
                    if (!kept)
                    {
                        if (length >= 1e-4f) Positions[vertex] = Hat.Tucked(position, length, way, angle, reaching, inside, extra, RigToSource);
                        continue;
                    }
                    Rest[vertex] = position; Radius[vertex] = length; Direction[vertex] = way; Extra[vertex] = extra;
                    Angle[vertex] = angle; Reaching[vertex] = reaching; Inside[vertex] = inside;
                }
                if (Radius[vertex] < 1e-4f) continue;
                Positions[vertex] = Hat.Tucked(position, Radius[vertex], Direction[vertex], Angle[vertex], Reaching[vertex], Inside[vertex], Extra[vertex], RigToSource);
            }
        }

        internal static float3 PositionAt(float3 original, float radius, float3 direction, float limit, float soft, float maxOut, float4x4 rigToSource, float3 pivot)
        {
            float start = limit - soft;
            if (radius <= start || radius - limit > maxOut) return original;
            float tucked = limit - soft * math.exp(-(radius - start) / soft);
            return math.transform(rigToSource, pivot + direction * tucked);
        }
    }
}
