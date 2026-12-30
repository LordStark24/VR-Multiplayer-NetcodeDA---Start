using UnityEngine;

namespace QFS
{
    internal static class ExpressionWeights
    {
        public const int WeightCount = 16;

        public static void Compute(in Vector2 point, float mouthOpen, float[] weights)
        {
            ExpressionBlendSpace.ComputeWeights(point, mouthOpen, weights);
        }

        public static Vector2 Wander(float time, in Vector2 center, float range, in Vector2 noiseSeed)
        {
            if (range <= 0f)
                return center;
            float x = Mathf.PerlinNoise(noiseSeed.x, time) * 2f - 1f;
            float y = Mathf.PerlinNoise(noiseSeed.y, time) * 2f - 1f;
            return new Vector2(
                Mathf.Clamp(center.x + x * range, -1f, 1f),
                Mathf.Clamp(center.y + y * range, -1f, 1f));
        }
    }
}
