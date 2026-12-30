using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        // ---------- exported prefabs ----------
        // An exported prefab has no generator behind it, so nothing on it says which parts are glasses. The export adds
        // to each women's face mesh it saves the lid and smile shapes this component builds on the generator's character,
        // from the character as exported, stopped short of the glasses it wears; on the prefab they're used as they are
        // (BakedLids), so the face behaves as it did in the generator. Men blink with the rig's own shape: nothing to add.
        internal sealed class ExportShape { public string Name; public Vector3[] Vertices, Normals, Tangents; }

        // The shapes to add, by the generator mesh each saved face mesh is a copy of. With the glasses settings of the
        // character's own Character Look, if it has one.
        internal static Dictionary<Mesh, List<ExportShape>> BakeForExport(CharacterAssembly source)
        {
            var result = new Dictionary<Mesh, List<ExportShape>>();
            var animator = source != null && source.Rig.IsBound ? source.Rig.Animator : null;
            if (animator == null) return result;
            var settings = animator.GetComponentsInParent<CharacterLook>(true).FirstOrDefault();
            // A stand-in that is never enabled: nothing of it runs, and the character's own Character Look is left alone.
            var holder = new GameObject("Character Look export") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            try
            {
                var look = holder.AddComponent<CharacterLook>();
                if (settings != null) { look.LidsStopAtGlasses = settings.LidsStopAtGlasses; look.GlassesMargin = settings.GlassesMargin; }
                look.Bind(animator);
                if (!look.IsBound) return result;
                look.CollectGlasses(source);
                var groups = source.RenderSet.Groups.Where(g => g != null && g.Renderer != null && g.Artifact != null && g.Artifact.Mesh != null).ToList();
                if (groups.Any(g => FindShape(g.Artifact.Mesh, BlinkShape) >= 0)) return result; // the rig's blink: a man
                look.ReadCorrectives(source, groups.Select(g => g.Artifact.Mesh));
                foreach (var g in groups)
                {
                    var r = g.Renderer; var mesh = g.Artifact.Mesh;
                    if (result.ContainsKey(mesh) || !mesh.isReadable || !g.Artifact.FaceEligible) continue;
                    int sleepy = mesh.GetBlendShapeIndex("EX_Sleepy_MClosed"), relaxed = mesh.GetBlendShapeIndex("EX_Relaxed_MClosed");
                    int headIndex = Array.IndexOf(r.bones, look._head);
                    bool head = HasHeadBlink(mesh);
                    if ((!head && (sleepy < 0 || relaxed < 0)) || headIndex < 0 || headIndex >= mesh.bindposes.Length) continue;
                    var built = look.BuildLids(r, mesh, head, sleepy, relaxed, headIndex);
                    var shapes = new List<ExportShape>();
                    try { for (int i = mesh.blendShapeCount; i < built.Copy.blendShapeCount; i++) shapes.Add(Frame(built.Copy, i)); }
                    finally { DestroyImmediate(built.Copy); }
                    if (shapes.Count > 0) result[mesh] = shapes;
                }
            }
            finally { DestroyImmediate(holder); }
            return result;
        }

        // One of the shapes added to a copy (one frame, at weight 100).
        static ExportShape Frame(Mesh mesh, int shape)
        {
            int n = mesh.vertexCount;
            var s = new ExportShape { Name = mesh.GetBlendShapeName(shape), Vertices = new Vector3[n], Normals = new Vector3[n], Tangents = new Vector3[n] };
            mesh.GetBlendShapeFrameVertices(shape, 0, s.Vertices, s.Normals, s.Tangents);
            return s;
        }

        // Adds them to the saved copy of a face mesh, after its own channels, so those keep their indices.
        internal static void AddExportShapes(Mesh mesh, List<ExportShape> shapes)
        {
            foreach (var s in shapes)
                if (mesh.GetBlendShapeIndex(s.Name) < 0 && s.Vertices.Length == mesh.vertexCount)
                    mesh.AddBlendShapeFrame(s.Name, 100f, s.Vertices, s.Normals, s.Tangents);
        }

        internal static Dictionary<SkinnedMeshRenderer, Dictionary<string, float>> DesignedFaceWeights(CharacterAssembly source)
        {
            var result = new Dictionary<SkinnedMeshRenderer, Dictionary<string, float>>();
            var animator = source != null && source.Rig.IsBound ? source.Rig.Animator : null;
            if (animator == null) return result;
            foreach (var look in animator.GetComponentsInParent<CharacterLook>(true))
                if (look._animator == animator) look.CollectDesignedWeights(result);
            return result;
        }

        void CollectDesignedWeights(Dictionary<SkinnedMeshRenderer, Dictionary<string, float>> into)
        {
            foreach (var shape in _shapes)
            {
                if (shape.Renderer == null || shape.Renderer.sharedMesh == null || shape.Index >= shape.Renderer.sharedMesh.blendShapeCount) continue;
                if (!_shapeState.TryGetValue(shape, out var state)) continue;
                if (!into.TryGetValue(shape.Renderer, out var weights)) into[shape.Renderer] = weights = new Dictionary<string, float>(StringComparer.Ordinal);
                weights[shape.Name] = state.Base;
            }
        }
    }
}
