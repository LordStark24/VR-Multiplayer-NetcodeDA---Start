using System;
using System.Collections.Generic;
using UnityEngine;
using System.IO;
using Unity.Netcode;
using Unity.Services.Authentication;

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
    private class ProgressionSave
    {
        public long totalXp;
        public List<string> awardedMatchIds = new();
    }

    private ProgressionSave save;
    private string playerId;
    private string saveKey;
    private string savePath;

    public int Level => earnedLevel.Value;
    public PlayerProgressionDefinition Definition => definition;
    public long TotalXp => save != null ? save.totalXp : 0L;

    public static PlayerProgression Local { get; private set; }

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

    private bool TryAwardDamageXp(string matchId,
        MansionMatchController.PlayerResult localResult, string reason)
    {
        if (!IsSpawned || !IsOwner || save == null || localResult == null ||
            localResult.unityPlayerId != playerId || string.IsNullOrWhiteSpace(matchId))
            return false;

        // Both paths share the SAME saved IDs, so replay or overlap cannot
        // award this match once as interrupted and again as completed.
        if (save.awardedMatchIds.Contains(matchId))
            return true;

        long earnedXp = Math.Max(0, localResult.damageDealt);
        int previousLevel = Level;
        var updated = new ProgressionSave
        {
            totalXp = save.totalXp + Math.Min(earnedXp, long.MaxValue - save.totalXp),
            awardedMatchIds = new List<string>(save.awardedMatchIds)
        };
        updated.awardedMatchIds.Add(matchId);

        // Same file location and JSON fields as before. Only adopt the new
        // in-memory total after the XP and duplicate-award ID have been written.
        string savedJson = JsonUtility.ToJson(updated);
        try
        {
            File.WriteAllText(savePath, savedJson);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            return false;
        }

        save = updated;
        earnedLevel.Value = definition.GetEarnedLevel(TotalXp);

        Debug.Log(
            $"[Progression SAVE] File: {savePath} | JSON: {savedJson}", this);
        Debug.Log(
            $"[Progression] {reason} match | Earned: {earnedXp} XP | " +
            $"Total: {TotalXp} | Level: {previousLevel} -> {Level}", this);
        return true;
    }

    public override void OnNetworkDespawn()
    {
        if (Local == this)
            Local = null;

        base.OnNetworkDespawn();
    }
}
