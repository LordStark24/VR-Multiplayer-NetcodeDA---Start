using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class LidTucks
    {
        internal static Frames Run(Vector3[] vertices, Vector3[] closed, Vector3[] smile, Vector3[] smirkRight, Vector3[] smirkLeft, float[] rightSide,
                                   int[] weld, int count, int[] triangles, byte[] skin, byte[] lids, Vector3 forward, float spacing, float reach, float margin, Neighbours neighbours = null, int dirtyFrames = 15)
        {
            int n = vertices.Length, m = triangles.Length;
            neighbours ??= new Neighbours(weld, count, triangles);
            var basis = new LidTuckFrameJob
            {
                Vertices = Floats(vertices), Closed = Floats(closed), Smile = Floats(smile),
                SmirkRight = Floats(smirkRight ?? Array.Empty<Vector3>()), SmirkLeft = Floats(smirkLeft ?? Array.Empty<Vector3>()),
                RightSide = new NativeArray<float>(rightSide, Allocator.TempJob), Weld = new NativeArray<int>(weld, Allocator.TempJob),
                Triangles = new NativeArray<int>(triangles, Allocator.TempJob), Skin = new NativeArray<byte>(skin, Allocator.TempJob),
                Lids = new NativeArray<byte>(lids, Allocator.TempJob), Forward = forward, Spacing = spacing, Reach = reach, Margin = margin, Count = count,
                Start = new NativeArray<int>(neighbours.Start, Allocator.TempJob), Other = new NativeArray<int>(neighbours.Other, Allocator.TempJob),
            };
            var jobs = new LidTuckFrameJob[4];
            JobHandle fence = default;
            try
            {
                for (int f = 0; f < jobs.Length; f++)
                {
                    if ((dirtyFrames & (1 << f)) == 0) continue;
                    ref var job = ref jobs[f]; job = basis;
                    job.Frame = f;
                    job.P = new NativeArray<float3>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                    job.D = new NativeArray<float3>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                    job.Push = new NativeArray<float>(count, Allocator.TempJob);
                    job.Moves = new NativeArray<byte>(count, Allocator.TempJob);
                    job.Candidate = new NativeArray<byte>(n, Allocator.TempJob);
                    job.InShut = new NativeArray<byte>(n, Allocator.TempJob);
                    job.Shut = new NativeArray<int>(m + 1, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                    fence = JobHandle.CombineDependencies(fence, job.Schedule());
                }
                fence.Complete();
                var frames = new Frames { P = new Vector3[4][], D = new Vector3[4][], Shut = new int[4][], Candidate = new bool[4][], InShut = new bool[4][], Moves = new bool[4][] };
                for (int f = 0; f < 4; f++)
                {
                    if ((dirtyFrames & (1 << f)) == 0) continue;
                    var job = jobs[f];
                    frames.P[f] = job.P.Reinterpret<Vector3>().ToArray();
                    frames.Shut[f] = job.Shut.AsReadOnlySpan().Slice(0, job.Shut[m]).ToArray();
                    frames.D[f] = job.D.Reinterpret<Vector3>().ToArray();
                    frames.Candidate[f] = job.Candidate.Reinterpret<bool>().ToArray();
                    frames.InShut[f] = job.InShut.Reinterpret<bool>().ToArray();
                    frames.Moves[f] = job.Moves.Reinterpret<bool>().ToArray();
                }
                return frames;
            }
            finally
            {
                fence.Complete();
                foreach (var job in jobs)
                {
                    if (job.P.IsCreated) job.P.Dispose();
                    if (job.D.IsCreated) job.D.Dispose();
                    if (job.Push.IsCreated) job.Push.Dispose();
                    if (job.Moves.IsCreated) job.Moves.Dispose();
                    if (job.Candidate.IsCreated) job.Candidate.Dispose();
                    if (job.InShut.IsCreated) job.InShut.Dispose();
                    if (job.Shut.IsCreated) job.Shut.Dispose();
                }
                basis.Vertices.Dispose(); basis.Closed.Dispose(); basis.Smile.Dispose(); basis.SmirkRight.Dispose(); basis.SmirkLeft.Dispose();
                basis.RightSide.Dispose(); basis.Weld.Dispose(); basis.Triangles.Dispose(); basis.Skin.Dispose(); basis.Lids.Dispose();
                basis.Start.Dispose(); basis.Other.Dispose();
            }
        }

        internal static float[] Probe(Vector3[] p, int[] shut, List<Vector3> queries, Vector3 forward, float spacing, float reach, float margin)
        {
            var job = new LidTuckProbeJob
            {
                P = Floats(p), Shut = new NativeArray<int>(shut, Allocator.TempJob), Queries = Floats(queries.ToArray()),
                Forward = forward, Spacing = spacing, Reach = reach, Margin = margin, Results = new NativeArray<float>(queries.Count, Allocator.TempJob),
            };
            try { job.Run(); return job.Results.ToArray(); }
            finally { job.P.Dispose(); job.Shut.Dispose(); job.Queries.Dispose(); job.Results.Dispose(); }
        }

        static NativeArray<float3> Floats(Vector3[] values) => new NativeArray<Vector3>(values, Allocator.TempJob).Reinterpret<float3>();
    }
}
