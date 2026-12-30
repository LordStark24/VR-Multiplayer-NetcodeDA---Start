using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace QFS
{
    internal sealed class CapturePayloadView : IDisposable
    {
        private readonly List<SparseMorphFrame>[] _frames;
        private readonly List<int>[] _starts;
        private readonly Dictionary<string, int> _indexByName;

        public readonly CompiledCapturePayloadVariant Variant;
        public NativeArray<WeightedMorphDelta> MorphSamples;
        public int ReferenceCount;

        public int SourceVertexCount => Variant.SourceVertexCount;
        public IReadOnlyList<CaptureOutputDefinition> Outputs => Variant.Outputs;
        public IReadOnlyList<CaptureLidInteraction> Interactions => Variant.LidInteractions;
        public long NativeBytes { get; private set; }

        private CapturePayloadView(CompiledCapturePayloadVariant variant)
        {
            Variant = variant;
            int channels = variant.Channels.Count;
            _frames = new List<SparseMorphFrame>[channels];
            _starts = new List<int>[channels];
            _indexByName = new Dictionary<string, int>(channels, StringComparer.Ordinal);
            int samples = 0;
            for (int channel = 0; channel < channels; channel++)
            {
                var source = variant.Channels[channel];
                _indexByName[source.Name] = channel;
                _frames[channel] = source.Frames;
                var starts = new List<int>(source.Frames.Count);
                foreach (var frame in source.Frames)
                {
                    starts.Add(samples);
                    samples += frame.Count;
                }
                _starts[channel] = starts;
            }
            MorphSamples = new NativeArray<WeightedMorphDelta>(samples, Allocator.Persistent);
            int sample = 0;
            for (int channel = 0; channel < channels; channel++)
                foreach (var frame in _frames[channel])
                    for (int delta = 0; delta < frame.Count; delta++)
                        MorphSamples[sample++] = new WeightedMorphDelta
                        {
                            Vertex = frame.Vertices[delta],
                            Position = frame.DeltaPositions[delta],
                            Normal = frame.DeltaNormals[delta],
                            Tangent = frame.DeltaTangents[delta]
                        };
            NativeBytes = samples * 40L;
        }

        public static CapturePayloadView Read(CompiledCapturePayloadVariant variant) => new CapturePayloadView(variant);

        public int IndexOf(string channel) => channel != null && _indexByName.TryGetValue(channel, out int index) ? index : -1;

        public int FrameCount(int channel, int frame) =>
            channel >= 0 && channel < _frames.Length && frame >= 0 && frame < _frames[channel].Count ? _frames[channel][frame].Count : 0;

        public int FrameStart(int channel, int frame) =>
            channel >= 0 && channel < _starts.Length && frame >= 0 && frame < _starts[channel].Count ? _starts[channel][frame] : 0;

        public SparseMorphFrame Frame(int channel, int frame) => _frames[channel][frame];

        public void Dispose()
        {
            if (MorphSamples.IsCreated) MorphSamples.Dispose();
        }
    }
}
