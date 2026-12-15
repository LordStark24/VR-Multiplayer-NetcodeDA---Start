using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;

public class MatchLeaderboard : MonoBehaviour
{
    [SerializeField] private TMP_Text leaderboardText;

    private float nextRefreshTime;
    private readonly StringBuilder display = new StringBuilder();

    private void OnEnable()
    {
        nextRefreshTime = 0f;
    }

    private void Update()
    {
        if (leaderboardText == null ||
            Time.unscaledTime < nextRefreshTime)
            return;

        nextRefreshTime = Time.unscaledTime + 0.5f;

        var players = Object.FindObjectsByType<NetworkPlayerHealth>(
                FindObjectsSortMode.None)
            .Where(player => player.IsSpawned)
            .OrderByDescending(player => player.DamageDealt)
            .ThenByDescending(player => player.Kills)
            .ThenBy(player => player.OwnerClientId);

        display.Clear();
        display.AppendLine("MATCH LEADERBOARD");
        display.AppendLine();

        LeaderboardFormatting.AppendRow(
            display, leaderboardText,
            "PLAYER", "LEV.", "DAMAGE", "KILLS", "DEATHS");

        foreach (var player in players)
        {
            var nameTag = player.GetComponent<PlayerNameTag>();
            var progression = player.GetComponent<PlayerProgression>();

            string playerName = nameTag != null
                ? nameTag.DisplayName
                : $"Player {player.OwnerClientId}";

            string levelText =
                progression != null && progression.IsSpawned
                    ? progression.Level.ToString()
                    : "—";

            LeaderboardFormatting.AppendRow(
                display,
                leaderboardText,
                playerName,
                levelText,
                player.DamageDealt.ToString(),
                player.Kills.ToString(),
                player.Deaths.ToString());
        }

        leaderboardText.text = display.ToString();
    }
}