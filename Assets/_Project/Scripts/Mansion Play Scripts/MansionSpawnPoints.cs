using UnityEngine;

public class MansionSpawnPoints : MonoBehaviour
{

    [Header("Fall Recovery")]
    [Tooltip("Players below this marker's world Y position lose a life.")]
    public Transform fallBoundary;

    public BoxCollider respawnBounds;
    public Transform safeRespawnPoint;
    public LayerMask respawnGeometryLayers;
    public Transform[] spawnPoints;
}