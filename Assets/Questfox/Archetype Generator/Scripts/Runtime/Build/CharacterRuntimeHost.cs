using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace QFS
{
    [DefaultExecutionOrder(10000), AddComponentMenu("")]
    internal sealed partial class CharacterRuntimeHost : MonoBehaviour
    {
        private static CharacterRuntimeHost _instance;
        internal static Func<CharacterRuntimeHost> EditorHostProvider;
        internal static Action ReleaseEditorHost;
        private readonly Dictionary<long, CharacterAssembly> _actors = new Dictionary<long, CharacterAssembly>();
        private readonly ConcurrentQueue<Submission> _submissions = new ConcurrentQueue<Submission>();
        private readonly ConcurrentQueue<Submission> _cancellations = new ConcurrentQueue<Submission>();
        private readonly Queue<Submission> _submitted = new Queue<Submission>();
        private readonly object _submissionGate = new object();
        private int _pollRemaining;
        private int _maintenanceRemaining;
        private int _acceptingSubmissions = 1;
        private long _nextActor;
        private int _residentPages;
        readonly HashSet<CharacterAssembly> _dirtyHats = new HashSet<CharacterAssembly>();
        readonly List<CharacterAssembly> _hatDrain = new List<CharacterAssembly>();
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<CapturedCharacterState, HatCapture> _hatCaptures = new System.Runtime.CompilerServices.ConditionalWeakTable<CapturedCharacterState, HatCapture>();
        internal void RecordHatCapture(CapturedCharacterState state, long owner, ulong revision)
        {
            var capture = new HatCapture { Owner = owner, Revision = revision };
            _hatCaptures.Add(state, capture);
        }
        internal void QueueHatStyle(CharacterAssembly actor) => _dirtyHats.Add(actor);
        internal void DrainHatStyles()
        {
            if (_dirtyHats.Count == 0) return;
            _hatDrain.Clear(); _hatDrain.AddRange(_dirtyHats); _dirtyHats.Clear();
            foreach (var actor in _hatDrain) if (!actor.IsReleased) actor.FlushHatStyle();
            _hatDrain.Clear();
        }
        private sealed class Submission
        {
            public long Actor;
            public ulong ExpectedGeneration;
            public ulong PublishedGeneration;
            public CapturedCharacterState State;
            public CancellationToken Token;
            public CancellationTokenRegistration Cancellation;
            public bool CancellationDisposed;
            public readonly TaskCompletionSource<bool> Completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        internal long RegisterActor(CharacterAssembly actor)
        {
            long id = ++_nextActor; _actors.Add(id, actor); return id;
        }
        internal void UnregisterActor(long id)
        {
            if (_actors.TryGetValue(id, out var actor)) _dirtyHats.Remove(actor);
            _actors.Remove(id);
        }
        internal List<CharacterAssembly> RegisteredActors => new List<CharacterAssembly>(_actors.Values);

        // A build or a submitted state still on its way. Publishing a new catalog now would take its content from under
        // it, so the editor's automatic catalog compile waits until this is false.
        internal bool HasWorkInFlight
        {
            get
            {
                if (!_submissions.IsEmpty || !_cancellations.IsEmpty || _submitted.Count > 0) return true;
                if (Scheduler != null && Scheduler.PendingCount > 0) return true;
                foreach (var actor in _actors.Values)
                    if (actor.IsBuilding || (actor.Owner != null && actor.Owner.AsyncSpawnPending)) return true;
                return false;
            }
        }
        // No build running and none on its way (HatPrep.LetGoNow): as HasWorkInFlight, but finished operations the
        // scheduler still lists (until its next budget run) do not count.
        internal bool BuildsQuiet
        {
            get
            {
                if (!_submissions.IsEmpty || !_cancellations.IsEmpty || _submitted.Count > 0) return false;
                if (Scheduler != null && Scheduler.HasLiveWork) return false;
                foreach (var actor in _actors.Values)
                    if (actor.IsBuilding || (actor.Owner != null && actor.Owner.AsyncSpawnPending)) return false;
                return true;
            }
        }
        internal Task SubmitCaptured(long actor, ulong generation, CapturedCharacterState state, CancellationToken cancellation)
        {
            lock (_submissionGate)
            {
                if (_acceptingSubmissions == 0) return Task.FromCanceled(new CancellationToken(true));
                var submission = new Submission { Actor = actor, ExpectedGeneration = generation, State = state, Token = cancellation };
                submission.Cancellation = cancellation.Register(() =>
                {
                    lock (_submissionGate) if (_acceptingSubmissions != 0) _cancellations.Enqueue(submission);
                });
                _submissions.Enqueue(submission);
                return submission.Completion.Task;
            }
        }

        private bool StepPageResidency()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            var library = Content.Library;
            if (library == null || !BuildsQuiet) return false;
            if (_residentPages == library.Pages.Count || !library.Pages[_residentPages].TryAcquireArray()) return false;
            _residentPages++;
            return true;
#else
            return false;
#endif
        }

        internal void BeginSubmissionScan()
        {
            _pollRemaining = _submitted.Count; _maintenanceRemaining = 3;
        }

        internal bool StepHostWork()
        {
            if (_cancellations.TryDequeue(out var cancelled))
            {
                if (!cancelled.Completion.Task.IsCompleted)
                {
                    if (cancelled.PublishedGeneration != 0 && _actors.TryGetValue(cancelled.Actor, out var actor)
                        && actor.Generation == cancelled.PublishedGeneration) actor.CancelPendingBuild();
                    cancelled.Completion.TrySetCanceled(cancelled.Token);
                }
                DisposeCancellation(cancelled);
                return true;
            }
            if (_submissions.TryDequeue(out var request))
            {
                if (request.Token.IsCancellationRequested) request.Completion.TrySetCanceled(request.Token);
                else if (!_actors.TryGetValue(request.Actor, out var actor) || actor.Generation != request.ExpectedGeneration) request.Completion.TrySetCanceled();
                else if (_hatCaptures.TryGetValue(request.State, out var captured) && (captured.Owner != request.Actor || captured.Revision != actor.HatRevision)) request.Completion.TrySetCanceled();
                else if (request.State.CatalogHash != Content.CatalogHash) request.Completion.TrySetException(new InvalidOperationException("Captured request belongs to a stale catalog"));
                else
                {
                    try
                    {
                        if (!actor.TryReconcile(request.State.Copy(), null, false, out string error)) request.Completion.TrySetException(new InvalidOperationException(error));
                        else { request.PublishedGeneration = actor.Generation; _submitted.Enqueue(request); }
                    }
                    catch (Exception error) { request.Completion.TrySetException(error); }
                }
                if (request.Completion.Task.IsCompleted) DisposeCancellation(request);
                return true;
            }
            if (_maintenanceRemaining > 0)
            {
                switch (--_maintenanceRemaining)
                {
                    case 2: Service.DrainAbandonedOne(); break;
                    case 1: Store.Tick((ulong)Time.frameCount); break;
                    case 0: Pool.DrainReturnOne(); break;
                }
                return true;
            }
            var backend = CharacterPhysicsBackendRegistry.Resolve();
            if (backend != null)
            {
                double publicStart = backend.PublicCallMs;
                bool advanced = backend.TryStepPreparation();
                Scheduler.ExcludePublicWork(backend.PublicCallMs - publicStart);
                if (advanced) return true;
            }
            if (StepPageResidency()) return true;
            if (_pollRemaining-- <= 0 || _submitted.Count == 0) return false;
            var pending = _submitted.Dequeue();
            if (!pending.Completion.Task.IsCompleted)
            {
                if (!_actors.TryGetValue(pending.Actor, out var actor) || actor.Generation != pending.PublishedGeneration) pending.Completion.TrySetCanceled();
                else if (!actor.IsBuilding)
                {
                    if (actor.LastBuildFailure != null) pending.Completion.TrySetException(actor.LastBuildFailure);
                    else pending.Completion.TrySetResult(true);
                }
            }
            if (pending.Completion.Task.IsCompleted) DisposeCancellation(pending);
            else _submitted.Enqueue(pending);
            return true;
        }

        private void DisposeCancellation(Submission submission)
        {
            CancellationTokenRegistration registration;
            lock (_submissionGate)
            {
                if (submission.CancellationDisposed) return;
                submission.CancellationDisposed = true;
                registration = submission.Cancellation;
            }
            registration.Dispose();
        }

        private void StopSubmissions()
        {
            lock (_submissionGate) _acceptingSubmissions = 0;
            while (_submissions.TryDequeue(out var queued)) { queued.Completion.TrySetCanceled(); DisposeCancellation(queued); }
            while (_submitted.Count > 0) { var submitted = _submitted.Dequeue(); submitted.Completion.TrySetCanceled(); DisposeCancellation(submitted); }
            while (_cancellations.TryDequeue(out var cancelled)) { cancelled.Completion.TrySetCanceled(); DisposeCancellation(cancelled); }
        }

        public CharacterContent Content { get; private set; } = new CharacterContent();
        public GeometryStore Store { get; private set; } = new GeometryStore();
        public CharacterRigPool Pool { get; private set; }
        public CharacterBuildService Service { get; private set; }
        public CharacterBuildScheduler Scheduler { get; private set; }
        public CharacterFrameDriver FrameDriver { get; private set; }

        public static CharacterRuntimeHost Instance
        {
            get
            {
                if (!Application.isPlaying && EditorHostProvider != null) return EditorHostProvider();
                if (_instance == null)
                {
                    var existing = UnityEngine.Object.FindAnyObjectByType<CharacterRuntimeHost>();
                    if (existing != null)
                    {
                        _instance = existing;
                        _instance.InitializeServices();
                    }
                    else
                    {
                        var hostObject = new GameObject("QFSCharacterRuntimeHost") { hideFlags = HideFlags.DontSave };
                        _instance = hostObject.AddComponent<CharacterRuntimeHost>();
                        _instance.InitializeServices();
                        if (Application.isPlaying) DontDestroyOnLoad(hostObject);
                    }
                }
                return _instance;
            }
        }

        public static bool Exists => _instance != null;

        internal static CharacterRuntimeHost CreateHost()
        {
            if (_instance != null) return _instance;
            var owner = new GameObject("QFSCharacterRuntimeHost") { hideFlags = HideFlags.HideAndDontSave };
            _instance = owner.AddComponent<CharacterRuntimeHost>();
            _instance.InitializeServices();
            if (Application.isPlaying) DontDestroyOnLoad(owner);
            return _instance;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                UnityEngine.Object.Destroy(gameObject);
                return;
            }
            _instance = this;
            InitializeServices();
        }

        private void InitializeServices()
        {
            if (Service != null) return;
            Pool = new CharacterRigPool(transform);
            Service = new CharacterBuildService(Content, Store, Pool);
            Scheduler = gameObject.AddComponent<CharacterBuildScheduler>();
            Scheduler.Service = Service; Scheduler.Host = this; Service.Scheduler = Scheduler;
            FrameDriver = gameObject.AddComponent<CharacterFrameDriver>();
        }

        private void Update()
        {
            Tick();
        }

        public void Tick()
        {
            Scheduler.RunBudget();
            // The hat maps of characters built meanwhile, once no build runs (HatPrep.LetGo).
            if (HatPrep.LettingGo && BuildsQuiet) HatPrep.LetGoNow();
        }

        public static CharacterBuildService RequireService()
        {
            return Instance.Service;
        }

        private void OnDestroy()
        {
            ReleaseServices();
        }

        internal void ReleaseServices()
        {
            if (_instance != this) return;
            StopSubmissions();
            Pool.BeginShutdown();
            FrameDriver.ReleaseAll();
            foreach (var actor in new List<CharacterAssembly>(_actors.Values)) actor.Release();
            CharacterPhysicsBackendRegistry.Resolve()?.Shutdown(false);
            Scheduler.CancelAll();
            Service.DrainAbandoned(complete: true);
            CharacterRuntimeCleanup.Release(Content, Store, Pool, CharacterPhysicsBackendRegistry.Resolve());
            _instance = null;
        }

        public int ReleaseUnusedContent()
        {
            if (CharacterRuntimeCleanup.PendingCount > 0) throw new InvalidOperationException("Runtime cleanup fences are still live");
            if (_actors.Count > 0 || !_submissions.IsEmpty || !_cancellations.IsEmpty || _submitted.Count > 0)
                throw new InvalidOperationException("CharacterRuntimeHost reset requested with actors/submissions");
            if (Scheduler.PendingCount > 0)
                throw new InvalidOperationException("CharacterRuntimeHost reset requested with pending build operations");
            if (Service.PendingDisposals > 0)
                throw new InvalidOperationException("CharacterRuntimeHost reset requested with pending native disposal fences");
            if (Store.LiveLeaseCount != 0)
                throw new InvalidOperationException("CharacterRuntimeHost reset requested with live artifact leases");
            if (FrameDriver.RegisteredCount != 0)
                throw new InvalidOperationException("CharacterRuntimeHost reset requested with registered actors");
            if (Content.LiveViewLeaseCount != 0)
                throw new InvalidOperationException("CharacterRuntimeHost reset requested with live source views");
            Content.ResetViews();
            int destroyedMeshes = Store.ReleaseUnusedContent();
            int destroyedShells = Pool.ReleaseUnusedContent();
            Scheduler.ResetMeasurements();
            if (FrameDriver != null)
                FrameDriver.UnregisterAll();
            return destroyedMeshes + destroyedShells;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            ReleaseForDomainReload();
            _instance = null;
            CharacterPhysicsBackendRegistry.ResetForDomainReload();
        }

        internal static void ReleaseForDomainReload()
        {
            CharacterPhysicsBackendRegistry.Resolve()?.Shutdown(true);
            ReleaseEditorHost?.Invoke();
            if (_instance != null)
            {
                var host = _instance;
                host.ReleaseServices();
                UnityEngine.Object.DestroyImmediate(host.gameObject);
            }
            CharacterRuntimeCleanup.FinishForDomainReload();
        }
    }
}
