using UnityEngine;
using Unity.Netcode;
using System.Linq;
using Unity.Collections;

[RequireComponent(typeof(NetworkObject))]
public class MansionMatchController : NetworkBehaviour
{
    public enum MatchPhase
    {
        WaitingForPlayers,
        Countdown,
        Playing,
        Finished,
        Interrupted
    }

    private bool interruptedLocally;
    public MatchPhase CurrentPhase => interruptedLocally ? MatchPhase.Interrupted : phase.Value;

    public const float InterruptedReturnDelay = 5f;
    public int MinimumPlayersToContinue => minimumPlayers.Value;
    public bool IsManualTest => testStart.Value;
    public float InterruptedSecondsRemaining => IsSpawned && phase.Value == MatchPhase.Interrupted
        ? (float)System.Math.Max(0d, phaseEndTime.Value - NetworkManager.ServerTime.Time)
        : InterruptedReturnDelay;

    // A local failsafe also blocks the existing weapon and health phase guards
    // if the old controller disappears while NGO transfers ownership.
    public void InterruptLocally() => interruptedLocally = true;

    [SerializeField, Min(1f)]
    private float matchDurationSeconds = 360f;

    [Header("Match Start")]
    [SerializeField, Min(1f)] private float countdownSeconds = 3f;
    [SerializeField, Min(0f)] private float orientationSeconds = 1f;
    private NetworkVariable<bool> testStart = new(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private NetworkVariable<int> minimumPlayers = new(2,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    // The orientation period is included in the shared network deadline.
    public float CountdownDuration => countdownSeconds;

    [Header("Ammo Pickup Spots")]
    [SerializeField] private AmmoPickup[] ammoPickupSpots = new AmmoPickup[5];

    // -1 means the spots have not been selected yet.
    // Each bit represents one entry in ammoPickupSpots.
    private NetworkVariable<int> activeAmmoMask = new(
        -1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private NetworkVariable<MatchPhase> phase =
    new NetworkVariable<MatchPhase>(
        MatchPhase.WaitingForPlayers,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private NetworkVariable<double> phaseEndTime =
        new NetworkVariable<double>(
            0d,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

    private NetworkVariable<FixedString4096Bytes> finalResults =
    new NetworkVariable<FixedString4096Bytes>(
        default,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    // Local copy that survives the scene change for this app run.
    public static string LastMatchResultsJson { get; private set; }
    private const string LastMatchResultsKey = "Gunner.LastMatchResults.v1";

    public static string LoadLastMatchResults()
    {
        if (string.IsNullOrEmpty(LastMatchResultsJson))
        {
            LastMatchResultsJson =
                PlayerPrefs.GetString(LastMatchResultsKey, string.Empty);
        }

        return LastMatchResultsJson;
    }

    public static int GetFinalPlacement(PlayerResult player, PlayerResult[] players)
    {
        return 1 + players.Count(other =>
            other.damageDealt > player.damageDealt ||
            (other.damageDealt == player.damageDealt && other.kills > player.kills));
    }

    [System.Serializable]
    public class MatchResults
    {
        public string matchId;
        public PlayerResult[] players;
    }

    [System.Serializable]
    public class PlayerResult
    {
        public string playerLabel;
        public string unityPlayerId;
        public int level;
        public int damageDealt;
        public int kills;
        public int deaths;
    }

    private ConnectionManager connectionManager;
    private bool finishAcknowledgementsConfirmed;
    private bool returningToHub;
    private bool publishingSessionState;
    private float nextSessionStateAttempt;
    private string publishedSessionId;
    private string publishedSessionState;



    public float SecondsRemaining
    {
        get
        {
            if (!IsSpawned || interruptedLocally ||
                (phase.Value != MatchPhase.Countdown &&
                 phase.Value != MatchPhase.Playing))
            {
                return 0f;
            }

            return (float)System.Math.Max(
                0d,
                phaseEndTime.Value - NetworkManager.ServerTime.Time);
        }
    }

    private void Awake()
    {
        // A shared match controller must survive its owning player leaving.
        GetComponent<NetworkObject>().DontDestroyWithOwner = true;
    }

    public override void OnNetworkSpawn()
    {

        base.OnNetworkSpawn();
        interruptedLocally = false;
        connectionManager = Object.FindFirstObjectByType<ConnectionManager>();
        if (IsOwner && phase.Value == MatchPhase.WaitingForPlayers && connectionManager != null)
            minimumPlayers.Value = connectionManager.ArenaMinimumPlayers;

        phase.OnValueChanged += OnPhaseChanged;

        finalResults.OnValueChanged += OnFinalResultsChanged;

        Debug.Log(
            $"[Match] Controller spawned | " +
            $"Object: {NetworkObjectId} | " +
            $"Owner: {OwnerClientId} | " +
            $"Local owner: {IsOwner} | " +
            $"Phase: {phase.Value}");

        StartCoroutine(HandleInitialMatchState());
    }

    private System.Collections.IEnumerator HandleInitialMatchState()
    {
        // Wait until ConnectionManager finishes joining the arena.
        while (IsSpawned && Application.isPlaying)
        {
            if (connectionManager == null)
            {
                connectionManager =
                    Object.FindFirstObjectByType<ConnectionManager>();
            }

            if (connectionManager != null &&
                !connectionManager.IsBusy &&
                connectionManager.CurrentSession != null)
            {
                break;
            }

            yield return null;
        }

        if (!IsSpawned || !Application.isPlaying)
            yield break;

        // Initial NetworkVariable values may already say Finished.
        if (phase.Value == MatchPhase.Finished)
        {
            OnPhaseChanged(
                MatchPhase.Finished,
                MatchPhase.Finished);
        }

        // Results may also have arrived before we subscribed.
        if (finalResults.Value.Length > 0)
        {
            OnFinalResultsChanged(default, finalResults.Value);
        }
    }

    [ContextMenu("Start Test Match")]
    private void StartTestMatch()
    {
        if (!Application.isPlaying || !IsSpawned || !IsOwner)
        {
            Debug.LogWarning(
                "[Match] Start the test on the controller's owning player.");
            return;
        }

        if (phase.Value != MatchPhase.WaitingForPlayers)
            return;

        testStart.Value = true;
        BeginCountdown();
    }

    public override void OnNetworkDespawn()
    {
        Debug.LogWarning($"[Match] Controller despawned | Object: {NetworkObjectId} | Phase: {phase.Value}");
        phase.OnValueChanged -= OnPhaseChanged;
        finalResults.OnValueChanged -= OnFinalResultsChanged;
        base.OnNetworkDespawn();
    }

    private async void PublishSessionState()
    {
        if (!IsSpawned || !IsOwner ||
            publishingSessionState ||
            Time.unscaledTime < nextSessionStateAttempt)
        {
            return;
        }

        if (connectionManager == null)
            connectionManager =
                Object.FindFirstObjectByType<ConnectionManager>();

        if (connectionManager == null || connectionManager.IsBusy)
            return;

        var session = connectionManager.CurrentSession;

        if (session == null || !session.IsHost)
            return;

        // Only update an arena session, never the Social Hub.
        if (!session.Properties.TryGetValue("tt_game", out var game) ||
            game.Value != "arena")
        {
            return;
        }

        string state = CurrentPhase == MatchPhase.Playing
            ? "playing"
            : CurrentPhase == MatchPhase.Finished ||
              CurrentPhase == MatchPhase.Interrupted
                ? "closed"
                : "preparing";

        if (publishedSessionId == session.Id &&
            publishedSessionState == state)
        {
            return;
        }

        publishingSessionState = true;
        nextSessionStateAttempt = Time.unscaledTime + 2f;

        try
        {
            var host = session.AsHost();

            host.SetProperty(
                "tt_state",
                new Unity.Services.Multiplayer.SessionProperty(
                    state,
                    Unity.Services.Multiplayer.VisibilityPropertyOptions.Public,
                    Unity.Services.Multiplayer.PropertyIndex.String2));

            await host.SavePropertiesAsync();

            if (this == null)
                return;

            publishedSessionId = session.Id;
            publishedSessionState = state;

            Debug.Log($"[Match Listing] State published: {state}");
        }
        catch (System.Exception exception)
        {
            if (this != null)
            {
                nextSessionStateAttempt = Time.unscaledTime + 5f;

                Debug.LogWarning(
                    $"[Match Listing] Could not publish state: " +
                    exception.Message);
            }
        }
        finally
        {
            publishingSessionState = false;
        }
    }


    private void Update()
    {
        PublishSessionState();

        if (!IsSpawned || !IsOwner)
            return;

        // Make this shared scene controller follow the DA session coordinator.
        // Existing NetworkVariable values are retained; never reset phase/time here.
        if (NetworkManager.DistributedAuthorityMode)
        {
            if (!NetworkManager.ConnectedClientsIds.Contains(NetworkManager.CurrentSessionOwner))
                return; // Session-coordinator election is still in progress.
            if (OwnerClientId != NetworkManager.CurrentSessionOwner)
            {
                NetworkObject.ChangeOwnership(NetworkManager.CurrentSessionOwner);
                return;
            }
            if (!NetworkObject.IsOwnershipSessionOwner)
                NetworkObject.SetOwnershipStatus(Unity.Netcode.NetworkObject.OwnershipStatus.SessionOwner, true);
        }

        if (phase.Value == MatchPhase.Interrupted)
            return; // Local presentation performs the delayed exit without finish ACKs.

        if (phase.Value == MatchPhase.Playing &&
            (interruptedLocally || (!testStart.Value &&
             NetworkManager.ConnectedClientsIds.Count < minimumPlayers.Value)))
        {
            phaseEndTime.Value = NetworkManager.ServerTime.Time + InterruptedReturnDelay;
            phase.Value = MatchPhase.Interrupted;
            Debug.LogWarning("[Match] Interrupted: fewer than the minimum connected players.");
            return;
        }

        if (phase.Value == MatchPhase.Finished)
        {
            CheckFinishAcknowledgements();
            return;
        }

        if (phase.Value == MatchPhase.WaitingForPlayers)
        {
            TryStartWhenEveryoneReady();
            return;
        }

        double now = NetworkManager.ServerTime.Time;

        if (phase.Value == MatchPhase.Countdown && !testStart.Value &&
            !EveryoneReady())
        {
            phase.Value = MatchPhase.WaitingForPlayers;
            phaseEndTime.Value = 0d;
            Debug.LogWarning("[Match] Readiness changed; waiting again.");
            return;
        }

        if (phase.Value == MatchPhase.Countdown &&
            now >= phaseEndTime.Value)
        {
            if (!TryConfigureAmmoPickups())
                return;

            phaseEndTime.Value = now + matchDurationSeconds;
            phase.Value = MatchPhase.Playing;

            Debug.Log("[Match] Playing.");
        }
        else if (phase.Value == MatchPhase.Playing &&
                 now >= phaseEndTime.Value)
        {
            phase.Value = MatchPhase.Finished;

            Debug.Log("[Match] Finished.");
        }

    }

    private async void OnPhaseChanged(
    MatchPhase previous,
    MatchPhase current)
    {
        Debug.Log($"[Match] Phase: {previous} -> {current}");

        if (current != MatchPhase.Finished ||
            interruptedLocally ||
            returningToHub ||
            finalResults.Value.Length > 0)
        {
            return;
        }

        try
        {
            if (connectionManager == null)
            {
                connectionManager =
                    UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();
            }

            if (connectionManager == null)
                throw new System.InvalidOperationException(
                    "ConnectionManager was not found.");

            await connectionManager.AcknowledgeMatchFinishedAsync();
        }
        catch (System.Exception exception)
        {
            bool resultsAlreadyReceived = this != null &&
                (returningToHub || finalResults.Value.Length > 0);

            bool sessionMissing = exception.Message.IndexOf(
                "session not found",
                System.StringComparison.OrdinalIgnoreCase) >= 0;

            if (resultsAlreadyReceived && sessionMissing)
            {
                Debug.LogWarning(
                    "[Match] Arena session closed before the finish " +
                    "acknowledgement completed. Final results were received.");
                return;
            }

            Debug.LogException(exception);
        }
    }

    private bool EveryoneReady()
    {
        if (connectionManager == null)
            connectionManager =
                Object.FindFirstObjectByType<ConnectionManager>();

        if (connectionManager == null || connectionManager.IsBusy)
            return false;

        var session = connectionManager.CurrentSession;
        var expectedIds = connectionManager.ExpectedMansionPlayerIds;

        if (session == null ||
            expectedIds == null ||
            expectedIds.Length == 0)
        {
            return false;
        }

        return expectedIds.All(id => session.Players.Any(player =>
            player.Id == id &&
            player.Properties.TryGetValue("mansion_ready", out var ready) &&
            ready.Value == session.Id));
    }

    private void TryStartWhenEveryoneReady()
    {
        if (!EveryoneReady() || !TryConfigureAmmoPickups())
            return;

        BeginCountdown();
    }

    private void BeginCountdown()
    {
        phaseEndTime.Value = NetworkManager.ServerTime.Time +
            orientationSeconds + countdownSeconds;
        phase.Value = MatchPhase.Countdown;
        Debug.Log("[Match] Arena revealed; synchronized countdown started.");
    }

    private void CheckFinishAcknowledgements()
    {
        if (finishAcknowledgementsConfirmed || connectionManager == null)
            return;

        var session = connectionManager.CurrentSession;
        var expectedIds = connectionManager.ExpectedMansionPlayerIds;

        if (session == null || expectedIds == null || expectedIds.Length == 0)
            return;

        var connected = NetworkManager.ConnectedClientsIds;
        var remainingPlayers = Object.FindObjectsByType<NetworkPlayerHealth>(FindObjectsSortMode.None)
            .Where(player => player.IsSpawned && connected.Contains(player.OwnerClientId))
            .Select(player => new { Health = player, Name = player.GetComponent<PlayerNameTag>() })
            .Where(player => player.Name != null && !string.IsNullOrEmpty(player.Name.UnityPlayerId))
            .GroupBy(player => player.Name.UnityPlayerId)
            .Select(group => group.First()).ToArray();

        // Do not complete against a partially replicated roster.
        if (remainingPlayers.Length != connected.Count)
            return;

        bool everyoneAcknowledged = remainingPlayers.All(active =>
            session.Players.Any(player => player.Id == active.Name.UnityPlayerId &&
                player.Properties.TryGetValue("match_finished_ack", out var ack) &&
                ack.Value == session.Id));
        if (!everyoneAcknowledged)
            return;

        var results = new MatchResults
        {
            matchId = session.Id,
            players = remainingPlayers.Select(player => new PlayerResult
            {
                playerLabel = player.Name.DisplayName,
                unityPlayerId = player.Name.UnityPlayerId,
                level = player.Health.GetComponent<PlayerProgression>()?.Level ?? 0,
                damageDealt = player.Health.DamageDealt,
                kills = player.Health.Kills,
                deaths = player.Health.Deaths
            }).OrderByDescending(player => player.damageDealt)
              .ThenByDescending(player => player.kills).ToArray()
        };

        var payload = new FixedString4096Bytes(JsonUtility.ToJson(results));

        finishAcknowledgementsConfirmed = true;
        finalResults.Value = payload;
        Debug.Log(
            "[Match] Everyone acknowledged the finish. Ready to return to SocialHub.");
    }


    private async void OnFinalResultsChanged(
        FixedString4096Bytes previous, FixedString4096Bytes current)
    {
        if (current.Length == 0 || returningToHub || interruptedLocally ||
            phase.Value == MatchPhase.Interrupted)
            return;

        LastMatchResultsJson = current.ToString();
        PlayerPrefs.SetString(LastMatchResultsKey, LastMatchResultsJson);
        PlayerPrefs.Save();
        returningToHub = true;

        Debug.Log($"[Match] Final results saved: {LastMatchResultsJson}");

        var results = JsonUtility.FromJson<MatchResults>(LastMatchResultsJson);

        if (PlayerProgression.Local != null)
        {
            PlayerProgression.Local.AwardCompletedMatch(results);
        }
        else
        {
            Debug.LogError(
                "[Progression] Local progression was not ready; XP was not awarded.");
        }
        // Capture ownership before anyone starts leaving.
        bool leaveLast = IsOwner;

        try
        {
            if (connectionManager == null)
            {
                connectionManager =
                    UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();
            }

            if (connectionManager == null)
            {
                throw new System.InvalidOperationException(
                    "ConnectionManager was not found.");
            }

            var manager = connectionManager;
            var mansionSession = manager.CurrentSession;

            if (mansionSession == null)
            {
                throw new System.InvalidOperationException(
                    "The mansion session is missing.");
            }

            Debug.Log("[Match] Returning to SocialHub.");

            // Keep the shared route even if the owner waits for departures,
            // or the player uses the results/return button during that wait.
            manager.PrepareMatchGroupReturn();

            if (leaveLast)
            {
                Debug.Log(
                    "[Match] Controller owner waiting for other players to leave.");

                float deadline = Time.realtimeSinceStartup + 30f;
                string localPlayerId = mansionSession.CurrentPlayer.Id;

                // Keep the controller available until the others leave.
                while (mansionSession.Players.Any(
                    player => player.Id != localPlayerId))
                {
                    if (Time.realtimeSinceStartup >= deadline)
                    {
                        throw new System.TimeoutException(
                            "Timed out waiting for players to leave the mansion.");
                    }

                    await System.Threading.Tasks.Task.Delay(1500);

                    if (!Application.isPlaying || this == null ||
                        manager == null ||
                        manager.CurrentSession != mansionSession)
                    {
                        return;
                    }

                    await mansionSession.RefreshAsync();
                }
            }

            await manager.ReturnToSocialHubAsync(returnWithMatchGroup: true);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public bool IsAmmoPickupEnabled(AmmoPickup pickup)
    {
        if (!IsSpawned ||
            phase.Value != MatchPhase.Playing ||
            activeAmmoMask.Value < 0 ||
            ammoPickupSpots == null)
        {
            return false;
        }

        for (int i = 0; i < ammoPickupSpots.Length && i < 5; i++)
        {
            if (ammoPickupSpots[i] == pickup)
                return (activeAmmoMask.Value & (1 << i)) != 0;
        }

        return false;
    }

    private bool TryConfigureAmmoPickups()
    {
        if (!IsOwner)
            return false;

        // Preserve the selection for the entire match,
        // including after controller ownership changes.
        if (activeAmmoMask.Value >= 0)
            return true;

        if (ammoPickupSpots == null ||
            ammoPickupSpots.Length != 5 ||
            ammoPickupSpots.Any(pickup => pickup == null) ||
            ammoPickupSpots.Distinct().Count() != 5)
        {
            Debug.LogError(
                "[Match] Assign five different ammo pickup spots.", this);
            return false;
        }

        // Wait until all scene pickups have spawned.
        if (ammoPickupSpots.Any(pickup => !pickup.IsSpawned))
            return false;

        if (connectionManager == null)
        {
            connectionManager =
                Object.FindFirstObjectByType<ConnectionManager>();
        }

        var expectedIds = connectionManager != null
            ? connectionManager.ExpectedMansionPlayerIds
            : null;

        int playerCount = expectedIds != null && expectedIds.Length > 0
            ? expectedIds.Length
            : Object.FindObjectsByType<NetworkPlayerHealth>(
                    FindObjectsSortMode.None)
                .Count(player => player.IsSpawned);

        if (playerCount == 0)
            return false;

        int activeCount = Mathf.Clamp(
            Mathf.Max(2, (playerCount + 1) / 2), 2, 5);

        int[] indices = { 0, 1, 2, 3, 4 };

        // Shuffle once on the controller owner.
        for (int i = indices.Length - 1; i > 0; i--)
        {
            int other = Random.Range(0, i + 1);
            int temporary = indices[i];
            indices[i] = indices[other];
            indices[other] = temporary;
        }

        int mask = 0;

        for (int i = 0; i < activeCount; i++)
            mask |= 1 << indices[i];

        activeAmmoMask.Value = mask;

        Debug.Log(
            $"[Match] Players: {playerCount} | " +
            $"Active ammo spots: {activeCount}/5", this);

        return true;
    }

}
