using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS
{
    internal static class SkinDetailWarmup
    {
        private static bool _scheduled;
        private static Camera _camera;
        private static Mesh _mesh;
        private static readonly List<Material> _materials = new();

        internal static void Schedule(Camera camera)
        {
            if (_scheduled) return;
            _scheduled = true;
            _camera = camera;
            var catalog = CharacterContent.LoadCatalog();
            foreach (var descriptor in catalog.Materials)
            {
                if (!descriptor.IsBodyMaterial) continue;
                var material = new Material(descriptor.DirectSkinMaterial);
                material.SetFloat(SkinDetailBinding.Keyword, 1f);
                material.EnableKeyword(SkinDetailBinding.Keyword);
                _materials.Add(material);
            }
            var vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            var triangle = new[] { 0, 1, 2 };
            _mesh = new Mesh { name = "SkinDetailWarmup" };
            _mesh.SetVertices(vertices);
            _mesh.SetTriangles(triangle, 0);

            RenderPipelineManager.beginCameraRendering += Draw;
            RenderPipelineManager.endCameraRendering += Finish;
        }

        private static void Draw(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera) return;

            var layer = 0;
            while ((camera.cullingMask & (1 << layer)) == 0) layer++;

            var transform = camera.transform;
            var inFrontOfNearPlane = transform.position + transform.forward * (camera.nearClipPlane + 0.05f);
            var objectToWorld = Matrix4x4.TRS(inFrontOfNearPlane, transform.rotation, Vector3.one * 0.0001f);
            foreach (var material in _materials)
                Graphics.DrawMesh(_mesh, objectToWorld, material, layer, camera);
        }

        private static void Finish(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera) return;
            RenderPipelineManager.beginCameraRendering -= Draw;
            RenderPipelineManager.endCameraRendering -= Finish;
            foreach (var material in _materials) Object.Destroy(material);
            _materials.Clear();
            Object.Destroy(_mesh);
            _camera = null;
        }
    }
}
