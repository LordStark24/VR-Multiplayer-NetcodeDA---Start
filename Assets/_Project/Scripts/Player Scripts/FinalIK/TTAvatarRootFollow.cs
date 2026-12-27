using UnityEngine;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using RootMotion.FinalIK;

// Keep the avatar's configured scale. Calibrate the local tracking parent to
// the avatar's neutral head geometry; synchronize only the floor/root height.
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
public class TTAvatarRootFollow : NetworkBehaviour
{
    [SerializeField] private Transform trackedHead;
    [Tooltip("World-space vertical correction for avatar visuals only.")]
    [SerializeField] private float visualHeightOffset = -0.0336f;

    private NetworkVariable<float> floorOriginY = new(
        0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private NetworkVariable<bool> heightReady = new(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

    private XROrigin localOrigin;
    private PlayerComfortCalibration comfort;
    private float neutralHeadHeight;
    private Vector3 eyeToHeadOffset;
    private bool referenceValid;
    private bool configuredComfort;
    private bool reportedProblem;

    private void Awake()
    {
        // Capture BEFORE Animator/VRIK modify the standing skeleton.
        var ik = GetComponent<VRIK>();
        if (ik == null || ik.references.root != transform || ik.references.head == null ||
            ik.solver.spine.headTarget == null || trackedHead == null)
        {
            Report("Assign VRIK root/head references, head target and Tracked Head on AvatarVisual.");
            return;
        }
        Transform target = ik.solver.spine.headTarget;
        if (target.parent != trackedHead ||
            (trackedHead.lossyScale - Vector3.one).sqrMagnitude > 0.0001f ||
            Vector3.Dot(transform.up, Vector3.up) < 0.999f)
        {
            Report("Head target must be a direct child of an unscaled tracked Head; AvatarVisual must be upright.");
            return;
        }
        neutralHeadHeight = ik.references.head.position.y - transform.position.y;
        eyeToHeadOffset = target.localPosition;
        referenceValid = Finite(neutralHeadHeight) && neutralHeadHeight > 0.1f;
        if (!referenceValid) Report("Invalid neutral avatar head height.");
        // Intentionally no scale assignments anywhere in this component.
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        localOrigin = null;
        comfort = null;
        configuredComfort = false;
        if (IsOwner) heightReady.Value = false;
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !referenceValid) return;
        float floorY;
        if (IsOwner)
        {
            var rig = VRRigReferences.Instance;
            if (rig == null || rig.head == null) return;
            if (localOrigin == null) localOrigin = rig.head.GetComponentInParent<XROrigin>();
            if (comfort == null) comfort = rig.head.GetComponentInParent<PlayerComfortCalibration>();
            if (localOrigin == null || comfort == null)
            {
                Report("Cannot find the local XR Origin and PlayerComfortCalibration.");
                return;
            }
            if ((localOrigin.transform.lossyScale - Vector3.one).sqrMagnitude > 0.0001f)
            {
                Report("The XR Origin must have world scale 1.");
                return;
            }
            if (!configuredComfort)
            {
                comfort.ConfigureAvatarHeight(neutralHeadHeight + visualHeightOffset, eyeToHeadOffset);
                configuredComfort = true;
            }
            floorY = localOrigin.transform.position.y;
            floorOriginY.Value = floorY;
            heightReady.Value = true;
        }
        else
        {
            if (!heightReady.Value) return;
            floorY = floorOriginY.Value;
        }

        // Preserve locomotion's horizontal root motion and existing visual offset.
        Vector3 position = transform.position;
        position.y = floorY + visualHeightOffset;
        transform.position = position;
    }

    private void Report(string message)
    {
        if (reportedProblem) return;
        reportedProblem = true;
        Debug.LogError("[Avatar Height] " + message, this);
    }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
