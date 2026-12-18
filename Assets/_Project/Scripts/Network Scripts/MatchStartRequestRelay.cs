using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(NetworkPlayer))]
public class MatchStartRequestRelay : NetworkBehaviour
{
    private float nextRequestTime;

    public void RequestStart()
    {
        if (!IsSpawned || !IsOwner ||
            Time.unscaledTime < nextRequestTime)
            return;

        nextRequestTime = Time.unscaledTime + 1f;
        RequestStartRpc();
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]
    private void RequestStartRpc(RpcParams rpcParams = default)
    {
        if (!IsSpawned ||
            rpcParams.Receive.SenderClientId != OwnerClientId)
            return;

        if (SceneManager.GetActiveScene().name != "Start Scene")
            return;

        var connection =
            Object.FindFirstObjectByType<ConnectionManager>();

        // Only the current hub coordinator processes the request.
        if (connection == null ||
            connection.IsBusy ||
            connection.CurrentSession == null ||
            !connection.CurrentSession.IsHost)
            return;

        var travel = connection.GetComponent<MansionTravelManager>();

        if (travel == null)
        {
            Debug.LogError(
                "[Mansion] MansionTravelManager is missing.", this);
            return;
        }

        travel.StartMansionForRequester(GetComponent<NetworkPlayer>());
    }
}