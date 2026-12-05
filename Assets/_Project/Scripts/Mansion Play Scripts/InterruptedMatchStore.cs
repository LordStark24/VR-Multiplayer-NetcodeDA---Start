using System;
using System.Collections.Generic;
using UnityEngine;

// Stores raw combat stats separately from completed/ranked match results.
// PlayerProgression applies finalized damage XP using the existing reward rule.
public static class InterruptedMatchStore
{
    private const string Key = "Gunner.InterruptedMatches.v1";

    [Serializable]
    public class Entry
    {
        public string matchId;
        public string recordedUtc;
        public string reason;
        public MansionMatchController.PlayerResult player;
        public bool finalized;
        public bool xpApplied;
    }

    [Serializable]
    public class Archive
    {
        public int schemaVersion;
        public List<Entry> entries = new();
    }

    public static Archive Load()
    {
        var json = PlayerPrefs.GetString(Key, string.Empty);
        if (string.IsNullOrEmpty(json))
            return new Archive { schemaVersion = 1 };
        // If stored data is malformed, leave it intact instead of overwriting it.
        var archive = JsonUtility.FromJson<Archive>(json);
        if (archive == null || archive.entries == null)
            throw new InvalidOperationException("Interrupted match archive could not be read.");
        if (archive.schemaVersion == 0)
        {
            // The earlier stats-only update had no finalization marker and
            // never awarded these entries. Recover its last recorded snapshots.
            foreach (var entry in archive.entries)
                if (entry != null)
                    entry.finalized = true;
            archive.schemaVersion = 1;
        }
        return archive;
    }

    public static void Save(Archive archive)
    {
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(archive));
        PlayerPrefs.Save();
    }

    public static void Record(string matchId, MansionMatchController.PlayerResult player,
        bool finalized = false)
    {
        if (string.IsNullOrEmpty(matchId) || player == null ||
            string.IsNullOrEmpty(player.unityPlayerId))
            throw new InvalidOperationException("The interrupted match or player identity is missing.");

        var archive = Load();
        var entry = archive.entries.Find(item => item != null && item.player != null &&
            item.matchId == matchId && item.player.unityPlayerId == player.unityPlayerId);
        if (entry == null)
        {
            entry = new Entry { matchId = matchId, player = player };
            archive.entries.Add(entry);
        }
        else
        {
            // Repeated notification for the same match cannot double-count stats.
            entry.player.damageDealt = Math.Max(entry.player.damageDealt, player.damageDealt);
            entry.player.kills = Math.Max(entry.player.kills, player.kills);
            entry.player.deaths = Math.Max(entry.player.deaths, player.deaths);
        }
        entry.finalized |= finalized;
        entry.reason = "NotEnoughPlayers";
        entry.recordedUtc = DateTime.UtcNow.ToString("o");
        Save(archive);
        Debug.Log($"[Match] Interrupted combat stats saved | Match: {matchId} | " +
            $"Damage: {entry.player.damageDealt} | Kills: {entry.player.kills} | " +
            $"Deaths: {entry.player.deaths} | No completion or placement awards.");
    }
}
