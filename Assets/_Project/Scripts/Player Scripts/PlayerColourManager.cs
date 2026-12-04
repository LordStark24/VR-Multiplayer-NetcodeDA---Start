using UnityEngine;
using Unity.Netcode;

[RequireComponent(typeof(NetworkObject))]
public class PlayerColourManager : NetworkBehaviour
{
    private const ulong EmptySlot = ulong.MaxValue;

    [SerializeField]
    private Color[] colours =
    {
        new Color(0.95f, 0.25f, 0.20f), // Red
        new Color(0.20f, 0.55f, 0.95f), // Blue
        new Color(0.25f, 0.80f, 0.35f), // Green
        new Color(1.00f, 0.75f, 0.15f), // Yellow
        new Color(0.70f, 0.35f, 0.95f), // Purple
        new Color(1.00f, 0.45f, 0.15f), // Orange
        new Color(0.95f, 0.35f, 0.65f), // Pink
        new Color(0.15f, 0.85f, 0.80f), // Teal
        new Color(0.85f, 0.85f, 0.90f), // Silver
        new Color(0.60f, 0.80f, 0.15f)  // Lime
    };

    // Each position represents one colour.
    // Its value identifies the player object using that colour.
    private NetworkList<ulong> colourSlots;

    private float nextAssignmentCheck;
    private bool capacityWarningShown;

    private void Awake()
    {
        colourSlots = new NetworkList<ulong>(
            null,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);
    }

    private void Update()
    {
        if (!IsSpawned || !IsOwner ||
            Time.unscaledTime < nextAssignmentCheck)
        {
            return;
        }

        nextAssignmentCheck = Time.unscaledTime + 0.25f;

        if (colours == null || colours.Length == 0)
            return;

        // Populate once. Preserve existing reservations if
        // ownership transfers to another session owner.
        while (colourSlots.Count < colours.Length)
            colourSlots.Add(EmptySlot);

        var spawnedObjects =
            NetworkManager.SpawnManager.SpawnedObjects;

        // Release colours whose player objects have despawned.
        for (int i = 0; i < colourSlots.Count; i++)
        {
            ulong playerId = colourSlots[i];

            if (playerId == EmptySlot)
                continue;

            if (!spawnedObjects.TryGetValue(
                    playerId, out NetworkObject player) ||
                player.GetComponent<NetworkPlayerColour>() == null)
            {
                colourSlots[i] = EmptySlot;
            }
        }

        // First reserve returning players' previous colours.
        foreach (NetworkObject player in spawnedObjects.Values)
        {
            if (!player.IsSpawned ||
                FindSlot(player.NetworkObjectId) >= 0)
            {
                continue;
            }

            var appearance = player.GetComponent<NetworkPlayerColour>();

            if (appearance == null)
                continue;

            int preferred = appearance.PreferredColourSlot;

            if (preferred >= 0 &&
                preferred < colours.Length &&
                colourSlots[preferred] == EmptySlot)
            {
                colourSlots[preferred] = player.NetworkObjectId;

                Debug.Log(
                    $"[Colour] Player {player.OwnerClientId} " +
                    $"kept palette slot {preferred}.", this);
            }
        }

        // Then allocate unused colours to players without a reservation.
        foreach (NetworkObject player in spawnedObjects.Values)
        {
            if (!player.IsSpawned ||
                FindSlot(player.NetworkObjectId) >= 0)
            {
                continue;
            }

            var appearance = player.GetComponent<NetworkPlayerColour>();

            if (appearance == null ||
                appearance.PreferredColourSlot == -2)
            {
                continue;
            }

            int freeCount = 0;

            for (int i = 0; i < colours.Length; i++)
            {
                if (colourSlots[i] == EmptySlot)
                    freeCount++;
            }

            if (freeCount == 0)
            {
                if (!capacityWarningShown)
                {
                    Debug.LogWarning(
                        "[Colour] No unused colours remain.", this);

                    capacityWarningShown = true;
                }

                continue;
            }

            capacityWarningShown = false;

            int choice = Random.Range(0, freeCount);

            for (int i = 0; i < colours.Length; i++)
            {
                if (colourSlots[i] != EmptySlot)
                    continue;

                if (choice-- != 0)
                    continue;

                colourSlots[i] = player.NetworkObjectId;

                Debug.Log(
                    $"[Colour] Player {player.OwnerClientId} " +
                    $"assigned palette slot {i}.", this);

                break;
            }
        }
    }

    private int FindSlot(ulong playerObjectId)
    {
        for (int i = 0; i < colourSlots.Count; i++)
        {
            if (colourSlots[i] == playerObjectId)
                return i;
        }

        return -1;
    }

    public bool TryGetColour(
        ulong playerObjectId,
        out Color colour)
    {
        colour = Color.white;

        if (!IsSpawned || colours == null)
            return false;

        int index = FindSlot(playerObjectId);

        if (index < 0 || index >= colours.Length)
            return false;

        colour = colours[index];
        return true;
    }

    public int GetAssignedSlot(ulong playerObjectId)
    {
        return IsSpawned ? FindSlot(playerObjectId) : -1;
    }

}