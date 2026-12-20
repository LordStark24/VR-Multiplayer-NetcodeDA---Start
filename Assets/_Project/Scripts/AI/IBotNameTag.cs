
using UnityEngine;
using TMPro;

[DefaultExecutionOrder(200)]
public class AIBotNameTag : MonoBehaviour
{
    [Header("Bot References")]
    [SerializeField] private AIBotController botController;
    [SerializeField] private Transform head;

    [Header("Display")]
    [SerializeField] private TMP_Text nameText;

    [Header("Position")]
    [SerializeField] private float heightAboveHead = 0.3f;

    private Camera viewingCamera;

    private void Awake()
    {
        if (botController == null)
            botController =
                GetComponentInParent<AIBotController>();

        if (nameText == null)
            nameText = GetComponentInChildren<TMP_Text>(true);
    }

    private void LateUpdate()
    {
        if (botController == null ||
            !botController.IsSpawned ||
            head == null ||
            nameText == null)
            return;

        nameText.text = botController.BotName;

        transform.position =
            head.position + Vector3.up * heightAboveHead;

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
    }
}
