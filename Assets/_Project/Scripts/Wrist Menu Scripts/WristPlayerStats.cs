using TMPro;
using UnityEngine;

public class WristPlayerStats : MonoBehaviour
{
    [SerializeField] private TMP_Text nameField;
    [SerializeField] private TMP_Text levelText;
    [SerializeField] private TMP_Text nextLevelText;
    [SerializeField] private RectTransform xpFill;
    [SerializeField] private TMP_Text xpRemainingText;


    private float nextRefreshTime;

    private void Awake()
    {
        if (nameField == null || levelText == null ||
            nextLevelText == null || xpRemainingText == null ||
            xpFill == null)
        {
            Debug.LogError(
                "[Wrist Stats] Assign all five references.", this);
            enabled = false;
        }
    }

    private void OnEnable()
    {
        nextRefreshTime = 0f;
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefreshTime)
            return;

        nextRefreshTime = Time.unscaledTime + 0.5f;
        Refresh();
    }

    private void Refresh()
    {
        var player = PlayerProgression.Local;

        if (player == null || !player.IsSpawned || !player.IsOwner)
        {
            nameField.text = "Waiting for player...";
            levelText.text = "Level —";
            nextLevelText.text = "—";
            xpRemainingText.text = "—";
            SetFill(0f);
            return;
        }

        var nameTag = player.GetComponent<PlayerNameTag>();
        nameField.text = nameTag != null
            ? nameTag.DisplayName
            : $"Player {player.OwnerClientId}";

        var definition = player.Definition;
        var thresholds = definition != null
            ? definition.totalXpRequired : null;

        if (thresholds == null || thresholds.Length != 6)
        {
            ShowInvalidProgression();
            return;
        }

        for (int i = 1; i < thresholds.Length; i++)
        {
            if (thresholds[i] <= thresholds[i - 1])
            {
                ShowInvalidProgression();
                return;
            }
        }

        long xp = player.TotalXp;
        int level = definition.GetEarnedLevel(xp);

        levelText.text = $"Level {level}";

        if (level >= thresholds.Length)
        {
            nextLevelText.text = "MAX LEVEL";
            xpRemainingText.text = "0";
            SetFill(1f);
            return;
        }

        long startXp = thresholds[level - 1];
        long nextXp = thresholds[level];
        long remainingXp = System.Math.Max(0L, nextXp - xp);
        xpRemainingText.text = remainingXp.ToString("N0");

        float progress = (float)(
            (double)(xp - startXp) / (nextXp - startXp));

        nextLevelText.text = $"Level {level + 1}";
        SetFill(progress);
    }

    private void SetFill(float progress)
    {
        xpFill.anchorMin = Vector2.zero;
        xpFill.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        xpFill.offsetMin = Vector2.zero;
        xpFill.offsetMax = Vector2.zero;
    }

    private void ShowInvalidProgression()
    {
        levelText.text = "Level —";
        nextLevelText.text = "Progress unavailable";
        xpRemainingText.text = "—";
        SetFill(0f);
    }
}