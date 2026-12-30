using UnityEngine;

namespace QFS
{
    internal readonly struct FaceMouthFrame
    {
        internal readonly Vector3 Origin;
        internal readonly Quaternion Rotation;
        private readonly Quaternion _inverse;

        internal FaceMouthFrame(Vector3 origin, Quaternion rotation)
        {
            Origin = origin;
            Rotation = rotation;
            _inverse = Quaternion.Inverse(rotation);
        }

        internal Vector3 Right => Rotation * Vector3.right;

        internal Vector3 Up => Rotation * Vector3.up;

        internal Vector3 Forward => Rotation * Vector3.forward;

        internal Vector3 Local(Vector3 world) => _inverse * (world - Origin);

        internal Vector3 World(Vector3 local) => Origin + Rotation * local;
    }
}
