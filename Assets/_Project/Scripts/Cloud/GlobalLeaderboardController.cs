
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

    [SerializeField, Min(60)]
    private float refreshInterval = 300f;

    private bool isLoading;
    private float nextRefreshTime;

    private readonly List<GlobalLeaderboardRow> rows = new();

    [Serializable]
    private class PlayerMetadata
    {
        public long totalXp;
        public long totalKills;
        public long totalDeaths;
        public long matchesCompleted;
        public long matchesInterrupted;
    }

    private IEnumerator Start()
    {
        // Wait for Unity Services and Authentication.
        while (!IsAuthenticated())
        {
            yield return new WaitForSecondsRealtime(1f);
        }

        RefreshLeaderboard();

        while (true)
        {
            yield return new WaitForSecondsRealtime(5f);

            if (Time.realtimeSinceStartup >= nextRefreshTime)
            {
                RefreshLeaderboard();
            }
        }
    }

    private bool IsAuthenticated()
    {
        return UnityServices.State ==
            ServicesInitializationState.Initialized &&
            AuthenticationService.Instance.IsSignedIn;
    }

    [ContextMenu("Refresh Global Leaderboard")]
    public async void RefreshLeaderboard()
    {
        if (isLoading ||
            Time.realtimeSinceStartup < nextRefreshTime)
            return;

        if (!IsAuthenticated())
            return;

        if (content == null ||
            rowPrefab == null ||
            progressionDefinition == null)
        {
            Debug.LogError(
                "[Global Leaderboard] Missing Inspector references.");

            nextRefreshTime =
                Time.realtimeSinceStartup + refreshInterval;

            return;
        }

        isLoading = true;

        nextRefreshTime =
            Time.realtimeSinceStartup + refreshInterval;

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

            if (this == null)
                return;

            ClearRows();

            foreach (var player in scores.Results)
            {
                PlayerMetadata metadata = new PlayerMetadata();

                if (!string.IsNullOrWhiteSpace(player.Metadata))
                {
                    metadata =
                        JsonUtility.FromJson<PlayerMetadata>(
                            player.Metadata) ?? new PlayerMetadata();
                }

                int level = progressionDefinition.GetEarnedLevel(
                    metadata.totalXp);

                var row = Instantiate(rowPrefab, content);

                row.SetData(
                    player.Rank + 1,
                    player.PlayerName,
                    level,
                    (long)player.Score,
                    metadata.totalKills,
                    metadata.totalDeaths,
                    metadata.matchesCompleted
                );

                rows.Add(row);
            }

            Debug.Log(
                $"[Global Leaderboard] Loaded {rows.Count} players.");
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"[Global Leaderboard] {exception.Message}");
        }
        finally
        {
            isLoading = false;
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
