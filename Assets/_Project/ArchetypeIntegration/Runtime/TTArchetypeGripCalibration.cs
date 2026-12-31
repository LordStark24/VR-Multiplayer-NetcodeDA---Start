using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

// Temporary local-only Quest calibration tool. Adds UI at runtime to the existing wrist menu.
// Keep the existing TTArchetypeLocalPlayer (GripOffsets version); this is an additional component.
[DefaultExecutionOrder(-1150), DisallowMultipleComponent, RequireComponent(typeof(TTArchetypeLocalPlayer))]
public sealed class TTArchetypeGripCalibration : MonoBehaviour
{
    public bool loadSavedCalibration = true;
    [Tooltip("Saved locally per profile and Initial Recipe asset name. Change this for a separate calibration experiment.")]
    public string profileName = "ArchetypeLocal";

    private TTArchetypeLocalPlayer owner;
    private Canvas canvas;
    private RectTransform canvasRect, panel;
    private Button entry;
    private TMP_FontAsset font;
    private readonly List<GameObject> hiddenChildren = new List<GameObject>();
    private readonly List<bool> childStates = new List<bool>();
    private readonly List<RayState> rayStates = new List<RayState>();
    private readonly List<ActivationState> activationStates = new List<ActivationState>();
    private readonly TextMeshProUGUI[] rows = new TextMeshProUGUI[8];
    private TextMeshProUGUI status, handLabel, positionStepLabel, angleStepLabel;
    private Transform originalParent;
    private Vector3 originalPosition, originalScale;
    private Quaternion originalRotation;
    private Vector2 originalSize;
    private int originalSibling;
    private bool open, guardActive, useLeft;
    private int positionStepIndex = 1, angleStepIndex = 1;
    private readonly float[] positionSteps = { 0.001f, 0.005f, 0.01f };
    private readonly float[] angleSteps = { 1f, 5f, 15f };
    private string key, message = "Adjustments are live. Save writes to this device.";
    private CalibrationData inspectorBaseline;

    private sealed class RayState { public XRRayInteractor ray; public bool enabledUI, blockSelection; }
    private sealed class ActivationState { public XRBaseInputInteractor interactor; public bool allow; }

    [Serializable]
    public sealed class CalibrationData
    {
        public int schemaVersion;
        public string profileKey;
        public Vector3 leftPosition, leftRotation, rightPosition, rightRotation, leftWristEuler, rightWristEuler;
        public float leftPitch, rightPitch, leftRoll, rightRoll;
    }

    private void Awake() { if (enabled) InitializeOwner(); }

    private void InitializeOwner()
    {
        owner = GetComponent<TTArchetypeLocalPlayer>();
        key = "TT.ArchetypeGripCalibration.v1." + profileName + "." +
            (owner.initialRecipe != null ? owner.initialRecipe.name : "NoInitialRecipe");
        inspectorBaseline = Capture();
        if (loadSavedCalibration && PlayerPrefs.HasKey(key)) LoadSaved();
    }

