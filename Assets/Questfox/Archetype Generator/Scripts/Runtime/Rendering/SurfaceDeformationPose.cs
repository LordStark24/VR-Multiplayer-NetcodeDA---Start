using UnityEngine;

namespace QFS
{
    internal sealed class SurfaceDeformationPose
    {
        internal readonly Vector3[][] Source;
        internal readonly Vector3[] Target;
        internal readonly Vector3[] Baseline;

        internal SurfaceDeformationPose(Vector3[] source, Vector3[] target)
            : this(new[] { source }, target, source)
        {
        }

        internal SurfaceDeformationPose(Vector3[][] source, Vector3[] target, Vector3[] baseline)
        {
            Source = source;
            Target = target;
            Baseline = baseline;
        }
    }
}
