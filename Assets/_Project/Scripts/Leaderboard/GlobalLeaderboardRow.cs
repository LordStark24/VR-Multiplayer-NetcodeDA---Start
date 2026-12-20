
using UnityEngine;
using TMPro;

public class GlobalLeaderboardRow : MonoBehaviour
{
    [Header("Player Information")]
    [SerializeField] private TMP_Text rankText;
    [SerializeField] private TMP_Text playerNameText;
    [SerializeField] private TMP_Text levelText;

    [Header("Player Statistics")]
    [SerializeField] private TMP_Text scoreText;
    [SerializeField] private TMP_Text killsText;
    [SerializeField] private TMP_Text deathsText;
    [SerializeField] private TMP_Text matchesText;

    public void SetData(
        int rank,
        string playerName,
        int level,
        long score,
        long kills,
        long deaths,
        long matches)
    {
        rankText.text = rank.ToString();
        playerNameText.text = playerName;
        levelText.text = level.ToString();

        scoreText.text = score.ToString("N0");
        killsText.text = kills.ToString("N0");
        deathsText.text = deaths.ToString("N0");
        matchesText.text = matches.ToString("N0");

        switch (rank)
        {
            case 1:
                rankText.color = new Color32(230, 184, 79, 255);
                break;

            case 2:
                rankText.color = new Color32(192, 192, 192, 255);
                break;

            case 3:
                rankText.color = new Color32(205, 127, 50, 255);
                break;

            default:
                rankText.color = Color.white;
                break;
        }
    }
}
