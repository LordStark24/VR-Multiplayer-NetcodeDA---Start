using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Core.Environments;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

// The existing ConnectionManager component owns this flow. Do not attach a second component.
public partial class ConnectionManager
{
    private const string HubScene = "Start Scene";
    private const string ProtocolRevision = "tt-network-1";
    private const float RequestSpacingSeconds = 1.1f;
    private const string PublicHubPool = "tt-public-hubs-1";

    [Header("Connection recovery")]
    [SerializeField, Min(10f)] private float hubConnectionBudgetSeconds = 35f;
    [SerializeField, Min(3f)] private float networkAttemptSeconds = 12f;
    [SerializeField, Min(2f)] private float querySeconds = 5f;
    [SerializeField, Min(2f)] private float cleanupSeconds = 5f;
    [SerializeField, Range(1, 5)] private int existingHubAttempts = 3;

    private bool sessionReady;
    private bool socialHubSession;
    private float nextQueryTime;
    private float nextJoinTime;
    private float hubDisconnectedSince = -1f;
    private float hubDeadline;
    private Task retiringOperation = Task.CompletedTask;
    private ISession unreleasedSession;
    private Task<bool> authenticationTask;
    private readonly Dictionary<string, float> excludedHubs = new();

    // Increment ProtocolRevision whenever network prefabs/messages change incompatibly.
    // App version also isolates old installed builds from this new routing flow.
    private string NetworkCompatibility => ProtocolRevision + ":" + Application.version;
    public string HubConnectionStatus { get; private set; }
    public string ConnectionFailureMessage { get; private set; }

    public bool HasReadySession
    {
        get
        {
            var network = NetworkManager.Singleton;
            return sessionReady && currentSession != null && currentSession.IsMember &&
                network != null && network.IsConnectedClient && !network.ShutdownInProgress;
        }
    }

    public bool IsInSocialHub => socialHubSession && HasReadySession;

    public async void QuickJoinOrCreateSession()
    {
        if (quitting || this == null || !Application.isPlaying ||
            SceneManager.GetActiveScene().name != HubScene ||
            connectionBusy || arenaSearchBusy || IsInSocialHub)
            return;

        // The same entry point handles startup, manual retry and unexpected hub loss.
        connectionBusy = true;
        UnityEngine.Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginSocialHub();
        try
        {
            OnConnectionEvent?.Invoke(ConnectionState.Connecting);
            await ConnectToReturnDestinationAsync();
        }
        catch (Exception exception)
        {
            await TryResetAfterFailureAsync();
            SetHubFailure(exception);
        }
        finally
        {
            connectionBusy = false;
        }
    }

    public void RetrySocialHubConnection()
    {
        if (ExpectedMansionPlayerIds != null || quitting || connectionBusy)
            return;
        QuickJoinOrCreateSession();
    }

    private async Task ConnectToAvailableHubAsync()
    {
        hubDeadline = Time.realtimeSinceStartup + Mathf.Max(10f, hubConnectionBudgetSeconds);
        ConnectionFailureMessage = null;
        SetHubStage("Preparing your connection...");
        EnsureNoRetiringOperation();
        await ResetConnectionAsync();
        ValidateNetworkManager();

        // Platform entitlement remains mandatory. Resolving it concurrently with
        // Unity sign-in reduces sequential startup work without bypassing it.
        SetHubStage("Signing in...");
        Task<string> platformName = MetaPlayerIdentity.GetUsernameAsync();
        ObserveFault(platformName);
        bool authenticated = await RunOwnedServiceCallAsync(
            _ => Authenticate(), RemainingHubBudget(10f), "authentication");
        if (!authenticated)
            throw new InvalidOperationException("Sign-in failed. Check your connection and try again.");

        string username = await RunOwnedServiceCallAsync(
            _ => platformName, RemainingHubBudget(16f), "platform verification");
        LocalPlayerId = AuthenticationService.Instance.PlayerId;
        LocalDisplayName = string.IsNullOrWhiteSpace(username)
            ? PlayerDisplayName.Resolve(LocalPlayerId, null) : username;
        SocialHubSceneName = HubScene;

        SetHubStage("Finding an available Social Hub...");
        var hubs = await FindAvailableHubsAsync();
        var memberships = await RunOwnedServiceCallAsync(
            _ => MultiplayerService.Instance.GetJoinedSessionIdsAsync(),
            RemainingHubBudget(querySeconds), "session membership");

        int attempts = 0;
        foreach (var hub in hubs)
        {
            if (attempts >= Mathf.Clamp(existingHubAttempts, 1, 5))
                break;
            if (IsHubExcluded(hub.Id))
                continue;
            attempts++;
            SetHubStage(attempts == 1 ? "Joining a Social Hub..." : "Trying another Social Hub...");
            try
            {
                currentSession = await JoinHubCandidateAsync(hub.Id, memberships.Contains(hub.Id));
                await FinishHubConnectionAsync();
                return;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[Hub Recovery] Candidate failed | Attempt: {attempts} | " +
                    $"Error: {DescribeError(exception)}");
                bool canTryAnother = CanTryAnotherHub(exception);
                if (canTryAnother)
                    excludedHubs[hub.Id] = Time.realtimeSinceStartup + 60f;
                await ResetConnectionAsync();
                if (!canTryAnother)
                    throw;
                // Membership may have disappeared while the directory was queried.
                // A fresh query on manual retry can join it normally next time.
            }
        }

