using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class WristLeaveGame : MonoBehaviour
{
    [SerializeField] private GameObject confirmationPanel;
    [SerializeField] private TMP_Text confirmationMessage;
    [SerializeField] private Button confirmButton;
    [SerializeField] private Button cancelButton;
    [SerializeField] private GameObject settingsPage;
    [SerializeField] private GameObject playPage;
    [SerializeField] private Button returnToLobbyButton;

    private bool settingsWasVisible;
    private bool playWasVisible;

    private ConnectionManager connection;
    private bool leaveRequested;

    private void Awake()
    {
        if (confirmationPanel == null ||
            confirmationMessage == null ||
            confirmButton == null ||
            cancelButton == null)
        {
            Debug.LogError(
                "[Leave Game] Assign all confirmation references.", this);

            enabled = false;
            return;
        }

        confirmationPanel.SetActive(false);
    }

    public void OpenConfirmation()
    {
        if (!enabled || leaveRequested)
            return;

        connection =
            UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();

        if (connection != null && connection.IsQuitting)
            return;

        if (settingsPage == null || playPage == null)
        {
            Debug.LogError(
                "[Leave Game] Assign Settings Page and Play Page.", this);
            return;
        }

        // Avoid overwriting the saved page state if clicked again.
        if (confirmationPanel.activeSelf)
            return;

        settingsWasVisible = settingsPage.activeSelf;
        playWasVisible = playPage.activeSelf;

        settingsPage.SetActive(false);
        playPage.SetActive(false);

        bool inArena =
    UnityEngine.SceneManagement.SceneManager
        .GetActiveScene().name == "ZombieMansionLevel01";

        returnToLobbyButton.gameObject.SetActive(inArena);
        returnToLobbyButton.interactable = true;

        confirmationMessage.text = inArena
            ? "Leave this arena or quit the game?"
            : "Quit Triple Threat VR?";
        confirmButton.interactable = true;
        cancelButton.interactable = true;

        confirmationPanel.SetActive(true);
    }

    public void CancelLeave()
    {
        if (!enabled || leaveRequested)
            return;

        if (!confirmationPanel.activeSelf)
            return;

        confirmationPanel.SetActive(false);

        settingsPage.SetActive(settingsWasVisible);
        playPage.SetActive(playWasVisible);
    }

    public async void ReturnToLobby()
    {
        if (!enabled ||
            leaveRequested ||
            !confirmationPanel.activeInHierarchy)
        {
            return;
        }

        connection =
            UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();

        if (connection == null)
        {
            confirmationMessage.text = "Connection manager unavailable.";
            return;
        }

        if (connection.IsQuitting)
            return;

        var travel = connection.GetComponent<MansionTravelManager>();

        if (connection.IsBusy ||
            (travel != null && travel.IsPreparing))
        {
            confirmationMessage.text =
                "Please wait for the current operation to finish.";
            return;
        }

        if (UnityEngine.SceneManagement.SceneManager
            .GetActiveScene().name != "ZombieMansionLevel01")
        {
            returnToLobbyButton.gameObject.SetActive(false);
            confirmationMessage.text = "Quit Triple Threat VR?";
            return;
        }

        leaveRequested = true;
        confirmButton.interactable = false;
        cancelButton.interactable = false;
        returnToLobbyButton.interactable = false;
        confirmationMessage.text = "Returning to lobby...";

        try
        {
            await connection.ReturnToSocialHubAsync();

            if (this == null)
                return;

            leaveRequested = false;
            CancelLeave();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"[Leave Game] Return failed: {exception.Message}", this);

            if (this == null)
                return;

            leaveRequested = false;
            confirmationMessage.text =
                "Could not return to the lobby. " +
                "You can try again or quit the game.";

            confirmButton.interactable = true;
            cancelButton.interactable = true;
            returnToLobbyButton.interactable = true;
        }
    }

    public async void ConfirmLeave()
    {
        if (!enabled ||
            leaveRequested ||
            !confirmationPanel.activeInHierarchy)
        {
            return;
        }

        connection = UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();

        if (connection == null)
        {
            confirmationMessage.text =
                "Connection manager unavailable. Cancel and try again.";
            return;
        }

        leaveRequested = true;
        confirmButton.interactable = false;
        cancelButton.interactable = false;
        returnToLobbyButton.interactable = false;
        confirmationMessage.text = "Leaving...";

        try
        {
            await connection.QuitGameAsync();
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"[Leave Game] {exception.Message}", this);

            if (this == null)
                return;

            confirmationMessage.text = exception.Message;

            // A busy connection rejects quitting before cleanup starts.
            if (connection != null && !connection.IsQuitting)
            {
                leaveRequested = false;
                confirmButton.interactable = true;
                cancelButton.interactable = true;
                returnToLobbyButton.interactable = true;
            }
        }
    }
}