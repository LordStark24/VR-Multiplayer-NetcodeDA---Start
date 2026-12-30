using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Jobs;

namespace QFS
{
    internal sealed partial class CharacterAssembly
    {
        partial void ObserveResolvedStyle(ResolvedCharacter resolved);
        partial void ObserveFramePhase(string phase);
        public const float WanderRange = 0.35f;
        public const float WanderSpeed = 0.5f;
        public const float WanderPreviewSuppression = 0.2f;

        private readonly GeneratorManager _owner;
        private Transform _actorRoot;
        private CharacterRuntimeHost _host;
        private RecipeSnapshot _lastSnapshot;
        private CharacterComposition _lastComposition;
        private DrawPlan _lastFullPlan;
        private CharacterBuildOperation _activeOperation;
        private bool _suspended;
        private bool _released;
        private float _lastPreviewTime = -999f;
        private Vector2 _noiseSeed;
        private readonly float[] _expressionWeights = new float[ExpressionWeights.WeightCount];
        private float[] _expressionPublishedWeights = Array.Empty<float>();
        private readonly HashSet<int> _directLiveMorphs = new HashSet<int>();
        private AuthoredExpression _authoredExpression = AuthoredExpression.None;
        private FaceCaptureBuild _faceCapture;
        internal CharacterFaceCapture AttachedCapture;
        // Ordered by update level; _levelBindingStart[level + 1] begins each level's range (level -1 always updates).
        private readonly List<(SkinnedMeshRenderer renderer, int meshChannel, int morphIndex, int expressionSlot, int level)> _liveBindings = new List<(SkinnedMeshRenderer, int, int, int, int)>();
        private readonly int[] _levelBindingStart = new int[MaxLevels + 2];
        private readonly List<(int morphIndex, int expressionSlot)> _liveMorphs = new List<(int, int)>();
        private readonly int[] _evaluatedSkinBindings = new int[16];
        private const int MaxLevels = 8;
        private LODGroup _lodGroup;
        private float[] _lodThresholds = Array.Empty<float>();
        private readonly int[] _slotLevel = new int[MaxLevels];
        private readonly Renderer[][] _slotRenderers = new Renderer[MaxLevels][];
        // The level its cameras select is built with the character; the remaining levels follow in one background operation.
        private CharacterBuildOperation _levelOperation;
        private int _residentLevels;
        private int _activeLevels = ~0;
        private int _visibleLevels = ~0;
        internal int ActiveLevels => _activeLevels;
        internal int VisibleLevels => _visibleLevels;
        private CharacterFaceCaptureChannels _faceChannels;
        private Func<int, bool> _captureExternalOwnership;
        internal CharacterFaceCaptureChannels FaceChannels => _faceChannels;
        internal bool SuppressEmotions { get; set; }
        internal float MouthEngagement { get; set; }
        internal Func<int, bool> CaptureExternalOwnership
        {
            get => _captureExternalOwnership;
            set => _captureExternalOwnership = value;
        }

        private bool CaptureExternallyOwns(int output) => _captureExternalOwnership != null && _captureExternalOwnership(output);
        internal Func<string, bool> ExpressionExternalOwnership;
        // The LOD slots Unity drew last frame (bit 0 = full detail); all bits until levels are published, 0 off-screen.
        // Character Idle plays its head poses only near (slot 0 or 1).
        internal int VisibleLodSlots { get; private set; } = ~0;

        internal static int LodLevelCount(CharacterLodLayout layout, int limit) => limit <= 0 ? layout.Levels.Count : Math.Min(limit, layout.Levels.Count);
        private int LevelCount => LodLevelCount(_host.Content.Catalog.LodLayout, _owner.LodLevelLimit);
        internal bool LodLevelsPending => Current != null && (((1 << LevelCount) - 1) & ~_residentLevels) != 0;

        public ulong Generation { get; private set; }
        internal long RuntimeId { get; private set; }
        internal bool FrameFaultReported; // CharacterFrameDriver
        internal GeneratorManager Owner => _owner;

        internal RecipeSnapshot CaptureCurrentSnapshot()
        {
            var snapshot = _lastSnapshot.Clone();
            snapshot.ExpressionPoint = ExpressionPoint;
            snapshot.MouthOpen = MouthOpen;
            snapshot.WanderEnabled = WanderActive;
            snapshot.Eyes = Current.Eyes.Clone();
            snapshot.DirectLiveMorphNames = _directLiveMorphs.Select(index => _host.Content.Catalog.Morphs[index].Name).ToArray();
            snapshot.AuthoredExpression = _authoredExpression;
            foreach (var morph in snapshot.Morphs)
            {
                int index = _host.Content.Catalog.FindMorphIndex(morph.Name);
                if (index >= 0)
                {
                    float value = Morphs.GetValue(new MorphId(index));
                    if (Current.TryFindMorph(morph.Name, out var resolved)) value -= resolved.Value - morph.Value;
                    morph.Value = value;
                }
            }
            return snapshot;
        }
        internal CapturedCharacterState CaptureForSubmission()
        {
            FlushHatStyle();
            var state = new CapturedCharacterState(CaptureCurrentSnapshot(), _host.Content.Catalog);
            _host.RecordHatCapture(state, RuntimeId, _hatRevision);
            return state;
        }
        public ResolvedCharacter Current { get; private set; }
        public CompiledBody Body { get; private set; }
        public CharacterRigBinding Rig { get; private set; } = new CharacterRigBinding();
        public CharacterRenderSet RenderSet { get; private set; } = new CharacterRenderSet();
        public CharacterGeometry Geometry { get; } = new CharacterGeometry();
        public CharacterAppearance Appearance { get; private set; } = new CharacterAppearance();
        public CharacterMorphState Morphs { get; private set; } = new CharacterMorphState();
        public CharacterPartSelection Selection { get; } = new CharacterPartSelection();
        public CharacterPhysics Physics { get; } = new CharacterPhysics();
        public CharacterBounds Bounds { get; private set; } = new CharacterBounds();
        internal CharacterRendererAnimation RendererAnimation { get; } = new CharacterRendererAnimation();

        private int _forcedLod = -1;
        public ColliderDependencyBindings ColliderBindings { get; } = new ColliderDependencyBindings();
        // (HatHairReaction): hair cloth whose shape follows the hat is built from that shape, like any cloth
        // whose shape a slider changed. While the hat is being dragged every step changes the shape, so the cloth waits
        // for a short pause; the hair is drawn un-simulated meanwhile.
        internal const float ReactingClothPause = 0.35f;
        private float _reactingClothDue = -1f;
        private string _reactingClothShape;
        private readonly List<CharacterPhysicsRenderer> _awaitingCloth = new List<CharacterPhysicsRenderer>();
        internal bool HoldsReactingCloth => _reactingClothDue >= 0f;
        // (HatHairReaction, HatFit): the drag preview. A shape the hat and the hair follow (head width) changes
        // the maps they are fitted and pressed with, and those take most of a rebuild. While such a shape is dragged
        // (changes come less than DragPreviewPause apart) the hat and the hair are fitted and pressed with the maps of the
        // shape last built in full; once the changes stop for DragPreviewPause, the character is built in full again, so
        // what is shown at rest is exactly what a single change would have built. The switch: DragPreview. Play mode only
        // (an edit-mode spawner has no frames to rebuild it in), unless the dev lab sets DragPreviewInEditMode.
        internal static bool DragPreview = true;
        internal static bool DragPreviewInEditMode;
        internal const float DragPreviewPause = 0.25f;
        private float _morphEditTime = -999f;
        private bool _previewAllowed;
        private ResolvedCharacter _fullShape;
        private bool _previewShown;
        internal bool ShowsDragPreview => _previewShown;
        // (HatHairReaction): the drag preview of the hat style (pad, size, width, depth, turn). Every LOD level of
        // the cloth hair is built at each step, and each level would build its own hat map for the new hat style. While the
        // hat style keeps changing (less than DragPreviewPause apart) the lower levels' hair is pressed under the top
        // level's hat map (ResolvedCharacter.HatMapsFromTop); the top level, the one on show in the creator, is built
        // exactly. Settled like the drag preview above. Switch: HatStylePreview (with DragPreview).
        internal static bool HatStylePreview = true;
        // During that preview the lower levels also leave out the hair's surface pass and skin guard (GeometryBuild); true
        // keeps them (lab).
        internal static bool HatStylePreviewFinePasses;
        // During that preview the skin under the hat keeps its tuck of the last full build (TuckSourceFor); false: tucked
        // again at every step (lab).
        internal static bool HatStyleTuckPreview = true;
        private float _hatStyleEditTime = -999f;
        // Set by the creator while its hat style pad or sliders are held: even the first change is a step of a drag.
        internal bool HatStyleHeld;
        // Hat style drag steps are built over frames, the newest waiting while one is built (TryReconcile); false: each
        // step is built at once, as the caller asks (lab).
        internal static bool HatStyleStreamed = true;
        private CharacterBuildOperation _stepOperation;
        private (ResolvedCharacter Resolved, RecipeSnapshot Snapshot) _waitingStep;

        public bool IsBuilding => _activeOperation != null && !_activeOperation.IsTerminal;
        internal CharacterBuildOperation BuildOperation => _activeOperation;
        public bool IsReleased => _released;
        public Exception LastBuildFailure { get; private set; }
        public bool WanderActive { get; set; }
        public Vector2 ExpressionPoint { get; set; }
        public float MouthOpen { get; set; } = 1f;

        public event Action GeometryPublished;
        public event Action BuildFailed;

        public CharacterAssembly(GeneratorManager owner, Transform actorRoot)
        {
            _owner = owner;
            _suspended = !owner.isActiveAndEnabled;
            _actorRoot = actorRoot;
            _host = CharacterRuntimeHost.Instance;
            RuntimeId = _host.RegisterActor(this);
            _noiseSeed = new Vector2(
                UnityEngine.Random.value * 1000f,
                UnityEngine.Random.value * 1000f);
            Physics.StatusChanged += OnPhysicsStatusChanged;
            Physics.DistanceOverrides = owner.ClothDistanceOverrides;
            Physics.SetSuspended(_suspended);
        }

