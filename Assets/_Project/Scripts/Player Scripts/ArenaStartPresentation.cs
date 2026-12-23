using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.UI;

// Attach once to the persistent LOCAL VR Player root, never the network avatar.
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
public class ArenaStartPresentation : MonoBehaviour, IXRSelectFilter
{
    [SerializeField] private Camera headCamera;
    [SerializeField, Min(10f)] private float waitingWarningSeconds = 120f;
    [SerializeField, Min(0.01f)] private float revealFadeSeconds = 0.5f;
    [Tooltip("Distance from the head camera in metres. Applied when the overlay is created.")]
    [SerializeField, Min(0.65f)] private float messageDistance = 1.5f;
    [SerializeField] private bool coverSocialHubOnStartup = true;
    [SerializeField, Min(1f)] private float hubMessageSeconds = 4f;
    [SerializeField]
    private string[] hubMessages =
    {
        "Finding somewhere to park your digital self...",
        "Choosing an avatar colour that matches your inner personality...",
        "Checking your pockets for imaginary weapons...",
        "Convincing the lobby you're on the guest list...",
        "Polishing the doors to Triple Threat VR..."
    };

    [SerializeField]
    private string[] returnHubMessages =
    {
        "Heading back to the Social Hub...",
        "Putting the imaginary weapons away...",
        "Making room for your next grand entrance...",
        "Taking a breather between adventures...",
        "Getting the lobby ready for your return..."
    };

    private bool useReturnHubMessages;

    [Tooltip("Optional custom movement scripts only. Never assign tracking, cameras, " +
             "input action managers, network scripts, or the wrist menu.")]
    [SerializeField] private Behaviour[] additionalGameplayBehaviours;

    private ConnectionManager connection;
    private MansionMatchController match;
    private LocomotionProvider[] locomotion;
    private XRBaseInteractor[] interactors;
    private readonly Dictionary<Behaviour, bool> savedEnabled = new();
    private readonly Dictionary<GameObject, int> savedLineLayers = new();
    private GameObject overlay;
    private GameObject messageOverlay;
    private bool messagePositionPending = true;
    private Vector3 messageHeadSample;
    private float messageStableSince = -1f;
    private Image backdrop;
    private Text status;
    private Button returnButton;
    private Text returnButtonLabel;
    private bool hubActive, hubReady;
    private float nextHubMessage;
    private int hubMessageIndex;
    private readonly UnityEngine.InputSystem.InputAction retryAction = new(
        "Retry Hub Connection", UnityEngine.InputSystem.InputActionType.Button,
        "<XRController>{RightHand}/primaryButton");
    private bool arenaActive, locked, covered, cameraOverridden, failed, returning;
    private bool presentationLockRequested, comfortLockRequested;

    public bool IsGameplayLocked => locked;

    // Update the state to restore after loading/focus holds without enabling a
    // provider while the rig is locked. Used by the local turning preference.
    public void SetLocomotionPreference(LocomotionProvider provider, bool value)
    {
        if (provider == null || !provider.transform.IsChildOf(transform))
            return;
        if (locked)
        {
            savedEnabled[provider] = value;
            provider.enabled = false;
        }
        else
        {
            provider.enabled = value;
        }
    }

    // Loading/countdown and focus/tracking are independent reasons to hold
    // locomotion. Only restore the original enabled states when both clear.
    public void SetComfortLock(bool value)
    {
        comfortLockRequested = value;
        ApplyGameplayLock(presentationLockRequested || comfortLockRequested);
    }
    private int savedCullingMask;
    private CameraClearFlags savedClearFlags;
    private Color savedBackground;
    private float waitStarted, goUntil, nextStatusRefresh;
    private Font font;
    private bool hasPlayed, finishedNormally, interruptedExit, manualTest;
    private bool finalInterruptionSnapshotSaved;
    private int minimumPlayers = 2;
    private float interruptionDeadline, controllerMissingSince = -1f;
    private string matchSessionId;
    private MansionMatchController.PlayerResult localCombatSnapshot;

