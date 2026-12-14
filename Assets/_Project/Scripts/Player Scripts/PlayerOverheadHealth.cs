using UnityEngine;
using UnityEngine.UI;
using TMPro;

[DefaultExecutionOrder(200)]
[RequireComponent(typeof(Canvas))]
public class PlayerOverheadHealth : MonoBehaviour
{
    [Header("Player References")]
    [SerializeField] private NetworkPlayerHealth playerHealth;
    [SerializeField] private Transform head;

    [Header("Display")]
    [SerializeField] private Image healthFill;
    [SerializeField] private TMP_Text healthText;

    [Header("Position")]
    [SerializeField]
    private Vector3 worldOffset =
        new Vector3(0f, 0.35f, 0f);

    [Header("Colours")]
    [SerializeField] private Color healthyColour = Color.green;
    [SerializeField] private Color mediumColour = Color.yellow;
    [SerializeField] private Color lowColour = Color.red;

    private Canvas healthCanvas;
    private Camera viewingCamera;

    private int displayedHealth = -1;
    private int displayedMaximum = -1;

    private void Awake()
    {
        healthCanvas = GetComponent<Canvas>();

        if (playerHealth == null)
        {
            playerHealth =
                GetComponentInParent<NetworkPlayerHealth>();
        }

        // Wait until the network player is ready.
        healthCanvas.enabled = false;
    }

    private void LateUpdate()
    {
        bool visible =
            UnityEngine.SceneManagement.SceneManager
                .GetActiveScene().name == "ZombieMansionLevel01" &&
            playerHealth != null &&
            playerHealth.IsSpawned &&
            !playerHealth.IsOwner &&
            head != null;

        if (healthCanvas.enabled != visible)
            healthCanvas.enabled = visible;

        if (!visible)
            return;

        // Use world up so looking down doesn't tilt the bar.
        transform.position = head.position + worldOffset;

        if (viewingCamera == null ||
            !viewingCamera.isActiveAndEnabled)
        {
            viewingCamera = Camera.main;
        }

        if (viewingCamera != null)
        {
            // Follow the viewer's horizontal facing only.
            // Keep the health bar upright with no pitch or roll.
            transform.rotation = Quaternion.Euler(
                0f,
                viewingCamera.transform.eulerAngles.y,
                0f);
        }

        int current = playerHealth.CurrentHealth;
        int maximum = Mathf.Max(1, playerHealth.MaximumHealth);

        if (current == displayedHealth &&
            maximum == displayedMaximum)
        {
            return;
        }

        displayedHealth = current;
        displayedMaximum = maximum;

        float fraction = Mathf.Clamp01((float)current / maximum);

        if (healthFill != null)
        {
            // Match WristHealthDisplay: resize a stretched Image left to right.
            // In the prefab, Fill is a stretched child of Background.
            healthFill.rectTransform.anchorMax = new Vector2(fraction, 1f);

            healthFill.color = fraction > 0.5f
                ? healthyColour
                : fraction > 0.25f
                    ? mediumColour
                    : lowColour;
        }

        if (healthText != null)
            healthText.text = $"{Mathf.RoundToInt(fraction * 100f)}%";
    }
}