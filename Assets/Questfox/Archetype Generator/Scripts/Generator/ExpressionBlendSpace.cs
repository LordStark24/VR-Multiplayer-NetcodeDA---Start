using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class ExpressionBlendSpace
    {
        public const int WeightCount = 16;

        public static readonly string[] CornerNames =
        {
            "EX_Sad", "EX_Sleepy", "EX_Relaxed", "EX_Anger",
            "EX_Happy", "EX_Fear", "EX_Surprised", "EX_Excited"
        };

        public static readonly (int x, int y, string name)[] Grid = new (int, int, string)[]
        {
            (0, 0, "EX_Sad"), (1, 0, "EX_Sleepy"), (2, 0, "EX_Relaxed"),
            (0, 1, "EX_Anger"), (2, 1, "EX_Happy"),
            (0, 2, "EX_Fear"), (1, 2, "EX_Surprised"), (2, 2, "EX_Excited")
        };

        public static void ComputeWeights(Vector2 point, float mouthOpen, float[] weights)
        {
            for (int i = 0; i < WeightCount; i++)
                weights[i] = 0f;

            float x = Mathf.Clamp(point.x, -1f, 1f);
            float y = Mathf.Clamp(point.y, -1f, 1f);

            float fx = x + 1f;
            float fy = y + 1f;
            int column = Mathf.Clamp(Mathf.FloorToInt(fx), 0, 1);
            int row = Mathf.Clamp(Mathf.FloorToInt(fy), 0, 1);
            float tx = fx - column;
            float ty = fy - row;
            SetCorner(column, row, (1f - tx) * (1f - ty), mouthOpen, weights);
            SetCorner(column + 1, row, tx * (1f - ty), mouthOpen, weights);
            SetCorner(column, row + 1, (1f - tx) * ty, mouthOpen, weights);
            SetCorner(column + 1, row + 1, tx * ty, mouthOpen, weights);
        }

        public static int CornerSlot(int row, int column)
        {
            int cell = row * 3 + column;
            return cell == 4 ? -1 : cell > 4 ? cell - 1 : cell;
        }

        private static void SetCorner(int column, int row, float value, float mouthOpen, float[] weights)
        {
            int slot = CornerSlot(row, column);
            if (slot < 0)
                return;
            float open = Mathf.Clamp01(mouthOpen);
            weights[slot] = value * open;
            weights[slot + 8] = value * (1f - open);
        }

        public static void CloseMouths(float[] weights, float closed)
        {
            float share = Mathf.Clamp01(closed);
            for (int slot = 0; slot < CornerNames.Length; slot++)
            {
                float moved = weights[slot] * share;
                weights[slot] -= moved;
                weights[slot + 8] += moved;
            }
        }

        public static Dictionary<string, float> ComputeWeights(Vector2 point, float mouthOpen)
        {
            var result = new Dictionary<string, float>(WeightCount);
            ComputeWeightsAllocating(point, mouthOpen, result);
            return result;
        }

        public static void ComputeWeightsAllocating(Vector2 point, float mouthOpen, Dictionary<string, float> output)
        {
            output.Clear();
            var weights = new float[WeightCount];
            ComputeWeights(point, mouthOpen, weights);
            for (int i = 0; i < CornerNames.Length; i++)
            {
                output[CornerNames[i]] = weights[i];
                output[CornerNames[i] + "_MClosed"] = weights[i + 8];
            }
        }
    }
}
