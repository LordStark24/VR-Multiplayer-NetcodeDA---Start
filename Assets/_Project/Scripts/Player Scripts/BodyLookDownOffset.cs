using UnityEngine;
using Unity.Netcode;

[DefaultExecutionOrder(300)]
public class BodyLookDownOffset : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform head;
    [SerializeField] private Transform torsoVisual;

    [Header("Look Down Settings")]
    [SerializeField] private bool enableLookDownOffset = true;

    [SerializeField, Range(0f, 90f)]
    private float startAngle = 25f;

    [SerializeField, Range(0f, 90f)]
    private float maximumAngle = 75f;

    [SerializeField, Min(0f)]
    private float maximumBackwardOffset = 0.15f;

    [SerializeField, Min(0.1f)]
    private float smoothingSpeed = 8f;

    private NetworkObject playerNetworkObject;
    private Vector3 originalLocalPosition;
    private float currentOffset;

    private void Awake()
    {
        playerNetworkObject =
            GetComponentInParent<NetworkObject>();

        if (torsoVisual != null)
            originalLocalPosition = torsoVisual.localPosition;
    }

    private void LateUpdate()
    {
        if (head == null || torsoVisual == null)
            return;

        bool isLocalPlayer =
            playerNetworkObject != null &&
            playerNetworkObject.IsSpawned &&
            playerNetworkObject.IsOwner;

        float targetOffset = 0f;

        if (enableLookDownOffset && isLocalPlayer)
        {
            float downwardAngle = Mathf.Asin(
                Mathf.Clamp(-head.forward.y, -1f, 1f))
                * Mathf.Rad2Deg;

            float amount = Mathf.InverseLerp(
                startAngle,
                maximumAngle,
                downwardAngle);

            targetOffset = amount * maximumBackwardOffset;
        }

        currentOffset = Mathf.Lerp(
            currentOffset,
            targetOffset,
            1f - Mathf.Exp(-smoothingSpeed * Time.deltaTime));

        torsoVisual.localPosition =
            originalLocalPosition +
            Vector3.back * currentOffset;
    }

    private void OnDisable()
    {
        if (torsoVisual != null)
            torsoVisual.localPosition = originalLocalPosition;

        currentOffset = 0f;
    }
}