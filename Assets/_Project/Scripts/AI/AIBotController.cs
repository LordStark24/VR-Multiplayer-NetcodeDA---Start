
using UnityEngine;
using Unity.Netcode;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public class AIBotController : NetworkBehaviour
{
    [Header("Bot Identity")]
    [SerializeField] private string botName = "AI Bot";

    [Header("Respawn Settings")]
    [SerializeField, Min(0.1f)]
    private float respawnDelay = 3f;

    public string BotName => botName;
    public float RespawnDelay => respawnDelay;
}
