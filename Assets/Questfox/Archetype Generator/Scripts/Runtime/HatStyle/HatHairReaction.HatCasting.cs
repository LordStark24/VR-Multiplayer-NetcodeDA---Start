using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        static HatMap CastFittedHat(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest,
            Vector3 pivot, List<int> parts, int level, float[] head, HatFit.Field fit)
        {
            var allocator = MapAllocator;
            using var raw = new NativeArray<float>(DirectionGrid.New(float.PositiveInfinity), allocator);
            using var atLeast = new NativeArray<float>(Hidden(head), allocator);
            using var directions = new NativeArray<Vector3>(DirectionGrid.Directions, allocator);
            var placement = fit.Allocate(allocator);
            placement.Yield = RoomFor(level).Yield;
            var wornToMade = HatStylePlacement.RigMatrix(resolved.HatStyle, pivot).inverse;
            float[] over = null, under = null, rim = null;
            bool any = false;
            try
            {
                foreach (int part in parts)
                {
                    if (!TryRigGeometry(resolved, catalog, body, headRest, part, null, out var points, out var triangles, level)) continue;
                    using var moved = new NativeArray<Vector3>(points, allocator);
                    using var indices = new NativeArray<int>(triangles, allocator);
                    var placing = new HatPlacedPointsJob { Map = placement, Points = moved.Reinterpret<float3>() };
                    if (HatPrep.OnWorker) HatMapsDirect.Placed(ref placing); else placing.Run();
                    var cast = new HatCastJob
                    {
                        Points = placing.Points, Triangles = indices, Directions = directions.Reinterpret<float3>(),
                        AtLeast = atLeast, Grid = raw, Center = pivot, Width = DirectionGrid.Width, Height = DirectionGrid.Height
                    };
                    if (HatPrep.OnWorker) HatMapsDirect.Cast(ref cast); else cast.Run();

                    var worn = moved.ToArray();
                    if (LabBrim == 1) over = BuildOver(worn, triangles, wornToMade, pivot, over);
                    if (level == 0) under = BuildUnder(worn, triangles, wornToMade, pivot, under);
                    for (int vertex = 0; vertex < worn.Length; vertex++) worn[vertex] = wornToMade.MultiplyPoint3x4(worn[vertex]);
                    rim = AddRim(points, worn, triangles, pivot, head, rim);
                    any = true;
                }
            }
            finally { HatFit.Field.Dispose(ref placement); }

            if (!any) return null;
            var open = raw.ToArray();
            using var hard = new NativeArray<float>(DirectionGrid.Count, allocator);
            var finish = new HatMapFinishJob
            {
                Raw = raw, Hard = hard, Width = DirectionGrid.Width, Height = DirectionGrid.Height, Open = DirectionGrid.Open,
                Edge = FreeEdgeDegrees * Mathf.Deg2Rad, Reach = BridgeDegrees * Mathf.Deg2Rad
            };
            if (HatPrep.OnWorker) HatMapsDirect.Finish(ref finish); else finish.Run();
            return new HatMap { Raw = raw.ToArray(), Hard = hard.ToArray(), Open = open, Over = over, Under = under, Rim = FinishRim(rim) };
        }
    }
}
