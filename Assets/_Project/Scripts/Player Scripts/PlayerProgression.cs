using System;
using System.Collections.Generic;
using UnityEngine;
using System.IO;
using Unity.Netcode;
using Unity.Services.Authentication;
using System.Threading.Tasks;
using Unity.Services.CloudCode;

[RequireComponent(typeof(NetworkObject))]
public class PlayerProgression : NetworkBehaviour
{
    [SerializeField]
    private PlayerProgressionDefinition definition;

    private NetworkVariable<int> earnedLevel = new(
        1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    [Serializable]
    private class PendingCloudMatch
    {
        public string environment;
        public string matchId;
        public int damageDealt;
        public int kills;
        public int deaths;
        public bool completed;
    }

    [Serializable]
    private class ProgressionSave
    {
        public long totalXp;
        public List<string> awardedMatchIds = new();
        public List<PendingCloudMatch> pendingCloudMatches = new();
    }

    private ProgressionSave save;
    private string playerId;
    private string saveKey;
    private string savePath;
    private bool cloudUploadBusy;
    private float nextCloudUploadTime;
    private int cloudUploadFailures;
    private bool initialCloudLoadFinished;

    public int Level => earnedLevel.Value;
    public PlayerProgressionDefinition Definition => definition;
    public long TotalXp => save != null ? save.totalXp : 0L;

    public static PlayerProgression Local { get; private set; }

    public bool IsCloudSyncComplete
    {
        get
        {
            if (ConnectionManager.ActiveServicesEnvironment != "dev")
                return true;

            if (save == null ||
                !initialCloudLoadFinished ||
                cloudUploadBusy)
            {
                return false;
            }

            return !save.pendingCloudMatches.Exists(entry =>
                entry != null &&
                entry.environment ==
                    ConnectionManager.ActiveServicesEnvironment);
        }
    }


    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        if (!IsOwner)
            return;

        if (definition == null)
        {
            Debug.LogError(
                "[Progression] Assign the progression definition.", this);
            return;
        }

        var authentication = AuthenticationService.Instance;

        if (!authentication.IsSignedIn)
        {
            Debug.LogError(
                "[Progression] Player must be signed in before spawning.",
                this);
            return;
        }

        playerId = authentication.PlayerId;
        saveKey = $"WCG.Progression.v1.{playerId}";

        string directory = Path.Combine(
            Application.persistentDataPath, "Progression");

        Directory.CreateDirectory(directory);

        savePath = Path.Combine(directory, $"{playerId}.json");

        string json = File.Exists(savePath)
            ? File.ReadAllText(savePath)
            : PlayerPrefs.GetString(saveKey, string.Empty);

        Debug.Log(
            $"[Progression LOAD] File: {savePath} | JSON: {json}",
            this);
        save = string.IsNullOrEmpty(json)
            ? new ProgressionSave()
            : JsonUtility.FromJson<ProgressionSave>(json);

        if (save == null)
        {
            Debug.LogError(
                "[Progression] Could not load saved progression.", this);
            return;
        }

        if (save.awardedMatchIds == null)
            save.awardedMatchIds = new List<string>();

        if (save.pendingCloudMatches == null)
            save.pendingCloudMatches = new List<PendingCloudMatch>();

        save.totalXp = Math.Max(0L, save.totalXp);

        earnedLevel.Value = definition.GetEarnedLevel(TotalXp);

        Local = this;

        Debug.Log(
            $"[Progression] Player: {playerId} | " +
            $"XP: {TotalXp} | Level: {Level}", this);

        // Replay finalized interrupted matches after reloading the durable save.
        // In the hub, also recover the last snapshot of an interrupted exit that
        // was cut short by closing/restarting the app.
        var connection = UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();
        bool recoverUnfinishedExit = connection != null &&
            connection.ExpectedMansionPlayerIds == null;
        AwardPendingInterruptedMatches(recoverUnfinishedExit);
        initialCloudLoadFinished = false;
        _ = ApplyInitialCloudProfileAsync();
    }