        public bool TryReconcile(RecipeSnapshot snapshot, CharacterRecipeSO sourceRecipe, bool immediate, out string error, bool preserveLiveState = false)
        {
            using var work = _host.Scheduler.MeasureWork(!immediate);
            error = null;
            if (_activeOperation != null && _activeOperation.ResourcesTransferred)
                _host.Scheduler.CompleteImmediately(_activeOperation);
            if (_released)
            {
                error = "assembly released";
                return false;
            }
            if (!_host.Content.TryLoad(out error))
                return false;
            snapshot = snapshot.Clone();
            // The character's own hat fit and glasses style switches (its spawner's, or its spawn request's).
            if (_owner != null) { snapshot.HatFitOff = !_owner.HatFitEnabled; snapshot.GlassesStyleOff = !_owner.GlassesStyleEnabled; }
            if (preserveLiveState)
            {
                snapshot.ExpressionPoint = ExpressionPoint;
                snapshot.MouthOpen = MouthOpen;
                snapshot.WanderEnabled = WanderActive;
                snapshot.DirectLiveMorphNames = _directLiveMorphs.Select(index => _host.Content.Catalog.Morphs[index].Name).ToArray();
                snapshot.AuthoredExpression = _authoredExpression;
                foreach (var value in Morphs.Values)
                    if (_host.Content.Catalog.Morphs[value.Key].ChannelClass == (int)MorphChannelClass.LiveExpression)
                    {
                        string name = _host.Content.Catalog.Morphs[value.Key].Name;
                        var live = snapshot.Morphs.Find(m => m.Name == name);
                        if (live == null) snapshot.Morphs.Add(new SnapshotMorph { Name = name, Value = value.Value });
                        else live.Value = value.Value;
                    }
            }
            LastBuildFailure = null;

            var resolver = new RecipeResolver(_host.Content.Catalog, _host.Content.Library);
            CharacterPhysicsMode mode = (CharacterPhysicsMode)snapshot.PhysicsMode;
            if (!resolver.TryResolve(snapshot, mode, out ResolvedCharacter resolved, out error))
                return false;
            resolver.ApplyColors(resolved, snapshot);
            resolved.FaceCapture = _faceCapture?.ForBody(resolved.BodyDefinitionId);
            ObserveResolvedStyle(resolved);
            if (HatStyleRuntime.Enabled)
            {
                if (TryLiveHatStyle(resolved, snapshot)) return true;
                _desiredHatStyle = snapshot.HatStyle; _hasDesiredHatStyle = true; _hatStyleDirty = false;
                if (_previewAllowed) resolved.MapSource = DragPreviewSource(resolved);
                _previewShown = resolved.MapSource != null;
                if (!_previewShown) _fullShape = resolved;
                return StartBuild(resolved, snapshot, immediate, out error);
            }
            // The drag preview (DragPreview): built with the hat's and hair's maps of the shape last built in full.
            if (_previewAllowed) resolved.MapSource = DragPreviewSource(resolved);
            // The hat style drag preview (HatStylePreview): the lower levels' hair reads the top level's hat map, and the
            // skin stays tucked as it was under the hat last built in full (HatStyleTuckPreview).
            bool hatStep = resolved.MapSource == null && HatStyleDragged(resolved);
            if (hatStep)
            {
                resolved.HatMapsFromTop = HatStylePreview && resolved.HairReacts && LevelCount > 1;
                resolved.TuckSource = TuckSourceFor(resolved);
            }
            if (resolved.MapSource == null && !resolved.HatMapsFromTop && resolved.TuckSource == null) { _fullShape = resolved; _previewShown = false; }
            else _previewShown = true;

            // A hat style drag step in the creator (its pad or slider held) is built over the next frames, within the frame
            // budget, with its maps made on job workers (HatStyleStreamed). A step that comes while the one before is still
            // being built waits for it, and only the newest waiting step is built: the hat follows the pad without holding up
            // the frame. The drag settles with a full build at once, as before (SettleDragPreview).
            _waitingStep = default;
            if (hatStep && _previewShown && HatStyleHeld && HatStyleStreamed && Application.isPlaying)
            {
                if (IsBuilding && _activeOperation == _stepOperation) { _waitingStep = (resolved, snapshot); return true; }
                return StartStep(resolved, snapshot, out error);
            }
            return StartBuild(resolved, snapshot, immediate, out error);
        }

        private bool StartStep(ResolvedCharacter resolved, RecipeSnapshot snapshot, out string error)
        {
            bool started = StartBuild(resolved, snapshot, immediate: false, out error);
            _stepOperation = _activeOperation;
            if (_stepOperation != null) _stepOperation.QuickJobs = true;
            return started;
        }

        // Builds the resolved character: at once (immediate), or queued for the build scheduler.
        private bool StartBuild(ResolvedCharacter resolved, RecipeSnapshot snapshot, bool immediate, out string error)
        {
            error = null;
            if (_activeOperation != null) ReleaseStaging(_activeOperation);
            _activeOperation = null;
            if (!HatStyleRuntime.Enabled) Generation++;
            if (_hatCompositionDirty && Current != null)
            {
                _lastComposition = CharacterComposition.Of(Current, _host.Content.Catalog, _host.Content.Library, _lastComposition.LevelCount, _owner.SeparatePartMeshes, out _lastFullPlan);
                _hatCompositionDirty = false;
            }
            var composition = CharacterComposition.Of(resolved, _host.Content.Catalog, _host.Content.Library, LevelCount, _owner.SeparatePartMeshes, out var fullPlan);

            if (Current != null && composition.Same(_lastComposition))
            {
                foreach (var morph in resolved.Morphs) Bounds.IncludeLiveWeight(morph.MorphIndex, morph.Value);
                _lastSnapshot = snapshot;
                RestoreLiveOverrides(snapshot);
                _lastFullPlan = fullPlan;
                RebindAppearancePages(fullPlan);
                if (!resolved.AppearanceEquals(Current))
                    ApplyColorsToBindings(resolved);
                ApplyMorphState(resolved);
                ApplyEyes(resolved);
                Current = resolved;
                ApplyVisualState(resolved);
                if (_lodGroup == null) RefreshLodMembership();
                RefreshLodBounds();
                ScheduleMissingLevel();
                return true;
            }

            // A level build in flight keeps running while the composition stays the same: it builds the same geometry.
            CancelLevelOperation();
            var body = _host.Content.Catalog.BodyAssets[resolved.BodyIndex];
            if (HatStyleRuntime.Enabled) Generation++;
            _host.Pool.InvalidateVersion(resolved.CatalogHash);
            bool ownsRig = !Rig.IsBound || Body != body || Current.CatalogHash != resolved.CatalogHash;
            var rig = ownsRig ? null : Rig;
            var morphs = new CharacterMorphState();
            morphs.ApplyResolved(resolved.Morphs);
            var request = new CharacterBuildRequest
            {
                ActorRoot = _actorRoot, Resolved = resolved, Snapshot = snapshot, Body = body, Rig = rig,
                Morphs = morphs, Appearance = new CharacterAppearance(), Selection = Selection, Physics = Physics,
                AttachPhysics = (CharacterPhysicsMode)snapshot.PhysicsMode != CharacterPhysicsMode.Disabled, Generation = Generation,
                OwnsRig = ownsRig, Completed = CompleteOperation, Composition = composition, FullPlan = fullPlan, KeptLevels = (1 << LevelCount) - 1
            };
            request.EditableHatStyle = HatStyleRuntime.Enabled && _owner.EditableHatStyle;
            request.SeparateParts = _owner.SeparatePartMeshes;
            request.SelectLevels = () => SelectForegroundLevels(request);
            request.PreviousRenderSet = RenderSet;
            _activeOperation = _host.Service.BeginBuild(request);
            if (immediate)
            {
                var operation = _activeOperation;
                _host.Service.CompleteImmediately(operation);
                if (operation.Current == CharacterBuildOperation.Stage.Failed)
                {
                    if (operation.Failure != null) Debug.LogException(operation.Failure);
                    error = operation.Failure?.Message;
                    return false;
                }
            }
            else
            {
                _host.Scheduler.Enqueue(_activeOperation);
            }
            return true;
        }

        public void PollOperation()
        {
            if (_activeOperation == null)
                return;
            if (!_activeOperation.IsTerminal)
                return;
            FinishOperation();
        }

        public void CompleteBuildImmediately()
        {
            if (HatStyleRuntime.Enabled) FlushHatStyle();
            if (_activeOperation != null) _host.Scheduler.CompleteImmediately(_activeOperation);
            SettleDragPreview(now: true);
            if (LastBuildFailure != null) throw new InvalidOperationException("Character build failed", LastBuildFailure);
        }

        internal void CancelPendingBuild()
        {
            if (_activeOperation != null && _activeOperation.ResourcesTransferred)
            {
                _host.Scheduler.CompleteImmediately(_activeOperation);
                return;
            }
            CancelLevelOperation();
            Generation++;
            if (_activeOperation != null) ReleaseStaging(_activeOperation);
            _activeOperation = null;
        }

        // (CharacterBuildService.PlanAhead) for a batch built at once.
        public void PlanAhead()
        {
            if (_activeOperation != null) _host.Service.PlanAhead(_activeOperation);
        }

        public void ScheduleNativeWork()
        {
            if (_activeOperation != null) _host.Service.ScheduleNativeWork(_activeOperation);
        }

        private void FinishOperation()
        {
            if (_activeOperation != null) CompleteOperation(_activeOperation);
        }

        private void CompleteOperation(CharacterBuildOperation operation)
        {
            if (_released || operation.Request.Generation != Generation)
            {
                ReleaseStaging(operation);
                if (!operation.IsTerminal) operation.Current = CharacterBuildOperation.Stage.Cancelled;
                _activeOperation = null;
                return;
            }
            if (operation.Current == CharacterBuildOperation.Stage.Failed)
            {
                LastBuildFailure = operation.Failure;
                ReleaseStaging(operation);
                BuildFailed?.Invoke();
                _activeOperation = null;
                return;
            }
            if (operation.Current == CharacterBuildOperation.Stage.Publishing && operation.PublishPhase == 0)
            {
                Publish(operation);
                if (operation.Current != CharacterBuildOperation.Stage.Failed) operation.PublishPhase = 1;
                return;
            }
            if (operation.Current == CharacterBuildOperation.Stage.Publishing && operation.PublishPhase == 1)
            {
                PublishFinalize(operation);
                ScheduleMissingLevel();
                return;
            }
        }

