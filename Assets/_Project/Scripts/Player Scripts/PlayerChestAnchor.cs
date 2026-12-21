using UnityEngine;

public class PlayerChestAnchor : MonoBehaviour
{
    [SerializeField] private Transform head;

    [Tooltip("Position relative to the headset's horizontal facing.")]
    [SerializeField]
    private Vector3 chestOffset =
        new Vector3(0f, -0.25f, 0.1f);

    [Header("Look Down Adjustment")]
    [SerializeField] private bool enableLookDownOffset = true;

    [SerializeField] private float startAngle = 25f;
    [SerializeField] private float maximumAngle = 75f;
    [SerializeField] private float maximumBackwardOffset = 0.15f;
    [SerializeField] private float smoothingSpeed = 8f;

    private float currentOffset;

    private void LateUpdate()
    {
        if (head == null)
            return;

        Quaternion facing = Quaternion.Euler(
            0f, head.eulerAngles.y, 0f);

        float downwardAngle = Mathf.Asin(
            Mathf.Clamp(-head.forward.y, -1f, 1f))
            * Mathf.Rad2Deg;

        float amount = Mathf.InverseLerp(
            startAngle,
            maximumAngle,
            downwardAngle);

        float targetOffset = enableLookDownOffset
            ? amount * maximumBackwardOffset
            : 0f;

        currentOffset = Mathf.Lerp(
            currentOffset,
            targetOffset,
            1f - Mathf.Exp(-smoothingSpeed * Time.deltaTime));

        Vector3 adjustedChestOffset =
            chestOffset + Vector3.back * currentOffset;

        transform.SetPositionAndRotation(
            head.position + facing * adjustedChestOffset,
            facing);
    }

    private void OnDisable()
    {
        currentOffset = 0f;
    }
}