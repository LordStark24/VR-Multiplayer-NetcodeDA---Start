using RootMotion.FinalIK;
using UnityEngine;
using Unity.XR.CoreUtils;

// Local XR rig only. Supplies authored avatar geometry to the existing
// calibration component; that component continues to own focus and movement locks.
[DefaultExecutionOrder(-1100)]
[DisallowMultipleComponent]
public sealed class TTLocalIKCalibration : MonoBehaviour
{
    [SerializeField] private VRIK localAvatarIK;
    [SerializeField] private PlayerComfortCalibration calibration;

    private float neutralHeadHeight;
    private Vector3 eyeToHeadOffset;
    private bool geometryValid;

    private void Awake()
    {
        var origin = GetComponent<XROrigin>();
        if (calibration == null)
            calibration = GetComponent<PlayerComfortCalibration>();

        if (origin == null || origin.Camera == null || calibration == null ||
            calibration.gameObject != gameObject || localAvatarIK == null ||
            !localAvatarIK.transform.IsChildOf(transform))
        {
            Fail("Place this on the LOCAL XR Origin root. Assign its Player Comfort Calibration and the LOCAL Dummy's VRIK.");
            return;
        }

        var references = localAvatarIK.references;
        var target = localAvatarIK.solver.spine.headTarget;
        if (references.root == null || references.head == null ||
            !references.root.IsChildOf(transform) ||
            !references.head.IsChildOf(references.root) ||
            target == null || target.parent != origin.Camera.transform)
        {
            Fail("The local Dummy needs its existing VRIK root/head references and its head target directly under Main Camera. Keep the measured target offset.");
            return;
        }

        if ((transform.lossyScale - Vector3.one).sqrMagnitude > 0.0001f ||
            Vector3.Dot(transform.up, Vector3.up) < 0.999f ||
            (origin.Camera.transform.lossyScale - Vector3.one).sqrMagnitude > 0.0001f)
        {
            Fail("The local XR Origin must be upright with unit world scale, and Main Camera must have unit world scale.");
            return;
        }

        // Capture before the first Animator/VRIK evaluation. Measuring from the
        // rig's floor origin includes the Dummy's authored vertical placement.
        neutralHeadHeight = transform.InverseTransformPoint(references.head.position).y;
        eyeToHeadOffset = target.localPosition;
        geometryValid = Finite(neutralHeadHeight) && neutralHeadHeight > 0.1f &&
            Finite(eyeToHeadOffset.x) && Finite(eyeToHeadOffset.y) && Finite(eyeToHeadOffset.z);
        if (!geometryValid)
            Fail("The authored Dummy head geometry is invalid. No calibration data was submitted.");
    }

    private void Start()
    {
        if (!geometryValid)
            return;
        // Start runs after PlayerComfortCalibration.Awake has validated its
        // references. Only submit once: travel must not recapture a crouched pose.
        if (!calibration.isActiveAndEnabled)
        {
            Fail("Enable Player Comfort Calibration on the local root outside Play Mode, then restart the test.");
            return;
        }
        calibration.ConfigureAvatarHeight(neutralHeadHeight, eyeToHeadOffset);
        Debug.Log("[Local IK Calibration] Avatar geometry supplied. Look forward and hold still briefly while headset tracking is valid; existing calibration will release the comfort lock.", this);
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private void Fail(string message)
    {
        Debug.LogError("[Local IK Calibration] " + message, this);
        enabled = false;
    }
}
