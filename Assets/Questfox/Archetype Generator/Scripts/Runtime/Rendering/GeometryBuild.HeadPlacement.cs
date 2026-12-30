using UnityEngine;

namespace QFS
{
    internal sealed partial class GeometryBuild
    {
        private readonly struct HeadPlacement
        {
            internal readonly Matrix4x4 ToRig, FromRig;
            internal readonly Vector3 Pivot;

            internal HeadPlacement(Matrix4x4 toRig, Vector3 pivot)
            {
                ToRig = toRig;
                FromRig = toRig.inverse;
                Pivot = pivot;
            }
        }
    }
}
