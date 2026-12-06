using UnityEngine;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using System.Threading.Tasks;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(GameVoiceChat))]
public class ConnectionManager : MonoBehaviour
{
    private const string SocialHubSessionId = "80af543c-3012-4b16-a403-a30571739581";

    private bool connectionBusy;
    public int maxPlayer = 10;
    private ISession currentSession;
    public ISession CurrentSession => currentSession;
    public bool IsBusy => connectionBusy;
    public string[] ExpectedMansionPlayerIds { get; private set; }
    public int ArenaMinimumPlayers { get; private set; } = 2;
    public string SocialHubSceneName { get; private set; }
    public string LocalPlayerId { get; private set; }
    public string LocalDisplayName { get; private set; } = "Gunner";

    public enum ConnectionState { Connecting, Failed, Success, Disconnecting, Disconnected }
    public UnityEvent<ConnectionState> OnConnectionEvent;

    public async void QuickJoinOrCreateSession()
    {
        // Prevent duplicate connection requests.
        if (connectionBusy || currentSession != null)
            return;

        connectionBusy = true;
        Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginSocialHub();

        try
        {
            OnConnectionEvent?.Invoke(ConnectionState.Connecting);

            // Resolve the platform name before NGO spawns the name tag.
            // On other platforms this returns null and preserves the default.
            string metaUsername = await MetaPlayerIdentity.GetUsernameAsync();

            if (this == null || !Application.isPlaying)
                return;

            bool authenticated = await Authenticate();

            if (!authenticated)
            {
                Object.FindFirstObjectByType<ArenaStartPresentation>()?.ShowFailure();
                OnConnectionEvent?.Invoke(ConnectionState.Failed);
                return;
            }

            LocalPlayerId = AuthenticationService.Instance.PlayerId;
            LocalDisplayName = string.IsNullOrWhiteSpace(metaUsername)
                ? PlayerDisplayName.Resolve(LocalPlayerId, null)
                : metaUsername;

            Debug.Log($"[Profile] Display name: {LocalDisplayName}");

            var options = new SessionOptions
            {
                Name = "SocialHub",
                MaxPlayers = maxPlayer,
                IsPrivate = false
            }.WithDistributedAuthorityNetwork();

            Debug.Log($"[SocialHub-v2] Request | " + $"Target: {SocialHubSessionId} | " + $"Cloud project: {Application.cloudProjectId} | " + $"Player: {AuthenticationService.Instance.PlayerId}");

            var joinedSessionIds = await MultiplayerService.Instance.GetJoinedSessionIdsAsync();

            if (joinedSessionIds.Contains(SocialHubSessionId))
            {
                Debug.Log("[SocialHub] Reconnecting to existing membership.");

                currentSession =
                    await MultiplayerService.Instance.ReconnectToSessionAsync(
                        SocialHubSessionId);
            }
            else
            {
                currentSession =
                    await MultiplayerService.Instance.CreateOrJoinSessionAsync(
                        SocialHubSessionId,
                        options);
            }

            Debug.Log(
                $"[SocialHub-v2] Connected | " +
                $"Target: {SocialHubSessionId} | " +
                $"Actual session: {currentSession.Id} | " +
                $"Player: {AuthenticationService.Instance.PlayerId}");

            OnConnectionEvent?.Invoke(ConnectionState.Success);

            await GetComponent<GameVoiceChat>().JoinSessionAsync(
                currentSession.Id, LocalDisplayName);

            await WaitForSocialHubPlayerAsync();

            Object.FindFirstObjectByType<ArenaStartPresentation>()?.CompleteSocialHub();

            var network = Unity.Netcode.NetworkManager.Singleton;

            Debug.Log(
                $"[SocialHub-NGO] " +
                $"Listening: {network != null && network.IsListening} | " +
                $"Connected: {network != null && network.IsConnectedClient}");
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
            Object.FindFirstObjectByType<ArenaStartPresentation>()?.ShowFailure();
            OnConnectionEvent?.Invoke(ConnectionState.Failed);
        }
        finally
        {
            connectionBusy = false;
        }
    }