    public void AwardCompletedMatch(
        MansionMatchController.MatchResults results)
    {
        if (!IsSpawned || !IsOwner || save == null ||
            results == null || results.players == null ||
            string.IsNullOrWhiteSpace(results.matchId))
        {
            return;
        }

        // Preserve the existing match-ID check and local-player result lookup.
        if (save.awardedMatchIds.Contains(results.matchId))
        {
            Debug.Log(
                $"[Progression] Match already awarded: {results.matchId}",
                this);
            return;
        }

        MansionMatchController.PlayerResult localResult = null;

        foreach (var result in results.players)
        {
            if (result != null && result.unityPlayerId == playerId)
            {
                localResult = result;
                break;
            }
        }

        if (localResult == null)
        {
            Debug.LogError(
                "[Progression] No match result matched the local player ID.",
                this);
            return;
        }

        TryAwardDamageXp(results.matchId, localResult, "Completed");
    }

    public void AwardPendingInterruptedMatches(bool recoverUnfinishedExit = false)
    {
        if (!IsSpawned || !IsOwner || save == null)
            return;

        try
        {
            var archive = InterruptedMatchStore.Load();
            bool changed = false;
            foreach (var entry in archive.entries)
            {
                if (entry == null || entry.player == null ||
                    entry.player.unityPlayerId != playerId || entry.xpApplied ||
                    string.IsNullOrWhiteSpace(entry.matchId))
                    continue;

                // Never credit the first snapshot while the five-second exit
                // is still collecting in-flight combat confirmations.
                if (!entry.finalized)
                {
                    if (!recoverUnfinishedExit)
                        continue;
                    entry.finalized = true;
                    changed = true;
                }

                if (TryAwardDamageXp(entry.matchId, entry.player, "Interrupted"))
                {
                    entry.xpApplied = true;
                    changed = true;
                }
            }

            if (changed)
                InterruptedMatchStore.Save(archive);
        }
        catch (Exception exception)
        {
            // Keep the archive for a later retry; do not block the lobby return.
            Debug.LogException(exception, this);
        }
    }

    private bool TryAwardDamageXp(
    string matchId,
    MansionMatchController.PlayerResult localResult,
    string reason)
    {
        if (!IsSpawned || !IsOwner || save == null ||
            localResult == null ||
            localResult.unityPlayerId != playerId ||
            string.IsNullOrWhiteSpace(matchId))
        {
            return false;
        }

        if (save.awardedMatchIds.Contains(matchId))
            return true;

        long earnedXp = Math.Max(0, localResult.damageDealt);
        int previousLevel = Level;

        var updated = new ProgressionSave
        {
            totalXp = save.totalXp +
                Math.Min(earnedXp, long.MaxValue - save.totalXp),

            awardedMatchIds = new List<string>(
                save.awardedMatchIds),

            pendingCloudMatches = new List<PendingCloudMatch>(
                save.pendingCloudMatches)
        };

        updated.awardedMatchIds.Add(matchId);

        updated.pendingCloudMatches.Add(new PendingCloudMatch
        {
            environment = ConnectionManager.ActiveServicesEnvironment,
            matchId = matchId,
            damageDealt = Math.Max(0, localResult.damageDealt),
            kills = Math.Max(0, localResult.kills),
            deaths = Math.Max(0, localResult.deaths),
            completed = reason == "Completed"
        });

        if (!WriteProgressionSave(updated))
            return false;

        save = updated;
        earnedLevel.Value = definition.GetEarnedLevel(TotalXp);

        Debug.Log(
            $"[Progression] {reason} match | " +
            $"Earned: {earnedXp} XP | Total: {TotalXp} | " +
            $"Level: {previousLevel} -> {Level}", this);

        Debug.Log(
            $"[Cloud Queue] Saved match: {matchId} | " +
            $"Pending: {save.pendingCloudMatches.Count}", this);

        return true;
    }

