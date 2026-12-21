
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Services.Core;
using Unity.Services.Authentication;
using Unity.Services.Leaderboards;

public class GlobalLeaderboardController : MonoBehaviour
{
    private const string LeaderboardId = "TT_Global_XP";

    [Header("Leaderboard UI")]
    [SerializeField] private Transform content;
    [SerializeField] private GlobalLeaderboardRow rowPrefab;

    [Header("Player Progression")]
    [SerializeField]
    private PlayerProgressionDefinition progressionDefinition;

    [Header("Refresh Settings")]
    [SerializeField, Range(1, 100)]
    private int maximumPlayers = 100;

    private bool isLoading;

    private readonly List<GlobalLeaderboardRow> rows = new();

    private static List<LeaderboardEntry> cachedEntries;
    private static string cacheKey;

    [Serializable]
    private class PlayerMetadata
    {
        public string playerName;
        public int playerLevel;
        public long totalXp;
        public long totalDamageDealt;
        public long totalKills;
        public long totalDeaths;
        public long matchesCompleted;
        public long matchesInterrupted;
    }

    private class LeaderboardEntry
    {
        public int rank;
        public string playerName;
        public int playerLevel;
        public long totalXp;
        public long score;
        public long kills;
        public long deaths;
        public long matches;
    }

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        cachedEntries = null;
        cacheKey = null;
    }

    private IEnumerator Start()
    {
        if (content == null ||
            rowPrefab == null ||
            progressionDefinition == null)
        {
            Debug.LogError(
                "[Global Leaderboard] Missing Inspector references.");

            yield break;
        }

        while (!IsAuthenticated())
        {
            yield return new WaitForSecondsRealtime(1f);
        }

        string currentKey = GetCacheKey();

        if (cacheKey != currentKey)
        {
            cachedEntries = null;
            cacheKey = currentKey;
        }

        // Immediately restore previously retrieved rankings.
        if (cachedEntries != null)
        {
            DisplayEntries(cachedEntries);

            Debug.Log(
                "[Global Leaderboard] Cached rankings restored.");
        }
        else
        {
            // Initial retrieval must not depend on cloud uploads.
            RefreshLeaderboard();
        }

        // Wait for the local network player to become available.
        while (PlayerProgression.Local == null)
        {
            yield return new WaitForSecondsRealtime(1f);
        }

        // If an upload is pending, retain the current rankings
        // until synchronization completes.
        while (PlayerProgression.Local == null ||
               !PlayerProgression.Local.IsCloudSyncComplete)
        {
            yield return new WaitForSecondsRealtime(1f);
        }

        // Avoid overlapping leaderboard requests.
        while (isLoading)
        {
            yield return null;
        }

        RefreshLeaderboard();
    }

    private bool IsAuthenticated()
    {
        return UnityServices.State ==
            ServicesInitializationState.Initialized &&
            AuthenticationService.Instance.IsSignedIn;
    }

    private string GetCacheKey()
    {
        return ConnectionManager.ActiveServicesEnvironment +
            ":" + AuthenticationService.Instance.PlayerId;
    }

    [ContextMenu("Refresh Global Leaderboard")]
    public async void RefreshLeaderboard()
    {
        if (isLoading || !IsAuthenticated())
            return;

        if (content == null ||
            rowPrefab == null ||
            progressionDefinition == null)
        {
            Debug.LogError(
                "[Global Leaderboard] Missing Inspector references.");

            return;
        }

        isLoading = true;

        string requestKey = GetCacheKey();

        try
        {
            var scores = await LeaderboardsService.Instance
                .GetScoresAsync(
                    LeaderboardId,
                    new GetScoresOptions
                    {
                        Limit = maximumPlayers,
                        IncludeMetadata = true
                    });

            if (!IsAuthenticated() ||
                GetCacheKey() != requestKey)
            {
                return;
            }

            var updatedEntries =
                new List<LeaderboardEntry>();

            foreach (var player in scores.Results)
            {
                PlayerMetadata metadata =
                    new PlayerMetadata();

                if (!string.IsNullOrWhiteSpace(player.Metadata))
                {
                    try
                    {
                        metadata =
                            JsonUtility.FromJson<PlayerMetadata>(
                                player.Metadata)
                            ?? new PlayerMetadata();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning(
                            "[Global Leaderboard] Invalid metadata: " +
                            exception.Message);
                    }
                }

                string displayName =
                    string.IsNullOrWhiteSpace(metadata.playerName)
                    ? player.PlayerName
                    : metadata.playerName;

                updatedEntries.Add(new LeaderboardEntry
                {
                    rank = player.Rank + 1,
                    playerName = displayName,
                    playerLevel = metadata.playerLevel,
                    totalXp = metadata.totalXp,
                    score = (long)player.Score,
                    kills = metadata.totalKills,
                    deaths = metadata.totalDeaths,
                    matches = metadata.matchesCompleted
                });
            }

            // Replace the cache only after successful retrieval.
            cachedEntries = updatedEntries;
            cacheKey = requestKey;

            if (this == null)
                return;

            DisplayEntries(cachedEntries);

            Debug.Log(
                $"[Global Leaderboard] Loaded " +
                $"{cachedEntries.Count} players.");
        }
        catch (Exception exception)
        {
            // Retain existing cached rankings and visible rows.
            Debug.LogWarning(
                "[Global Leaderboard] Refresh failed. " +
                "Existing rankings retained. " +
                exception.Message);
        }
        finally
        {
            isLoading = false;
        }
    }

    private void DisplayEntries(
        List<LeaderboardEntry> entries)
    {
        ClearRows();

        foreach (var entry in entries)
        {
            int level = entry.playerLevel > 0
                ? entry.playerLevel
                : progressionDefinition.GetEarnedLevel(entry.totalXp);

            var row = Instantiate(rowPrefab, content);

            row.SetData(
                entry.rank,
                entry.playerName,
                level,
                entry.score,
                entry.kills,
                entry.deaths,
                entry.matches
            );

            rows.Add(row);
        }
    }

    private void ClearRows()
    {
        foreach (var row in rows)
        {
            if (row != null)
            {
                row.gameObject.SetActive(false);
                Destroy(row.gameObject);
            }
        }

        rows.Clear();
    }
}
