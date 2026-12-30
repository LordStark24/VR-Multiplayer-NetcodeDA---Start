using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatSkinTuck
    {
        static float[] FootOf(float[] made, float[] covered, out float[] height)
        {
            var foot = new float[DirectionGrid.Width];
            height = new float[DirectionGrid.Width];
            for (int u = 0; u < DirectionGrid.Width; u++)
            {
                foot[u] = float.PositiveInfinity;
                height[u] = float.NegativeInfinity;
                for (int v = 0; v < DirectionGrid.Height; v++)
                {
                    int cell = v * DirectionGrid.Width + u;
                    if (covered[cell] < 1f) continue;
                    float elevation = ((v + .5f) / DirectionGrid.Height - .5f) * Mathf.PI;
                    foot[u] = made[cell] * Mathf.Cos(elevation);
                    height[u] = made[cell] * Mathf.Sin(elevation);
                    break;
                }
            }
            return foot;
        }

        internal static float FootAt(float[] foot, Vector3 pivot, Vector3 point)
        {
            var columns = FootColumns(new float2(point.x - pivot.x, point.z - pivot.z));
            return math.max(foot[columns.x], foot[columns.y]);
        }

        internal static int2 FootColumns(float2 fromPivot)
        {
            const int width = DirectionGrid.Width;
            float column = (math.atan2(fromPivot.x, fromPivot.y) / (2f * math.PI) + .5f) * width - .5f;
            int left = ((int)math.floor(column) + width) % width;
            return new int2(left, (left + 1) % width);
        }
    }
}
