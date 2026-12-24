using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

// Attach only to the local VR Player, not the network avatar.
[DefaultExecutionOrder(-50)]
[DisallowMultipleComponent]
public class TTPlayerRun : MonoBehaviour
{
    [SerializeField] private ContinuousMoveProvider moveProvider;
    [SerializeField] private InputActionReference runAction;
    [SerializeField, Min(0.1f)] private float walkSpeed = 2f;
    [SerializeField, Min(0.1f)] private float runSpeed = 4f;
    [SerializeField, Range(0f, 0.5f)] private float stopThreshold = 0.1f;

    private InputAction runInput;
    private bool running;

    private void OnEnable()
    {
        if (moveProvider == null || runAction == null || runAction.action == null)
        {
            Debug.LogError("[Player Run] Assign Move Provider and Run Action.", this);
            enabled = false;
            return;
        }

        // Own the copy so disabling this script cannot disable shared rig inputs.
        runInput = runAction.action.Clone();
        runInput.Enable();
        ResetToWalk();
    }

    private void Update()
    {
        if (runInput == null || moveProvider == null)
            return;

        if (!moveProvider.isActiveAndEnabled || Time.timeScale == 0f)
        {
            ResetToWalk();
            return;
        }

        // Read the same input source used by the existing movement provider.
        Vector2 move = moveProvider.leftHandMoveInput != null
            ? moveProvider.leftHandMoveInput.ReadValue()
            : Vector2.zero;

        if (move.sqrMagnitude <= stopThreshold * stopThreshold)
        {
            ResetToWalk();
            return;
        }

        if (runInput.WasPressedThisFrame())
            running = !running;

        moveProvider.moveSpeed = running ? runSpeed : walkSpeed;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
            ResetToWalk();
    }

    private void OnDisable()
    {
        ResetToWalk();

        if (runInput != null)
        {
            runInput.Disable();
            runInput.Dispose();
            runInput = null;
        }
    }

    private void ResetToWalk()
    {
        running = false;
        if (moveProvider != null)
            moveProvider.moveSpeed = walkSpeed;
    }
}
