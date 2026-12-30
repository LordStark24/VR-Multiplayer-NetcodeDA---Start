using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS
{
    internal sealed partial class GeometryVertexWriter : IDisposable
    {
        internal NativeArray<GeometryVertex> Vertices { get; }
        JobHandle fence;
        readonly List<int2> ranges = new List<int2>();
        readonly List<int2> publishedRanges = new List<int2>();

        internal GeometryVertexWriter(Mesh mesh)
        {
            foreach (var attribute in new[] { VertexAttribute.Position, VertexAttribute.Normal, VertexAttribute.Tangent })
            {
                int offset = attribute switch { VertexAttribute.Position => 0, VertexAttribute.Normal => 12, _ => 24 };
                int dimension = attribute == VertexAttribute.Tangent ? 4 : 3;
                bool interleaved = mesh.GetVertexAttributeStream(attribute) == 0 && mesh.GetVertexBufferStride(0) == 40;
                bool placed = mesh.GetVertexAttributeOffset(attribute) == offset && mesh.GetVertexAttributeDimension(attribute) == dimension
                    && mesh.GetVertexAttributeFormat(attribute) == VertexAttributeFormat.Float32;
                if (!interleaved || !placed)
                    throw new InvalidOperationException("Unity " + Application.unityVersion + " changed the generated P/N/T vertex layout");
            }
            using var data = Mesh.AcquireReadOnlyMeshData(mesh);
            Vertices = new NativeArray<GeometryVertex>(data[0].GetVertexData<GeometryVertex>(0), Allocator.Persistent);
        }

        internal JobHandle Stage(NativeArray<int2> dirty, JobHandle dependency)
        {
            fence.Complete();
            fence = dependency;
            ranges.Clear();
            foreach (var range in dirty)
            {
                int last = ranges.Count - 1;
                if (last >= 0 && ranges[last].x + ranges[last].y == range.x)
                    ranges[last] = new int2(ranges[last].x, ranges[last].y + range.y);
                else ranges.Add(range);
            }
            return fence;
        }

        internal void Publish(Mesh mesh)
        {
            fence.Complete();
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
            foreach (var range in ranges)
            {
                mesh.SetVertexBufferData(Vertices, range.x, range.x, range.y, 0, flags);
            }
            publishedRanges.Clear();
            publishedRanges.AddRange(ranges);
        }

        internal void PublishCopy(Mesh mesh, bool catchUp)
        {
            fence.Complete();
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
            if (catchUp) mesh.SetVertexBufferData(Vertices, 0, 0, Vertices.Length, 0, flags);
            else foreach (var range in publishedRanges) mesh.SetVertexBufferData(Vertices, range.x, range.x, range.y, 0, flags);
        }

        public void Dispose()
        {
            fence.Complete();
            Vertices.Dispose();
        }
    }
}
