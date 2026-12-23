using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Multiplayer;
using UnityEngine;

// A match cohort uses one destination, not independent public-hub searches.
public partial class ConnectionManager
{
    private const string ReunionCohortKey = "tt_reunion_for";
    private const string ReunionUntilKey = "tt_reunion_until";

    [Header("Match group return")]
    [SerializeField, Min(60f)] private float groupArrivalWindowSeconds = 90f;

    private string matchReturnHubId;
    private string matchReturnCohortId;
    private int matchReturnCapacity;
    private bool matchGroupReturnPending;
    private bool publishingArrivalWindow;
    private float nextArrivalWindowCheck;

    private void ClearMatchReturnRoute()
    {
        matchReturnHubId = matchReturnCohortId = null;
        matchReturnCapacity = 0;
        matchGroupReturnPending = false;
    }

    private void CaptureMatchReturnRoute(ISession arena)
    {
        if (arena == null || string.IsNullOrEmpty(arena.Id))
            throw new InvalidOperationException("The arena return route is unavailable.");
        matchReturnCohortId = arena.Id;
        matchReturnHubId = BuildMatchReturnHubId(arena.Id);
        // Reserve enough space for every arena participant, including late joins.
        // A test-only public hub capacity of 1 or 2 must not split a larger match.
        matchReturnCapacity = Math.Max(1, arena.MaxPlayers);
    }