    private async Task ApplyInitialCloudProfileAsync()
    {
        string loadingPlayerId = playerId;

        try
        {
            if (ConnectionManager.ActiveServicesEnvironment != "dev")
                return;

            await CloudPlayerProgression.LoadOnceAsync();

            if (this == null || !IsSpawned || !IsOwner ||
                Local != this ||
                !AuthenticationService.Instance.IsSignedIn ||
                AuthenticationService.Instance.PlayerId != loadingPlayerId)
            {
                return;
            }

            var response = CloudPlayerProgression.Cached;

            if (response == null)
            {
                throw new InvalidOperationException(
                    "Cloud progression could not be loaded.");
            }

            if (!response.exists)
            {
                Debug.LogWarning(
                    "[Cloud Apply] No cloud profile exists. " +
                    "Local progression and queued results were preserved.",
                    this);
                return;
            }

            var updated = BuildSaveFromCloud(response.progression);

            if (!WriteProgressionSave(updated))
            {
                throw new IOException(
                    "Could not save the reconciled cloud progression.");
            }

            save = updated;
            earnedLevel.Value = definition.GetEarnedLevel(TotalXp);

            Debug.Log(
                $"[Cloud Apply] XP: {TotalXp} | Level: {Level} | " +
                $"Pending: {save.pendingCloudMatches.Count}", this);
        }
        catch (Exception exception)
        {
            if (this != null && IsSpawned && Local == this)
            {
                Debug.LogWarning(
                    "[Cloud Apply] Local progression preserved: " +
                    exception.Message, this);
            }
        }
        finally
        {
            if (this != null && IsSpawned &&
                Local == this && playerId == loadingPlayerId)
            {
                initialCloudLoadFinished = true;
            }
        }
    }


    private ProgressionSave BuildSaveFromCloud(
        CloudPlayerProgression.Profile profile)
    {
        if (profile == null ||
            profile.schemaVersion != 1 ||
            profile.totalXp < 0 ||
            profile.awardedMatchIds == null)
        {
            throw new InvalidOperationException(
                "Cloud progression is invalid.");
        }

        string environment =
            ConnectionManager.ActiveServicesEnvironment;

        var cloudIds = new HashSet<string>(
            profile.awardedMatchIds);

        var combinedIds = new HashSet<string>(
            save.awardedMatchIds);

        combinedIds.UnionWith(cloudIds);

        var updated = new ProgressionSave
        {
            totalXp = profile.totalXp,

            awardedMatchIds = new List<string>(),

            pendingCloudMatches = new List<PendingCloudMatch>()
        };

        var projectedIds = new HashSet<string>(cloudIds);

        foreach (var pending in save.pendingCloudMatches)
        {
            if (pending == null)
                continue;

            updated.pendingCloudMatches.Add(pending);

            if (pending.environment != environment)
                continue;

            if (string.IsNullOrWhiteSpace(pending.matchId) ||
                pending.damageDealt < 0 ||
                pending.kills < 0 ||
                pending.deaths < 0)
            {
                throw new InvalidOperationException(
                    "The saved upload queue contains invalid match data.");
            }

            combinedIds.Add(pending.matchId);

            // Only project XP for matches not already
            // included in the cloud progression.
            if (projectedIds.Add(pending.matchId))
            {
                updated.totalXp = checked(
                    updated.totalXp + pending.damageDealt);
            }
        }

        // Preserve historical local XP during Alpha.
        updated.totalXp = Math.Max(
            save.totalXp,
            updated.totalXp);

        updated.awardedMatchIds =
            new List<string>(combinedIds);

        return updated;
    }


    private bool WriteProgressionSave(ProgressionSave updated)
    {
        string temporaryPath = savePath + ".tmp";

        try
        {
            string json = JsonUtility.ToJson(updated);
            File.WriteAllText(temporaryPath, json);

            if (File.Exists(savePath))
            {
                File.Replace(
                    temporaryPath,
                    savePath,
                    savePath + ".bak");
            }
            else
            {
                File.Move(temporaryPath, savePath);
            }

            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            return false;
        }
    }

    [Serializable]
    private class CloudUploadResponse
    {
        public bool duplicate;
        public bool leaderboardSynced;
        public CloudPlayerProgression.Profile progression;
    }

