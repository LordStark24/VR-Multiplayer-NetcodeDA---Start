using UnityEngine;

namespace QFS
{
    internal readonly struct FaceCaptureConventions : System.IEquatable<FaceCaptureConventions>
    {
        private readonly Vector3 _eyeSigns;
        private readonly Vector3 _headSigns;

        internal FaceCaptureConventions(Vector3 eyeSigns, Vector3 headSigns)
        {
            _eyeSigns = eyeSigns;
            _headSigns = headSigns;
        }

        internal static FaceCaptureConventions Identity => new FaceCaptureConventions(Vector3.one, Vector3.one);

        internal Vector2 EyeAngles(Vector2 angles) => new Vector2(angles.x * _eyeSigns.y, angles.y * _eyeSigns.x);

        internal Quaternion HeadRotation(Quaternion rotation) => FaceCaptureMath.ConvertHeadAxes(rotation, _headSigns);
        public bool Equals(FaceCaptureConventions other) => _eyeSigns == other._eyeSigns && _headSigns == other._headSigns;
    }
}
