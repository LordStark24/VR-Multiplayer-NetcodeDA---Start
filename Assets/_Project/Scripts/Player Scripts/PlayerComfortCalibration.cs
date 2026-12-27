using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using Unity.XR.CoreUtils;

// LOCAL VR Player only. Calibrates a shared camera/hand translation once to
// the current avatar's neutral head geometry. Never scales the avatar or devices.
[DefaultExecutionOrder(-900)]
[DisallowMultipleComponent]
public class PlayerComfortCalibration : MonoBehaviour
{
    [SerializeField] private Transform head;
    [Tooltip("Dedicated child of Camera Offset. Main Camera and both tracked hands must be children of this object.")]
    [SerializeField] private Transform heightCalibration;
    [SerializeField] private ArenaStartPresentation presentation;
    [SerializeField, Min(0.1f)] private float stableSeconds = 0.5f;
    [SerializeField, Min(0.005f)] private float calibrationMovementTolerance = 0.025f;

    private readonly List<XRDisplaySubsystem> displays = new();
    private readonly HashSet<XRDisplaySubsystem> subscribedDisplays = new();
    private readonly HashSet<XRDisplaySubsystem> unfocusedDisplays = new();
    private GravityProvider[] gravityProviders;
    private Vector3 sampledHeadPosition, sampledRootPosition;
    private float validSince = -1f, stillSince = -1f;
    private bool configured, appFocused, paused, holding = true;
    private bool calibrated, calibrationRequested = true;
    private const string ModeKey = "TripleThreat.Comfort.Seated";
    private float avatarHeadHeight;
    private Vector3 eyeToHeadOffset;
    private bool avatarHeightConfigured;

    public bool IsSeated => PlayerPrefs.GetInt(ModeKey, 0) != 0;
    public bool IsCalibrated => calibrated;
    public bool IsTrackingReady => configured && calibrated && !calibrationRequested && HasValidTrackingAndFocus();
    public float NeutralEyeHeight { get; private set; }
    public Quaternion NeutralHeadRotation { get; private set; } = Quaternion.identity;
    public int CalibrationRevision { get; private set; }

    private void Awake()
    {
        if (presentation == null)
            presentation = GetComponent<ArenaStartPresentation>();
        if (head == null && VRRigReferences.Instance != null)
            head = VRRigReferences.Instance.head;
        gravityProviders = GetComponentsInChildren<GravityProvider>(true);
        var origin = GetComponent<XROrigin>();

        configured = presentation != null && head != null &&
            origin != null && origin.CameraFloorOffsetObject != null &&
            heightCalibration != null && heightCalibration != transform &&
            heightCalibration.parent == origin.CameraFloorOffsetObject.transform &&
            heightCalibration.IsChildOf(transform) && head.IsChildOf(heightCalibration);

        if (!configured)
        {
            Debug.LogError("[Comfort] Assign Main Camera, the dedicated Height Calibration child, and Arena Start Presentation. See SETUP.md.", this);
            enabled = false;
            return;
        }

        ClearLegacyHeightOffset();
    }

    private void OnEnable()
    {
        if (!configured)
            return;
        appFocused = Application.isFocused;
        paused = false;
        validSince = stillSince = -1f;
        RefreshDisplays();
        HoldMovement();
    }

    private void Update()
    {
        if (!configured)
            return;
        RefreshDisplays();
        if (!HasValidTrackingAndFocus())
        {
            validSince = stillSince = -1f;
            HoldMovement();
            return;
        }

        if (validSince < 0f)
            validSince = Time.unscaledTime;

        // Initial tracking readiness completes before releasing movement.
        // Returning from a system menu never changes the tracking transforms.
        if (calibrated && !calibrationRequested && Time.unscaledTime - validSince >= stableSeconds)
            ReleaseMovement();
    }

    private void LateUpdate()
    {
        if (!configured || !avatarHeightConfigured || !calibrationRequested || !HasValidTrackingAndFocus())
            return;

        // Sample after tracked pose updates. A deliberate recalibration waits
        // until grounded (unless the existing loading/countdown lock holds us).
        if (calibrated && !presentation.IsGameplayLocked && !IsGrounded())
        {
            stillSince = -1f;
            return;
        }

        // Capture a neutral forward-looking pose for the camera-to-head offset.
        // This determines a fixed translation, never the avatar's size.
        if (Mathf.Abs(Vector3.Dot(head.forward, transform.up)) > 0.35f)
        {
            stillSince = -1f;
            return;
        }

        Vector3 localHead = transform.InverseTransformPoint(head.position);
        if (!IsFinite(localHead.y) || localHead.y < 0.3f || localHead.y > 2.8f)
        {
            stillSince = -1f;
            return;
        }

        if (stillSince < 0f ||
            Vector3.Distance(localHead, sampledHeadPosition) > calibrationMovementTolerance ||
            Vector3.Distance(transform.position, sampledRootPosition) > calibrationMovementTolerance)
        {
            sampledHeadPosition = localHead;
            sampledRootPosition = transform.position;
            stillSince = Time.unscaledTime;
            return;
        }

        if (validSince < 0f || Time.unscaledTime - validSince < stableSeconds ||
            Time.unscaledTime - stillSince < stableSeconds)
            return;

        // Solve camera Y from the avatar's authored head height and the existing
        // eye-to-head-bone offset. No arbitrary player-height constant is used.
        NeutralHeadRotation = Quaternion.Inverse(transform.rotation) * head.rotation;
        float boneOffsetY = (NeutralHeadRotation * eyeToHeadOffset).y;
        float desiredEyeHeight = avatarHeadHeight - boneOffsetY;
        float correctionY = desiredEyeHeight - localHead.y;
        if (!IsFinite(correctionY) || desiredEyeHeight < 0.3f || desiredEyeHeight > 3f)
        {
            Debug.LogError("[Comfort] Invalid avatar-derived eye height. No translation applied.", this);
            return;
        }
        // Translate the shared tracking parent so camera AND hands move equally.
        heightCalibration.position += transform.TransformVector(Vector3.up * correctionY);
        NeutralEyeHeight = desiredEyeHeight;
        CalibrationRevision++;
        calibrated = true;
        calibrationRequested = false;
        stillSince = -1f;
        ResetFallForce();
        ReleaseMovement();
        Debug.Log($"[Comfort] Avatar eye alignment complete | Avatar-derived eye height: {desiredEyeHeight:F3}m | Tracking-parent correction: {correctionY:F3}m | Avatar scale unchanged.", this);
    }