        private void Publish(CharacterBuildOperation operation)
        {
            var previous = RenderSet;
            CharacterRenderSet @new = new CharacterRenderSet();
            foreach (var staged in operation.StagedGroups)
                @new.Add(staged);
            _faceChannels?.ReadAll();
            CharacterLook.LiftOffFace(this);
            var migrateWeights = CharacterRendererAnimation.CaptureFinalWeights(previous, @new, Morphs, operation.Request.Morphs);

            var bounds = operation.Request.Bounds;
            LOD[] lods;
            var animatedTargets = new Dictionary<RenderGroupInstance, Transform>();
            try
            {
                lods = _owner.LodState.Prepare(_owner.GetComponent<LODGroup>(), _host.Content.Catalog.LodLayout, LevelCount);
                foreach (var group in @new.Groups)
                    if (group.Plan.LevelIndex == 0 && group.Plan.Kind == SegmentKind.ProtectedSegment)
                    {
                        var asset = _host.Content.Catalog.PartAssets[group.Plan.StandalonePartIndex];
                        var animator = operation.Request.Rig.Animator;
                        if (asset.AnimatorUsesForeignShell)
                        {
                            var shell = operation.Request.ForeignShells.Find(entry => entry.DefinitionId == asset.DefinitionId).ShellInstance;
                            var node = string.IsNullOrEmpty(asset.SourceAnimatorPath) ? shell.transform : shell.transform.Find(asset.SourceAnimatorPath);
                            animator = node.GetComponent<Animator>();
                        }
                        var target = string.IsNullOrEmpty(asset.RendererAnimationPath) ? animator.transform : animator.transform.Find(asset.RendererAnimationPath);
                        if (target == null) throw new InvalidOperationException(asset.DefinitionId + ": compiled animation target is missing: " + asset.RendererAnimationPath);
                        animatedTargets.Add(group, target);
                    }
                operation.Request.Appearance.ApplyEyeState(operation.Request.Resolved.Eyes);
                if (HatStyleRuntime.Enabled) RefreshStagedHatStyle(operation);
            }
            catch (Exception failure)
            {
                bounds.Dispose();
                operation.Request.Bounds = null;
                operation.Failure = failure;
                operation.Current = CharacterBuildOperation.Stage.Failed;
                LastBuildFailure = failure;
                ReleaseStaging(operation);
                BuildFailed?.Invoke();
                return;
            }

            Selection.ClearAll(operation.Request.ReusedPartOwners);
            Physics.InvalidatePendingCallbacks();
            bool rebindAnimator = false;
            foreach (var target in animatedTargets)
            {
                bool created = @new.PublishAnimationTarget(target.Key, target.Value, previous, bounds);
                var asset = _host.Content.Catalog.PartAssets[target.Key.Plan.StandalonePartIndex];
                rebindAnimator |= created && !asset.AnimatorUsesForeignShell;
                foreach (var counterpart in @new.Groups)
                    if (counterpart.Plan.LevelIndex > 0 && counterpart.Plan.BindingKey == target.Key.Plan.BindingKey)
                    {
                        counterpart.RendererRoot.transform.SetParent(target.Value.parent, false);
                        counterpart.RendererRoot.transform.localPosition = target.Value.localPosition;
                        counterpart.RendererRoot.transform.localRotation = target.Value.localRotation;
                        counterpart.RendererRoot.transform.localScale = target.Value.localScale;
                    }
            }
            if (rebindAnimator)
                CharacterRendererAnimation.RebindAnimator(operation.Request.Rig.Animator);
            for (int index = 0; index < operation.StagedGroups.Count; index++)
            {
                var group = operation.StagedGroups[index];
                var plan = operation.Plan.Groups[index];
                if (operation.Request.ReusedGroups.Contains(group))
                {
                    bounds.Register(group.Renderer, group.Artifact, operation.Request.Rig, UpdateLevel(plan));
                    previous.TransferGroup(group, Appearance, operation.Request.Appearance);
                    _host.Store.Release(operation.LeasedArtifacts[index]);
                }
                group.Plan = plan;
            }
            var handedParts = HoldOutgoingCloth(previous, operation.Request);
            previous.RendererReplaced -= OnRendererReplaced;
            previous.Release(artifact => _host.Store.Release(artifact), Appearance);
            Appearance.ReleaseAll();
            Bounds.Dispose();
            Bounds = bounds;
            operation.Request.Bounds = null;
            if (operation.Request.OwnsRig && Rig.IsBound)
            {
                var physicsFence = Physics.Lease;
                Physics.Detach();
                var oldShell = Rig.ShellInstance;
                Rig.Dispose();
                _host.Pool.Return(oldShell, Body, physicsFence, Current.CatalogHash);
            }
            Body = operation.Request.Body;
            Rig = operation.Request.Rig;
            Morphs = operation.Request.Morphs;
            Appearance = operation.Request.Appearance;
            RenderSet = @new;
            _residentLevels = operation.Request.Levels & ((1 << LevelCount) - 1);
            _activeLevels = ~0;
            RenderSet.RendererReplaced += OnRendererReplaced;
            RendererAnimation.Rebuild(RenderSet);
            Geometry.Clear();
            operation.Request.OwnsRig = false;
            operation.StagedGroups.Clear();
            operation.LeasedArtifacts.Clear();
            operation.ResourcesTransferred = true;
            foreach (var group in @new.Groups)
                Geometry.Hold(group);

            Current = operation.Request.Resolved;
            _lastSnapshot = operation.Request.Snapshot;
            RestoreLiveOverrides(_lastSnapshot);
            _lastComposition = operation.Request.Composition;
            _hatCompositionDirty = HatStyleRuntime.Enabled;
            _lastFullPlan = operation.Request.FullPlan;

            RebuildLiveBindings();
            RegisterSelection(operation.Request);
            ApplyEyes(Current);
            RebindAppearancePages(_lastFullPlan);
            ApplyColorsToBindings(Current);
            ApplyVisualState(Current);
            PublishLodMembership(lods);
            Rig.ShellInstance.SetActive(!_suspended);
            RenderSet.SetActive(!_suspended);
            migrateWeights();
            AwaitHandover(handedParts);
        }

        private HashSet<int> HoldOutgoingCloth(CharacterRenderSet previous, CharacterBuildRequest request)
        {
            var held = new HashSet<int>();
            if (request.OwnsRig || !(Physics.Lease is ICharacterClothLease cloth)) return held;
            // Hair kept on its old cloth is still pressed for the old hat (or not pressed at all), so after a hat change
            // it would poke through the new hat until the new cloth takes over. The new hair is shown at once instead.
            bool hatChanged = Current != null && (Current.HatDefinitionId ?? "") != (request.Resolved.HatDefinitionId ?? "");
            var catalog = _host.Content.Catalog;
            foreach (var group in previous.Groups.ToList())
            {
                if (!CharacterDrawPlanner.IsSimulatedCloth(group.Plan) || group.Renderer == null) continue;
                if (hatChanged && group.Plan.Sources.Exists(source => catalog.Parts[source.PartIndex].Category == (int)PartCategory.Hair)) continue;
                if (!cloth.HoldForHandover(group.Renderer, group.RendererRoot)) continue;
                previous.Handover(group, Appearance, artifact => _host.Store.Release(artifact));
                foreach (var source in group.Plan.Sources) held.Add(source.PartIndex);
            }
            return held;
        }

        private void AwaitHandover(HashSet<int> handedParts)
        {
            var cloth = Physics.Lease as ICharacterClothLease;
            foreach (var group in RenderSet.Groups)
            {
                if (!CharacterDrawPlanner.IsSimulatedCloth(group.Plan)) continue;
                foreach (var source in group.Plan.Sources)
                {
                    bool awaited = handedParts.Contains(source.PartIndex) || cloth != null && cloth.AwaitsHandover(source.PartIndex);
                    if (!awaited) continue;
                    group.Renderer.forceRenderingOff = true;
                    var awaiting = new CharacterPhysicsRenderer(source.PartIndex, group.Plan.LevelIndex, group.Renderer);
                    _awaitingCloth.Add(awaiting);
                    break;
                }
            }
        }

        private void RevealHandedOverCloth()
        {
            var cloth = Physics.Lease as ICharacterClothLease;
            _awaitingCloth.RemoveAll(awaiting =>
            {
                if (awaiting.Renderer != null && cloth != null && cloth.AwaitsHandover(awaiting.PartIndex)) return false;
                if (awaiting.Renderer != null) awaiting.Renderer.forceRenderingOff = false;
                return true;
            });
        }

        private void PublishFinalize(CharacterBuildOperation operation)
        {
            foreach (var morph in Current.Morphs) Bounds.IncludeLiveWeight(morph.MorphIndex, morph.Value);
            bool deferHatCloth = HatStyleRuntime.Enabled && HatEditOpen && _hatClothDirty;
            if (!deferHatCloth || !operation.Request.AttachPhysics) _hatClothDirty = false;
            if (operation.Request.AttachPhysics)
                BeginPhysicsAttach(HatStyleRuntime.Enabled ? deferHatCloth : HoldReactingCloth());
            else
                Physics.Detach();
            RevealHandedOverCloth();

            Rig.ShellInstance.SetActive(!_suspended);
            RenderSet.SetActive(!_suspended);
            if (!_suspended) _host.FrameDriver.Register(this);
            operation.Current = CharacterBuildOperation.Stage.Ready;
            _activeOperation = null;
            LetGoOfMaps(operation);
            Selection.NotifyAttached(operation.Request.ReusedPartOwners, () => !_released && operation.Request.Generation == Generation);
            if (!_released && operation.Request.Generation == Generation) GeometryPublished?.Invoke();
        }

