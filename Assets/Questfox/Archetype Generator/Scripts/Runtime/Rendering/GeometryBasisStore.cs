using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    internal sealed partial class GeometryBasisStore : IDisposable
    {
        const long IdleBudget = 16 * 1024 * 1024;

        readonly Dictionary<string, Basis> entries = new Dictionary<string, Basis>(StringComparer.Ordinal);
        // Entries nobody leases, in the order they were let go (the oldest first), and their bytes.
        readonly LinkedList<Basis> idle = new LinkedList<Basis>();
        long idleBytes;
        long bytes;

        internal long Bytes => bytes;

        internal Basis Acquire(string catalog, int part, int variant, MeshSourceView source, NativeArray<MorphFrameSample> frames)
        {
            var text = new StringBuilder(catalog).Append('|').Append(part).Append('|').Append(variant);
            foreach (var frame in frames)
                text.Append('|').Append(frame.Start).Append(':').Append(frame.Count).Append(':').Append(BitConverter.SingleToInt32Bits(frame.Coefficient));
            string key = text.ToString();
            if (!entries.TryGetValue(key, out var basis))
            {
                basis = new Basis
                {
                    Key = key,
                    Positions = new NativeArray<float3>(source.Positions, Allocator.Persistent),
                    Normals = new NativeArray<float3>(source.Positions.Length, Allocator.Persistent),
                    Tangents = new NativeArray<float4>(source.Positions.Length, Allocator.Persistent)
                };
                if (source.HasNormals) basis.Normals.CopyFrom(source.Normals);
                if (source.HasTangents) basis.Tangents.CopyFrom(source.Tangents);
                basis.Fence = new BakeStableMorphsJob { Deltas = source.MorphSamples, Frames = frames,
                    Positions = basis.Positions, Normals = basis.Normals, Tangents = basis.Tangents }.Schedule();
                entries.Add(key, basis); bytes += basis.Bytes;
            }
            if (basis.Users++ == 0 && basis.Idle != null) { idle.Remove(basis.Idle); basis.Idle = null; idleBytes -= basis.Bytes; }
            return basis;
        }

        internal void Release(Basis basis)
        {
            basis.Fence.Complete();
            if (--basis.Users < 0) throw new InvalidOperationException("Unleased geometry basis");
            if (basis.Users != 0) return;
            basis.Idle = idle.AddLast(basis); idleBytes += basis.Bytes;
            while (idleBytes > IdleBudget)
            {
                var retired = idle.First.Value;
                idle.RemoveFirst(); entries.Remove(retired.Key);
                idleBytes -= retired.Bytes; bytes -= retired.Bytes;
                retired.Dispose();
            }
        }

        public void Dispose()
        {
            foreach (var basis in entries.Values)
                if (basis.Users != 0) throw new InvalidOperationException("Geometry basis still leased");
            foreach (var basis in entries.Values) basis.Dispose();
            entries.Clear(); idle.Clear(); bytes = 0; idleBytes = 0;
        }
    }
}