        // Re-query once before creating: another player may have created a hub
        // during our search/join attempts. Never create a room after a query error.
        if (hubDeadline - Time.realtimeSinceStartup > querySeconds + RequestSpacingSeconds)
        {
            await Task.Delay(UnityEngine.Random.Range(150, 450), destroyCancellationToken);
            var freshHubs = await FindAvailableHubsAsync();
            var hub = freshHubs.FirstOrDefault(h => !IsHubExcluded(h.Id));
            if (hub != null)
            {
                try
                {
                    currentSession = await JoinHubCandidateAsync(hub.Id, memberships.Contains(hub.Id));
                    await FinishHubConnectionAsync();
                    return;
                }
                catch (Exception exception)
                {
                    bool canTryAnother = CanTryAnotherHub(exception);
                    if (canTryAnother)
                        excludedHubs[hub.Id] = Time.realtimeSinceStartup + 60f;
                    await ResetConnectionAsync();
                    if (!canTryAnother)
                        throw;
                }
            }
        }

        await ConnectToPublicHubPoolAsync(memberships);
    }

    private async Task ConnectToPublicHubPoolAsync(List<string> memberships)
    {
        // Discovery can be stale during simultaneous launches. A shared UUID
        // makes CreateOrJoin arbitrate that race instead of creating one random
        // session per client. Reuse the latest slot before advancing on full/
        // failed rooms; do not assume a newly observed slot is already full.
        int slot = await FindLatestPublicHubSlotAsync();
        Exception lastFailure = null;
        bool retriedThrottle = false;
        int attempts = 0;
        while (attempts < 3)
        {
            string id = BuildPublicHubSlotId(slot);
            if (IsHubExcluded(id))
            {
                slot = checked(slot + 1);
                continue;
            }
            attempts++;
            SetHubStage(attempts == 1 ? "Opening a Social Hub..." : "Trying another Social Hub...");
            bool reconnect = memberships.Contains(id);
            await PaceJoinAsync();
            try
            {
                var options = CreateHubOptions();
                options.SessionProperties["tt_hub_pool"] = new SessionProperty(
                    PublicHubPool, VisibilityPropertyOptions.Public, PropertyIndex.String4);
                options.SessionProperties["tt_hub_slot"] = new SessionProperty(
                    slot.ToString(CultureInfo.InvariantCulture), VisibilityPropertyOptions.Public, PropertyIndex.Number1);
                currentSession = await RunOwnedServiceCallAsync(
                    token => reconnect
                        ? MultiplayerService.Instance.ReconnectToSessionAsync(id, new ReconnectSessionOptions(), token)
                        : MultiplayerService.Instance.CreateOrJoinSessionAsync(id, options, token),
                    RemainingHubBudget(networkAttemptSeconds), "shared hub network", true);
                await FinishHubConnectionAsync();
                Debug.Log($"[Hub Pool] Ready | Slot: {slot} | Session: {currentSession.Id}");
                return;
            }
            catch (Exception exception)
            {
                lastFailure = exception;
                bool staleMembership = reconnect && exception is SessionException stale &&
                    (stale.Error == SessionError.NotInLobby || stale.Error == SessionError.SessionNotFound);
                bool throttled = exception is SessionException busy && busy.Error == SessionError.RateLimitExceeded;
                bool retryable = CanTryAnotherHub(exception);
                bool full = exception is SessionException && exception.Message != null &&
                    exception.Message.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0;
                if (retryable && !full)
                    excludedHubs[id] = Time.realtimeSinceStartup + 60f;
                await ResetConnectionAsync();
                if (staleMembership)
                {
                    memberships.Remove(id);
                    excludedHubs.Remove(id);
                    continue;
                }
                if (throttled && !retriedThrottle)
                {
                    retriedThrottle = true;
                    await Task.Delay(TimeSpan.FromSeconds(RemainingHubBudget(2f)), destroyCancellationToken);
                    continue;
                }
                if (!retryable)
                    throw;
                Debug.LogWarning($"[Hub Pool] Trying next slot | Slot: {slot} | {DescribeError(exception)}");
                slot = checked(slot + 1);
            }
        }
        throw lastFailure ?? new InvalidOperationException("No Social Hub could be joined. Please retry.");
    }

    private async Task<int> FindLatestPublicHubSlotAsync()
    {
        var options = new QuerySessionsOptions
        {
            Count = 1,
            FilterOptions = new List<FilterOption>
            {
                new(FilterField.StringIndex1, "hub", FilterOperation.Equal),
                new(FilterField.StringIndex3, NetworkCompatibility, FilterOperation.Equal),
                new(FilterField.StringIndex4, PublicHubPool, FilterOperation.Equal),
                new(FilterField.NumberIndex1, "0", FilterOperation.Greater)
            },
            SortOptions = new List<SortOption> { new(SortOrder.Descending, SortField.NumberIndex1) }
        };
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            await PaceQueryAsync();
            try
            {
                var page = await RunOwnedServiceCallAsync(
                    token => MultiplayerService.Instance.QuerySessionsAsync(options, token),
                    RemainingHubBudget(querySeconds), "shared hub directory");
                if (page.Sessions.Count == 0)
                    return 1;
                var properties = page.Sessions[0].Properties;
                if (properties != null && properties.TryGetValue("tt_hub_slot", out var value) &&
                    int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot) && slot > 0)
                    return slot;
                throw new InvalidOperationException("The hub directory returned an invalid room entry.");
            }
            catch (SessionException exception) when (attempt == 1 &&
                (exception.Error == SessionError.Unknown || exception.Error == SessionError.RateLimitExceeded))
            {
                await Task.Delay(TimeSpan.FromSeconds(RemainingHubBudget(1.5f)), destroyCancellationToken);
            }
        }
        throw new InvalidOperationException("The shared hub directory could not be read.");
    }

    private string BuildPublicHubSlotId(int slot)
    {
        string source = PublicHubPool + "|" + ServicesEnvironment + "|" + NetworkCompatibility + "|" +
            slot.ToString(CultureInfo.InvariantCulture);
        using var sha = SHA256.Create();
        byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(source));
        var id = new byte[16];
        Buffer.BlockCopy(digest, 0, id, 0, id.Length);
        return new Guid(id).ToString("D");
    }

    private async Task<ISession> JoinHubCandidateAsync(string id, bool reconnect)
    {
        bool retriedThrottle = false;
        while (true)
        {
            await PaceJoinAsync();
            try
            {
                return await RunOwnedServiceCallAsync(
                    token => reconnect
                        ? MultiplayerService.Instance.ReconnectToSessionAsync(
                            id, new ReconnectSessionOptions(), token)
                        : MultiplayerService.Instance.JoinSessionByIdAsync(
                            id, new JoinSessionOptions(), token),
                    RemainingHubBudget(networkAttemptSeconds), "hub network", true);
            }
            catch (SessionException exception) when (reconnect &&
                (exception.Error == SessionError.NotInLobby || exception.Error == SessionError.SessionNotFound))
            {
                // An old membership is not proof that we can still reconnect.
                // Join the same destination normally; never recreate it by ID.
                await ResetConnectionAsync();
                reconnect = false;
            }
            catch (SessionException exception) when (!retriedThrottle &&
                exception.Error == SessionError.RateLimitExceeded)
            {
                retriedThrottle = true;
                SetHubStage("The service is busy. Retrying shortly...");
                float delay = RemainingHubBudget(2f);
                await Task.Delay(TimeSpan.FromSeconds(delay), destroyCancellationToken);
            }
        }
    }

    private SessionOptions CreateHubOptions()
    {
        return new SessionOptions
        {
            Name = "SocialHub",
            MaxPlayers = Mathf.Clamp(maxPlayer, 1, 30),
            IsPrivate = false,
            SessionProperties = new Dictionary<string, SessionProperty>
            {
                { "tt_game", new SessionProperty("hub", VisibilityPropertyOptions.Public, PropertyIndex.String1) },
                { "tt_protocol", new SessionProperty(NetworkCompatibility, VisibilityPropertyOptions.Public, PropertyIndex.String3) },
                { "tt_scene", new SessionProperty(HubScene, VisibilityPropertyOptions.Public) }
            }
        }.WithDistributedAuthorityNetwork();
    }

    private async Task<List<ISessionInfo>> FindAvailableHubsAsync()
    {
        var found = new Dictionary<string, ISessionInfo>();
        string continuation = null;
        var seenTokens = new HashSet<string>();
        do
        {
            await PaceQueryAsync();
            var options = new QuerySessionsOptions
            {
                Count = 100,
                ContinuationToken = continuation,
                FilterOptions = new List<FilterOption>
                {
                    new(FilterField.StringIndex1, "hub", FilterOperation.Equal),
                    new(FilterField.StringIndex3, NetworkCompatibility, FilterOperation.Equal),
                    new(FilterField.AvailableSlots, "0", FilterOperation.Greater),
                    new(FilterField.IsLocked, "false", FilterOperation.Equal),
                    new(FilterField.HasPassword, "false", FilterOperation.Equal)
                },
                SortOptions = new List<SortOption>
                {
                    new(SortOrder.Ascending, SortField.AvailableSlots),
                    new(SortOrder.Ascending, SortField.CreationTime)
                }
            };
            QuerySessionsResults page;
            try
            {
                page = await RunOwnedServiceCallAsync(
                    token => MultiplayerService.Instance.QuerySessionsAsync(options, token),
                    RemainingHubBudget(querySeconds), "hub discovery");
            }
            catch (SessionException exception) when (
                exception.Error == SessionError.RateLimitExceeded || exception.Error == SessionError.Unknown)
            {
                // One paced retry for transient directory/service errors. An
                // unsuccessful query must never be treated as an empty directory.
                SetHubStage("Checking available Social Hubs again...");
                await Task.Delay(TimeSpan.FromSeconds(RemainingHubBudget(1.5f)), destroyCancellationToken);
                await PaceQueryAsync();
                page = await RunOwnedServiceCallAsync(
                    token => MultiplayerService.Instance.QuerySessionsAsync(options, token),
                    RemainingHubBudget(querySeconds), "hub discovery retry");
            }
            foreach (var hub in page.Sessions)
            {
                if (hub.AvailableSlots > 0 && !hub.IsLocked && !hub.HasPassword &&
                    hub.Properties != null &&
                    hub.Properties.TryGetValue("tt_game", out var kind) && kind.Value == "hub" &&
                    hub.Properties.TryGetValue("tt_protocol", out var protocol) && protocol.Value == NetworkCompatibility)
                    found[hub.Id] = hub;
            }
            continuation = page.ContinuationToken;
            if (page.Sessions.Count == 0 || string.IsNullOrEmpty(continuation) ||
                !seenTokens.Add(continuation))
                break;
            // Bound directory work so discovering a very large population does
            // not consume the player's entire connection budget.
            if (found.Count >= 300)
                break;
        } while (true);

        return found.Values
            .OrderByDescending(h => h.MaxPlayers - h.AvailableSlots)
            .ThenBy(h => h.Created)
            .ThenBy(h => h.Id, StringComparer.Ordinal)
            .ToList();
    }

    private async Task FinishHubConnectionAsync()
    {
        SetHubStage("Preparing your player...");
        var session = currentSession;
        if (session == null)
            throw new InvalidOperationException("The Social Hub session is missing.");
        float deadline = Time.realtimeSinceStartup + RemainingHubBudget(networkAttemptSeconds);
        while (true)
        {
            ThrowIfStopped();
            var network = NetworkManager.Singleton;
            var player = network != null ? network.LocalClient?.PlayerObject : null;
            if (network != null && network.IsConnectedClient && !network.ShutdownInProgress &&
                player != null && player.IsSpawned && session.IsMember)
            {
                await Task.Yield();
                ThrowIfStopped();
                if (currentSession == session && network != null && network.IsConnectedClient &&
                    !network.ShutdownInProgress && player != null && player.IsSpawned)
                    break;
            }
            if (network == null || !network.isActiveAndEnabled ||
                network.ShutdownInProgress || session.State == SessionState.Deleted ||
                !session.IsMember)
                throw new InvalidOperationException("The hub connection ended before your player was ready.");
            if (Time.realtimeSinceStartup >= deadline)
                throw new TimeoutException("Your player did not become ready in time.");
            await Task.Yield();
        }
        sessionReady = socialHubSession = true;
        hubDisconnectedSince = -1f;
        HubConnectionStatus = null;
        ConnectionFailureMessage = null;
        Debug.Log($"[Hub Ready] Session: {session.Id} | Members: {session.PlayerCount}/{session.MaxPlayers} | " +
            $"Environment: {ServicesEnvironment} | Compatibility: {NetworkCompatibility}");
        OnConnectionEvent?.Invoke(ConnectionState.Success);
        UnityEngine.Object.FindFirstObjectByType<ArenaStartPresentation>()?.CompleteSocialHub();
        _ = GetComponent<GameVoiceChat>().JoinSessionAsync(session.Id, LocalDisplayName);
    }

    private bool IsHubExcluded(string id)
    {
        return excludedHubs.TryGetValue(id, out float until) && Time.realtimeSinceStartup < until;
    }

    private static bool CanTryAnotherHub(Exception exception)
    {
        if (exception is OperationCanceledException)
            return false;
        if (exception is SessionException session)
        {
            // Local configuration, authorization and service throttling failures
            // are not repaired by creating more rooms.
            switch (session.Error)
            {
                case SessionError.NotAuthorized:
                case SessionError.Forbidden:
                case SessionError.RateLimitExceeded:
                case SessionError.NetworkManagerNotInitialized:
                case SessionError.InvalidNetworkConfig:
                case SessionError.InvalidCreateSessionOptions:
                case SessionError.InvalidParameter:
                case SessionError.MissingAssembly:
                case SessionError.TransportComponentMissing:
                case SessionError.TransportInvalid:
                case SessionError.SessionTypeAlreadyExists:
                    return false;
            }
        }
        return exception is SessionException || exception is TimeoutException || exception is InvalidOperationException;
    }

    private async Task PaceQueryAsync()
    {
        await PaceAsync(nextQueryTime);
        nextQueryTime = Time.realtimeSinceStartup + RequestSpacingSeconds;
    }

    private async Task PaceJoinAsync()
    {
        await PaceAsync(nextJoinTime);
        nextJoinTime = Time.realtimeSinceStartup + RequestSpacingSeconds;
    }

    private async Task PaceAsync(float nextTime)
    {
        ThrowIfStopped();
        float delay = nextTime - Time.realtimeSinceStartup;
        if (delay > 0f)
            await Task.Delay(TimeSpan.FromSeconds(delay), destroyCancellationToken);
        ThrowIfStopped();
    }

    private float RemainingHubBudget(float maximum)
    {
        ThrowIfStopped();
        float remaining = hubDeadline - Time.realtimeSinceStartup;
        if (remaining <= 0f)
            throw new TimeoutException("The Social Hub connection timed out. Please try again.");
        return Mathf.Min(maximum, remaining);
    }

    private void ValidateNetworkManager()
    {
        var network = NetworkManager.Singleton;
        if (network == null || !network.isActiveAndEnabled ||
            network.NetworkConfig == null || network.NetworkConfig.NetworkTransport == null)
            throw new InvalidOperationException("The game's network setup is unavailable. Restart the game.");
    }

    private void ThrowIfStopped()
    {
        if (this == null || !Application.isPlaying || quitting)
            throw new OperationCanceledException("Connection work stopped.");
        destroyCancellationToken.ThrowIfCancellationRequested();
        Application.exitCancellationToken.ThrowIfCancellationRequested();
    }

    private void EnsureNoRetiringOperation()
    {
        ThrowIfStopped();
        if (!retiringOperation.IsCompleted)
            throw new InvalidOperationException("The previous connection is still closing. Please wait briefly and retry.");
    }

    // A timeout requests real SDK cancellation. If the SDK needs longer to settle,
    // retain exclusive ownership until its result is observed and cleaned up.
    // A late join must never become the current session or race a new attempt.
    private async Task<T> RunOwnedServiceCallAsync<T>(
        Func<CancellationToken, Task<T>> start, float seconds, string stage,
        bool changesNetwork = false)
    {
        EnsureNoRetiringOperation();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            destroyCancellationToken, Application.exitCancellationToken);
        Task<T> operation;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            operation = start(cancellation.Token);
        }
        catch
        {
            cancellation.Dispose();
            throw;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            destroyCancellationToken, Application.exitCancellationToken);
        if (await Task.WhenAny(operation, Task.Delay(TimeSpan.FromSeconds(Math.Max(0.05f, seconds)),
                timeout.Token)) == operation)
        {
            timeout.Cancel();
            try
            {
                return await operation;
            }
            finally
            {
                cancellation.Dispose();
                Debug.Log($"[Connection Stage] {stage} | {timer.ElapsedMilliseconds} ms");
            }
        }

        cancellation.Cancel();
        retiringOperation = RetireOperationAsync(operation, cancellation, changesNetwork);
        Debug.LogWarning($"[Connection Stage] {stage} timed out | {timer.ElapsedMilliseconds} ms | " +
            "Cancellation requested; overlapping operations are blocked.");
        ThrowIfStopped();
        throw new TimeoutException($"The {stage} step took too long. Please try again.");
    }

    private async Task RetireOperationAsync<T>(Task<T> operation,
        CancellationTokenSource cancellation, bool changesNetwork)
    {
        try
        {
            T result = await operation;
            if (result is ISession lateSession)
            {
                try { await lateSession.LeaveAsync(); }
                catch (Exception exception) { Debug.LogWarning($"[Connection Cleanup] Late session leave: {DescribeError(exception)}"); }
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[Connection Cleanup] Retired operation: {DescribeError(exception)}");
        }
        finally
        {
            cancellation.Dispose();
        }
        if (changesNetwork && this != null && Application.isPlaying)
        {
            try { await StopLocalNetworkAsync(); }
            catch (Exception exception) { Debug.LogWarning($"[Connection Cleanup] {DescribeError(exception)}"); }
        }
    }

    private async Task ResetConnectionAsync()
    {
        EnsureNoRetiringOperation();
        sessionReady = socialHubSession = false;
        hubDisconnectedSince = -1f;
        var session = currentSession ?? unreleasedSession;
        currentSession = null;
        unreleasedSession = null;
        _ = GetComponent<GameVoiceChat>().LeaveSessionAsync();
        try
        {
            if (session != null)
            {
                await RunOwnedServiceCallAsync(async _ =>
                {
                    await session.LeaveAsync();
                    return true;
                }, cleanupSeconds, "session leave", true);
            }
        }
        catch (Exception exception)
        {
            // Even a deleted/expired remote session must not skip local shutdown.
            unreleasedSession = session;
            Debug.LogWarning($"[Connection Cleanup] Session leave: {DescribeError(exception)}");
            if (!retiringOperation.IsCompleted)
                throw;
        }
        await StopLocalNetworkAsync();
    }

    private async Task StopLocalNetworkAsync()
    {
        var network = NetworkManager.Singleton;
        if (network != null && !network.ShutdownInProgress && (network.IsListening || network.IsClient))
            network.Shutdown();
        float deadline = Time.realtimeSinceStartup + Mathf.Max(2f, cleanupSeconds);
        while (network != null && (network.IsListening || network.ShutdownInProgress))
        {
            ThrowIfStopped();
            if (Time.realtimeSinceStartup >= deadline)
                throw new TimeoutException("The previous network connection has not closed. Please retry.");
            await Task.Yield();
        }
        await Task.Yield();
    }

    private async Task TryResetAfterFailureAsync()
    {
        sessionReady = false;
        if (this == null || !Application.isPlaying || quitting || !retiringOperation.IsCompleted)
            return;
        try { await ResetConnectionAsync(); }
        catch (Exception exception) { Debug.LogWarning($"[Connection Cleanup] {DescribeError(exception)}"); }
    }

    public Task<bool> Authenticate()
    {
        if (authenticationTask == null || authenticationTask.IsCompleted)
            authenticationTask = AuthenticateCoreAsync();
        return authenticationTask;
    }

    private async Task<bool> AuthenticateCoreAsync()
    {
        try
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
                options.SetEnvironmentName(ServicesEnvironment);
#if UNITY_EDITOR
                if (Application.dataPath.EndsWith("_clone_0/Assets", StringComparison.Ordinal))
                    options.SetProfile("parrelsync_clone_0");
#endif
                await UnityServices.InitializeAsync(options);
            }
            ThrowIfStopped();
            var authentication = AuthenticationService.Instance;
            if (!authentication.IsAuthorized)
            {
                // Retain the cached session token and anonymous player's identity.
                if (authentication.IsSignedIn)
                    authentication.SignOut();
                await authentication.SignInAnonymouslyAsync();
            }
            ThrowIfStopped();
            if (!authentication.IsAuthorized)
                return false;
            if (ServicesEnvironment == "dev")
                _ = CloudPlayerProgression.LoadOnceAsync();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[Connection Authentication] {DescribeError(exception)}");
            return false;
        }
    }

    private void SetHubStage(string message)
    {
        HubConnectionStatus = message;
        UnityEngine.Object.FindFirstObjectByType<ArenaStartPresentation>()?.SetHubConnectionStatus(message);
    }

    private void SetHubFailure(Exception exception)
    {
        if (this == null || !Application.isPlaying || quitting)
            return;
        ConnectionFailureMessage = exception is TimeoutException
            ? "Connecting took too long."
            : "Couldn't connect to the Social Hub.";
        if (!retiringOperation.IsCompleted)
            ConnectionFailureMessage = "The connection timed out and is still closing.";
        else if (exception is SessionException session && session.Error == SessionError.RateLimitExceeded)
            ConnectionFailureMessage = "Online services are busy. Please retry shortly.";
        else if (exception is SessionException stale && stale.Error == SessionError.SessionTypeAlreadyExists)
            ConnectionFailureMessage = "The previous session could not close. Please restart the game.";
        HubConnectionStatus = null;
        var network = NetworkManager.Singleton;
        Debug.LogWarning($"[Hub Failed] {DescribeError(exception)} | " +
            $"Manager active: {network != null && network.isActiveAndEnabled} | " +
            $"Listening: {network != null && network.IsListening} | " +
            $"Connected: {network != null && network.IsConnectedClient} | " +
            $"Shutdown: {network != null && network.ShutdownInProgress}");
        UnityEngine.Object.FindFirstObjectByType<ArenaStartPresentation>()?.ShowFailure();
        OnConnectionEvent?.Invoke(ConnectionState.Failed);
    }

    private static string DescribeError(Exception exception)
    {
        string description = exception is SessionException session
            ? $"{session.Error}: {session.Message}"
            : $"{exception.GetType().Name}: {exception.Message}";
        return exception.InnerException == null ? description
            : description + " | Cause: " + exception.InnerException.Message;
    }

    private static void ObserveFault(Task operation)
    {
        _ = operation.ContinueWith(task => { _ = task.Exception; },
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private void Update()
    {
        MaintainGroupArrivalWindow();
        // Arena interruption/return remains owned by ArenaStartPresentation.
        // Recover an unexpected hub loss once; a failed recovery shows Retry
        // instead of launching an endless background loop.
        if (!sessionReady || !socialHubSession || connectionBusy || arenaSearchBusy ||
            quitting || !Application.isFocused || SceneManager.GetActiveScene().name != HubScene)
            return;
        if (HasReadySession)
        {
            hubDisconnectedSince = -1f;
            return;
        }
        if (hubDisconnectedSince < 0f)
            hubDisconnectedSince = Time.realtimeSinceStartup;
        if (Time.realtimeSinceStartup - hubDisconnectedSince >= 1f)
        {
            sessionReady = false;
            Debug.LogWarning("[Hub Recovery] Connection lost. Starting one controlled recovery.");
            QuickJoinOrCreateSession();
        }
    }
}
