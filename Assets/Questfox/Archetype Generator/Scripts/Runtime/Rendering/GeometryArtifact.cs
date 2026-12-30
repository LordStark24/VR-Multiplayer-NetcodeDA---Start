using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal enum LiveChannelDomain
    {
        Source = 0,
        Capture = 1,
        Interaction = 2,
        CaptureCorrection = 3
    }

    internal enum FaceCaptureInteractionSide
    {
        Left = 0,
        Right = 1
    }

    internal enum LiveDriverDomain
    {
        SourceMorph = 0,
        CaptureOutput = 1
    }

    internal sealed class LiveChannelBinding
    {
        public int MeshChannelIndex;
        public string Name;
        public int MorphIndex;
        public int SourcePartIndex;
        public int SourceChannelIndex;
        public int SourceSegment;
        public LiveChannelDomain Domain;
        public int DomainIndex = -1;
        public FaceCaptureInteractionSide InteractionSide;
        public LiveDriverDomain InteractionDriverDomain;
        public int InteractionDriverChannelIndex = -1;
        public int InteractionDriverOutput = -1;
        public int InteractionDriverFrame;
        public float[] InteractionDriverKnots = System.Array.Empty<float>();
        public float[] FrameWeights = new float[0];
        public float[] EnvelopeCoefficients = new float[0];
        public float EnvelopeMinWeight;
        public float EnvelopeMaxWeight;
        public readonly List<int> NonzeroVerticesPerFrame = new List<int>();

        // How far this channel at weight deforms beyond what its envelope was built for (1 inside that range).
        internal float EnvelopeScaleAt(float weight, float[] coefficients)
        {
            if (weight >= EnvelopeMinWeight && weight <= EnvelopeMaxWeight) return 1f;
            StableMorphSampler.SampleCoefficients(weight, FrameWeights, coefficients);
            float scale = 1f;
            for (int frame = 0; frame < FrameWeights.Length; frame++)
                if (EnvelopeCoefficients[frame] > 0f) scale = Mathf.Max(scale, Mathf.Abs(coefficients[frame]) / EnvelopeCoefficients[frame]);
            return scale;
        }
    }

    internal sealed class BoneEnvelope
    {
        public int RigBoneIndex;
        public Bounds BoneLocalBounds;
        public Matrix4x4 Bindpose;
    }

    internal sealed class GeometryArtifact
    {
        internal readonly struct PartVertexRange
        {
            public readonly int PartIndex;
            public readonly int FirstVertex;
            public readonly int VertexCount;

            internal PartVertexRange(int partIndex, int firstVertex, int vertexCount)
            {
                PartIndex = partIndex;
                FirstVertex = firstVertex;
                VertexCount = vertexCount;
            }
        }

        public GeometryKey Key;
        public Mesh Mesh;
        public bool Skinned;
        public bool PreservesSourceSpace;
        public bool ProtectedByAnimation;
        public bool HasCaptureChannels;
        public readonly List<PartVertexRange> PartRanges = new List<PartVertexRange>();
        public List<LiveChannelBinding> LiveChannels = new List<LiveChannelBinding>();
        public List<BoneEnvelope> Envelopes = new List<BoneEnvelope>();
        public int[] RigBoneIndices = new int[0];
        public long EstimatedMemoryBytes;
        internal long InfluenceBytes;
        public long GpuEstimatedBytes;
        public long SparseLiveGpuBytes;
        internal int ReferenceCount;
        internal bool Building;
        internal bool Exclusive;
        internal bool FaceEligible = true;
        internal ulong Revision;
        internal GeometryBuild EditableBuild;
        private long _cpuMeshBytes;

        public int AddLiveChannel(string name, int morphIndex, int sourcePartIndex, int sourceChannelIndex, float[] frameWeights, float[] envelopeCoefficients, float envelopeMinWeight, float envelopeMaxWeight, int sourceSegment = 0, LiveChannelDomain domain = LiveChannelDomain.Source, int domainIndex = -1)
        {
            var binding = new LiveChannelBinding
            {
                MeshChannelIndex = LiveChannels.Count,
                Name = name,
                MorphIndex = morphIndex,
                SourcePartIndex = sourcePartIndex,
                SourceChannelIndex = sourceChannelIndex,
                SourceSegment = sourceSegment,
                Domain = domain, DomainIndex = domainIndex,
                FrameWeights = frameWeights, EnvelopeCoefficients = envelopeCoefficients, EnvelopeMinWeight = envelopeMinWeight, EnvelopeMaxWeight = envelopeMaxWeight
            };
            LiveChannels.Add(binding);
            return binding.MeshChannelIndex;
        }

        public void SetInteractionDriver(int channel, FaceCaptureInteractionSide side, LiveDriverDomain driverDomain, int driverChannelIndex, int driverOutput, int driverFrame, float[] driverKnots)
        {
            var binding = LiveChannels[channel];
            binding.InteractionSide = side;
            binding.InteractionDriverDomain = driverDomain;
            binding.InteractionDriverChannelIndex = driverChannelIndex;
            binding.InteractionDriverOutput = driverOutput;
            binding.InteractionDriverFrame = driverFrame;
            binding.InteractionDriverKnots = driverKnots;
        }

        public long EstimateMemory(bool skinned)
        {
            if (Mesh == null)
                return 0;
            long vertexBytes = 0;
            for (int stream = 0; stream < Mesh.vertexBufferCount; stream++) vertexBytes += (long)Mesh.GetVertexBufferStride(stream) * Mesh.vertexCount;
            long indexCount = 0;
            for (int submesh = 0; submesh < Mesh.subMeshCount; submesh++) indexCount += Mesh.GetIndexCount(submesh);
            long indexBytes = (Mesh.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16 ? 2L : 4L) * indexCount;
            long liveBytes = 0;
            for (int i = 0; i < LiveChannels.Count; i++)
                foreach (int count in LiveChannels[i].NonzeroVerticesPerFrame) liveBytes += 36L * count;
            long bindposes = 64L * RigBoneIndices.Length;
            SparseLiveGpuBytes = 0;
            // Reduced variants can drop every vertex a live channel moves; Unity then has no blend-shape buffer to read.
            if (Mesh.blendShapeCount > 0 && liveBytes > 0)
            {
                // WebGL has no compute buffer API; account for its live deltas without requesting one.
                if (SystemInfo.supportsComputeShaders)
                {
                    using var buffer = Mesh.GetBlendShapeBuffer(UnityEngine.Rendering.BlendShapeBufferLayout.PerShape);
                    SparseLiveGpuBytes = (long)buffer.count * buffer.stride;
                }
                else
                    SparseLiveGpuBytes = liveBytes;
            }
            GpuEstimatedBytes = vertexBytes + indexBytes + InfluenceBytes + SparseLiveGpuBytes;
            EstimatedMemoryBytes = vertexBytes + indexBytes + liveBytes + bindposes + InfluenceBytes + GpuEstimatedBytes;
            _cpuMeshBytes = vertexBytes + indexBytes;
            Skinned = skinned;
            return EstimatedMemoryBytes;
        }

        // Envelope scale for every authored weight of the live channels: frame coefficients are piecewise linear in the
        // weight, so their extremes lie at the frames' weights or at full weight.
        internal float FullRangeEnvelopeScale()
        {
            float scale = 1f;
            foreach (var channel in LiveChannels)
            {
                var coefficients = new float[channel.FrameWeights.Length];
                scale = Mathf.Max(scale, channel.EnvelopeScaleAt(100f, coefficients));
                foreach (float weight in channel.FrameWeights)
                    if (weight > 0f) scale = Mathf.Max(scale, channel.EnvelopeScaleAt(weight, coefficients));
            }
            return scale;
        }

        // Renderers draw from the GPU copy. Only meshes nothing reads at runtime may drop their vertex and index copy;
        // tools that need readable geometry rebuild it from the group plan.
        internal void ReleaseCpuCopy()
        {
            Mesh.UploadMeshData(true);
            EstimatedMemoryBytes -= _cpuMeshBytes;
            _cpuMeshBytes = 0;
        }
    }
}
