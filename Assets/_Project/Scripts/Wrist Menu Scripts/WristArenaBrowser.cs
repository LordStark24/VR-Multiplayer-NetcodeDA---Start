using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class WristArenaBrowser : MonoBehaviour
{
    [Serializable]
    public class ArenaRow
    {
        public GameObject root;
        public TMP_Text label;
        public Button joinButton;

        [NonSerialized] public string sessionId;
    }

    [SerializeField] private Button refreshButton;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private ArenaRow[] rows = new ArenaRow[3];

    private ConnectionManager connection;
    private int displayedCount;
    private bool joining;

    private void Awake()
    {
        foreach (var row in rows)
        {
            ArenaRow selectedRow = row;

            row.joinButton.onClick.AddListener(
                () => JoinArena(selectedRow));
        }
    }

    private void OnEnable()
    {
        ClearRows();

        connection =
            UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();

        if (connection == null)
        {
            statusText.text = "Waiting for connection.";
            refreshButton.interactable = false;
            return;
        }

        connection.ArenaSearchStarted += OnSearchStarted;
        connection.ArenaFound += OnArenaFound;
        connection.ArenaSearchFinished += OnSearchFinished;

        refreshButton.onClick.AddListener(RefreshSessions);
        refreshButton.interactable = !joining;

        statusText.text = joining
            ? "Joining arena..."
            : "Select Refresh to find arenas.";
    }

    private void OnDisable()
    {
        if (connection != null)
        {
            connection.ArenaSearchStarted -= OnSearchStarted;
            connection.ArenaFound -= OnArenaFound;
            connection.ArenaSearchFinished -= OnSearchFinished;
        }

        refreshButton.onClick.RemoveListener(RefreshSessions);
    }

    private void RefreshSessions()
    {
        if (connection != null)
            connection.FindRunningArenas();
    }

    private async void JoinArena(ArenaRow row)
    {
        if (joining ||
            connection == null ||
            connection.IsBusy ||
            string.IsNullOrEmpty(row.sessionId))
        {
            return;
        }

        joining = true;
        refreshButton.interactable = false;

        foreach (var arenaRow in rows)
            arenaRow.joinButton.interactable = false;

        statusText.text = "Joining arena...";

        string message = "Joined arena.";

        try
        {
            await connection.JoinRunningArenaAsync(row.sessionId);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"[Arena Browser] Could not join: {exception.Message}",
                this);

            message = exception.Message;

            // If travel already began, recover back to the hub.
            if (connection != null &&
                !connection.IsBusy &&
                connection.ExpectedMansionPlayerIds != null)
            {
                try
                {
                    await connection.ReturnToSocialHubAsync();
                    message = "Could not join. Back in the Social Hub.";
                }
                catch (Exception recoveryException)
                {
                    Debug.LogWarning(
                        $"[Arena Browser] Return failed: " +
                        recoveryException.Message,
                        this);

                    message = "Could not return to the Social Hub.";
                }
            }
        }
        finally
        {
            joining = false;

            if (this != null)
            {
                bool inHub =
                    connection != null &&
                    connection.CurrentSession != null &&
                    !connection.IsBusy &&
                    connection.ExpectedMansionPlayerIds == null;

                refreshButton.interactable = inHub;

                foreach (var arenaRow in rows)
                {
                    arenaRow.joinButton.interactable =
                        inHub &&
                        !string.IsNullOrEmpty(arenaRow.sessionId);
                }

                statusText.text = message;
            }
        }
    }

    private void ClearRows()
    {
        displayedCount = 0;

        foreach (var row in rows)
        {
            row.sessionId = null;
            row.root.SetActive(false);
        }
    }

    private void OnSearchStarted()
    {
        ClearRows();
        refreshButton.interactable = false;
        statusText.text = "Finding public arenas...";
    }

    private void OnArenaFound(
        string sessionId,
        string sessionName,
        int players,
        int maximumPlayers)
    {
        if (displayedCount >= rows.Length)
            return;

        var row = rows[displayedCount];
        displayedCount++;

        row.sessionId = sessionId;
        row.label.text =
            $"{sessionName} · {players}/{maximumPlayers}";

        // Enabled when we implement joining.
        row.joinButton.interactable = !joining;
        row.root.SetActive(true);
    }

    private void OnSearchFinished(string message)
    {
        refreshButton.interactable = true;
        statusText.text = message;
    }
}