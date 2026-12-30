using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal sealed partial class HatRoofAtlas : IDisposable
    {
        const float TargetSpacing = .0018f;
        const float Border = .09f;
        const int MaxInteriorSamples = 512;
        const float ExtensionSlope = 3f;
        internal readonly float CellSize;
        internal readonly float2 Origin;
        internal readonly int2 Size;
        NativeArray<float> _heights, _floors;
        internal int CellCount => _heights.Length;

        HatRoofAtlas(Layout layout, NativeArray<float> heights, NativeArray<float> floors)
        {
            CellSize = layout.CellSize;
            Origin = layout.Origin;
            Size = layout.Size;
            _heights = heights;
            _floors = floors;
        }

        internal DirectionalMap InSpace(Matrix4x4 sourceToField, float4 scalpPlane = default) => new DirectionalMap
        {
            Roof = _heights, Floors = _floors, Size = Size, Origin = Origin, CellSize = CellSize, ToField = sourceToField,
            Direction = sourceToField.inverse.MultiplyVector(Vector3.up), ScalpPlane = scalpPlane
        };

        internal static bool TryCreate(IReadOnlyList<Surface> parts, bool supported, out HatRoofAtlas atlas)
        {
            using var builder = new Builder(parts, supported);
            for (int part = 0; part < parts.Count; part++) builder.Write(part, parts[part].Points);
            builder.Schedule().Complete();
            return builder.TryComplete(out atlas);
        }

        public void Dispose()
        {
            if (_heights.IsCreated) _heights.Dispose();
            if (_floors.IsCreated) _floors.Dispose();
            _heights = default;
            _floors = default;
        }
    }
}
