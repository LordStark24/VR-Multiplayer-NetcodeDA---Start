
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

    public void ApplyBazookaExplosion(BazookaProjectile projectile)
    {
        if (!IsSpawned || !IsOwner || !IsAlive ||
            projectile == null ||
            !projectile.TryGetExplosion(out var blast))
            return;

        if (blast.Damage <= 0 ||
            blast.OuterRadius <= 0f ||
            blast.CoreRadius < 0f ||
            blast.CoreRadius > blast.OuterRadius)
            return;

        var match = FindFirstObjectByType<MansionMatchController>();

        if (match == null || !match.IsSpawned ||
            match.CurrentPhase != MansionMatchController.MatchPhase.Playing)
            return;

        float distance = float.PositiveInfinity;

        foreach (var body in GetComponentsInChildren<Collider>())
        {
            if (!body.enabled ||
                !body.gameObject.activeInHierarchy ||
                body.isTrigger ||
                body.GetComponentInParent<NetworkObject>() != NetworkObject)
                continue;

            if (body is MeshCollider mesh && !mesh.convex)
                continue;

            distance = Mathf.Min(
                distance,
                Vector3.Distance(
                    blast.Position,
                    body.ClosestPoint(blast.Position)));
        }

        if (float.IsPositiveInfinity(distance) ||
            distance >= blast.OuterRadius)
            return;

        float multiplier = distance <= blast.CoreRadius
            ? 1f
            : 1f - Mathf.InverseLerp(
                blast.CoreRadius,
                blast.OuterRadius,
                distance);

        int damage = Mathf.Clamp(
            Mathf.RoundToInt(blast.Damage * multiplier),
            0,
            blast.Damage);

        if (damage <= 0)
            return;

        ApplyDamage(damage);

        Debug.Log(
            $"[AI Bot Bazooka] Distance: {distance:F2}m | " +
            $"Zone: {(distance <= blast.CoreRadius ? "Core" : "Outer")} | " +
            $"Damage: {damage} | Health: {CurrentHealth}",
            this);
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