        private void ReleaseStaging(CharacterBuildOperation operation)
        {
            _host.Service.ReleaseOperation(operation);
        }

        private void ApplyVisualState(ResolvedCharacter resolved)
        {
            WanderActive = resolved.WanderEnabled;
            ExpressionPoint = resolved.ExpressionPoint;
            MouthOpen = resolved.MouthOpen;
            Rig.ApplyAdjustments(resolved);
            RebuildLiveBindings();
        }

        private void ApplyColorsToBindings(ResolvedCharacter resolved)
        {
            foreach (var group in RenderSet.Groups)
            {
                var slots = group.Plan.MaterialSlots;
                for (int slot = 0; slot < slots.Count; slot++)
                {
                    var (segment, sourceIndex) = slots[slot];
                    var binding = group.SubmeshBindings[slot];
                    for (int index = 0; index < segment.Sources.Count; index++)
                    {
                        if (sourceIndex >= 0 && index != sourceIndex) continue;
                        var source = segment.Sources[index];
                        if (!resolved.TryFindPart(source.PartIndex, out var part) || source.Submesh >= part.Materials.Count)
                            continue;
                        if (binding.Material.HasProperty(CharacterApparelProgram.TableProperty))
                            binding.SetRecord(sourceIndex < 0 ? source.RecordIndex : 0, part.Materials[source.Submesh].Record, source.PartIndex);
                        else if (_host.Content.Catalog.Materials[source.DescriptorIndex].ProgramKind != MaterialProgram.Eye)
                            binding.SetRecord(0, part.Materials[source.Submesh].Record, source.PartIndex);
                    }
                }
                foreach (var binding in group.SubmeshBindings)
                    binding.FlushTable();
            }
            Bounds.SkinDisplacementRadius = Appearance.SkinDisplacementRadius;
        }

        private void ApplyMorphState(ResolvedCharacter resolved)
        {
            Morphs.ApplyResolved(resolved.Morphs);
        }

        private void ApplyEyes(ResolvedCharacter resolved)
        {
            Appearance.ApplyEyeState(resolved.Eyes);
        }

        // Cloth sources and animated counterparts are read by others whether or not they are drawn.
        internal static int UpdateLevel(RenderGroupPlan group) => group.Kind == SegmentKind.ProtectedSegment || CharacterDrawPlanner.IsSimulatedCloth(group) ? -1 : group.LevelIndex;

        private void RebuildLiveBindings()
        {
            _liveBindings.Clear();
            _liveMorphs.Clear();
            var morphs = new HashSet<int>();
            var faceRenderers = new HashSet<SkinnedMeshRenderer>();
            foreach (var group in RenderSet.Groups)
            {
                if (group.Artifact == null || group.Renderer == null)
                    continue;
                if (group.Plan.LevelIndex == 0 && group.Plan.Sources.Any(source => _host.Content.Catalog.Parts[source.PartIndex].ExpressionBearing))
                    faceRenderers.Add(group.Renderer);
                foreach (var channel in group.Artifact.LiveChannels)
                {
                    if (channel.Domain != LiveChannelDomain.Source) continue;
                    int slot = LiveExpressionSlot(_host.Content.Catalog, channel.MorphIndex);
                    _liveBindings.Add((group.Renderer, channel.MeshChannelIndex, channel.MorphIndex, slot, UpdateLevel(group.Plan)));
                    if (slot >= 0 && morphs.Add(channel.MorphIndex)) _liveMorphs.Add((channel.MorphIndex, slot));
                }
            }
            _liveBindings.Sort((left, right) => left.level.CompareTo(right.level));
            for (int slot = 0; slot < _evaluatedSkinBindings.Length; slot++) _evaluatedSkinBindings[slot] = -1;
            for (int index = 0; index < _liveBindings.Count; index++)
            {
                var binding = _liveBindings[index];
                int slot = _host.Content.Catalog.Morphs[binding.morphIndex].ExpressionSlot;
                if (slot >= 0 && faceRenderers.Contains(binding.renderer)) _evaluatedSkinBindings[slot] = index;
            }
            for (int level = -1, cursor = 0; level <= MaxLevels; level++)
            {
                _levelBindingStart[level + 1] = cursor;
                while (cursor < _liveBindings.Count && _liveBindings[cursor].level == level) cursor++;
            }
            _expressionPublishedWeights = new float[_liveBindings.Count];
            for (int index = 0; index < _liveBindings.Count; index++)
            {
                var binding = _liveBindings[index];
                float weight = Morphs.GetValue(new MorphId(binding.morphIndex));
                _expressionPublishedWeights[index] = weight;
                if (binding.renderer != null)
                    binding.renderer.SetBlendShapeWeight(binding.meshChannel, weight);
            }
            if (_faceCapture != null)
            {
                _faceChannels ??= new CharacterFaceCaptureChannels();
                _faceChannels.Rebind(RenderSet, _host.Content.Catalog, CaptureExternallyOwns);
            }
            else _faceChannels = null;
        }

        private void RegisterSelection(CharacterBuildRequest request)
        {
            foreach (var entry in request.ForeignShells)
            {
                if (entry.ShellInstance != null) entry.ShellInstance.SetActive(true);
                else if (entry.OwnsAnchor && entry.AnchorTransform != null) entry.AnchorTransform.gameObject.SetActive(true);
                Selection.Register(entry, Rig.Root, notify: false);
            }
            request.ForeignShells.Clear();
        }

        // The hair cloth parts the hat presses, and the shape each has now. Null: none.
        private string ReactingClothShape()
        {
            if (Current == null || !Current.HairReacts) return null;
            var catalog = _host.Content.Catalog;
            var parts = new System.Text.StringBuilder();
            var shapes = new System.Text.StringBuilder();
            foreach (int index in Current.PhysicsDefinitionIndices)
                foreach (int part in catalog.PhysicsDefinitions[index].SourcePartIndices)
                {
                    if (catalog.Parts[part].Category != (int)PartCategory.Hair) continue;
                    var group = FindGroupForPart(part);
                    if (group == null) continue;
                    parts.Append(part).Append(',');
                    shapes.Append(group.Artifact.Key.Canonical).Append(';');
                }
            return parts.Length == 0 ? null : parts + "|" + shapes;
        }

        // True while the pressed hair's cloth should wait: the hair that was already there changed shape (a hat style
        // drag, a head width drag) and may change again. A new character or hairstyle gets its cloth at once.
        private bool HoldReactingCloth()
        {
            string shape = ReactingClothShape();
            string previous = _reactingClothShape;
            _reactingClothShape = shape;
            if (shape == null || !Application.isPlaying)
            {
                _reactingClothDue = -1f;
                return false;
            }
            bool sameHair = previous != null && previous.Substring(0, previous.IndexOf('|')) == shape.Substring(0, shape.IndexOf('|'));
            if (!sameHair) _reactingClothDue = -1f;
            else if (previous != shape) _reactingClothDue = Time.unscaledTime + ReactingClothPause;
            return _reactingClothDue >= 0f;
        }

        private void TickReactingCloth()
        {
            if (HatStyleRuntime.Enabled) { TickHatCloth(); return; }
            if (_reactingClothDue < 0f || Time.unscaledTime < _reactingClothDue || IsBuilding || Current == null) return;
            _reactingClothDue = -1f;
            BeginPhysicsAttach();
        }

        private void BeginPhysicsAttach(bool holdReactingCloth = false)
        {
            if (HatStyleRuntime.Enabled) _hatPhysicsRevision = _publishedHatRevision;
            var request = CreatePhysicsRequest();
            if (holdReactingCloth && Current.HairReacts)
            {
                var catalog = _host.Content.Catalog;
                foreach (int index in request.PhysicsDefinitionIndices)
                    if (catalog.PhysicsDefinitions[index].SourcePartIndices.Exists(part => catalog.Parts[part].Category == (int)PartCategory.Hair))
                        request.DeferredDefinitionIndices.Add(index);
            }
            if (!_owner.ClothDistanceCulling) request.ClothDistanceViewpoint = _actorRoot;
            if (request.PhysicsDefinitionIndices.Count == 0) Physics.Detach();
            else Physics.TryBeginAttach(request);
            RevealHandedOverCloth();
        }

        internal CharacterPhysicsRequest CreatePhysicsRequest()
        {
            var catalog = _host.Content.Catalog;
            var request = new CharacterPhysicsRequest
            {
                BodyIndex = Current.BodyIndex,
                BodyDefinitionId = Current.BodyDefinitionId,
                Mode = Current.PhysicsMode,
                ActorRoot = _actorRoot,
                RigBones = Rig.Bones,
                RigAnimator = Rig.Animator,
                SourceMeshProvider = partIndex => catalog.PartAssets[partIndex].GeometryAt(0).SourceMesh,
                SourceGeometryLeaseProvider = partIndex => new CharacterGeometry.SourceLease(_host.Store, FindGroupForPart(partIndex).Artifact),
                RendererProvider = FindRendererForPart,
                GeometrySignatureProvider = partIndex => FindGroupForPart(partIndex)?.Artifact?.Key?.PortableCanonical(catalog),
                RendererMeshChanged = renderer =>
                {
                    if (!_released && RenderSet.Groups.Any(group => group.Renderer == renderer)) RebindPhysicsRenderer(renderer);
                },
                Morphs = Morphs,
                ColliderBindings = ColliderBindings
            };
            request.RigRestSignatureProvider = Rig.RestSignature;
            request.RenderSources = new List<CharacterPhysicsSource>();
            request.DistanceOverrides = _owner.ClothDistanceOverrides;
            foreach (var group in RenderSet.Groups)
            {
                if (group.Plan.LevelIndex != 0) continue;
                foreach (var source in group.Plan.Sources)
                    if (!request.RenderSources.Exists(binding => binding.PartIndex == source.PartIndex))
                    {
                        var artifact = group.Artifact;
                        request.RenderSources.Add(new CharacterPhysicsSource { PartIndex = source.PartIndex, LevelIndex = group.Plan.LevelIndex,
                            LevelKey = group.Plan.LevelKey, VariantIndex = source.VariantIndex, GeometrySignature = artifact.Key.PortableCanonical(catalog),
                            Renderer = group.Renderer, SourceMesh = catalog.PartAssets[source.PartIndex].Variants[source.VariantIndex].SourceMesh,
                            AcquireGeometry = () => new CharacterGeometry.SourceLease(_host.Store, artifact) });
                    }
            }
            request.RigRestSignature = Current.RigRestSignature();
            foreach (var part in Current.Parts)
            {
                if (!request.SelectedDefinitionIndices.Contains(part.DefinitionIndex)) request.SelectedDefinitionIndices.Add(part.DefinitionIndex);
            }
            request.PhysicsDefinitionIndices.AddRange(Current.PhysicsDefinitionIndices);
            foreach (var morph in Current.Morphs)
                request.StableMorphValues[morph.MorphIndex] = morph.Value;
            return request;
        }