    public async Task TravelToMansionAsync(
    string mansionSessionId,
    string sceneName,
    int spawnIndex,
    string[] expectedPlayerIds,
    int minimumPlayers = 2)
    {
        if (connectionBusy || currentSession == null)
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

        ExpectedMansionPlayerIds = (string[])expectedPlayerIds.Clone();
        ArenaMinimumPlayers = Mathf.Clamp(minimumPlayers, 1, 10);

        connectionBusy = true;
        Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginArena();

        try
        {
            Debug.Log("[Mansion] Leaving SocialHub.");

            OnConnectionEvent?.Invoke(ConnectionState.Disconnecting);

            await GetComponent<GameVoiceChat>().LeaveSessionAsync();

            await currentSession.LeaveAsync();
            currentSession = null;

            var network = Unity.Netcode.NetworkManager.Singleton;
            float deadline = Time.realtimeSinceStartup + 15f;

            // Wait for NGO to finish shutting down before connecting again.
            while (network != null &&
                   (network.IsListening || network.ShutdownInProgress))
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    throw new System.TimeoutException(
                        "NGO did not finish shutting down.");
                }

                await Task.Yield();
            }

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

            Debug.Log(
                $"[Mansion] Positioned at {spawn.name} | Index: {spawnIndex}");

            var options = new SessionOptions
            {
                Name = sceneName,
                MaxPlayers = 10,
                IsPrivate = false
            }.WithDistributedAuthorityNetwork();

            var beforeJoin = Unity.Netcode.NetworkManager.Singleton;

            Debug.Log(
                $"[Mansion-NGO] Before join | " +
                $"Manager: {(beforeJoin != null ? beforeJoin.GetEntityId() : 0)} | " +
                $"Listening: {beforeJoin != null && beforeJoin.IsListening} | " +
                $"Shutting down: {beforeJoin != null && beforeJoin.ShutdownInProgress}");

            currentSession =
                await MultiplayerService.Instance.CreateOrJoinSessionAsync(
                    mansionSessionId,
                    options);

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

            OnConnectionEvent?.Invoke(ConnectionState.Success);

            await GetComponent<GameVoiceChat>().JoinSessionAsync(
                currentSession.Id, LocalDisplayName);

