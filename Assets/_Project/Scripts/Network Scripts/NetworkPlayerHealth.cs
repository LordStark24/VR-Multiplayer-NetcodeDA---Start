using UnityEngine;
using Unity.Netcode;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;

[RequireComponent(typeof(NetworkObject))]
public class NetworkPlayerHealth : NetworkBehaviour
{
    private const int StartingHealth = 100;

    private MansionSpawnPoints fallRecoverySpawns;
    private ConnectionManager fallRecoveryConnection;

    private NetworkVariable<int> health =
        new NetworkVariable<int>(
            StartingHealth,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

    [Header("Shooter Hit Confirmation")]
    [SerializeField] private AudioSource hitAudioSource;
    [SerializeField] private AudioClip hitConfirmedClip;
    [SerializeField, Range(0f, 1f)] private float hitVolume = 0.5f;


    private NetworkVariable<int> deaths = new(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    public int Deaths => deaths.Value;

    private NetworkVariable<int> damageDealt = new(
    0,
    NetworkVariableReadPermission.Everyone,
    NetworkVariableWritePermission.Owner);

    private NetworkVariable<int> kills = new(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    public int DamageDealt => damageDealt.Value;
    public int Kills => kills.Value;

    public int CurrentHealth => health.Value;
    public bool IsAlive => health.Value > 0;

    public override void OnNetworkSpawn()
    {
        processedBazookaProjectiles.Clear();
        healthSpawnedAt = NetworkManager.ServerTime.Time;
        health.OnValueChanged += OnHealthChanged;

        Debug.Log(
            $"[Health] Player spawned | Owner: {OwnerClientId} | " +
            $"Health: {CurrentHealth}");
    }

    public override void OnNetworkDespawn()
    {
        processedBazookaProjectiles.Clear();
        health.OnValueChanged -= OnHealthChanged;
    }

    private void OnHealthChanged(int previous, int current)
    {
        Debug.Log(
            $"[Health] Player {OwnerClientId}: {previous} -> {current}");

        if (previous > 0 && current == 0)
        {
            Debug.Log($"[Health] Player {OwnerClientId} died.");

            if (IsOwner)
            {
                deaths.Value++;

                Debug.Log(
                    $"[Score] Player {OwnerClientId} | Deaths: {Deaths}");

                MoveToPenaltyRoom();
            }
        }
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

        try
        {
            if (!IsAlive)
                return;

            var match =
                UnityEngine.Object.FindFirstObjectByType<
                    MansionMatchController>();

            if (match == null ||
                !match.IsSpawned ||
                match.CurrentPhase !=
                    MansionMatchController.MatchPhase.Playing)
            {
                return;
            }

            ulong shooterId = rpcParams.Receive.SenderClientId;

            // The request must come from the weapon's owner.
            if (weaponObject.OwnerClientId != shooterId)
                return;

            if (shooterId == OwnerClientId || weapon.Damage <= 0)
                return;

            int actualDamage =
                Mathf.Min(CurrentHealth, weapon.Damage);

            health.Value -= actualDamage;


            AwardCombatCreditRpc(
                shooterId,
                actualDamage,
                health.Value == 0);

            Debug.Log(
                $"[Health] Player {OwnerClientId} hit by {shooterId} | " +
                $"Damage: {actualDamage} | Health: {CurrentHealth}");
        }
        finally
        {
            // Confirm rejected requests too: for example, the target
            // had already died or the match had just finished.
            if (confirmProcessing &&
                IsSpawned &&
                weapon.IsSpawned)
            {
                weapon.ConfirmDamageProcessedRpc(
                    new NetworkObjectReference(NetworkObject));
            }
        }
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]

    private void AwardCombatCreditRpc(
    ulong shooterId,
    int actualDamage,
    bool killed,
    RpcParams rpcParams = default)
    {
        // Only accept credit reported by this victim's owner.
        if (rpcParams.Receive.SenderClientId != OwnerClientId)
            return;

        if (NetworkManager.LocalClientId != shooterId ||
            shooterId == OwnerClientId ||
            actualDamage <= 0 ||
            actualDamage > StartingHealth)
            return;

        var localPlayer = NetworkManager.LocalClient?.PlayerObject;

        if (localPlayer == null)
            return;

        var shooterHealth =
            localPlayer.GetComponent<NetworkPlayerHealth>();

        if (shooterHealth == null ||
            !shooterHealth.IsSpawned ||
            !shooterHealth.IsOwner)
            return;

        shooterHealth.damageDealt.Value += actualDamage;

        if (shooterHealth.hitAudioSource != null &&
    shooterHealth.hitConfirmedClip != null)
        {
            shooterHealth.hitAudioSource.PlayOneShot(
                shooterHealth.hitConfirmedClip,
                shooterHealth.hitVolume);
        }

        if (killed)
        {
            shooterHealth.kills.Value++;
        }

        Debug.Log(
            $"[Score] Player {shooterId} | " +
            $"Damage dealt: {shooterHealth.DamageDealt} | " +
            $"Kills: {shooterHealth.Kills} | " +
            $"Deaths: {shooterHealth.Deaths}");
    }

    // Only used by the separate bazooka damage path.
    private readonly HashSet<ulong> processedBazookaProjectiles = new();
    private double healthSpawnedAt;

    // Called on each victim's own client after receiving the rocket's
    // complete explosion state. The launcher is not needed here.
    public void ApplyBazookaExplosion(BazookaProjectile projectile)
    {
        if (!IsSpawned || !IsOwner || projectile == null ||
            !projectile.TryGetExplosion(out var blast))
            return;

        // Never process this rocket twice, including across a respawn.
        if (!processedBazookaProjectiles.Add(projectile.NetworkObjectId))
            return;

        // A player joining after the impact must not receive historical damage.
        if (blast.DetonatedAt < healthSpawnedAt)
            return;

        if (!IsAlive || blast.ShooterClientId == OwnerClientId ||
            blast.ShooterClientId != projectile.OwnerClientId ||
            blast.Damage <= 0 ||
            float.IsNaN(blast.CoreRadius) || float.IsInfinity(blast.CoreRadius) ||
            float.IsNaN(blast.OuterRadius) || float.IsInfinity(blast.OuterRadius) ||
            blast.OuterRadius <= 0f || blast.CoreRadius < 0f ||
            blast.CoreRadius > blast.OuterRadius ||
            float.IsNaN(blast.Position.x) || float.IsInfinity(blast.Position.x) ||
            float.IsNaN(blast.Position.y) || float.IsInfinity(blast.Position.y) ||
            float.IsNaN(blast.Position.z) || float.IsInfinity(blast.Position.z))
            return;

        var match = UnityEngine.Object.FindFirstObjectByType<MansionMatchController>();
        if (match == null || !match.IsSpawned ||
            match.CurrentPhase != MansionMatchController.MatchPhase.Playing)
            return;

        // Measure to the player's body rather than just their root position.
        // Ignore trigger volumes and colliders on separately networked objects
        // such as held weapons.
        float distance = float.PositiveInfinity;
        foreach (var body in GetComponentsInChildren<Collider>())
        {
            if (!body.enabled || !body.gameObject.activeInHierarchy || body.isTrigger ||
                body.GetComponentInParent<NetworkObject>() != NetworkObject)
                continue;

            // ClosestPoint requires a supported collider shape.
            if (body is MeshCollider mesh && !mesh.convex)
                continue;

            distance = Mathf.Min(distance,
                Vector3.Distance(blast.Position, body.ClosestPoint(blast.Position)));
        }

        if (float.IsPositiveInfinity(distance))
            distance = Vector3.Distance(blast.Position, transform.position);

        if (distance >= blast.OuterRadius)
            return;

        float multiplier = distance <= blast.CoreRadius ? 1f :
            1f - Mathf.InverseLerp(blast.CoreRadius, blast.OuterRadius, distance);
        int damage = Mathf.Clamp(
            Mathf.RoundToInt(blast.Damage * multiplier), 0, blast.Damage);
        int actualDamage = Mathf.Min(CurrentHealth, damage);

        if (actualDamage <= 0)
            return;

        // Reuse the existing death callback and combat-credit path.
        health.Value -= actualDamage;
        AwardCombatCreditRpc(blast.ShooterClientId, actualDamage, health.Value == 0);

        Debug.Log(
            $"[Bazooka Damage] Player {OwnerClientId} hit by {blast.ShooterClientId} | " +
            $"Damage: {actualDamage} | Health: {CurrentHealth}", this);
    }

    [ContextMenu("Test / Take 25 Damage")]
    private void TestTakeDamage()
    {
        if (!Application.isPlaying || !IsSpawned || !IsOwner)
        {
            Debug.LogWarning(
                "[Health] Run this test on your locally owned network player.");
            return;
        }

        health.Value = Mathf.Max(0, health.Value - 25);
    }

    private void MoveToPenaltyRoom()
    {
        var penaltySpawn =
            UnityEngine.Object.FindFirstObjectByType<PenaltyRoomSpawn>();

        if (penaltySpawn == null)
        {
            Debug.LogError("[Health] PenaltyRoomSpawn was not found.");
            return;
        }

        if (VRRigReferences.Instance == null)
        {
            Debug.LogError("[Health] Local VR rig was not found.");
            return;
        }

        Transform rigRoot = VRRigReferences.Instance.transform.root;
        var controller = rigRoot.GetComponent<CharacterController>();

        if (controller == null)
        {
            Debug.LogError("[Health] No CharacterController on the local VR rig root.");
            return;
        }

        Quaternion rotation =
            Quaternion.Euler(0f, penaltySpawn.transform.eulerAngles.y, 0f);

        // Put the bottom center of the capsule at the penalty marker.
        float halfHeight = Mathf.Max(controller.height * 0.5f, controller.radius);
        Vector3 capsuleFeet = controller.center - Vector3.up * halfHeight;
        Vector3 rootPosition = penaltySpawn.transform.position - rotation * capsuleFeet;

        ResetFallingMotion(rigRoot);
        rigRoot.SetPositionAndRotation(rootPosition, rotation);

        Debug.Log("[Health] Moved local player to the penalty room.");

        StartCoroutine(RespawnAfterPenalty());
    }

    private IEnumerator RespawnAfterPenalty()
    {
        yield return new WaitForSeconds(15f);

        // The avatar may have despawned while the player was waiting.
        if (!IsSpawned || !IsOwner || health.Value > 0)
            yield break;

        var match =
            UnityEngine.Object.FindFirstObjectByType<MansionMatchController>();

        // Don't respawn if the match has finished.
        if (match == null || !match.IsSpawned || match.CurrentPhase != MansionMatchController.MatchPhase.Playing)
        {
            yield break;
        }

        var mansionSpawns =
    UnityEngine.Object.FindFirstObjectByType<MansionSpawnPoints>();

        var rig = VRRigReferences.Instance;

        if (mansionSpawns == null || mansionSpawns.respawnBounds == null ||
            mansionSpawns.respawnGeometryLayers.value == 0 ||
            rig == null || rig.head == null)
        {
            Debug.LogError("[Health] Respawn setup is incomplete. Staying in penalty room.");
            yield break;
        }

        Transform rigRoot = rig.transform.root;
        var controller = rigRoot.GetComponent<CharacterController>();

        if (controller == null)
        {
            Debug.LogError("[Health] No CharacterController on the local rig root.");
            yield break;
        }

        var candidates = new List<Transform>();

        if (mansionSpawns.spawnPoints != null)
        {
            foreach (var marker in mansionSpawns.spawnPoints)
            {
                if (marker != null && marker != mansionSpawns.safeRespawnPoint)
                    candidates.Add(marker);
            }
        }

        while (candidates.Count > 0)
        {
            int index = Random.Range(0, candidates.Count);
            Transform marker = candidates[index];
            candidates.RemoveAt(index);

            if (TryRespawnAt(marker, mansionSpawns, rigRoot, rig.head, controller))
                yield break;
        }

        if (TryRespawnAt(mansionSpawns.safeRespawnPoint, mansionSpawns,
                         rigRoot, rig.head, controller))
        {
            yield break;
        }

        Debug.LogError("[Health] No safe respawn found. Staying in penalty room.");
    }

    private bool TryRespawnAt(
    Transform marker,
    MansionSpawnPoints spawns,
    Transform rigRoot,
    Transform head,
    CharacterController controller)
    {
        if (marker == null || !InsideRespawnBounds(spawns.respawnBounds, marker.position))
            return false;

        // Preserve an upright rig even if the marker is tilted.
        Quaternion rotation = Quaternion.Euler(0f, marker.eulerAngles.y, 0f);

        // Put the headset's horizontal position at the marker.
        Vector3 headOffset = Quaternion.Inverse(rigRoot.rotation) *
                             (head.position - rigRoot.position);
        Vector3 rotatedOffset = rotation * headOffset;
        rotatedOffset.y = 0f;
        Vector3 rootPosition = marker.position - rotatedOffset;

        // Calculate where the controller's capsule will actually land.
        // This assumes the CharacterController is on an upright, unit-scale root.
        Vector3 centerOffset = rotation * controller.center;
        Vector3 center = rootPosition + centerOffset;
        float radius = controller.radius;
        float halfHeight = Mathf.Max(controller.height * 0.5f, radius);

        Vector3 floorProbe = new Vector3(center.x, marker.position.y + 0.5f, center.z);
        if (!Physics.Raycast(floorProbe, Vector3.down, out RaycastHit floor,
                             1f, spawns.respawnGeometryLayers,
                             QueryTriggerInteraction.Ignore) ||
            Vector3.Angle(floor.normal, Vector3.up) > controller.slopeLimit ||
            !InsideRespawnBounds(spawns.respawnBounds, floor.point))
        {
            return false;
        }

        const float floorClearance = 0.05f;
        rootPosition.y = floor.point.y + halfHeight + floorClearance - centerOffset.y;
        center = rootPosition + centerOffset;

        float segment = halfHeight - radius;
        if (Physics.CheckCapsule(center - Vector3.up * segment,
                                 center + Vector3.up * segment,
                                 radius, spawns.respawnGeometryLayers,
                                 QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        ResetFallingMotion(rigRoot);
        rigRoot.SetPositionAndRotation(rootPosition, rotation);
        health.Value = StartingHealth;
        Debug.Log($"[Health] Respawned at {marker.name} with {health.Value} health.");
        return true;
    }

    private static bool InsideRespawnBounds(BoxCollider box, Vector3 point)
    {
        // Use the box dimensions directly because its collider is disabled.
        Vector3 local = box.transform.InverseTransformPoint(point) - box.center;
        Vector3 half = box.size * 0.5f;

        return Mathf.Abs(local.x) <= half.x &&
               Mathf.Abs(local.y) <= half.y &&
               Mathf.Abs(local.z) <= half.z;
    }

    public int MaximumHealth => StartingHealth;

    public bool CanReceiveHealth =>
        IsSpawned &&
        IsOwner &&
        IsAlive &&
        CurrentHealth < MaximumHealth;

    public bool RestoreHealth(int amount)
    {
        if (!CanReceiveHealth || amount <= 0)
            return false;

        var match =
            UnityEngine.Object.FindFirstObjectByType<
                MansionMatchController>();

        if (match == null ||
            !match.IsSpawned ||
            match.CurrentPhase !=
                MansionMatchController.MatchPhase.Playing)
        {
            return false;
        }

        int previous = CurrentHealth;

        health.Value = previous +
            Mathf.Min(amount, MaximumHealth - previous);

        Debug.Log(
            $"[Health] Restored {CurrentHealth - previous} HP | " +
            $"Health: {CurrentHealth}/{MaximumHealth}", this);

        return CurrentHealth > previous;
    }

    private void LateUpdate()
    {
        // Only this player's owner processes their fall.
        if (!IsSpawned || !IsOwner || !IsAlive ||
            NetworkManager == null ||
            !NetworkManager.IsConnectedClient ||
            NetworkManager.ShutdownInProgress)
        {
            return;
        }

        var scene = SceneManager.GetActiveScene();

        if (scene.name != "ZombieMansionLevel01")
            return;

        if (fallRecoveryConnection == null)
        {
            fallRecoveryConnection =
                UnityEngine.Object.FindFirstObjectByType<ConnectionManager>();
        }

        // Do not process falls while entering or leaving a session.
        if (fallRecoveryConnection == null ||
            fallRecoveryConnection.IsBusy ||
            fallRecoveryConnection.IsQuitting ||
            fallRecoveryConnection.CurrentSession == null)
        {
            return;
        }

        if (fallRecoverySpawns == null)
        {
            fallRecoverySpawns =
                UnityEngine.Object.FindFirstObjectByType<MansionSpawnPoints>();
        }

        if (fallRecoverySpawns == null ||
            fallRecoverySpawns.gameObject.scene != scene ||
            fallRecoverySpawns.fallBoundary == null)
        {
            return;
        }

        var rig = VRRigReferences.Instance;

        if (rig == null)
            return;

        Transform rigRoot = rig.transform.root;

        if (rigRoot.position.y >=
            fallRecoverySpawns.fallBoundary.position.y)
        {
            return;
        }

        // Require a spawned, playing controller in this arena.
        var controllers =
            UnityEngine.Object.FindObjectsByType<MansionMatchController>(
                FindObjectsSortMode.None);

        bool playing = false;

        foreach (var match in controllers)
        {
            if (match.IsSpawned &&
                match.gameObject.scene == scene &&
                match.CurrentPhase ==
                    MansionMatchController.MatchPhase.Playing)
            {
                playing = true;
                break;
            }
        }

        if (!playing)
            return;

        Debug.Log(
            $"[Fall Recovery] Player {OwnerClientId} fell below " +
            $"the arena boundary. Processing one death.",
            this);

        // OnHealthChanged already counts the death and moves the player.
        // Do not increment deaths here as well.
        health.Value = 0;
    }

    private void ResetFallingMotion(Transform rigRoot)
    {
        var gravityProviders =
            rigRoot.GetComponentsInChildren<GravityProvider>(true);

        foreach (var provider in gravityProviders)
            provider.ResetFallForce();
    }


}