    private string BuildMatchReturnHubId(string arenaId)
    {
        // Deterministic naming only: all clients in this exact arena obtain the
        // same valid UUID, including when the last/owner client leaves later.
        string source = "TT.reunion.v1|" + ServicesEnvironment + "|" + NetworkCompatibility + "|" + arenaId;
        using var sha = SHA256.Create();
        byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(source));
        var id = new byte[16];
        Buffer.BlockCopy(digest, 0, id, 0, id.Length);
        return new Guid(id).ToString("D");
    }

    public void PrepareMatchGroupReturn()
    {
        if (string.IsNullOrEmpty(matchReturnHubId) && currentSession != null && !socialHubSession)
            CaptureMatchReturnRoute(currentSession);
        if (string.IsNullOrEmpty(matchReturnHubId))
            throw new InvalidOperationException("The shared match return destination is missing.");
        matchGroupReturnPending = true;
        Debug.Log($"[Group Return] Shared destination: {matchReturnHubId} | Match: {matchReturnCohortId}");
    }

    private Task ConnectToReturnDestinationAsync()
    {
        return matchGroupReturnPending
            ? ConnectToMatchReturnHubAsync()
            : ConnectToAvailableHubAsync();
    }

    private async Task ConnectToMatchReturnHubAsync()
    {
        hubDeadline = Time.realtimeSinceStartup + Mathf.Max(10f, hubConnectionBudgetSeconds);
        ConnectionFailureMessage = null;
        EnsureNoRetiringOperation();
        SetHubStage("Returning to your match group...");
        await ResetConnectionAsync();
        ValidateNetworkManager();
        if (!await RunOwnedServiceCallAsync(_ => Authenticate(), RemainingHubBudget(10f), "group return authentication"))
            throw new InvalidOperationException("Sign-in failed while returning to your match group.");

        LocalPlayerId = AuthenticationService.Instance.PlayerId;
        var memberships = await RunOwnedServiceCallAsync(
            _ => MultiplayerService.Instance.GetJoinedSessionIdsAsync(),
            RemainingHubBudget(querySeconds), "group return membership");
        bool reconnect = memberships.Contains(matchReturnHubId);

        // One controlled retry of the SAME destination. There is deliberately no
        // per-player discovery/fallback, which would split the match again.
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            await PaceJoinAsync();
            try
            {
                currentSession = await RunOwnedServiceCallAsync(
                    token => reconnect
                        ? MultiplayerService.Instance.ReconnectToSessionAsync(
                            matchReturnHubId, new ReconnectSessionOptions(), token)
                        : MultiplayerService.Instance.CreateOrJoinSessionAsync(
                            matchReturnHubId, CreateMatchReturnOptions(), token),
                    RemainingHubBudget(networkAttemptSeconds), "group return network", true);
                ValidateMatchReturnHub(currentSession);
                await FinishHubConnectionAsync();
                Debug.Log($"[Group Return] Arrived | Destination: {matchReturnHubId} | " +
                    $"Session: {currentSession.Id} | Match: {matchReturnCohortId}");
                return;
            }
            catch (Exception exception)
            {
                bool staleMembership = reconnect && exception is SessionException stale &&
                    (stale.Error == SessionError.NotInLobby || stale.Error == SessionError.SessionNotFound);
                bool throttled = exception is SessionException busy && busy.Error == SessionError.RateLimitExceeded;
                await ResetConnectionAsync();
                if (attempt == 2 || (!staleMembership && !throttled && !CanTryAnotherHub(exception)))
                    throw;
                reconnect = false;
                SetHubStage("Retrying your match group's Social Hub...");
                await Task.Delay(TimeSpan.FromSeconds(RemainingHubBudget(throttled ? 2f : 1.1f)), destroyCancellationToken);
            }
        }
    }

    private SessionOptions CreateMatchReturnOptions()
    {
        var options = CreateHubOptions();
        options.Name = "SocialHub — Match Reunion";
        options.MaxPlayers = Math.Max(options.MaxPlayers, matchReturnCapacity);
        options.IsPrivate = true;
        options.SessionProperties[ReunionCohortKey] = new SessionProperty(
            matchReturnCohortId, VisibilityPropertyOptions.Member);
        options.SessionProperties[ReunionUntilKey] = new SessionProperty(
            DateTime.UtcNow.AddSeconds(Mathf.Max(60f, groupArrivalWindowSeconds)).ToString("O", CultureInfo.InvariantCulture),
            VisibilityPropertyOptions.Member);
        return options;
    }

    private void ValidateMatchReturnHub(ISession hub)
    {
        if (hub == null || hub.Properties == null ||
            !hub.Properties.TryGetValue(ReunionCohortKey, out var cohort) || cohort.Value != matchReturnCohortId ||
            !hub.Properties.TryGetValue("tt_protocol", out var protocol) || protocol.Value != NetworkCompatibility ||
            hub.MaxPlayers < matchReturnCapacity)
            throw new InvalidOperationException("The shared return hub does not match this arena group.");
    }

    private async void MaintainGroupArrivalWindow()
    {
        if (quitting || connectionBusy || publishingArrivalWindow || !retiringOperation.IsCompleted ||
            !IsInSocialHub || currentSession == null || !currentSession.IsHost || !currentSession.IsPrivate ||
            Time.realtimeSinceStartup < nextArrivalWindowCheck)
            return;
        nextArrivalWindowCheck = Time.realtimeSinceStartup + 2f;
        var session = currentSession;
        if (session.Properties == null || !session.Properties.TryGetValue(ReunionUntilKey, out var until) ||
            !DateTime.TryParseExact(until.Value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind,
                out DateTime expires) || DateTime.UtcNow < expires)
            return;

        publishingArrivalWindow = true;
        try
        {
            // The deadline is a shared room property; a replacement session host
            // can release it too. Never wait for a player who quit to arrive.
            var host = session.AsHost();
            host.IsPrivate = false;
            await host.SavePropertiesAsync();
            Debug.Log($"[Group Return] Arrival window ended; hub is public | Session: {session.Id}");
        }
        catch (Exception exception)
        {
            if (session == currentSession)
            {
                // The setter is local until SaveProperties succeeds. Restore
                // it so a failed publication is eligible for the next retry.
                if (session.IsMember && session.IsHost)
                    session.AsHost().IsPrivate = true;
                nextArrivalWindowCheck = Time.realtimeSinceStartup + 5f;
                Debug.LogWarning($"[Group Return] Could not publish reunion hub: {DescribeError(exception)}");
            }
        }
        finally
        {
            publishingArrivalWindow = false;
        }
    }
}
