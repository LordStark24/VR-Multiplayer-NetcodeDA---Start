using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using TMPro;

public class WristHealthDisplay : MonoBehaviour
{
    [SerializeField] private Canvas healthCanvas;
    [SerializeField] private Image healthFill;
    [SerializeField] private TMP_Text healthText;
    [SerializeField] private Transform head;

    [SerializeField, Range(-1f, 1f)]
    private float facingThreshold = 0.5f;

    private void Awake()
    {
        if (healthCanvas != null)
            healthCanvas.enabled = false;
    }

    private void Update()
    {
        if (healthCanvas == null ||
            healthFill == null ||
            healthText == null)
        {
            return;
        }

        var network = NetworkManager.Singleton;

        var player = network != null && network.IsConnectedClient
            ? network.LocalClient?.PlayerObject
            : null;

        var health = player != null
            ? player.GetComponent<NetworkPlayerHealth>()
            : null;

        bool ready =
            health != null &&
            health.IsSpawned &&
            health.IsOwner;

        bool facingPlayer = false;

        if (ready && head != null)
        {
            Vector3 directionToHead =
                (head.position - healthCanvas.transform.position).normalized;

            // The visible front of the UI faces along negative local Z.
            Vector3 displayFront = -healthCanvas.transform.forward;

            facingPlayer =
                Vector3.Dot(displayFront, directionToHead) >= facingThreshold;
        }

        healthCanvas.enabled = ready && facingPlayer;

        if (!ready)
            return;

        float fraction = Mathf.Clamp01(
            (float)health.CurrentHealth /
            Mathf.Max(1, health.MaximumHealth));

        // Resize the stretched image from left to right.
        healthFill.rectTransform.anchorMax =
            new Vector2(fraction, 1f);

        healthFill.color = fraction > 0.5f
            ? Color.green
            : fraction > 0.25f
                ? Color.yellow
                : Color.red;

        healthText.text =
            $"{Mathf.RoundToInt(fraction * 100f)}%";
    }

    private void OnDisable()
    {
        if (healthCanvas != null)
            healthCanvas.enabled = false;
    }
}