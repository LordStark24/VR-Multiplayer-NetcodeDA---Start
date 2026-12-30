using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class MagicaPhysicsLease : ICharacterPhysicsLease, ICharacterClothLease
    {
        private readonly List<MagicaCloth2.MagicaCloth> _cloths = new List<MagicaCloth2.MagicaCloth>();
        private readonly List<GameObject> _ownedObjects = new List<GameObject>();
        private readonly List<(MagicaCloth2.MagicaCloth cloth, Action<MagicaCloth2.MagicaCloth, bool> built, Action<MagicaCloth2.MagicaCloth, Renderer, bool> mesh)> _subscriptions
            = new List<(MagicaCloth2.MagicaCloth, Action<MagicaCloth2.MagicaCloth, bool>, Action<MagicaCloth2.MagicaCloth, Renderer, bool>)>();
        public bool Released { get; private set; }
        internal System.Collections.Generic.IReadOnlyList<MagicaCloth2.MagicaCloth> Cloths => _cloths;
        public void Own(GameObject owner) => _ownedObjects.Add(owner);
        private readonly HashSet<GameObject> _activeOwners = new HashSet<GameObject>();
        internal bool Suspended { get; private set; }
        internal void Activate(GameObject owner) { _activeOwners.Add(owner); owner.SetActive(!Suspended); }
        public void SetSuspended(bool suspended)
        {
            if (Suspended == suspended) return;
            Suspended = suspended;
            foreach (var owner in _activeOwners) if (owner != null) owner.SetActive(!suspended);
        }
        internal sealed class Attachment
        {
            public int Index;
            public string Signature;
            public MagicaCloth2.MagicaCloth Cloth;
            public readonly List<GameObject> Owners = new List<GameObject>();
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public readonly List<int> PartIndices = new List<int>();
            public readonly List<int> Levels = new List<int>();
            public string ClothIdentity;
            public CharacterClothDistanceOverride AuthoredDistance;
            public bool Paused;
            public bool Live;
            public bool Held;
            public bool RestHidden;
            public bool Carried;
            public int FadeFrame;
            public readonly List<IDisposable> Sources = new List<IDisposable>();
            public readonly List<Material> CarrierMaterials = new List<Material>();
        }
        private readonly Dictionary<int, Attachment> _attachments = new Dictionary<int, Attachment>();
        private readonly Dictionary<int, Attachment> _outgoing = new Dictionary<int, Attachment>();
        private readonly List<Attachment> _fading = new List<Attachment>();
        internal bool HasOutgoing => _outgoing.Count > 0;
        private readonly List<Attachment> _retired = new List<Attachment>();
        private bool _destroyImmediately;
        public readonly List<MagicaCloth2.ColliderComponent> Colliders = new List<MagicaCloth2.ColliderComponent>();
        private readonly List<GameObject> _colliderOwners = new List<GameObject>();
        private ColliderDependencyBindings _colliderBindings;
        private Transform _rigIdentity;
        private string _colliderSignature;
        private Action<Renderer> _rendererMeshChanged;
        private readonly List<GameObject> _destroyingColliders = new List<GameObject>();
        public bool HasPendingDestruction
        {
            get { DrainRetired(); return _retired.Count > 0 || _fading.Count > 0 || _destroyingColliders.Count > 0; }
        }

        public List<int> Reconcile(CharacterPhysicsRequest request, CharacterCatalogSO catalog)
        {
            _rendererMeshChanged = request.RendererMeshChanged;
            var missing = new List<int>();
            var desired = new HashSet<int>(request.PhysicsDefinitionIndices);
            bool sameRig = _rigIdentity == request.RigBones[0];
            foreach (int index in new List<int>(_outgoing.Keys))
                if (!desired.Contains(index) || !sameRig) RetireOutgoing(index);
            foreach (int index in new List<int>(_attachments.Keys))
            {
                var entry = _attachments[index];
                bool live = desired.Contains(index) && entry.Cloth != null && entry.Cloth.IsValid();
                if (live && entry.Held && request.DeferredDefinitionIndices.Contains(index)) continue;
                if (HatStyleRuntime.Enabled && live && entry.Held && !entry.RestHidden && sameRig
                    && entry.Signature == MagicaInputSignature.Build(request, catalog.PhysicsDefinitions[index]).Canonical)
                {
                    entry.Held = false;
                    continue;
                }
                bool keep = live && !entry.Held
                    && entry.Signature == MagicaInputSignature.Build(request, catalog.PhysicsDefinitions[index]).Canonical;
                if (keep)
                {
                    var sources = request.SourcesFor(catalog.PhysicsDefinitions[index]);
                    keep = sources.Count == entry.Renderers.Count;
                    for (int source = 0; keep && source < entry.Renderers.Count; source++)
                        keep = ReferenceEquals(entry.Renderers[source], sources[source].Renderer);
                }
                if (keep) continue;
                if (live && sameRig && (entry.Held || request.SourcesFor(catalog.PhysicsDefinitions[index]).Exists(source => entry.Renderers.Contains(source.Renderer)))) Supersede(index);
                else Retire(index);
            }
            foreach (int index in request.PhysicsDefinitionIndices)
                if (!_attachments.ContainsKey(index) && !request.DeferredDefinitionIndices.Contains(index)) missing.Add(index);
            var colliderSignature = new System.Text.StringBuilder(catalog.CatalogHash).Append('|').Append(request.BodyIndex);
            foreach (int selected in request.SelectedDefinitionIndices)
                if (catalog.Definitions[selected].PhysicsColliders.Count > 0) colliderSignature.Append('|').Append(selected);
            string identity = colliderSignature.ToString();
            if (_rigIdentity != request.RigBones[0] || _colliderSignature != identity)
            {
                foreach (var owner in _colliderOwners)
                {
                    _colliderBindings?.Remove(owner.transform);
                    owner.SetActive(false);
                    _activeOwners.Remove(owner); _ownedObjects.Remove(owner); _destroyingColliders.Add(owner);
                    RuntimeObjects.Destroy(owner);
                }
                _colliderOwners.Clear(); Colliders.Clear(); _colliderCount = 0;
                _rigIdentity = request.RigBones[0];
                _colliderSignature = identity;
            }
            _colliderBindings = request.ColliderBindings;
            return missing;
        }

        public void RegisterAttachment(int index, string signature, MagicaCloth2.MagicaCloth cloth, GameObject staging,
            List<Renderer> renderers, CharacterPhysicsRequest request)
        {
            var entry = new Attachment { Index = index, Signature = signature, Cloth = cloth };
            entry.Owners.Add(staging); entry.Renderers.AddRange(renderers);
            var definition = CharacterContent.LoadCatalog().PhysicsDefinitions[index];
            entry.ClothIdentity = definition.OwningPartGuid;
            foreach (var source in request.SourcesFor(definition))
            {
                entry.PartIndices.Add(source.PartIndex);
                entry.Levels.Add(source.LevelIndex);
                entry.Sources.Add(source.AcquireGeometry());
            }
            _attachments.Add(index, entry);
        }

        public void OwnDetached(int index, GameObject owner)
        {
            Own(owner);
            _attachments[index].Owners.Add(owner);
        }

        public bool HoldForHandover(SkinnedMeshRenderer renderer, GameObject root)
        {
            foreach (var entry in _attachments.Values)
            {
                if (!entry.Live || entry.Held || !entry.Renderers.Contains(renderer)) continue;
                var materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    if (materials[slot] == null) continue;
                    var carrierMaterial = new Material(materials[slot]);
                    materials[slot] = carrierMaterial;
                    entry.CarrierMaterials.Add(carrierMaterial);
                }
                renderer.sharedMaterials = materials;
                if (!entry.Owners.Contains(root))
                {
                    Own(root);
                    Activate(root);
                    entry.Owners.Add(root);
                }
                entry.Held = true;
                return true;
            }
            return false;
        }

        public bool HideForRest(SkinnedMeshRenderer renderer, GameObject root)
        {
            bool held = HoldForHandover(renderer, root);
            foreach (var entry in _attachments.Values)
                if (entry.Held && entry.Renderers.Contains(renderer)) { entry.RestHidden = true; held = true; }
            // A cloth already on its way out (its successor still builds) owns the renderer just the same, and takes it
            // along when it is retired: the caller must not go on drawing it either.
            foreach (var entry in _outgoing.Values)
                if (entry.Renderers.Contains(renderer)) { entry.RestHidden = true; held = true; }
            if (held) renderer.forceRenderingOff = true;
            return held;
        }

        public bool AwaitsHandover(int partIndex)
        {
            foreach (var entry in _outgoing.Values) if (DrawsPart(entry, partIndex)) return true;
            foreach (var entry in _attachments.Values) if (entry.Held && DrawsPart(entry, partIndex)) return true;
            return false;
        }

        private static bool DrawsPart(Attachment entry, int partIndex)
        {
            for (int i = 0; i < entry.PartIndices.Count; i++)
                if (entry.PartIndices[i] == partIndex && entry.Renderers[i] != null && !entry.Renderers[i].forceRenderingOff) return true;
            return false;
        }

        internal void ShareCulling(int index, MagicaCloth2.MagicaCloth cloth)
        {
            if (_outgoing.TryGetValue(index, out var outgoing))
                cloth.SerializeData.cullingSettings.cameraCullingRenderers.AddRange(outgoing.Renderers);
        }

        internal bool TryHandOver()
        {
            bool handed = true;
            foreach (var outgoing in _outgoing.Values)
            {
                if (outgoing.Carried) continue;
                if (!_attachments.TryGetValue(outgoing.Index, out var successor) || !ClothStateTransfer.HasSettled(successor.Cloth))
                {
                    handed = false;
                    continue;
                }
                if (!outgoing.RestHidden && ClothStateTransfer.HasSettled(outgoing.Cloth)) ClothStateTransfer.Copy(outgoing.Cloth, successor.Cloth);
                outgoing.Carried = true;
            }
            return handed;
        }

        internal void CompleteHandover()
        {
            foreach (var outgoing in _outgoing.Values)
            {
                foreach (var owner in outgoing.Owners)
                    if (owner != null)
                        foreach (var renderer in owner.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
                outgoing.FadeFrame = Time.frameCount;
                _fading.Add(outgoing);
            }
            _outgoing.Clear();
            foreach (var entry in _attachments.Values) entry.Live = true;
        }

        private void Supersede(int index)
        {
            if (_outgoing.ContainsKey(index)) RetireOutgoing(index);
            var entry = _attachments[index];
            Unsubscribe(entry.Cloth);
            _cloths.Remove(entry.Cloth);
            foreach (var renderer in entry.Renderers) _ownedRenderers.Remove(renderer);
            _attachments.Remove(index);
            _outgoing.Add(index, entry);
        }

        private void Retire(int index)
        {
            var entry = _attachments[index];
            _attachments.Remove(index);
            Retire(entry);
        }

        private void RetireOutgoing(int index)
        {
            var entry = _outgoing[index];
            _outgoing.Remove(index);
            Retire(entry);
        }

        private void Retire(Attachment entry)
        {
            Unsubscribe(entry.Cloth);
            _cloths.Remove(entry.Cloth);
            foreach (var renderer in entry.Renderers) _ownedRenderers.Remove(renderer);
            foreach (var owner in entry.Owners)
            {
                _ownedObjects.Remove(owner);
                _activeOwners.Remove(owner);
                if (owner != null) { owner.SetActive(false); DestroyOwner(owner); }
            }
            foreach (var material in entry.CarrierMaterials) if (material != null) DestroyOwner(material);
            entry.CarrierMaterials.Clear();
            _retired.Add(entry);
        }

        private void Unsubscribe(MagicaCloth2.MagicaCloth cloth)
        {
            for (int subscription = _subscriptions.Count - 1; subscription >= 0; subscription--)
                if (_subscriptions[subscription].cloth == cloth)
                {
                    var handlers = _subscriptions[subscription];
                    if (handlers.cloth != null)
                    {
                        handlers.cloth.OnBuildComplete -= handlers.built;
                        handlers.cloth.OnRendererMeshChange -= handlers.mesh;
                    }
                    _subscriptions.RemoveAt(subscription);
                }
        }

        public void DrainRetired()
        {
            for (int index = _fading.Count - 1; index >= 0; index--)
            {
                var entry = _fading[index];
                if (Time.frameCount <= entry.FadeFrame + 1) continue;
                _fading.RemoveAt(index);
                Retire(entry);
            }
            for (int index = _destroyingColliders.Count - 1; index >= 0; index--)
                if (_destroyingColliders[index] == null) _destroyingColliders.RemoveAt(index);
            for (int index = _retired.Count - 1; index >= 0; index--)
            {
                var entry = _retired[index];
                bool destroyed = true;
                foreach (var owner in entry.Owners) destroyed &= owner == null;
                if (!destroyed) continue;
                foreach (var source in entry.Sources) source.Dispose();
                _retired.RemoveAt(index);
            }
        }

        public void Subscribe(MagicaCloth2.MagicaCloth cloth, Action<MagicaCloth2.MagicaCloth, bool> built, Action<MagicaCloth2.MagicaCloth, Renderer, bool> mesh)
            => _subscriptions.Add((cloth, built, mesh));

        internal MagicaCloth2.MagicaCloth FindCloth(int index) => _attachments.TryGetValue(index, out var attachment) ? attachment.Cloth : null;

        internal void NotifyRendererMeshChanged(Renderer renderer)
        {
            if (!Released && _ownedRenderers.Contains(renderer)) _rendererMeshChanged?.Invoke(renderer);
        }

        internal void BindColliderInputs(List<MagicaCloth2.ColliderComponent> colliders, Action<MagicaCloth2.MagicaCloth> changed)
        {
            foreach (var cloth in _cloths)
            {
                cloth.SerializeData.colliderCollisionConstraint.colliderList = colliders;
                if (cloth.IsValid()) changed(cloth);
            }
        }

        public bool IsValid
        {
            get
            {
                foreach (var cloth in _cloths)
                {
                    if (cloth == null)
                        return false;
                    if (!cloth.IsValid())
                        return false;
                }
                return _cloths.Count > 0;
            }
        }

        public int ComponentCount => _cloths.Count + _colliderCount;
        private int _colliderCount;
        public void RegisterCollider(GameObject owner) { Own(owner); _colliderOwners.Add(owner); _colliderCount++; }

        public IEnumerable<KeyValuePair<int, SkinnedMeshRenderer>> OwnedRenderers
        {
            get
            {
                foreach (var attachment in _attachments.Values)
                    for (int index = 0; !attachment.Held && index < attachment.PartIndices.Count; index++)
                        if (attachment.Levels[index] == 0)
                            yield return new KeyValuePair<int, SkinnedMeshRenderer>(attachment.PartIndices[index], (SkinnedMeshRenderer)attachment.Renderers[index]);
            }
        }
        private readonly List<Renderer> _ownedRenderers = new List<Renderer>();
        public IEnumerable<CharacterPhysicsRenderer> OwnedBindings
        {
            get
            {
                foreach (var attachment in _attachments.Values)
                    for (int index = 0; !attachment.Held && index < attachment.PartIndices.Count; index++)
                        yield return new CharacterPhysicsRenderer(attachment.PartIndices[index], attachment.Levels[index], (SkinnedMeshRenderer)attachment.Renderers[index]);
            }
        }

        internal void ApplyDistanceOverrides(CharacterPhysicsRequest request)
        {
            foreach (var entry in _attachments.Values)
            {
                var settings = entry.Cloth.SerializeData.cullingSettings;
                if (entry.AuthoredDistance == null) entry.AuthoredDistance = Capture(entry.ClothIdentity, settings);
                var saved = request.DistanceOverrides?.Find(value => value.ClothIdentity == entry.ClothIdentity);
                if (saved != null) Apply(entry.Cloth, saved);
            }
        }

        public void CaptureDistanceOverrides(List<CharacterClothDistanceOverride> destination)
        {
            if (destination == null) return;
            foreach (var entry in _attachments.Values)
            {
                if (entry.Cloth == null || entry.AuthoredDistance == null) continue;
                var current = Capture(entry.ClothIdentity, entry.Cloth.SerializeData.cullingSettings);
                var original = entry.AuthoredDistance;
                destination.RemoveAll(value => value.ClothIdentity == current.ClothIdentity);
                if (current.Enabled != original.Enabled || current.Length != original.Length || current.FadeRatio != original.FadeRatio)
                    destination.Add(current);
            }
        }

        public void ResetDistanceOverrides()
        {
            foreach (var entry in _attachments.Values)
                if (entry.Cloth != null && entry.AuthoredDistance != null) Apply(entry.Cloth, entry.AuthoredDistance);
        }

        public void PauseUndrawnCloth()
        {
            foreach (var entry in _attachments.Values)
            {
                var cloth = entry.Cloth;
                if (cloth == null || !cloth.IsValid() || cloth.SerializeData.clothType != MagicaCloth2.ClothProcess.ClothType.MeshCloth) continue;
                bool drawn = IsDrawn(entry) || PredecessorDrawn(entry.Index);
                bool paused = cloth.SerializeData.cullingSettings.distanceCullingLength.use && !drawn;
                bool disabledByUser = paused && !cloth.enabled;
                if (paused == entry.Paused || disabledByUser) continue;
                entry.Paused = paused;
                cloth.enabled = !paused;
            }
        }

        private bool PredecessorDrawn(int index)
        {
            if (_outgoing.TryGetValue(index, out var outgoing) && IsDrawn(outgoing)) return true;
            foreach (var fading in _fading) if (fading.Index == index && IsDrawn(fading)) return true;
            return false;
        }

        private static bool IsDrawn(Attachment entry) => entry.Renderers.Exists(renderer => renderer != null && renderer.isVisible);

        private static CharacterClothDistanceOverride Capture(string identity, MagicaCloth2.CullingSettings settings) => new CharacterClothDistanceOverride
        {
            ClothIdentity = identity, Enabled = settings.distanceCullingLength.use,
            Length = settings.distanceCullingLength.value, FadeRatio = settings.distanceCullingFadeRatio
        };

        internal static void Apply(MagicaCloth2.MagicaCloth cloth, CharacterClothDistanceOverride value)
        {
            if (!float.IsFinite(value.Length) || value.Length < 0 || !float.IsFinite(value.FadeRatio) || value.FadeRatio < 0 || value.FadeRatio > 1)
                throw new InvalidOperationException("Invalid cloth distance override: " + value.ClothIdentity);
            var settings = cloth.SerializeData.cullingSettings;
            settings.distanceCullingLength.use = value.Enabled;
            settings.distanceCullingLength.value = value.Length;
            settings.distanceCullingFadeRatio = value.FadeRatio;
            if (cloth.IsValid()) cloth.SetParameterChange();
        }

        public void Register(MagicaCloth2.MagicaCloth cloth, GameObject owner, IEnumerable<Renderer> renderers)
        {
            if (cloth != null && !_cloths.Contains(cloth))
                _cloths.Add(cloth);
            if (owner != null && !_ownedObjects.Contains(owner))
                _ownedObjects.Add(owner);
            foreach (var renderer in renderers)
                if (!_ownedRenderers.Contains(renderer)) _ownedRenderers.Add(renderer);
        }

        public void RefreshMorphInputs()
        {
            foreach (var cloth in _cloths)
            {
                if (cloth != null)
                    cloth.SetParameterChange();
            }
        }

        public void DestroyAll(bool immediateDestruction = false)
        {
            _destroyImmediately |= immediateDestruction;
            if (immediateDestruction)
            {
                foreach (var retired in _retired) foreach (var owner in retired.Owners) if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
                foreach (var owner in _destroyingColliders) if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
                DrainRetired();
            }
            if (Released) return;
            Released = true;
            foreach (int index in new List<int>(_attachments.Keys)) Retire(index);
            foreach (int index in new List<int>(_outgoing.Keys)) RetireOutgoing(index);
            foreach (var entry in _fading) Retire(entry);
            _fading.Clear();
            foreach (var subscription in _subscriptions)
                if (subscription.cloth != null)
                {
                    subscription.cloth.OnBuildComplete -= subscription.built;
                    subscription.cloth.OnRendererMeshChange -= subscription.mesh;
                }
            _subscriptions.Clear();
            _cloths.Clear();
            foreach (var owned in _ownedObjects)
            {
                if (owned != null)
                {
                    owned.SetActive(false);
                    _destroyingColliders.Add(owned);
                    DestroyOwner(owned);
                }
            }
            _ownedObjects.Clear();
            _activeOwners.Clear();
            _ownedRenderers.Clear();
            _rendererMeshChanged = null;
            _colliderCount = 0;
            foreach (var owner in _colliderOwners) if (owner != null) _colliderBindings?.Remove(owner.transform);
            _colliderOwners.Clear(); Colliders.Clear();
            DrainRetired();
        }

        private void DestroyOwner(UnityEngine.Object owner)
        {
            if (_destroyImmediately) UnityEngine.Object.DestroyImmediate(owner);
            else RuntimeObjects.Destroy(owner);
        }
    }
}
