using UnityEngine;

// Run before VRIK's normal LateUpdate.
[DefaultExecutionOrder(-100)]
public class TTAvatarRootFollow : MonoBehaviour
{
    [SerializeField] private Transform trackedHead;

    private void LateUpdate()
    {
        if (trackedHead == null)
            return;

        Vector3 position = transform.position;
        position.x = trackedHead.position.x;
        position.z = trackedHead.position.z;

        transform.position = position;
    }
}