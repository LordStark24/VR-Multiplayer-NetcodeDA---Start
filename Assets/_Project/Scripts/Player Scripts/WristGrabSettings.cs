using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class WristGrabSettings : MonoBehaviour
{
    private const string PreferenceKey = "TT.Settings.ToggleGrab";

    [Header("Hand Interactors")]
    [SerializeField] private XRDirectInteractor leftHand;
    [SerializeField] private XRDirectInteractor rightHand;

    [Header("Menu Options")]
    [SerializeField] private Toggle gripToggle;
    [SerializeField] private Toggle gripHold;

    private bool useToggleGrab;
    private bool applyPending;

    private void Awake()
    {
        useToggleGrab = PlayerPrefs.GetInt(PreferenceKey, 0) == 1;
        applyPending = true;
    }

    private void OnEnable()
    {
        RefreshCheckboxes();

        if (gripToggle != null)
            gripToggle.onValueChanged.AddListener(OnToggleSelected);

        if (gripHold != null)
            gripHold.onValueChanged.AddListener(OnHoldSelected);
    }

    private void OnDisable()
    {
        if (gripToggle != null)
            gripToggle.onValueChanged.RemoveListener(OnToggleSelected);

        if (gripHold != null)
            gripHold.onValueChanged.RemoveListener(OnHoldSelected);
    }

    private void OnToggleSelected(bool isOn)
    {
        if (isOn)
            SavePreference(true);
    }

    private void OnHoldSelected(bool isOn)
    {
        if (isOn)
            SavePreference(false);
    }

    private void SavePreference(bool toggleMode)
    {
        useToggleGrab = toggleMode;
        applyPending = true;

        PlayerPrefs.SetInt(PreferenceKey, toggleMode ? 1 : 0);
        PlayerPrefs.Save();

        RefreshCheckboxes();
    }

    private void RefreshCheckboxes()
    {
        if (gripToggle != null)
            gripToggle.SetIsOnWithoutNotify(useToggleGrab);

        if (gripHold != null)
            gripHold.SetIsOnWithoutNotify(!useToggleGrab);
    }

    private void Update()
    {
        if (!applyPending)
            return;

        // Apply after both hands have released their objects.
        if ((leftHand != null && leftHand.hasSelection) ||
            (rightHand != null && rightHand.hasSelection))
            return;

        var mode = useToggleGrab
            ? XRBaseInputInteractor.InputTriggerType.Toggle
            : XRBaseInputInteractor.InputTriggerType.StateChange;

        if (leftHand != null)
            leftHand.selectActionTrigger = mode;

        if (rightHand != null)
            rightHand.selectActionTrigger = mode;

        applyPending = false;
    }
}