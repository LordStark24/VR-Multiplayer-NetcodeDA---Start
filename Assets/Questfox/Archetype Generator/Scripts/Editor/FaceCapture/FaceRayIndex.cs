using System;
using Unity.Collections;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceRayIndex : IDisposable
    {
        private readonly SurfaceTransferSurface _surface;
        private readonly int[] _vertexIds;

        internal FaceRayIndex(Vector3[] vertices, int[] triangles, int[] vertexIds = null)
        {
            _surface = SurfaceTransferSurface.Build(vertices, triangles);
            _vertexIds = vertexIds ?? Identity(vertices.Length);
        }

        internal void Update(Vector3[] vertices) => _surface.UpdateVertices(vertices);

        internal float[] FirstHits(Vector3[] origins, Vector3[] directions, float maxDistance, bool cullBackFaces)
        {
            var hits = new float[origins.Length];
            if (origins.Length == 0) return hits;
            if (origins.Length != directions.Length) throw new ArgumentException("One direction per origin", nameof(directions));
            using var originBuffer = FaceRayCast.Float3(origins);
            using var directionBuffer = FaceRayCast.Float3(directions);
            using var result = new NativeArray<float>(origins.Length, Allocator.TempJob);
            _surface.FirstHits(originBuffer, directionBuffer, maxDistance, cullBackFaces, result);
            result.CopyTo(hits);
            return hits;
        }

        internal int[] Crossings(Vector3[] starts, Vector3[] ends, int[] skipA, int[] skipB, float skipRadius)
        {
            var crossed = new int[starts.Length];
            if (starts.Length == 0) return crossed;
            if (starts.Length != ends.Length || starts.Length != skipA.Length || starts.Length != skipB.Length)
                throw new ArgumentException("Crossing buffers must have one entry per segment");
            using var startBuffer = FaceRayCast.Float3(starts);
            using var endBuffer = FaceRayCast.Float3(ends);
            using var skipABuffer = new NativeArray<int>(skipA, Allocator.TempJob);
            using var skipBBuffer = new NativeArray<int>(skipB, Allocator.TempJob);
            using var idBuffer = new NativeArray<int>(_vertexIds, Allocator.TempJob);
            using var result = new NativeArray<int>(starts.Length, Allocator.TempJob);
            _surface.Crossings(startBuffer, endBuffer, idBuffer, skipABuffer, skipBBuffer, skipRadius, result);
            result.CopyTo(crossed);
            return crossed;
        }

        private static int[] Identity(int length)
        {
            var ids = new int[length];
            for (int index = 0; index < length; index++) ids[index] = index;
            return ids;
        }

        public void Dispose() => _surface.Dispose();
    }
}
