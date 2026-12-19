#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Unity.Services.Authentication;
using Unity.Services.CloudCode;
using Unity.Services.Core;
using System.IO;

public static class TTCloudProgressionTest
{
    private static bool busy;

    [Serializable]
    public class Response
    {
        public bool exists;
        public Progression progression;
    }

    [Serializable]
    public class Progression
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

    [MenuItem("Tools/Triple Threat/Test Cloud Progression Read")]
    private static async void Run()
    {
        if (busy)
            return;

        if (!Application.isPlaying ||
            UnityServices.State != ServicesInitializationState.Initialized ||
            !AuthenticationService.Instance.IsSignedIn)
        {
            Debug.LogWarning(
                "[Cloud Test] Enter Play Mode and connect to SocialHub first.");
            return;
        }

        busy = true;

        try
        {
            string playerId = AuthenticationService.Instance.PlayerId;

            var response = await CloudCodeService.Instance
                .CallEndpointAsync<Response>(
                    "TT_GetPlayerProgression",
                    new Dictionary<string, object>());

            Debug.Log(
                $"[Cloud Test] Player: {playerId}\n" +
                JsonUtility.ToJson(response, true));
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
        finally
        {
            busy = false;
        }
    }
    [Serializable]
public class MigrationResponse
{
    public bool migrated;
    public Progression progression;
}

[MenuItem("Tools/Triple Threat/Import Local Progression")]
private static async void ImportLocalProgression()
{
    if (busy)
        return;

    if (!Application.isPlaying ||
        UnityServices.State != ServicesInitializationState.Initialized ||
        !AuthenticationService.Instance.IsSignedIn)
    {
        Debug.LogWarning(
            "[Cloud Import] Enter Play Mode and connect to SocialHub first.");
        return;
    }

    if (ConnectionManager.ActiveServicesEnvironment != "dev")
    {
        Debug.LogWarning("[Cloud Import] This test requires dev.");
        return;
    }

    if (UnityEngine.SceneManagement.SceneManager
        .GetActiveScene().name != "Start Scene")
    {
        Debug.LogWarning("[Cloud Import] Return to SocialHub first.");
        return;
    }

    busy = true;

    try
    {
        string playerId = AuthenticationService.Instance.PlayerId;

        string path = Path.Combine(
            Application.persistentDataPath,
            "Progression",
            playerId + ".json");

        string json = File.Exists(path)
            ? File.ReadAllText(path)
            : PlayerPrefs.GetString(
                "WCG.Progression.v1." + playerId,
                string.Empty);

        if (string.IsNullOrWhiteSpace(json))
        {
            Debug.LogWarning(
                "[Cloud Import] No local save found. Nothing imported.");
            return;
        }

        var response = await CloudCodeService.Instance
            .CallEndpointAsync(
                "TT_InitializePlayerProgression",
                new Dictionary<string, object>
                {
                    { "legacySaveJson", json }
                });

        Debug.Log(
        $"[Cloud Import RAW] Player: {playerId}\n" + response);
    }
    catch (Exception exception)
    {
        Debug.LogException(exception);
    }
    finally
    {
        busy = false;
    }
}
}
#endif