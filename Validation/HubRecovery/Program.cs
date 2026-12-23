using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

internal static class Program
{
    private static void Assert(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private static void Set(ConnectionManager manager, string name, object value)
    { typeof(ConnectionManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, value); }

    private static T Get<T>(ConnectionManager manager, string name)
    { return (T)typeof(ConnectionManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager); }

    private static Task Invoke(ConnectionManager manager, string method)
    { return (Task)typeof(ConnectionManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, null); }

    private static Task<T> Owned<T>(ConnectionManager manager, Func<CancellationToken, Task<T>> action, float seconds, bool network)
    {
        return (Task<T>)typeof(ConnectionManager).GetMethod("RunOwnedServiceCallAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            .MakeGenericMethod(typeof(T)).Invoke(manager, new object[] { action, seconds, "test", network });
    }

    private static (ConnectionManager manager, FakeService service) Setup()
    {
        UnityEngine.Object.Objects.Clear();
        UnityEngine.Object.Objects[typeof(GameVoiceChat)] = new GameVoiceChat();
        UnityEngine.Object.Objects[typeof(ArenaStartPresentation)] = new ArenaStartPresentation();
        UnityEngine.Object.Objects[typeof(SocialHubReturnPoint)] = new SocialHubReturnPoint();
        UnityEngine.Object.Objects[typeof(MansionSpawnPoints)] = new MansionSpawnPoints();
        NetworkManager.Singleton = new();
        AuthenticationService.Instance = new() { IsSignedIn = true, IsAuthorized = true };
        UnityServices.State = ServicesInitializationState.Initialized;
        SceneManager.ActiveScene = "Start Scene";
        var service = new FakeService();
        MultiplayerService.Instance = service;
        var manager = new ConnectionManager();
        UnityEngine.Object.Objects[typeof(ConnectionManager)] = manager;
        return (manager, service);
    }

    private static void ReadyNetwork()
    {
        var network = NetworkManager.Singleton;
        network.IsListening = network.IsClient = network.IsConnectedClient = true;
        network.LocalClient = new() { PlayerObject = new() };
    }

    private static async Task ExpectFailure(Func<Task> action)
    {
        try { await action(); }
        catch { return; }
        throw new Exception("Expected failure did not occur");
    }

    private static async Task PreferPopulatedCompatibleHub()
    {
        var (manager, service) = Setup();
        service.Hubs.AddRange(new[] {
            new FakeInfo("sparse", 1), new FakeInfo("busy", 7),
            new FakeInfo("full", 10), new FakeInfo("locked", 8) { IsLocked = true },
            new FakeInfo("old", 9, protocol: "old"), new FakeInfo("arena", 9, kind: "arena") });
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Joined.SequenceEqual(new[] { "busy" }), "Did not prefer populated compatible hub");
        Assert(service.Created == 0 && manager.IsInSocialHub, "Joining existing hub created a room or was not ready");
        Assert(service.Queries[0].FilterOptions.Any(f => f.Field == FilterField.StringIndex3 && f.Value == "tt-network-1:0.2.9"), "Missing compatibility filter");
    }

    private static async Task FullRaceFallsBack()
    {
        var (manager, service) = Setup();
        service.Hubs.AddRange(new[] { new FakeInfo("first", 8), new FakeInfo("second", 6) });
        service.JoinAction = id => id == "first"
            ? Task.FromException<ISession>(new SessionException("session full", SessionError.Unknown))
            : Task.FromResult<ISession>(service.MakeSession(id));
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Joined.SequenceEqual(new[] { "first", "second" }), "Room-full race did not try next hub");
        Assert(service.Created == 0, "Created a hub despite working candidate");
    }

    private static async Task FailedNetworkIsResetBeforeFallback()
    {
        var (manager, service) = Setup();
        service.Hubs.AddRange(new[] { new FakeInfo("broken", 8), new FakeInfo("working", 4) });
        service.JoinAction = id =>
        {
            if (id == "broken")
            {
                NetworkManager.Singleton.IsListening = NetworkManager.Singleton.IsClient = true;
                return Task.FromException<ISession>(new SessionException("start failed", SessionError.NetworkManagerStartFailed));
            }
            Assert(!NetworkManager.Singleton.IsListening, "Previous network still listening during fallback");
            return Task.FromResult<ISession>(service.MakeSession(id));
        };
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(NetworkManager.Singleton.ShutdownCalls > 0 && manager.CurrentSession.Id == "working", "Failed network was not recovered");
    }

