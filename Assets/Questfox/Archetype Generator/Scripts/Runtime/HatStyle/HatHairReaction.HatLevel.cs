using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        internal sealed class HatLevel : IDisposable
        {
            public int Index;
            public NativeArray<float3> Made, Worn;
            public NativeArray<Vector3> Local, Flat;
            public NativeArray<int> Triangles, RimFaces, FaceEdges;
            public NativeArray<int2> Edges;
            public NativeArray<float> Raw, Open, Hard, Rim, Under;
            public bool Any => Triangles.Length > 0;

            public static HatLevel Make(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, int index, float[] head, Allocator allocator)
            {
                var points = new List<Vector3>(); var triangles = new List<int>();
                var surface = SurfaceFor(resolved, catalog, body, headRest, pivot, parts, index);
                for (int part = 0; part < surface.Points.Count; part++)
                {
                    int first = points.Count;
                    points.AddRange(surface.Points[part]);
                    foreach (int t in surface.Triangles[part]) triangles.Add(first + t);
                }
                int count = points.Count;
                var made = new float3[count];
                for (int v = 0; v < count; v++) made[v] = points[v];
                var weld = new int[count];
                var onHead = new byte[count];
                var welds = new Dictionary<Vector3Int, int>(count);
                for (int v = 0; v < count; v++)
                {
                    var weldKey = Vector3Int.RoundToInt(points[v] * 20000f);
                    if (!welds.TryGetValue(weldKey, out weld[v])) welds.Add(weldKey, weld[v] = welds.Count);
                    var fromPivot = points[v] - pivot; float radius = fromPivot.magnitude;
                    if (radius < 1e-6f) continue;
                    float over = radius - HatFit.Read(head, fromPivot / radius);
                    onHead[v] = (byte)(over < HatFit.BandNear && over > -HatFit.BandSunk ? 1 : 0);
                }
                var edgeIds = new Dictionary<long, int>(triangles.Count);
                var edges = new List<int2>(triangles.Count);
                var faceEdges = new int[triangles.Count];
                for (int t = 0; t + 2 < triangles.Count; t += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = triangles[t + k], b = triangles[t + (k + 1) % 3], low = Math.Min(a, b), high = Math.Max(a, b);
                        long edgeKey = ((long)low << 32) | (uint)high;
                        if (!edgeIds.TryGetValue(edgeKey, out int id)) { id = edges.Count; edgeIds.Add(edgeKey, id); edges.Add(new int2(low, high)); }
                        faceEdges[t + k] = id;
                    }
                var axis = Quaternion.Inverse(RimAxis);
                var local = new Vector3[count];
                for (int v = 0; v < count; v++) local[v] = axis * (points[v] - pivot);
                var level = new HatLevel
                {
                    Index = index,
                    Made = new NativeArray<float3>(made, allocator), Worn = new NativeArray<float3>(count, allocator), Local = new NativeArray<Vector3>(count, allocator),
                    Triangles = new NativeArray<int>(triangles.ToArray(), allocator), RimFaces = new NativeArray<int>(RimFacesOf(local, weld, welds.Count, onHead, triangles), allocator),
                    Edges = new NativeArray<int2>(edges.ToArray(), allocator), FaceEdges = new NativeArray<int>(faceEdges, allocator),
                    Raw = new NativeArray<float>(DirectionGrid.Count, allocator), Open = new NativeArray<float>(DirectionGrid.Count, allocator),
                    Hard = new NativeArray<float>(DirectionGrid.Count, allocator), Rim = new NativeArray<float>(HatRim.Slices, allocator)
                };
                if (index != 0) return level;
                level.Under = new NativeArray<float>(HatOverhead.Cells * HatOverhead.Cells, allocator);
                level.Flat = new NativeArray<Vector3>(count, allocator);
                return level;
            }

            static int[] RimFacesOf(Vector3[] local, int[] weld, int welds, byte[] onHead, List<int> triangles)
            {
                float bowl = LabBowlDegrees > 0f ? LabBowlDegrees : BowlDegrees;
                bool connect = LabBowl == 0 && bowl < 90f;
                float flat = Mathf.Cos(bowl * Mathf.Deg2Rad);
                int faces = triangles.Count / 3;
                var parent = new int[faces];
                var seed = new bool[faces];
                var eligible = new bool[faces];
                var owners = new int[Math.Max(1, welds)];
                for (int w = 0; w < owners.Length; w++) owners[w] = -1;
                Func<int, int> root = v => { while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; } return v; };
                for (int f = 0; f < faces; f++)
                {
                    parent[f] = f;
                    int a = triangles[f * 3], b = triangles[f * 3 + 1], c = triangles[f * 3 + 2];
                    seed[f] = onHead[a] != 0 && onHead[b] != 0 && onHead[c] != 0;
                    bool steep = false;
                    if (connect && !seed[f])
                    {
                        var normal = Vector3.Cross(local[b] - local[a], local[c] - local[a]);
                        float length = normal.magnitude;
                        steep = length > 1e-12f && Mathf.Abs(normal.y) / length < flat;
                    }
                    eligible[f] = seed[f] || steep;
                    if (!eligible[f] || !connect) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int key = weld[triangles[f * 3 + k]], owner = owners[key];
                        if (owner >= 0) parent[root(f)] = root(owner);
                        else owners[key] = f;
                    }
                }
                var seeded = new bool[faces];
                for (int f = 0; f < faces; f++) if (seed[f]) seeded[root(f)] = true;
                var kept = new List<int>();
                for (int f = 0; f < faces; f++) if (eligible[f] && seeded[root(f)]) kept.Add(f);
                return kept.ToArray();
            }

            // The main thread schedules these jobs side by side. A hat map job (HatPrep) may not schedule jobs: there the
            // same jobs are called directly, one after the other, and the handle returned is empty.
            public JobHandle Place(HatFitMap fit)
            {
                fit.Yield = RoomFor(Index).Yield;
                var copy = new CopyPointsJob { From = Made, To = Worn };
                var place = new HatPlacedPointsJob { Map = fit, Points = Worn };
                if (!HatPrep.OnWorker) return place.Schedule(copy.Schedule());
                LevelDirect.Copy(ref copy); HatMapsDirect.Placed(ref place);
                return default;
            }

            public JobHandle Schedule(JobHandle placed, Vector3 pivot, Matrix4x4 wornToMade, NativeArray<float> atLeast, NativeArray<float3> directions, HatFinishStencil stencil)
            {
                bool low = Under.IsCreated;
                var fill = new FillJob { Values = Raw, Value = float.PositiveInfinity };
                var cast = Raster(Worn, Triangles, directions, atLeast, Raw, pivot, Edges, FaceEdges);
                var open = new HatGridCopyJob { From = Raw, To = Open };
                var sparse = stencil != null ? stencil.Job(Raw, Hard, DirectionGrid.Open) : default;
                var full = new HatMapFinishJob
                {
                    Raw = Raw, Hard = Hard, Width = DirectionGrid.Width, Height = DirectionGrid.Height, Open = DirectionGrid.Open,
                    Edge = FreeEdgeDegrees * Mathf.Deg2Rad, Reach = BridgeDegrees * Mathf.Deg2Rad
                };
                var local = new LocalPointsJob { Worn = Worn, Local = Local, WornToMade = wornToMade, Pivot = pivot, ToAxis = Quaternion.Inverse(RimAxis) };
                var fillRim = new FillJob { Values = Rim, Value = float.PositiveInfinity };
                var wedge = new RimWedgeJob { Points = Local, Faces = RimFaces, Indices = Triangles, Output = Rim };
                var flat = low ? new CopyPointsJob { From = Worn, To = Flat.Reinterpret<float3>() } : default;
                var fillUnder = low ? new FillJob { Values = Under, Value = float.PositiveInfinity } : default;
                var under = low ? new HatNativeKernels.UnderJob { Points = Flat, Indices = Triangles, Output = Under, ToMade = wornToMade, Pivot = pivot, Flat = Mathf.Cos(BowlDegrees * Mathf.Deg2Rad) } : default;
                if (HatPrep.OnWorker)
                {
                    LevelDirect.Fill(ref fill); HatMapsDirect.Raster(ref cast); LevelDirect.GridCopy(ref open);
                    if (stencil != null) HatNativeKernels.Direct.Finish(ref sparse); else HatMapsDirect.Finish(ref full);
                    LevelDirect.Local(ref local); LevelDirect.Fill(ref fillRim); LevelDirect.RimWedge(ref wedge);
                    if (low) { LevelDirect.Copy(ref flat); LevelDirect.Fill(ref fillUnder); HatNativeKernels.Direct.Under(ref under); }
                    return default;
                }
                var finish = open.Schedule(cast.Schedule(JobHandle.CombineDependencies(placed, fill.Schedule())));
                finish = stencil != null ? sparse.Schedule(finish) : full.Schedule(finish);
                var rim = wedge.Schedule(JobHandle.CombineDependencies(local.Schedule(placed), fillRim.Schedule()));
                var done = JobHandle.CombineDependencies(finish, rim);
                if (!low) return done;
                return JobHandle.CombineDependencies(done, under.Schedule(JobHandle.CombineDependencies(flat.Schedule(placed), fillUnder.Schedule())));
            }

            public HatMap Map(float[] raw, float[] open, float[] hard, float[] under)
            {
                if (!Any) return null;
                Raw.CopyTo(raw); Open.CopyTo(open); Hard.CopyTo(hard);
                if (under != null) Under.CopyTo(under);
                return new HatMap { Raw = raw, Open = open, Hard = hard, Under = under, Rim = FinishRim(Rim.ToArray()) };
            }

            public void Dispose()
            {
                Made.Dispose(); Worn.Dispose();
                Local.Dispose(); Triangles.Dispose(); RimFaces.Dispose(); Edges.Dispose(); FaceEdges.Dispose();
                Raw.Dispose(); Open.Dispose(); Hard.Dispose(); Rim.Dispose();
                if (Under.IsCreated) Under.Dispose();
                if (Flat.IsCreated) Flat.Dispose();
            }
        }
    }
}
