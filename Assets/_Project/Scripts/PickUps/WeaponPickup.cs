using UnityEngine;
using Unity.Netcode;

[RequireComponent(typeof(NetworkObject))]
public class WeaponPickup : NetworkBehaviour
{
    [Header("Pickup Appearance")]
    [SerializeField] private GameObject pickupVisual;
    [SerializeField] private PickupTierVisual pickupTierVisual;

    [Header("Weapons — Levels 1 to 6")]
    [SerializeField]
    private WeaponDefinition[] levelDefinitions =
        new WeaponDefinition[6];

    [Header("Spawn")]
    [SerializeField] private Transform weaponSpawnPoint;

    [SerializeField, Min(1f)]
    private float respawnSeconds = 60f;

    private NetworkVariable<double> availableAt = new(
        0d,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private MansionMatchController matchController;
    private int displayedLevel;

    private bool requestPending;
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

    public event System.Action<GameObject> LocalWeaponSpawned;

    public override void OnNetworkSpawn()
    {
        UpdateAppearance();
    }

    public override void OnNetworkDespawn()
    {
        requestPending = false;
    }

    private void Update()
    {
        if (IsSpawned)
            UpdateAppearance();
    }

    private int GetLocalLevel()
    {
        var progression = PlayerProgression.Local;

        return progression != null
            ? Mathf.Clamp(progression.Level, 1, 6)
            : 1;
    }

    private void UpdateAppearance()
    {
        if (matchController == null)
        {
            matchController =
                Object.FindFirstObjectByType<MansionMatchController>();
        }

        int level = GetLocalLevel();

        if (pickupTierVisual != null &&
            displayedLevel != level)
        {
            pickupTierVisual.ShowLevel(level);
            displayedLevel = level;
        }

        bool available = IsAvailable;

        if (pickupVisual != null &&
            pickupVisual.activeSelf != available)
        {
            pickupVisual.SetActive(available);
        }
    }

    // The pickup interaction will call this method.
    public void RequestPickup()
    {
        if (!IsAvailable || requestPending)
            return;

        var player = NetworkManager.LocalClient?.PlayerObject;

        if (player == null)
            return;

        var health = player.GetComponent<NetworkPlayerHealth>();

        if (health == null || !health.IsAlive)
            return;

        requestPending = true;

        RequestCollectionRpc(
            new NetworkObjectReference(player),
            GetLocalLevel());
    }

    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestCollectionRpc(
        NetworkObjectReference playerReference,
        int level,
        RpcParams rpcParams = default)
    {
        ulong requester = rpcParams.Receive.SenderClientId;

        bool approved = false;
        uint number = collectionNumber;

        if (IsOwner &&
            IsAvailable &&
            level >= 1 &&
            level <= 6 &&
            GetDefinition(level) != null &&
            playerReference.TryGet(out NetworkObject player) &&
            player.OwnerClientId == requester)
        {
            var health = player.GetComponent<NetworkPlayerHealth>();

            if (health != null && health.IsAlive)
            {
                collectingClientId = requester;
                collectionNumber++;
                number = collectionNumber;
                awaitingConfirmation = true;

                // Reserve before notifying the collector.
                availableAt.Value =
                    NetworkManager.ServerTime.Time +
                    respawnSeconds;

                approved = true;
                UpdateAppearance();
            }
        }

        CollectionDecisionRpc(
            requester, level, number, approved);
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]
    private void CollectionDecisionRpc(
        ulong collectorId,
        int level,
        uint number,
        bool approved)
    {
        if (NetworkManager.LocalClientId != collectorId)
            return;

        requestPending = false;

        if (!approved)
            return;

        bool spawned = SpawnWeapon(level);

        ConfirmCollectionRpc(number, spawned);
    }

    private WeaponDefinition GetDefinition(int level)
    {
        int index = level - 1;

        if (levelDefinitions == null ||
            index < 0 ||
            index >= levelDefinitions.Length)
            return null;

        return levelDefinitions[index];
    }

    private bool SpawnWeapon(int level)
    {
        WeaponDefinition definition = GetDefinition(level);

        if (definition == null ||
            definition.weaponPrefab == null)
            return false;

        GameObject prefab = definition.weaponPrefab;

        if (prefab.GetComponent<NetworkObject>() == null ||
            (prefab.GetComponent<RifleWeapon>() == null &&
            prefab.GetComponent<BazookaWeapon>() == null))
        {
            Debug.LogError(
                "[Weapon Pickup] Weapon prefab requires NetworkObject " +
                "and either RifleWeapon or BazookaWeapon.", this);

            return false;
        }

        Transform spawnPoint = weaponSpawnPoint != null
            ? weaponSpawnPoint
            : transform;

        GameObject instance = Instantiate(
            prefab,
            spawnPoint.position,
            spawnPoint.rotation);

        NetworkObject weapon =
            instance.GetComponent<NetworkObject>();

        // Uses the same distributed-authority spawn approach
        // as the player's starting rifle.
        weapon.Spawn();
        LocalWeaponSpawned?.Invoke(instance);

        Debug.Log(
            $"[Weapon Pickup] Spawned " +
            $"{definition.displayName} for level {level}.", this);

        return true;
    }

    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
    private void ConfirmCollectionRpc(
        uint number,
        bool spawned,
        RpcParams rpcParams = default)
    {
        if (!IsOwner ||
            !awaitingConfirmation ||
            number != collectionNumber ||
            rpcParams.Receive.SenderClientId != collectingClientId)
            return;

        awaitingConfirmation = false;

        if (!spawned)
        {
            availableAt.Value = 0d;
            UpdateAppearance();

            Debug.LogWarning(
                "[Weapon Pickup] Spawn failed. " +
                "Pickup made available again.", this);

            return;
        }

        Debug.Log(
            $"[Weapon Pickup] Collected by " +
            $"{collectingClientId}. Returns after " +
            $"{respawnSeconds} seconds.", this);
    }

    [ContextMenu("Test / Collect Weapon")]
    private void TestCollectWeapon()
    {
        RequestPickup();
    }
}