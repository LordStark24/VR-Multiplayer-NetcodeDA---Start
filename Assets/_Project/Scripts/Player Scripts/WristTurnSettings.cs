using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

// Keep on the LOCAL VR Player root, outside the menu that is toggled off.
[DefaultExecutionOrder(-800)]
[DisallowMultipleComponent]
public class WristTurnSettings : MonoBehaviour
{
    [SerializeField] private SnapTurnProvider snapTurnProvider;
    [SerializeField] private ContinuousTurnProvider smoothTurnProvider;
    [SerializeField] private ArenaStartPresentation presentation;
    [SerializeField] private ToggleGroup turnGroup;
    [SerializeField] private Toggle snapTurnToggle;
    [SerializeField] private Toggle smoothTurnToggle;

    private const string PreferenceKey = "TripleThreat.Controls.TurnMode";
    private bool configured;
    private bool smoothSelected;

    public bool SmoothSelected => smoothSelected;

    private void Awake()
    {
        if (presentation == null)
            presentation = GetComponent<ArenaStartPresentation>();
        if (snapTurnProvider == null)
            snapTurnProvider = GetComponentInChildren<SnapTurnProvider>(true);
        if (smoothTurnProvider == null)
            smoothTurnProvider = GetComponentInChildren<ContinuousTurnProvider>(true);

        configured = presentation != null && snapTurnProvider != null &&
            smoothTurnProvider != null && turnGroup != null &&
            snapTurnToggle != null && smoothTurnToggle != null &&
            snapTurnToggle != smoothTurnToggle &&
            snapTurnProvider.transform.IsChildOf(transform) &&
            smoothTurnProvider.transform.IsChildOf(transform);

        if (!configured)
        {
            Debug.LogError("[Turn Settings] Assign both turn providers, Arena Start Presentation, a dedicated Toggle Group and the two wrist toggles on the LOCAL VR Player.", this);
            enabled = false;
            return;
        }

        turnGroup.allowSwitchOff = false;
        snapTurnToggle.group = turnGroup;
        smoothTurnToggle.group = turnGroup;
        // Missing or unrecognized values safely select Snap Turn.
        smoothSelected = PlayerPrefs.GetInt(PreferenceKey, 0) == 1;
        ApplySelection();
    }

    private void OnEnable()
    {
        if (!configured)
            return;
        snapTurnToggle.onValueChanged.AddListener(OnSnapChanged);
        smoothTurnToggle.onValueChanged.AddListener(OnSmoothChanged);
        ApplySelection();
    }

    private void OnSnapChanged(bool selected)
    {
        if (selected)
            SelectMode(false);
    }

    private void OnSmoothChanged(bool selected)
    {
        if (selected)
            SelectMode(true);
    }

    private void SelectMode(bool smooth)
    {
        if (!configured)
            return;
        bool changed = smoothSelected != smooth;
        smoothSelected = smooth;
        ApplySelection();
        if (changed)
        {
            PlayerPrefs.SetInt(PreferenceKey, smoothSelected ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    private void ApplySelection()
    {
        // Select the desired toggle first. This also handles a hidden menu;
        // SetIsOnWithoutNotify updates its serialized state without callbacks.
        if (smoothSelected)
        {
            smoothTurnToggle.SetIsOnWithoutNotify(true);
            snapTurnToggle.SetIsOnWithoutNotify(false);
        }
        else
        {
            snapTurnToggle.SetIsOnWithoutNotify(true);
            smoothTurnToggle.SetIsOnWithoutNotify(false);
        }

        // Disable the outgoing provider before enabling the selected provider.
        // During a presentation/focus lock these only update restored states.
        if (smoothSelected)
        {
            presentation.SetLocomotionPreference(snapTurnProvider, false);
            presentation.SetLocomotionPreference(smoothTurnProvider, true);
        }
        else
        {
            presentation.SetLocomotionPreference(smoothTurnProvider, false);
            presentation.SetLocomotionPreference(snapTurnProvider, true);
        }
    }

    private void OnDisable()
    {
        if (!configured)
            return;
        snapTurnToggle.onValueChanged.RemoveListener(OnSnapChanged);
        smoothTurnToggle.onValueChanged.RemoveListener(OnSmoothChanged);
    }
}
