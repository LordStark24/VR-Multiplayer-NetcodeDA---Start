using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

[RequireComponent(typeof(BazookaHandedAssembly))]
public class BazookaHandGripTransformer : XRBaseGrabTransformer
{
    private BazookaHandedAssembly assembly;

    public override bool canProcess => isActiveAndEnabled;

    public override void Process(
        XRGrabInteractable grabInteractable,
        XRInteractionUpdateOrder.UpdatePhase updatePhase,
        ref Pose targetPose,
        ref Vector3 localScale)
    {
        if (grabInteractable.interactorsSelecting.Count != 1)
            return;

        if (assembly == null)
            assembly = GetComponent<BazookaHandedAssembly>();

        var interactor = grabInteractable.interactorsSelecting[0];

        bool useLeftHand =
            interactor.handedness == InteractorHandedness.Left;

        if (assembly == null || !assembly.SetHeldHand(useLeftHand))
            return;

        Transform grip = assembly.GripPoint;
        Transform handAttach =
            interactor.GetAttachTransform(grabInteractable);

        if (grip == null || handAttach == null)
            return;

        Transform root = grabInteractable.transform;
        Quaternion inverseRoot = Quaternion.Inverse(root.rotation);

        Vector3 gripOffset =
            inverseRoot * (grip.position - root.position);

        // Include the reflected assembly when calculating orientation.
        Quaternion gripWorldRotation = Quaternion.LookRotation(
            grip.TransformVector(Vector3.forward),
            grip.TransformVector(Vector3.up));

        Quaternion gripRelativeRotation =
            inverseRoot * gripWorldRotation;

        targetPose.rotation =
            handAttach.rotation *
            Quaternion.Inverse(gripRelativeRotation);

        targetPose.position =
            handAttach.position -
            targetPose.rotation * gripOffset;
    }
}