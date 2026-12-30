using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal sealed class HatScalpContact : IDisposable
    {
        readonly NativeArray<float3> rest;
        readonly NativeArray<int3> faces;
        NativeArray<float3> tucked;
        NativeArray<Sample> samples;
        float[] sampledMade, sampledScalp;

        HatScalpContact(HatContactMesh.OrderedTriangles ordered)
        {
            rest = new NativeArray<float3>(ordered.Vertices, Allocator.Persistent);
            faces = new NativeArray<int3>(ordered.Faces, Allocator.Persistent);
        }

        internal sealed class AuthoredCache
        {
            readonly Dictionary<int, AuthoredShape> _levels = new Dictionary<int, AuthoredShape>();

            internal HatScalpContact Create(int level, List<Vector3> points, List<int> indices, Vector3 pivot)
            {
                HatContactMesh.OrderedTriangles surface;
                lock (_levels)
                {
                    if (!_levels.TryGetValue(level, out var shape) || !shape.Matches(points, indices, pivot))
                    {
                        shape = new AuthoredShape(points, indices, pivot);
                        _levels[level] = shape;
                    }
                    surface = shape.Surface;
                }
                return new HatScalpContact(surface);
            }

            internal void Clear() { lock (_levels) _levels.Clear(); }

            sealed class AuthoredShape
            {
                readonly int[] _indices;
                internal readonly HatContactMesh.OrderedTriangles Surface;

                internal AuthoredShape(List<Vector3> points, List<int> indices, Vector3 pivot)
                {
                    _indices = indices.ToArray();
                    Surface = HatContactMesh.OrderTriangles(points, indices, pivot);
                }

                internal bool Matches(List<Vector3> points, List<int> indices, Vector3 pivot)
                {
                    if (points.Count != Surface.Vertices.Length || indices.Count != _indices.Length) return false;
                    for (int i = 0; i < points.Count; i++)
                    {
                        float3 relative = points[i] - pivot;
                        if (math.any(math.asuint(relative) != math.asuint(Surface.Vertices[i]))) return false;
                    }
                    for (int i = 0; i < indices.Count; i++)
                        if (indices[i] != _indices[i]) return false;
                    return true;
                }
            }
        }

        internal HatContactMesh.Triangles Triangles(bool posed) => new HatContactMesh.Triangles { Faces = faces, Points = posed ? tucked : rest };

        internal JobHandle Place(HatSkinTuck.Map field, HatTuckTransport hat, NativeArray<float> scalp, JobHandle after)
        {
            if (!samples.IsCreated)
            {
                samples = new NativeArray<Sample>(rest.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                tucked = new NativeArray<float3>(rest.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            if (!ReferenceEquals(sampledMade, field.Made) || !ReferenceEquals(sampledScalp, field.Scalp))
            {
                sampledMade = field.Made;
                sampledScalp = field.Scalp;
                var preparation = new SampleScalp { Rest = rest, Made = hat.Made, Scalp = scalp, Covered = hat.Covered, Axis = field.Axis, Samples = samples }.Schedule();
                after = JobHandle.CombineDependencies(after, preparation);
            }
            return new PlaceScalp { Rest = rest, Samples = samples, Points = tucked, Hat = hat }.Schedule(after);
        }

        public void Dispose()
        {
            rest.Dispose();
            faces.Dispose();
            if (samples.IsCreated) { samples.Dispose(); tucked.Dispose(); }
        }

        struct Sample
        {
            public float3 Direction;
            public float Radius, Angle, Reaching, Inside, Extra;
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct SampleScalp : IJob
        {
            [ReadOnly] public NativeArray<float3> Rest;
            [ReadOnly] public NativeArray<float> Made, Scalp, Covered;
            [WriteOnly] public NativeArray<Sample> Samples;
            public float3 Axis;

            public void Execute()
            {
                for (int i = 0; i < Rest.Length; i++)
                {
                    float radius = math.length(Rest[i]);
                    if (radius < 1e-4f) { Samples[i] = default; continue; }
                    var direction = Rest[i] / radius;
                    var at = DirectionLookup.Find(direction, DirectionGrid.Width, DirectionGrid.Height);
                    float made = DirectionLookup.Read(Made, at);
                    float extra = math.max(0f, DirectionLookup.Read(Scalp, at) - made);
                    float angle = math.acos(math.clamp(math.dot(direction, Axis), -1f, 1f));
                    Samples[i] = new Sample { Direction = direction, Radius = radius, Angle = angle, Extra = extra,
                        Reaching = HatTuckTransport.Reaching(radius, angle), Inside = HatTuckTransport.Inside(radius, at, extra, Made, Covered) };
                }
            }
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct PlaceScalp : IJob
        {
            [ReadOnly] public NativeArray<float3> Rest;
            [ReadOnly] public NativeArray<Sample> Samples;
            [WriteOnly] public NativeArray<float3> Points;
            public HatTuckTransport Hat;

            public void Execute()
            {
                Hat.Load();
                for (int i = 0; i < Rest.Length; i++)
                {
                    var s = Samples[i];
                    var p = Rest[i];
                    Points[i] = s.Radius < 1e-4f ? p : Hat.Tucked(p + Hat.Pivot, s.Radius, s.Direction, s.Angle, s.Reaching, s.Inside, s.Extra, float4x4.identity) - Hat.Pivot;
                }
            }
        }
    }
}