    // The avatar supplies its neutral head height in metres above the rig floor,
    // including the existing visual floor correction. Target offsets stay intact.
    public void ConfigureAvatarHeight(float headHeight, Vector3 headOffset)
    {
        if (!IsFinite(headHeight) || headHeight <= 0f ||
            !IsFinite(headOffset.x) || !IsFinite(headOffset.y) || !IsFinite(headOffset.z))
        {
            Debug.LogError("[Comfort] Invalid avatar head geometry.", this);
            return;
        }
        bool sameAvatarHeight = avatarHeightConfigured &&
            Mathf.Abs(avatarHeadHeight - headHeight) < 0.001f &&
            (eyeToHeadOffset - headOffset).sqrMagnitude < 0.000001f;
        avatarHeadHeight = headHeight;
        eyeToHeadOffset = headOffset;
        avatarHeightConfigured = true;
        if (sameAvatarHeight) return; // Respawning/travelling must not recenter a crouch.
        calibrationRequested = true;
        stillSince = -1f;
        if (configured) HoldMovement();
    }

    // Keep existing wrist-menu bindings compatible. Both postures use the
    // avatar's normal height; the shared translation is measured per player.
    public void RecalibrateHeight()
    {
        if (!configured)
            return;
        ClearLegacyHeightOffset();
        calibrationRequested = true;
        stillSince = -1f;
    }

    private void ClearLegacyHeightOffset()
    {
        // Remove only the translation previously owned by this component.
        // XROrigin continues to own Camera Offset for its tracking-origin mode.
        Vector3 position = heightCalibration.localPosition;
        position.y = 0f;
        heightCalibration.localPosition = position;
    }

    public void UseSeatedMode() => SetSeatedMode(true);
    public void UseStandingMode() => SetSeatedMode(false);

    public void SetSeatedMode(bool seated)
    {
        PlayerPrefs.SetInt(ModeKey, seated ? 1 : 0);
        PlayerPrefs.Save();
        RecalibrateHeight();
    }

    [ContextMenu("Recalibrate Height (Play Mode)")]
    private void RecalibrateFromInspector()
    {
        if (Application.isPlaying)
            RecalibrateHeight();
    }

    private bool HasValidTrackingAndFocus()
    {
        if (!appFocused || paused || unfocusedDisplays.Count != 0)
            return false;

        var hmd = InputSystem.GetDevice<XRHMD>();
        if (hmd == null || !hmd.enabled || !hmd.isTracked.isPressed)
            return false;

        var required = InputTrackingState.Position | InputTrackingState.Rotation;
        var state = (InputTrackingState)hmd.trackingState.ReadValue();
        return (state & required) == required;
    }

    private bool IsGrounded()
    {
        foreach (var provider in gravityProviders)
            if (provider != null && provider.isActiveAndEnabled && provider.isGrounded)
                return true;
        return false;
    }

    private void HoldMovement()
    {
        if (!holding)
            ResetFallForce();
        holding = true;
        presentation.SetComfortLock(true);
    }

    private void ReleaseMovement()
    {
        if (!holding)
            return;
        ResetFallForce();
        holding = false;
        presentation.SetComfortLock(false);
    }

    private void ResetFallForce()
    {
        foreach (var provider in gravityProviders)
            if (provider != null)
                provider.ResetFallForce();
    }

    private void RefreshDisplays()
    {
        SubsystemManager.GetSubsystems(displays);
        foreach (var display in displays)
            if (subscribedDisplays.Add(display))
                display.displayFocusChanged += OnDisplayFocusChanged;

        // A stopped/replaced subsystem must not leave a permanent focus lock.
        unfocusedDisplays.RemoveWhere(display => !displays.Contains(display) || !display.running);
    }

    private void OnDisplayFocusChanged(bool focused)
    {
        // The callback has no sender. Quest normally has one running display.
        foreach (var display in displays)
            if (display.running)
            {
                if (focused)
                    unfocusedDisplays.Remove(display);
                else
                    unfocusedDisplays.Add(display);
            }
        if (!focused)
        {
            validSince = stillSince = -1f;
            HoldMovement();
        }
    }

    private void OnApplicationFocus(bool focused)
    {
        appFocused = focused;
        if (configured && !focused)
        {
            validSince = stillSince = -1f;
            HoldMovement();
        }
    }

    private void OnApplicationPause(bool value)
    {
        paused = value;
        if (configured && value)
        {
            validSince = stillSince = -1f;
            HoldMovement();
        }
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private void OnDisable()
    {
        foreach (var display in subscribedDisplays)
            display.displayFocusChanged -= OnDisplayFocusChanged;
        subscribedDisplays.Clear();
        unfocusedDisplays.Clear();
        if (configured && presentation != null)
            presentation.SetComfortLock(false);
        holding = true;
    }
}

