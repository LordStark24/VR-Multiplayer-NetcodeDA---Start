using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal sealed partial class HatRoofAtlas
    {
        internal sealed class Builder : IDisposable
        {
            readonly bool _supported;
            readonly float _spacing;
            readonly int[] _pointStarts;
            NativeArray<int> _indices;
            NativeArray<int4> _segments;
            NativeArray<float> _filter, _heights, _floors;
            NativeArray<bool> _valid;
            Layout _layout;
            internal NativeArray<float3> Points { get; private set; }

            internal Builder(IReadOnlyList<Surface> topology, bool supported, float spacingScale = 1f)
            {
                _supported = supported;
                _spacing = TargetSpacing * spacingScale;
                _pointStarts = new int[topology.Count];
                int points = 0, indices = 0, segments = 0;
                for (int part = 0; part < topology.Count; part++)
                {
                    _pointStarts[part] = points;
                    points += topology[part].Points.Length;
                    segments += topology[part].Triangles.Length;
                    foreach (var triangles in topology[part].Triangles) indices += triangles.Length;
                }
                Points = new NativeArray<float3>(points, Allocator.Persistent);
                _indices = new NativeArray<int>(indices, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _segments = new NativeArray<int4>(segments, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                int start = 0, segment = 0;
                for (int part = 0; part < topology.Count; part++)
                    foreach (var triangles in topology[part].Triangles)
                    {
                        NativeArray<int>.Copy(triangles, 0, _indices, start, triangles.Length);
                        _segments[segment++] = new int4(_pointStarts[part], start, triangles.Length, topology[part].Hat ? 1 : 0);
                        start += triangles.Length;
                    }
                float sum = 0;
                int radius = (int)math.ceil(6f / spacingScale);
                _filter = new NativeArray<float>(radius * 2 + 1, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                for (int d = -radius; d <= radius; d++)
                {
                    float weight = math.exp(-d * d * spacingScale * spacingScale / 4.5f);
                    _filter[d + radius] = weight;
                    sum += weight;
                }
                for (int i = 0; i < _filter.Length; i++) _filter[i] /= sum;
                _valid = new NativeArray<bool>(1, Allocator.Persistent);
            }

            internal void Write(int part, Vector3[] points) =>
                NativeArray<Vector3>.Copy(points, 0, Points.Reinterpret<Vector3>(), _pointStarts[part], points.Length);

            internal JobHandle Schedule()
            {
                DisposeOutput();
                _valid[0] = false;
                _layout = Layout.Measure(Points.AsReadOnlySpan(), _indices.AsReadOnlySpan(), _segments.AsReadOnlySpan(), _spacing);
                var size = _layout.Size;
                if (size.x == 0) return default;

                var blocks = DirectionalMap.BlocksOf(size);
                _heights = new NativeArray<float>(size.x * size.y, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _floors = new NativeArray<float>(blocks.x * blocks.y, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                return new BuildJob
                {
                    Points = Points, Indices = _indices, Segments = _segments, Supported = _supported, Layout = _layout,
                    Heights = _heights, Floors = _floors, Filter = _filter, Valid = _valid
                }.Schedule();
            }

            internal bool TryComplete(out HatRoofAtlas atlas)
            {
                atlas = null;
                if (!_valid[0]) return false;
                atlas = new HatRoofAtlas(_layout, _heights, _floors);
                _valid[0] = false;
                _heights = default;
                _floors = default;
                return true;
            }

            public void Dispose()
            {
                Points.Dispose();
                Points = default;
                _indices.Dispose(); _segments.Dispose(); _filter.Dispose(); _valid.Dispose();
                DisposeOutput();
            }

            void DisposeOutput()
            {
                if (_heights.IsCreated) _heights.Dispose();
                if (_floors.IsCreated) _floors.Dispose();
                _heights = default;
                _floors = default;
            }
        }
    }
}