    private void Start()
    {
        try
        {
            if (owner.wristMenu == null) throw new InvalidOperationException("Assign the existing wrist menu anchor on TT Archetype Local Player.");
            canvas = owner.wristMenu.GetComponentInChildren<Canvas>(true);
            if (canvas == null || canvas.renderMode != RenderMode.WorldSpace ||
                canvas.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
                throw new InvalidOperationException("The wrist menu needs its existing world-space Canvas and Tracked Device Graphic Raycaster.");
            canvasRect = canvas.GetComponent<RectTransform>();
            var sample = canvas.GetComponentInChildren<TextMeshProUGUI>(true);
            font = sample != null ? sample.font : TMP_Settings.defaultFontAsset;
            if (font == null) throw new InvalidOperationException("No existing TMP font is available for calibration UI.");
            entry = MakeButton(canvasRect, "Grip calibration", new Vector2(170, 132), new Vector2(140, 26), OpenPanel);
            entry.name = "TT Grip Calibration Entry";
            panel = MakeRect(canvasRect, "TT Grip Calibration Panel", Vector2.zero, new Vector2(520, 460));
            panel.gameObject.AddComponent<Image>().color = new Color(0.035f, 0.055f, 0.08f, 0.99f);
            handLabel = MakeLabel(panel, "", new Vector2(-55, 208), new Vector2(380, 30), 22);
            MakeButton(panel, "Recenter", new Vector2(205, 208), new Vector2(100, 28), Recenter);
            MakeButton(panel, "Left hand", new Vector2(-130, 170), new Vector2(240, 32), () => SelectHand(true));
            MakeButton(panel, "Right hand", new Vector2(130, 170), new Vector2(240, 32), () => SelectHand(false));
            for (int i = 0; i < rows.Length; i++)
            {
                int row = i;
                float y = 130 - 31 * i;
                rows[i] = MakeLabel(panel, "", new Vector2(-65, y), new Vector2(360, 28), 20);
                MakeButton(panel, "-", new Vector2(150, y), new Vector2(50, 28), () => Adjust(row, -1));
                MakeButton(panel, "+", new Vector2(210, y), new Vector2(50, 28), () => Adjust(row, 1));
            }
            positionStepLabel = MakeButton(panel, "", new Vector2(-130, -132), new Vector2(240, 30), () =>
                positionStepIndex = (positionStepIndex + 1) % positionSteps.Length).GetComponentInChildren<TextMeshProUGUI>();
            angleStepLabel = MakeButton(panel, "", new Vector2(130, -132), new Vector2(240, 30), () =>
                angleStepIndex = (angleStepIndex + 1) % angleSteps.Length).GetComponentInChildren<TextMeshProUGUI>();
            MakeButton(panel, "Save both", new Vector2(-195, -174), new Vector2(120, 32), SaveCalibration);
            MakeButton(panel, "Load saved", new Vector2(-65, -174), new Vector2(120, 32), LoadSaved);
            MakeButton(panel, "Reset grip", new Vector2(65, -174), new Vector2(120, 32), ResetSelectedGrip);
            MakeButton(panel, "Back", new Vector2(195, -174), new Vector2(120, 32), ClosePanel);
            status = MakeLabel(panel, "", new Vector2(0, -211), new Vector2(500, 38), 14);
            panel.gameObject.SetActive(false);
            RefreshText();
        }
        catch (Exception e)
        {
            Debug.LogError("[Grip Calibration] " + e.Message, this);
            if (panel != null) panel.gameObject.SetActive(false);
            if (entry != null) entry.gameObject.SetActive(false);
            enabled = false;
        }
    }

    private void Update()
    {
        if (canvas == null) return;
        bool menuVisible = canvas.gameObject.activeInHierarchy;
        if (open && !menuVisible) ClosePanel();
        SetInputGuard(menuVisible);
        if (open) RefreshText();
    }

    private void OnEnable()
    {
        if (owner == null) InitializeOwner();
        if (entry != null) entry.gameObject.SetActive(true);
    }
    private void OnDisable()
    {
        ClosePanel(); SetInputGuard(false);
        if (entry != null) entry.gameObject.SetActive(false);
    }
    private void OnDestroy()
    {
        ClosePanel(); SetInputGuard(false);
        if (panel != null) Destroy(panel.gameObject);
        if (entry != null) Destroy(entry.gameObject);
    }

    private void OpenPanel()
    {
        if (!isActiveAndEnabled || panel == null || open) return;
        if (!owner.IsReady) { message = "Wait for the Archetype character to finish loading."; return; }
        originalParent = canvasRect.parent; originalPosition = canvasRect.localPosition;
        originalRotation = canvasRect.localRotation; originalScale = canvasRect.localScale;
        originalSize = canvasRect.sizeDelta; originalSibling = canvasRect.GetSiblingIndex();
        hiddenChildren.Clear(); childStates.Clear();
        foreach (Transform child in canvasRect)
        {
            if (child == panel) continue;
            hiddenChildren.Add(child.gameObject); childStates.Add(child.gameObject.activeSelf);
            child.gameObject.SetActive(false);
        }
        canvasRect.sizeDelta = new Vector2(520, 460);
        canvasRect.SetParent(transform, true);
        open = true; panel.gameObject.SetActive(true);
        Recenter(); RefreshText();
    }

    private void ClosePanel()
    {
        if (!open) return;
        open = false;
        if (panel != null) panel.gameObject.SetActive(false);
        if (canvasRect != null && originalParent != null)
        {
            canvasRect.SetParent(originalParent, false);
            canvasRect.localPosition = originalPosition; canvasRect.localRotation = originalRotation;
            canvasRect.localScale = originalScale; canvasRect.sizeDelta = originalSize;
            canvasRect.SetSiblingIndex(originalSibling);
        }
        for (int i = 0; i < hiddenChildren.Count; i++)
            if (hiddenChildren[i] != null) hiddenChildren[i].SetActive(childStates[i]);
        hiddenChildren.Clear(); childStates.Clear();
    }

    private void Recenter()
    {
        if (!open || canvasRect == null) return;
        Transform head = owner.GetComponent<VRRigReferences>()?.head;
        if (head == null) return;
        canvasRect.position = head.position + head.forward * 0.75f + head.right * 0.35f - head.up * 0.1f;
        canvasRect.rotation = Quaternion.LookRotation(canvasRect.position - head.position, head.up);
    }

    private void SelectHand(bool left) { useLeft = left; RefreshText(); }
    private void Adjust(int row, int sign)
    {
        if (!owner.IsReady) return;
        float amount = sign * (row < 3 ? positionSteps[positionStepIndex] : angleSteps[angleStepIndex]);
        if (row < 3)
        {
            Vector3 v = useLeft ? owner.leftGripPositionOffset : owner.rightGripPositionOffset;
            v[row] = Mathf.Clamp(v[row] + amount, -0.25f, 0.25f);
            if (useLeft) owner.leftGripPositionOffset = v; else owner.rightGripPositionOffset = v;
        }
        else if (row < 6)
        {
            Vector3 v = useLeft ? owner.leftGripRotationOffset : owner.rightGripRotationOffset;
            v[row - 3] = Mathf.Clamp(v[row - 3] + amount, -180f, 180f);
            if (useLeft) owner.leftGripRotationOffset = v; else owner.rightGripRotationOffset = v;
        }
        else if (row == 6)
        {
            if (useLeft) owner.leftWristPitchDegrees = Mathf.Clamp(owner.leftWristPitchDegrees + amount, -60f, 60f);
            else owner.rightWristPitchDegrees = Mathf.Clamp(owner.rightWristPitchDegrees + amount, -60f, 60f);
        }
        else
        {
            if (useLeft) owner.leftWristRollDegrees = Mathf.Clamp(owner.leftWristRollDegrees + amount, -180f, 180f);
            else owner.rightWristRollDegrees = Mathf.Clamp(owner.rightWristRollDegrees + amount, -180f, 180f);
        }
        message = "Unsaved changes. If the weapon caches its attach pose, release and regrab.";
        RefreshText();
    }

    private void ResetSelectedGrip()
    {
        if (useLeft) { owner.leftGripPositionOffset = Vector3.zero; owner.leftGripRotationOffset = Vector3.zero; }
        else { owner.rightGripPositionOffset = Vector3.zero; owner.rightGripRotationOffset = Vector3.zero; }
        message = "Selected grip reset to the captured Dummy baseline. Wrist settings retained. Save to keep.";
        RefreshText();
    }

    private void RefreshText()
    {
        if (handLabel == null) return;
        handLabel.text = (useLeft ? "LEFT" : "RIGHT") + " hand calibration";
        Vector3 p = useLeft ? owner.leftGripPositionOffset : owner.rightGripPositionOffset;
        Vector3 r = useLeft ? owner.leftGripRotationOffset : owner.rightGripRotationOffset;
        for (int i = 0; i < 3; i++)
        {
            rows[i].text = "Grip position " + "XYZ"[i] + ": " + (p[i] * 1000f).ToString("F1") + " mm";
            rows[i + 3].text = "Grip rotation " + "XYZ"[i] + ": " + r[i].ToString("F1") + " deg";
        }
        rows[6].text = "Wrist pitch: " + (useLeft ? owner.leftWristPitchDegrees : owner.rightWristPitchDegrees).ToString("F1") + " deg";
        rows[7].text = "Wrist roll: " + (useLeft ? owner.leftWristRollDegrees : owner.rightWristRollDegrees).ToString("F1") + " deg";
        positionStepLabel.text = "Position step: " + (positionSteps[positionStepIndex] * 1000f).ToString("F0") + " mm";
        angleStepLabel.text = "Angle step: " + angleSteps[angleStepIndex].ToString("F0") + " deg";
        status.text = message;
    }

    private CalibrationData Capture() => new CalibrationData
    {
        schemaVersion = 1, profileKey = key,
        leftPosition = owner.leftGripPositionOffset, leftRotation = owner.leftGripRotationOffset,
        rightPosition = owner.rightGripPositionOffset, rightRotation = owner.rightGripRotationOffset,
        leftWristEuler = owner.leftWristEuler, rightWristEuler = owner.rightWristEuler,
        leftPitch = owner.leftWristPitchDegrees, rightPitch = owner.rightWristPitchDegrees,
        leftRoll = owner.leftWristRollDegrees, rightRoll = owner.rightWristRollDegrees
    };

    private void Apply(CalibrationData d)
    {
        owner.leftGripPositionOffset = d.leftPosition; owner.leftGripRotationOffset = d.leftRotation;
        owner.rightGripPositionOffset = d.rightPosition; owner.rightGripRotationOffset = d.rightRotation;
        owner.leftWristEuler = d.leftWristEuler; owner.rightWristEuler = d.rightWristEuler;
        owner.leftWristPitchDegrees = d.leftPitch; owner.rightWristPitchDegrees = d.rightPitch;
        owner.leftWristRollDegrees = d.leftRoll; owner.rightWristRollDegrees = d.rightRoll;
    }

    public void SaveCalibration()
    {
        try
        {
            CalibrationData d = Capture();
            if (!Valid(d)) throw new InvalidOperationException("Calibration values are outside the supported ranges.");
            string json = JsonUtility.ToJson(d);
            PlayerPrefs.SetString(key, json); PlayerPrefs.Save();
            message = "Saved both hands on this device. Auto-loads at launch. Inspector assets are unchanged.";
            Debug.Log("[Grip Calibration Saved] " + json, this);
        }
        catch (Exception e) { message = "Save failed: " + e.Message; Debug.LogError("[Grip Calibration] " + message, this); }
        RefreshText();
    }

    public void LoadSaved()
    {
        try
        {
            if (!PlayerPrefs.HasKey(key)) { message = "No saved calibration for this profile on this device."; return; }
            CalibrationData d = JsonUtility.FromJson<CalibrationData>(PlayerPrefs.GetString(key));
            if (!Valid(d)) throw new InvalidOperationException("Saved calibration is invalid; it has been left intact.");
            Apply(d); message = "Loaded saved device calibration. These values override this build's Inspector values.";
        }
        catch (Exception e) { message = "Load failed: " + e.Message; Debug.LogError("[Grip Calibration] " + message, this); }
        RefreshText();
    }

    [ContextMenu("Forget This Device Calibration")]
    public void ForgetSavedCalibration()
    {
        if (!Application.isPlaying || owner == null) return;
        PlayerPrefs.DeleteKey(key); PlayerPrefs.Save();
        Apply(inspectorBaseline); message = "Saved profile removed; restored this run's Inspector baseline.";
        RefreshText();
    }

    private bool Valid(CalibrationData d) => d != null && d.schemaVersion == 1 && d.profileKey == key &&
        Finite(d.leftPosition, .5f) && Finite(d.rightPosition, .5f) &&
        Finite(d.leftRotation, 360f) && Finite(d.rightRotation, 360f) &&
        Finite(d.leftWristEuler, 360f) && Finite(d.rightWristEuler, 360f) &&
        Finite(d.leftPitch, 60f) && Finite(d.rightPitch, 60f) && Finite(d.leftRoll, 180f) && Finite(d.rightRoll, 180f);
    private static bool Finite(float v, float limit) => !float.IsNaN(v) && !float.IsInfinity(v) && Mathf.Abs(v) <= limit;
    private static bool Finite(Vector3 v, float limit) => Finite(v.x, limit) && Finite(v.y, limit) && Finite(v.z, limit);

    private void SetInputGuard(bool active)
    {
        if (active == guardActive) return;
        guardActive = active;
        if (active)
        {
            foreach (var ray in GetComponentsInChildren<XRRayInteractor>(true))
            {
                rayStates.Add(new RayState { ray = ray, enabledUI = ray.enableUIInteraction, blockSelection = ray.blockUIOnInteractableSelection });
                ray.enableUIInteraction = true; ray.blockUIOnInteractableSelection = false;
            }
            var seen = new HashSet<XRBaseInputInteractor>();
            foreach (var interactor in GetComponentsInChildren<XRBaseInputInteractor>(true))
            {
                if (!seen.Add(interactor)) continue;
                activationStates.Add(new ActivationState { interactor = interactor, allow = interactor.allowActivate });
                foreach (var selected in interactor.interactablesSelected)
                    selected.transform.GetComponent<RifleWeapon>()?.StopFiring();
                interactor.allowActivate = false;
            }
        }
        else
        {
            foreach (var s in rayStates) if (s.ray != null)
            { s.ray.enableUIInteraction = s.enabledUI; s.ray.blockUIOnInteractableSelection = s.blockSelection; }
            foreach (var s in activationStates) if (s.interactor != null) s.interactor.allowActivate = s.allow;
            rayStates.Clear(); activationStates.Clear();
        }
    }

    private RectTransform MakeRect(Transform parent, string name, Vector2 position, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.layer = canvas.gameObject.layer;
        var r = go.GetComponent<RectTransform>(); r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(.5f, .5f);
        r.anchoredPosition = position; r.sizeDelta = size;
        return r;
    }
    private TextMeshProUGUI MakeLabel(Transform parent, string text, Vector2 position, Vector2 size, float fontSize)
    {
        var r = MakeRect(parent, text, position, size);
        var t = r.gameObject.AddComponent<TextMeshProUGUI>(); t.font = font; t.fontSize = fontSize;
        t.alignment = TextAlignmentOptions.Center; t.color = Color.white; t.raycastTarget = false; t.text = text;
        return t;
    }
    private Button MakeButton(Transform parent, string text, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var r = MakeRect(parent, text, position, size);
        var image = r.gameObject.AddComponent<Image>(); image.color = new Color(.12f, .27f, .38f, 1f);
        var button = r.gameObject.AddComponent<Button>(); button.targetGraphic = image;
        var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
        button.onClick.AddListener(action);
        MakeLabel(r, text, Vector2.zero, size - new Vector2(4, 2), 17);
        return button;
    }
}
