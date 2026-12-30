using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterFaceCaptureChannels
    {
        private readonly struct InteractionTarget
        {
            internal readonly SkinnedMeshRenderer Renderer;
            internal readonly LiveChannelBinding Binding;

            internal InteractionTarget(SkinnedMeshRenderer renderer, LiveChannelBinding binding)
            {
                Renderer = renderer;
                Binding = binding;
            }
        }

        private readonly List<(SkinnedMeshRenderer Renderer, int Channel)>[] _targets = CreateTargets();
        private readonly float[] _weights = new float[FaceCaptureShapes.OutputCount];
        private readonly bool[] _provided = new bool[FaceCaptureShapes.OutputCount];
        private readonly bool[] _deforms = new bool[FaceCaptureShapes.OutputCount];
        private readonly List<SkinnedMeshRenderer> _renderers = new List<SkinnedMeshRenderer>();
        private readonly List<InteractionTarget> _interactions = new List<InteractionTarget>();
        private readonly List<InteractionTarget> _corrections = new List<InteractionTarget>();
        private readonly List<int> _interactionInputs = new List<int>();
        private Func<int, bool> _externallyOwned;

        internal IReadOnlyList<SkinnedMeshRenderer> Renderers => _renderers;
        internal bool IsEmpty => _renderers.Count == 0;

        private static List<(SkinnedMeshRenderer, int)>[] CreateTargets()
        {
            var targets = new List<(SkinnedMeshRenderer, int)>[FaceCaptureShapes.OutputCount];
            for (int output = 0; output < targets.Length; output++) targets[output] = new List<(SkinnedMeshRenderer, int)>();
            return targets;
        }

        internal bool HasOutput(int output) => _targets[output].Count > 0;

        internal bool Provides(int output) => _provided[output];

        internal bool Deforms(int output) => _deforms[output];

        internal float Weight(int output) => _weights[output];

        internal void Rebind(CharacterRenderSet set, CharacterCatalogSO catalog, Func<int, bool> externallyOwned)
        {
            _externallyOwned = externallyOwned;
            foreach (var list in _targets) list.Clear();
            Array.Clear(_provided, 0, _provided.Length);
            Array.Clear(_deforms, 0, _deforms.Length);
            _renderers.Clear();
            _interactions.Clear();
            _corrections.Clear();
            foreach (var group in set.Groups)
            {
                if (group.Plan.LevelIndex != 0 || group.Plan.Segments != null || group.Artifact == null || group.Renderer == null
                    || !group.Artifact.HasCaptureChannels) continue;
                _renderers.Add(group.Renderer);
                foreach (var channel in group.Artifact.LiveChannels)
                {
                    if (channel.Domain == LiveChannelDomain.CaptureCorrection) _corrections.Add(new InteractionTarget(group.Renderer, channel));
                    if (channel.Domain == LiveChannelDomain.Interaction) _interactions.Add(new InteractionTarget(group.Renderer, channel));
                    if (channel.Domain != LiveChannelDomain.Capture) continue;
                    int output = channel.DomainIndex;
                    _targets[output].Add((group.Renderer, channel.MeshChannelIndex));
                    _provided[output] = true;
                    foreach (int nonzero in channel.NonzeroVerticesPerFrame)
                        if (nonzero > 0) _deforms[output] = true;
                }
            }
            for (int output = 0; output < _targets.Length; output++)
                if (!OwnedByAnother(output))
                    foreach (var target in _targets[output])
                        target.Renderer.SetBlendShapeWeight(target.Channel, _weights[output]);
            CollectInteractionInputs();
        }

        private void CollectInteractionInputs()
        {
            _interactionInputs.Clear();
            foreach (var target in _interactions)
            {
                Add(BlinkOutput(target.Binding));
                if (target.Binding.InteractionDriverDomain == LiveDriverDomain.CaptureOutput) Add(target.Binding.InteractionDriverOutput);
            }

            void Add(int output)
            {
                if (!_interactionInputs.Contains(output)) _interactionInputs.Add(output);
            }
        }

        private static int BlinkOutput(LiveChannelBinding binding) => binding.InteractionSide == FaceCaptureInteractionSide.Left
            ? (int)FaceCaptureShape.EyeBlinkLeft : (int)FaceCaptureShape.EyeBlinkRight;

        internal void Write(int output, float weight)
        {
            if (!float.IsFinite(weight)) throw new ArgumentException("Face capture weight must be finite: " + FaceCaptureShapes.NameOf(output));
            if (OwnedByAnother(output)) return;
            _weights[output] = weight;
            var targets = _targets[output];
            for (int index = 0; index < targets.Count; index++)
            {
                var target = targets[index];
                target.Renderer.SetBlendShapeWeight(target.Channel, weight);
            }
        }

        internal float ReadBack(int output)
        {
            var targets = _targets[output];
            if (targets.Count == 0) return _weights[output];
            float weight = targets[0].Renderer.GetBlendShapeWeight(targets[0].Channel);
            _weights[output] = weight;
            return weight;
        }

        internal void ReadAll()
        {
            for (int output = 0; output < _weights.Length; output++) ReadBack(output);
        }

        // Refresh even on a handoff at the same weight. The native channel can
        // stay at 50% while its capture correction must drop to zero for speech.
        internal void PublishCaptureCorrections(bool[] owned)
        {
            foreach (var target in _corrections)
            {
                int output = target.Binding.DomainIndex;
                int channel = target.Binding.MeshChannelIndex;
                float weight = owned != null && owned[output] ? _weights[output] : 0f;
                if (target.Renderer.GetBlendShapeWeight(channel) != weight)
                    target.Renderer.SetBlendShapeWeight(channel, weight);
            }
        }

        internal void PublishInteractions()
        {
            foreach (int output in _interactionInputs) ReadBack(output);
            foreach (var target in _interactions)
            {
                var binding = target.Binding;
                int blinkOutput = BlinkOutput(binding);
                float driver = binding.InteractionDriverDomain == LiveDriverDomain.CaptureOutput
                    ? _weights[binding.InteractionDriverOutput]
                    : target.Renderer.GetBlendShapeWeight(binding.InteractionDriverChannelIndex);
                float weight = FaceCaptureEvaluator.InteractionWeight(_weights[blinkOutput] * .01f, driver,
                    binding.InteractionDriverKnots, binding.InteractionDriverFrame);
                if (target.Renderer.GetBlendShapeWeight(binding.MeshChannelIndex) != weight)
                    target.Renderer.SetBlendShapeWeight(binding.MeshChannelIndex, weight);
            }
        }

        internal void Clear()
        {
            for (int output = 0; output < _weights.Length; output++) Write(output, 0f);
            PublishCaptureCorrections(null);
        }

        private bool OwnedByAnother(int output) => _externallyOwned != null && _externallyOwned(output);
    }
}
