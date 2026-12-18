using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(XRGrabInteractable))]
public class BazookaWeapon : NetworkBehaviour
{
    [Header("Weapon")]
    [SerializeField] private WeaponDefinition definition;
    [SerializeField] private Transform firePoint;
    [SerializeField] private TMP_Text ammoDisplay;

    [Header("Shot Effects")]
    [SerializeField] private GameObject muzzleFlashRoot;

    [Header("Shot Audio")]
    [SerializeField] private AudioSource shotAudioSource;
    [SerializeField] private AudioClip shotClip;
    [SerializeField, Range(0f, 1f)] private float shotVolume = 0.5f;
    [SerializeField] private AudioClip emptyClip;

    [Header("Empty Weapon Removal")]
    [SerializeField, Min(0.1f)] private float emptyDespawnDelay = 0.35f;

    private NetworkVariable<int> currentAmmo = new(
        0, NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private NetworkVariable<bool> initialized = new(
        false, NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private NetworkVariable<double> emptyDespawnAt = new(
        -1d, NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private XRGrabInteractable grab;
    private MansionMatchController matchController;
    private bool triggerHeld;
    private int burstShotsRemaining;
    private float nextShotTime;

    public int CurrentAmmo => currentAmmo.Value;
    public int MagazineCapacity => definition != null
        ? Mathf.Max(1, definition.magazineCapacity) : 0;

    private void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
    }

    public override void OnNetworkSpawn()
    {
        currentAmmo.OnValueChanged += OnAmmoChanged;

        if (IsOwner && !initialized.Value && definition != null)
        {
            currentAmmo.Value = Mathf.Clamp(
                definition.startingAmmo, 0, MagazineCapacity);
            initialized.Value = true;
        }

        RefreshAmmoDisplay();

        if (definition == null || firePoint == null)
            Debug.LogError("[Bazooka] Assign Definition and FirePoint.", this);
    }

    public override void OnNetworkDespawn()
    {
        currentAmmo.OnValueChanged -= OnAmmoChanged;
        StopFiring();
        ReleaseLocalGrab();
    }

    public override void OnLostOwnership()
    {
        StopFiring();
    }

    private void OnDisable()
    {
        StopFiring();
    }

    public void BeginFiring()
    {
        if (!IsSpawned || !IsOwner || !initialized.Value ||
            definition == null || grab == null ||
            !grab.isSelected || triggerHeld)
            return;

        triggerHeld = true;

        if (burstShotsRemaining > 0 || !CanShootInMatch())
            return;

        if (CurrentAmmo <= 0)
        {
            PlayEmptySoundRpc();
            return;
        }

        if (definition.shotsPerTriggerPull > 0)
            burstShotsRemaining = Mathf.Min(
                definition.shotsPerTriggerPull, CurrentAmmo);
    }

    // Releasing the trigger stops automatic fire but allows a burst to finish.
    public void EndFiringInput()
    {
        triggerHeld = false;
    }

    // Drop, death, disable, and ownership loss cancel the whole burst.
    public void StopFiring()
    {
        triggerHeld = false;
        burstShotsRemaining = 0;
    }

    private void Update()
    {
        if (!IsSpawned || !IsOwner || !initialized.Value ||
            definition == null || firePoint == null)
            return;

        if (grab == null || !grab.isSelected || !CanShootInMatch())
        {
            StopFiring();
            return;
        }

        bool requested = definition.shotsPerTriggerPull == 0
            ? triggerHeld : burstShotsRemaining > 0;

        if (!requested || CurrentAmmo <= 0 || Time.time < nextShotTime)
            return;

        if (!TryLaunchProjectile())
        {
            StopFiring();
            return;
        }

        nextShotTime = Time.time +
            1f / Mathf.Max(0.1f, definition.fireRate);
        currentAmmo.Value--;

        if (burstShotsRemaining > 0)
            burstShotsRemaining--;

        PlayShotEffectsRpc();

        if (CurrentAmmo <= 0)
        {
            StopFiring();

            if (definition.despawnWhenEmpty)
            {
                float delay = emptyDespawnDelay;
                if (shotAudioSource != null && shotClip != null)
                {
                    float pitch = Mathf.Max(
                        0.01f, Mathf.Abs(shotAudioSource.pitch));
                    delay = Mathf.Max(delay, shotClip.length / pitch);
                }

                emptyDespawnAt.Value =
                    NetworkManager.ServerTime.Time + delay;
            }
        }
    }

    private bool TryLaunchProjectile()
    {
        GameObject prefab = definition.projectilePrefab;

        if (definition.firingMode != WeaponDefinition.FiringMode.Projectile ||
            prefab == null ||
            prefab.GetComponent<NetworkObject>() == null ||
            prefab.GetComponent<BazookaProjectile>() == null)
        {
            Debug.LogError(
                "[Bazooka] Use Projectile firing mode and a projectile " +
                "prefab with NetworkObject and BazookaProjectile.", this);
            return false;
        }

        // This is a separate world object, not a child of the launcher.
        Quaternion launchRotation = Quaternion.LookRotation(
            firePoint.TransformVector(Vector3.forward),
            firePoint.TransformVector(Vector3.up));

        GameObject instance = Instantiate(
            prefab, firePoint.position, launchRotation);
        NetworkObject rocket = instance.GetComponent<NetworkObject>();

        // Match the project's distributed-authority spawn approach.
        rocket.DontDestroyWithOwner = false;
        rocket.Spawn();

        if (!rocket.IsSpawned || !rocket.IsOwner)
        {
            Debug.LogError(
                "[Bazooka] Projectile did not spawn with local ownership. " +
                "Check its network prefab registration and ownership settings.", this);

            if (!rocket.IsSpawned)
                Destroy(instance);

            return false;
        }

        instance.GetComponent<BazookaProjectile>().Launch(
            definition, NetworkObject);
        return true;
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !IsOwner || definition == null ||
            !definition.despawnWhenEmpty || CurrentAmmo > 0 ||
            emptyDespawnAt.Value < 0d)
            return;

        if (NetworkManager.ServerTime.Time >= emptyDespawnAt.Value)
            NetworkObject.Despawn();
    }

    private bool CanShootInMatch()
    {
        if (matchController == null)
            matchController = Object.FindFirstObjectByType<MansionMatchController>();

        if (matchController == null || !matchController.IsSpawned ||
            matchController.CurrentPhase != MansionMatchController.MatchPhase.Playing)
            return false;

        var player = NetworkManager.LocalClient?.PlayerObject;
        var playerHealth = player != null
            ? player.GetComponent<NetworkPlayerHealth>() : null;
        return playerHealth != null && playerHealth.IsAlive;
    }

    private void OnAmmoChanged(int previous, int current)
    {
        RefreshAmmoDisplay();
    }

    private void RefreshAmmoDisplay()
    {
        if (ammoDisplay != null)
            ammoDisplay.text = CurrentAmmo.ToString();
    }

    private void ReleaseLocalGrab()
    {
        if (grab == null || grab.interactionManager == null)
            return;

        var interactors = new List<IXRSelectInteractor>(grab.interactorsSelecting);
        foreach (var interactor in interactors)
            grab.interactionManager.SelectExit(interactor, grab);
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]
    private void PlayEmptySoundRpc()
    {
        if (shotAudioSource != null && emptyClip != null)
            shotAudioSource.PlayOneShot(emptyClip, shotVolume);
    }

    [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Owner)]
    private void PlayShotEffectsRpc()
    {
        if (shotAudioSource != null && shotClip != null)
            shotAudioSource.PlayOneShot(shotClip, shotVolume);

        if (muzzleFlashRoot == null)
            return;

        foreach (var particles in muzzleFlashRoot.GetComponentsInChildren<ParticleSystem>())
        {
            if (!particles.gameObject.activeInHierarchy)
                continue;

            particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Play(false);
        }
    }
}
