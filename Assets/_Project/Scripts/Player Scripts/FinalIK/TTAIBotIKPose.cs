using RootMotion.FinalIK;
using UnityEngine;

// A bot has no headset or controller input. Seed its existing network pose anchors
// from its own idle skeleton once, before normal Animator/VRIK frame updates.
[DefaultExecutionOrder(-200)]
[DisallowMultipleComponent]
public sealed class TTAIBotIKPose : MonoBehaviour
{
    [SerializeField] private VRIK avatarIK;
    [SerializeField] private Animator avatarAnimator;
    [SerializeField] private Transform headAnchor;
    [SerializeField] private Transform leftHandAnchor;
    [SerializeField] private Transform rightHandAnchor;

    private void Awake()
    {
        if (avatarIK == null || avatarAnimator == null ||
            avatarAnimator.avatar == null || !avatarAnimator.avatar.isValid ||
            !avatarAnimator.avatar.isHuman ||
            avatarAnimator.runtimeAnimatorController == null ||
            avatarIK.references.root != avatarAnimator.transform ||
            !ValidPair(headAnchor, avatarIK.solver.spine.headTarget, avatarIK.references.head) ||
            !ValidPair(leftHandAnchor, avatarIK.solver.leftArm.target, avatarIK.references.leftHand) ||
            !ValidPair(rightHandAnchor, avatarIK.solver.rightArm.target, avatarIK.references.rightHand))
        {
            if (avatarIK != null) avatarIK.enabled = false;
            Debug.LogError("[Bot IK] Assign the Dummy Animator/VRIK, its three bones and bone-offset targets under the bot Head/Left Hand/Right Hand anchors.", this);
            enabled = false;
            return;
        }

        // Evaluate the copied controller's idle pose, not the model's import T-pose.
        // Do not run a solver against the old zero-height hand anchors during setup.
        bool solverWasEnabled = avatarIK.enabled;
        avatarIK.enabled = false;
        Vector3 position = avatarAnimator.transform.position;
        Quaternion rotation = avatarAnimator.transform.rotation;
        avatarAnimator.Rebind();
        avatarAnimator.Update(0f);
        avatarAnimator.transform.SetPositionAndRotation(position, rotation);

        AlignAnchor(headAnchor, avatarIK.solver.spine.headTarget, avatarIK.references.head);
        AlignAnchor(leftHandAnchor, avatarIK.solver.leftArm.target, avatarIK.references.leftHand);
        AlignAnchor(rightHandAnchor, avatarIK.solver.rightArm.target, avatarIK.references.rightHand);
        avatarIK.enabled = solverWasEnabled;
        // No Update or controller-input reads. Existing NetworkTransforms carry the
        // seeded anchors, and the unchanged AI scripts continue to own bot gameplay.
    }

    private static bool ValidPair(Transform anchor, Transform target, Transform bone) =>
        anchor != null && target != null && bone != null && target.parent == anchor &&
        (anchor.lossyScale - Vector3.one).sqrMagnitude < 0.0001f;

    private static void AlignAnchor(Transform anchor, Transform target, Transform bone)
    {
        // Solve anchor * offset = bone, preserving the measured offset itself.
        Quaternion rotation = bone.rotation * Quaternion.Inverse(target.localRotation);
        Vector3 position = bone.position - rotation * target.localPosition;
        anchor.SetPositionAndRotation(position, rotation);
    }
}
