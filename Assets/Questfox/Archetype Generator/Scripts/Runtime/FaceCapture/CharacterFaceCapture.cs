using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;

namespace QFS
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("Archetype Generator/Character Face Capture")]
    public sealed class CharacterFaceCapture : MonoBehaviour
    {
        private const float RegionHoldSeconds = .25f;
        private const int Count = FaceCaptureShapes.OutputCount;
        private static readonly bool[] SpeechOutputs = Enumerable.Range(0, FaceCaptureShapes.ArKitCount)
            .Select(output => (FaceCaptureShapes.RegionOf(output) & FaceRegion.JawMouth) != 0).ToArray();
        private static readonly int[] SpeechOutputIndices = Enumerable.Range(0, FaceCaptureShapes.ArKitCount).Where(output => SpeechOutputs[output]).ToArray();

        [Range(0f, 1f)] public float Weight = 1f;
        [Tooltip("The widest face capture may open the mouth. Lower it to calm very wide mouths without changing normal talking. 1 = off. Lip sync from Character Speech is not affected.")]
        [Range(.5f, 1f)] public float MouthOpeningLimit = 1f;
        public FaceCaptureConnection Connection;
        public FaceCapturePerformerProfile Profile;
        public FaceCaptureEmotionMode EmotionMode = FaceCaptureEmotionMode.Replace;
        public FaceCaptureHeadMode HeadMode = FaceCaptureHeadMode.Additive;
        [Range(0f, 1f)] public float HeadWeight = 1f;
        public bool OverrideNeckShare;
        [Range(0f, 1f)] public float NeckShare = .35f;
        public bool ApplyHeadPosition;
        public bool OverrideGazeLimits;
        [Range(1f, 60f)] public float EyeYaw = 24f;
        [Range(1f, 60f)] public float EyeUp = 14f;
        [Range(1f, 60f)] public float EyeDown = 20f;
        [Min(0f)] public float GazeGain = 1f;
        [SerializeField, FormerlySerializedAs("Visemes")] private FaceCaptureVisemeTable _visemes;
        [SerializeField, FormerlySerializedAs("ExcludedItems")] private List<string> _excludedItems = new List<string>();
        [SerializeField, FormerlySerializedAs("ExternallyDriven")] private List<string> _externallyDriven = new List<string>();

        private FaceCaptureFrameBuffer _apiBuffer;
        private FaceCaptureFrameBuffer _buffer;
        [NonSerialized] private bool _runtimeInitialized;
        private int _appliedVisemeRevision;
        private FaceCaptureFrame _frame;
        private FaceCaptureInputState _inputs;
        private FaceCaptureEvaluator _evaluation;
        private FaceCaptureEvaluationInputs _policy;
        private FaceCaptureFrame _playbackFrame;
        private FaceCaptureFrame _playbackLogical;
        private FaceCapturePerformancePolicy _playbackPolicy;
        private FaceCapturePlayback _playbackOwner;
        private float[] _lastWritten;
        private float[] _externalTime;
        private float[] _externalValue;
        private bool[] _owned;
        private FaceCaptureOwnership _ownership = FaceCaptureOwnership.Empty;
        private float[] _idleBlink;
        private float[] _previewValue;
        private bool[] _previewProvided;
        private List<SkinnedMeshRenderer> _knownRenderers;

        private GeneratorManager _manager;
        private CharacterAssembly _assembly;
        private FaceCaptureRecorder _recorder;
        private FaceCaptureBuild _build;
        private FaceCaptureBodyDefaults _defaults;
        private Animator _animator;
        private Transform _root, _head, _neck, _eyeLeft, _eyeRight;
        private Quaternion _eyeLeftRest, _eyeRightRest;
        private Quaternion _facingOffset = Quaternion.identity;
        private Vector3 _eyeForward = Vector3.forward, _eyeUp = Vector3.up;
        private float _nextSearch;
        private bool _eyesWritten;
        private FaceCaptureHeadPose _headPose;
        private bool _idleHeadProvided, _idleGazeProvided;
        private Quaternion _idleHead = Quaternion.identity;
        private float _idleNeckShare;
        private Vector2 _idleLeftEye, _idleRightEye;
        private CharacterLook _idleLook;
        private FaceRegion _driven;
        private readonly float[] _speechWeights = new float[FaceCaptureShapes.ArKitCount];
        private bool _speaking;
        private SpeechPose _speechPose;
        private ulong _speechAccents;

        internal FaceCaptureFrameBuffer Buffer => System.Threading.LazyInitializer.EnsureInitialized(ref _buffer, () => new FaceCaptureFrameBuffer());

        private FaceCaptureFrameBuffer ApiBuffer => System.Threading.LazyInitializer.EnsureInitialized(ref _apiBuffer, () => new FaceCaptureFrameBuffer());

        public FaceCaptureVisemeTable Visemes
        {
            get => _visemes;
            set
            {
                _visemes = value;
                ApplySettings();
            }
        }

        public IReadOnlyList<string> ExcludedItems => _excludedItems;

        public IReadOnlyList<string> ExternallyDriven => _externallyDriven;

        public void SetExcluded(string definitionId, bool excluded)
        {
            if (string.IsNullOrEmpty(definitionId)) throw new ArgumentException("An item definition id is required.", nameof(definitionId));
            _excludedItems.Remove(definitionId);
            if (excluded) _excludedItems.Add(definitionId);
            ApplySettings();
        }

        internal FaceCaptureReceiver Receiver => _subscription?.Receiver;

        private FaceCaptureSubscription _subscription;

        public bool IsCapturing => isActiveAndEnabled && _assembly != null && _assembly.FaceChannels != null && !_assembly.FaceChannels.IsEmpty;

        public FaceRegion DrivenRegions => isActiveAndEnabled ? _driven : 0;

        internal CharacterAssembly Assembly => _assembly;

        public FaceCaptureSourceStatus SourceStatus
        {
            get
            {
                var receiver = Receiver;
                if (Connection == null || receiver == null)
                    return new FaceCaptureSourceStatus(FaceCaptureSourceState.Disconnected,
                        Connection == null ? "No connection is assigned." : "Connects while the character is enabled in Play mode.", 0, double.PositiveInfinity, 0);
                Buffer.ReadSource(out long frames, out long lastReceipt);
                double seconds = frames == 0 ? double.PositiveInfinity
                    : Math.Max(0.0, (System.Diagnostics.Stopwatch.GetTimestamp() - lastReceipt) / (double)System.Diagnostics.Stopwatch.Frequency);
                var receiverState = receiver.State;
                var state = SourceStateOf(receiverState, seconds);
                string message = receiver.Status;
                if (state == FaceCaptureSourceState.Waiting && receiverState == FaceCaptureReceiverState.Streaming)
                    message = frames == 0 ? "The app is streaming, but no frames for this character's actor have arrived." : "Frames for this character stopped arriving.";
                return new FaceCaptureSourceStatus(state, message, frames, seconds, receiver.FramesRejected);
            }
        }

        private static FaceCaptureSourceState SourceStateOf(FaceCaptureReceiverState receiver, double secondsSinceFrame)
        {
            switch (receiver)
            {
                case FaceCaptureReceiverState.Failed: return FaceCaptureSourceState.Failed;
                case FaceCaptureReceiverState.Stopped: return FaceCaptureSourceState.Disconnected;
                case FaceCaptureReceiverState.Connecting: return FaceCaptureSourceState.Connecting;
                case FaceCaptureReceiverState.Waiting: return FaceCaptureSourceState.Waiting;
                default:
                    return secondsSinceFrame <= FaceCaptureInputState.MaxLiveAgeSeconds ? FaceCaptureSourceState.Receiving : FaceCaptureSourceState.Waiting;
            }
        }

        public bool IsRecording => _recorder != null;

        public bool CanStartRecording => _recorder == null && IsCapturing && Application.IsPlaying(gameObject);

        public bool CanFinishRecording => _recorder != null && _recorder.Recording.HasLogicalData;

        internal CharacterSpeech Speech { get; set; }

        public void StartRecording(bool includeHead = true)
        {
            if (!Application.IsPlaying(gameObject) || !IsCapturing)
                throw new InvalidOperationException("Enter Play mode, enable capture and wait for its bindings before recording.");
            if (_recorder != null) throw new InvalidOperationException("This character is already recording.");
            _recorder = gameObject.AddComponent<FaceCaptureRecorder>();
            _recorder.hideFlags = HideFlags.HideInInspector | HideFlags.DontSave;
            _recorder.Begin(this, includeHead);
        }

        internal FaceCaptureRecording StopRecording()
        {
            if (_recorder == null) throw new InvalidOperationException("This character is not recording.");
            var recording = _recorder.Recording;
            if (Application.isPlaying) Destroy(_recorder);
            else DestroyImmediate(_recorder);
            _recorder = null;
            return recording;
        }

        public FaceCapturePerformance FinishRecording()
        {
            if (_recorder == null) throw new InvalidOperationException("This character is not recording.");
            if (!CanFinishRecording)
                throw new InvalidOperationException("No playable input has been recorded. Provide a pose, wait for a frame, or call CancelRecording.");
            var policy = PerformancePolicy();
            return FaceCapturePerformance.FromRecording(StopRecording(), name, policy);
        }

        public void CancelRecording()
        {
            if (_recorder != null) StopRecording();
        }

        internal FaceCapturePerformancePolicy PerformancePolicy()
        {
            if (_playbackPolicy != null) return _playbackPolicy.Copy();
            var defaults = FaceCaptureBodyDefaults.For(_assembly != null && _assembly.Current != null ? _assembly.Current.BodyDefinitionId : null);
            return new FaceCapturePerformancePolicy
            {
                EmotionMode = (int)EmotionMode,
                HeadMode = (int)HeadMode,
                Weight = Weight,
                HeadWeight = HeadWeight,
                ApplyHeadPosition = ApplyHeadPosition,
                OverrideNeckShare = OverrideNeckShare,
                NeckShare = OverrideNeckShare ? NeckShare : defaults.NeckShare,
                OverrideGazeLimits = OverrideGazeLimits,
                EyeYaw = OverrideGazeLimits ? EyeYaw : defaults.EyeYaw,
                EyeUp = OverrideGazeLimits ? EyeUp : defaults.EyeUp,
                EyeDown = OverrideGazeLimits ? EyeDown : defaults.EyeDown,
                GazeGain = GazeGain,
                Smoothing = Profile != null ? Profile.Smoothing : 0f,
                Visemes = _visemes != null ? _visemes.Copy() : defaults.VisemeWeights()
            };
        }

        internal FaceCapturePerformancePolicy PlaybackPolicy => _playbackPolicy;
        private float CaptureWeight => _playbackPolicy?.Weight ?? Weight;
        private FaceCaptureHeadMode EffectiveHeadMode => _playbackPolicy == null ? HeadMode : (FaceCaptureHeadMode)_playbackPolicy.HeadMode;
        private FaceCaptureEmotionMode EffectiveEmotionMode => _playbackPolicy == null ? EmotionMode : (FaceCaptureEmotionMode)_playbackPolicy.EmotionMode;
        internal bool ReplacesEmotions => CaptureWeight > 0f && EffectiveEmotionMode == FaceCaptureEmotionMode.Replace;

        internal void CopyLogicalFrame(FaceCaptureFrame into)
        {
            into.Clear();
            into.MergeFrom(_evaluation.Logical);
            _inputs.RestorePlaybackLogical(into, _playbackLogical);
        }

        internal void SetPlaybackFrame(FaceCapturePlayback owner, FaceCaptureFrame frame, FaceCapturePerformancePolicy policy, FaceCaptureFrame logical)
        {
            if (_playbackOwner != null && !ReferenceEquals(_playbackOwner, owner))
                throw new InvalidOperationException("A character can have only one active face performance.");
            EnsureRuntime();
            bool policyChanged = !ReferenceEquals(_playbackPolicy, policy);
            _playbackOwner = owner;
            _playbackPolicy = policy;
            _playbackFrame.Clear();
            _playbackFrame.MergeFrom(frame);
            _playbackLogical.Clear();
            _playbackLogical.MergeFrom(logical);
            if (policyChanged) UpdateBuild(CreateBuild());
        }

        internal void ClearPlayback(FaceCapturePlayback owner)
        {
            if (!ReferenceEquals(_playbackOwner, owner)) return;
            _playbackFrame.Clear();
            _playbackLogical.Clear();
            _playbackPolicy = null;
            _playbackOwner = null;
            UpdateBuild(CreateBuild());
        }

        internal void SampleRecordingFrame() => _recorder?.SampleFinalPublication();

        public IReadOnlyList<SkinnedMeshRenderer> FaceRenderers => _assembly == null || _assembly.FaceChannels == null
            ? Array.Empty<SkinnedMeshRenderer>() : _assembly.FaceChannels.Renderers;

        public event Action FaceRenderersChanged;

        internal event Action<FaceCaptureRawFrame> RawFrameTaken;

        private void ObserveLiveFrame(FaceCaptureFrame frame) => RawFrameTaken?.Invoke(new FaceCaptureRawFrame(frame));

        private void EnsureRuntime()
        {
            if (_runtimeInitialized) return;
            _frame = new FaceCaptureFrame();
            _inputs = new FaceCaptureInputState();
            _policy = new FaceCaptureEvaluationInputs();
            _evaluation = new FaceCaptureEvaluator(_policy);
            _playbackFrame = new FaceCaptureFrame();
            _playbackLogical = new FaceCaptureFrame();
            _lastWritten = Filled(float.NaN);
            _externalTime = Filled(float.NegativeInfinity);
            _externalValue = new float[Count];
            _owned = new bool[Count];
            _idleBlink = new float[2];
            _previewValue = new float[Count];
            _previewProvided = new bool[Count];
            _knownRenderers = new List<SkinnedMeshRenderer>();
            _runtimeInitialized = true;
        }

        private static float[] Filled(float value)
        {
            var values = new float[Count];
            for (int index = 0; index < values.Length; index++) values[index] = value;
            return values;
        }

        public bool Provides(FaceCaptureShape shape) => _assembly != null && _assembly.FaceChannels != null && _assembly.FaceChannels.Provides((int)shape);

        public bool Provides(FaceCaptureViseme viseme) => _assembly != null && _assembly.FaceChannels != null && _assembly.FaceChannels.Provides(FaceCaptureShapes.VisemeOutput(viseme));

        public float GetWeight(FaceCaptureShape shape) => Provides(shape) ? _assembly.FaceChannels.ReadBack((int)shape) * .01f : 0f;

        public bool IsExternallyDriven(FaceCaptureShape shape) => OwnsExternalOutput((int)shape);

        public bool IsExternallyDriven(string shapeName)
        {
            string name = FaceCaptureOwnership.CanonicalName(shapeName);
            foreach (string existing in _externallyDriven)
                if (FaceCaptureOwnership.CanonicalName(existing) == name) return true;
            return false;
        }

        public void SetExternallyDriven(FaceCaptureShape shape, bool driven)
            => SetExternallyDriven(FaceCaptureShapes.NameOf((int)shape), driven);

        public void SetExternallyDriven(string shapeName, bool driven)
        {
            string name = FaceCaptureOwnership.CanonicalName(shapeName);
            for (int index = _externallyDriven.Count - 1; index >= 0; index--)
                if (FaceCaptureOwnership.CanonicalName(_externallyDriven[index]) == name) _externallyDriven.RemoveAt(index);
            if (driven) _externallyDriven.Add(name);
            System.Threading.Volatile.Write(ref _ownership, FaceCaptureOwnership.FromNames(_externallyDriven));
        }

        public void Publish(FaceCaptureFrame frame) => ApiBuffer.Publish(frame);

        public void ClearSource() => System.Threading.Volatile.Read(ref _apiBuffer)?.RequestRelease();

        public void Release(FaceCaptureShape shape) => ApiBuffer.Release((int)shape);

        public void Release(FaceCaptureViseme viseme) => ApiBuffer.Release(FaceCaptureShapes.VisemeOutput(viseme));

        public void Release(FaceCapturePoses poses) => ApiBuffer.Release(poses);

        public void Release(FaceCaptureFrame channels) => ApiBuffer.Release(channels);

        internal void ApplySettings()
        {
            if (Profile != null) Profile.Validate();
            System.Threading.Volatile.Write(ref _ownership, FaceCaptureOwnership.FromNames(_externallyDriven));
            if (!isActiveAndEnabled)
            {
                UpdateSubscription();
                return;
            }
            EnsureRuntime();
            UpdateBuild(CreateBuild());
            UpdateSubscription();
        }

        private void UpdateBuild(FaceCaptureBuild build)
        {
            if (_build == null || build.Signature != _build.Signature)
            {
                _build = build;
                CommitBuild(immediate: true);
            }
        }

        private void UpdateSubscription()
        {
            bool wanted = Connection != null && isActiveAndEnabled && Application.IsPlaying(gameObject);
            if (_subscription != null && (!wanted || Receiver.State == FaceCaptureReceiverState.Stopped
                || Receiver.Key != Connection.Key || Receiver.RequestedFps != Connection.RequestedFps || _subscription.Actor != (Connection.Actor ?? string.Empty)))
            {
                _subscription.Dispose();
                _subscription = null;
            }
            if (_subscription != null && (_subscription.SettingsRevision != Connection.PlaybackRevision
                || !_subscription.Conventions.Equals(Connection.Conventions)) && !_subscription.TryRefresh(Connection))
            {
                _subscription.Dispose();
                _subscription = null;
            }
            if (_subscription != null || !wanted) return;
            _subscription = FaceCaptureConnections.Subscribe(Connection, Buffer);
        }

        internal FaceCaptureBuild CreateBuild()
        {
            if (_playbackPolicy != null) return new FaceCaptureBuild(_playbackPolicy.Visemes, _excludedItems);
            if (_visemes == null) return new FaceCaptureBuild(null, _excludedItems);
            _visemes.Validate();
            _appliedVisemeRevision = _visemes.Revision;
            return new FaceCaptureBuild(_visemes.Weights, _excludedItems);
        }

        private void CommitBuild(bool immediate)
        {
            if (_assembly == null || _manager == null || !_manager.isActiveAndEnabled) return;
            _assembly.SetFaceCapture(_build, immediate);
            if (immediate) _assembly.CompleteLodLevels();
        }

        internal void Attach(GeneratorManager manager)
        {
            if (manager == null || manager.Assembly == null) return;
            if (_assembly == manager.Assembly) return;
            if (manager.Assembly.AttachedCapture != null && manager.Assembly.AttachedCapture != this)
                throw new InvalidOperationException("A character can have only one active Character Face Capture.");
            Detach(restorePose: true);
            _manager = manager;
            _assembly = manager.Assembly;
            _assembly.AttachedCapture = this;
            _assembly.CaptureExternalOwnership = OwnsExternalOutput;
            _assembly.ExpressionExternalOwnership = OwnsExternalExpression;
            _assembly.GeometryPublished += OnGeometryPublished;
            if (_build == null) ApplySettings();
            else CommitBuild(immediate: true);
        }

        internal void SetIdleBlink(float left, float right)
        {
            _idleBlink[0] = Mathf.Clamp01(left);
            _idleBlink[1] = Mathf.Clamp01(right);
        }

        internal void SetIdleGaze(Vector2 left, Vector2 right)
        {
            _idleLeftEye = left;
            _idleRightEye = right;
            _idleGazeProvided = true;
        }

        internal void SetIdleHead(Quaternion worldRotation, float neckShare)
        {
            _idleHead = worldRotation;
            _idleNeckShare = neckShare;
            _idleHeadProvided = true;
        }

        private void OnEnable()
        {
            EnsureRuntime();
            _inputs.LiveFrameConsumed += ObserveLiveFrame;
            ApplySettings();
            _nextSearch = 0f;
            Bind();
        }

        private void OnDisable()
        {
            _inputs.LiveFrameConsumed -= ObserveLiveFrame;
            UpdateSubscription();
            Detach(restorePose: true);
        }

        private void OnDestroy() => CancelRecording();

        private void OnValidate()
        {
            if (Application.isPlaying && isActiveAndEnabled) ApplySettings();
        }

        internal void EvaluateFrame(float now, float deltaTime) => Tick(now, deltaTime);

        internal void EvaluateIdleLook()
        {
            _idleHeadProvided = _idleGazeProvided = false;
            _idleBlink[0] = _idleBlink[1] = 0f;
            var look = _manager.GetComponentInParent<CharacterLook>();
            if (look == null) look = _manager.GetComponentInChildren<CharacterLook>();
            _idleLook = look != null && look.isActiveAndEnabled ? look : null;
            if (_idleLook == null) return;
            _idleLook.SetSpeechPose(_speechPose);
            _idleLook.EvaluateCapturedFrame();
        }

        private bool OwnsExternalOutput(int output) => System.Threading.Volatile.Read(ref _ownership).OwnsOutput(output);
        internal bool OwnsExternalExpression(string name) => System.Threading.Volatile.Read(ref _ownership).OwnsExpression(name);

        internal bool CanPreview => _assembly != null && _assembly.FaceChannels != null && !_assembly.FaceChannels.IsEmpty;

        internal void PreviewSet(int output, float weight)
        {
            FaceCaptureFrame.Validate(output, weight);
            _previewValue[output] = weight;
            _previewProvided[output] = true;
        }

        internal void PreviewRelease() => Array.Clear(_previewProvided, 0, _previewProvided.Length);

        internal void EvaluatePreview()
        {
            if (Application.isPlaying) return;
            if (!Bind()) return;
            Tick(Mathf.Max(Time.unscaledTime, .0001f), 1f / 60f);
        }

        private void Detach(bool restorePose)
        {
            if (!Application.isPlaying && _idleLook != null) _idleLook.ReleaseSpeechPreview();
            if (_assembly != null)
            {
                _assembly.GeometryPublished -= OnGeometryPublished;
                if (ReferenceEquals(_assembly.AttachedCapture, this)) _assembly.AttachedCapture = null;
                _assembly.CaptureExternalOwnership = null;
                _assembly.ExpressionExternalOwnership = null;
                _assembly.SuppressEmotions = false;
                _assembly.MouthEngagement = 0f;
                if (restorePose && !_assembly.IsReleased)
                {
                    RestorePose();
                    ClearOwnWeights();
                }
                // Not while the scene closes: a rebuild then makes new objects the scene can no longer clean up.
                if (!_assembly.IsReleased && _manager != null && _manager.isActiveAndEnabled
                    && _manager.gameObject.scene.isLoaded)
                {
                    _assembly.SetFaceCapture(null, immediate: true);
                    _assembly.CompleteLodLevels();
                }
            }
            _assembly = null;
            _manager = null;
            _idleLook = null;
            _animator = null;
            _driven = 0;
            _knownRenderers.Clear();
            for (int output = 0; output < Count; output++)
            {
                _owned[output] = false;
                _lastWritten[output] = float.NaN;
                _externalTime[output] = float.NegativeInfinity;
                _externalValue[output] = 0f;
            }
        }

        // A character that is switched off keeps its face as it is. Take off what capture wrote, or it would pass for
        // another animation's face when the character comes back, and capture and speech would leave it alone for good.
        private void ClearOwnWeights()
        {
            var channels = _assembly.FaceChannels;
            if (channels == null || channels.Renderers.Any(renderer => renderer == null)) return;
            for (int output = 0; output < Count; output++)
                if (_owned[output] && channels.ReadBack(output) == _lastWritten[output]) Write(output, 0f);
            channels.PublishCaptureCorrections(null);
            channels.PublishInteractions();
        }

        internal void OnAssemblyReleased() => Detach(restorePose: false);

        private void OnGeometryPublished()
        {
            _animator = null;
            if (_assembly == null || _assembly.FaceChannels == null || !UpdateKnownRenderers()) return;
            for (int output = 0; output < Count; output++) _lastWritten[output] = _assembly.FaceChannels.Weight(output);
            FaceRenderersChanged?.Invoke();
        }

        private bool UpdateKnownRenderers()
        {
            var renderers = _assembly.FaceChannels.Renderers;
            bool changed = renderers.Count != _knownRenderers.Count;
            for (int index = 0; !changed && index < renderers.Count; index++) changed = renderers[index] != _knownRenderers[index];
            if (!changed) return false;
            _knownRenderers.Clear();
            _knownRenderers.AddRange(renderers);
            return true;
        }

        private bool Bind()
        {
            if (_assembly == null)
            {
                if (Time.unscaledTime < _nextSearch) return false;
                _nextSearch = Time.unscaledTime + .5f;
                var manager = GetComponent<GeneratorManager>();
                if (manager == null) manager = GetComponentInParent<GeneratorManager>();
                if (manager == null) manager = GetComponentInChildren<GeneratorManager>(true);
                Attach(manager);
                if (_assembly == null) return false;
            }
            var rig = _assembly.Rig;
            if (!rig.IsBound || _assembly.Current == null || _assembly.FaceChannels == null || _assembly.FaceChannels.IsEmpty) return false;
            if (rig.Animator != _animator) BindRig(rig.Animator);
            return _head != null;
        }

        private void BindRig(Animator animator)
        {
            RestorePose();
            _animator = animator;
            _head = _neck = _eyeLeft = _eyeRight = null;
            _headPose = null;
            _eyesWritten = false;
            if (animator == null || !animator.isHuman) return;
            _root = animator.transform;
            _head = animator.GetBoneTransform(HumanBodyBones.Head);
            _neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            _eyeLeft = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            _eyeRight = animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (_head == null) return;
            if (_eyeLeft == null) _eyeLeft = _head.Find("LeftEye");
            if (_eyeRight == null) _eyeRight = _head.Find("RightEye");
            _eyeLeftRest = RestRotation(animator, _eyeLeft);
            _eyeRightRest = RestRotation(animator, _eyeRight);
            _headPose = new FaceCaptureHeadPose(_head, _neck, RestRotation(animator, _head), RestRotation(animator, _neck));
            Vector3 body = CharacterLook.BodyForward(animator);
            if (body.sqrMagnitude < 1e-4f) { body = _root.forward; body.y = 0f; }
            if (body.sqrMagnitude < 1e-4f) body = Vector3.forward;
            _facingOffset = Quaternion.Inverse(_root.rotation) * Quaternion.LookRotation(body.normalized, Vector3.up);
            if (!CharacterLook.TPoseHead(animator, out _eyeForward, out _eyeUp))
            {
                Quaternion facing = _root.rotation * _facingOffset;
                _eyeForward = Quaternion.Inverse(_head.rotation) * (facing * Vector3.forward);
                _eyeUp = Quaternion.Inverse(_head.rotation) * (facing * Vector3.up);
            }
            _defaults = FaceCaptureBodyDefaults.For(_assembly.Current.BodyDefinitionId);
            if (UpdateKnownRenderers()) FaceRenderersChanged?.Invoke();
        }

        private static Quaternion RestRotation(Animator animator, Transform bone)
        {
            if (bone == null) return Quaternion.identity;
            var avatar = animator.avatar;
            if (avatar != null && avatar.isHuman)
                foreach (var entry in avatar.humanDescription.skeleton)
                    if (entry.name == bone.name) return entry.rotation;
            return bone.localRotation;
        }

        internal void Tick(float now, float deltaTime)
        {
            if (!PrepareFrame(now, deltaTime)) return;
            PublishFrame(now);
        }

        internal bool PrepareFrame(float now, float deltaTime)
        {
            if (!Bind()) { _driven = 0; return false; }
            if (_playbackPolicy == null && _visemes != null && _visemes.Revision != _appliedVisemeRevision) UpdateBuild(CreateBuild());
            UpdateSubscription();
            _inputs.Consume(ApiBuffer, Buffer);
            _inputs.Select(_frame, _playbackFrame);
            for (int output = 0; output < Count; output++)
                if (_previewProvided[output]) _frame.Set(output, _previewValue[output]);
            ConfigurePolicy();
            // A performance stores the already limited mouth, so its playback is not limited again.
            _evaluation.Evaluate(_frame, Profile, deltaTime, _playbackPolicy != null ? 0f : null, _playbackPolicy != null ? 1f : MouthOpeningLimit);
            _headPose?.Restore();
            CollectExternal(now);
            UpdateRegions(now);
            bool mouthDriven = (_driven & FaceRegion.JawMouth) != 0;
            _speaking = false;
            _speechAccents = 0;
            _speechPose = Speech != null ? Speech.SamplePose() : new SpeechPose();
            // The male lid already sits low on faces with Sleepy or narrow eyes.
            // Relax only the speech offset. Keep the saved face, gaze and full blink.
            if (_speechPose.Active && MaleSpeech) _speechPose.Lids *= .38f;
            float speech = Speech != null ? InjectSpeech(mouthDriven, deltaTime) : 0f;
            _assembly.SuppressEmotions = ReplacesEmotions;
            bool combines = (CaptureWeight > 0f || speech > 0f) && EffectiveEmotionMode == FaceCaptureEmotionMode.Combine;
            _assembly.MouthEngagement = !combines ? 0f : mouthDriven ? 1f : speech;
            return true;
        }

        private bool MaleSpeech => _assembly.Current?.BodyDefinitionId == "male";

        private float InjectSpeech(bool mouthDriven, float deltaTime)
        {
            float engagement = Speech.SampleMouth(mouthDriven, deltaTime, _speechWeights);
            float curious = MaleSpeech ? _speechPose.Curious : 0f;
            if ((_speechPose.Brow > 0f || curious > 0f) && !ReplacesEmotions && (_driven & FaceRegion.Brows) == 0)
            {
                float brow = _speechPose.Brow;
                SetAccent(FaceCaptureShape.BrowInnerUp, (MaleSpeech ? .63f : .37f) * brow);
                SetAccent(FaceCaptureShape.BrowOuterUpLeft, Mathf.Max((MaleSpeech ? .66f : .40f) * brow, .75f * curious));
                SetAccent(FaceCaptureShape.BrowOuterUpRight, (MaleSpeech ? .96f : .63f) * brow);
            }
            if (_speechPose.Body != null && !ReplacesEmotions) AddMoodBrows();
            _speaking = engagement > 0f;
            if (!_speaking) return 0f;
            if (_speechPose.Active && !ReplacesEmotions) AddSpeechLift();
            if (_speechPose.Body != null && !ReplacesEmotions) AddMoodMouth();
            foreach (int output in SpeechOutputIndices)
            {
                _evaluation.Weights[output] = _speechWeights[output];
                _evaluation.Provided[output] = true;
                _evaluation.Logical.Set(output, _speechWeights[output]);
            }
            _driven |= FaceRegion.JawMouth;
            return engagement;
        }

        private void AddMoodBrows()
        {
            if ((_driven & FaceRegion.Brows) != 0) return;
            var mood = _speechPose.Mood;
            float brow = _speechPose.Brow;
            SetAccent(FaceCaptureShape.BrowInnerUp, Mathf.Max(.37f * brow, .80f * mood.Inner + .2f * brow));
            SetAccent(FaceCaptureShape.BrowOuterUpLeft, Mathf.Max(.40f * brow, .70f * mood.Outer + .2f * brow));
            SetAccent(FaceCaptureShape.BrowOuterUpRight, Mathf.Max(.63f * brow, .70f * mood.Outer + .3f * brow));
            SetAccent(FaceCaptureShape.BrowDownLeft, .55f * mood.Down * (1f - .6f * brow));
            SetAccent(FaceCaptureShape.BrowDownRight, .55f * mood.Down * (1f - .6f * brow));
        }

        // The corners of the mouth keep the feeling while the lips speak; a rounded vowel takes them in.
        private void AddMoodMouth()
        {
            var mood = _speechPose.Mood;
            float round = Mathf.Clamp01(_speechWeights[(int)FaceCaptureShape.MouthPucker] + _speechWeights[(int)FaceCaptureShape.MouthFunnel]);
            float smile = .8f * mood.Smile * (1f - .8f * round) * (1f - .5f * _speechPose.Smile), frown = .5f * mood.Frown * (1f - round);
            _speechWeights[(int)FaceCaptureShape.MouthSmileLeft] += smile;
            _speechWeights[(int)FaceCaptureShape.MouthSmileRight] += smile;
            _speechWeights[(int)FaceCaptureShape.MouthFrownLeft] += frown;
            _speechWeights[(int)FaceCaptureShape.MouthFrownRight] += frown;
            if ((_driven & FaceRegion.EyeArea) != 0) return;
            float wide = mood.Wide * (1f - _speechPose.Blink) * (1f - Mathf.Clamp01(_speechPose.Lids));
            SetAccent(FaceCaptureShape.EyeWideLeft, wide);
            SetAccent(FaceCaptureShape.EyeWideRight, wide);
            float squint = .7f * mood.Squint * (1f - _speechPose.Blink), cheek = .45f * mood.Smile;
            SetAccent(FaceCaptureShape.EyeSquintLeft, Mathf.Max(_speechWeights[(int)FaceCaptureShape.EyeSquintLeft], squint));
            SetAccent(FaceCaptureShape.EyeSquintRight, Mathf.Max(_speechWeights[(int)FaceCaptureShape.EyeSquintRight], squint));
            SetAccent(FaceCaptureShape.CheekSquintLeft, Mathf.Max(_speechWeights[(int)FaceCaptureShape.CheekSquintLeft], cheek));
            SetAccent(FaceCaptureShape.CheekSquintRight, Mathf.Max(_speechWeights[(int)FaceCaptureShape.CheekSquintRight], cheek));
        }

        private void AddSpeechLift()
        {
            // Leave closed lips and the F/V contact alone. Keep rounded vowels rounded.
            float opening = Mathf.InverseLerp(.10f, .40f, _speechWeights[(int)FaceCaptureShape.JawOpen]);
            float round = Mathf.Clamp01(_speechWeights[(int)FaceCaptureShape.MouthPucker]
                + _speechWeights[(int)FaceCaptureShape.MouthFunnel]);
            float lift = opening * (1f - round) * _speechPose.Articulation;
            _speechWeights[(int)FaceCaptureShape.MouthUpperUpLeft] += .48f * lift;
            _speechWeights[(int)FaceCaptureShape.MouthUpperUpRight] += .48f * lift;
            if (MaleSpeech) AddMaleSpeechCorners(round);
            if ((_driven & FaceRegion.Nose) == 0)
            {
                SetAccent(FaceCaptureShape.NoseSneerLeft, .16f * lift);
                SetAccent(FaceCaptureShape.NoseSneerRight, .16f * lift);
            }
            if ((_driven & FaceRegion.EyeArea) == 0)
            {
                float cheek = .32f * lift + .48f * _speechPose.Smile;
                float squint = .28f * _speechPose.Smile * (1f - _speechPose.Blink);
                // Both sculpts raise the lower lid in addition to the smile itself.
                if (MaleSpeech) { cheek *= .42f; squint *= .35f; }
                SetAccent(FaceCaptureShape.CheekSquintLeft, cheek);
                SetAccent(FaceCaptureShape.CheekSquintRight, cheek);
                SetAccent(FaceCaptureShape.EyeSquintLeft, squint);
                SetAccent(FaceCaptureShape.EyeSquintRight, squint);
            }
        }

        private void AddMaleSpeechCorners(float round)
        {
            // Keep the lip seal and the F/V tuck. Let a rounded vowel interrupt
            // the smile, then spread the corners again as the vowel releases.
            float opening = _speechWeights[(int)FaceCaptureShape.JawOpen] - _speechWeights[(int)FaceCaptureShape.MouthClose];
            float free = Mathf.InverseLerp(.30f, 0f, _speechWeights[(int)FaceCaptureShape.MouthRollLower]);
            float moving = Mathf.InverseLerp(.04f, .16f, opening) * free;
            float smile = _speechPose.Smile * moving * (1f - round);
            float lip = moving * _speechPose.Articulation;
            Add(FaceCaptureShape.MouthSmileLeft, FaceCaptureShape.MouthSmileRight, .39f * smile);
            Add(FaceCaptureShape.MouthStretchLeft, FaceCaptureShape.MouthStretchRight, .39f * smile);
            Add(FaceCaptureShape.MouthUpperUpLeft, FaceCaptureShape.MouthUpperUpRight, .18f * lip * (1f - round) + .08f * smile);
            // Lift the centre as well as the sides so the top teeth show when speaking.
            int shrug = (int)FaceCaptureShape.MouthShrugUpper;
            _speechWeights[shrug] = Mathf.Min(1f, _speechWeights[shrug] + 1.20f * lip + .17f * smile);

            void Add(FaceCaptureShape left, FaceCaptureShape right, float weight)
            {
                _speechWeights[(int)left] = Mathf.Min(1f, _speechWeights[(int)left] + weight);
                _speechWeights[(int)right] = Mathf.Min(1f, _speechWeights[(int)right] + weight);
            }
        }

        private void SetAccent(FaceCaptureShape shape, float value)
        {
            if (value <= 0f) return;
            int output = (int)shape;
            _speechAccents |= 1UL << output;
            _speechWeights[output] = value;
            _evaluation.Provided[output] = true;
            _evaluation.Logical.Set(output, _speechWeights[output]);
        }

        private static bool IsSpeechOutput(int output) => output < FaceCaptureShapes.ArKitCount && SpeechOutputs[output];

        private void CollectExternal(float now)
        {
            var channels = _assembly.FaceChannels;
            for (int output = 0; output < Count; output++)
            {
                if (!channels.HasOutput(output)) continue;
                float weight = channels.ReadBack(output);
                float last = _lastWritten[output];
                bool changed = OwnsExternalOutput(output) || (float.IsNaN(last) ? weight != 0f : weight != last);
                if (!changed) continue;
                _externalTime[output] = now;
                _externalValue[output] = weight;
            }
        }

        internal void PublishFrame(float now, bool captured = true)
        {
            var channels = _assembly.FaceChannels;
            ConfigurePolicy();
            for (int output = 0; output < Count; output++)
                if (OwnsExternalOutput(output) || now - _externalTime[output] <= RegionHoldSeconds)
                {
                    _evaluation.Weights[output] = _externalValue[output] * .01f;
                    _evaluation.Provided[output] = true;
                    _evaluation.Logical.Set(output, _externalValue[output] * .01f);
                }
            UpdateHead();
            if (_idleLook != null) _idleLook.EvaluateCapturedEyes();
            _evaluation.EvaluatePose(_policy, CaptureWeight > 0f ? _idleBlink[0] : 0f, CaptureWeight > 0f ? _idleBlink[1] : 0f);
            // Work on the displayed pose after gaze and blink are resolved.
            // Keep the logical recording, eye rotation and speech targets intact.
            if (captured && _assembly.Current?.BodyDefinitionId == "female"
                && (!_speaking || (_driven & (FaceRegion.EyeArea | FaceRegion.Blink)) != 0))
                FemaleCapturePose.Balance(_evaluation.Weights, !_speaking);
            if (captured && !_speaking && channels.HasOutput((int)FaceCaptureShape.TongueOut))
                TongueCapturePose.Balance(_evaluation.Weights);
            // Wait for the final blink, including idle blinks, before opening the eyes on emphasis.
            if (_speechPose.Active && MaleSpeech && !ReplacesEmotions && (_driven & (FaceRegion.EyeArea | FaceRegion.Blink)) == 0)
            {
                float wide = .68f * _speechPose.Brow + .42f * _speechPose.Curious + .17f * _speechPose.Smile;
                SetAccent(FaceCaptureShape.EyeWideLeft, Mathf.Clamp01(wide) * (1f - _evaluation.Weights[(int)FaceCaptureShape.EyeBlinkLeft]));
                SetAccent(FaceCaptureShape.EyeWideRight, Mathf.Clamp01(wide) * (1f - _evaluation.Weights[(int)FaceCaptureShape.EyeBlinkRight]));
            }
            // A head with its own blink plays the lids through Character Look (CharacterLook.ApplyCapturedLids): the
            // blink outputs then stay at 0 here, and so do their correctives (PublishInteractions).
            bool lookLids = _idleLook != null && _idleLook.DrivesCapturedLids;
            if (captured) _evaluation.SettleShutEyes(keepLookDown: lookLids);
            float lidLeft = 0f, lidRight = 0f;
            for (int output = 0; output < Count; output++)
            {
                bool spoken = _speaking && IsSpeechOutput(output)
                    || output < FaceCaptureShapes.ArKitCount && (_speechAccents & (1UL << output)) != 0;
                bool provided = _evaluation.Provided[output] && (CaptureWeight > 0f || spoken);
                bool free = !OwnsExternalOutput(output) && now - _externalTime[output] > RegionHoldSeconds;
                bool lid = lookLids && (output == (int)FaceCaptureShape.EyeBlinkLeft || output == (int)FaceCaptureShape.EyeBlinkRight);
                if (lid && free && provided)
                {
                    if (output == (int)FaceCaptureShape.EyeBlinkLeft) lidLeft = _evaluation.Weights[output];
                    else lidRight = _evaluation.Weights[output];
                }
                if (free && channels.HasOutput(output) && (provided || _owned[output]))
                {
                    float value = provided && !lid ? (spoken ? _speechWeights[output] : _evaluation.Weights[output]) * 100f : 0f;
                    if (value != _lastWritten[output]) Write(output, value);
                }
                _owned[output] = provided;
            }
            if (lookLids) _idleLook.ApplyCapturedLids(lidLeft, lidRight);
            UpdateEyes(now);
            channels.PublishCaptureCorrections(captured && !_speaking ? _owned : null);
            channels.PublishInteractions();
        }

        private void ConfigurePolicy()
        {
            GazeLimits(out _policy.EyeYaw, out _policy.EyeUp, out _policy.EyeDown);
            _policy.Weight = CaptureWeight;
            _policy.GazeGain = _playbackPolicy?.GazeGain ?? GazeGain;
            _policy.HeadMode = (int)EffectiveHeadMode;
            _policy.HeadWeight = _playbackPolicy?.HeadWeight ?? HeadWeight;
            if (_playbackPolicy != null) _policy.NeckShare = _playbackPolicy.NeckShare;
            else _policy.NeckShare = OverrideNeckShare ? NeckShare : _defaults.NeckShare;
            _policy.ApplyHeadPosition = AppliesHeadPosition;
            _policy.HasLeftEyeLook = _assembly.FaceChannels.Provides((int)FaceCaptureShape.EyeLookDownLeft);
            _policy.HasRightEyeLook = _assembly.FaceChannels.Provides((int)FaceCaptureShape.EyeLookDownRight);
        }

        internal void EvaluateLogicalPose(FaceCaptureFrame input)
        {
            if (!Bind()) throw new InvalidOperationException("Capture bindings are not ready.");
            _frame.Clear();
            _frame.MergeFrom(input);
            _evaluation.EvaluateUnsmoothed(input);
            UpdateRegions(Time.unscaledTime);
            // The logical pose is the native shape sum, before phone corrections.
            PublishFrame(float.PositiveInfinity, captured: false);
        }

        private void Write(int output, float weight)
        {
            if (OwnsExternalOutput(output)) return;
            _assembly.FaceChannels.Write(output, weight);
            _lastWritten[output] = weight;
        }

        private bool Recent(int output, float now) => CaptureWeight > 0f && _frame.Provided[output] || OwnsExternalOutput(output) || now - _externalTime[output] <= RegionHoldSeconds;

        private bool AppliesHeadPosition => _playbackPolicy?.ApplyHeadPosition ?? ApplyHeadPosition;

        private bool HasEyeBones => _eyeLeft != null || _eyeRight != null;

        private bool Shows(int output, CharacterFaceCaptureChannels channels)
        {
            if (channels.HasOutput(output)) return true;
            FaceRegion region = FaceCaptureShapes.RegionOf(output);
            if (region == FaceRegion.Gaze) return HasEyeBones;
            return region == FaceRegion.Blink && _idleLook != null && _idleLook.DrivesCapturedLids;
        }

        private bool ShowsGaze(CharacterFaceCaptureChannels channels) => HasEyeBones
            || channels.HasOutput((int)FaceCaptureShape.EyeLookDownLeft) || channels.HasOutput((int)FaceCaptureShape.EyeLookDownRight);

        private void UpdateRegions(float now)
        {
            var channels = _assembly.FaceChannels;
            bool weighted = CaptureWeight > 0f;
            FaceRegion driven = 0;
            for (int output = 0; output < Count; output++)
                if (Recent(output, now) && Shows(output, channels)) driven |= FaceCaptureShapes.RegionOf(output);
            if (weighted && _frame.HasEyeAngles && ShowsGaze(channels)) driven |= FaceRegion.Gaze;
            if (weighted && EffectiveHeadMode != FaceCaptureHeadMode.Off && (_frame.HasHeadRotation || AppliesHeadPosition && _frame.HasHeadPosition))
                driven |= FaceRegion.Head;
            _driven = driven;
        }

        private void GazeLimits(out float yaw, out float up, out float down)
        {
            if (_playbackPolicy != null) { yaw = _playbackPolicy.EyeYaw; up = _playbackPolicy.EyeUp; down = _playbackPolicy.EyeDown; return; }
            if (OverrideGazeLimits) { yaw = EyeYaw; up = EyeUp; down = EyeDown; return; }
            yaw = _defaults.EyeYaw;
            up = _defaults.EyeUp;
            down = _defaults.EyeDown;
        }

        private void UpdateEyes(float now)
        {
            if ((_driven & FaceRegion.Gaze) == 0)
            {
                if (_idleGazeProvided)
                {
                    Quaternion idleBasis = Quaternion.LookRotation(_eyeForward, _eyeUp);
                    if (_eyeLeft != null) _eyeLeft.localRotation = FaceCaptureMath.EyeTurn(idleBasis, _idleLeftEye * ShutEyeTurn(FaceCaptureShape.EyeBlinkLeft)) * _eyeLeftRest;
                    if (_eyeRight != null) _eyeRight.localRotation = FaceCaptureMath.EyeTurn(idleBasis, _idleRightEye * ShutEyeTurn(FaceCaptureShape.EyeBlinkRight)) * _eyeRightRest;
                    _eyesWritten = true;
                }
                else if (_eyesWritten) RestoreEyes();
                return;
            }
            Quaternion basis = Quaternion.LookRotation(_eyeForward, _eyeUp);
            if (_eyeLeft != null) _eyeLeft.localRotation = FaceCaptureMath.EyeTurn(basis, _evaluation.LeftEye) * _eyeLeftRest;
            if (_eyeRight != null) _eyeRight.localRotation = FaceCaptureMath.EyeTurn(basis, _evaluation.RightEye) * _eyeRightRest;
            _eyesWritten = true;
        }

        private float ShutEyeTurn(FaceCaptureShape blink) => FaceCaptureMath.ShutEyeTurn(Mathf.Clamp01(_evaluation.Weights[(int)blink]));

        private void UpdateHead()
        {
            _headPose?.Apply(_evaluation.Pose, _policy, _root.rotation * _facingOffset, _idleHeadProvided, _idleHead, _idleNeckShare);
        }


        private void RestoreEyes()
        {
            if (_eyeLeft != null) _eyeLeft.localRotation = _eyeLeftRest;
            if (_eyeRight != null) _eyeRight.localRotation = _eyeRightRest;
            _eyesWritten = false;
        }

        private void RestorePose()
        {
            if (_eyesWritten) RestoreEyes();
            _headPose?.Restore();
        }
    }
}
