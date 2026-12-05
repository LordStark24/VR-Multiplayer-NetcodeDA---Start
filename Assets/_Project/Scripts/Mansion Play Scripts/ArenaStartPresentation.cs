using System.Collections.Generic;
using System.Linq;
using UnityEngine;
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
    private Image backdrop;
    private Text status;
    private Button returnButton;
    private bool arenaActive, locked, covered, cameraOverridden, failed, returning;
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
    }

    public void BeginArena()
    {
        if (!isActiveAndEnabled || headCamera == null || overlay == null)
        {
            Debug.LogError("[Arena Start] The local loading presentation is not ready.", this);
            return;
        }

        arenaActive = true;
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
        returning = true;
        failed = false;
        overlay.SetActive(true);
        returnButton.gameObject.SetActive(false);
        status.text = "Returning to lobby...";
        SetLocked(true);
        SetCovered(true);
    }

    public void ShowFailure()
    {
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
        arenaActive = failed = returning = interruptedExit = false;
        hasPlayed = finishedNormally = false;
        localCombatSnapshot = null;
        matchSessionId = null;
        SetCovered(false);
        SetLocked(false);
        if (overlay != null)
            overlay.SetActive(false);
        match = null;
    }

    private void Update()
    {
        if (!arenaActive || overlay == null)
            return;

        if (connection == null)
            connection = Object.FindFirstObjectByType<ConnectionManager>();
        returnButton.interactable = connection != null && !connection.IsBusy && !returning;

        if (returning || failed)
            return;

        if (interruptedExit)
        {
            TickInterruptedExit();
            return;
        }

        if (match == null)
            match = Object.FindFirstObjectByType<MansionMatchController>();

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

    private void BuildOverlay()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        overlay = new GameObject("Arena Start Overlay", typeof(RectTransform),
            typeof(Canvas), typeof(TrackedDeviceGraphicRaycaster));
        overlay.layer = LayerMask.NameToLayer("UI");
        overlay.transform.SetParent(headCamera.transform, false);
        overlay.transform.localPosition = new Vector3(0f, 0f,
            Mathf.Max(0.65f, headCamera.nearClipPlane + 0.1f));
        overlay.transform.localScale = Vector3.one * 0.001f;
        var canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = headCamera;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 32767;
        overlay.GetComponent<RectTransform>().sizeDelta = new Vector2(1000f, 600f);

        var background = Element("Cover", overlay.transform, new Vector2(10000f, 10000f), Vector2.zero);
        backdrop = background.gameObject.AddComponent<Image>();
        backdrop.color = Color.black;
        backdrop.raycastTarget = false;

        status = Label("Status", overlay.transform, new Vector2(900f, 220f), new Vector2(0f, 30f));
        status.fontSize = 44;

        var buttonRect = Element("Return To Lobby", overlay.transform,
            new Vector2(380f, 85f), new Vector2(0f, -145f));
        var buttonImage = buttonRect.gameObject.AddComponent<Image>();
        buttonImage.color = new Color(0.12f, 0.22f, 0.35f, 1f);
        returnButton = buttonRect.gameObject.AddComponent<Button>();
        returnButton.targetGraphic = buttonImage;
        returnButton.onClick.AddListener(ReturnToLobby);
        Label("Label", buttonRect, new Vector2(370f, 80f), Vector2.zero).text = "Return to lobby";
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
        EndArena();
    }

    private void OnDestroy()
    {
        if (interactors != null)
            foreach (var interactor in interactors)
                if (interactor != null)
                    interactor.selectFilters.Remove(this);
        if (overlay != null)
            Destroy(overlay);
    }
}
