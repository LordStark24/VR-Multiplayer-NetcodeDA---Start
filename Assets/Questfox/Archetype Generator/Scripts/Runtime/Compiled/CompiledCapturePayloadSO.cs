using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class CompiledCapturePayloadVariant
    {
        public string Key;
        public int SourceVertexCount;
        public List<PartMorphChannel> Channels = new List<PartMorphChannel>();
        public List<CaptureOutputDefinition> Outputs = new List<CaptureOutputDefinition>();
        public List<CaptureLidInteraction> LidInteractions = new List<CaptureLidInteraction>();

        public bool IsEmpty => Channels.Count == 0 && Outputs.Count == 0 && LidInteractions.Count == 0;

        public PartMorphChannel FindChannel(string name)
        {
            foreach (var channel in Channels)
                if (string.Equals(channel.Name, name, StringComparison.Ordinal)) return channel;
            return null;
        }

        public static CompiledCapturePayloadVariant Take(CompiledPartGeometry geometry)
        {
            var variant = new CompiledCapturePayloadVariant { Key = geometry.Key, SourceVertexCount = geometry.SourceMesh.vertexCount };
            foreach (var channel in geometry.Channels)
                if (channel.IsCapture)
                {
                    channel.MorphIndex = -1;
                    variant.Channels.Add(channel);
                }
            variant.Outputs = geometry.CaptureOutputs;
            variant.LidInteractions = geometry.LidInteractions;
            foreach (var output in variant.Outputs)
                foreach (var term in output.Terms)
                {
                    var channel = variant.FindChannel(term.Channel);
                    if (channel == null || term.ChannelFrame < 0 || term.ChannelFrame >= channel.Frames.Count
                        || term.OutputFrame < 0 || term.OutputFrame >= output.FrameWeights.Length)
                        throw new InvalidOperationException(geometry.Key + ": invalid capture output term " + term.Channel);
                }
            geometry.Channels.RemoveAll(channel => channel.IsCapture);
            geometry.CaptureOutputs = new List<CaptureOutputDefinition>();
            geometry.LidInteractions = new List<CaptureLidInteraction>();
            return variant;
        }
    }

    [PreferBinarySerialization]
    internal sealed class CompiledCapturePayloadSO : ScriptableObject
    {
        public string ContentDigest;
        public List<CompiledCapturePayloadVariant> Variants = new List<CompiledCapturePayloadVariant>();
        [NonSerialized] private CharacterCatalogSO _bound;
        [NonSerialized] private string _boundHash;

        public CompiledCapturePayloadVariant VariantAt(int index) =>
            index >= 0 && index < Variants.Count && !Variants[index].IsEmpty ? Variants[index] : null;

        public void Bind(CharacterCatalogSO catalog)
        {
            if (ReferenceEquals(_bound, catalog) && _boundHash == catalog.BindingHash) return;
            _bound = catalog;
            _boundHash = catalog.BindingHash;
            foreach (var variant in Variants)
                foreach (var output in variant.Outputs)
                    foreach (var term in output.Terms)
                    {
                        term.FirstMorphIndex = string.IsNullOrEmpty(term.FirstMorph) ? -1 : catalog.FindMorphIndex(term.FirstMorph);
                        term.SecondMorphIndex = string.IsNullOrEmpty(term.SecondMorph) ? -1 : catalog.FindMorphIndex(term.SecondMorph);
                    }
            foreach (var variant in Variants)
                foreach (var channel in variant.Channels)
                {
                    channel.MorphIndex = -1;
                    if (string.IsNullOrEmpty(channel.BodyDefinitionId)) continue;
                    int body = catalog.FindBodyIndex(channel.BodyDefinitionId);
                    channel.BodyOrdinal = body >= 0 ? catalog.Bodies[body].BodyOrdinal : -1;
                }
        }

        public string Digest()
        {
            ulong hash = 14695981039346656037UL;
            Mix(ref hash, "capture-4");
            Hash(ref hash, (uint)Variants.Count);
            foreach (var variant in Variants)
            {
                Mix(ref hash, variant.Key);
                Hash(ref hash, (uint)variant.SourceVertexCount);
                Hash(ref hash, (uint)variant.Channels.Count);
                foreach (var channel in variant.Channels)
                {
                    Mix(ref hash, channel.Name);
                    Mix(ref hash, channel.BodyDefinitionId);
                    Hash(ref hash, Bits(channel.MeshChannelIndex));
                    Hash(ref hash, Bits(channel.ChannelClass));
                    Hash(ref hash, channel.HasNonEmptyFrame ? 1u : 0u);
                    Hash(ref hash, Bits(channel.FirstNonEmptyFrame));
                    Hash(ref hash, (uint)channel.FrameWeights.Length);
                    foreach (float weight in channel.FrameWeights) Hash(ref hash, Bits(weight));
                    Hash(ref hash, (uint)channel.Frames.Count);
                    foreach (var frame in channel.Frames)
                    {
                        Hash(ref hash, Bits(frame.FrameWeight));
                        Hash(ref hash, (uint)frame.Count);
                        Hash(ref hash, frame.HasNormals ? 1u : 0u);
                        Hash(ref hash, frame.HasTangents ? 1u : 0u);
                        for (int delta = 0; delta < frame.Count; delta++)
                        {
                            Hash(ref hash, Bits(frame.Vertices[delta]));
                            Mix(ref hash, frame.DeltaPositions[delta]);
                            Mix(ref hash, frame.DeltaNormals[delta]);
                            Mix(ref hash, frame.DeltaTangents[delta]);
                        }
                    }
                }
                Hash(ref hash, (uint)variant.Outputs.Count);
                foreach (var output in variant.Outputs)
                {
                    Hash(ref hash, (uint)output.Output);
                    Mix(ref hash, output.BodyDefinitionId);
                    Hash(ref hash, (uint)output.FrameWeights.Length);
                    foreach (float weight in output.FrameWeights) Hash(ref hash, Bits(weight));
                    Hash(ref hash, (uint)output.Terms.Count);
                    foreach (var term in output.Terms)
                    {
                        Mix(ref hash, term.Channel);
                        Hash(ref hash, (uint)term.ChannelFrame);
                        Hash(ref hash, (uint)term.OutputFrame);
                        Hash(ref hash, Bits(term.Scale));
                        Mix(ref hash, term.FirstMorph);
                        Mix(ref hash, term.SecondMorph);
                        Hash(ref hash, (uint)term.FirstKind);
                        Hash(ref hash, (uint)term.SecondKind);
                    }
                }
                Hash(ref hash, (uint)variant.LidInteractions.Count);
                foreach (var interaction in variant.LidInteractions)
                {
                    Mix(ref hash, interaction.Channel);
                    Mix(ref hash, interaction.DriverChannel);
                    Hash(ref hash, (uint)interaction.DriverDomain);
                    Hash(ref hash, (uint)interaction.DriverOutput);
                    Hash(ref hash, (uint)interaction.Side);
                    Hash(ref hash, (uint)interaction.DriverFrame);
                    Hash(ref hash, (uint)interaction.DriverFrameWeights.Length);
                    foreach (float weight in interaction.DriverFrameWeights) Hash(ref hash, Bits(weight));
                }
            }
            return hash.ToString("x16");
        }

        private static uint Bits(int value) => (uint)value;

        private static uint Bits(float value) => (uint)BitConverter.SingleToInt32Bits(value);

        private static void Mix(ref ulong hash, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                Hash(ref hash, 0u);
                return;
            }
            for (int index = 0; index < value.Length; index++) Hash(ref hash, value[index]);
            Hash(ref hash, 0xffffffffu);
        }

        private static void Mix(ref ulong hash, Vector3 value)
        {
            Hash(ref hash, Bits(value.x));
            Hash(ref hash, Bits(value.y));
            Hash(ref hash, Bits(value.z));
        }

        private static void Hash(ref ulong hash, uint value)
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }
    }
}