            // Publish readiness only after local connection setup has completed.
            await ReportMansionReadyAsync();
        }
        catch
        {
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

        if (session == null)
            throw new System.InvalidOperationException(
                "Cannot acknowledge results without an active session.");

        session.CurrentPlayer.SetProperty(
            "match_finished_ack",
            new PlayerProperty(
                session.Id,
                VisibilityPropertyOptions.Member));

        await session.SaveCurrentPlayerDataAsync();

        Debug.Log(
            $"[Match] Finish acknowledged | " +
            $"Player: {session.CurrentPlayer.Id}");
    }

    public async Task ReturnToSocialHubAsync()
    {
        if (connectionBusy)
        {
            throw new System.InvalidOperationException(
                "The connection is busy.");
        }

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

            bool noSessionToLeave = currentSession == null;
            await GetComponent<GameVoiceChat>().LeaveSessionAsync();

            // A failed arena connection may not have created a session.
            if (currentSession != null)
            {
                await currentSession.LeaveAsync();
                currentSession = null;
            }

            var network = Unity.Netcode.NetworkManager.Singleton;
            if (noSessionToLeave && network != null && network.IsListening &&
                !network.ShutdownInProgress)
            {
                network.Shutdown();
            }
            float deadline = Time.realtimeSinceStartup + 15f;

            while (network != null &&
                   (network.IsListening || network.ShutdownInProgress))
            {
                if (!Application.isPlaying || this == null)
                    return;

                if (Time.realtimeSinceStartup >= deadline)
                {
                    throw new System.TimeoutException(
                        "NGO did not finish shutting down.");
                }

                await Task.Yield();
            }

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

            var options = new SessionOptions
            {
                Name = "SocialHub",
                MaxPlayers = maxPlayer,
                IsPrivate = false
            }.WithDistributedAuthorityNetwork();

            var joinedIds =
                await MultiplayerService.Instance.GetJoinedSessionIdsAsync();

            if (joinedIds.Contains(SocialHubSessionId))
            {
                currentSession =
                    await MultiplayerService.Instance.ReconnectToSessionAsync(
                        SocialHubSessionId);
            }
            else
            {
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        currentSession =
                            await MultiplayerService.Instance.CreateOrJoinSessionAsync(
                                SocialHubSessionId,
                                options);

                        break;
                    }
                    catch (SessionException exception)
                    {
                        bool rateLimited =
                            exception.Message != null &&
                            exception.Message.IndexOf(
                                "request_rate_limited",
                                System.StringComparison.OrdinalIgnoreCase) >= 0;

                        if (!rateLimited || attempt == 3)
                            throw;

                        Debug.LogWarning(
                            $"[Hub] Join was rate-limited. Retrying " +
                            $"after 3 seconds | Attempt: {attempt}/3");

                        await Task.Delay(3000);

                        if (!Application.isPlaying || this == null)
                            return;
                    }
                }
            }

            Debug.Log($"[Hub] Returned | Session: {currentSession.Id}");

            OnConnectionEvent?.Invoke(ConnectionState.Success);

            await GetComponent<GameVoiceChat>().JoinSessionAsync(
                currentSession.Id, LocalDisplayName);
            await WaitForSocialHubPlayerAsync();
            Object.FindFirstObjectByType<ArenaStartPresentation>()?.CompleteSocialHub();
        }
        catch
        {
            Object.FindFirstObjectByType<ArenaStartPresentation>()?.ShowFailure();
            OnConnectionEvent?.Invoke(ConnectionState.Failed);
            throw;
        }
        finally
        {
            connectionBusy = false;
        }
    }

    private async Task WaitForSocialHubPlayerAsync()
    {
        var session = currentSession;
        if (session == null)
            throw new System.InvalidOperationException("The Social Hub session is missing.");

        float deadline = Time.realtimeSinceStartup + 60f;
        while (true)
        {
            if (this == null || !Application.isPlaying)
                throw new System.OperationCanceledException("Hub connection stopped.");
            if (currentSession != session)
                throw new System.InvalidOperationException("The Social Hub session changed while connecting.");

            var network = Unity.Netcode.NetworkManager.Singleton;
            var player = network != null ? network.LocalClient?.PlayerObject : null;
            if (network != null && network.IsConnectedClient &&
                !network.ShutdownInProgress && player != null && player.IsSpawned)
            {
                // Let player initialization callbacks finish before revealing it.
                await Task.Yield();
                if (currentSession == session && network != null &&
                    network.IsConnectedClient && !network.ShutdownInProgress &&
                    player != null && player.IsSpawned)
                {
                    Debug.Log($"[Hub] Local avatar ready | Session: {session.Id}");
                    return;
                }
            }
            if (Time.realtimeSinceStartup >= deadline)
                throw new System.TimeoutException("The Social Hub network avatar did not become ready within 60 seconds.");
            await Task.Yield();
        }
    }

    public async void RetrySocialHubConnection()
    {
        // Retrying must not create parallel join operations or leave an old NGO
        // connection running. This is a hub-only recovery path.
        if (connectionBusy || ExpectedMansionPlayerIds != null)
            return;

        connectionBusy = true;
        Object.FindFirstObjectByType<ArenaStartPresentation>()?.BeginSocialHub();
        bool retry = false;
        try
        {
            await GetComponent<GameVoiceChat>().LeaveSessionAsync();
            if (currentSession != null)
            {
                await currentSession.LeaveAsync();
                currentSession = null;
            }
            var network = Unity.Netcode.NetworkManager.Singleton;
            if (network != null && network.IsListening && !network.ShutdownInProgress)
                network.Shutdown();
            float deadline = Time.realtimeSinceStartup + 15f;
            while (network != null && (network.IsListening || network.ShutdownInProgress))
            {
                if (this == null || !Application.isPlaying)
                    return;
                if (Time.realtimeSinceStartup >= deadline)
                    throw new System.TimeoutException("The previous hub connection did not shut down.");
                await Task.Yield();
            }
            retry = this != null && Application.isPlaying;
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
            Object.FindFirstObjectByType<ArenaStartPresentation>()?.ShowFailure();
            OnConnectionEvent?.Invoke(ConnectionState.Failed);
        }
        finally
        {
            connectionBusy = false;
        }
        if (retry)
            QuickJoinOrCreateSession();
    }

    private async Task ReportMansionReadyAsync()
    {
        var session = currentSession;

        if (session == null)
            throw new System.InvalidOperationException(
                "The mansion session is missing.");

        float deadline = Time.realtimeSinceStartup + 60f;

        while (true)
        {
            if (!Application.isPlaying || this == null)
                return;

            if (currentSession != session)
                return;

            var network = Unity.Netcode.NetworkManager.Singleton;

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
    public async void Disconnect()
    {
        if (currentSession != null)
        {
            OnConnectionEvent.Invoke(ConnectionState.Disconnecting);

            await GetComponent<GameVoiceChat>().LeaveSessionAsync();

            await currentSession.LeaveAsync();
            currentSession = null;

            OnConnectionEvent.Invoke(ConnectionState.Disconnected);
        }
    }

    public async Task<bool> Authenticate()
    {
        try
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                var options = new InitializationOptions();

#if UNITY_EDITOR
                // The clone shown in your Console is in the project folder ending in "_clone_0".
                if (Application.dataPath.EndsWith(
                        "_clone_0/Assets", System.StringComparison.Ordinal))
                {
                    options.SetProfile("parrelsync_clone_0");
                }
#endif

                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
            return false;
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