    private static async Task EmptyDirectoryCreatesTaggedHub()
    {
        var (manager, service) = Setup();
        manager.maxPlayer = 20;
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Queries.Count == 2 && service.Created == 1, "Missing final directory recheck or duplicate creation");
        Assert(service.CreatedOptions.MaxPlayers == 20, "Hub capacity not applied");
        Assert(service.CreatedOptions.SessionProperties["tt_game"].Value == "hub", "Missing hub discriminator");
        Assert(service.CreatedOptions.SessionProperties["tt_protocol"].Value == "tt-network-1:0.2.9", "Missing protocol tag");
    }

    private static async Task QueryFailureNeverCreatesRoom()
    {
        var (manager, service) = Setup();
        service.QueryAction = _ => Task.FromException<QuerySessionsResults>(new SessionException("service unavailable", SessionError.Unknown));
        await ExpectFailure(() => Invoke(manager, "ConnectToAvailableHubAsync"));
        Assert(service.Created == 0 && service.Joined.Count == 0, "Directory failure created/joined a room");
    }

    private static async Task TransientDirectoryFailureRecovers()
    {
        var (manager, service) = Setup();
        int calls = 0;
        service.QueryAction = _ => ++calls == 1
            ? Task.FromException<QuerySessionsResults>(new SessionException("temporary service error", SessionError.Unknown))
            : Task.FromResult(new QuerySessionsResults { Sessions = new List<ISessionInfo> { new FakeInfo("recovered", 5) } });
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Joined.Single() == "recovered" && service.Created == 0, "Transient directory failure was not recovered");
    }

    private static async Task ConcurrentCreatorIsFoundOnRecheck()
    {
        var (manager, service) = Setup();
        int calls = 0;
        service.QueryAction = _ => Task.FromResult(new QuerySessionsResults {
            Sessions = ++calls == 1 ? new List<ISessionInfo>() : new List<ISessionInfo> { new FakeInfo("newly-created", 1) } });
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Created == 0 && service.Joined.Single() == "newly-created", "Final recheck missed concurrently created hub");
    }

    private static async Task CooperativeCancellationIsRequested()
    {
        var (manager, service) = Setup();
        bool cancelled = false;
        await ExpectFailure(() => Owned(manager, async token =>
        {
            try { await Task.Delay(10000, token); return 1; }
            catch (OperationCanceledException) { cancelled = true; throw; }
        }, 0.05f, false));
        await Get<Task>(manager, "retiringOperation");
        Assert(cancelled && !manager.IsBusy, "Cooperative cancellation did not settle cleanly");
    }

    private static async Task SuccessfulOperationIsNotCancelled()
    {
        var (manager, service) = Setup();
        CancellationToken received = default;
        int result = await Owned(manager, token => { received = token; return Task.FromResult(42); }, 1f, false);
        Assert(result == 42 && !received.IsCancellationRequested, "Successful SDK operation received spurious cancellation");
    }

    private static async Task AuthorizationFailureDoesNotHopRooms()
    {
        var (manager, service) = Setup();
        service.Hubs.AddRange(new[] { new FakeInfo("first", 8), new FakeInfo("second", 4) });
        service.JoinAction = _ => Task.FromException<ISession>(new SessionException("not authorized", SessionError.NotAuthorized));
        await ExpectFailure(() => Invoke(manager, "ConnectToAvailableHubAsync"));
        Assert(service.Joined.Count == 1 && service.Created == 0, "Authorization failure caused room hopping");
    }

    private static async Task LostMembershipUsesNormalJoin()
    {
        var (manager, service) = Setup();
        service.Hubs.Add(new FakeInfo("existing", 3));
        service.Memberships.Add("existing");
        service.ReconnectAction = _ => Task.FromException<ISession>(new SessionException("not a member", SessionError.NotInLobby));
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Reconnected.SequenceEqual(new[] { "existing" }) && service.Joined.SequenceEqual(new[] { "existing" }), "Did not recover stale membership by joining same room");
        Assert(service.Created == 0, "Recreated stale room instead of joining");
    }

    private static async Task LateSuccessIsRetiredAndNeverAdopted()
    {
        var (manager, service) = Setup();
        var completion = new TaskCompletionSource<ISession>();
        CancellationToken received = default;
        await ExpectFailure(() => Owned(manager, token => { received = token; return completion.Task; }, 0.05f, true));
        Assert(received.IsCancellationRequested && manager.IsBusy, "Timeout did not cancel/retain ownership");
        bool secondStarted = false;
        await ExpectFailure(() => Owned(manager, _ => { secondStarted = true; return Task.FromResult(1); }, 1, false));
        Assert(!secondStarted, "New operation overlapped abandoned join");
        var late = service.MakeSession("late");
        completion.SetResult(late);
        await Get<Task>(manager, "retiringOperation");
        Assert(late.LeaveCalls == 1 && !NetworkManager.Singleton.IsListening && manager.CurrentSession == null, "Late success leaked/adopted a session");
        Assert(await Owned(manager, _ => Task.FromResult(42), 1, false) == 42, "Recovery gate never reopened after cleanup");
    }

    private static async Task FailedLeaveStillShutsDownLocally()
    {
        var (manager, service) = Setup();
        var stale = service.MakeSession("deleted");
        stale.LeaveAction = () => Task.FromException(new SessionException("not in session", SessionError.NotInLobby));
        Set(manager, "currentSession", stale);
        Set(manager, "sessionReady", true);
        Set(manager, "socialHubSession", true);
        await Invoke(manager, "ResetConnectionAsync");
        Assert(NetworkManager.Singleton.ShutdownCalls == 1 && manager.CurrentSession == null && !manager.HasReadySession, "Failed leave skipped local cleanup");
    }

    private static async Task SlowLeaveBlocksNewNetworkUntilSettled()
    {
        var (manager, service) = Setup();
        var slow = service.MakeSession("slow");
        var completion = new TaskCompletionSource();
        slow.LeaveAction = () => completion.Task;
        Set(manager, "currentSession", slow);
        Set(manager, "cleanupSeconds", 0.05f);
        await ExpectFailure(() => Invoke(manager, "ResetConnectionAsync"));
        Assert(manager.IsBusy && manager.CurrentSession == null, "Slow cleanup did not retain ownership");
        completion.SetResult();
        await Get<Task>(manager, "retiringOperation");
        Assert(!NetworkManager.Singleton.IsListening, "Late cleanup left network active");
    }

    private static async Task AuthenticationRefreshPreservesPlayer()
    {
        var (manager, service) = Setup();
        AuthenticationService.Instance.IsAuthorized = false;
        Assert(await manager.Authenticate(), "Expired authentication was not refreshed");
        Assert(AuthenticationService.Instance.SignOutCalls == 1 && AuthenticationService.Instance.SignInCalls == 1 &&
            AuthenticationService.Instance.PlayerId == "same-player", "Refresh did not retain identity");
    }

    private static async Task ReturnUsesDynamicHubDiscovery()
    {
        var (manager, service) = Setup();
        Set(manager, "currentSession", service.MakeSession("arena"));
        Set(manager, "sessionReady", true);
        Set(manager, "<SocialHubSceneName>k__BackingField", "Start Scene");
        SceneManager.ActiveScene = "ZombieMansionLevel01";
        service.Hubs.Add(new FakeInfo("different-hub", 4));
        await manager.ReturnToSocialHubAsync();
        Assert(manager.IsInSocialHub && manager.CurrentSession.Id == "different-hub", "Arena return used fixed hub");
    }

    private static async Task ArenaKeepsExactGroupDestination()
    {
        var (manager, service) = Setup();
        Set(manager, "currentSession", service.MakeSession("hub"));
        Set(manager, "sessionReady", true);
        Set(manager, "socialHubSession", true);
        await manager.TravelToMansionAsync("coordinated-arena", "ZombieMansionLevel01", 0, new[] { "same-player" }, 1);
        Assert(service.ExactArenaIds.SequenceEqual(new[] { "coordinated-arena" }), "Changed coordinated arena ID");
        Assert(service.Created == 0 && service.Queries.Count == 0 && manager.HasReadySession && !manager.IsInSocialHub,
            "Arena travel created a fallback hub/arena or failed readiness");
    }

    private static async Task PaginationFindsPopulatedLaterPage()
    {
        var (manager, service) = Setup();
        service.QueryAction = options => Task.FromResult(new QuerySessionsResults
        {
            Sessions = new List<ISessionInfo> { new FakeInfo(options.ContinuationToken == null ? "sparse" : "busy", options.ContinuationToken == null ? 1 : 8) },
            ContinuationToken = options.ContinuationToken == null ? "next" : null
        });
        await Invoke(manager, "ConnectToAvailableHubAsync");
        Assert(service.Queries.Count == 2 && service.Joined.Single() == "busy", "Did not paginate/sort hub directory");
        Assert(service.QueryTimes[1] - service.QueryTimes[0] >= 1f, "Directory requests exceeded pacing limit");
    }

    private static Task SessionHandleIsNotReady()
    {
        var (manager, service) = Setup();
        Set(manager, "currentSession", new FakeSession("not-ready"));
        Assert(!manager.HasReadySession && manager.CurrentSession == null, "Unspawned session was exposed as ready");
        return Task.CompletedTask;
    }

    private static async Task MissingAvatarNeverReportsSuccess()
    {
        var (manager, service) = Setup();
        Set(manager, "currentSession", service.MakeSession("missing-avatar"));
        NetworkManager.Singleton.LocalClient.PlayerObject = null;
        Set(manager, "hubDeadline", Time.realtimeSinceStartup + 0.05f);
        await ExpectFailure(() => Invoke(manager, "FinishHubConnectionAsync"));
        Assert(!manager.HasReadySession && manager.CurrentSession == null &&
            UnityEngine.Object.FindFirstObjectByType<ArenaStartPresentation>().Completed == 0,
            "Missing avatar was reported as a successful connection");
    }

    private static async Task UnexpectedHubLossStartsOneRecovery()
    {
        var (manager, service) = Setup();
        Set(manager, "currentSession", new FakeSession("lost"));
        Set(manager, "sessionReady", true);
        Set(manager, "socialHubSession", true);
        Set(manager, "hubDisconnectedSince", Time.realtimeSinceStartup - 2f);
        service.Hubs.Add(new FakeInfo("recovered", 4));
        int connecting = 0;
        manager.OnConnectionEvent.AddListener(state => { if (state == ConnectionManager.ConnectionState.Connecting) connecting++; });
        var update = typeof(ConnectionManager).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
        update.Invoke(manager, null);
        update.Invoke(manager, null);
        float deadline = Time.realtimeSinceStartup + 3f;
        while (!manager.IsInSocialHub && Time.realtimeSinceStartup < deadline) await Task.Delay(5);
        Assert(manager.IsInSocialHub && connecting == 1 && service.Joined.Count == 1,
            "Unexpected loss did not start exactly one controlled recovery");
    }

    private static async Task Main(string[] args)
    {
        string root = Path.GetFullPath(args.Length == 0 ? "." : args[0]);
        foreach (string file in new[] { "Network Scripts/ConnectionManager.cs", "Network Scripts/ConnectionManager.Hub.cs",
            "Network Scripts/networkUI.cs", "Player Scripts/ArenaStartPresentation.cs" })
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Assets/_Project/Scripts", file)),
                new CSharpParseOptions(LanguageVersion.CSharp9));
            var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert(errors.Length == 0, file + ": " + string.Join("; ", errors.Select(e => e.ToString())));
        }
        Console.WriteLine("PASS C# 9 syntax for all changed runtime scripts");
        foreach (var test in new Func<Task>[] {
            PreferPopulatedCompatibleHub, FullRaceFallsBack, FailedNetworkIsResetBeforeFallback,
            EmptyDirectoryCreatesTaggedHub, QueryFailureNeverCreatesRoom, TransientDirectoryFailureRecovers,
            ConcurrentCreatorIsFoundOnRecheck, CooperativeCancellationIsRequested, SuccessfulOperationIsNotCancelled,
            AuthorizationFailureDoesNotHopRooms,
            LostMembershipUsesNormalJoin, LateSuccessIsRetiredAndNeverAdopted, FailedLeaveStillShutsDownLocally,
            SlowLeaveBlocksNewNetworkUntilSettled, AuthenticationRefreshPreservesPlayer,
            ReturnUsesDynamicHubDiscovery, ArenaKeepsExactGroupDestination, PaginationFindsPopulatedLaterPage,
            SessionHandleIsNotReady, MissingAvatarNeverReportsSuccess, UnexpectedHubLossStartsOneRecovery })
        {
            await test();
            Console.WriteLine("PASS " + test.Method.Name);
        }
    }

    private sealed class FakeInfo : ISessionInfo
    {
        public string Id { get; }
        public string Name => "SocialHub";
        public int AvailableSlots { get; }
        public int MaxPlayers => 10;
        public bool IsLocked { get; set; }
        public bool HasPassword { get; set; }
        public DateTime Created => DateTime.UnixEpoch;
        public IReadOnlyDictionary<string, SessionProperty> Properties { get; }
        public FakeInfo(string id, int players, string protocol = "tt-network-1:0.2.9", string kind = "hub")
        {
            Id = id; AvailableSlots = 10 - players;
            Properties = new Dictionary<string, SessionProperty> {
                { "tt_game", new(kind, VisibilityPropertyOptions.Public) },
                { "tt_protocol", new(protocol, VisibilityPropertyOptions.Public) } };
        }
    }

    private sealed class FakeSession : IHostSession
    {
        public string Id { get; }
        public bool IsHost => true;
        public bool IsMember { get; private set; } = true;
        public int MaxPlayers => 10;
        public int PlayerCount => 1;
        public SessionState State => IsMember ? SessionState.Connected : SessionState.Disconnected;
        public IReadOnlyList<Player> Players { get; } = new List<Player> { new() };
        public Player CurrentPlayer { get; } = new();
        public Func<Task> LeaveAction;
        public int LeaveCalls;
        public FakeSession(string id) { Id = id; }
        public async Task LeaveAsync()
        { LeaveCalls++; if (LeaveAction != null) await LeaveAction(); IsMember = false; }
        public Task SaveCurrentPlayerDataAsync() => Task.CompletedTask;
    }

    private sealed class FakeService : IMultiplayerService
    {
        public List<ISessionInfo> Hubs = new();
        public List<string> Memberships = new(), Joined = new(), Reconnected = new(), ExactArenaIds = new();
        public List<QuerySessionsOptions> Queries = new();
        public List<float> QueryTimes = new();
        public int Created;
        public SessionOptions CreatedOptions;
        public Func<string, Task<ISession>> JoinAction, ReconnectAction;
        public Func<QuerySessionsOptions, Task<QuerySessionsResults>> QueryAction;
        public FakeSession MakeSession(string id) { ReadyNetwork(); return new(id); }
        public Task<QuerySessionsResults> QuerySessionsAsync(QuerySessionsOptions options, CancellationToken token)
        {
            Queries.Add(options); QueryTimes.Add(Time.realtimeSinceStartup);
            return QueryAction?.Invoke(options) ?? Task.FromResult(new QuerySessionsResults { Sessions = Hubs });
        }
        public Task<List<string>> GetJoinedSessionIdsAsync() => Task.FromResult(Memberships);
        public Task<ISession> ReconnectToSessionAsync(string id, ReconnectSessionOptions options, CancellationToken token)
        { Reconnected.Add(id); return ReconnectAction?.Invoke(id) ?? Task.FromResult<ISession>(MakeSession(id)); }
        public Task<ISession> JoinSessionByIdAsync(string id, JoinSessionOptions options, CancellationToken token)
        { Joined.Add(id); return JoinAction?.Invoke(id) ?? Task.FromResult<ISession>(MakeSession(id)); }
        public Task<ISession> CreateOrJoinSessionAsync(string id, SessionOptions options, CancellationToken token)
        { ExactArenaIds.Add(id); return Task.FromResult<ISession>(MakeSession(id)); }
        public Task<IHostSession> CreateSessionAsync(SessionOptions options, CancellationToken token)
        { Created++; CreatedOptions = options; return Task.FromResult<IHostSession>(MakeSession("new-hub")); }
    }
}
