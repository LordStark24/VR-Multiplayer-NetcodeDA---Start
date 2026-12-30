using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal class ClothColliderSetup : MonoBehaviour
    {
        public enum ColliderKind { Sphere, Capsule, Plane }
        public enum CapsuleAxis { X, Y, Z }

        public ColliderKind Kind = ColliderKind.Capsule;
        public Vector3 Center;
        public Vector3 Size;
        public CapsuleAxis Direction = CapsuleAxis.X;
        public bool ReverseDirection;
        public bool RadiusSeparation;
        public bool AlignedOnCenter = true;
    }
}
