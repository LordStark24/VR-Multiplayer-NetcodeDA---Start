using UnityEngine;

namespace QFS
{
    internal readonly struct FaceMouthView
    {
        internal readonly float Yaw;
        internal readonly float Pitch;

        internal FaceMouthView(float yaw, float pitch)
        {
            Yaw = yaw;
            Pitch = pitch;
        }

        internal Quaternion Rotation(Vector3 up, Vector3 right) => Quaternion.AngleAxis(Yaw, up) * Quaternion.AngleAxis(Pitch, right);
    }
}
