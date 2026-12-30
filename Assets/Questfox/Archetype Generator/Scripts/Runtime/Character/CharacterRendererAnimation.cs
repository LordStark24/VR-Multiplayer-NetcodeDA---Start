using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS
{
    internal sealed class CharacterRendererAnimation
    {
        // Copies a full-detail renderer's evaluated animation onto its reduced counterpart. A reduced level can draw
        // several full-detail groups as material ranges of one renderer; each source then owns its slot range.
        internal sealed class Binding
        {
            internal readonly RenderGroupInstance Target;
            internal readonly List<(RenderGroupInstance Group, int FirstSlot, int Segment, int SourceSlot, int SourceSegment, int SlotCount)> Sources;
            private readonly CharacterRendererAnimation _owner;
            private readonly List<(Mesh Source, Mesh Target, int[] Channels, int[] Propagate)> _channels = new List<(Mesh, Mesh, int[], int[])>();
            private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
            private readonly MaterialPropertyBlock _rendererBlock = new MaterialPropertyBlock();
            private readonly List<Material> _materials = new List<Material>();
            private readonly List<Material> _sourceMaterials = new List<Material>();
            private readonly List<Material> _targetMaterials = new List<Material>();

            internal Binding(CharacterRendererAnimation owner, RenderGroupInstance target, List<(RenderGroupInstance, int, int, int, int, int)> sources)
            {
                _owner = owner; Target = target; Sources = sources;
                foreach (var _ in sources) _channels.Add((null, null, Array.Empty<int>(), Array.Empty<int>()));
            }

            internal bool Composite => Target.Plan.Segments != null;

            internal bool HasLiveSources
            {
                get
                {
                    foreach (var source in Sources)
                        if (source.Group.Artifact != null && source.Group.Artifact.LiveChannels.Count > 0) return true;
                    return false;
                }
            }

            internal void ApplyFinalWeights()
            {
                var target = Target.Renderer;
                for (int index = 0; index < Sources.Count; index++)
                {
                    var source = Sources[index].Group.Renderer;
                    var cached = Channels(index);
                    var channels = cached.Channels;
                    var propagate = cached.Propagate;
                    for (int entry = 0; entry < propagate.Length; entry++)
                    {
                        int channel = propagate[entry];
                        float weight = source.GetBlendShapeWeight(channel);
                        if (target.GetBlendShapeWeight(channels[channel]) != weight) target.SetBlendShapeWeight(channels[channel], weight);
                    }
                }
            }

            internal void Apply()
            {
                var target = Target.Renderer;
                bool enabled = false;
                target.GetSharedMaterials(_materials);
                for (int index = 0; index < Sources.Count; index++)
                {
                    var entry = Sources[index];
                    var source = entry.Group.Renderer;
                    bool shown = source.enabled && source.gameObject.activeInHierarchy;
                    enabled |= shown;
                    var channels = Channels(index).Channels;
                    for (int channel = 0; channel < channels.Length; channel++)
                    {
                        if (channels[channel] < 0) continue;
                        float weight = source.GetBlendShapeWeight(channel);
                        if (target.GetBlendShapeWeight(channels[channel]) != weight) target.SetBlendShapeWeight(channels[channel], weight);
                    }
                    source.GetSharedMaterials(_sourceMaterials);
                    // A composite cannot disable one source's renderer; it stops drawing that source's material range.
                    for (int slot = 0; slot < entry.SlotCount; slot++)
                    {
                        // A script may have given the source fewer materials than it has parts: Unity then doesn't draw
                        // the rest, and neither does this level.
                        bool given = entry.SourceSlot + slot < _sourceMaterials.Count;
                        var material = given ? _sourceMaterials[entry.SourceSlot + slot] : _materials[entry.FirstSlot + slot];
                        _materials[entry.FirstSlot + slot] = given && (shown || !Composite) ? material : _owner.HiddenMaterial(material);
                    }
                }
                target.GetSharedMaterials(_targetMaterials);
                bool changed = _materials.Count != _targetMaterials.Count;
                for (int index = 0; !changed && index < _materials.Count; index++) changed = _materials[index] != _targetMaterials[index];
                if (changed) target.sharedMaterials = _materials.ToArray();
                target.enabled = enabled;
                if (!Composite)
                {
                    var source = Sources[0].Group.Renderer;
                    source.GetPropertyBlock(_block); target.SetPropertyBlock(_block.isEmpty ? null : _block);
                    for (int slot = 0; slot < _materials.Count; slot++)
                    {
                        if (Sources[0].SourceSlot + slot >= _sourceMaterials.Count) { target.SetPropertyBlock(null, slot); continue; }
                        source.GetPropertyBlock(_block, Sources[0].SourceSlot + slot); target.SetPropertyBlock(_block.isEmpty ? null : _block, slot);
                    }
                    return;
                }
                // A source's renderer-wide block applies to its own slot range only.
                target.SetPropertyBlock(null);
                foreach (var entry in Sources)
                {
                    var source = entry.Group.Renderer;
                    source.GetPropertyBlock(_rendererBlock);
                    source.GetSharedMaterials(_sourceMaterials);
                    for (int slot = 0; slot < entry.SlotCount; slot++)
                    {
                        if (entry.SourceSlot + slot >= _sourceMaterials.Count) { target.SetPropertyBlock(null, entry.FirstSlot + slot); continue; }
                        source.GetPropertyBlock(_block, entry.SourceSlot + slot);
                        var block = !_block.isEmpty ? _block : _rendererBlock;
                        target.SetPropertyBlock(block.isEmpty ? null : block, entry.FirstSlot + slot);
                    }
                }
            }

            // The counterpart property an animation curve on a source renderer drives, or null when it drives nothing there.
            internal string TargetProperty(RenderGroupInstance source, string property)
            {
                const string blendShape = "blendShape.", materials = "m_Materials.Array.data[";
                if (property.StartsWith(blendShape, StringComparison.Ordinal))
                {
                    int channel = source.Renderer.sharedMesh.GetBlendShapeIndex(property.Substring(blendShape.Length));
                    if (channel < 0) return null;
                    for (int index = 0; index < Sources.Count; index++)
                    {
                        if (Sources[index].Group != source) continue;
                        int target = Channels(index).Channels[channel];
                        if (target >= 0) return blendShape + Target.Renderer.sharedMesh.GetBlendShapeName(target);
                    }
                    return null;
                }
                if (property.StartsWith(materials, StringComparison.Ordinal) && property.EndsWith("]", StringComparison.Ordinal)
                    && int.TryParse(property.Substring(materials.Length, property.Length - materials.Length - 1), out int slot))
                {
                    foreach (var entry in Sources)
                        if (entry.Group == source && slot >= entry.SourceSlot && slot < entry.SourceSlot + entry.SlotCount)
                            return materials + (entry.FirstSlot + slot - entry.SourceSlot) + "]";
                    return null;
                }
                if (!Composite) return property;
                throw new InvalidOperationException("Script-free export cannot carry renderer curve '" + property + "' on " + source.Renderer.name
                    + ": its reduced levels draw several parts through one renderer.");
            }

            private (Mesh Source, Mesh Target, int[] Channels, int[] Propagate) Channels(int index)
            {
                var source = Sources[index].Group;
                var cached = _channels[index];
                if (cached.Source == source.Renderer.sharedMesh && cached.Target == Target.Renderer.sharedMesh) return cached;
                var sourceMesh = source.Renderer.sharedMesh; var targetMesh = Target.Renderer.sharedMesh;
                var channels = new int[sourceMesh.blendShapeCount];
                var propagate = new System.Collections.Generic.List<int>(channels.Length);
                for (int channel = 0; channel < channels.Length; channel++)
                {
                    channels[channel] = -1;
                    // Shapes after the generator's own (an exported face's Character Look eyelids) have no counterpart on other levels.
                    if (channel >= source.Artifact.LiveChannels.Count) continue;
                    var live = source.Artifact.LiveChannels[channel];
                    if (live.SourceSegment != Sources[index].SourceSegment) continue;
                    foreach (var candidate in Target.Artifact.LiveChannels)
                        if (candidate.SourceSegment == Sources[index].Segment && candidate.SourcePartIndex == live.SourcePartIndex
                            && candidate.SourceChannelIndex == live.SourceChannelIndex && candidate.Domain == live.Domain && candidate.DomainIndex == live.DomainIndex)
                        {
                            channels[channel] = candidate.MeshChannelIndex;
                            break;
                        }
                    if (channels[channel] < 0 && !Composite && source.Plan.Segments == null)
                        throw new InvalidOperationException("LOD animation channel missing: " + sourceMesh.GetBlendShapeName(channel));
                    if (channels[channel] >= 0) propagate.Add(channel);
                }
                _channels[index] = (sourceMesh, targetMesh, channels, propagate.ToArray());
                return _channels[index];
            }
        }

        private readonly List<Binding> _bindings = new List<Binding>();
        private readonly List<Binding> _protectedBindings = new List<Binding>();
        private readonly List<Binding> _weightBindings = new List<Binding>();
        private readonly Dictionary<Shader, Material> _hiddenMaterials = new Dictionary<Shader, Material>();
        internal IReadOnlyList<Binding> Bindings => _bindings;

        // Draws nothing in any pass (colour, depth, shadows, motion vectors) of the material's shader.
        internal Material HiddenMaterial(Material like)
        {
            if (like == null) return null;
            if (_hiddenMaterials.TryGetValue(like.shader, out var hidden)) return hidden;
            hidden = new Material(like.shader) { name = "Hidden Part", hideFlags = HideFlags.DontSave };
            var lightMode = new ShaderTagId("LightMode");
            for (int pass = 0; pass < like.shader.passCount; pass++)
            {
                string mode = like.shader.FindPassTagValue(pass, lightMode).name;
                // Render pipelines draw untagged passes under this name.
                hidden.SetShaderPassEnabled(string.IsNullOrEmpty(mode) ? "SRPDefaultUnlit" : mode, false);
            }
            _hiddenMaterials.Add(like.shader, hidden);
            return hidden;
        }

        internal void Rebuild(CharacterRenderSet set)
        {
            _bindings.Clear();
            _protectedBindings.Clear();
            _weightBindings.Clear();
            foreach (var target in set.Groups)
            {
                if (target.Plan.LevelIndex == 0) continue;
                var sources = new List<(RenderGroupInstance, int, int, int, int, int)>();
                int first = 0;
                var segments = target.Plan.Segments ?? new List<RenderGroupPlan> { target.Plan };
                for (int segment = 0; segment < segments.Count; segment++)
                {
                    foreach (var source in set.Groups)
                    {
                        if (source.Plan.LevelIndex != 0) continue;
                        int sourceSlot = 0;
                        var sourceSegments = source.Plan.Segments ?? new List<RenderGroupPlan> { source.Plan };
                        for (int sourceSegment = 0; sourceSegment < sourceSegments.Count; sourceSegment++)
                        {
                            var plan = sourceSegments[sourceSegment];
                            if (plan.BindingKey == segments[segment].BindingKey)
                            {
                                sources.Add((source, first, segment, sourceSlot, sourceSegment, plan.MaterialSlots.Count));
                                break;
                            }
                            sourceSlot += plan.MaterialSlots.Count;
                        }
                    }
                    first += segments[segment].MaterialSlots.Count;
                }
                // Full detail is published as a level, so partial correspondence must not drive visibility or materials.
                if (sources.Count != segments.Count) continue;
                var binding = new Binding(this, target, sources);
                _bindings.Add(binding);
                if (sources[0].Item1.Artifact.ProtectedByAnimation) _protectedBindings.Add(binding);
                else if (binding.HasLiveSources) _weightBindings.Add(binding);
            }
        }

        private readonly struct LiveChannelIdentity : IEquatable<LiveChannelIdentity>
        {
            private readonly int _level;
            private readonly int _part;
            private readonly int _source;
            private readonly LiveChannelDomain _domain;
            private readonly int _output;

            internal LiveChannelIdentity(int level, LiveChannelBinding channel)
            {
                _level = level;
                _part = channel.SourcePartIndex;
                _source = channel.SourceChannelIndex;
                _domain = channel.Domain;
                _output = channel.DomainIndex;
            }

            public bool Equals(LiveChannelIdentity other) => _level == other._level && _part == other._part && _source == other._source
                && _domain == other._domain && _output == other._output;

            public override bool Equals(object obj) => obj is LiveChannelIdentity other && Equals(other);

            public override int GetHashCode() => unchecked((((_level * 31 + _part) * 31 + _source) * 31 + (int)_domain) * 31 + _output);
        }

        internal static Action CaptureFinalWeights(CharacterRenderSet previous, CharacterRenderSet replacement, CharacterMorphState previousMorphs, CharacterMorphState nextMorphs)
        {
            var weights = new Dictionary<LiveChannelIdentity, float>();
            foreach (var group in previous.Groups)
            {
                if (group.Renderer == null || group.Artifact == null) continue;
                foreach (var channel in group.Artifact.LiveChannels)
                    weights[new LiveChannelIdentity(group.Plan.LevelIndex, channel)]
                        = group.Renderer.GetBlendShapeWeight(channel.MeshChannelIndex);
            }
            return () =>
            {
                foreach (var group in replacement.Groups)
                {
                    if (group.Renderer == null || group.Artifact == null) continue;
                    foreach (var channel in group.Artifact.LiveChannels)
                    {
                        if (channel.Domain == LiveChannelDomain.Source && previousMorphs.GetValue(new MorphId(channel.MorphIndex)) != nextMorphs.GetValue(new MorphId(channel.MorphIndex))) continue;
                        if (weights.TryGetValue(new LiveChannelIdentity(group.Plan.LevelIndex, channel), out float weight))
                            group.Renderer.SetBlendShapeWeight(channel.MeshChannelIndex, weight);
                    }
                }
            };
        }

        internal void Apply(CharacterRigBinding rig, int activeLevels)
        {
            if (HasCustomController(rig))
            {
                foreach (var binding in _bindings) binding.Apply();
                return;
            }
            foreach (var binding in _protectedBindings)
                if ((activeLevels & (1 << binding.Target.Plan.LevelIndex)) != 0) binding.Apply();
            foreach (var binding in _weightBindings)
                if ((activeLevels & (1 << binding.Target.Plan.LevelIndex)) != 0) binding.ApplyFinalWeights();
        }

        internal static bool HasCustomController(CharacterRigBinding rig) => rig.Animator != null && rig.Animator.runtimeAnimatorController != null
            && rig.Animator.runtimeAnimatorController != rig.Body.BodyController;

        internal static void RebindAnimator(Animator animator)
        {
            var states = new AnimatorStateInfo[animator.layerCount];
            var nextStates = new AnimatorStateInfo[animator.layerCount];
            var transitions = new AnimatorTransitionInfo[animator.layerCount];
            var weights = new float[animator.layerCount];
            var parameters = animator.parameters;
            for (int layer = 0; layer < states.Length; layer++)
            {
                states[layer] = animator.GetCurrentAnimatorStateInfo(layer);
                if (animator.IsInTransition(layer))
                {
                    nextStates[layer] = animator.GetNextAnimatorStateInfo(layer);
                    transitions[layer] = animator.GetAnimatorTransitionInfo(layer);
                }
                weights[layer] = animator.GetLayerWeight(layer);
            }
            foreach (var parameter in parameters)
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Float: parameter.defaultFloat = animator.GetFloat(parameter.nameHash); break;
                    case AnimatorControllerParameterType.Int: parameter.defaultInt = animator.GetInteger(parameter.nameHash); break;
                    case AnimatorControllerParameterType.Bool:
                    case AnimatorControllerParameterType.Trigger: parameter.defaultBool = animator.GetBool(parameter.nameHash); break;
                }
            animator.Rebind();
            foreach (var parameter in parameters)
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Float: animator.SetFloat(parameter.nameHash, parameter.defaultFloat); break;
                    case AnimatorControllerParameterType.Int: animator.SetInteger(parameter.nameHash, parameter.defaultInt); break;
                    case AnimatorControllerParameterType.Bool: animator.SetBool(parameter.nameHash, parameter.defaultBool); break;
                }
            for (int layer = 0; layer < states.Length; layer++)
            {
                animator.SetLayerWeight(layer, weights[layer]);
                if (states[layer].fullPathHash != 0) animator.Play(states[layer].fullPathHash, layer, states[layer].normalizedTime);
            }
            animator.Update(0f);
            for (int layer = 0; layer < states.Length; layer++)
            {
                var next = nextStates[layer];
                if (next.fullPathHash == 0) continue;
                var transition = transitions[layer];
                if (transition.durationUnit == DurationUnit.Fixed)
                    animator.CrossFadeInFixedTime(next.fullPathHash, transition.duration, layer, next.normalizedTime * next.length, transition.normalizedTime);
                else animator.CrossFade(next.fullPathHash, transition.duration, layer, next.normalizedTime, transition.normalizedTime);
            }
            animator.Update(0f);
            foreach (var parameter in parameters)
                if (parameter.type == AnimatorControllerParameterType.Trigger && parameter.defaultBool) animator.SetTrigger(parameter.nameHash);
        }

        internal void Clear()
        {
            _bindings.Clear(); _protectedBindings.Clear(); _weightBindings.Clear();
            foreach (var hidden in _hiddenMaterials.Values) RuntimeObjects.Destroy(hidden);
            _hiddenMaterials.Clear();
        }
    }
}
