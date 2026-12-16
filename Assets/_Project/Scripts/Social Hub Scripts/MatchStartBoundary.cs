using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
public class MatchStartBoundary : MonoBehaviour
{
    private BoxCollider boundary;

    private void Awake()
    {
        boundary = GetComponent<BoxCollider>();
    }

    public bool ContainsPlayer(NetworkPlayer player)
    {
        if (player == null || !player.IsSpawned)
            return false;

        if (boundary == null)
            boundary = GetComponent<BoxCollider>();

        if (!boundary.enabled || !gameObject.activeInHierarchy)
            return false;

        Transform head = player.head;

        // Use the tracked local head directly for the owning player.
        if (player.IsOwner &&
            VRRigReferences.Instance != null &&
            VRRigReferences.Instance.head != null)
        {
            head = VRRigReferences.Instance.head;
        }

        if (head == null)
            return false;

        // Test against the actual box, including its rotation and scale.
        Vector3 position = boundary.transform.InverseTransformPoint(
            head.position) - boundary.center;

        Vector3 halfSize = boundary.size * 0.5f;

        return Mathf.Abs(position.x) <= halfSize.x &&
               Mathf.Abs(position.y) <= halfSize.y &&
               Mathf.Abs(position.z) <= halfSize.z;
    }

    [ContextMenu("Test / List Players Inside Boundary")]
    private void ListPlayersInside()
    {
        if (!Application.isPlaying)
        {
            Debug.Log("Run the game and connect to SocialHub first.", this);
            return;
        }

        int count = 0;

        foreach (var player in Object.FindObjectsByType<NetworkPlayer>(
                     FindObjectsSortMode.None))
        {
            if (!ContainsPlayer(player))
                continue;

            count++;

            Debug.Log(
                $"[Match Boundary] Inside: player {player.OwnerClientId}",
                this);
        }

        Debug.Log($"[Match Boundary] Players inside: {count}", this);
    }
}