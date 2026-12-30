using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class SparseMorphFrame
    {
        public float FrameWeight;
        public int Count;
        public int[] Vertices = new int[0];
        public Vector3[] DeltaPositions = new Vector3[0];
        public Vector3[] DeltaNormals = new Vector3[0];
        public Vector3[] DeltaTangents = new Vector3[0];
        public bool HasNormals;
        public bool HasTangents;
    }

    internal sealed class MeshSourceView : IDisposable
    {
        public Mesh SourceMesh;
        public NativeArray<float3> Positions;
        public NativeArray<float3> Normals;
        public NativeArray<float4> Tangents;
        public NativeArray<float4> Colors;
        public NativeArray<float4> Uvs;
        public NativeArray<float3> BodySkinPositions;
        public NativeArray<float4> BodySkinSurface;
        public int[] UvDimensions = new int[8];
        public bool HasNormals;
        public bool HasTangents;
        public NativeArray<byte> BonesPerVertex;
        public NativeArray<BoneWeight1> AllBoneWeights;
        public NativeArray<int> WeightStarts;
        public Matrix4x4[] Bindposes = new Matrix4x4[0];
        public bool[] WeightedBones = Array.Empty<bool>();
        public MeshTopology[] SubmeshTopologies = new MeshTopology[0];
        public int[][] SubmeshIndices = new int[0][];
        public NativeArray<int> Indices;
        public int[] SubmeshStarts = Array.Empty<int>();
        public List<SparseMorphFrame>[] ChannelFrames = new List<SparseMorphFrame>[0];
        public string[] ChannelNames = new string[0];
        public int[] ChannelClasses = new int[0];
        public int ReferenceCount;
        public ulong LastUse;

        // Cache residency accounting reads this for every cached view on every release.
        public long NativeBytes => IsReady ? _readyBytes : ComputeNativeBytes();
        private long _readyBytes;
        private long ComputeNativeBytes() => (long)Positions.Length * 12 + (long)Normals.Length * 12 + (long)Tangents.Length * 16
            + (long)Colors.Length * 16 + (long)Uvs.Length * 16 + (long)WeightStarts.Length * 4 + BonesPerVertex.Length
            + (long)AllBoneWeights.Length * 8 + (long)Indices.Length * 4 + (long)MorphSamples.Length * 40
            + (long)BodySkinPositions.Length * 12 + (long)BodySkinSurface.Length * 16;
        public NativeArray<WeightedMorphDelta> MorphSamples;
        public List<int>[] FrameSampleStarts = Array.Empty<List<int>>();
        private CompiledPartGeometry _part;
        private int _readStage;
        private int _readChannel;
        private int _readFrame;
        private int _readSample;
        private int _packedSample;
        private List<Vector4> _readCoordinates;
        private int _readUvVertex;
        private bool _readInfluences;
        private int _readWeightVertex;
        private int _readWeightOffset;
        public bool IsReady { get; private set; }

        private void MarkReady()
        {
            IsReady = true;
            _readyBytes = ComputeNativeBytes();
        }

        public bool TryGetFrames(int channelIndex, out List<SparseMorphFrame> frames)
        {
            if (channelIndex >= 0 && channelIndex < ChannelFrames.Length)
            {
                frames = ChannelFrames[channelIndex];
                return frames != null;
            }
            frames = null;
            return false;
        }

        public void Dispose()
        {
            if (Positions.IsCreated) Positions.Dispose();
            if (Normals.IsCreated) Normals.Dispose();
            if (Tangents.IsCreated) Tangents.Dispose();
            if (Colors.IsCreated) Colors.Dispose();
            if (Uvs.IsCreated) Uvs.Dispose();
            if (BodySkinPositions.IsCreated) BodySkinPositions.Dispose();
            if (BodySkinSurface.IsCreated) BodySkinSurface.Dispose();
            if (WeightStarts.IsCreated) WeightStarts.Dispose();
            if (BonesPerVertex.IsCreated) BonesPerVertex.Dispose();
            if (AllBoneWeights.IsCreated) AllBoneWeights.Dispose();
            if (Indices.IsCreated) Indices.Dispose();
            if (MorphSamples.IsCreated) MorphSamples.Dispose();
        }

        public static MeshSourceView Read(Mesh mesh, bool extractMorphFrames)
        {
            var view = new MeshSourceView { SourceMesh = mesh };
            try
            {
            view.BodySkinPositions = new NativeArray<float3>(0, Allocator.Persistent);
            view.BodySkinSurface = new NativeArray<float4>(0, Allocator.Persistent);
            Vector3[] positions = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            var colors = mesh.colors;
            view.Colors = new NativeArray<float4>(colors.Length, Allocator.Persistent);
            for (int i = 0; i < colors.Length; i++) view.Colors[i] = new float4(colors[i].r, colors[i].g, colors[i].b, colors[i].a);

            view.Positions = new NativeArray<float3>(positions.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < positions.Length; i++) view.Positions[i] = positions[i];
            view.HasNormals = normals != null && normals.Length == positions.Length;
            view.HasTangents = tangents != null && tangents.Length == positions.Length;
            if (view.HasNormals)
            {
                view.Normals = new NativeArray<float3>(normals.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < normals.Length; i++) view.Normals[i] = normals[i];
            }
            if (view.HasTangents)
            {
                view.Tangents = new NativeArray<float4>(tangents.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < tangents.Length; i++) view.Tangents[i] = tangents[i];
            }
            view.Uvs = new NativeArray<float4>(positions.Length * 8, Allocator.Persistent);
            var coordinates = new List<Vector4>(positions.Length);
            for (int uv = 0; uv < 8; uv++)
            {
                var attribute = (UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + uv);
                if (!mesh.HasVertexAttribute(attribute)) continue;
                view.UvDimensions[uv] = mesh.GetVertexAttributeDimension(attribute);
                mesh.GetUVs(uv, coordinates);
                for (int vertex = 0; vertex < positions.Length; vertex++) view.Uvs[vertex * 8 + uv] = coordinates[vertex];
            }

            var counts = mesh.GetBonesPerVertex();
            view.BonesPerVertex = new NativeArray<byte>(mesh.vertexCount, Allocator.Persistent);
            if (counts.Length > 0)
                view.BonesPerVertex.CopyFrom(counts);
            view.AllBoneWeights = new NativeArray<BoneWeight1>(mesh.GetAllBoneWeights(), Allocator.Persistent);
            view.WeightStarts = new NativeArray<int>(positions.Length, Allocator.Persistent);
            int weightStart = 0;
            for (int vertex = 0; vertex < positions.Length; vertex++)
            {
                view.WeightStarts[vertex] = weightStart;
                weightStart += view.BonesPerVertex[vertex];
            }
            view.Bindposes = mesh.bindposes;
            view.FindWeightedBones();

            view.SubmeshIndices = new int[mesh.subMeshCount][];
            view.SubmeshTopologies = new MeshTopology[mesh.subMeshCount];
            view.SubmeshStarts = new int[mesh.subMeshCount];
            int indexCount = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                view.SubmeshIndices[s] = mesh.GetIndices(s);
                view.SubmeshTopologies[s] = mesh.GetTopology(s);
                view.SubmeshStarts[s] = indexCount;
                indexCount += view.SubmeshIndices[s].Length;
            }
            view.Indices = new NativeArray<int>(indexCount, Allocator.Persistent);
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                NativeArray<int>.Copy(view.SubmeshIndices[submesh], 0, view.Indices, view.SubmeshStarts[submesh], view.SubmeshIndices[submesh].Length);

            int channelCount = mesh.blendShapeCount;
            view.ChannelFrames = new List<SparseMorphFrame>[channelCount];
            view.ChannelNames = new string[channelCount];
            view.ChannelClasses = new int[channelCount];
            var densePos = extractMorphFrames ? new Vector3[mesh.vertexCount] : Array.Empty<Vector3>();
            var denseNorm = extractMorphFrames ? new Vector3[mesh.vertexCount] : Array.Empty<Vector3>();
            var denseTan = extractMorphFrames ? new Vector3[mesh.vertexCount] : Array.Empty<Vector3>();
            for (int c = 0; c < channelCount; c++)
            {
                view.ChannelNames[c] = mesh.GetBlendShapeName(c);
                view.ChannelClasses[c] = (int)MorphSemantics.Classify(view.ChannelNames[c]);
                var frames = new List<SparseMorphFrame>();
                if (extractMorphFrames)
                {
                    int frameCount = mesh.GetBlendShapeFrameCount(c);
                    for (int f = 0; f < frameCount; f++)
                    {
                        mesh.GetBlendShapeFrameVertices(c, f, densePos, denseNorm, denseTan);
                        var sparse = ExtractSparse(densePos, denseNorm, denseTan);
                        sparse.FrameWeight = mesh.GetBlendShapeFrameWeight(c, f);
                        frames.Add(sparse);
                    }
                }
                view.ChannelFrames[c] = frames;
            }
            if (extractMorphFrames) view.PackMorphSamples();
            view.MarkReady();
            return view;
            }
            catch
            {
                view.Dispose();
                throw;
            }
        }

        public static MeshSourceView Read(CompiledPartGeometry part)
        {
            var view = BeginRead(part);
            try { while (!view.IsReady) view.PrepareNext(); return view; }
            catch { view.Dispose(); throw; }
        }

        public static MeshSourceView BeginRead(CompiledPartGeometry part)
        {
            var view = new MeshSourceView { SourceMesh = part.SourceMesh, _part = part };
            try
            {
                view.BodySkinPositions = new NativeArray<Vector3>(part.BodySkinPositions, Allocator.Persistent).Reinterpret<float3>();
                view.BodySkinSurface = new NativeArray<Vector4>(part.BodySkinSurface, Allocator.Persistent).Reinterpret<float4>();
                return view;
            }
            catch { view.Dispose(); throw; }
        }

        public void PrepareNext()
        {
            var mesh = SourceMesh;
            if (_readStage == 0)
            {
                Positions = new NativeArray<Vector3>(mesh.vertices, Allocator.Persistent).Reinterpret<float3>();
                _readStage++;
            }
            else if (_readStage == 1)
            {
                Normals = new NativeArray<Vector3>(mesh.normals, Allocator.Persistent).Reinterpret<float3>();
                HasNormals = Normals.Length == Positions.Length;
                _readStage++;
            }
            else if (_readStage == 2)
            {
                Tangents = new NativeArray<Vector4>(mesh.tangents, Allocator.Persistent).Reinterpret<float4>();
                HasTangents = Tangents.Length == Positions.Length;
                _readStage++;
            }
            else if (_readStage == 3)
            {
                Colors = new NativeArray<Color>(mesh.colors, Allocator.Persistent).Reinterpret<float4>();
                Uvs = new NativeArray<float4>(Positions.Length * 8, Allocator.Persistent);
                _readStage++;
            }
            else if (_readStage < 12)
            {
                int uv = _readStage - 4;
                var attribute = (UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + uv);
                if (!mesh.HasVertexAttribute(attribute)) { _readStage++; return; }
                if (_readCoordinates == null)
                {
                    UvDimensions[uv] = mesh.GetVertexAttributeDimension(attribute);
                    _readCoordinates = new List<Vector4>(Positions.Length);
                    mesh.GetUVs(uv, _readCoordinates);
                    return;
                }
                int end = Math.Min(Positions.Length, _readUvVertex + 2048);
                for (int vertex = _readUvVertex; vertex < end; vertex++) Uvs[vertex * 8 + uv] = _readCoordinates[vertex];
                _readUvVertex = end;
                if (end == Positions.Length) { _readCoordinates = null; _readUvVertex = 0; _readStage++; }
            }
            else if (_readStage == 12)
            {
                if (!_readInfluences)
                {
                    using var counts = mesh.GetBonesPerVertex();
                    using var weights = mesh.GetAllBoneWeights();
                    BonesPerVertex = new NativeArray<byte>(Positions.Length, Allocator.Persistent);
                    if (counts.Length > 0) BonesPerVertex.CopyFrom(counts);
                    AllBoneWeights = new NativeArray<BoneWeight1>(weights, Allocator.Persistent);
                    WeightStarts = new NativeArray<int>(Positions.Length, Allocator.Persistent);
                    Bindposes = mesh.bindposes;
                    FindWeightedBones();
                    SubmeshIndices = new int[mesh.subMeshCount][];
                    SubmeshTopologies = new MeshTopology[mesh.subMeshCount];
                    SubmeshStarts = new int[mesh.subMeshCount];
                    _readInfluences = true;
                    return;
                }
                int end = Math.Min(Positions.Length, _readWeightVertex + 2048);
                for (int vertex = _readWeightVertex; vertex < end; vertex++) { WeightStarts[vertex] = _readWeightOffset; _readWeightOffset += BonesPerVertex[vertex]; }
                _readWeightVertex = end;
                if (end == Positions.Length) _readStage++;
            }
            else if (_readStage < 13 + mesh.subMeshCount)
            {
                int submesh = _readStage++ - 13;
                SubmeshIndices[submesh] = mesh.GetIndices(submesh);
                SubmeshTopologies[submesh] = mesh.GetTopology(submesh);
                if (submesh > 0) SubmeshStarts[submesh] = SubmeshStarts[submesh - 1] + SubmeshIndices[submesh - 1].Length;
            }
            else if (_readStage == 13 + mesh.subMeshCount)
            {
                int count = mesh.subMeshCount == 0 ? 0 : SubmeshStarts[mesh.subMeshCount - 1] + SubmeshIndices[mesh.subMeshCount - 1].Length;
                Indices = new NativeArray<int>(count, Allocator.Persistent);
                int channels = mesh.blendShapeCount;
                foreach (var channel in _part.Channels) channels = Math.Max(channels, channel.MeshChannelIndex + 1);
                ChannelFrames = new List<SparseMorphFrame>[channels];
                ChannelNames = new string[channels];
                ChannelClasses = new int[channels];
                FrameSampleStarts = new List<int>[channels];
                count = 0;
                foreach (var channel in _part.Channels)
                {
                    ChannelFrames[channel.MeshChannelIndex] = channel.Frames;
                    ChannelNames[channel.MeshChannelIndex] = channel.Name;
                    ChannelClasses[channel.MeshChannelIndex] = channel.ChannelClass;
                    var starts = new List<int>(channel.Frames.Count);
                    foreach (var frame in channel.Frames) { starts.Add(count); count += frame.Count; }
                    FrameSampleStarts[channel.MeshChannelIndex] = starts;
                }
                MorphSamples = new NativeArray<WeightedMorphDelta>(count, Allocator.Persistent);
                _readStage++;
            }
            else if (_readStage < 14 + mesh.subMeshCount * 2)
            {
                int submesh = _readStage++ - 14 - mesh.subMeshCount;
                NativeArray<int>.Copy(SubmeshIndices[submesh], 0, Indices, SubmeshStarts[submesh], SubmeshIndices[submesh].Length);
            }
            else
            {
                int remaining = 2048;
                while (_readChannel < _part.Channels.Count && remaining > 0)
                {
                    var frames = _part.Channels[_readChannel].Frames;
                    if (_readFrame == frames.Count) { _readChannel++; _readFrame = 0; continue; }
                    var frame = frames[_readFrame];
                    int end = Math.Min(frame.Count, _readSample + remaining);
                    for (int sample = _readSample; sample < end; sample++)
                        MorphSamples[_packedSample++] = new WeightedMorphDelta { Vertex = frame.Vertices[sample], Position = frame.DeltaPositions[sample], Normal = frame.DeltaNormals[sample], Tangent = frame.DeltaTangents[sample] };
                    remaining -= end - _readSample; _readSample = end;
                    if (_readSample == frame.Count) { _readFrame++; _readSample = 0; }
                }
                if (_readChannel == _part.Channels.Count) { MarkReady(); _part = null; }
            }
        }

        private void FindWeightedBones()
        {
            WeightedBones = new bool[Bindposes.Length];
            foreach (var weight in AllBoneWeights)
                if (weight.weight != 0f) WeightedBones[weight.boneIndex] = true;
        }

        private void PackMorphSamples()
        {
            FrameSampleStarts = new List<int>[ChannelFrames.Length];
            int count = 0;
            for (int channel = 0; channel < ChannelFrames.Length; channel++)
            {
                FrameSampleStarts[channel] = new List<int>(ChannelFrames[channel].Count);
                foreach (var frame in ChannelFrames[channel]) { FrameSampleStarts[channel].Add(count); count += frame.Count; }
            }
            MorphSamples = new NativeArray<WeightedMorphDelta>(count, Allocator.Persistent);
            int sample = 0;
            foreach (var frames in ChannelFrames)
                foreach (var frame in frames)
                    for (int delta = 0; delta < frame.Count; delta++)
                        MorphSamples[sample++] = new WeightedMorphDelta { Vertex = frame.Vertices[delta], Position = frame.DeltaPositions[delta],
                            Normal = frame.DeltaNormals[delta], Tangent = frame.DeltaTangents[delta] };
        }

        internal static SparseMorphFrame ExtractSparse(Vector3[] densePos, Vector3[] denseNorm, Vector3[] denseTan)
        {
            var sparse = new SparseMorphFrame();
            int count = densePos.Length;
            var verts = new List<int>(count / 8 + 1);
            var pos = new List<Vector3>(count / 8 + 1);
            var norm = new List<Vector3>(count / 8 + 1);
            var tan = new List<Vector3>(count / 8 + 1);
            bool hasNorm = false, hasTan = false;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = densePos[i];
                Vector3 n = denseNorm[i];
                Vector3 t = denseTan[i];
                bool nonzero = p.sqrMagnitude > 0f || n.sqrMagnitude > 0f || t.sqrMagnitude > 0f;
                if (!nonzero)
                    continue;
                verts.Add(i);
                pos.Add(p);
                norm.Add(n);
                tan.Add(t);
                if (n.sqrMagnitude > 0f) hasNorm = true;
                if (t.sqrMagnitude > 0f) hasTan = true;
            }
            sparse.Count = verts.Count;
            sparse.Vertices = verts.ToArray();
            sparse.DeltaPositions = pos.ToArray();
            sparse.DeltaNormals = norm.ToArray();
            sparse.DeltaTangents = tan.ToArray();
            sparse.HasNormals = hasNorm;
            sparse.HasTangents = hasTan;
            return sparse;
        }
    }
}
