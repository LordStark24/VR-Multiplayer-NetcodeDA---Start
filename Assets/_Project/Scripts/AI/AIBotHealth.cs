
using System.Collections;
using UnityEngine;
using Unity.Netcode;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(AIBotController))]
public class AIBotHealth : NetworkBehaviour
{
    [Header("Health Settings")]
    [SerializeField, Min(1)]
    private int maximumHealth = 100;

    private NetworkVariable<int> health = new(
        100,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private AIBotController botController;
    private Coroutine respawnRoutine;

    public int CurrentHealth => health.Value;
    public int MaximumHealth => maximumHealth;
    public bool IsAlive => health.Value > 0;

    private void Awake()
    {
        botController = GetComponent<AIBotController>();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        health.OnValueChanged += OnHealthChanged;

        if (IsOwner)
            health.Value = maximumHealth;
    }

    public override void OnNetworkDespawn()
    {
        health.OnValueChanged -= OnHealthChanged;

        if (respawnRoutine != null)
        {
            StopCoroutine(respawnRoutine);
            respawnRoutine = null;
        }

        base.OnNetworkDespawn();
    }


    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Everyone)]
    public void RequestWeaponDamageRpc(
        NetworkObjectReference weaponReference,
        bool confirmProcessing = false,
        RpcParams rpcParams = default)
    {
        if (!IsSpawned || !IsOwner)
            return;

        if (!weaponReference.TryGet(out NetworkObject weaponObject))
            return;

        var weapon = weaponObject.GetComponent<RifleWeapon>();

        if (weapon == null)
            return;

        if (weaponObject.OwnerClientId !=
            rpcParams.Receive.SenderClientId)
            return;

        try
        {
            if (!IsAlive || weapon.Damage <= 0)
                return;

            var match = FindFirstObjectByType<MansionMatchController>();

            if (match == null ||
                !match.IsSpawned ||
                match.CurrentPhase !=
                    MansionMatchController.MatchPhase.Playing)
                return;

            ApplyDamage(weapon.Damage);
        }
        finally
        {
            if (confirmProcessing &&
                IsSpawned &&
                weapon.IsSpawned)
            {
                weapon.ConfirmDamageProcessedRpc(
                    new NetworkObjectReference(NetworkObject));
            }
        }
    }


    public void ApplyDamage(int amount)
    {
        if (!IsSpawned || !IsOwner ||
            !IsAlive || amount <= 0)
            return;

        health.Value = Mathf.Max(
            0, health.Value - amount);
    }

    private void OnHealthChanged(int previous, int current)
    {
        Debug.Log(
            $"[AI Bot Health] {botController.BotName}: " +
            $"{previous} -> {current}", this);

        if (previous > 0 && current == 0)
        {
            Debug.Log(
                $"[AI Bot] {botController.BotName} eliminated.",
                this);

            if (IsOwner && respawnRoutine == null)
                respawnRoutine = StartCoroutine(Respawn());
        }
    }

    private IEnumerator Respawn()
    {
        yield return new WaitForSeconds(
            botController.RespawnDelay);

        if (IsSpawned && IsOwner)
        {
            health.Value = maximumHealth;

            Debug.Log(
                $"[AI Bot] {botController.BotName} respawned.",
                this);
        }

        respawnRoutine = null;
    }

    [ContextMenu("Test / Take 25 Damage")]
    private void TestTakeDamage()
    {
        if (Application.isPlaying)
            ApplyDamage(25);
    }
}
