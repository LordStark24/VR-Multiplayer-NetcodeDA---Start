using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using MagicaCloth2;
using QFS.MagicaPreBuild;
using UnityEngine;

namespace QFS
{
    internal sealed class MagicaCharacterPhysicsBackend : ICharacterPhysicsBackend
    {
        private sealed class PendingAttach
        {
            public CharacterPhysicsRequest Request;
            public MagicaPhysicsLease Lease;
            public Action<ICharacterPhysicsLease, CharacterPhysicsStatus> Complete;
            public int Next;
            public int Remaining;
            public bool Failed;
            public bool CollidersPrepared;
            public readonly List<PhysicsColliderDefinition> ColliderDefinitions = new List<PhysicsColliderDefinition>();
            public int ColliderCursor;
            public ClothPreparation Preparing;
            public bool PartnersBound;
            public bool Cancelled;
            public List<int> Missing;
            public readonly List<ColliderComponent> Colliders = new List<ColliderComponent>();
            public int SettledFrame = -1;
            public bool HandedOver;
        }

        private sealed class ClothPreparation
        {
            public int Index;
            public int Stage;
            public string Signature;
            public GameObject Staging;
            public GameObject Owner;
            public MagicaCloth Cloth;
            public int Reported;
            public int BuildRequested;
            public int ActivatedFrame;
            public List<Renderer> PreparedRenderers;
            public MagicaPreBuildCatalogSO.PreBuildEntry Exact;
            public MagicaCloth Template;
        }
        private int _pendingCursor;
        private int _leaseCursor;
        private bool _retirementTurn;
        private int _measurementFrame = -1;
        private int _waitingRemaining;
        private double _frameOwnedMs;
        private MagicaPreBuildCatalogSO _localCatalog;
        private ResourceRequest _localCatalogRequest;
        private readonly HashSet<string> _prewarmed = new HashSet<string>(StringComparer.Ordinal);
        private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
        private long _mainCallbackTicks;
        private double _maxRecentStepMs;
        public int WarmupCalls { get; private set; }
        private const int HandoverFrameLimit = 30;
        private readonly List<PendingAttach> _pending = new List<PendingAttach>();
        private readonly List<MagicaPhysicsLease> _leases = new List<MagicaPhysicsLease>();
        private readonly ConcurrentQueue<(PendingAttach pending, MagicaCloth cloth, bool success)> _completed = new ConcurrentQueue<(PendingAttach, MagicaCloth, bool)>();
        private readonly ConcurrentQueue<(MagicaPhysicsLease lease, Renderer renderer)> _meshChanges = new ConcurrentQueue<(MagicaPhysicsLease, Renderer)>();
        public string BackendName => "MagicaCloth2";
        public bool IsAvailable => Application.isPlaying;
        public double MaxOwnedFrameMs { get; private set; }
        public double PublicCallMs { get; private set; }
        public int InitializeCalls { get; private set; }
        public int BuildCalls { get; private set; }
        public int RemapCalls { get; private set; }
        internal int CurrentPreparationStage
        {
            get { foreach (var pending in _pending) if (!pending.Cancelled && pending.Preparing != null) return pending.Preparing.Stage; return -1; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterBackend()
        {
            var backend = new MagicaCharacterPhysicsBackend();
            CharacterPhysicsBackendRegistry.Register(backend);
            MagicaManager.OnPostSimulation += backend.HandOverSettledCloth;
            backend.PreloadLocalCatalog();
            var catalog = CharacterContent.LoadCatalog();
            if (catalog != null)
            {
                foreach (var definition in catalog.PhysicsDefinitions)
                    MagicaInputSignature.WarmStaticText(definition);
                foreach (var method in new System.Reflection.MethodBase[]
                {
                    typeof(MagicaCharacterPhysicsBackend).GetMethod(nameof(TryAttach)),
                    typeof(MagicaPhysicsLease).GetMethod(nameof(MagicaPhysicsLease.Reconcile)),
                    typeof(MagicaInputSignature).GetMethod(nameof(MagicaInputSignature.Build), new[] { typeof(CharacterPhysicsRequest), typeof(PhysicsDefinition) })
                })
                    if (method != null) System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
        }

        public bool TryAttach(CharacterPhysicsRequest request, Action<ICharacterPhysicsLease, CharacterPhysicsStatus> onComplete, out ICharacterPhysicsLease lease)
        {
            var owned = request.PreviousLease as MagicaPhysicsLease;
            long started = System.Diagnostics.Stopwatch.GetTimestamp(); double publicStart = PublicCallMs;
            if (owned == null || owned.Released) { owned = new MagicaPhysicsLease(); _leases.Add(owned); }
            foreach (var previous in _pending) if (previous.Lease == owned) previous.Cancelled = true;
            var catalog = CharacterContent.LoadCatalog();
            foreach (int index in request.PhysicsDefinitionIndices) MagicaInputSignature.WarmStaticText(catalog.PhysicsDefinitions[index]);
            request.ResolveLegacySources(catalog);
            var missing = owned.Reconcile(request, catalog);
            if (HatStyleRuntime.Enabled) request.CaptureRestInputs(catalog, missing);
            if (owned.Colliders.Count > 0) request.ColliderBindings?.Apply(request.Morphs);
            lease = owned;
            var pending = new PendingAttach { Request = request, Lease = owned, Complete = onComplete, Remaining = missing.Count, Missing = missing,
                CollidersPrepared = owned.Colliders.Count > 0 };
            pending.Colliders.AddRange(owned.Colliders);
            foreach (int selected in request.SelectedDefinitionIndices) pending.ColliderDefinitions.AddRange(CharacterContent.LoadCatalog().Definitions[selected].PhysicsColliders);
            _pending.Add(pending);
            RecordOwnedWork(started, publicStart);
            return true;
        }

        public void DrainPendingCompletions()
        {
            double reserve = Math.Max(_maxRecentStepMs * 1.5, 3.0);
            while (_frameOwnedMs + reserve < 8.0)
            {
                long stepStart = System.Diagnostics.Stopwatch.GetTimestamp();
                double publicStart = PublicCallMs;
                bool more = TryStepPreparation();
                double stepOwned = (System.Diagnostics.Stopwatch.GetTimestamp() - stepStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency - (PublicCallMs - publicStart);
                _maxRecentStepMs = Math.Max(stepOwned, _maxRecentStepMs);
                if (!more) break;
            }
        }

        public bool TryStepPreparation()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            double publicStart = PublicCallMs;
            try
            {
                if (_measurementFrame != Time.frameCount)
                {
                    _measurementFrame = Time.frameCount; _frameOwnedMs = 0; _waitingRemaining = _pending.Count;
                }
                _retirementTurn = !_retirementTurn;
                if (_retirementTurn && _leases.Count > 0)
                {
                    if (_leaseCursor >= _leases.Count) _leaseCursor = 0;
                    var lease = _leases[_leaseCursor]; lease.DrainRetired();
                    if (lease.Released && !lease.HasPendingDestruction) { _leases.RemoveAt(_leaseCursor); return true; }
                    _leaseCursor++;
                }
                if (_completed.TryDequeue(out var completion))
                {
                    if (!completion.pending.Cancelled && !completion.pending.Lease.Released)
                    { completion.pending.Remaining--; completion.pending.Failed |= !completion.success || !completion.cloth.IsValid(); }
                    return true;
                }
                if (_meshChanges.TryDequeue(out var change))
                {
                    change.lease.NotifyRendererMeshChanged(change.renderer);
                    return true;
                }
                if (_pending.Count == 0) return false;
                if (_pendingCursor >= _pending.Count) _pendingCursor = 0;
                var pending = _pending[_pendingCursor];
                if (pending.Cancelled || pending.Lease.Released) { pending.Request.ReleaseRestInputs(); _pending.RemoveAt(_pendingCursor); return true; }
                if (pending.Failed)
                {
                    _pending.RemoveAt(_pendingCursor); pending.Cancelled = true;
                    pending.Request.ReleaseRestInputs();
                    pending.Complete(pending.Lease, CharacterPhysicsStatus.Failed); return true;
                }
                var catalog = CharacterContent.LoadCatalog();
                try
                {
                    if (!pending.CollidersPrepared)
                    {
                        if (pending.ColliderCursor < pending.ColliderDefinitions.Count) CreateCollider(pending, pending.ColliderDefinitions[pending.ColliderCursor++]);
                        else
                        {
                            pending.Request.ColliderBindings?.Apply(pending.Request.Morphs);
                            pending.Lease.BindColliderInputs(pending.Colliders, cloth => PublicCall(cloth.SetParameterChange));
                            pending.CollidersPrepared = true;
                        }
                        _pendingCursor++; return true;
                    }
                    if (pending.Next < pending.Missing.Count)
                    {
                        if (pending.Preparing == null)
                        {
                            pending.Preparing = new ClothPreparation { Index = pending.Missing[pending.Next] };
                            _pendingCursor++; return true;
                        }
                        if (pending.Preparing.Stage == 0 && !LoadLocalCatalog())
                        {
                            _pendingCursor++; return _waitingRemaining-- > 0;
                        }
                        if (pending.Preparing.Stage == 7 && (Time.frameCount <= pending.Preparing.ActivatedFrame || !pending.Preparing.Owner.activeInHierarchy))
                        {
                            _pendingCursor++; return _waitingRemaining-- > 0;
                        }
                        PrepareClothStep(pending, catalog);
                        _pendingCursor++; return true;
                    }
                    if (pending.Remaining == 0 && !pending.PartnersBound)
                    {
                        foreach (int index in pending.Request.PhysicsDefinitionIndices)
                        {
                            if (pending.Request.DeferredDefinitionIndices.Contains(index)) continue;
                            var definition = catalog.PhysicsDefinitions[index];
                            if (definition.SyncPartnerPath == null) continue;
                            int partner = catalog.PhysicsDefinitions.FindIndex(candidate => candidate.SourcePrefabGuid == definition.SourcePrefabGuid && candidate.ClothPath == definition.SyncPartnerPath);
                            var cloth = pending.Lease.FindCloth(index);
                            cloth.SerializeData.selfCollisionConstraint.syncPartner = pending.Lease.FindCloth(partner);
                            PublicCall(cloth.SetParameterChange);
                        }
                        pending.PartnersBound = true; return true;
                    }
                    if (pending.Remaining == 0)
                    {
                        if (!pending.Failed && !pending.HandedOver)
                        {
                            if (pending.SettledFrame < 0)
                            {
                                pending.SettledFrame = Time.frameCount;
                                pending.HandedOver = !pending.Lease.HasOutgoing;
                            }
                            else if (Time.frameCount - pending.SettledFrame > HandoverFrameLimit) pending.HandedOver = true;
                            if (!pending.HandedOver)
                            {
                                _pendingCursor++; return _waitingRemaining-- > 0;
                            }
                        }
                        if (!pending.Failed) pending.Lease.CompleteHandover();
                        pending.Lease.ApplyDistanceOverrides(pending.Request);
                        _pending.RemoveAt(_pendingCursor);
                        pending.Request.ReleaseRestInputs();
                        pending.Complete(pending.Lease, pending.Failed ? CharacterPhysicsStatus.Failed : CharacterPhysicsStatus.Ready);
                        return true;
                    }
                }
                catch (Exception error)
                {
                    _pending.RemoveAt(_pendingCursor); pending.Failed = true;
                    pending.Request.ReleaseRestInputs();
                    pending.Complete(pending.Lease, CharacterPhysicsStatus.Failed); Debug.LogException(error);
                    return true;
                }
                _pendingCursor++; return _waitingRemaining-- > 0;
            }
            finally
            {
                RecordOwnedWork(started, publicStart);
            }
        }

        internal void PreloadLocalCatalog()
        {
            try
            {
                _localCatalog = Resources.Load<MagicaPreBuildCatalogSO>("QFSMagica/MagicaPreBuildCatalog");
                if (_localCatalog == null) throw new InvalidOperationException("Automatic buyer-local stock preparation catalog is missing");
            }
            catch (InvalidOperationException) { _localCatalog = null; }
        }

        private bool LoadLocalCatalog()
        {
            if (_localCatalog != null) return true;
            if (_localCatalogRequest == null)
            {
                _localCatalogRequest = Resources.LoadAsync<MagicaPreBuildCatalogSO>("QFSMagica/MagicaPreBuildCatalog");
                return false;
            }
            if (!_localCatalogRequest.isDone) return false;
            _localCatalog = _localCatalogRequest.asset as MagicaPreBuildCatalogSO;
            _localCatalogRequest = null;
            if (_localCatalog == null) throw new InvalidOperationException("Automatic buyer-local stock preparation catalog is missing");
            return true;
        }

        private void PrepareClothStep(PendingAttach pending, CharacterCatalogSO catalog)
        {
            var request = pending.Request; var preparation = pending.Preparing;
            var definition = catalog.PhysicsDefinitions[preparation.Index];
            switch (preparation.Stage++)
            {
                case 0:
                    MagicaInputSignature signature;
                    signature = MagicaInputSignature.Build(request, definition);
                    preparation.Signature = signature.Canonical;
                    var local = _localCatalog;
                    if (local == null || local.SchemaVersion != MagicaPreBuildCatalogSO.CurrentSchemaVersion)
                        throw new InvalidOperationException("Automatic buyer-local stock preparation is incomplete for " + definition.OwningPartGuid);
                    preparation.Exact = local.FindExact(catalog.Bodies[request.BodyIndex].DefinitionId, definition.OwningPartGuid, signature);
                    if (preparation.Exact != null)
                    {
                        if (!(preparation.Exact.SharedData is PreBuildScriptableObject shared) || shared.sharePreBuildDataList.Count != 1)
                            throw new InvalidOperationException("A local PreBuild must contain exactly one signature");
                        if (_prewarmed.Add(signature.Canonical)) { PublicCall(shared.Warmup); WarmupCalls++; }
                        preparation.Template = preparation.Exact.PreparedCloth;
                    }
                    else preparation.Template = local.RuntimeTemplateFor(catalog, definition);
                    if (preparation.Template == null)
                        throw new InvalidOperationException((preparation.Exact != null ? "Prepared cloth reference missing for " : "Automatic buyer-local stock preparation is incomplete for ") + definition.OwningPartGuid);
                    break;
                case 1:
                    preparation.Staging = new GameObject("QFSPhysicsStaging"); preparation.Staging.SetActive(false);
                    preparation.Staging.transform.SetParent(request.ActorRoot, false); pending.Lease.Own(preparation.Staging);
                    if (preparation.Exact != null)
                    {
                        preparation.Owner = UnityEngine.Object.Instantiate(preparation.Exact.Template, preparation.Staging.transform, false);
                        var node = string.IsNullOrEmpty(preparation.Exact.PreparedClothPath) ? preparation.Owner.transform : preparation.Owner.transform.Find(preparation.Exact.PreparedClothPath);
                        preparation.Cloth = node.GetComponent<MagicaCloth>();
                        preparation.PreparedRenderers = new List<Renderer>(preparation.Cloth.SerializeData.sourceRenderers);
                        foreach (var renderer in preparation.PreparedRenderers) renderer.enabled = false;
                    }
                    else
                    {
                        preparation.Cloth = UnityEngine.Object.Instantiate(preparation.Template, preparation.Staging.transform, false);
                        preparation.Owner = preparation.Cloth.gameObject;
                    }
                    preparation.Owner.SetActive(false);
                    if (HatStyleRuntime.Enabled && preparation.PreparedRenderers == null)
                    {
                        preparation.PreparedRenderers = new List<Renderer>();
                        foreach (var source in request.SourcesFor(definition))
                        {
                            var holder = new GameObject(source.Renderer.name);
                            holder.transform.SetParent(preparation.Staging.transform, false);
                            var copy = holder.AddComponent<SkinnedMeshRenderer>();
                            copy.sharedMesh = source.RestMesh; copy.bones = source.Renderer.bones; copy.rootBone = source.Renderer.rootBone;
                            copy.enabled = false;
                            for (int channel = 0; channel < copy.sharedMesh.blendShapeCount; channel++) copy.SetBlendShapeWeight(channel, source.Renderer.GetBlendShapeWeight(channel));
                            preparation.PreparedRenderers.Add(copy);
                        }
                    }
                    var renderers = preparation.PreparedRenderers ?? request.SourcesFor(definition).ConvertAll<Renderer>(source => source.Renderer);
                    if (renderers.Count != request.SourcesFor(definition).Count) throw new InvalidOperationException("Prepared cloth source mapping differs from the current LOD layout.");
                    pending.Lease.Register(preparation.Cloth, preparation.Owner, renderers);
                    pending.Lease.RegisterAttachment(preparation.Index, preparation.Signature, preparation.Cloth, preparation.Staging, renderers, request);
                    PositionInput(preparation.Cloth.transform, request, definition);
                    break;
                case 2:
                    if (preparation.PreparedRenderers != null)
                        for (int source = 0; source < preparation.PreparedRenderers.Count; source++)
                        {
                            var renderer = (SkinnedMeshRenderer)preparation.PreparedRenderers[source];
                            var target = request.SourcesFor(definition)[source].Renderer;
                            renderer.name = target.name;
                            renderer.transform.SetParent(target.transform.parent, false);
                            renderer.transform.localPosition = target.transform.localPosition;
                            renderer.transform.localRotation = target.transform.localRotation;
                            renderer.transform.localScale = target.transform.localScale;
                            renderer.rootBone = target.rootBone;
                            renderer.bones = target.bones;
                            pending.Lease.OwnDetached(preparation.Index, renderer.gameObject);
                        }
                    Configure(preparation.Cloth, request, definition, pending.Colliders, catalog, preparation.PreparedRenderers);
                    pending.Lease.ShareCulling(preparation.Index, preparation.Cloth); break;
                case 3: PublicCall(() => { preparation.Cloth.DisableAutoBuild(); preparation.Cloth.Initialize(); }); InitializeCalls++; break;
                case 4:
                    var boneMap = BoneMap(request, definition, catalog, preparation.PreparedRenderers);
                    PublicCall(() => preparation.Cloth.ReplaceTransform(boneMap)); RemapCalls++; break;
                case 5:
                    Action<MagicaCloth, Renderer, bool> changed = (cloth, renderer, custom) =>
                    {
                        long started = System.Diagnostics.Stopwatch.GetTimestamp();
                        try { _meshChanges.Enqueue((pending.Lease, renderer)); }
                        finally { RecordCallback(started); }
                    };
                    Action<MagicaCloth, bool> built = (cloth, success) =>
                    {
                        long started = System.Diagnostics.Stopwatch.GetTimestamp();
                        try { if (Volatile.Read(ref preparation.BuildRequested) != 0 && Interlocked.Exchange(ref preparation.Reported, 1) == 0) _completed.Enqueue((pending, cloth, success)); }
                        finally { RecordCallback(started); }
                    };
                    preparation.Cloth.OnRendererMeshChange += changed; preparation.Cloth.OnBuildComplete += built;
                    pending.Lease.Subscribe(preparation.Cloth, built, changed); break;
                case 6:
                    PublicCall(() => pending.Lease.Activate(preparation.Owner));
                    PublicCall(() => pending.Lease.Activate(preparation.Staging));
                    preparation.ActivatedFrame = Time.frameCount; break;
                case 7:
                    Volatile.Write(ref preparation.BuildRequested, 1);
                    bool accepted = false; PublicCall(() => accepted = preparation.Cloth.BuildAndRun()); BuildCalls++;
                    if (!accepted && Interlocked.Exchange(ref preparation.Reported, 1) == 0) _completed.Enqueue((pending, preparation.Cloth, false));
                    pending.Next++; pending.Preparing = null; break;
            }
        }

        internal static void PositionInput(Transform target, CharacterPhysicsRequest request, PhysicsDefinition definition)
        {
            var parentScale = target.parent != null ? target.parent.lossyScale : Vector3.one;
            Vector3 scale;
            if (definition.RealignToBone)
            {
                var bone = request.RigBones[CharacterContent.LoadCatalog().BodyAssets[request.BodyIndex].FindBone(definition.RealignBoneName)];
                target.SetPositionAndRotation(bone.TransformPoint(definition.RealignLocalPosition), bone.rotation * definition.RealignLocalRotation);
                // The cloth frame must scale with the bone (height and head size rescale it): the authored selection lives
                // in this frame, and a frame left at the authored scale shifts it off the mesh.
                scale = Vector3.Scale(definition.RealignStretch(bone.localToWorldMatrix), definition.RealignLocalScale);
            }
            else
            {
                target.SetPositionAndRotation(request.ActorRoot.TransformPoint(definition.ClothLocalPosition), request.ActorRoot.rotation * definition.ClothLocalRotation);
                scale = Vector3.Scale(request.ActorRoot.lossyScale, definition.ClothLocalScale);
            }
            target.localScale = new Vector3(scale.x / parentScale.x, scale.y / parentScale.y, scale.z / parentScale.z);
        }

        private void PublicCall(Action call)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            long callbackStart = Interlocked.Read(ref _mainCallbackTicks);
            try { call(); }
            finally { PublicCallMs += (System.Diagnostics.Stopwatch.GetTimestamp() - started - (Interlocked.Read(ref _mainCallbackTicks) - callbackStart)) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; }
        }

        private void RecordCallback(long started)
        {
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            if (Environment.CurrentManagedThreadId == _mainThreadId) Interlocked.Add(ref _mainCallbackTicks, elapsed);
        }

        internal static Dictionary<string, Transform> BoneMap(CharacterPhysicsRequest request, PhysicsDefinition definition, CharacterCatalogSO catalog, List<Renderer> preparedRenderers = null)
        {
            request.ResolveLegacySources(catalog, definition);
            var map = new Dictionary<string, Transform>(RigBoneNames(request.RigBones), StringComparer.Ordinal);
            var sources = request.SourcesFor(definition);
            for (int i = 0; i < sources.Count; i++)
            {
                int partIndex = sources[i].PartIndex;
                var renderer = preparedRenderers != null ? preparedRenderers[i] : sources[i].Renderer;
                string rendererName = sources[i].LevelIndex == 0 ? catalog.PartAssets[partIndex].SourceRendererName : sources[i].Renderer.name;
                if (renderer != null && !string.IsNullOrEmpty(rendererName))
                    map[rendererName] = renderer.transform;
            }
            return map;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Transform[], Dictionary<string, Transform>> RigBoneNameMaps
            = new System.Runtime.CompilerServices.ConditionalWeakTable<Transform[], Dictionary<string, Transform>>();

        private static Dictionary<string, Transform> RigBoneNames(Transform[] rigBones)
            => RigBoneNameMaps.GetValue(rigBones, BuildRigBoneNames);

        private static Dictionary<string, Transform> BuildRigBoneNames(Transform[] rigBones)
        {
            var map = new Dictionary<string, Transform>(rigBones.Length, StringComparer.Ordinal);
            foreach (var bone in rigBones) if (!map.ContainsKey(bone.name)) map.Add(bone.name, bone);
            return map;
        }

        internal static void Configure(MagicaCloth cloth, CharacterPhysicsRequest request, PhysicsDefinition definition, List<ColliderComponent> colliders, CharacterCatalogSO catalog, List<Renderer> preparedRenderers = null)
        {
            var bones = BoneMap(request, definition, catalog, preparedRenderers);
            var data = cloth.SerializeData;
            JsonUtility.FromJsonOverwrite(definition.ParametersJson, data);
            var sources = request.SourcesFor(definition);
            data.sourceRenderers = preparedRenderers ?? sources.ConvertAll<Renderer>(source => source.Renderer);
            data.paintMaps = new List<Texture2D>();
            if (data.paintMode != ClothSerializeData.PaintMode.Manual)
                foreach (var source in sources) data.paintMaps.Add(definition.PaintMaps[definition.SourcePartIndices.IndexOf(source.PartIndex)]);
            data.rootBones = definition.RootBoneNames.ConvertAll(name => bones[name]);
            data.customSkinningSetting.skinningBones = definition.CustomSkinningBoneNames.ConvertAll(name => bones[name]);
            data.colliderCollisionConstraint.colliderList = colliders;
            data.colliderCollisionConstraint.collisionBones = definition.CollisionBoneNames.ConvertAll(name => bones[name]);
            if (!string.IsNullOrEmpty(definition.NormalAlignmentBoneName)) data.normalAlignmentSetting.adjustmentTransform = bones[definition.NormalAlignmentBoneName];
            if (!string.IsNullOrEmpty(definition.InertiaAnchorBoneName)) data.inertiaConstraint.anchor = bones[definition.InertiaAnchorBoneName];
            data.cullingSettings.cameraCullingMethod = CullingSettings.CameraCullingMethod.ManualRenderer;
            data.cullingSettings.cameraCullingRenderers = new List<Renderer>(data.sourceRenderers);
            if (HatStyleRuntime.Enabled)
                foreach (var source in sources)
                    if (!data.cullingSettings.cameraCullingRenderers.Contains(source.Renderer)) data.cullingSettings.cameraCullingRenderers.Add(source.Renderer);
            foreach (var source in request.RenderSources)
                if (definition.CullingPartIndices.Contains(source.PartIndex) && !data.cullingSettings.cameraCullingRenderers.Contains(source.Renderer))
                    data.cullingSettings.cameraCullingRenderers.Add(source.Renderer);
            if (request.ClothDistanceViewpoint != null) data.cullingSettings.distanceCullingReferenceObject = request.ClothDistanceViewpoint.gameObject;
            else if (!string.IsNullOrEmpty(definition.DistanceCullingBoneName)) data.cullingSettings.distanceCullingReferenceObject = bones[definition.DistanceCullingBoneName].gameObject;
        }

        private void CreateCollider(PendingAttach pending, PhysicsColliderDefinition definition)
        {
            ColliderComponent collider = null;
            collider = CreateCollider(pending.Request.RigBones, definition, pending.Request.ColliderBindings, () => PublicCall(collider.UpdateParameters));
            pending.Colliders.Add(collider);
            pending.Lease.Colliders.Add(collider);
            pending.Lease.RegisterCollider(collider.gameObject);
            pending.Lease.Activate(collider.gameObject);
        }

        // Inactive; bound to the morphs that move it when bindings are given.
        internal static ColliderComponent CreateCollider(Transform[] rigBones, PhysicsColliderDefinition definition, ColliderDependencyBindings bindings, Action inputsChanged)
        {
            var parent = rigBones[definition.RigBoneIndex];
            var owner = new GameObject("QFSCollider");
            owner.SetActive(false);
            owner.transform.SetParent(parent, false);
            owner.transform.localPosition = definition.LocalPosition;
            owner.transform.localRotation = definition.LocalRotation;
            owner.transform.localScale = definition.LocalScale;
            ColliderComponent collider;
            if (definition.Shape == 0) collider = owner.AddComponent<MagicaSphereCollider>();
            else if (definition.Shape == 1)
            {
                var capsule = owner.AddComponent<MagicaCapsuleCollider>();
                capsule.direction = (MagicaCapsuleCollider.Direction)definition.Direction;
                capsule.reverseDirection = definition.ReverseDirection;
                capsule.radiusSeparation = definition.RadiusSeparation;
                capsule.alignedOnCenter = definition.AlignedOnCenter;
                collider = capsule;
            }
            else collider = owner.AddComponent<MagicaPlaneCollider>();
            collider.center = definition.Center;
            collider.SetSize(definition.Size);
            if (definition.Morphs.Count > 0 && bindings != null)
            {
                var bound = new ColliderDependencyBindings.BoundCollider
                {
                    ColliderTransform = owner.transform, BaseLocalPosition = definition.AdaptationPosition,
                    BaseLocalEuler = definition.AdaptationEuler, BaseLocalScale = definition.AdaptationScale,
                    InputsChanged = inputsChanged
                };
                foreach (var morph in definition.Morphs)
                    bound.Mappings.Add(new ColliderDependencyBindings.Mapping { MorphIndex = morph.MorphIndex, Multiplier = .01f,
                        ClampMin = true, Min = 0f, ClampMax = true, Max = 1f,
                        PositionScale = morph.PositionDelta, RotationScale = morph.EulerDelta, Scale = morph.ScaleDelta });
                bindings.Bind(bound);
            }
            return collider;
        }

        public void Detach(ICharacterPhysicsLease lease)
        {
            if (!(lease is MagicaPhysicsLease owned)) return;
            foreach (var pending in _pending)
            {
                if (pending.Lease != owned) continue;
                pending.Cancelled = true;
                pending.Request.ReleaseRestInputs();
            }
            owned.DestroyAll();
        }
        public void NotifyColliderInputsChanged(ICharacterPhysicsLease lease)
        {
            if (lease is MagicaPhysicsLease owned)
                foreach (var cloth in owned.Cloths) PublicCall(cloth.SetParameterChange);
        }
        public void ReleaseUnusedContent()
        {
            if (_leases.Count != 0) throw new InvalidOperationException("Unused physics content cannot reset while leases/destruction fences are live");
            PublicCall(MagicaManager.UnloadUnusedData);
            _prewarmed.Clear();
            _maxRecentStepMs = 0;
            MaxOwnedFrameMs = 0; PublicCallMs = 0;
            WarmupCalls = 0; InitializeCalls = 0; BuildCalls = 0; RemapCalls = 0; _frameOwnedMs = 0; _measurementFrame = -1;
            Interlocked.Exchange(ref _mainCallbackTicks, 0);
        }

        private void RecordOwnedWork(long started, double publicStart)
        {
            if (_measurementFrame != Time.frameCount) { _measurementFrame = Time.frameCount; _frameOwnedMs = 0; _waitingRemaining = _pending.Count; }
            double owned = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency - (PublicCallMs - publicStart);
            _maxRecentStepMs = Math.Max(owned, _maxRecentStepMs);
            _frameOwnedMs += owned;
            MaxOwnedFrameMs = Math.Max(MaxOwnedFrameMs, _frameOwnedMs);
        }

        private void HandOverSettledCloth()
        {
            foreach (var pending in _pending)
            {
                bool awaitsHandover = !pending.Cancelled && !pending.Failed && !pending.HandedOver && pending.SettledFrame >= 0 && !pending.Lease.Released;
                if (awaitsHandover) pending.HandedOver = pending.Lease.TryHandOver();
            }
        }

        public void Shutdown(bool immediateDestruction)
        {
            MagicaManager.OnPostSimulation -= HandOverSettledCloth;
            foreach (var pending in _pending) pending.Cancelled = true;
            foreach (var pending in _pending) pending.Request.ReleaseRestInputs();
            _pending.Clear();
            while (_completed.TryDequeue(out var completion)) completion.pending.Cancelled = true;
            _meshChanges.Clear();
            foreach (var lease in _leases) lease.DestroyAll(immediateDestruction);
            if (immediateDestruction) _leases.Clear();
        }
    }
}
