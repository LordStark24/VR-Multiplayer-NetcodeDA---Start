using UnityEngine;
using UnityEngine.Rendering;

namespace QFS
{
    public partial class CharacterLook
    {
        static void CopyStreams(Mesh source, Mesh target)
        {
            using (var data = Mesh.AcquireReadOnlyMeshData(source))
                for (int stream = 0; stream < source.vertexBufferCount; stream++)
                {
                    var bytes = data[0].GetVertexData<byte>(stream);
                    target.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
            target.bounds = source.bounds;
        }

        static void CopyCanonical(Mesh source, Mesh target, SourceFrames frames = null)
        {
            CopyStreams(source, target);
            ReplaceCanonicalFrames(source, target, frames);
        }

        static void ReplaceCanonicalFrames(Mesh source, Mesh target, SourceFrames frames)
        {
            target.ClearBlendShapes();
            if (frames != null)
            {
                frames.AppendTo(target);
                return;
            }
            var p = new Vector3[source.vertexCount]; var n = new Vector3[p.Length]; var t = new Vector3[p.Length];
            for (int channel = 0; channel < source.blendShapeCount; channel++)
                for (int frame = 0; frame < source.GetBlendShapeFrameCount(channel); frame++)
                {
                    source.GetBlendShapeFrameVertices(channel, frame, p, n, t);
                    target.AddBlendShapeFrame(source.GetBlendShapeName(channel), source.GetBlendShapeFrameWeight(channel, frame), p, n, t);
                }
        }
    }
}
