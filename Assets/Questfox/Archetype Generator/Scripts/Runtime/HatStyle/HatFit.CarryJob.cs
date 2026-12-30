using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal static partial class HatFit
    {
        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct CarryJob : IJob
        {
            public HatFitMap Map;
            [ReadOnly] public NativeArray<float3> Attach;
            [ReadOnly] public NativeArray<float> Weight;
            public NativeArray<float3x3> Turn;
            public NativeArray<float4> Shift;

            public void Execute()
            {
                int count = Attach.Length;
                var from = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var to = new NativeArray<float3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                float3 fromMiddle = 0f, toMiddle = 0f;
                float total = 0f;
                for (int i = 0; i < count; i++)
                {
                    float3 made = Attach[i] - Map.Pivot;
                    from[i] = Map.RigidFromPivot(made);
                    to[i] = Map.SlidFromPivot(made);
                    fromMiddle += from[i] * Weight[i]; toMiddle += to[i] * Weight[i];
                    total += Weight[i];
                }
                Shift[0] = default;
                if (total <= 0f) return;
                fromMiddle /= total; toMiddle /= total;
                var rotation = quaternion.identity;
                for (int step = 0; step < 6; step++)
                {
                    double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0, tx = 0, ty = 0, tz = 0;
                    for (int i = 0; i < count; i++)
                    {
                        float3 b = math.mul(rotation, from[i] - fromMiddle), c = to[i] - toMiddle;
                        double w = Weight[i];
                        xx += w * (b.y * b.y + b.z * b.z); yy += w * (b.x * b.x + b.z * b.z); zz += w * (b.x * b.x + b.y * b.y);
                        xy -= w * b.x * b.y; xz -= w * b.x * b.z; yz -= w * b.y * b.z;
                        float3 torque = math.cross(b, c);
                        tx += w * torque.x; ty += w * torque.y; tz += w * torque.z;
                    }
                    double hold = 1e-4 * (xx + yy + zz) + 1e-12;
                    xx += hold; yy += hold; zz += hold;
                    double det = xx * (yy * zz - yz * yz) - xy * (xy * zz - yz * xz) + xz * (xy * yz - yy * xz);
                    if (math.abs(det) < 1e-30) break;
                    double wx = (tx * (yy * zz - yz * yz) - xy * (ty * zz - yz * tz) + xz * (ty * yz - yy * tz)) / det;
                    double wy = (xx * (ty * zz - yz * tz) - tx * (xy * zz - yz * xz) + xz * (xy * tz - ty * xz)) / det;
                    double wz = (xx * (yy * tz - ty * yz) - xy * (xy * tz - ty * xz) + tx * (xy * yz - yy * xz)) / det;
                    var turnBy = new float3((float)wx, (float)wy, (float)wz);
                    float angle = math.length(turnBy);
                    if (angle < 1e-7f) break;
                    rotation = math.normalize(math.mul(quaternion.AxisAngle(turnBy / angle, angle), rotation));
                }
                Turn[0] = new float3x3(rotation);
                Shift[0] = new float4(toMiddle - math.mul(rotation, fromMiddle), 1f);
            }
        }
    }
}
