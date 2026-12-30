using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class AdaptedShapeStore : IDisposable
    {
        const long Budget = 16 * 1024 * 1024;

        readonly Dictionary<GeometryKey, Shape> _shapes = new Dictionary<GeometryKey, Shape>();
        ulong _clock;
        long _bytes;

        internal Shape Find(GeometryKey key, ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!_shapes.TryGetValue(key, out var shape)) return null;
            if (shape.Slab != null && !HatHairReaction.SameSlab(shape.Slab, resolved, catalog)) return null;
            shape.LastUse = ++_clock;
            return shape;
        }

        internal void Keep(GeometryKey key, NativeArray<float3> positions, NativeArray<float3> normals, NativeArray<float4> tangents, NativeArray<float> hold,
            HatHairReaction.BodySlab slab)
        {
            if (_shapes.TryGetValue(key, out var replaced)) Retire(key, replaced);
            var shape = new Shape
            {
                Positions = new NativeArray<float3>(positions, Allocator.Persistent),
                Normals = new NativeArray<float3>(normals, Allocator.Persistent),
                Tangents = new NativeArray<float4>(tangents, Allocator.Persistent),
                Hold = hold.IsCreated ? new NativeArray<float>(hold, Allocator.Persistent) : default,
                Slab = slab,
                LastUse = ++_clock
            };
            _shapes.Add(key, shape);
            _bytes += shape.Bytes;
            while (_bytes > Budget)
            {
                GeometryKey oldest = null;
                ulong age = ulong.MaxValue;
                foreach (var entry in _shapes)
                    if (entry.Value.LastUse < age) { oldest = entry.Key; age = entry.Value.LastUse; }
                Retire(oldest, _shapes[oldest]);
            }
        }

        void Retire(GeometryKey key, Shape shape)
        {
            _shapes.Remove(key);
            _bytes -= shape.Bytes;
            shape.Dispose();
        }

        public void Dispose()
        {
            foreach (var shape in _shapes.Values) shape.Dispose();
            _shapes.Clear();
            _bytes = 0;
        }
    }
}
