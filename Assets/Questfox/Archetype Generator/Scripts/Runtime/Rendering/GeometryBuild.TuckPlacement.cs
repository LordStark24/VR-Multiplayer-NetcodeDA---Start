using UnityEngine;

namespace QFS
{
    internal sealed partial class GeometryBuild
    {
        private readonly struct TuckPlacement
        {
            private readonly Matrix4x4 _sourceToRig;
            private readonly Vector3 _pivot;
            private readonly float[] _made, _scalp;

            internal TuckPlacement(Matrix4x4 sourceToRig, Vector3 pivot, float[] made, float[] scalp)
            {
                _sourceToRig = sourceToRig;
                _pivot = pivot;
                _made = made;
                _scalp = scalp;
            }

            internal bool Matches(TuckPlacement other) => _sourceToRig.Equals(other._sourceToRig) && _pivot == other._pivot
                && ReferenceEquals(_made, other._made) && ReferenceEquals(_scalp, other._scalp);
        }
    }
}