    private void Update()
    {
        if (!IsSpawned || !IsOwner || Local != this ||
            save == null || !initialCloudLoadFinished || cloudUploadBusy ||
            Time.unscaledTime < nextCloudUploadTime)
        {
            return;
        }

        // Cloud scripts are currently configured and tested in dev.
        if (ConnectionManager.ActiveServicesEnvironment != "dev")
            return;

        if (!AuthenticationService.Instance.IsSignedIn ||
            AuthenticationService.Instance.PlayerId != playerId)
        {
            return;
        }

        var pending = save.pendingCloudMatches.Find(entry =>
            entry != null &&
            entry.environment == ConnectionManager.ActiveServicesEnvironment);

        if (pending == null)
        {
            nextCloudUploadTime = Time.unscaledTime + 1f;
            return;
        }

        _ = UploadCloudMatchAsync(pending);
    }

    private async Task UploadCloudMatchAsync(PendingCloudMatch pending)
    {
        cloudUploadBusy = true;
        string uploadingPlayerId = playerId;

        try
        {

            string metaUsername = await MetaPlayerIdentity.GetUsernameAsync();

            var parameters = new Dictionary<string, object>
            {
                { "matchId", pending.matchId },
                { "damageDealt", pending.damageDealt },
                { "kills", pending.kills },
                { "deaths", pending.deaths },
                { "completed", pending.completed },
                { "playerLevel", definition.GetEarnedLevel(TotalXp) },
                { "playerTotalXp", TotalXp },
            };

            // Include the cached Meta username when available.
            if (!string.IsNullOrWhiteSpace(metaUsername))
            {
                parameters["playerName"] = metaUsername;
            }

            var response = await CloudCodeService.Instance
                .CallEndpointAsync<CloudUploadResponse>(
                    "TT_SubmitMatchResult",
                    parameters);


            // An old player object must not write after a scene change.
            // The saved queue remains available to the next player object.
            if (this == null || !IsSpawned || !IsOwner ||
                Local != this ||
                !AuthenticationService.Instance.IsSignedIn ||
                AuthenticationService.Instance.PlayerId != uploadingPlayerId)
            {
                return;
            }

            var profile = response?.progression;

            if (profile == null ||
                profile.schemaVersion != 1 ||
                profile.awardedMatchIds == null ||
                !profile.awardedMatchIds.Contains(pending.matchId))
            {
                throw new InvalidOperationException(
                    "Cloud response did not confirm this match.");
            }

            if (!response.leaderboardSynced)
            {
                throw new InvalidOperationException(
                    "Progression saved, but leaderboard synchronization failed.");
            }

            CloudPlayerProgression.UpdateFromConfirmedUpload(
                uploadingPlayerId,
                pending.environment,
                profile);

            var updated = BuildSaveFromCloud(profile);
            updated.pendingCloudMatches.RemoveAll(entry =>
                entry != null &&
                entry.matchId == pending.matchId &&
                entry.environment == pending.environment);

            if (!WriteProgressionSave(updated))
            {
                throw new IOException(
                    "Could not save the upload acknowledgement.");
            }

            save = updated;
            earnedLevel.Value = definition.GetEarnedLevel(TotalXp);
            cloudUploadFailures = 0;
            nextCloudUploadTime = Time.unscaledTime + 1f;

            Debug.Log(
                $"[Cloud Upload] Confirmed: {pending.matchId} | " +
                $"Duplicate: {response.duplicate} | " +
                $"Cloud XP: {profile.totalXp} | " +
                $"Pending: {save.pendingCloudMatches.Count}", this);
        }
        catch (Exception exception)
        {
            if (this == null || !IsSpawned || Local != this)
                return;

            cloudUploadFailures = Math.Min(cloudUploadFailures + 1, 5);

            float retrySeconds = Mathf.Min(
                60f,
                5f * Mathf.Pow(2f, cloudUploadFailures - 1));

            nextCloudUploadTime = Time.unscaledTime + retrySeconds;

            Debug.LogWarning(
                $"[Cloud Upload] Match remains queued: {pending.matchId} | " +
                $"Retry in {retrySeconds:0}s | {exception.Message}", this);
        }
        finally
        {
            cloudUploadBusy = false;
        }
    }

    public override void OnNetworkDespawn()
    {
        if (Local == this)
            Local = null;

        base.OnNetworkDespawn();
    }
}
