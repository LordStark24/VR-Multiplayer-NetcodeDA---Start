using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatNativeKernels
    {
        internal static float[] Under(Vector3[] points, int[] triangles, Matrix4x4 toMade, Vector3 pivot, float[] previous)
        {
            var start = Filled(HatOverhead.Cells * HatOverhead.Cells, previous);
            using var p = new NativeArray<Vector3>(points, Scratch);
            using var indices = new NativeArray<int>(triangles, Scratch);
            using var output = new NativeArray<float>(start, Scratch);
            var job = new UnderJob { Points = p, Indices = indices, Output = output, ToMade = toMade, Pivot = pivot,
                Flat = Mathf.Cos(HatHairReaction.BowlDegrees * Mathf.Deg2Rad) };
            if (HatPrep.OnWorker) Direct.Under(ref job); else job.Run();
            return output.ToArray();
        }

        internal static float[] Rim(Vector3[] asMade, Vector3[] made, int[] triangles, Vector3 pivot, float[] head, float[] previous)
        {
            var localPoints = new Vector3[made.Length];
            var weldOf = new int[made.Length];
            var onHeadPoints = new byte[made.Length];
            var welds = new Dictionary<Vector3Int, int>(made.Length);
            var axis = Quaternion.Inverse(HatHairReaction.RimAxis);
            for (int i = 0; i < made.Length; i++)
            {
                localPoints[i] = axis * (made[i] - pivot);
                var key = Vector3Int.RoundToInt(made[i] * 20000f);
                if (!welds.TryGetValue(key, out weldOf[i])) welds.Add(key, weldOf[i] = welds.Count);
                var d = asMade[i] - pivot; float radius = d.magnitude;
                if (radius < 1e-6f) continue;
                float over = radius - HatFit.Read(head, d / radius);
                onHeadPoints[i] = (byte)(over < HatFit.BandNear && over > -HatFit.BandSunk ? 1 : 0);
            }
            using var local = new NativeArray<Vector3>(localPoints, Scratch);
            using var weld = new NativeArray<int>(weldOf, Scratch);
            using var onHead = new NativeArray<byte>(onHeadPoints, Scratch);
            using var indices = new NativeArray<int>(triangles, Scratch);
            using var output = new NativeArray<float>(Filled(HatRim.Slices, previous), Scratch);
            float bowl = HatHairReaction.LabBowlDegrees > 0f ? HatHairReaction.LabBowlDegrees : HatHairReaction.BowlDegrees;
            var job = new RimJob { Points = local, Weld = weld, Welds = welds.Count, OnHead = onHead, Indices = indices, Output = output,
                Connect = HatHairReaction.LabBowl == 0 && bowl < 90f, Flat = Mathf.Cos(bowl * Mathf.Deg2Rad) };
            if (HatPrep.OnWorker) Direct.Rim(ref job); else job.Run();
            return output.ToArray();
        }

        internal static void Cast(Vector3[] points, int[] triangles, Vector3 center, float[] grid)
        {
            using var p = new NativeArray<Vector3>(points, Scratch);
            using var indices = new NativeArray<int>(triangles, Scratch);
            using var directions = new NativeArray<Vector3>(DirectionGrid.Directions, Scratch);
            using var output = new NativeArray<float>(grid, Scratch);
            using var anywhere = new NativeArray<float>(grid.Length, Scratch);
            var job = HatHairReaction.Raster(p.Reinterpret<float3>(), indices, directions.Reinterpret<float3>(), anywhere, output, center);
            if (HatPrep.OnWorker) HatMapsDirect.Raster(ref job); else job.Run();
            output.CopyTo(grid);
        }

        internal static float[] Tuck(float[] hits)
        {
            var across = new float[DirectionGrid.Height];
            for (int y = 0; y < across.Length; y++)
                across[y] = 2f * Mathf.PI / DirectionGrid.Width * Mathf.Cos(((y + 0.5f) / DirectionGrid.Height - 0.5f) * Mathf.PI);
            var limits = new float[hits.Length];
            for (int i = 0; i < hits.Length; i++) limits[i] = float.IsInfinity(hits[i]) ? DirectionGrid.Open : hits[i] - HatSkinTuck.Margin;
            using var grid = new NativeArray<float>(limits, Scratch);
            using var scratch = new NativeArray<float>(hits.Length, Scratch);
            using var rows = new NativeArray<float>(across, Scratch);
            const float cellAngle = Mathf.PI / DirectionGrid.Height;
            var job = new TuckJob { Grid = grid, Scratch = scratch, Across = rows, CellAngle = cellAngle, CellAngleSquared = cellAngle * cellAngle };
            if (HatPrep.OnWorker) HatMapsDirect.Tuck(ref job); else job.Run();
            return grid.ToArray();
        }

        static Allocator Scratch => HatPrep.OnWorker ? Allocator.Temp : Allocator.TempJob;

        // A hat map job (HatPrep) may not run a job of its own: there the same compiled code is called directly.
        [BurstCompile]
        internal static class Direct
        {
            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Under(ref UnderJob job, int dry = 0) { if (dry == 0) job.Execute(); }
            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Rim(ref RimJob job, int dry = 0) { if (dry == 0) job.Execute(); }
            [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
            public static void Finish(ref HatFinishSparseJob job, int dry = 0) { if (dry == 0) job.Execute(); }

            // See HatPrep.FirstCalls.
            internal static void FirstCalls()
            {
                var under = default(UnderJob); Under(ref under, 1);
                var rim = default(RimJob); Rim(ref rim, 1);
                var finish = default(HatFinishSparseJob); Finish(ref finish, 1);
            }
        }

        static float[] Filled(int count, float[] previous)
        {
            if (previous != null) return (float[])previous.Clone();
            var values = new float[count];
            for (int i = 0; i < count; i++) values[i] = float.PositiveInfinity;
            return values;
        }

        static Vector3 Cross(Vector3 l, Vector3 r) => new Vector3((float)((double)l.y * r.z - (double)l.z * r.y),
            (float)((double)l.z * r.x - (double)l.x * r.z), (float)((double)l.x * r.y - (double)l.y * r.x));

        static float Length(Vector3 v) => (float)Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);

        static Vector3 Place(Matrix4x4 m, Vector3 p) => new Vector3(
            (float)((double)m.m00 * p.x + (double)m.m01 * p.y + (double)m.m02 * p.z + m.m03),
            (float)((double)m.m10 * p.x + (double)m.m11 * p.y + (double)m.m12 * p.z + m.m13),
            (float)((double)m.m20 * p.x + (double)m.m21 * p.y + (double)m.m22 * p.z + m.m23));
    }
}
