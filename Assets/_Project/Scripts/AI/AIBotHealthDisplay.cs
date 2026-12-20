
using UnityEngine;
using UnityEngine.UI;
using TMPro;

[DefaultExecutionOrder(200)]
[RequireComponent(typeof(Canvas))]
public class AIBotHealthDisplay : MonoBehaviour
{
    [Header("Bot References")]
    [SerializeField] private AIBotHealth botHealth;
    [SerializeField] private Transform head;

    [Header("Display")]
    [SerializeField] private Image healthFill;
    [SerializeField] private TMP_Text healthText;

    [Header("Position")]
    [SerializeField]
    private Vector3 worldOffset =
        new Vector3(0f, 0.12f, 0f);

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

        if (botHealth == null)
            botHealth = GetComponentInParent<AIBotHealth>();

        healthCanvas.enabled = false;
    }

    private void LateUpdate()
    {
        bool visible =
            botHealth != null &&
            botHealth.IsSpawned &&
            head != null;

        if (healthCanvas.enabled != visible)
            healthCanvas.enabled = visible;

        if (!visible)
            return;

        transform.position = head.position + worldOffset;

        if (viewingCamera == null ||
            !viewingCamera.isActiveAndEnabled)
        {
            viewingCamera = Camera.main;
        }

        if (viewingCamera != null)
        {
            transform.rotation = Quaternion.Euler(
                0f,
                viewingCamera.transform.eulerAngles.y,
                0f);
        }

        int current = botHealth.CurrentHealth;
        int maximum = Mathf.Max(1, botHealth.MaximumHealth);

        if (current == displayedHealth &&
            maximum == displayedMaximum)
            return;

        displayedHealth = current;
        displayedMaximum = maximum;

        float fraction = Mathf.Clamp01(
            (float)current / maximum);

        if (healthFill != null)
        {
            healthFill.rectTransform.anchorMax =
                new Vector2(fraction, 1f);

            healthFill.color = fraction > 0.5f
                ? healthyColour
                : fraction > 0.25f
                    ? mediumColour
                    : lowColour;
        }

        if (healthText != null)
        {
            healthText.text =
                $"{Mathf.RoundToInt(fraction * 100f)}%";
        }
    }
}
