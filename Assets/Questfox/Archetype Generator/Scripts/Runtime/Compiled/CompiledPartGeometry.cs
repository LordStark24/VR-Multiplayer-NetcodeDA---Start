using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class CompiledPartGeometry
    {
        public string Key;
        public string ContentDigest;
        public Mesh SourceMesh;
        public Bounds SourceMeshBounds;
        public Vector3[] BodySkinPositions = Array.Empty<Vector3>();
        public Vector4[] BodySkinSurface = Array.Empty<Vector4>();
        public List<CompiledSubmesh> Submeshes = new List<CompiledSubmesh>();
        public List<PartMorphChannel> Channels = new List<PartMorphChannel>();
        public string CaptureAddress;
        public string CaptureDigest;
        public List<CaptureOutputDefinition> CaptureOutputs = new List<CaptureOutputDefinition>();
        public List<CaptureLidInteraction> LidInteractions = new List<CaptureLidInteraction>();

        public PartMorphChannel FindChannel(string name)
        {
            foreach (var channel in Channels)
                if (string.Equals(channel.Name, name, StringComparison.Ordinal)) return channel;
            return null;
        }
    }

    internal enum CaptureFactorKind
    {
        One = 0,
        Value = 1,
        Complement = 2
    }

    [Serializable]
    internal sealed class CaptureTerm
    {
        public string Channel;
        public int ChannelFrame;
        public int OutputFrame;
        public float Scale = 1f;
        public string FirstMorph;
        public int FirstKind;
        public string SecondMorph;
        public int SecondKind;
        [NonSerialized] public int FirstMorphIndex = -1;
        [NonSerialized] public int SecondMorphIndex = -1;

        public float Coefficient(ResolvedCharacter resolved)
        {
            return Scale * Factor(resolved, FirstMorphIndex, FirstKind) * Factor(resolved, SecondMorphIndex, SecondKind);
        }

        private static float Factor(ResolvedCharacter resolved, int morphIndex, int kind)
        {
            if (kind == (int)CaptureFactorKind.One) return 1f;
            float value = morphIndex >= 0 ? resolved.MorphValue(morphIndex) * 0.01f : 0f;
            return kind == (int)CaptureFactorKind.Value ? value : 1f - value;
        }
    }

    [Serializable]
    internal sealed class CaptureOutputDefinition
    {
        public int Output;
        public string BodyDefinitionId;
        public float[] FrameWeights = { 100f };
        public List<CaptureTerm> Terms = new List<CaptureTerm>();
    }

    [Serializable]
    internal sealed class CaptureLidInteraction
    {
        public string Channel;
        public string DriverChannel;
        public int DriverDomain;
        public int DriverOutput = -1;
        public int DriverFrame;
        public float[] DriverFrameWeights = Array.Empty<float>();
        public int Side;
    }
}
