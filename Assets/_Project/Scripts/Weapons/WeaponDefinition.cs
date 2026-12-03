using UnityEngine;

[CreateAssetMenu(
    fileName = "WeaponDefinition",
    menuName = "Zombie Mansion/Weapon Definition")]
public class WeaponDefinition : ScriptableObject
{
    [Header("Identity")]
    public string weaponId;
    public string displayName;
    public GameObject weaponPrefab;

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