using System;
using UnityEngine;
using UnityEngine.InputSystem;

// Local input -> finger-only Animator layers. No bone writes or network dependency.
[DisallowMultipleComponent, RequireComponent(typeof(Animator))]
public sealed class TTLocalHandAnimator : MonoBehaviour
{
    public enum Pose { Automatic = 0, Open = 1, Fist = 2, Point = 3, ThumbsUp = 4 }

    public const string Prefix = "TTHands_";
    public static readonly string[] ActionPaths = {
        "XRI Left Interaction/Select Value", "XRI Left Interaction/Activate Value",
        "XRI Right Interaction/Select Value", "XRI Right Interaction/Activate Value"
    };

    [Serializable]
    public sealed class GestureButtons
    {
        [Tooltip("Optional hold action. Use an action enabled by the rig's Input Action Manager.")]
        public InputActionReference thumbsUp;
        public InputActionReference point;
        public InputActionReference fist;
    }

    [SerializeField] private InputActionAsset inputActions;
    [Tooltip("Automatic uses grip/trigger. Other values override this hand; useful for UI buttons and preview.")]
    [SerializeField] private Pose leftPose;
    [SerializeField] private Pose rightPose;
    [SerializeField] private GestureButtons leftButtons = new GestureButtons();
    [SerializeField] private GestureButtons rightButtons = new GestureButtons();
    [SerializeField, Min(0.01f)] private float curlSpeed = 12f;
    [SerializeField, HideInInspector] private RuntimeAnimatorController previousController;

    [Header("Live values (Play Mode)")]
    [SerializeField, Range(0, 1)] private float leftGrip;
    [SerializeField, Range(0, 1)] private float leftTrigger;
    [SerializeField, Range(0, 1)] private float rightGrip;
    [SerializeField, Range(0, 1)] private float rightTrigger;

    private Animator animator;
    private InputAction[] actions;
    private readonly int lg = Animator.StringToHash(Prefix + "LeftGrip");
    private readonly int lt = Animator.StringToHash(Prefix + "LeftTrigger");
    private readonly int rg = Animator.StringToHash(Prefix + "RightGrip");
    private readonly int rt = Animator.StringToHash(Prefix + "RightTrigger");
    private readonly int lp = Animator.StringToHash(Prefix + "LeftPose");
    private readonly int rp = Animator.StringToHash(Prefix + "RightPose");

    public RuntimeAnimatorController PreviousController => previousController;

    public void Configure(InputActionAsset asset, RuntimeAnimatorController previous)
    {
        inputActions = asset;
        previousController = previous;
    }

    private void OnEnable()
    {
        animator = GetComponent<Animator>();
        if (inputActions == null || animator.runtimeAnimatorController == null)
        {
            Fail("Run Tools > Triple Threat > Set Up Local Hand Animations first.");
            return;
        }
        actions = new InputAction[ActionPaths.Length];
        for (int i = 0; i < actions.Length; i++)
        {
            actions[i] = inputActions.FindAction(ActionPaths[i], false);
            if (actions[i] == null)
            {
                Fail("Missing action: " + ActionPaths[i]);
                return;
            }
        }
        var parameters = animator.parameters;
        foreach (string side in new[] { "Left", "Right" })
            foreach (string suffix in new[] { "Grip", "Trigger", "Pose" })
            {
                string name = Prefix + side + suffix;
                var type = suffix == "Pose" ? AnimatorControllerParameterType.Int : AnimatorControllerParameterType.Float;
                bool found = Array.Exists(parameters, p => p.name == name && p.type == type);
                if (!found) { Fail("Missing Animator parameter: " + name); return; }
            }
        leftGrip = leftTrigger = rightGrip = rightTrigger = 0;
    }

    private void Fail(string message)
    {
        Debug.LogError("[Local Hand Animator] " + message, this);
        enabled = false;
    }

    private static float Read(InputAction action) =>
        action != null && action.enabled ? Mathf.Clamp01(action.ReadValue<float>()) : 0;

    private static bool Held(InputActionReference reference) =>
        reference != null && reference.action != null && reference.action.enabled && reference.action.IsPressed();

    private static Pose Resolve(Pose selected, GestureButtons buttons)
    {
        if (selected != Pose.Automatic) return selected;
        if (buttons != null)
        {
            if (Held(buttons.thumbsUp)) return Pose.ThumbsUp;
            if (Held(buttons.point)) return Pose.Point;
            if (Held(buttons.fist)) return Pose.Fist;
        }
        return Pose.Automatic;
    }

    private void Update()
    {
        if (actions == null || !animator.isActiveAndEnabled) return;
        float step = curlSpeed * Time.deltaTime;
        leftGrip = Mathf.MoveTowards(leftGrip, Read(actions[0]), step);
        leftTrigger = Mathf.MoveTowards(leftTrigger, Read(actions[1]), step);
        rightGrip = Mathf.MoveTowards(rightGrip, Read(actions[2]), step);
        rightTrigger = Mathf.MoveTowards(rightTrigger, Read(actions[3]), step);
        animator.SetFloat(lg, leftGrip);
        animator.SetFloat(lt, leftTrigger);
        animator.SetFloat(rg, rightGrip);
        animator.SetFloat(rt, rightTrigger);
        animator.SetInteger(lp, (int)Resolve(leftPose, leftButtons));
        animator.SetInteger(rp, (int)Resolve(rightPose, rightButtons));
    }

    // Public methods can be assigned to UnityEvents/UI buttons with an integer argument.
    // 0 automatic, 1 open, 2 fist, 3 point, 4 thumbs-up.
    public void SetLeftPose(int value) => leftPose = (Pose)Mathf.Clamp(value, 0, 4);
    public void SetRightPose(int value) => rightPose = (Pose)Mathf.Clamp(value, 0, 4);
    public void ReleaseLeftPose() => leftPose = Pose.Automatic;
    public void ReleaseRightPose() => rightPose = Pose.Automatic;
}
