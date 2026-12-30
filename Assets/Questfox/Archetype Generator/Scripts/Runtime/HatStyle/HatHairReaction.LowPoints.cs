using Unity.Burst;
using Unity.Collections;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        [BurstCompile]
        struct LowPoints
        {
            internal Matrix4x4 ToRig, Frame;
            internal Vector3 Pivot;
            internal float Scale;
            internal NativeArray<float> Free, Open;
            internal NativeArray<Vector3> Points, Shifts;
            internal NativeArray<Quaternion> Turns;
            internal NativeArray<int> Groups;
            internal NativeArray<byte> Low;
            internal int Under;

            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Apply(ref LowPoints q, int dry = 0)
            {
                if (dry != 0) return;
                const float open = DirectionGrid.Open * .5f;
                for (int i = 0; i < q.Points.Length; i++)
                {
                    int g = q.Groups[i];
                    if (q.Free[i] <= 0f || (uint)g >= q.Low.Length || q.Low[g] == 0) continue;
                    var p = q.ToRig.MultiplyPoint3x4(q.Points[i]);
                    var local = q.Frame.MultiplyPoint3x4(q.Pivot + q.Turns[g] * (p - q.Pivot) + q.Shifts[g]) - q.Pivot;
                    float r = local.magnitude;
                    if (r < 1e-4f) continue;
                    float hit = DirectionLookup.ReadCovered(q.Open, DirectionLookup.Find(local / r, DirectionGrid.Width, DirectionGrid.Height), open);
                    if (hit < open && (r - hit) * q.Scale < -ClothSlack) { q.Free[i] = 0f; q.Under++; }
                }
            }
        }
    }
}
