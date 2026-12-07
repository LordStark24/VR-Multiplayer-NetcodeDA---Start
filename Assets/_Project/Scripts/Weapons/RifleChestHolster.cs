using UnityEngine;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Filtering;

[DefaultExecutionOrder(100)]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]
public class RifleChestHolster : NetworkBehaviour, IXRSelectFilter
{
    private Rigidbody body;
    private XRGrabInteractable grab;
    private Transform holster;
    private NetworkVariable<ulong> startingPlayerId = new(
    ulong.MaxValue,
    NetworkVariableReadPermission.Everyone,
    NetworkVariableWritePermission.Owner);

    private bool IsMyStartingRifle =>
        IsSpawned &&
        IsOwner &&
        startingPlayerId.Value == NetworkManager.LocalClientId;

    public bool IsStartingRifle => startingPlayerId.Value != ulong.MaxValue;

    // Preserve ordinary pickup behaviour until a rifle is explicitly assigned
    // by the existing starting-weapon spawner. Other weapons remain shared.
    public bool CanLocalPlayerGrab =>
        IsSpawned && NetworkManager != null &&
        (!IsStartingRifle || IsMyStartingRifle);

    public bool canProcess => true;

    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        return CanLocalPlayerGrab;
    }

    private Collider[] rifleColliders;
    private CharacterController ignoredController;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        grab = GetComponent<XRGrabInteractable>();
        rifleColliders = GetComponentsInChildren<Collider>(true);

        grab.selectFilters.Add(this);
        grab.selectEntered.AddListener(OnGrabbed);
        grab.selectExited.AddListener(OnReleased);
    }

    public override void OnNetworkSpawn()
    {
        startingPlayerId.OnValueChanged += OnStartingPlayerChanged;
        // Remote copies receive movement through NetworkTransform.
        if (!IsOwner)
        {
            body.useGravity = false;
            body.isKinematic = true;
        }

        ProtectStartingRifleOwnership();
    }

    private void OnStartingPlayerChanged(ulong previous, ulong current)
    {
        // Assignment may arrive just after a remote client tried to select the
        // newly spawned object. Release that local selection once identity syncs.
        if (CanLocalPlayerGrab || grab == null || !grab.isSelected ||
            grab.interactionManager == null)
            return;

        var selectingInteractors = new List<IXRSelectInteractor>(grab.interactorsSelecting);
        foreach (var interactor in selectingInteractors)
            grab.interactionManager.SelectExit(interactor, grab);
    }

    private void ProtectStartingRifleOwnership()
    {
        if (!IsSpawned || !IsOwner || !IsStartingRifle ||
            NetworkManager == null || !NetworkManager.DistributedAuthorityMode)
            return;

        // Personal rifles must not transfer on a grab OR be redistributed when
        // another player joins. This changes only this assigned spawned instance.
        // A false return can simply mean these flags are already applied.
        NetworkObject.SetOwnershipStatus(
            Unity.Netcode.NetworkObject.OwnershipStatus.None, true);
    }

    private void UpdatePlayerCollisionExclusion()
    {
        CharacterController controller = null;

        if (IsOwner && VRRigReferences.Instance != null)
        {
            var rig = VRRigReferences.Instance;

            controller = rig.GetComponentInParent<CharacterController>();

            if (controller == null)
            {
                controller =
                    rig.GetComponentInChildren<CharacterController>(true);
            }
        }

        if (ignoredController != controller)
        {
            RestorePlayerCollisions();
            ignoredController = controller;
        }

        if (ignoredController == null ||
            !ignoredController.enabled ||
            !ignoredController.gameObject.activeInHierarchy)
        {
            return;
        }

        foreach (var rifleCollider in rifleColliders)
        {
            if (rifleCollider == null ||
                !rifleCollider.enabled ||
                !rifleCollider.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (!Physics.GetIgnoreCollision(
                rifleCollider, ignoredController))
            {
                Physics.IgnoreCollision(
                    rifleCollider, ignoredController, true);
            }
        }
    }

    private void RestorePlayerCollisions()
    {
        if (ignoredController != null && rifleColliders != null)
        {
            foreach (var rifleCollider in rifleColliders)
            {
                if (rifleCollider != null)
                {
                    Physics.IgnoreCollision(
                        rifleCollider, ignoredController, false);
                }
            }
        }

        ignoredController = null;
    }

    public override void OnNetworkDespawn()
    {
        startingPlayerId.OnValueChanged -= OnStartingPlayerChanged;
        RestorePlayerCollisions();
        base.OnNetworkDespawn();
    }
    public void PlaceInHolster(Transform target)
    {
        if (!IsMyStartingRifle || target == null || grab.isSelected)
            return;

        holster = target;

        body.useGravity = false;
        body.isKinematic = true;

        FollowHolster();
    }

    private void LateUpdate()
    {
        if (!IsSpawned)
            return;

        UpdatePlayerCollisionExclusion();

        if (!IsOwner)
        {
            if (!grab.isSelected)
            {
                body.useGravity = false;
                body.isKinematic = true;
            }

            return;
        }

        if (holster != null && !grab.isSelected)
            FollowHolster();
    }

    private void FollowHolster()
    {
        transform.SetPositionAndRotation(
            holster.position,
            holster.rotation);
    }
    public void AssignStartingPlayer(ulong clientId)
    {
        if (!IsSpawned || !IsOwner ||
            startingPlayerId.Value != ulong.MaxValue)
        {
            return;
        }

        startingPlayerId.Value = clientId;
        ProtectStartingRifleOwnership();
    }

    private void OnGrabbed(SelectEnterEventArgs args)
    {
        // Stop following the chest. XR Grab controls movement now.
        holster = null;
    }

    private void OnReleased(SelectExitEventArgs args)
    {
        if (!IsSpawned || !IsOwner || grab.isSelected)
            return;

        GetComponent<RifleWeapon>()?.StopFiring();

        var rig = VRRigReferences.Instance;

        if (IsMyStartingRifle &&
            rig != null &&
            rig.rifleHolster != null)
        {
            PlaceInHolster(rig.rifleHolster);
            return;
        }

        // Unassigned found weapons still drop normally.
        holster = null;
        body.isKinematic = true;
        body.useGravity = false;
    }

    public override void OnLostOwnership()
    {
        RestorePlayerCollisions();
        holster = null;

        body.useGravity = false;
        body.isKinematic = true;
    }

    private void OnDestroy()
    {
        RestorePlayerCollisions();
        if (grab == null)
            return;

        grab.selectFilters.Remove(this);
        grab.selectEntered.RemoveListener(OnGrabbed);
        grab.selectExited.RemoveListener(OnReleased);
    }
}
