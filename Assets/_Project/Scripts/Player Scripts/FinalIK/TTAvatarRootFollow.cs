using UnityEngine;
using Unity.Netcode;
using Unity.XR.CoreUtils;

[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
public class TTAvatarRootFollow : NetworkBehaviour
{
    [SerializeField] private Transform trackedHead;

    private NetworkVariable<float> floorOriginY = new(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private NetworkVariable<bool> heightReady = new(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private XROrigin localOrigin;
    private bool reportedMissingOrigin;

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        localOrigin = null;
        reportedMissingOrigin = false;

        if (IsOwner)
            heightReady.Value = false;
    }

    private void LateUpdate()
    {
        if (!IsSpawned || trackedHead == null)
            return;

        float targetY;

        if (IsOwner)
        {
            var rig = VRRigReferences.Instance;

            if (rig == null || rig.head == null)
                return;

            if (localOrigin == null)
                localOrigin = rig.head.GetComponentInParent<XROrigin>();

            if (localOrigin == null)
            {
                if (!reportedMissingOrigin)
                {
                    Debug.LogError(
                        "[Avatar Root] Cannot find the local XR Origin.",
                        this);

                    reportedMissingOrigin = true;
                }

                return;
            }

            // Follow the movement system's origin, including jumps,
            // stairs, respawns and scene travel. Do not use eye height.
            targetY = localOrigin.transform.position.y;

            floorOriginY.Value = targetY;
            heightReady.Value = true;
        }
        else
        {
            if (!heightReady.Value)
                return;

            targetY = floorOriginY.Value;
        }

        // transform.position = new Vector3(
        //     trackedHead.position.x,
        //     targetY,
        //     trackedHead.position.z);

        Vector3 position = transform.position;
        position.y = targetY;
        transform.position = position;
    }
}