using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HairLayerContactJob : IJob
    {
        public HatContactMesh.Surface Hat;
        public HatContactMesh.Triangles Head;
        [ReadOnly] public NativeArray<float3> Offsets;
        [ReadOnly] public NativeArray<int> Indices, Weld, Groups;
        [ReadOnly] public NativeArray<float> Free, GroupPress, Skull;
        public NativeArray<float3> Positions, Before;
        public NativeArray<float> Hold;
        public bool AfterFree;
        public float4x4 ToRig, FromRig;
        public float3 Pivot;

        struct Constraint
        {
            public float3 Weight;
            public float Limit;
        }

        struct Patch
        {
            public int3 Vertices;
            public int End;
        }

        struct Rows : IDisposable
        {
            public NativeArray<Constraint> Values;
            public NativeArray<Patch> Patches;
            public NativeArray<byte> UnitScalpCaps;
            public int Count, PatchCount;

            public Rows(int triangles)
            {
                Values = default;
                Patches = new NativeArray<Patch>(triangles * 2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                UnitScalpCaps = default;
                Count = PatchCount = 0;
            }

            public void Add(Constraint row)
            {
                if (Count == Values.Length)
                {
                    var next = new NativeArray<Constraint>(math.max(128, Count * 2), Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                    if (Values.IsCreated) { NativeArray<Constraint>.Copy(Values, next, Count); Values.Dispose(); }
                    Values = next;
                }
                Values[Count++] = row;
            }

            public void ClosePatch(int3 vertices, int start)
            {
                if (start != Count) Patches[PatchCount++] = new Patch { Vertices = vertices, End = Count };
            }

            public void Dispose()
            {
                if (Values.IsCreated) Values.Dispose();
                Patches.Dispose();
                if (UnitScalpCaps.IsCreated) UnitScalpCaps.Dispose();
            }
        }

        public void Execute()
        {
            if (!AfterFree) Before.CopyFrom(Positions);
            int n = Positions.Length;
            using var seed = new NativeArray<float3>(n, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var rest = new NativeArray<float3>(n, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var links = new NativeArray<int>(n, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var mobility = new NativeArray<float2>(n, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var inverse = new NativeArray<float>(n, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            using var range = new NativeArray<float2>(n, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            Solve(seed, rest, links, mobility, inverse, range);
        }

        void Solve(NativeArray<float3> seed, NativeArray<float3> rest, NativeArray<int> links, NativeArray<float2> mobility, NativeArray<float> inverse, NativeArray<float2> range)
        {
            for (int v = 0; v < seed.Length; v++)
            {
                var offset = Offsets.Length > 0 ? Offsets[v] : float3.zero;
                var p = Positions[v];
                var before = Before[v];
                var posed = math.transform(ToRig, p + offset) - Pivot;
                var original = math.all(math.asuint(p) == math.asuint(before)) ? posed : math.transform(ToRig, before + offset) - Pivot;
                seed[v] = posed;
                rest[v] = original;
                float share = HatHairContactJob.PressableShare(v, Free, Groups, GroupPress);
                float least = share == 0f || math.all(posed == original) ? 1f : math.min(1f, math.length(posed) / math.max(math.length(original), 1e-5f));
                mobility[v] = new float2(share, least);
                int first = Weld[v];
                links[v] = first != v && share == mobility[first].x && math.all(seed[first] == posed) && math.all(rest[first] == original) ? first : v;
                range[v] = new float2(least, share == 0f ? 1f : float.PositiveInfinity);
            }
            var rows = new Rows(Indices.Length / 3);
            var hatFaces = new HairContactIndex();
            Span<float3> polygon = stackalloc float3[8];
            Span<float3> clipped = stackalloc float3[8];
            for (int t = 0; t < Indices.Length; t += 3)
            {
                var ids = new int3(links[Indices[t]], links[Indices[t + 1]], links[Indices[t + 2]]);
                if (mobility[ids.x].x + mobility[ids.y].x + mobility[ids.z].x == 0f) continue;
                var basis = new float3x3(seed[ids.x], seed[ids.y], seed[ids.z]);
                float determinant = math.determinant(basis);
                if (math.abs(determinant) < 1e-14f) continue;
                var dual = math.inverse(basis);
                var original = new float3x3(rest[ids.x], rest[ids.y], rest[ids.z]);
                Gather(Hat.TriangleView, true, 1f, ids, basis, dual, original, range, ref rows, ref hatFaces, polygon, clipped);
            }
            hatFaces.Dispose();
            int hatPatches = rows.PatchCount, start = 0;
            bool hasCompression = hatPatches != 0;
            for (int v = 0; v < seed.Length; v++)
            {
                float bound = math.max(1f, range[v].x);
                inverse[v] = bound;
                hasCompression |= bound > 1f;
            }
            if (!hasCompression)
            {
                for (int v = 0; v < Hold.Length; v++) Hold[v] = 0f;
                rows.Dispose();
                return;
            }
            for (int p = 0; p < hatPatches; p++)
            {
                var patch = rows.Patches[p]; var ids = patch.Vertices;
                var lowest = new float3(mobility[ids.x].y, mobility[ids.y].y, mobility[ids.z].y);
                var movable = new float3(mobility[ids.x].x, mobility[ids.y].x, mobility[ids.z].x) > 0f;
                var bound = new float3(inverse[ids.x], inverse[ids.y], inverse[ids.z]);
                for (; start < patch.End; start++)
                {
                    var row = rows.Values[start]; var w = row.Weight;
                    float residual = row.Limit - math.dot(w, lowest);
                    if (w.x > 0f && movable.x) bound.x = math.max(bound.x, lowest.x + residual / w.x);
                    if (w.y > 0f && movable.y) bound.y = math.max(bound.y, lowest.y + residual / w.y);
                    if (w.z > 0f && movable.z) bound.z = math.max(bound.z, lowest.z + residual / w.z);
                }
                inverse[ids.x] = bound.x; inverse[ids.y] = bound.y; inverse[ids.z] = bound.z;
            }
            var headFaces = new HairContactIndex();
            rows.UnitScalpCaps = new NativeArray<byte>(seed.Length, Allocator.Temp);
            for (int t = 0; t < Indices.Length; t += 3)
            {
                var ids = new int3(links[Indices[t]], links[Indices[t + 1]], links[Indices[t + 2]]);
                float compression = math.max(inverse[ids.x], math.max(inverse[ids.y], inverse[ids.z]));
                if (compression <= 1f) continue;
                var basis = new float3x3(seed[ids.x], seed[ids.y], seed[ids.z]);
                if (math.abs(math.determinant(basis)) < 1e-14f) continue;
                Gather(Head, false, 1f / compression, ids, basis, math.inverse(basis), new float3x3(rest[ids.x], rest[ids.y], rest[ids.z]), range, ref rows, ref headFaces, polygon, clipped);
            }
            headFaces.Dispose();
            for (int p = hatPatches; p < rows.PatchCount; p++)
            {
                var patch = rows.Patches[p]; var ids = patch.Vertices;
                var lowest = new float3(mobility[ids.x].y, mobility[ids.y].y, mobility[ids.z].y);
                var bound = new float3(inverse[ids.x], inverse[ids.y], inverse[ids.z]);
                for (; start < patch.End; start++)
                {
                    var row = rows.Values[start]; var w = -row.Weight;
                    float slack = math.max(0f, -row.Limit - math.dot(w, lowest));
                    if (w.x != 0f) bound.x = math.min(bound.x, lowest.x + slack / w.x);
                    if (w.y != 0f) bound.y = math.min(bound.y, lowest.y + slack / w.y);
                    if (w.z != 0f) bound.z = math.min(bound.z, lowest.z + slack / w.z);
                }
                inverse[ids.x] = bound.x; inverse[ids.y] = bound.y; inverse[ids.z] = bound.z;
            }
            var adjacentPress = new NativeArray<float>(seed.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            bool hasUncoveredCorner = false;
            for (int v = 0; v < seed.Length; v++)
            {
                if (rows.UnitScalpCaps[v] != 0) inverse[v] = 1f;
                bool needsSupport = inverse[v] > 1f && range[v].x <= 1f;
                if (needsSupport)
                {
                    float radius = math.length(seed[v]);
                    needsSupport = !math.isfinite(Hat.FirstHit(seed[v] / radius, 0f, float.PositiveInfinity));
                }
                adjacentPress[v] = needsSupport ? 0f : -1f;
                hasUncoveredCorner |= needsSupport;
            }
            if (hasUncoveredCorner) GatherAdjacentPress(links, seed, rest, range, adjacentPress);
            for (int v = 0; v < seed.Length; v++)
            {
                var span = range[v];
                float allowed = inverse[v];
                float pressure = adjacentPress[v];
                if (pressure >= 0f)
                {
                    float radius = math.length(seed[v]);
                    allowed = math.min(allowed, radius / math.max(radius - pressure - HatSkinTuck.Margin, 1e-5f));
                }
                if (allowed < span.x)
                {
                    float radius = math.length(seed[v]);
                    if (!math.isfinite(Hat.FirstHit(seed[v] / radius, radius / allowed + HatHairReaction.SkinLayer, float.PositiveInfinity))) allowed = span.x;
                }
                span.y = math.min(span.y, allowed);
                span.x = math.min(span.x, span.y);
                range[v] = span;
                inverse[v] = math.clamp(1f, span.x, span.y);
            }
            adjacentPress.Dispose();
            Project(ref rows, hatPatches, mobility, inverse, range);
            rows.Dispose();
            for (int v = 0; v < seed.Length; v++)
            {
                float q = inverse[links[v]];
                if (Hold.Length != 0)
                {
                    float pressed = math.max(0f, 1f - 1f / q) * math.length(seed[v]);
                    Hold[v] = mobility[v].x * math.saturate(pressed / HatHairReaction.HeldOver);
                }
                if (q == 1f) continue;
                var offset = Offsets.Length > 0 ? Offsets[v] : float3.zero;
                Positions[v] = math.transform(FromRig, Pivot + seed[v] / q) - offset;
            }
        }

        void GatherAdjacentPress(NativeArray<int> links, NativeArray<float3> seed, NativeArray<float3> rest, NativeArray<float2> range, NativeArray<float> adjacentPress)
        {
            for (int t = 0; t < Indices.Length; t += 3)
            {
                var ids = new int3(links[Indices[t]], links[Indices[t + 1]], links[Indices[t + 2]]);
                var bounds = new float3(adjacentPress[ids.x], adjacentPress[ids.y], adjacentPress[ids.z]);
                var needed = bounds >= 0f;
                if (!math.any(needed)) continue;
                float depth = 0f;
                for (int k = 0; k < 3; k++)
                {
                    int v = ids[k];
                    depth = math.max(depth, math.length(rest[v]) - math.length(seed[v]) / math.max(1f, range[v].x));
                }
                if (needed.x) adjacentPress[ids.x] = math.max(bounds.x, depth);
                if (needed.y) adjacentPress[ids.y] = math.max(bounds.y, depth);
                if (needed.z) adjacentPress[ids.z] = math.max(bounds.z, depth);
            }
        }

        static void Project(ref Rows rows, int hatPatches, NativeArray<float2> mobility, NativeArray<float> inverse, NativeArray<float2> range)
        {
            int start = 0, count = 0, patches = 0, inwardPatches = 0;
            for (int p = 0; p < rows.PatchCount; p++)
            {
                var patch = rows.Patches[p]; var ids = patch.Vertices;
                bool inward = p < hatPatches;
                var worst = inward ? new float3(range[ids.x].x, range[ids.y].x, range[ids.z].x) : new float3(range[ids.x].y, range[ids.y].y, range[ids.z].y);
                int previous = count;
                for (; start < patch.End; start++)
                {
                    var row = rows.Values[start]; var w = row.Weight;
                    if (math.csum(math.select(0f, w * worst, w != 0f)) < row.Limit) rows.Values[count++] = row;
                }
                if (count == previous) continue;
                patch.End = count;
                rows.Patches[patches++] = patch;
                if (inward) inwardPatches++;
            }
            for (int pass = 0; pass < 16; pass++)
            {
                float movement = 0f;
                start = 0;
                for (int p = 0; p < patches; p++)
                {
                    var patch = rows.Patches[p]; var ids = patch.Vertices;
                    var q = new float3(inverse[ids.x], inverse[ids.y], inverse[ids.z]);
                    bool inward = p < inwardPatches;
                    var bound = inward ? new float3(range[ids.x].y, range[ids.y].y, range[ids.z].y) : new float3(range[ids.x].x, range[ids.y].x, range[ids.z].x);
                    var share = new float3(mobility[ids.x].x, mobility[ids.y].x, mobility[ids.z].x);
                    for (; start < patch.End; start++)
                    {
                        var row = rows.Values[start]; var w = row.Weight;
                        float error = row.Limit - math.dot(w, q);
                        if (error <= 1e-5f) continue;
                        var step = w * share;
                        var initial = q;
                        for (int active = 0; active < 3 && error > 1e-5f; active++)
                        {
                            step = math.select(0f, step, inward ? bound > q : bound < q);
                            float denom = math.dot(w, step);
                            if (denom < 1e-10f) break;
                            float3 next = q + step * (error / denom);
                            q = inward ? math.min(bound, next) : math.max(bound, next);
                            error = row.Limit - math.dot(w, q);
                        }
                        movement = math.max(movement, math.cmax(math.abs(q - initial)));
                    }
                    inverse[ids.x] = q.x; inverse[ids.y] = q.y; inverse[ids.z] = q.z;
                }
                if (movement < .0001f) break;
            }
        }

        void Gather(HatContactMesh.Triangles mesh, bool ceiling, float depthFraction, int3 ids, float3x3 basis, float3x3 dual, float3x3 original, NativeArray<float2> range, ref Rows rows, ref HairContactIndex index, Span<float3> polygon, Span<float3> clipped)
        {
            var planes = math.transpose(dual);
            var depth = planes.c0 + planes.c1 + planes.c2;
            float band = 1f - depthFraction + (ceiling ? HatSkinTuck.Margin : HatHairReaction.SkinLayer) * math.length(depth);
            int start = rows.Count;
            bool sameBasis = !ceiling && (!AfterFree || (math.all(math.asuint(basis.c0) == math.asuint(original.c0))
                && math.all(math.asuint(basis.c1) == math.asuint(original.c1)) && math.all(math.asuint(basis.c2) == math.asuint(original.c2))));
            int unitCaps = sameBasis ? rows.UnitScalpCaps[ids.x] | (rows.UnitScalpCaps[ids.y] << 1) | (rows.UnitScalpCaps[ids.z] << 2) : 0;
            bool canFinishAtUnitCaps = sameBasis && range[ids.x].x <= 1f && range[ids.y].x <= 1f && range[ids.z].x <= 1f;
            if (canFinishAtUnitCaps && unitCaps == 7) return;
            var candidates = index.Query(mesh, basis);
            while (candidates.Next(out int j))
            {
                var face = mesh.Faces[j]; var a = mesh.Points[face.x]; var b = mesh.Points[face.y]; var c = mesh.Points[face.z];
                var x = math.mul(dual, a); var y = math.mul(dual, b); var z = math.mul(dual, c);
                if (math.any(math.max(x, math.max(y, z)) < 0f)) continue;
                float sx = math.csum(x), sy = math.csum(y), sz = math.csum(z);
                if (ceiling ? math.min(sx, math.min(sy, sz)) > 1f + band : math.max(sx, math.max(sy, sz)) < 1f - band) continue;
                Overlap(ceiling, ids, basis, original, ceiling ? Hat.AuthoredFaceCoordinates[j] : default, x, y, z, range, ref rows, polygon, clipped, sameBasis, ref unitCaps);
                if (canFinishAtUnitCaps && unitCaps == 7) break;
            }
            if ((unitCaps & 1) != 0) rows.UnitScalpCaps[ids.x] = 1;
            if ((unitCaps & 2) != 0) rows.UnitScalpCaps[ids.y] = 1;
            if ((unitCaps & 4) != 0) rows.UnitScalpCaps[ids.z] = 1;
            rows.ClosePatch(ids, start);
        }

        void Overlap(bool ceiling, int3 ids, float3x3 basis, float3x3 original, float3x3 authoredFabric, float3 a, float3 b, float3 c, NativeArray<float2> range, ref Rows rows, Span<float3> first, Span<float3> second, bool sameBasis, ref int unitCaps)
        {
            first[0] = a; first[1] = b; first[2] = c;
            int count = 3;
            var clipped = math.min(a, math.min(b, c)) < 0f;
            if (clipped.x) ClipPlane(ref first, ref second, ref count, 0);
            if (clipped.y && count > 0) ClipPlane(ref first, ref second, ref count, 1);
            if (clipped.z && count > 0) ClipPlane(ref first, ref second, ref count, 2);
            for (int i = 0; i < count; i++)
            {
                var h = math.max(float3.zero, first[i]); float sum = math.csum(h);
                if (sum <= 1e-6f) continue;
                var w = h / sum; var at = math.mul(basis, w); float radius = math.length(at);
                if (radius < 1e-5f) continue;
                float d = sum * radius;
                int corner = w.x > .99999f ? 0 : w.y > .99999f ? 1 : w.z > .99999f ? 2 : -1;
                float limit;
                if (ceiling)
                {
                    if (d >= radius + HatSkinTuck.Margin) continue;
                    float skull = DirectionLookup.Read(Skull, DirectionLookup.Find(at / radius, DirectionGrid.Width, DirectionGrid.Height));
                    if (d < skull) continue;
                    float clearance = d - HatSkinTuck.Margin;
                    var made = math.mul(original, w);
                    var material = math.mul(authoredFabric, made);
                    float sumMade = math.csum(material);
                    if (sumMade > 0f)
                    {
                        float allowance = math.max(0f, math.length(made) * (1f - 1f / sumMade) + HatSkinTuck.Margin);
                        if (allowance > 0f && math.any(material < 0f))
                        {
                            var normals = math.transpose(authoredFabric);
                            var lengths = new float3(math.lengthsq(normals.c0), math.lengthsq(normals.c1), math.lengthsq(normals.c2));
                            float outside = -math.cmin(material * math.rsqrt(lengths));
                            allowance *= 1f - math.smoothstep(0f, HatSkinTuck.Margin, outside);
                        }
                        clearance += allowance;
                    }
                    if (clearance >= radius) continue;
                    limit = radius / math.max(clearance, 1e-5f);
                }
                else
                {
                    float floor = math.min(d + HatHairReaction.SkinLayer, sameBasis ? radius : math.length(math.mul(original, w)));
                    if (floor <= 1e-5f) continue;
                    if (corner < 0 && sameBasis && floor == radius && math.csum(w) >= 1f)
                    {
                        unitCaps |= (w.x > 0f ? 1 : 0) | (w.y > 0f ? 2 : 0) | (w.z > 0f ? 4 : 0);
                        continue;
                    }
                    limit = -radius / floor;
                    w = -w;
                }
                if (corner < 0) rows.Add(new Constraint { Weight = w, Limit = limit });
                else
                {
                    int v = ids[corner]; var span = range[v];
                    if (Free.Length != 0 && HatHairContactJob.PressableShare(v, Free, Groups, GroupPress) == 0f) continue;
                    if (ceiling) span.x = math.max(span.x, limit); else span.y = math.min(span.y, -limit);
                    range[v] = span;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void ClipPlane(ref Span<float3> input, ref Span<float3> output, ref int count, int axis)
        {
            int next = 0;
            var prior = input[count - 1];
            float previous = axis == 0 ? prior.x : axis == 1 ? prior.y : prior.z;
            for (int i = 0; i < count; i++)
            {
                var point = input[i];
                float distance = axis == 0 ? point.x : axis == 1 ? point.y : point.z;
                if ((distance < 0f) != (previous < 0f)) output[next++] = math.lerp(prior, point, previous / (previous - distance));
                if (distance >= 0f) output[next++] = point;
                prior = point;
                previous = distance;
            }
            var swap = input; input = output; output = swap;
            count = next;
        }
    }
}
