using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        bool CanDerive(Mesh mesh)
        {
            var assembly = _manager != null ? _manager.Assembly : null;
            if (assembly == null) return mesh.isReadable;
            foreach (var group in assembly.RenderSet.Groups)
                if (group.Artifact.Mesh == mesh) return group.Artifact.FaceEligible && mesh.isReadable;
            return mesh.isReadable;
        }

        bool ExclusiveFace(Mesh mesh)
        {
            var assembly = _manager != null ? _manager.Assembly : null;
            return assembly != null && assembly.RenderSet.Groups.Any(group => group.Artifact.Exclusive)
                && assembly.RenderSet.Groups.Any(group => group.Artifact.Mesh == mesh);
        }

        internal static void RefreshHatRest(CharacterAssembly assembly)
        {
            var looks = new HashSet<CharacterLook>(assembly.Owner.GetComponentsInParent<CharacterLook>(true));
            foreach (var look in assembly.Owner.GetComponentsInChildren<CharacterLook>(true)) looks.Add(look);
            foreach (var look in looks)
            {
                if (!look.isActiveAndEnabled) continue;
                if (look._manager == null) look.Scan(look.Now);
                if (look._manager != assembly.Owner) continue;
                look.CollectGlasses(assembly);
                look._copiesGlassesSig = look._glassesSig;
                foreach (var pair in look._lidCopies.ToArray())
                {
                    var group = assembly.RenderSet.Groups.FirstOrDefault(value => value.Artifact.Mesh == pair.Key);
                    if (group == null || pair.Value.Baked) continue;
                    var renderer = group.Renderer; var source = pair.Key;
                    var build = group.Artifact.Exclusive ? group.Artifact.EditableBuild : null;
                    int head = Array.IndexOf(renderer.bones, look._head);
                    if (head < 0) continue;
                    if (look.TryKeepLids(pair.Value, renderer, source, head, build?.VertexRevision ?? pair.Value.VertexRevision, out bool reshaped))
                    {
                        if (build != null && pair.Value.VertexRevision != build.VertexRevision) build.WriteVertices(pair.Value.Copy, pair.Value.VertexRevision);
                        if (reshaped) RealizeLids(renderer, source, pair.Value, false);
                        if (build != null)
                        {
                            if (pair.Value.InfluenceRevision != build.InfluenceRevision) build.WriteInfluences(pair.Value.Copy);
                            pair.Value.VertexRevision = build.VertexRevision;
                            pair.Value.InfluenceRevision = build.InfluenceRevision;
                        }
                        if (renderer == look._lidRenderer) look._lidGap = pair.Value.Gap;
                        continue;
                    }
                    if (build == null) { look._copiesGlassesSig = ""; continue; }
                    var weights = Weights(renderer);
                    var built = look.BuildLids(renderer, source, HasHeadBlink(source), source.GetBlendShapeIndex("EX_Sleepy_MClosed"), source.GetBlendShapeIndex("EX_Relaxed_MClosed"), head, pair.Value.Copy, pair.Value.State, pair.Value.Frames);
                    built.Users = 1;
                    build.WriteInfluences(built.Copy);
                    built.VertexRevision = build.VertexRevision;
                    built.InfluenceRevision = build.InfluenceRevision;
                    look._lidCopies[source] = built;
                    if (built.Measure != null) look._measures[built.Copy] = look._measures[source] = built.Measure;
                    if (renderer == look._lidRenderer) { look._lidMeasure = built.Measure; look._lidGap = built.Gap; }
                    Restore(renderer, weights);
                }
                look.RescanShapes(assembly, true);
            }
        }

        static float[] Weights(SkinnedMeshRenderer renderer)
        {
            var weights = new float[renderer.sharedMesh.blendShapeCount];
            for (int i = 0; i < weights.Length; i++) weights[i] = renderer.GetBlendShapeWeight(i);
            return weights;
        }

        static void Restore(SkinnedMeshRenderer renderer, float[] weights)
        {
            for (int i = 0; i < Math.Min(weights.Length, renderer.sharedMesh.blendShapeCount); i++) renderer.SetBlendShapeWeight(i, weights[i]);
        }

        static void RealizeLids(SkinnedMeshRenderer renderer, Mesh source, SharedLids lids, bool copyStreams = true)
        {
            var weights = Weights(renderer);
            if (copyStreams) CopyStreams(source, lids.Copy);
            lids.Copy.bounds = source.bounds;
            ReplaceCanonicalFrames(source, lids.Copy, lids.Frames != null && lids.Frames.Revision == lids.State.SourceFrames ? lids.Frames : null);
            foreach (var shape in lids.State.Shapes)
                lids.Copy.AddBlendShapeFrame(shape.Name, 100f, shape.D, ReferenceEquals(shape.N, lids.State.Zero) ? null : shape.N, ReferenceEquals(shape.T, lids.State.Zero) ? null : shape.T);
            FindAddedShapes(lids, lids.Copy);
            Restore(renderer, weights);
        }

        int FramesOf(Mesh mesh)
        {
            var assembly = _manager != null ? _manager.Assembly : null;
            var group = assembly != null ? assembly.RenderSet.Groups.FirstOrDefault(value => value.Artifact.Mesh == mesh) : null;
            return group != null && group.Artifact.EditableBuild != null ? group.Artifact.EditableBuild.FrameRevision : -1;
        }

        string CorrectiveSignature() => _correctiveSignature;
    }
}
