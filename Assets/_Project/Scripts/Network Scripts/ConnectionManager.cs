using UnityEngine;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using System.Threading.Tasks;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using Unity.Services.Core.Environments;

[RequireComponent(typeof(GameVoiceChat))]
public partial class ConnectionManager : MonoBehaviour
{
#if UNITY_EDITOR || TT_TEST_ENV
    private const string ServicesEnvironment = "dev";
#else
    private const string ServicesEnvironment = "production";
#endif

    public static string ActiveServicesEnvironment => ServicesEnvironment;

    private bool connectionBusy;
    private bool quitting;
    public bool IsQuitting => quitting;
    private bool arenaSearchBusy;
    [Tooltip("Maximum players in public Social Hubs. Reunion hubs also need space for the arena group. Test increases on Quest.")]
    [Range(1, 30)] public int maxPlayer = 10;
    private ISession currentSession;
    public ISession CurrentSession => HasReadySession ? currentSession : null;
    public bool IsBusy => connectionBusy || !retiringOperation.IsCompleted;
    public string[] ExpectedMansionPlayerIds { get; private set; }
    public int ArenaMinimumPlayers { get; private set; } = 2;
    public string SocialHubSceneName { get; private set; }
    public string LocalPlayerId { get; private set; }
    public string LocalDisplayName { get; private set; } = "Gunner";

    public enum ConnectionState { Connecting, Failed, Success, Disconnecting, Disconnected }
    public UnityEvent<ConnectionState> OnConnectionEvent = new();

    public async Task TravelToMansionAsync(
        string mansionSessionId,
        string sceneName,
        int spawnIndex,
        string[] expectedPlayerIds,
        int minimumPlayers = 2,
        bool joinExisting = false,
        string creatorId = null,
        string creatorName = null)
    {
        if (IsBusy || !IsInSocialHub)
        {
            throw new System.InvalidOperationException(
                "The connection is busy or no hub session is active.");
        }

        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            throw new System.InvalidOperationException(
                $"Scene '{sceneName}' is missing from the enabled Scene List.");
        }

        if (expectedPlayerIds == null || expectedPlayerIds.Length == 0)
        {
            throw new System.InvalidOperationException(
                "The mansion's expected player list is missing.");
        }

        SocialHubSceneName = SceneManager.GetActiveScene().name;

        ClearMatchReturnRoute();

        ExpectedMansionPlayerIds = (string[])expectedPlayerIds.Clone();
        ArenaMinimumPlayers = Mathf.Clamp(minimumPlayers, 1, 10);

        connectionBusy = true;
        Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginArena();

