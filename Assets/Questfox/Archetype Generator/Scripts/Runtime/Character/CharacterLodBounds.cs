using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static partial class CharacterLodBounds
    {
        internal static Bounds Compute(CharacterRenderSet renderSet, CharacterRigBinding rig, Transform actor, CharacterCatalogSO catalog, CharacterBounds deformation, Cache cache)
        {
            var toActor = actor.worldToLocalMatrix * rig.Root.localToWorldMatrix;
            bool moved = cache.PrepareBones(rig, toActor);
            Vector3 origin = toActor.MultiplyPoint3x4(Vector3.zero), min = origin, max = origin;
            foreach (var group in renderSet.Groups)
            {
                float scale = group.Artifact.Envelopes.Count > 0 ? deformation.EnvelopeScaleFor(group.Renderer) : 1f;
                bool known = cache.Entries.TryGetValue(group, out var entry);
                bool current = known && entry.Artifact == group.Artifact && entry.Revision == group.Artifact.Revision && Same(entry.Scale, scale);
                if (!current || moved)
                {
                    if (entry == null) cache.Entries[group] = entry = new CacheEntry();
                    entry.Artifact = group.Artifact; entry.Revision = group.Artifact.Revision; entry.Scale = scale;
                    Measure(group, rig, catalog, scale, toActor, cache, out entry.Min, out entry.Max);
                }
                min = Vector3.Min(min, entry.Min);
                max = Vector3.Max(max, entry.Max);
            }
            if (cache.Entries.Count > renderSet.Groups.Count)
            {
                var live = new HashSet<RenderGroupInstance>(renderSet.Groups);
                var stale = new List<RenderGroupInstance>();
                foreach (var key in cache.Entries.Keys) if (!live.Contains(key)) stale.Add(key);
                foreach (var key in stale) cache.Entries.Remove(key);
            }
            var result = new Bounds();
            result.SetMinMax(min, max);
            return result;
        }

        private static void Measure(RenderGroupInstance group, CharacterRigBinding rig, CharacterCatalogSO catalog, float scale, Matrix4x4 toActor, Cache cache, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            max = -min;
            if (group.Artifact.Envelopes.Count > 0)
            {
                foreach (var envelope in group.Artifact.Envelopes)
                    Include(ref min, ref max, new Bounds(envelope.BoneLocalBounds.center, envelope.BoneLocalBounds.size * scale),
                        cache.BoneToActorFor(envelope.RigBoneIndex));
            }
            else
            {
                var source = group.Plan.Sources[0];
                var part = catalog.PartAssets[source.PartIndex];
                Include(ref min, ref max, part.Variants[source.VariantIndex].SourceMeshBounds, toActor * part.SourceToRig);
            }
        }

        // Before any geometry exists: the selected parts' source meshes in the rest pose.
        internal static Bounds Estimate(ResolvedCharacter resolved, CharacterCatalogSO catalog, CharacterRigBinding rig, Matrix4x4 rigToActor)
        {
            var result = new Bounds(rigToActor.MultiplyPoint3x4(Vector3.zero), Vector3.zero);
            foreach (var part in resolved.Parts)
            {
                var asset = catalog.PartAssets[part.PartIndex];
                if (!asset.ShellOnly) Encapsulate(ref result, asset.GeometryAt(0).SourceMeshBounds, rigToActor * SourceToRest(asset, resolved.BodyIndex, rig));
            }
            return result;
        }

        // Skinning places vertices through the bind poses; SourceToRig can carry a unit scale the bind poses undo
        // (a straw hat estimated 90 m wide through it).
        private static Matrix4x4 SourceToRest(CompiledPartSO asset, int body, CharacterRigBinding rig)
        {
            var map = asset.BodyBoneMaps.Find(candidate => candidate.BodyIndex == body);
            var mesh = asset.GeometryAt(0).SourceMesh;
            if (map == null || mesh.bindposeCount == 0) return asset.SourceToRig;
            int bone = System.Array.FindIndex(map.BoneIndices, index => index >= 0);
            return bone < 0 || bone >= mesh.bindposeCount ? asset.SourceToRig : rig.RestBoneToRoot(map.BoneIndices[bone]) * mesh.bindposes[bone];
        }

        private static Vector3 Corner(Bounds source, int corner) => source.center + Vector3.Scale(source.extents,
            new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));

        private static void Include(ref Vector3 min, ref Vector3 max, Bounds source, Matrix4x4 matrix)
        {
            Vector3 center = matrix.MultiplyPoint3x4(source.center), e = source.extents;
            var reach = new Vector3(
                Mathf.Abs(matrix.m00) * e.x + Mathf.Abs(matrix.m01) * e.y + Mathf.Abs(matrix.m02) * e.z,
                Mathf.Abs(matrix.m10) * e.x + Mathf.Abs(matrix.m11) * e.y + Mathf.Abs(matrix.m12) * e.z,
                Mathf.Abs(matrix.m20) * e.x + Mathf.Abs(matrix.m21) * e.y + Mathf.Abs(matrix.m22) * e.z);
            min = Vector3.Min(min, center - reach);
            max = Vector3.Max(max, center + reach);
        }

        private static void Encapsulate(ref Bounds target, Bounds source, Matrix4x4 matrix)
        {
            for (int corner = 0; corner < 8; corner++) target.Encapsulate(matrix.MultiplyPoint3x4(Corner(source, corner)));
        }

        private static bool Same(float a, float b) => System.BitConverter.SingleToInt32Bits(a) == System.BitConverter.SingleToInt32Bits(b);

        private static bool Same(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++) if (!Same(a[i], b[i])) return false;
            return true;
        }
    }
}
