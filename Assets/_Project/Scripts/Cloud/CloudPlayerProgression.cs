using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Services.Authentication;
using Unity.Services.CloudCode;

public static class CloudPlayerProgression
{
    [Serializable]
    public class Profile
    {
        public int schemaVersion;
        public long totalXp;
        public long totalDamageDealt;
        public long totalKills;
        public long totalDeaths;
        public long matchesCompleted;
        public long matchesInterrupted;
        public List<string> awardedMatchIds;
        public string updatedAtUtc;
    }

    [Serializable]
    public class LoadResponse
    {
        public bool exists;
        public Profile progression;
    }

    public static LoadResponse Cached { get; private set; }
    public static bool IsLoaded => Cached != null;

    private static Task loadTask;
    private static string accountKey;
    private static int generation;

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        generation++;
        Cached = null;
        loadTask = null;
        accountKey = null;
    }


    public static Task LoadOnceAsync()
    {
        var authentication = AuthenticationService.Instance;

        if (!authentication.IsSignedIn)
            return Task.CompletedTask;

        string key = ConnectionManager.ActiveServicesEnvironment
            + ":" + authentication.PlayerId;

        if (accountKey != key)
        {
            Reset();
            accountKey = key;
        }

        // Reuse successfully retrieved progression.
        if (Cached != null)
            return Task.CompletedTask;

        // Reuse an active request, but allow a failed
        // request to be retried on the next invocation.
        if (loadTask != null && !loadTask.IsCompleted)
            return loadTask;

        loadTask = LoadAsync(generation);

        return loadTask;
    }


    public static void UpdateFromConfirmedUpload(
    string expectedPlayerId,
    string expectedEnvironment,
    Profile profile)
    {
        var authentication = AuthenticationService.Instance;

        string expectedKey =
            expectedEnvironment + ":" + expectedPlayerId;

        if (!authentication.IsSignedIn ||
            authentication.PlayerId != expectedPlayerId ||
            ConnectionManager.ActiveServicesEnvironment != expectedEnvironment ||
            accountKey != expectedKey)
        {
            return;
        }

        if (profile == null ||
            profile.schemaVersion != 1 ||
            profile.totalXp < 0 ||
            profile.awardedMatchIds == null)
        {
            throw new InvalidOperationException(
                "Invalid confirmed cloud profile.");
        }

        // Prevent an older, unfinished read replacing this newer profile.
        generation++;

        Cached = new LoadResponse
        {
            exists = true,
            progression = profile
        };
    }

    private static async Task LoadAsync(int requestGeneration)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var response = await CloudCodeService.Instance
                .CallEndpointAsync<LoadResponse>(
                    "TT_GetPlayerProgression",
                    new Dictionary<string, object>());

            if (requestGeneration != generation ||
                !Application.isPlaying)
                return;

            if (response == null ||
                (response.exists &&
                 (response.progression == null ||
                  response.progression.schemaVersion != 1)))
            {
                throw new InvalidOperationException(
                    "Invalid cloud progression response.");
            }

            Cached = response;

            Debug.Log(
                $"[Cloud Progression] Loaded in " +
                $"{timer.ElapsedMilliseconds} ms | " +
                $"Exists: {response.exists}");
        }
        catch (Exception exception)
        {
            if (requestGeneration == generation)
            {
                Debug.LogWarning(
                    "[Cloud Progression] Load failed: " +
                    exception.Message);
            }
        }
    }
}