        try
        {
            Debug.Log("[Mansion] Leaving SocialHub.");

            OnConnectionEvent?.Invoke(ConnectionState.Disconnecting);

            await ResetConnectionAsync();

            OnConnectionEvent?.Invoke(ConnectionState.Connecting);

            Debug.Log($"[Mansion] Loading scene: {sceneName}");

            var loading = SceneManager.LoadSceneAsync(
                sceneName, LoadSceneMode.Single);

            if (loading == null)
            {
                throw new System.InvalidOperationException(
                    $"Could not load scene '{sceneName}'.");
            }

            while (!loading.isDone)
            {
                await Task.Yield();
            }

            if (VRRigReferences.Instance == null)
            {
                throw new System.InvalidOperationException(
                    "The local VR rig did not survive the scene change.");
            }

            var mansionSpawns = UnityEngine.Object.FindFirstObjectByType<MansionSpawnPoints>();

            if (mansionSpawns == null ||
                mansionSpawns.spawnPoints == null ||
                spawnIndex < 0 ||
                spawnIndex >= mansionSpawns.spawnPoints.Length ||
                mansionSpawns.spawnPoints[spawnIndex] == null)
            {
                throw new System.InvalidOperationException(
                    $"Mansion spawn point {spawnIndex} is missing or invalid.");
            }

            Transform spawn = mansionSpawns.spawnPoints[spawnIndex];

            VRRigReferences.Instance.transform.root.SetPositionAndRotation(
                spawn.position,
                spawn.rotation);

            string arenaName = string.IsNullOrWhiteSpace(creatorName) ? "Public Arena" : $"{creatorName}'s Arena";

            var options = new SessionOptions
            {
                Name = arenaName,
                MaxPlayers = 10,
                IsPrivate = false,
                SessionProperties =
        new System.Collections.Generic.Dictionary<string, SessionProperty>
        {
            {
                "tt_protocol",
                new SessionProperty(NetworkCompatibility, VisibilityPropertyOptions.Public, PropertyIndex.String3)
            },
            {
                "tt_game",
                new SessionProperty(
                    "arena",
                    VisibilityPropertyOptions.Public,
                    PropertyIndex.String1)
            },
            {
                "tt_scene",
                new SessionProperty(
                    sceneName, VisibilityPropertyOptions.Public)
            },
            {
                "tt_state",
                new SessionProperty(
                    "preparing",
                    VisibilityPropertyOptions.Public,
                    PropertyIndex.String2)
            },
            {
                "tt_creator_id",
                new SessionProperty(
                    creatorId ?? "",
                    VisibilityPropertyOptions.Public)
            },
            {
                "tt_creator_name",
                new SessionProperty(
                    creatorName ?? "",
                    VisibilityPropertyOptions.Public)
},
            },
            }.WithDistributedAuthorityNetwork();

            var beforeJoin = Unity.Netcode.NetworkManager.Singleton;

            Debug.Log(
                $"[Mansion-NGO] Before join | " +
                $"Manager: {(beforeJoin != null ? beforeJoin.GetEntityId() : 0)} | " +
                $"Listening: {beforeJoin != null && beforeJoin.IsListening} | " +
                $"Shutting down: {beforeJoin != null && beforeJoin.ShutdownInProgress}");

            // A coordinated arena always keeps its exact destination ID.
            // Hub fallback must never create a different arena for this group.
            await PaceJoinAsync();
            currentSession = await RunOwnedServiceCallAsync(
                token => joinExisting
                    ? MultiplayerService.Instance.JoinSessionByIdAsync(
                        mansionSessionId, new JoinSessionOptions(), token)
                    : MultiplayerService.Instance.CreateOrJoinSessionAsync(
                        mansionSessionId, options, token),
                networkAttemptSeconds, "arena network", true);

            CaptureMatchReturnRoute(currentSession);

            var afterJoin = Unity.Netcode.NetworkManager.Singleton;

            Debug.Log(
                $"[Mansion-NGO] Join returned | Session: {currentSession.Id} | " +
                $"Manager: {(afterJoin != null ? afterJoin.GetEntityId() : 0)} | " +
                $"Active: {afterJoin != null && afterJoin.isActiveAndEnabled} | " +
                $"Listening: {afterJoin != null && afterJoin.IsListening} | " +
                $"Connected: {afterJoin != null && afterJoin.IsConnectedClient} | " +
                $"Shutting down: {afterJoin != null && afterJoin.ShutdownInProgress}");

            Debug.Log(
                $"[Mansion] Connected | Scene: {sceneName} | " +
                $"Session: {currentSession.Id}");

            // Wait for the local network player and publish arena readiness.
            await ReportMansionReadyAsync();

            var controllers =
    Object.FindObjectsByType<MansionMatchController>(
        FindObjectsSortMode.None);

            Debug.Log(
                $"[Arena Join Check] Session: {currentSession.Id} | " +
                $"Joining existing: {joinExisting} | " +
                $"Controllers found: {controllers.Length}");

            foreach (var controller in controllers)
            {
                Debug.Log(
                    $"[Arena Join Check] Controller: {controller.name} | " +
                    $"Spawned: {controller.IsSpawned} | " +
                    $"Object: {controller.NetworkObjectId} | " +
                    $"Owner: {controller.OwnerClientId} | " +
                    $"Local owner: {controller.IsOwner} | " +
                    $"Phase: {controller.CurrentPhase}",
                    controller);
            }

            sessionReady = true;
            OnConnectionEvent?.Invoke(ConnectionState.Success);

            // Start voice without holding up arena loading.
            _ = GetComponent<GameVoiceChat>().JoinSessionAsync(
                currentSession.Id, LocalDisplayName);
        }
        catch
        {
            await TryResetAfterFailureAsync();
            Object.FindFirstObjectByType<ArenaStartPresentation>()?.ShowFailure();
            OnConnectionEvent?.Invoke(ConnectionState.Failed);
            throw;
        }
        finally
        {
            connectionBusy = false;
        }
    }

    public async Task AcknowledgeMatchFinishedAsync()
    {
        var session = currentSession;

        if (session == null || !session.IsMember || IsBusy)
        {
            Debug.LogWarning("[Match] Finish acknowledgement skipped: session is no longer active.");
            return;
        }

        try
        {
            session.CurrentPlayer.SetProperty(
                "match_finished_ack",
                new PlayerProperty(session.Id, VisibilityPropertyOptions.Member));
            await session.SaveCurrentPlayerDataAsync();
        }
        catch (SessionException exception) when (currentSession != session ||
            !session.IsMember || exception.Error == SessionError.NotInLobby ||
            exception.Error == SessionError.SessionNotFound || exception.Error == SessionError.SessionDeleted)
        {
            Debug.LogWarning("[Match] Session ended before the finish acknowledgement was saved.");
            return;
        }

        Debug.Log(
            $"[Match] Finish acknowledged | " +
            $"Player: {LocalPlayerId}");
    }

    public async Task ReturnToSocialHubAsync(bool returnWithMatchGroup = false)
    {
        // The application is closing; do not reconnect to the hub.
        if (quitting)
            return;

        if (IsBusy)
        {
            throw new System.InvalidOperationException(
                "The connection is busy.");
        }

        if (returnWithMatchGroup)
            PrepareMatchGroupReturn();

        if (string.IsNullOrEmpty(SocialHubSceneName) ||
            !Application.CanStreamedLevelBeLoaded(SocialHubSceneName))
        {
            throw new System.InvalidOperationException(
                "The saved SocialHub scene is missing from the Scene List.");
        }

        connectionBusy = true;
        Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginReturn();

        try
        {
            OnConnectionEvent?.Invoke(ConnectionState.Disconnecting);

            Debug.Log("[Hub] Leaving mansion.");

            await ResetConnectionAsync();

            OnConnectionEvent?.Invoke(ConnectionState.Connecting);

            var loading = SceneManager.LoadSceneAsync(
                SocialHubSceneName,
                LoadSceneMode.Single);

            if (loading == null)
            {
                throw new System.InvalidOperationException(
                    "Could not load SocialHub.");
            }

            while (!loading.isDone)
                await Task.Yield();

            // Allow scene initialization and duplicate removal to finish.
            await Task.Yield();

            var returnPoint =
                UnityEngine.Object.FindFirstObjectByType<SocialHubReturnPoint>();

            if (returnPoint == null || VRRigReferences.Instance == null)
            {
                throw new System.InvalidOperationException(
                    "The hub return point or surviving VR rig is missing.");
            }

            var rig = VRRigReferences.Instance;
            Transform rigRoot = rig.transform.root;

            rigRoot.SetPositionAndRotation(
                returnPoint.transform.position,
                returnPoint.transform.rotation);

            // Place the player's head above the return point,
            // accounting for its horizontal offset inside the rig.
            Vector3 horizontalOffset = rig.head.position - rigRoot.position;
            horizontalOffset.y = 0f;

            rigRoot.position -= horizontalOffset;

            ExpectedMansionPlayerIds = null;
            Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginSocialHub();

            await ConnectToReturnDestinationAsync();
        }
        catch (System.Exception exception)
        {
            await TryResetAfterFailureAsync();
            SetHubFailure(exception);
            throw;
        }
        finally
        {
            connectionBusy = false;
        }
    }

    private async Task ReportMansionReadyAsync()
    {
        var session = currentSession;

        if (session == null)
            throw new System.InvalidOperationException(
                "The mansion session is missing.");

        float deadline = Time.realtimeSinceStartup + networkAttemptSeconds;

        while (true)
        {
            if (!Application.isPlaying || this == null)
            {
                throw new System.OperationCanceledException(
                    "Arena connection stopped.");
            }

            if (currentSession != session)
            {
                throw new System.OperationCanceledException(
                    "The arena session changed while connecting.");
            }

            var network = Unity.Netcode.NetworkManager.Singleton;

            if (!session.IsMember || network == null || !network.isActiveAndEnabled || network.ShutdownInProgress)
                throw new System.InvalidOperationException("The arena connection ended before player readiness.");

            if (network != null &&
                network.IsConnectedClient &&
                network.LocalClient != null &&
                network.LocalClient.PlayerObject != null &&
                network.LocalClient.PlayerObject.IsSpawned)
            {
                break;
            }

            if (Time.realtimeSinceStartup >= deadline)
            {
                throw new System.TimeoutException(
                    $"Mansion readiness timed out | " +
                    $"Session: {session.Id} | " +
                    $"Listening: {network != null && network.IsListening} | " +
                    $"Connected: {network != null && network.IsConnectedClient} | " +
                    $"Local client exists: {network != null && network.LocalClient != null} | " +
                    $"Player object exists: {network != null && network.LocalClient != null && network.LocalClient.PlayerObject != null} | " +
                    $"Player spawned: {network != null && network.LocalClient != null && network.LocalClient.PlayerObject != null && network.LocalClient.PlayerObject.IsSpawned}");
            }

            await Task.Yield();
        }

        session.CurrentPlayer.SetProperty(
            "mansion_ready",
            new PlayerProperty(
                session.Id,
                VisibilityPropertyOptions.Member));

        await session.SaveCurrentPlayerDataAsync();

        Debug.Log(
            $"[Match] Spawn ready | Player: {session.CurrentPlayer.Id} | " +
            $"Session: {session.Id}");
    }

    public async Task QuitGameAsync()
    {
        if (quitting)
            return;

        if (this == null || !Application.isPlaying)
            return;

        var travel = GetComponent<MansionTravelManager>();

        // Do not compete with an active join, departure or return.
        if (IsBusy ||
            arenaSearchBusy ||
            (travel != null && travel.IsPreparing))
        {
            throw new System.InvalidOperationException(
                "Please wait for the current connection or game preparation " +
                "to finish, then try leaving again.");
        }

        // Quitting is terminal: keep other connection operations blocked.
        quitting = true;
        connectionBusy = true;

        var session = currentSession;

        // Stop other scripts from treating this session as available.
        currentSession = null;

        Debug.Log("[Quit] Leaving voice and multiplayer.");

        Task cleanup = CleanupForQuitAsync(session);

        // Give cleanup time to finish without trapping the player indefinitely.
        Task completed = await Task.WhenAny(
            cleanup,
            Task.Delay(15000));

        if (completed == cleanup)
        {
            await cleanup;
        }
        else
        {
            // This does not cancel cleanup. We are closing the application,
            // and will not start another connection operation.
            Debug.LogWarning(
                "[Quit] Cleanup exceeded 15 seconds. " +
                "Closing with best-effort cleanup.");
        }

        if (this == null || !Application.isPlaying)
            return;

        // LeaveAsync normally stops NGO. Stop any remaining local connection.
        var network = Unity.Netcode.NetworkManager.Singleton;

        if (network != null &&
            network.IsListening &&
            !network.ShutdownInProgress)
        {
            network.Shutdown();
        }

        float deadline = Time.realtimeSinceStartup + 3f;

        while (network != null &&
               (network.IsListening || network.ShutdownInProgress) &&
               Time.realtimeSinceStartup < deadline)
        {
            if (this == null || !Application.isPlaying)
                return;

            await Task.Yield();
        }

        Debug.Log("[Quit] Closing Triple Threat VR.");

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private async Task CleanupForQuitAsync(ISession session)
    {
        // Start both independently so voice cannot delay the session leave.
        Task voiceCleanup =
            GetComponent<GameVoiceChat>().LeaveSessionAsync();

        try
        {
            if (session != null)
            {
                await session.LeaveAsync();
                Debug.Log("[Quit] Multiplayer session left.");
            }
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning(
                $"[Quit] Session leave failed: {exception.Message}");
        }

        try
        {
            await voiceCleanup;
            Debug.Log("[Quit] Voice cleanup finished.");
        }
        catch (System.Exception exception)
        {
            Debug.LogWarning(
                $"[Quit] Voice cleanup failed: {exception.Message}");
        }
    }
    public async void Disconnect()
    {
        if (IsBusy || arenaSearchBusy || currentSession == null)
            return;

        connectionBusy = true;
        try
        {
            OnConnectionEvent?.Invoke(ConnectionState.Disconnecting);
            await ResetConnectionAsync();
            OnConnectionEvent?.Invoke(ConnectionState.Disconnected);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
            OnConnectionEvent?.Invoke(ConnectionState.Failed);
        }
        finally
        {
            connectionBusy = false;
        }
    }

    public async Task JoinRunningArenaAsync(string arenaId)
    {
        if (IsBusy || arenaSearchBusy || !HasReadySession)
        {
            throw new System.InvalidOperationException(
                "Wait for the current connection or search to finish.");
        }

        if (!IsInSocialHub)
        {
            throw new System.InvalidOperationException(
                "Join an arena from the Social Hub.");
        }

        if (string.IsNullOrWhiteSpace(arenaId) ||
            string.IsNullOrWhiteSpace(LocalPlayerId))
        {
            throw new System.InvalidOperationException(
                "The arena or local player ID is missing.");
        }

        var hub = currentSession;
        arenaSearchBusy = true;

        try
        {
            // Check again: availability may have changed since Refresh.
            var options = new QuerySessionsOptions
            {
                FilterOptions =
                    new System.Collections.Generic.List<FilterOption>
                    {
                    new FilterOption(FilterField.StringIndex3, NetworkCompatibility, FilterOperation.Equal),
                    new FilterOption(
                        FilterField.StringIndex1,
                        "arena",
                        FilterOperation.Equal),

                    new FilterOption(
                        FilterField.StringIndex2,
                        "playing",
                        FilterOperation.Equal)
                    }
            };

            await PaceQueryAsync();
            var results = await RunOwnedServiceCallAsync(
                token => MultiplayerService.Instance.QuerySessionsAsync(options, token),
                querySeconds, "arena discovery");

            if (this == null || !Application.isPlaying)
                return;

            if (currentSession != hub || connectionBusy)
            {
                throw new System.InvalidOperationException(
                    "The connection changed. Refresh the arena list.");
            }

            bool available = false;

            foreach (var arena in results.Sessions)
            {
                if (arena.Id == arenaId &&
                    !arena.IsLocked &&
                    !arena.HasPassword &&
                    arena.AvailableSlots > 0)
                {
                    available = true;
                    break;
                }
            }

            if (!available)
            {
                throw new System.InvalidOperationException(
                    "That arena is no longer available. Refresh the list.");
            }

            // The mansion currently has ten spawn markers.
            int spawnIndex = UnityEngine.Random.Range(0, 10);

            await TravelToMansionAsync(
                arenaId,
                "ZombieMansionLevel01",
                spawnIndex,
                new string[] { LocalPlayerId },
                minimumPlayers: 2,
                joinExisting: true);
        }
        finally
        {
            arenaSearchBusy = false;
        }
    }

    public event System.Action ArenaSearchStarted;

    public event System.Action<string, string, int, int> ArenaFound;

    public event System.Action<string> ArenaSearchFinished;

    [ContextMenu("Test / Find Running Arenas")]
    public async void FindRunningArenas()
    {
        if (!Application.isPlaying ||
            IsBusy ||
            arenaSearchBusy ||
            !IsInSocialHub)
        {
            Debug.LogWarning(
                "[Arena Search] Connect to the Social Hub first " +
                "and wait for connection work to finish.");
            return;
        }

        if (SceneManager.GetActiveScene().name == "ZombieMansionLevel01")
        {
            Debug.LogWarning("[Arena Search] Run this from the Social Hub.");
            return;
        }

        var hub = currentSession;
        arenaSearchBusy = true;
        ArenaSearchStarted?.Invoke();

        try
        {
            var options = new QuerySessionsOptions
            {
                FilterOptions =
                    new System.Collections.Generic.List<FilterOption>
                    {
                    new FilterOption(FilterField.StringIndex3, NetworkCompatibility, FilterOperation.Equal),
                    new FilterOption(
                        FilterField.StringIndex1,
                        "arena",
                        FilterOperation.Equal),

                    new FilterOption(
                        FilterField.StringIndex2,
                        "playing",
                        FilterOperation.Equal)
                    }
            };

            await PaceQueryAsync();
            var results = await RunOwnedServiceCallAsync(
                token => MultiplayerService.Instance.QuerySessionsAsync(options, token),
                querySeconds, "arena discovery");

            if (this == null ||
                !Application.isPlaying ||
                currentSession != hub)
            {
                return;
            }

            int found = 0;

            foreach (var arena in results.Sessions)
            {
                if (arena.Id == hub.Id ||
                    arena.IsLocked ||
                    arena.HasPassword ||
                    arena.AvailableSlots <= 0)
                {
                    continue;
                }

                found++;

                int players = arena.MaxPlayers - arena.AvailableSlots;

                ArenaFound?.Invoke(arena.Id, arena.Name, players, arena.MaxPlayers);

                Debug.Log(
                    $"[Arena Search] {arena.Name} | " +
                    $"Players: {players}/{arena.MaxPlayers} | " +
                    $"Session ID: {arena.Id}");
            }

            Debug.Log(
                $"[Arena Search] Found {found} running arena(s) " +
                $"on this results page | Environment: {ServicesEnvironment}");

            ArenaSearchFinished?.Invoke(found == 0 ? "No public arenas available." : $"Found {found} public arena(s).");

        }
        catch (System.Exception exception)
        {
            Debug.LogWarning(
                $"[Arena Search] Search failed: {exception.Message}");

            ArenaSearchFinished?.Invoke("Could not refresh arenas. Try again.");
        }
        finally
        {
            arenaSearchBusy = false;
        }
    }

    [ContextMenu("Test / Check Hub Network")]
    private void CheckHubNetwork()
    {
        var network = Unity.Netcode.NetworkManager.Singleton;

        Debug.Log(
            $"[Hub Check] Session: {currentSession?.Id ?? "none"} | " +
            $"NetworkManager exists: {network != null} | " +
            $"Listening: {network != null && network.IsListening} | " +
            $"Connected: {network != null && network.IsConnectedClient} | " +
            $"Shutting down: {network != null && network.ShutdownInProgress}");
    }
}
