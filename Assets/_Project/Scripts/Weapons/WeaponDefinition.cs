using UnityEngine;

[CreateAssetMenu(
    fileName = "WeaponDefinition",
    menuName = "Zombie Mansion/Weapon Definition")]
public class WeaponDefinition : ScriptableObject
{
    public enum FiringMode
    {
        Raycast = 0,
        Projectile = 1
    }
    [Header("Identity")]
    public string weaponId;
    public string displayName;
    public GameObject weaponPrefab;

    [Header("Firing Method")]
    public FiringMode firingMode = FiringMode.Raycast;

    [Tooltip("Projectile prefab used when Firing Mode is Projectile.")]
    public GameObject projectilePrefab;

    [Header("Projectile Flight")]
    [Tooltip("Initial projectile speed in metres per second.")]
    [Min(0.1f)] public float projectileSpeed = 20f;

    [Tooltip("Gravity multiplier. 0 = straight flight; 1 = normal gravity.")]
    [Min(0f)] public float projectileGravityMultiplier = 1f;

    [Tooltip("Maximum flight time before the projectile is removed.")]
    [Min(0.1f)] public float projectileLifetime = 8f;

    [Header("Explosion Damage")]
    [Tooltip("Maximum damage applies inside this radius.")]
    [Min(0f)] public float explosionCoreRadius = 1.5f;

    [Tooltip("Damage decreases to zero at this outer radius.")]
    [Min(0.1f)] public float explosionOuterRadius = 6f;

    [Header("Progression")]
    [Min(1)] public int requiredPlayerLevel = 1;

    [Header("Base Stats")]
    [Min(1)] public int damage = 20;

    [Tooltip("Number of shots per second.")]
    [Min(0.1f)] public float fireRate = 5f;

    [Tooltip("Shots per trigger press. Use 0 for automatic fire while held.")]
    [Min(0)] public int shotsPerTriggerPull = 1;

    [Tooltip("Maximum firing distance in metres.")]
    [Min(1f)] public float range = 50f;

    [Min(1)] public int magazineCapacity = 30;

    [Header("Ammo Rules")]
    [Tooltip("Ammo loaded when this weapon first spawns.")]
    [Min(0)] public int startingAmmo = 0;

    public bool canRefill = true;

    [Tooltip("Remove this weapon after its ammo is exhausted.")]
    public bool despawnWhenEmpty = false;
}