        private RenderGroupInstance FindGroupForPart(int partIndex, int level = 0)
        {
            var groups = RenderSet != null ? RenderSet.Groups : null;
            if (groups == null)
                return null;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].Plan.LevelIndex != level) continue;
                var sources = groups[i].Plan.Sources;
                for (int s = 0; s < sources.Count; s++)
                    if (sources[s].PartIndex == partIndex)
                        return groups[i];
            }
            return null;
        }

        private SkinnedMeshRenderer FindRendererForPart(int partIndex) => FindGroupForPart(partIndex)?.Renderer;

        private void OnPhysicsStatusChanged(CharacterPhysicsStatus status)
        {
            if (status == CharacterPhysicsStatus.Ready)
            {
                BindPhysicsRenderers();
                RestStaleHatCloth();
            }
            RevealHandedOverCloth();
        }

        private void BindPhysicsRenderers()
        {
            var lease = Physics.Lease;
            if (lease == null)
                return;

            var sources = lease is ICharacterClothLease cloth ? cloth.OwnedBindings
                : lease.OwnedRenderers.Select(source => new CharacterPhysicsRenderer(source.Key, 0, source.Value));
            foreach (var source in sources)
            {
                var group = FindGroupForPart(source.PartIndex, source.LevelIndex);
                var renderer = source.Renderer;
                RenderSet.ReplaceRenderer(group, renderer, Bounds);
                renderer.enabled = !_suspended;
                RebindPhysicsRenderer(renderer);
            }
            RefreshLodMembership();
            RendererAnimation.Rebuild(RenderSet);
        }

        private void OnRendererReplaced(RenderGroupInstance group)
        {
            RebindPhysicsRenderer(group.Renderer);
            RendererAnimation.Rebuild(RenderSet);
            RefreshLodMembership();
        }

        private void RestoreLiveOverrides(RecipeSnapshot snapshot)
        {
            _authoredExpression = snapshot.AuthoredExpression;
            _directLiveMorphs.Clear();
            foreach (string name in snapshot.DirectLiveMorphNames)
            {
                int index = _host.Content.Catalog.FindMorphIndex(name);
                if (index >= 0) _directLiveMorphs.Add(index);
            }
        }

        private void RebindAppearancePages(DrawPlan fullPlan)
        {
            var planned = new Dictionary<(int, string), RenderGroupPlan>();
            foreach (var plan in fullPlan.Groups) planned.Add((plan.LevelIndex, plan.BindingKey), plan);
            for (int index = 0; index < RenderSet.Groups.Count; index++)
            {
                var group = RenderSet.Groups[index];
                group.Plan = planned[(group.Plan.LevelIndex, group.Plan.BindingKey)];
                var slots = group.Plan.MaterialSlots;
                for (int slot = 0; slot < slots.Count; slot++)
                {
                    var (segment, source) = slots[slot];
                    var binding = group.SubmeshBindings[slot];
                    if (source < 0)
                        binding.RebindPages(_host.Content.Library, segment.BasePages, segment.MaskPages, segment.NormalPages);
                    else if (binding.Material.HasProperty(CharacterApparelProgram.TableProperty))
                    {
                        var record = segment.Sources[source].Record;
                        binding.RebindPages(_host.Content.Library, new[] { record.BaseAddress.Page, -1, -1, -1 },
                            new[] { record.MaskAddress.Page, -1, -1, -1 }, new[] { record.NormalAddress.Page, -1, -1, -1 });
                    }
                }
            }
        }

        private void RebindPhysicsRenderer(Renderer renderer)
        {
            CharacterAPI.ClearPropertyBlock(renderer);
            foreach (var group in RenderSet.Groups)
                if (group.Renderer == renderer)
                    for (int i = 0; i < group.SubmeshBindings.Count; i++) group.SubmeshBindings[i].ApplyToRenderer(renderer, i);
            RebuildLiveBindings();
        }

        public FaceCaptureBuild FaceCapture => _faceCapture;

        public void SetFaceCapture(FaceCaptureBuild build, bool immediate = false)
        {
            if (ReferenceEquals(build, _faceCapture)) return;
            _faceCapture = build;
            if (_lastSnapshot == null) return;
            if (!TryReconcile(_lastSnapshot, _owner.ActiveRecipe, immediate, out string error, preserveLiveState: true))
                throw new InvalidOperationException(error);
        }

        public void ApplyMorph(string name, float value) => ApplyMorphs(new[] { (name, value) });

        // Several shapes at once (a slider sets its positive and its negative shape together): the shapes that change the
        // geometry are rebuilt once for all of them, not once each. Live expression shapes are only written.
        // held: the creator's slider is being held (its drag), so even its first change is a step of a drag.
        public void ApplyMorphs(IReadOnlyList<(string Name, float Value)> morphs, bool held = false)
        {
            RecipeSnapshot snapshot = null;
            foreach (var (name, value) in morphs)
            {
                if (ApplyLiveMorph(name, value) || _lastSnapshot == null) continue;
                snapshot ??= _lastSnapshot.Clone();
                var morph = snapshot.Morphs.Find(m => string.Equals(m.Name, name, StringComparison.Ordinal));
                if (morph == null) snapshot.Morphs.Add(new SnapshotMorph { Name = name, Value = value });
                else morph.Value = value;
                if (_host.Content.Catalog.IsCaptureFactor(name)) snapshot.Morphs.RemoveAll(entry => string.Equals(entry.Name, name, StringComparison.Ordinal));
            }
            if (snapshot == null) return;
            float now = Time.realtimeSinceStartup;
            // A change that follows another within the pause is part of a drag.
            _previewAllowed = held || now - _morphEditTime < DragPreviewPause;
            _morphEditTime = now;
            try
            {
                if (!TryReconcile(snapshot, _owner.ActiveRecipe, immediate: true, out string error, preserveLiveState: true))
                    throw new InvalidOperationException(error);
            }
            finally { _previewAllowed = false; }
        }

        // The character the hat's and hair's maps are read from during a drag: this one with the shape keys of the hat and
        // the hair at the values last built in full. Null (build in full) when the preview is off, nothing reacts, the
        // character is not the same one with other shape values, or those shape keys did not change.
        private ResolvedCharacter DragPreviewSource(ResolvedCharacter resolved)
        {
            if (!DragPreview || !(Application.isPlaying || DragPreviewInEditMode)) return null;
            var full = _fullShape;
            if (full == null || Current == null || !resolved.HairReacts && !resolved.HatFits) return null;
            if (full.BodyIndex != resolved.BodyIndex || full.HatDefinitionId != resolved.HatDefinitionId || full.HairReaction != resolved.HairReaction
                || full.HatFits != resolved.HatFits || !full.HatStyle.Equals(resolved.HatStyle) || full.Parts.Count != resolved.Parts.Count
                || full.CatalogHash != resolved.CatalogHash) return null;
            for (int i = 0; i < full.Parts.Count; i++) if (full.Parts[i].PartIndex != resolved.Parts[i].PartIndex) return null;
            var catalog = _host.Content.Catalog;
            var shapes = new HashSet<int>();
            foreach (var part in resolved.Parts)
                if (part.DefinitionId == resolved.HatDefinitionId || part.Category == (int)PartCategory.Hair)
                    foreach (var channel in catalog.Parts[part.PartIndex].StableChannels) shapes.Add(channel.MorphIndex);
            bool changed = false;
            foreach (int shape in shapes) changed |= resolved.MorphValue(shape) != full.MorphValue(shape);
            return changed ? resolved.WithShapesOf(full, shapes) : null;
        }

        // True when this change is a step of a hat style drag: the same character with only another hat style than the one
        // on show, less than DragPreviewPause after the previous hat style change (or while the creator's pad is held).
        // Every hat style change is timed here, whatever the answer.
        private bool HatStyleDragged(ResolvedCharacter resolved)
        {
            var shown = Current;
            if (shown == null || shown.HatStyle.Equals(resolved.HatStyle) || shown.BodyIndex != resolved.BodyIndex || shown.HatDefinitionId != resolved.HatDefinitionId
                || shown.HairReaction != resolved.HairReaction || shown.HatFits != resolved.HatFits || shown.CatalogHash != resolved.CatalogHash
                || shown.Parts.Count != resolved.Parts.Count) return false;
            for (int i = 0; i < shown.Parts.Count; i++) if (shown.Parts[i].PartIndex != resolved.Parts[i].PartIndex) return false;
            float now = Time.realtimeSinceStartup;
            bool dragged = HatStyleHeld || now - _hatStyleEditTime < DragPreviewPause;
            _hatStyleEditTime = now;
            return dragged && DragPreview && (Application.isPlaying || DragPreviewInEditMode);
        }

        // During a hat style drag the skin keeps the tuck it had under the hat as last built in full: a new tuck is a new
        // head, built and then looked over again for its eyelids (CharacterLook), which takes longer than the rest of the
        // step. The hat and the hair follow each step; the skin catches up when the drag settles. Null: tucked as built.
        private ResolvedCharacter TuckSourceFor(ResolvedCharacter resolved)
        {
            var full = _fullShape;
            if (!HatStyleTuckPreview || full == null || full.HatStyle.Equals(resolved.HatStyle) || full.BodyIndex != resolved.BodyIndex
                || full.HatDefinitionId != resolved.HatDefinitionId || !HatSkinTuck.AppliesTo(resolved, _host.Content.Catalog)) return null;
            var source = resolved.WithHatStyle(full.HatStyle);
            source.HatMapsFromTop = false;
            return source;
        }

        // A drag preview on show is built in full once the changes have stopped for DragPreviewPause (or at once).
        internal void SettleDragPreview(bool now = false)
        {
            if (HatStyleRuntime.Enabled) FlushHatStyle();
            if (!_previewShown || _released || _lastSnapshot == null) return;
            if (!now && (Time.realtimeSinceStartup - Math.Max(_morphEditTime, _hatStyleEditTime) < DragPreviewPause || IsBuilding || _waitingStep.Resolved != null)) return;
            _previewShown = false;
            // The newest hat style step, if it is still waiting to be built.
            var snapshot = _waitingStep.Snapshot ?? _lastSnapshot;
            if (!TryReconcile(snapshot, _owner.ActiveRecipe, immediate: true, out string error, preserveLiveState: true))
                Debug.LogError("[CharacterAssembly] the drag preview could not be built in full: " + error);
        }

        // True when the shape is a live expression shape (written at once, nothing rebuilt) or unknown.
        private bool ApplyLiveMorph(string name, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(nameof(value), "Morph weights must be finite");
            var catalog = _host.Content.Catalog;
            int morphIndex = BoundLiveMorph(catalog, name);
            if (morphIndex < 0)
                return true;
            if (morphIndex < catalog.Morphs.Count && catalog.Morphs[morphIndex].ChannelClass == (int)MorphChannelClass.LiveExpression)
            {
                RejectNegativeOnZeroFirstFrame(morphIndex, value);
                Bounds.IncludeLiveWeight(morphIndex, value);
                Morphs.SetValue(new MorphId(morphIndex), value);
                _directLiveMorphs.Add(morphIndex);
                WriteLiveWeight(morphIndex, value);
                Bounds.UpdateBounds(Rig.Root);
                RefreshLodBounds();
                return true;
            }
            return false;
        }

        private void RejectNegativeOnZeroFirstFrame(int morphIndex, float value)
        {
            if (value >= 0f) return;
            foreach (var group in RenderSet.Groups)
                foreach (var channel in group.Artifact.LiveChannels)
                    if (channel.MorphIndex == morphIndex && channel.FrameWeights[0] == 0f)
                        throw new ArgumentOutOfRangeException(nameof(value), channel.Name + ": negative weight on a zero-first-frame channel produces nonfinite Unity deformation");
        }

        internal void ApplyExpressionShapes(IReadOnlyDictionary<string, float> shapes)
        {
            var catalog = _host.Content.Catalog;
            var weights = new Dictionary<int, float>(shapes.Count);
            List<(string Name, float Value)> others = null;
            foreach (var (name, value) in shapes)
            {
                int morphIndex = BoundLiveMorph(catalog, name);
                int slot = LiveExpressionSlot(catalog, morphIndex);
                if (slot < 0)
                {
                    others ??= new List<(string Name, float Value)>();
                    others.Add((name, value));
                    continue;
                }
                RejectNegativeOnZeroFirstFrame(morphIndex, value);
                weights[slot] = value;
            }
            if (others != null) ApplyMorphs(others);
            if (weights.Count == 0) return;
            foreach (var live in _liveMorphs)
            {
                if (!weights.TryGetValue(live.expressionSlot, out float value)) continue;
                Bounds.IncludeLiveWeight(live.morphIndex, value);
                _directLiveMorphs.Remove(live.morphIndex);
            }
            _authoredExpression = _authoredExpression.With(weights);
            RunExpressionFrame(Time.time);
            Bounds.UpdateBounds(Rig.Root);
            RefreshLodBounds();
        }

        internal void ApplyStableMorphs(IReadOnlyList<(string name, float value)> values)
        {
            if (_lastSnapshot == null) throw new InvalidOperationException("The character has not been built.");
            var snapshot = _lastSnapshot.Clone();
            foreach (var (name, value) in values)
            {
                if (float.IsNaN(value) || float.IsInfinity(value))
                    throw new ArgumentOutOfRangeException(nameof(values), name + ": morph weights must be finite");
                var morph = snapshot.Morphs.Find(m => string.Equals(m.Name, name, StringComparison.Ordinal));
                if (morph == null) snapshot.Morphs.Add(new SnapshotMorph { Name = name, Value = value });
                else morph.Value = value;
            }
            if (!TryReconcile(snapshot, _owner.ActiveRecipe, immediate: true, out string error, preserveLiveState: true))
                throw new InvalidOperationException(error);
        }

        // The shape by its name, or a live shape of this character's meshes that differs only in case: the expression map
        // names the men's closed-mouth Sleepy shape EX_Sleepy_MClosed (the women's name), their meshes EX_Sleepy_MCLosed.
        private int BoundLiveMorph(CharacterCatalogSO catalog, string name)
        {
            int exact = catalog.FindMorphIndex(name);
            if (exact >= 0 && (catalog.Morphs[exact].ChannelClass != (int)MorphChannelClass.LiveExpression || _liveBindings.Exists(binding => binding.morphIndex == exact)))
                return exact;
            foreach (var binding in _liveBindings)
                if (string.Equals(catalog.Morphs[binding.morphIndex].Name, name, StringComparison.OrdinalIgnoreCase))
                    return binding.morphIndex;
            return exact;
        }

        private void WriteLiveWeight(int morphIndex, float value)
        {
            foreach (var binding in _liveBindings)
            {
                if (binding.morphIndex != morphIndex || binding.renderer == null)
                    continue;
                binding.renderer.SetBlendShapeWeight(binding.meshChannel, value);
            }
        }

        public void SetExpression(Vector2 point, float mouthOpen)
        {
            _directLiveMorphs.Clear();
            _authoredExpression = AuthoredExpression.None;
            ExpressionPoint = point;
            MouthOpen = mouthOpen;
            _lastPreviewTime = Time.time;
            RunExpressionFrame(_lastPreviewTime);
        }

        public void SetEyeState(SnapshotEyeState eyes)
        {
            if (Current == null)
                return;
            Current.Eyes = eyes;
            ApplyEyes(Current);
        }

        internal SkinDetailSettings SkinDetails => _lastSnapshot != null ? _lastSnapshot.SkinDetails : default;

        internal void SetSkinDetails(SkinDetailSettings details)
        {
            if (!details.Validate(out string error)) throw new ArgumentException(error, nameof(details));
            if (_lastSnapshot == null) throw new InvalidOperationException("Spawn a character before editing its skin details");
            var snapshot = CaptureCurrentSnapshot();
            snapshot.SkinDetails = details.Normalized();
            if (!TryReconcile(snapshot, _owner.ActiveRecipe, immediate: true, out error, preserveLiveState: true))
                throw new InvalidOperationException(error);
        }

        public void SetMagicaActive(bool active)
        {
            if (_lastSnapshot == null || _lastSnapshot.ClothingPhysicsEnabled == active) return;
            var snapshot = _lastSnapshot.Clone();
            snapshot.ClothingPhysicsEnabled = active;
            // Keep the live expression: sliders switch cloth off and on around a drag, and the last snapshot can hold
            // the expression from before the latest pick, which then came back.
            if (!TryReconcile(snapshot, _owner.ActiveRecipe, immediate: true, out string error, preserveLiveState: true)) throw new InvalidOperationException(error);
        }

        public void RunExpressionFrame(float now) => EvaluateExpressions(now, false);

        private void EvaluateExpressions(float now, bool preserveExternal)
        {
            ObserveFramePhase("expression-entry");
            if (_released || _suspended || RenderSet.IsEmpty)
                return;
            // The newest hat style step waiting for the one before (TryReconcile) is built once that one is done.
            if (_waitingStep.Resolved != null && !IsBuilding)
            {
                var step = _waitingStep;
                _waitingStep = default;
                StartStep(step.Resolved, step.Snapshot, out _);
            }
            SettleDragPreview();
            if (MissingLevels != 0) ScheduleMissingLevel();

            Vector2 point = ExpressionPoint;
            if (WanderActive && now - _lastPreviewTime > WanderPreviewSuppression)
                point = ExpressionWeights.Wander(now * WanderSpeed, ExpressionPoint, WanderRange, _noiseSeed);

            if (_authoredExpression.IsEmpty && _directLiveMorphs.Count == 0)
                ExpressionWeights.Compute(point, Mathf.Lerp(MouthOpen, 0f, MouthEngagement), _expressionWeights);
            else
            {
                ExpressionWeights.Compute(point, MouthOpen, _expressionWeights);
                _authoredExpression.Overlay(_expressionWeights);
                foreach (int morph in _directLiveMorphs)
                {
                    int slot = LiveExpressionSlot(_host.Content.Catalog, morph);
                    if (slot >= 0) _expressionWeights[slot] = 0f;
                }
                ExpressionBlendSpace.CloseMouths(_expressionWeights, MouthEngagement);
            }
            if (SuppressEmotions) Array.Clear(_expressionWeights, 0, _expressionWeights.Length);
            UpdateActiveLevels();

            for (int i = 0; i < _liveMorphs.Count; i++)
                if (!_directLiveMorphs.Contains(_liveMorphs[i].morphIndex))
                    Morphs.SetValue(new MorphId(_liveMorphs[i].morphIndex), _expressionWeights[_liveMorphs[i].expressionSlot] * 100f);
            int writtenLevels = DirectlyWrittenLevels();
            for (int level = -1; level < MaxLevels; level++)
            {
                if (level >= 0 && (writtenLevels & (1 << level)) == 0) continue;
                for (int i = _levelBindingStart[level + 1], end = _levelBindingStart[level + 2]; i < end; i++)
                {
                    var binding = _liveBindings[i];
                    int slot = binding.expressionSlot;
                    if (binding.renderer == null || slot < 0 || _directLiveMorphs.Contains(binding.morphIndex))
                        continue;
                    string name = _host.Content.Catalog.Morphs[binding.morphIndex].Name;
                    if (ExpressionExternalOwnership != null && ExpressionExternalOwnership(name)) continue;
                    float weight = _expressionWeights[slot] * 100f;
                    float observed = binding.renderer.GetBlendShapeWeight(binding.meshChannel);
                    if (preserveExternal && !Mathf.Approximately(observed, _expressionPublishedWeights[i])) continue;
                    if (!Mathf.Approximately(observed, weight))
                        binding.renderer.SetBlendShapeWeight(binding.meshChannel, weight);
                    _expressionPublishedWeights[i] = weight;
                }
            }
            if (Appearance.HasSkinExpressions && !UsesEvaluatedSkinExpressions()) UpdateSkinExpression(false);
        }

        private int DirectlyWrittenLevels() => AttachedCapture != null ? 1 : _activeLevels | 1;

        private bool UsesEvaluatedSkinExpressions()
        {
            if (CharacterRendererAnimation.HasCustomController(Rig)) return true;
            var groups = RenderSet.Groups;
            for (int index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                if (group.Plan.LevelIndex == 0 && group.Artifact.ProtectedByAnimation) return true;
            }
            return false;
        }

        private void UpdateSkinExpression(bool evaluateRenderers)
        {
            float Weight(int slot)
            {
                float value = 0f;
                if (evaluateRenderers)
                {
                    for (int side = slot; side <= slot + 8; side += 8)
                    {
                        int index = _evaluatedSkinBindings[side];
                        if (index < 0) continue;
                        var binding = _liveBindings[index];
                        if (binding.renderer != null) value += binding.renderer.GetBlendShapeWeight(binding.meshChannel) * 0.01f;
                    }
                    return value;
                }
                foreach (var morph in _liveMorphs)
                {
                    if (morph.expressionSlot != slot && morph.expressionSlot != slot + 8) continue;
                    value += Morphs.GetValue(new MorphId(morph.morphIndex)) * 0.01f;
                }
                return value;
            }
            float relaxed = Weight(2), happy = Weight(4), excited = Weight(7);
            float sad = Weight(0), anger = Weight(3), fear = Weight(5), surprised = Weight(6);
            Appearance.SetSkinExpression(new Vector3(0.45f * relaxed + happy + 0.9f * excited,
                0.9f * fear + surprised + 0.7f * excited + 0.5f * sad, 0.6f * sad + anger + 0.55f * fear));
        }

        private int LiveExpressionSlot(CharacterCatalogSO catalog, int morphIndex)
        {
            if (morphIndex < 0 || morphIndex >= catalog.Morphs.Count)
                return -1;
            var entry = catalog.Morphs[morphIndex];
            if (entry.ChannelClass != (int)MorphChannelClass.LiveExpression)
                return -1;
            return entry.ExpressionSlot;
        }

        public void RunLateFrame()
        {
            if (_released || _suspended)
                return;
            TickReactingCloth();
            RunFacialFrame(Time.time, Time.deltaTime);
            RendererAnimation.Apply(Rig, _activeLevels);
            if (Appearance.HasSkinExpressions && UsesEvaluatedSkinExpressions()) UpdateSkinExpression(true);
            if (Rig.Root != null)
                Bounds.UpdateBounds(Rig.Root);
            if (ColliderBindings.Count > 0 && ColliderBindings.NeedsUpdate(Morphs))
                ColliderBindings.Apply(Morphs);
            AttachedCapture?.SampleRecordingFrame();
        }

        internal void RunFacialFrame(float now, float deltaTime)
        {
            if (AttachedCapture == null || !AttachedCapture.PrepareFrame(now, deltaTime)) return;
            EvaluateExpressions(now, true);
            AttachedCapture.EvaluateIdleLook();
            AttachedCapture.PublishFrame(now);
        }

        public JobHandle ScheduleLateFrame()
        {
            if (_released || _suspended) return default(JobHandle);
            TickReactingCloth();
            RunFacialFrame(Time.time, Time.deltaTime);
            RendererAnimation.Apply(Rig, _activeLevels);
            if (Appearance.HasSkinExpressions && UsesEvaluatedSkinExpressions()) UpdateSkinExpression(true);
            if (ColliderBindings.Count > 0 && ColliderBindings.NeedsUpdate(Morphs)) ColliderBindings.Apply(Morphs);
            return Bounds.ScheduleBounds(Rig.Root);
        }

        public void PublishLateFrame()
        {
            if (!_released && !_suspended)
            {
                Bounds.PublishBounds();
                AttachedCapture?.SampleRecordingFrame();
            }
            ObserveFramePhase("late-bounds-return");
        }

        public void Suspend()
        {
            _suspended = true;
            _hatEditDepth = 0;
            Physics.SetSuspended(true);
            _host.FrameDriver.Unregister(this);
            RenderSet.SetActive(false);
            if (Rig.IsBound) Rig.ShellInstance.SetActive(false);
        }

        public void Resume()
        {
            _suspended = false;
            Physics.SetSuspended(false);
            _host.FrameDriver.Register(this);
            RenderSet.SetActive(true);
            if (Rig.IsBound) Rig.ShellInstance.SetActive(true);
        }

        public void Release()
        {
            if (_released)
                return;
            _released = true;
            AttachedCapture?.OnAssemblyReleased();
            _hatEditDepth = 0; _hatStyleDirty = _hatClothDirty = false;
            _hatKeys = null;
            _hatChain?.Dispose(); _hatChain = null;
            _host.UnregisterActor(RuntimeId);
            Generation++;
            _host.FrameDriver.Unregister(this);
            CancelLevelOperation();
            if (_activeOperation != null)
            {
                _activeOperation.Cancel();
                ReleaseStaging(_activeOperation);
                _activeOperation = null;
            }
            var physicsFence = Physics.Lease;
            Physics.Reset();
            _awaitingCloth.Clear();
            RendererAnimation.Clear();
            // Destroying the owner releases its assembly; its LODGroup is then already gone.
            if (_owner != null && _owner.TryGetComponent(out LODGroup lodGroup))
            {
                var lods = lodGroup.GetLODs();
                for (int index = 0; index < lods.Length; index++) lods[index].renderers = Array.Empty<Renderer>();
                lodGroup.SetLODs(lods);
                ForceLod(lodGroup, -1);
            }
            Selection.ClearAll();
            Bounds.Dispose();
            ColliderBindings.Clear();
            RenderSet.RendererReplaced -= OnRendererReplaced;
            RenderSet.Release(artifact => _host.Store.Release(artifact), Appearance);
            Geometry.Clear();
            Appearance.ReleaseAll();
            Morphs.Clear();
            if (Rig.IsBound && Rig.Root != null && Body != null)
            {
                GameObject shell = Rig.Root.gameObject;
                Rig.Dispose();
                _host.Pool.Return(shell, Body, physicsFence, Current.CatalogHash);
            }
            Body = null;
            Current = null;
        }

        internal void RefreshLodMembership()
        {
            if (Current == null) return;
            var layout = _host.Content.Catalog.LodLayout;
            PublishLodMembership(_owner.LodState.Prepare(_owner.GetComponent<LODGroup>(), layout, LevelCount));
        }

        private void PublishLodMembership(LOD[] levels)
        {
            for (int level = 0; level < levels.Length; level++)
            {
                // A level still being built shows the nearest built one, so its slot never draws nothing.
                int shown = NearestResidentLevel(level, levels.Length);
                levels[level].renderers = RenderSet.Groups.Where(group => CharacterDrawPlanner.RequiresEveryLevel(group.Plan) ? CharacterDrawPlanner.DrawsAtLevel(group.Plan, level) : group.Plan.LevelIndex == shown)
                    .Select(group => (Renderer)group.Renderer).ToArray();
                _slotLevel[level] = shown;
                _slotRenderers[level] = levels[level].renderers;
            }
            _owner.LodState.Publish(_owner, _host.Content.Catalog.LodLayout, levels);
            // SetLODs recalculates the group's size from its renderers' bounds. A renderer just built (a lower level
            // finished in the background, cloth attached) still has its source mesh's box, which can be kilometres in
            // the root bone's space; the size and reference point always come from the generator's own bounds.
            RefreshLodBounds();
            _lodGroup = _owner.GetComponent<LODGroup>();
            _lodThresholds = levels.Select(level => level.screenRelativeTransitionHeight).ToArray();
            ForceLod(_lodGroup, _forcedLod);
        }

        // Unity refuses to force a level on a disabled LODGroup and warns in the Console. The group is disabled while its
        // owner is inactive, and while the owner is being destroyed (Unity disables it before OnDestroy, which releases
        // this assembly). A disabled group draws nothing, so the call is only made on an enabled one.
        private static void ForceLod(LODGroup group, int level)
        {
            if (group.enabled && group.gameObject.activeInHierarchy) group.ForceLOD(level);
        }

        private readonly CharacterLodBounds.Cache _lodBoundsCache = new CharacterLodBounds.Cache();

        private void RefreshLodBounds()
        {
            if (!Rig.IsBound) return;
            var group = _owner.GetComponent<LODGroup>();
            if (group == null) return;
            var bounds = CharacterLodBounds.Compute(RenderSet, Rig, _actorRoot, _host.Content.Catalog, Bounds, _lodBoundsCache);
            group.localReferencePoint = bounds.center;
            group.size = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
        }

        private int NearestResidentLevel(int level, int count)
        {
            for (int distance = 0; distance < count; distance++)
            {
                if (level - distance >= 0 && (_residentLevels & (1 << (level - distance))) != 0) return level - distance;
                if (level + distance < count && (_residentLevels & (1 << (level + distance))) != 0) return level + distance;
            }
            return level;
        }

        // Updates the levels Unity drew last frame, and periodically their neighbours: LODGroup only switches or fades to
        // an adjacent level, so the level about to appear is at most a few frames stale. Unity stays the only selector; a
        // jump of more than one level (camera cut) shows one older frame. Offscreen characters keep their levels.
        private const int NeighbourRefreshFrames = 4;
        private static int _nextRefreshPhase;
        private readonly int _refreshPhase = System.Threading.Interlocked.Increment(ref _nextRefreshPhase) % NeighbourRefreshFrames;
        private void UpdateActiveLevels()
        {
            int slots = _lodThresholds.Length;
            if (!Application.isPlaying || _lodGroup == null || slots == 0)
            {
                _activeLevels = ~0;
                _visibleLevels = ~0;
                Bounds.ActiveLevels = ~0;
                VisibleLodSlots = ~0;
                return;
            }
            int visible = 0;
            for (int slot = 0; slot < slots; slot++)
                if (AnyVisible(_slotRenderers[slot])) visible |= 1 << slot;
            VisibleLodSlots = visible;
            if (visible != 0)
            {
                int visibleLevels = 0;
                for (int slot = 0; slot < slots; slot++)
                    if ((visible & (1 << slot)) != 0) visibleLevels |= 1 << _slotLevel[slot];
                _visibleLevels = visibleLevels;
                Physics.PauseUndrawnCloth();
            }
            int drawn = visible | (_forcedLod >= 0 ? 1 << Math.Min(_forcedLod, slots - 1) : 0);
            if (drawn == 0) return;
            // Refreshing neighbours every frame cost as much as drawing them (200-close main thread +1 ms).
            int near = (Time.frameCount + _refreshPhase) % NeighbourRefreshFrames == 0 ? drawn | drawn << 1 | drawn >> 1 : drawn;
            int active = 0;
            for (int slot = 0; slot < slots; slot++)
                if ((near & (1 << slot)) != 0) active |= 1 << _slotLevel[slot];
            _activeLevels = active;
            Bounds.ActiveLevels = active;
        }

        // Any renderer of a slot: animation or the caller can disable individual parts of the drawn level.
        private static bool AnyVisible(Renderer[] renderers)
        {
            if (renderers == null) return false;
            foreach (var renderer in renderers)
                if (renderer != null && renderer.isVisible) return true;
            return false;
        }

        private int SelectForegroundLevels(CharacterBuildRequest request)
        {
            int count = LevelCount;
            // Editor previews, thumbnails and exports need every level; there is no frame to build the rest in. Separate part
            // meshes rebuild only what changed, so building every level at once costs only the changed parts.
            if (!Application.isPlaying || _owner.SeparatePartMeshes) return (1 << count) - 1;
            var layout = _host.Content.Catalog.LodLayout;
            var group = _owner.GetComponent<LODGroup>();
            var existing = group != null ? group.GetLODs() : null;
            var thresholds = new float[count];
            for (int level = 0; level < count; level++)
                thresholds[level] = existing != null && existing.Length == count ? existing[level].screenRelativeTransitionHeight
                    : level == count - 1 ? 0 : layout.Levels[level].TransitionHeight;
            Bounds estimate = group != null && Current != null ? new Bounds(group.localReferencePoint, Vector3.one * group.size)
                : CharacterLodBounds.Estimate(request.Resolved, _host.Content.Catalog, request.Rig, _actorRoot.worldToLocalMatrix * request.Rig.Root.localToWorldMatrix);
            float size = Mathf.Max(estimate.size.x, Mathf.Max(estimate.size.y, estimate.size.z));
            int selected = 1 << CharacterLodSelection.MostDetailedSelected(thresholds, _owner.transform, estimate.center, size);
            return request.Resolved.FaceCapture != null ? selected | 1 : selected;
        }

        private int MissingLevels => ((1 << LevelCount) - 1) & ~_residentLevels;

        private void ScheduleMissingLevel(int wanted = ~0)
        {
            if (_released || _levelOperation != null || IsBuilding || Current == null) return;
            // While a shape or the hat style is dragged, each change would cancel the levels built for the one before:
            // they wait until the changes stop (RunExpressionFrame asks again).
            if (!HatStyleRuntime.Enabled && (HatStyleHeld || Time.realtimeSinceStartup - Math.Max(_morphEditTime, _hatStyleEditTime) < DragPreviewPause)) return;
            // One operation for every missing level: their geometry jobs run together and planning, content and binding
            // stages are paid once per character instead of once per level.
            int missing = MissingLevels & wanted;
            if (missing == 0) return;
            var request = new CharacterBuildRequest
            {
                ActorRoot = _actorRoot, Resolved = Current, Snapshot = _lastSnapshot, Body = Body, Rig = Rig, Morphs = Morphs,
                Appearance = Appearance, Selection = Selection, Physics = Physics, Generation = Generation, OwnsRig = false,
                Completed = CompleteLevelOperation, Composition = _lastComposition, FullPlan = _lastFullPlan, Bounds = Bounds, Levels = missing, AddsLevels = true
            };
            _levelOperation = _host.Service.BeginBuild(request);
            request.EditableHatStyle = HatStyleRuntime.Enabled && _owner.EditableHatStyle;
            request.SeparateParts = _owner.SeparatePartMeshes;
            _host.Scheduler.Enqueue(_levelOperation);
        }

        private void CompleteLevelOperation(CharacterBuildOperation operation)
        {
            _levelOperation = null;
            if (operation.Current == CharacterBuildOperation.Stage.Failed)
            {
                ReleaseStaging(operation);
                return;
            }
            bool addsAnimationTargets = operation.StagedGroups.Exists(group => group.Plan.LevelIndex == 0 && group.Plan.StandalonePartIndex >= 0);
            foreach (var group in operation.StagedGroups)
            {
                RenderSet.Add(group);
                Geometry.Hold(group);
                group.RendererRoot.SetActive(!_suspended);
            }
            operation.StagedGroups.Clear();
            operation.LeasedArtifacts.Clear();
            operation.ResourcesTransferred = true;
            operation.Current = CharacterBuildOperation.Stage.Ready;
            _residentLevels |= operation.Request.Levels;
            _activeLevels |= operation.Request.Levels;
            foreach (var morph in Morphs.Values) Bounds.IncludeLiveWeight(morph.Key, morph.Value);
            // Reconciles that kept the composition while these levels were built changed only pages and colours.
            if (operation.Request.Resolved != Current)
            {
                RebindAppearancePages(_lastFullPlan);
                ApplyColorsToBindings(Current);
            }
            RebuildLiveBindings();
            ApplyEyes(Current);
            RendererAnimation.Rebuild(RenderSet);
            RefreshLodMembership();
            if (addsAnimationTargets && CharacterRendererAnimation.HasCustomController(Rig))
                CharacterRendererAnimation.RebindAnimator(Rig.Animator);
            // The selection size stays as published: completing levels must not move this character's transitions.
            LetGoOfMaps(operation);
            ScheduleMissingLevel();
        }

        private void LetGoOfMaps(CharacterBuildOperation operation)
        {
            if (operation.Request.EditableHatStyle && Current.HairReacts && _owner.HatFitEnabled && HatFit.CanFit(_host.Content.Catalog, Current.HatDefinitionId))
            {
                var catalog = _host.Content.Catalog;
                HatPrep.Wait(Current);
                var basis = Current.CopyForStyle();
                basis.HatFits = true;
                HatFit.ShareHeld(Current, basis);
                HatHairReaction.ShareBasis(Current, basis);
                var levels = RenderSet.Groups.Where(g => g.Artifact.Exclusive).Select(g => g.Plan.LevelIndex).Distinct().ToArray();
                _hatChain = HatHairReaction.Chain.Prepare(_hatChain, basis, catalog, levels);
                HatSkinTuck.Prepare(basis, catalog, levels);
                HatFit.ShareHeld(basis, Current);
            }
            else
            {
                _hatChain?.Dispose(); _hatChain = null;
            }
            if (!operation.MapsAhead && !(HatStyleRuntime.Enabled && !_owner.EditableHatStyle)) return;
            bool all = MissingLevels == 0;
            HatPrep.LetGo(operation.Request.Resolved, operation.Request.Levels, all);
            if (all && Current != null && !ReferenceEquals(Current, operation.Request.Resolved)) HatPrep.LetGo(Current, 0, true);
            if (_host.BuildsQuiet) HatPrep.LetGoNow();
        }

        private void CancelLevelOperation()
        {
            if (_levelOperation == null) return;
            var operation = _levelOperation;
            _levelOperation = null;
            ReleaseStaging(operation);
        }

        /// <summary>Builds every missing visual level now (exports need the complete set).</summary>
        internal void CompleteLodLevels() => CompleteLodLevels(~0);

        // The remaining levels keep building in the background.
        private void CompleteLodLevels(int wanted)
        {
            if (_released || Current == null) return;
            if (HatStyleRuntime.Enabled) FlushHatStyle();
            while ((MissingLevels & wanted) != 0)
            {
                // An operation in flight for more levels would build them all synchronously; it restarts afterwards.
                if (_levelOperation != null && (_levelOperation.Request.Levels & ~wanted) != 0) CancelLevelOperation();
                ScheduleMissingLevel(wanted);
                var operation = _levelOperation;
                if (operation == null) return;
                _host.Scheduler.CompleteImmediately(operation);
                if (operation.Current == CharacterBuildOperation.Stage.Failed) throw new InvalidOperationException("Character LOD level build failed", operation.Failure);
            }
        }

        internal void ApplyLodLevelCount()
        {
            if (Current == null || _released) return;
            if (!TryReconcile(CaptureCurrentSnapshot(), _owner.ActiveRecipe, immediate: true, out string error, preserveLiveState: true))
                throw new InvalidOperationException(error);
        }

        internal IDisposable ForceLodForCapture(int level)
        {
            CompleteLodLevels(1 << Math.Min(level, LevelCount - 1));
            int previous = _forcedLod;
            _forcedLod = level;
            _owner.GetComponent<LODGroup>().ForceLOD(level);
            return new LodCapture(this, previous);
        }

        private sealed class LodCapture : IDisposable
        {
            private CharacterAssembly _assembly;
            private readonly int _previous;
            internal LodCapture(CharacterAssembly assembly, int previous) { _assembly = assembly; _previous = previous; }
            public void Dispose()
            {
                if (_assembly == null) return;
                _assembly._forcedLod = _previous;
                var group = _assembly._owner.GetComponent<LODGroup>();
                if (group != null) group.ForceLOD(_previous);
                _assembly = null;
            }
        }
    }
}
