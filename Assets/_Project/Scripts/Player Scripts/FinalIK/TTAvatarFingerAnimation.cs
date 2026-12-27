using System;
using System.Collections.Generic;
using RootMotion.FinalIK;
using UnityEngine;

// Input and replication stay on the existing hand animators. Apply their pose before VRIK solves.
[DisallowMultipleComponent]
public sealed class TTAvatarFingerAnimation : MonoBehaviour
{
    [SerializeField] private VRIK ik;
    [SerializeField] private Animator bodyAnimator;
    [SerializeField] private Animator leftHandAnimator;
    [SerializeField] private Animator rightHandAnimator;
    private HumanPoseHandler handler;
    private HumanPose pose;
    private readonly List<int> leftIndex = new(), leftGrip = new(), rightIndex = new(), rightGrip = new();
    private bool subscribed;
    private static readonly int Trigger = Animator.StringToHash("Trigger");
    private static readonly int Grip = Animator.StringToHash("Grip");

    private void OnEnable()
    {
        if (ik == null || bodyAnimator == null || leftHandAnimator == null || rightHandAnimator == null ||
            bodyAnimator.avatar == null || !bodyAnimator.avatar.isHuman || !bodyAnimator.avatar.isValid)
        {
            Debug.LogError("[Avatar Fingers] Missing VRIK, hand Animator or Humanoid Avatar. Run Setup Existing Avatar Animations.", this);
            enabled = false; return;
        }
        leftIndex.Clear(); leftGrip.Clear(); rightIndex.Clear(); rightGrip.Clear();
        string[] names = HumanTrait.MuscleName;
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            if (!name.EndsWith("Stretched", StringComparison.Ordinal)) continue;
            bool left = name.StartsWith("Left ", StringComparison.Ordinal);
            bool right = name.StartsWith("Right ", StringComparison.Ordinal);
            bool index = name.Contains("Index");
            bool finger = index || name.Contains("Thumb") || name.Contains("Middle") || name.Contains("Ring") || name.Contains("Little");
            if ((!left && !right) || !finger) continue;
            (left ? (index ? leftIndex : leftGrip) : (index ? rightIndex : rightGrip)).Add(i);
        }
        if (leftIndex.Count != 3 || rightIndex.Count != 3 || leftGrip.Count != 12 || rightGrip.Count != 12)
        {
            Debug.LogError("[Avatar Fingers] Unexpected Humanoid finger muscle mapping; no finger pose applied.", this);
            enabled = false; return;
        }
        handler = new HumanPoseHandler(bodyAnimator.avatar, bodyAnimator.transform);
        ik.solver.OnPreUpdate += BeforeSolve;
        subscribed = true;
    }
    private void BeforeSolve()
    {
        if (handler == null || !bodyAnimator.isActiveAndEnabled) return;
        handler.GetHumanPose(ref pose);
        Curl(leftIndex, leftHandAnimator.GetFloat(Trigger)); Curl(leftGrip, leftHandAnimator.GetFloat(Grip));
        Curl(rightIndex, rightHandAnimator.GetFloat(Trigger)); Curl(rightGrip, rightHandAnimator.GetFloat(Grip));
        // Preserve the current animation/root motion while changing only finger muscles.
        Vector3 position = bodyAnimator.transform.position;
        Quaternion rotation = bodyAnimator.transform.rotation;
        handler.SetHumanPose(ref pose);
        bodyAnimator.transform.SetPositionAndRotation(position, rotation);
    }
    private void Curl(List<int> muscles, float input)
    {
        float curl = Mathf.Lerp(1f, -1f, Mathf.Clamp01(input));
        foreach (int muscle in muscles) pose.muscles[muscle] = curl;
    }
    private void OnDisable()
    {
        if (subscribed && ik != null) ik.solver.OnPreUpdate -= BeforeSolve;
        subscribed = false;
        handler?.Dispose(); handler = null;
    }
}
