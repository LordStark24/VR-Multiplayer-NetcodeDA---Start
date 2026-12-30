using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public enum CharacterPhysicsStatus
    {
        None = 0,
        Pending = 1,
        Rebuilding = 2,
        Ready = 3,
        Failed = 4,
        Unavailable = 5
    }

    public sealed class CharacterPhysicsRequest
    {
        public int BodyIndex;
        public string BodyDefinitionId;
        public CharacterPhysicsMode Mode;
        public List<int> PhysicsDefinitionIndices = new List<int>();
        internal readonly HashSet<int> DeferredDefinitionIndices = new HashSet<int>();
        public Dictionary<int, float> StableMorphValues = new Dictionary<int, float>();
        public Transform ActorRoot;
        public Transform[] RigBones = new Transform[0];
        public Animator RigAnimator;
        public Func<int, Mesh> SourceMeshProvider;
        public Func<int, GameObject> ForeignShellProvider;
        public Func<int, SkinnedMeshRenderer> RendererProvider;
        public Func<int, string> GeometrySignatureProvider;
        public Action<Renderer> RendererMeshChanged;
        public string RigRestSignature;
        internal Func<PhysicsDefinition, string> RigRestSignatureProvider;
        public List<int> SelectedDefinitionIndices = new List<int>();
        internal CharacterMorphState Morphs;
        internal ColliderDependencyBindings ColliderBindings;
        public ICharacterPhysicsLease PreviousLease;
        public Func<int, IDisposable> SourceGeometryLeaseProvider;
        internal List<CharacterPhysicsSource> RenderSources;
        internal List<CharacterClothDistanceOverride> DistanceOverrides;
        internal Transform ClothDistanceViewpoint;
        internal readonly List<IDisposable> RestLeases = new List<IDisposable>();
        internal void CaptureRestInputs(CharacterCatalogSO catalog, List<int> definitions)
        {
            try
            {
                foreach (int definition in definitions)
                foreach (var source in SourcesFor(catalog.PhysicsDefinitions[definition]))
                {
                    if (source.RestMesh != null) continue;
                    var acquired = source.AcquireGeometry();
                    RestLeases.Add(acquired);
                    if (!(acquired is CharacterGeometry.SourceLease rest)) throw new InvalidOperationException("Canonical physics rest lease unavailable");
                    source.RestMesh = rest.Mesh;
                    source.AcquireGeometry = rest.Retain;
                }
            }
            catch { ReleaseRestInputs(); throw; }
        }
        internal void ReleaseRestInputs()
        {
            foreach (var lease in RestLeases) lease.Dispose();
            RestLeases.Clear();
        }

        internal void ResolveLegacySources(CharacterCatalogSO catalog, PhysicsDefinition required = null)
        {
            if (RenderSources != null) return;
            RenderSources = new List<CharacterPhysicsSource>();
            var parts = new HashSet<int>();
            var definitions = PhysicsDefinitionIndices.ConvertAll(index => catalog.PhysicsDefinitions[index]);
            if (required != null && !definitions.Contains(required)) definitions.Add(required);
            foreach (var definition in definitions)
                foreach (int part in definition.SourcePartIndices)
                    if (parts.Add(part))
                    {
                        int captured = part;
                        RenderSources.Add(new CharacterPhysicsSource { PartIndex = part, LevelIndex = 0, LevelKey = "full",
                            SourceMesh = SourceMeshProvider?.Invoke(part), Renderer = RendererProvider(part),
                            GeometrySignature = GeometrySignatureProvider?.Invoke(part), AcquireGeometry = () => SourceGeometryLeaseProvider(captured) });
                    }
        }

        internal List<CharacterPhysicsSource> SourcesFor(PhysicsDefinition definition)
        {
            if (RenderSources == null)
            {
                throw new InvalidOperationException("Physics sources must be resolved at the attachment boundary before use.");
            }
            var result = new List<CharacterPhysicsSource>();
            foreach (int part in definition.SourcePartIndices)
                foreach (var source in RenderSources)
                    if (source.PartIndex == part) result.Add(source);
            return result;
        }
    }

    public interface ICharacterPhysicsLease
    {
        int ComponentCount { get; }
        bool IsValid { get; }
        bool HasPendingDestruction { get; }
        IEnumerable<KeyValuePair<int, SkinnedMeshRenderer>> OwnedRenderers { get; }
        void RefreshMorphInputs();
        void SetSuspended(bool suspended);
    }

    public interface ICharacterPhysicsBackend
    {
        string BackendName { get; }
        bool IsAvailable { get; }
        void DrainPendingCompletions();
        bool TryStepPreparation();
        double PublicCallMs { get; }
        bool TryAttach(CharacterPhysicsRequest request, Action<ICharacterPhysicsLease, CharacterPhysicsStatus> onComplete, out ICharacterPhysicsLease lease);
        void Detach(ICharacterPhysicsLease lease);
        void NotifyColliderInputsChanged(ICharacterPhysicsLease lease);
        void ReleaseUnusedContent();
        void Shutdown(bool immediateDestruction);
    }

    internal static class CharacterPhysicsBackendRegistry
    {
        private static ICharacterPhysicsBackend _backend;
        private static readonly object Gate = new object();

        public static void Register(ICharacterPhysicsBackend backend)
        {
            lock (Gate)
            {
                _backend = backend;
            }
        }

        public static ICharacterPhysicsBackend Resolve()
        {
            lock (Gate)
            {
                return _backend;
            }
        }

        public static void ResetForDomainReload()
        {
            lock (Gate)
            {
                _backend = null;
            }
        }
    }
}
