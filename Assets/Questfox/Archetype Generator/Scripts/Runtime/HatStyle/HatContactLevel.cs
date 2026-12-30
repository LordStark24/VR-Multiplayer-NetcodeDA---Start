using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal sealed class HatContactLevel : IDisposable
    {
        List<ResolvedPart> _parts;
        List<ResolvedMorph> _morphs;
        readonly int _body;
        readonly string _hat, _key;
        HatRoofAtlas.Builder _builder;
        HatRoofAtlas _atlas;
        JobHandle _fence;
        const int GuardSamples = 256;
        internal NativeArray<float3> HatSamples;
        internal NativeArray<float> Guard;
        internal readonly HatContactMesh Crown;
        internal readonly HatScalpContact Head;

        const float BrimClearance = .002f;

        internal HatContactLevel(ResolvedCharacter resolved, CharacterCatalogSO catalog, Matrix4x4 headRest, int level, Vector3 pivot, float[] foot)
        {
            _parts = resolved.Parts;
            _morphs = resolved.Morphs;
            _body = resolved.BodyIndex;
            _hat = resolved.HatDefinitionId;
            _key = KeyOf(resolved, catalog);
            var body = catalog.BodyAssets[resolved.BodyIndex];
            var hats = new List<Vector3>(); var support = new List<Vector3>();
            var hatIndices = new List<int>(); var bodyIndices = new List<int>();
            var allHat = new List<int>();
            var hatParts = new List<int>();
            foreach (var part in resolved.Parts)
                if (part.DefinitionId == resolved.HatDefinitionId) hatParts.Add(part.PartIndex);
            var surface = HatHairReaction.SurfaceFor(resolved, catalog, body, headRest, pivot, hatParts, level);
            for (int at = 0; at < surface.Points.Count; at++) Gather(surface.Points[at], surface.Triangles[at], true);
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId == resolved.HatDefinitionId || part.Role != (int)PartRole.BodyPart) continue;
                if (HatHairReaction.TryRigGeometry(resolved, catalog, body, headRest, part.PartIndex, null, out var points, out var indices, level)) Gather(points, indices, false);
            }

            var hatPoints = hats.ToArray(); var bodyPoints = support.ToArray();
            Crown = new HatContactMesh(hats, allHat, pivot, true);
            Head = CharacterRuntimeHost.Instance.Content.ScalpContact.Create(level, support, bodyIndices, pivot);
            int stride = Math.Max(1, (hatPoints.Length + GuardSamples - 1) / GuardSamples);
            HatSamples = new NativeArray<float3>((hatPoints.Length + stride - 1) / stride, Allocator.Persistent);
            for (int i = 0; i < HatSamples.Length; i++) HatSamples[i] = hatPoints[i * stride];
            Guard = new NativeArray<float>(1, Allocator.Persistent);
            if (hatIndices.Count == 0) return;
            _builder = new HatRoofAtlas.Builder(new[]
            {
                new HatRoofAtlas.Surface(hatPoints, new[] {hatIndices.ToArray()}, true),
                new HatRoofAtlas.Surface(bodyPoints, new[] {bodyIndices.ToArray()}, false)
            }, true, level == 0 ? 1f : math.min(5f, math.rsqrt(catalog.LodLayout.Levels[level - 1].TransitionHeight)));
            _builder.Write(0, hatPoints);
            _builder.Write(1, bodyPoints);
            _fence = _builder.Schedule();
            JobHandle.ScheduleBatchedJobs();

            void Gather(Vector3[] points, int[] indices, bool hat)
            {
                var vertices = hat ? hats : support;
                var triangles = hat ? hatIndices : bodyIndices;
                int offset = vertices.Count;
                if (hat) foreach (int i in indices) allHat.Add(offset + i);
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    var centre = (points[indices[t]] + points[indices[t + 1]] + points[indices[t + 2]]) / 3f;
                    if (hat && !OutsideBand(centre, pivot, foot)) continue;
                    triangles.Add(indices[t] + offset);
                    triangles.Add(indices[t + 1] + offset);
                    triangles.Add(indices[t + 2] + offset);
                }
                vertices.AddRange(points);
            }
        }

        internal bool Matches(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (ReferenceEquals(_parts, resolved.Parts) && ReferenceEquals(_morphs, resolved.Morphs)) return true;
            if (resolved.BodyIndex != _body || resolved.HatDefinitionId != _hat || KeyOf(resolved, catalog) != _key) return false;
            _parts = resolved.Parts;
            _morphs = resolved.Morphs;
            return true;
        }

        static bool OutsideBand(Vector3 centre, Vector3 pivot, float[] foot)
        {
            var across = new Vector2(centre.x - pivot.x, centre.z - pivot.z);
            return across.magnitude > HatSkinTuck.FootAt(foot, pivot, centre) + BrimClearance;
        }

        static string KeyOf(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            var parts = new List<int>();
            foreach (var part in resolved.Parts)
                if (part.DefinitionId == resolved.HatDefinitionId || part.Role == (int)PartRole.BodyPart) parts.Add(part.PartIndex);
            return HatHairReaction.PartsKey(resolved, catalog, parts, null);
        }

        internal HatRoofAtlas Surface
        {
            get
            {
                if (_builder != null)
                {
                    _fence.Complete();
                    _builder.TryComplete(out _atlas);
                    _builder.Dispose();
                    _builder = null;
                }
                return _atlas;
            }
        }

        public void Dispose()
        {
            _fence.Complete();
            _builder?.Dispose();
            _atlas?.Dispose();
            Crown.Dispose(); Head.Dispose();
            HatSamples.Dispose();
            Guard.Dispose();
        }
    }
}
