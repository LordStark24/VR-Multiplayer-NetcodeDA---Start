using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class RenderGroupInstance
    {
        public RenderGroupPlan Plan;
        public GeometryArtifact Artifact;
        public GameObject RendererRoot;
        public SkinnedMeshRenderer Renderer;
        public bool OwnsRendererRoot = true;
        public readonly List<CharacterMaterialBinding> SubmeshBindings = new List<CharacterMaterialBinding>();

    }

    internal sealed class CharacterRenderSet : IDisposable
    {
        private readonly List<RenderGroupInstance> _groups = new List<RenderGroupInstance>();

        public IReadOnlyList<RenderGroupInstance> Groups => _groups;
        public bool IsEmpty => _groups.Count == 0;
        internal event Action<RenderGroupInstance> RendererReplaced;

        internal bool PublishAnimationTarget(RenderGroupInstance group, Transform target, CharacterRenderSet previous, CharacterBounds bounds)
        {
            if (!group.OwnsRendererRoot) return false;
            var renderer = target.GetComponent<SkinnedMeshRenderer>();
            bool created = renderer == null;
            if (created) renderer = target.gameObject.AddComponent<SkinnedMeshRenderer>();
            foreach (var old in previous.Groups) if (old != group && old.Renderer == renderer) old.Renderer = null;
            renderer.sharedMesh = group.Renderer.sharedMesh;
            renderer.bones = group.Renderer.bones;
            renderer.rootBone = group.Renderer.rootBone;
            for (int channel = 0; channel < group.Renderer.sharedMesh.blendShapeCount; channel++)
                renderer.SetBlendShapeWeight(channel, group.Renderer.GetBlendShapeWeight(channel));
            ReplaceRenderer(group, renderer, bounds);
            return created;
        }

        internal void ReplaceRenderer(RenderGroupInstance group, SkinnedMeshRenderer renderer, CharacterBounds bounds)
        {
            var previous = group.Renderer;
            if (previous == renderer) return;
            renderer.sharedMaterials = previous.sharedMaterials;
            renderer.shadowCastingMode = previous.shadowCastingMode;
            renderer.quality = previous.quality;
            renderer.receiveShadows = previous.receiveShadows;
            renderer.lightProbeUsage = previous.lightProbeUsage;
            renderer.reflectionProbeUsage = previous.reflectionProbeUsage;
            renderer.updateWhenOffscreen = previous.updateWhenOffscreen;
            renderer.localBounds = previous.localBounds;
            renderer.enabled = previous.enabled;
            bounds.ReplaceRenderer(previous, renderer);
            previous.enabled = false;
            if (group.OwnsRendererRoot) RuntimeObjects.Destroy(group.RendererRoot);
            else RuntimeObjects.Destroy(previous);
            group.Renderer = renderer;
            group.RendererRoot = renderer.gameObject;
            group.OwnsRendererRoot = false;
            if (!Application.isPlaying) renderer.hideFlags = HideFlags.DontSave;
            RendererReplaced?.Invoke(group);
        }

        public void Add(RenderGroupInstance group)
        {
            _groups.Add(group);
        }

        public void TransferGroup(RenderGroupInstance group, CharacterAppearance source, CharacterAppearance target)
        {
            _groups.Remove(group);
            foreach (var binding in group.SubmeshBindings) source.TransferBinding(binding, target);
        }

        public void Handover(RenderGroupInstance group, CharacterAppearance appearance, Action<GeometryArtifact> artifactReleaser)
        {
            _groups.Remove(group);
            foreach (var binding in group.SubmeshBindings)
                appearance.RemoveBinding(binding);
            if (group.Artifact != null) artifactReleaser(group.Artifact);
            group.Renderer = null;
            group.Artifact = null;
        }

        public void SetActive(bool active)
        {
            foreach (var group in _groups)
            {
                if (group.OwnsRendererRoot && group.RendererRoot != null)
                    group.RendererRoot.SetActive(active);
                else if (group.Renderer != null) group.Renderer.enabled = active;
            }
        }

        public void Release(Action<GeometryArtifact> artifactReleaser, CharacterAppearance appearance)
        {
            foreach (var group in _groups)
            {
                foreach (var binding in group.SubmeshBindings)
                    appearance.RemoveBinding(binding);
                if (artifactReleaser != null && group.Artifact != null)
                    artifactReleaser(group.Artifact);
                if (group.OwnsRendererRoot && group.RendererRoot != null)
                {
                    group.RendererRoot.SetActive(false);
                    RuntimeObjects.Destroy(group.RendererRoot);
                }
                else if (group.Renderer != null) RuntimeObjects.Destroy(group.Renderer);
                group.Renderer = null;
                group.Artifact = null;
            }
            _groups.Clear();
        }

        public void Dispose()
        {
            _groups.Clear();
        }
    }
}
