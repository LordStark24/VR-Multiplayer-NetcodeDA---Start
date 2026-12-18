using UnityEngine;
using Unity.Netcode;

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(SphereCollider))]
public class HealthPickup : NetworkBehaviour
{
    [Header("Appearance")]
    [SerializeField] private GameObject pickupVisual;

    [Header("Restoration")]
    [SerializeField, Min(1)]
    private int levelOneRestoration = 40;

    [SerializeField, Min(0)]
    private int reductionPerLevel = 5;

    [Header("Respawn")]
    [SerializeField, Min(1f)]
    private float respawnSeconds = 60f;

    private NetworkVariable<double> availableAt = new(
        0d,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private SphereCollider pickupTrigger;
    private MansionMatchController matchController;

    private float nextCollectionCheck;
    private uint collectionNumber;
    private ulong collectingClientId;
    private bool awaitingConfirmation;

    public bool IsAvailable =>
        IsSpawned &&
        matchController != null &&
        matchController.IsSpawned &&
        matchController.CurrentPhase ==
            MansionMatchController.MatchPhase.Playing &&
        NetworkManager.ServerTime.Time >= availableAt.Value;

    private void Awake()
    {
        pickupTrigger = GetComponent<SphereCollider>();
    }

    public override void OnNetworkSpawn()
    {
        UpdateAppearance();
    }

    private void Update()
    {
        if (IsSpawned)
            UpdateAppearance();
    }

    private void UpdateAppearance()
    {
        if (matchController == null)
        {
            matchController =
                Object.FindFirstObjectByType<
                    MansionMatchController>();
        }

        bool available = IsAvailable;

        pickupTrigger.enabled = available;

        if (pickupVisual != null &&
            pickupVisual.activeSelf != available)
        {
            pickupVisual.SetActive(available);
        }
    }

    private void OnTriggerStay(Collider other)
    {
        if (!IsAvailable || Time.time < nextCollectionCheck)
            return;

        // Only this client's local rig requests collection.
        var rig = other.GetComponentInParent<VRRigReferences>();

        if (rig == null || rig != VRRigReferences.Instance)
            return;

        var player = NetworkManager.LocalClient?.PlayerObject;

        if (player == null)
            return;

        var playerHealth =
            player.GetComponent<NetworkPlayerHealth>();

        if (playerHealth == null ||
            !playerHealth.CanReceiveHealth)
        {
            return;
        }

        nextCollectionCheck = Time.time + 0.5f;

        var progression = PlayerProgression.Local;

        int level = progression != null
            ? Mathf.Clamp(progression.Level, 1, 6)
            : 1;

        RequestCollectionRpc(
            new NetworkObjectReference(player),
            level);
    }

    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestCollectionRpc(
        NetworkObjectReference playerReference,
        int playerLevel,
        RpcParams rpcParams = default)
    {
        if (!IsOwner || !IsAvailable)
            return;

        if (!playerReference.TryGet(out NetworkObject player))
            return;

        ulong requester = rpcParams.Receive.SenderClientId;

        if (player.OwnerClientId != requester)
            return;

        var playerHealth =
            player.GetComponent<NetworkPlayerHealth>();

        if (playerHealth == null ||
            !playerHealth.IsAlive ||
            playerHealth.CurrentHealth >= playerHealth.MaximumHealth)
        {
            return;
        }

        int level = Mathf.Clamp(playerLevel, 1, 6);

        int restoration = Mathf.Max(
            1,
            levelOneRestoration -
                (level - 1) * reductionPerLevel);

        collectingClientId = requester;
        collectionNumber++;
        awaitingConfirmation = true;

        // Reserve immediately: only one player can collect it.
        availableAt.Value =
            NetworkManager.ServerTime.Time + respawnSeconds;

        UpdateAppearance();

        GrantCollectionRpc(
            playerReference,
            requester,
            collectionNumber,
            restoration);
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]
    private void GrantCollectionRpc(
        NetworkObjectReference playerReference,
        ulong collectorId,
        uint number,
        int restoration)
    {
        if (NetworkManager.LocalClientId != collectorId)
            return;

        bool restored = false;

        if (playerReference.TryGet(out NetworkObject player) &&
            player.IsOwner)
        {
            var playerHealth =
                player.GetComponent<NetworkPlayerHealth>();

            if (playerHealth != null)
                restored = playerHealth.RestoreHealth(restoration);
        }

        ConfirmCollectionRpc(number, restored);
    }

    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
    private void ConfirmCollectionRpc(
        uint number,
        bool restored,
        RpcParams rpcParams = default)
    {
        if (!IsOwner ||
            !awaitingConfirmation ||
            number != collectionNumber ||
            rpcParams.Receive.SenderClientId != collectingClientId)
        {
            return;
        }

        awaitingConfirmation = false;

        if (!restored)
        {
            // For example, the player died before approval.
            availableAt.Value = 0d;
            UpdateAppearance();
            return;
        }

        Debug.Log(
            $"[Health Pickup] Collected by {collectingClientId}. " +
            $"Returns in {respawnSeconds} seconds.", this);
    }
}