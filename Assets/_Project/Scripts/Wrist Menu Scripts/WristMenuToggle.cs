using UnityEngine;
using UnityEngine.InputSystem;

// Keep this on the local VR Player root, outside the menu being hidden.
public class WristMenuToggle : MonoBehaviour
{
    [SerializeField] private GameObject menuRoot;
    [SerializeField] private bool startVisible = false;
    [SerializeField] private InputAction toggleAction = new InputAction(
        "ToggleWristMenu", InputActionType.Button,
        "<XRController>{LeftHand}/menuButton");

    private void Awake()
    {
        if (menuRoot == null)
        {
            Debug.LogWarning("[Wrist Menu] Assign WristSettingsMenu as Menu Root.", this);
            enabled = false;
            return;
        }

        // Prevent a configuration that would disable this toggle itself.
        if (transform.IsChildOf(menuRoot.transform))
        {
            Debug.LogError("[Wrist Menu] Put WristMenuToggle on the VR Player root, outside Menu Root.", this);
            enabled = false;
            return;
        }

        menuRoot.SetActive(startVisible);
    }

    private void OnEnable()
    {
        toggleAction?.Enable();
    }

    private void Update()
    {
        if (toggleAction != null && toggleAction.WasPressedThisFrame())
            ToggleMenu();
    }

    public void ToggleMenu()
    {
        if (menuRoot != null)
            menuRoot.SetActive(!menuRoot.activeSelf);
    }

    private void OnDisable()
    {
        toggleAction?.Disable();
    }

    private void OnDestroy()
    {
        toggleAction?.Dispose();
    }
}