    public bool canProcess => isActiveAndEnabled;

    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        // uGUI button interaction is separate and remains available to XR rays.
        return !locked;
    }

    private void Awake()
    {
#if UNITY_EDITOR
        retryAction.AddBinding("<Keyboard>/r");
#endif
        if (headCamera == null)
            headCamera = GetComponentInChildren<Camera>(true);

        locomotion = GetComponentsInChildren<LocomotionProvider>(true);
        interactors = GetComponentsInChildren<XRBaseInteractor>(true);
        foreach (var interactor in interactors)
            interactor.selectFilters.Add(this);

        if (headCamera == null)
        {
            Debug.LogError("[Arena Start] Assign the local rig's Main Camera.", this);
            return;
        }

        BuildOverlay();
        // Cover before the first rendered frame. Direct arena test scenes retain
        // their existing manual-test behaviour rather than waiting for a hub join.
        if (coverSocialHubOnStartup &&
            Object.FindFirstObjectByType<MansionMatchController>() == null)
            BeginSocialHub();
    }

    private void OnEnable()
    {
        retryAction.Enable();
    }

    public void BeginSocialHub()
    {
        if (!isActiveAndEnabled || headCamera == null || overlay == null)
            return;

        // Preserve the return message selection through scene loading.
        bool wasReturning = useReturnHubMessages;

        EndArena();

        useReturnHubMessages = wasReturning;
        hubActive = true;
        hubReady = failed = returning = false;
        connection = Object.FindFirstObjectByType<ConnectionManager>();

        if (!wasReturning)
            hubMessageIndex = 0;

        overlay.SetActive(true);
        returnButtonLabel.text = "Retry connection";
        returnButton.gameObject.SetActive(false);

        if (!wasReturning || Time.unscaledTime >= nextHubMessage)
            ShowNextHubMessage();

        SetLocked(true);
        SetCovered(true);
    }

    public void CompleteSocialHub()
    {
        if (!hubActive || failed)
            return;
        hubReady = true;
        status.text = useReturnHubMessages
    ? "Welcome back to the Social Hub!"
    : "Welcome to Triple Threat VR!";
        returnButton.gameObject.SetActive(false);
        // Restore world rendering, then fade the opaque overlay away.
        SetCovered(false);
    }

    public void SetHubConnectionStatus(string message)
    {
        if (hubActive && !failed && !hubReady && status != null)
            status.text = message;
    }

    private void ShowNextHubMessage()
    {
        if (hubActive && connection != null &&
            !string.IsNullOrEmpty(connection.HubConnectionStatus))
        {
            status.text = connection.HubConnectionStatus;
            nextHubMessage = Time.unscaledTime + Mathf.Max(1f, hubMessageSeconds);
            return;
        }
        string[] messages = useReturnHubMessages
            ? returnHubMessages
            : hubMessages;

        string fallback = useReturnHubMessages
            ? "Returning to the Social Hub..."
            : "Connecting to the Social Hub...";

        if (messages != null && messages.Length > 0)
        {
            hubMessageIndex %= messages.Length;

            string message = messages[hubMessageIndex];
            hubMessageIndex = (hubMessageIndex + 1) % messages.Length;

            status.text = string.IsNullOrWhiteSpace(message)
                ? fallback
                : message;
        }
        else
        {
            status.text = fallback;
        }

        nextHubMessage =
            Time.unscaledTime + Mathf.Max(1f, hubMessageSeconds);
    }

    private void TickSocialHub()
    {
        if (connection == null)
            connection = Object.FindFirstObjectByType<ConnectionManager>();
        returnButton.interactable = connection != null && !connection.IsBusy;
        if (failed)
            return;
        if (hubReady)
        {
            backdrop.color = new Color(0f, 0f, 0f,
                Mathf.MoveTowards(backdrop.color.a, 0f,
                    Time.unscaledDeltaTime / Mathf.Max(0.01f, revealFadeSeconds)));
            if (backdrop.color.a <= 0f)
            {
                hubActive = hubReady = false;
                overlay.SetActive(false);
                SetLocked(false);
            }
            return;
        }
        if (Time.unscaledTime >= nextHubMessage)
            ShowNextHubMessage();
    }

    public void BeginArena()
    {
        if (!isActiveAndEnabled || headCamera == null || overlay == null)
        {
            Debug.LogError("[Arena Start] The local loading presentation is not ready.", this);
            return;
        }

        useReturnHubMessages = false;
        arenaActive = true;
        hubActive = hubReady = false;
        returnButtonLabel.text = "Return to lobby";
        failed = returning = false;
        hasPlayed = finishedNormally = interruptedExit = manualTest = false;
        controllerMissingSince = -1f;
        matchSessionId = null;
        localCombatSnapshot = null;
        connection = Object.FindFirstObjectByType<ConnectionManager>();
        minimumPlayers = connection != null ? connection.ArenaMinimumPlayers : 2;
        match = null;
        waitStarted = Time.realtimeSinceStartup;
        goUntil = 0f;
        nextStatusRefresh = 0f;
        overlay.SetActive(true);
        returnButton.gameObject.SetActive(false);
        status.text = "Preparing arena...";
        SetLocked(true);
        SetCovered(true);
    }

    public void BeginReturn()
    {
        if (!arenaActive || overlay == null)
            return;

        useReturnHubMessages = true;
        hubMessageIndex = 0;
        returning = true;
        failed = false;

        overlay.SetActive(true);
        returnButton.gameObject.SetActive(false);

        ShowNextHubMessage();

        SetLocked(true);
        SetCovered(true);
    }

    public void ShowFailure()
    {
        if (hubActive && overlay != null)
        {
            hubReady = false;
            failed = true;
            string reason = string.IsNullOrEmpty(connection?.ConnectionFailureMessage)
                ? "Couldn't connect to the Social Hub."
                : connection.ConnectionFailureMessage;
            status.text = reason + "\nPress A on your right controller to retry.";
#if UNITY_EDITOR
            status.text = reason + "\nPress A, or focus Game view and press R, to retry.";
#endif
            returnButtonLabel.text = "Retry connection";
            returnButton.gameObject.SetActive(true);
            overlay.SetActive(true);
            SetLocked(true);
            SetCovered(true);
            return;
        }
        if (!arenaActive || overlay == null)
            return;
        failed = true;
        returning = interruptedExit = false;
        overlay.SetActive(true);
        status.text = "Unable to finish connecting.\nReturn to the lobby and try again.";
        returnButton.gameObject.SetActive(true);
        SetLocked(true);
        SetCovered(true);
    }

    public void EndArena()
    {
        useReturnHubMessages = false;
        hubActive = hubReady = false;
        arenaActive = failed = returning = interruptedExit = false;
        hasPlayed = finishedNormally = false;
        localCombatSnapshot = null;
        matchSessionId = null;
        SetCovered(false);
        SetLocked(false);
        if (overlay != null)
            overlay.SetActive(false);
        if (messageOverlay != null)
            messageOverlay.SetActive(false);
        match = null;
    }

    private void Update()
    {
        if (connection == null)
            connection = Object.FindFirstObjectByType<ConnectionManager>();

        // Intentional quitting must not trigger connection recovery
        // or the interrupted-match return flow.
        if (connection != null && connection.IsQuitting)
            return;

        // Recovery input must not depend on an EventSystem, visible ray, or a
        // successful network connection. Only consume it on the hub failure screen.
        if (hubActive && failed && retryAction.WasPressedThisFrame() && Application.isFocused)
            OnPresentationButton();

        if (hubActive && overlay != null)
        {
            TickSocialHub();
            return;
        }
        if (!arenaActive || overlay == null)
            return;

        if (connection == null)
            connection = Object.FindFirstObjectByType<ConnectionManager>();
        returnButton.interactable = connection != null && !connection.IsBusy && !returning;

        if (returning)
        {
            if (!failed && Time.unscaledTime >= nextHubMessage)
                ShowNextHubMessage();

            return;
        }

        if (failed)
            return;

        if (interruptedExit)
        {
            TickInterruptedExit();
            return;
        }

        if (match == null)
            match = Object.FindFirstObjectByType<MansionMatchController>();

        var joiningNetwork = Unity.Netcode.NetworkManager.Singleton;

        bool localPlayerReady =
            connection != null &&
            !connection.IsBusy &&
            connection.CurrentSession != null &&
            joiningNetwork != null &&
            joiningNetwork.IsConnectedClient &&
            joiningNetwork.LocalClient?.PlayerObject != null &&
            joiningNetwork.LocalClient.PlayerObject.IsSpawned;

        if (!localPlayerReady)
        {
            SetLocked(true);
            SetCovered(true);
            overlay.SetActive(true);

            status.text = "Connecting to arena...";

            bool longWait =
                Time.realtimeSinceStartup - waitStarted >= waitingWarningSeconds;

            returnButton.gameObject.SetActive(longWait);
            return;
        }

        bool hasMatch = match != null && match.IsSpawned;
        var phase = hasMatch ? match.CurrentPhase :
            MansionMatchController.MatchPhase.WaitingForPlayers;

        if (hasMatch)
        {
            minimumPlayers = match.MinimumPlayersToContinue;
            manualTest = match.IsManualTest;
            if (phase == MansionMatchController.MatchPhase.Playing)
                hasPlayed = true;
            if (phase == MansionMatchController.MatchPhase.Finished)
                finishedNormally = true;
            if (phase == MansionMatchController.MatchPhase.Countdown ||
                phase == MansionMatchController.MatchPhase.Playing ||
                phase == MansionMatchController.MatchPhase.Interrupted)
                CaptureLocalCombatStats();
        }

        var network = Unity.Netcode.NetworkManager.Singleton;
        int connected = network != null && network.IsListening
            ? network.ConnectedClientsIds.Count : 0;
        bool belowMinimumAfterStart = hasPlayed && !finishedNormally && !manualTest &&
            connected < minimumPlayers;
        if (phase == MansionMatchController.MatchPhase.Interrupted || belowMinimumAfterStart)
        {
            BeginInterruptedExit();
            return;
        }

        // Losing/replacing a controller must not turn a running game into a new ready check.
        if (hasPlayed && !finishedNormally && (!hasMatch ||
            phase == MansionMatchController.MatchPhase.WaitingForPlayers ||
            phase == MansionMatchController.MatchPhase.Countdown))
        {
            SetLocked(true);
            overlay.SetActive(true);
            SetCovered(true);
            returnButton.gameObject.SetActive(false);
            status.text = "Restoring match connection...";
            if (controllerMissingSince < 0f)
                controllerMissingSince = Time.realtimeSinceStartup;
            if (Time.realtimeSinceStartup - controllerMissingSince >= 10f)
                ShowFailure();
            return;
        }
        controllerMissingSince = -1f;

        if (phase == MansionMatchController.MatchPhase.WaitingForPlayers)
        {
            SetLocked(true);
            SetCovered(true);
            overlay.SetActive(true);
            goUntil = 0f;
            bool longWait = Time.realtimeSinceStartup - waitStarted >= waitingWarningSeconds;
            returnButton.gameObject.SetActive(longWait);
            if (Time.unscaledTime >= nextStatusRefresh)
            {
                nextStatusRefresh = Time.unscaledTime + 0.25f;
                status.text = longWait
                    ? "Still waiting for players.\nYou can return to the lobby."
                    : ReadyMessage();
            }
            return;
        }

        returnButton.gameObject.SetActive(false);
        SetCovered(false);
        backdrop.color = new Color(0f, 0f, 0f,
            Mathf.MoveTowards(backdrop.color.a, 0f,
                Time.unscaledDeltaTime / revealFadeSeconds));

        if (phase == MansionMatchController.MatchPhase.Countdown)
        {
            SetLocked(true);
            overlay.SetActive(true);
            float remaining = match.SecondsRemaining;
            status.text = remaining > match.CountdownDuration
                ? "Get ready..."
                : remaining > 0f ? Mathf.CeilToInt(remaining).ToString() : "Get ready...";
            goUntil = 0f;
        }
        else if (phase == MansionMatchController.MatchPhase.Playing)
        {
            SetLocked(false);
            if (goUntil == 0f)
                goUntil = Time.unscaledTime + 0.8f;
            status.text = "GO!";
            overlay.SetActive(Time.unscaledTime < goUntil);
        }
        else // Finished: preserve the existing score/save/return pipeline.
        {
            SetLocked(true);
            overlay.SetActive(false);
        }
    }

    private void CaptureLocalCombatStats()
    {
        var network = Unity.Netcode.NetworkManager.Singleton;
        var player = network != null ? network.LocalClient?.PlayerObject : null;
        if (player == null || connection == null || connection.CurrentSession == null)
            return;
        var health = player.GetComponent<NetworkPlayerHealth>();
        if (health == null || !health.IsSpawned)
            return;
        var nameTag = player.GetComponent<PlayerNameTag>();
        matchSessionId = connection.CurrentSession.Id;
        localCombatSnapshot = new MansionMatchController.PlayerResult
        {
            unityPlayerId = connection.LocalPlayerId,
            playerLabel = nameTag != null ? nameTag.DisplayName : connection.LocalDisplayName,
            damageDealt = health.DamageDealt,
            kills = health.Kills,
            deaths = health.Deaths
        };
    }

    private void BeginInterruptedExit()
    {
        interruptedExit = true;
        finalInterruptionSnapshotSaved = false;
        float delay = match != null && match.IsSpawned
            ? match.InterruptedSecondsRemaining : MansionMatchController.InterruptedReturnDelay;
        interruptionDeadline = Time.realtimeSinceStartup + delay;
        if (match != null)
            match.InterruptLocally();

        SetLocked(true);
        SetCovered(true);
        overlay.SetActive(true);
        returnButton.gameObject.SetActive(false);

        try
        {
            if (localCombatSnapshot != null)
                InterruptedMatchStore.Record(matchSessionId, localCombatSnapshot);
            else
                Debug.LogWarning("[Match] No local combat snapshot was available for this interruption.");
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, this);
        }

        foreach (var playlist in Object.FindObjectsByType<SceneMusicPlaylist>(FindObjectsSortMode.None))
            playlist.FadeOutForInterruptedMatch();

        Debug.LogWarning($"[Match] Interrupted exit | Minimum: {minimumPlayers} | " +
            $"Controller spawned: {match != null && match.IsSpawned}");
        TickInterruptedExit();
    }

    private void TickInterruptedExit()
    {
        // Allow already-in-flight combat confirmations to settle during the exit delay.
        CaptureLocalCombatStats();
        float seconds = Mathf.Max(0f, interruptionDeadline - Time.realtimeSinceStartup);
        status.text = "Not enough players to continue.\nReturning to lobby... " + Mathf.CeilToInt(seconds);
        if (seconds <= 0f && connection != null && !connection.IsBusy)
        {
            if (!finalInterruptionSnapshotSaved)
            {
                finalInterruptionSnapshotSaved = true;
                try
                {
                    if (localCombatSnapshot != null)
                        InterruptedMatchStore.Record(matchSessionId, localCombatSnapshot, finalized: true);
                    if (PlayerProgression.Local != null)
                        PlayerProgression.Local.AwardPendingInterruptedMatches();
                }
                catch (System.Exception exception)
                {
                    Debug.LogException(exception, this);
                }
            }
            ReturnToLobby();
        }
    }

    private string ReadyMessage()
    {
        var session = connection != null ? connection.CurrentSession : null;
        var expected = connection != null ? connection.ExpectedMansionPlayerIds : null;
        if (session == null || expected == null || expected.Length == 0)
            return "Connecting to arena...";

        int ready = expected.Count(id => session.Players.Any(player =>
            player.Id == id &&
            player.Properties.TryGetValue("mansion_ready", out var property) &&
            property.Value == session.Id));
        return $"Preparing arena\n{ready} of {expected.Length} players ready";
    }

    private void SetLocked(bool value)
    {
        presentationLockRequested = value;
        ApplyGameplayLock(presentationLockRequested || comfortLockRequested);
    }

    private void ApplyGameplayLock(bool value)
    {
        if (locked == value)
            return;
        locked = value;
        if (value)
        {
            foreach (var provider in locomotion)
                DisableForWait(provider);
            if (additionalGameplayBehaviours != null)
                foreach (var behaviour in additionalGameplayBehaviours)
                    DisableForWait(behaviour);
        }
        else
        {
            foreach (var pair in savedEnabled)
                if (pair.Key != null)
                    pair.Key.enabled = pair.Value;
            savedEnabled.Clear();
        }
    }

    private void DisableForWait(Behaviour behaviour)
    {
        if (behaviour == null || behaviour == this || behaviour is Camera ||
            behaviour is Unity.Netcode.NetworkBehaviour || savedEnabled.ContainsKey(behaviour))
            return;
        savedEnabled.Add(behaviour, behaviour.enabled);
        behaviour.enabled = false;
    }

    private void SetCovered(bool value)
    {
        if (value && !covered)
        {
            messagePositionPending = true;
            messageStableSince = -1f;
        }

        covered = value;
        if (headCamera == null)
            return;
        if (covered)
        {
            if (!cameraOverridden)
            {
                savedCullingMask = headCamera.cullingMask;
                savedClearFlags = headCamera.clearFlags;
                savedBackground = headCamera.backgroundColor;
                cameraOverridden = true;
                // Keep the local controller UI rays visible on the neutral screen.
                foreach (var line in GetComponentsInChildren<LineRenderer>(true))
                {
                    if (!savedLineLayers.ContainsKey(line.gameObject))
                    {
                        savedLineLayers.Add(line.gameObject, line.gameObject.layer);
                        line.gameObject.layer = LayerMask.NameToLayer("UI");
                    }
                }
            }
            // Keep tracking active; only the world rendering is hidden.
            headCamera.cullingMask = 1 << LayerMask.NameToLayer("UI");
            headCamera.clearFlags = CameraClearFlags.SolidColor;
            headCamera.backgroundColor = Color.black;
            backdrop.color = Color.black;
        }
        else if (cameraOverridden)
        {
            headCamera.cullingMask = savedCullingMask;
            headCamera.clearFlags = savedClearFlags;
            headCamera.backgroundColor = savedBackground;
            cameraOverridden = false;
            foreach (var pair in savedLineLayers)
                if (pair.Key != null)
                    pair.Key.layer = pair.Value;
            savedLineLayers.Clear();
        }
    }

    private async void ReturnToLobby()
    {
        if (connection == null || connection.IsBusy || returning)
            return;
        try
        {
            await connection.ReturnToSocialHubAsync();
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception, this);
            ShowFailure();
        }
    }

    private void OnPresentationButton()
    {
        if (hubActive)
        {
            if (connection == null)
                connection = Object.FindFirstObjectByType<ConnectionManager>();
            if (connection != null && !connection.IsBusy)
                connection.RetrySocialHubConnection();
            return;
        }
        ReturnToLobby();
    }

    private void LateUpdate()
    {
        if (messageOverlay == null || overlay == null || headCamera == null)
            return;

        if (!overlay.activeSelf)
        {
            messageOverlay.SetActive(false);
            return;
        }

        if (messagePositionPending)
        {
            // On the headset, wait until tracking is available.
            var headset = InputSystem.GetDevice<
                UnityEngine.InputSystem.XR.XRHMD>();

            if (!Application.isEditor &&
                (headset == null || !headset.isTracked.isPressed))
            {
                messageOverlay.SetActive(false);
                return;
            }

            // Allow startup tracking and height adjustments to settle.
            Vector3 headPosition =
                transform.InverseTransformPoint(headCamera.transform.position);

            if (messageStableSince < 0f ||
                Vector3.Distance(headPosition, messageHeadSample) > 0.025f)
            {
                messageHeadSample = headPosition;
                messageStableSince = Time.unscaledTime;
                messageOverlay.SetActive(false);
                return;
            }

            if (Time.unscaledTime - messageStableSince < 0.5f)
            {
                messageOverlay.SetActive(false);
                return;
            }

            // Place the panel ahead of the player, upright.
            Quaternion facing = Quaternion.Euler(
                0f, headCamera.transform.eulerAngles.y, 0f);

            float distance = Mathf.Max(
                0.65f, messageDistance,
                headCamera.nearClipPlane + 0.1f);

            messageOverlay.transform.SetPositionAndRotation(
                headCamera.transform.position +
                    facing * Vector3.forward * distance,
                facing);

            messagePositionPending = false;
        }

        messageOverlay.SetActive(true);
    }

    private void BuildOverlay()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        overlay = new GameObject("Arena Start Overlay", typeof(RectTransform),
            typeof(Canvas), typeof(TrackedDeviceGraphicRaycaster));
        overlay.layer = LayerMask.NameToLayer("UI");
        overlay.transform.SetParent(headCamera.transform, false);
        float distance = Mathf.Max(0.65f, messageDistance, headCamera.nearClipPlane + 0.1f);
        overlay.transform.localPosition = new Vector3(0f, 0f, distance);
        // Keep world size fixed so a larger distance reduces angular text width.
        overlay.transform.localScale = Vector3.one * 0.001f;
        var canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = headCamera;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 32766;
        overlay.GetComponent<RectTransform>().sizeDelta = new Vector2(1000f, 600f);

        var background = Element("Cover", overlay.transform, new Vector2(10000f, 10000f), Vector2.zero);
        backdrop = background.gameObject.AddComponent<Image>();
        backdrop.color = Color.black;
        backdrop.raycastTarget = false;
        // A separate canvas for text and buttons.
        // Parent it to the player root rather than the headset.
        messageOverlay = new GameObject(
            "Waiting Messages",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(TrackedDeviceGraphicRaycaster));

        messageOverlay.layer = LayerMask.NameToLayer("UI");
        messageOverlay.transform.SetParent(transform, false);
        messageOverlay.transform.localScale = Vector3.one * 0.001f;

        var messageCanvas = messageOverlay.GetComponent<Canvas>();
        messageCanvas.renderMode = RenderMode.WorldSpace;
        messageCanvas.worldCamera = headCamera;
        messageCanvas.overrideSorting = true;
        messageCanvas.sortingOrder = 32767;

        messageOverlay.GetComponent<RectTransform>().sizeDelta =
            new Vector2(1000f, 600f);

        messageOverlay.SetActive(false);

        status = Label("Status", messageOverlay.transform, new Vector2(900f, 220f), new Vector2(0f, 30f));
        status.fontSize = 44;

        var buttonRect = Element("Return To Lobby", messageOverlay.transform,
            new Vector2(380f, 85f), new Vector2(0f, -145f));
        var buttonImage = buttonRect.gameObject.AddComponent<Image>();
        buttonImage.color = new Color(0.12f, 0.22f, 0.35f, 1f);
        returnButton = buttonRect.gameObject.AddComponent<Button>();
        returnButton.targetGraphic = buttonImage;
        returnButton.onClick.AddListener(OnPresentationButton);
        returnButtonLabel = Label("Label", buttonRect, new Vector2(370f, 80f), Vector2.zero);
        returnButtonLabel.text = "Return to lobby";
        overlay.SetActive(false);
    }

    private RectTransform Element(string name, Transform parent, Vector2 size, Vector2 position)
    {
        var item = new GameObject(name, typeof(RectTransform));
        item.layer = LayerMask.NameToLayer("UI");
        var rect = item.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        return rect;
    }

    private Text Label(string name, Transform parent, Vector2 size, Vector2 position)
    {
        var text = Element(name, parent, size, position).gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = 30;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private void OnDisable()
    {
        retryAction.Disable();
        EndArena();
    }

    private void OnDestroy()
    {
        retryAction.Dispose();
        if (interactors != null)
            foreach (var interactor in interactors)
                if (interactor != null)
                    interactor.selectFilters.Remove(this);
        if (overlay != null)
            Destroy(overlay);

        if (messageOverlay != null)
            Destroy(messageOverlay);
    }
}
