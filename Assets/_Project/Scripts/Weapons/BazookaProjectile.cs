using System;
using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Components;

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(NetworkTransform))]
public class BazookaProjectile : NetworkBehaviour
{
    [Header("Appearance")]
    [SerializeField] private GameObject flightVisual;
    [SerializeField] private GameObject explosionPrefab;
    [SerializeField, Min(0.1f)] private float explosionLifetime = 10f;

    [Header("Visual Spin")]
    [SerializeField] private float spinDegreesPerSecond = 720f;

    private Quaternion initialVisualRotation;
    private float spinAngle;

    [Header("Collision")]
    [SerializeField, Min(0.01f)] private float collisionRadius = 0.08f;
    [SerializeField] private LayerMask collisionLayers = ~0;

    [Header("Flight Audio")]
    [SerializeField] private AudioSource flightAudioSource;

    // One value keeps the impact position and all damage data together.
    // Victims never need to resolve the launcher, which may already be gone.
    public struct ExplosionState : INetworkSerializable, IEquatable<ExplosionState>
    {
        public bool Detonated;
        public Vector3 Position;
        public int Damage;
        public float CoreRadius;
        public float OuterRadius;
        public ulong ShooterClientId;
        public double DetonatedAt;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref Detonated);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Damage);
            serializer.SerializeValue(ref CoreRadius);
            serializer.SerializeValue(ref OuterRadius);
            serializer.SerializeValue(ref ShooterClientId);
            serializer.SerializeValue(ref DetonatedAt);
        }

        public bool Equals(ExplosionState other)
        {
            return Detonated == other.Detonated &&
                Position.Equals(other.Position) &&
                Damage == other.Damage &&
                CoreRadius.Equals(other.CoreRadius) &&
                OuterRadius.Equals(other.OuterRadius) &&
                ShooterClientId == other.ShooterClientId &&
                DetonatedAt.Equals(other.DetonatedAt);
        }
    }

    private NetworkVariable<ExplosionState> explosion = new(
        default,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private Vector3 velocity;
    private Vector3 gravity;
    private double expiresAt;
    private double removeAt;
    private bool launched;
    private bool explosionShown;
    private bool localDamageProcessed;
    private NetworkObject sourceWeapon;
    private MansionMatchController match;

    private int launchDamage;
    private float launchCoreRadius;
    private float launchOuterRadius;
    private ulong shooterClientId;

    private void Awake()
    {
        // Independent of its launcher, but removed if its owner disconnects.
        GetComponent<NetworkObject>().DontDestroyWithOwner = false;

        if (flightVisual != null && flightVisual != gameObject)
            initialVisualRotation = flightVisual.transform.localRotation;
    }


    public void Launch(WeaponDefinition definition, NetworkObject launcher)
    {
        if (!IsSpawned || !IsOwner || launched ||
            definition == null || launcher == null)
            return;

        sourceWeapon = launcher;

        // Copy all flight and damage values before the launcher can despawn.
        velocity = transform.forward * Mathf.Max(0.1f, definition.projectileSpeed);
        gravity = Physics.gravity * Mathf.Max(0f, definition.projectileGravityMultiplier);
        expiresAt = NetworkManager.ServerTime.Time +
            Mathf.Max(0.1f, definition.projectileLifetime);

        launchDamage = Mathf.Max(0, definition.damage);
        launchOuterRadius = Mathf.Max(0.1f, definition.explosionOuterRadius);
        launchCoreRadius = Mathf.Clamp(
            definition.explosionCoreRadius, 0f, launchOuterRadius);
        shooterClientId = OwnerClientId;

        match = UnityEngine.Object.FindFirstObjectByType<MansionMatchController>();
        launched = true;
    }

    public bool TryGetExplosion(out ExplosionState state)
    {
        state = explosion.Value;
        return IsSpawned && state.Detonated;
    }

    private void Update()
    {
        if (!IsSpawned)
            return;

        if (explosion.Value.Detonated)
        {
            ShowExplosionOnce();
            ProcessLocalDamageOnce();

            if (IsOwner && NetworkManager.ServerTime.Time >= removeAt)
                NetworkObject.Despawn();

            return;
        }

        // Other clients receive movement through NetworkTransform.
        if (!IsOwner || !launched)
            return;

        if (match == null || !match.IsSpawned ||
            match.CurrentPhase != MansionMatchController.MatchPhase.Playing ||
            NetworkManager.ServerTime.Time >= expiresAt)
        {
            NetworkObject.Despawn();
            return;
        }

        Vector3 start = transform.position;
        foreach (var overlap in Physics.OverlapSphere(
            start, collisionRadius, collisionLayers, QueryTriggerInteraction.Ignore))
        {
            if (!IgnoreCollider(overlap))
            {
                Explode(start);
                return;
            }
        }

        float delta = Time.deltaTime;
        Vector3 movement = velocity * delta + gravity * (0.5f * delta * delta);
        velocity += gravity * delta;
        float distance = movement.magnitude;

        if (distance <= 0.0001f)
            return;

        var hits = Physics.SphereCastAll(
            start, collisionRadius, movement / distance, distance,
            collisionLayers, QueryTriggerInteraction.Ignore);

        bool found = false;
        RaycastHit closest = default;
        float closestDistance = float.PositiveInfinity;

        foreach (var hit in hits)
        {
            if (IgnoreCollider(hit.collider) || hit.distance >= closestDistance)
                continue;

            found = true;
            closest = hit;
            closestDistance = hit.distance;
        }

        if (found)
        {
            Explode(closest.point + closest.normal * 0.02f);
            return;
        }

        transform.position = start + movement;
        if (velocity.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(velocity);
    }

    private bool IgnoreCollider(Collider other)
    {
        if (other == null || other.transform.IsChildOf(transform))
            return true;

        if (sourceWeapon != null &&
            other.transform.IsChildOf(sourceWeapon.transform))
            return true;

        var rig = VRRigReferences.Instance;
        if (rig != null && other.transform.IsChildOf(rig.transform.root))
            return true;

        var health = other.GetComponentInParent<NetworkPlayerHealth>();
        return health != null && health.OwnerClientId == OwnerClientId;
    }

    private void Explode(Vector3 position)
    {
        if (!IsOwner || explosion.Value.Detonated)
            return;

        // Retain the existing two-second impact-state replication window.
        removeAt = NetworkManager.ServerTime.Time + 2d;
        explosion.Value = new ExplosionState
        {
            Detonated = true,
            Position = position,
            Damage = launchDamage,
            CoreRadius = launchCoreRadius,
            OuterRadius = launchOuterRadius,
            ShooterClientId = shooterClientId,
            DetonatedAt = NetworkManager.ServerTime.Time
        };

        ShowExplosionOnce();
        ProcessLocalDamageOnce();
        Debug.Log($"[Bazooka] Impact at {position}", this);
    }

    private void ProcessLocalDamageOnce()
    {
        if (localDamageProcessed || !explosion.Value.Detonated)
            return;

        localDamageProcessed = true;

        // Process the locally owned human player.
        var player = NetworkManager.LocalClient?.PlayerObject;

        if (player != null)
        {
            var health = player.GetComponent<NetworkPlayerHealth>();

            if (health != null && health.IsSpawned && health.IsOwner)
            {
                health.ApplyBazookaExplosion(this);
            }
        }

        // Process all locally owned AI bots.
        var bots = FindObjectsByType<AIBotHealth>(
            FindObjectsSortMode.None);

        foreach (var bot in bots)
        {
            if (bot != null && bot.IsSpawned && bot.IsOwner)
            {
                bot.ApplyBazookaExplosion(this);
            }
        }
    }

    private void ShowExplosionOnce()
    {
        if (explosionShown)
            return;

        explosionShown = true;
        if (flightAudioSource != null)
            flightAudioSource.Stop();

        if (flightVisual != null)
            flightVisual.SetActive(false);

        if (explosionPrefab == null)
            return;

        GameObject effect = Instantiate(
            explosionPrefab, explosion.Value.Position, Quaternion.identity);

        foreach (var particles in effect.GetComponentsInChildren<ParticleSystem>())
        {
            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Play(false);
        }

        Destroy(effect, explosionLifetime);
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        localDamageProcessed = false;
        if (!explosion.Value.Detonated && flightAudioSource != null &&
            flightAudioSource.clip != null)
            flightAudioSource.Play();
    }

    public override void OnNetworkDespawn()
    {
        if (flightAudioSource != null)
            flightAudioSource.Stop();

        base.OnNetworkDespawn();
    }

    private void LateUpdate()
    {
        if (!IsSpawned || explosion.Value.Detonated ||
            flightVisual == null || flightVisual == gameObject)
            return;

        spinAngle = Mathf.Repeat(
            spinAngle + spinDegreesPerSecond * Time.deltaTime,
            360f);

        flightVisual.transform.localRotation =
            Quaternion.AngleAxis(spinAngle, Vector3.forward) *
            initialVisualRotation;
    }
}
