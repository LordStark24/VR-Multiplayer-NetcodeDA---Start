using System;
using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal struct HairContactIndex : IDisposable
    {
        const int Turn = 8192, Half = Turn / 2, Wrap = Turn - 1;
        const int GroupShift = 3, BlockShift = 6, RegionShift = 9;
        NativeArray<AngularBounds> faces;
        NativeArray<Sectors> groups, blocks, regions;

        readonly struct Sectors
        {
            readonly ulong x, y, z;

            internal Sectors(ulong x, ulong y, ulong z) { this.x = x; this.y = y; this.z = z; }

            internal bool Overlaps(Sectors other) => (x & other.x) != 0 && (y & other.y) != 0 && (z & other.z) != 0;

            public static Sectors operator |(Sectors a, Sectors b) => new Sectors(a.x | b.x, a.y | b.y, a.z | b.z);
        }

        static int3 Directions(float3 p)
        {
            var q = p.yzx;
            var size = math.abs(p) + math.abs(q);
            var fraction = q / math.max(size, 1e-20f);
            var angle = math.select(fraction, 2f - fraction, p < 0f);
            return math.select((int3)math.floor(angle * (Turn / 4)) & Wrap, Turn, size < 1e-7f);
        }

        readonly struct AngularBounds
        {
            const int LaneBits = 16;
            const ulong ArcBits = ((ulong)Wrap << (2 * LaneBits)) | ((ulong)Wrap << LaneBits) | Wrap;
            const ulong ArcCarry = ((ulong)Turn << (2 * LaneBits)) | ((ulong)Turn << LaneBits) | Turn;
            readonly ulong start, length;

            public AngularBounds(int3 a, int3 b, int3 c, int pad)
            {
                var unbounded = (a | b | c) >= Turn;
                b = ((b - a + Half) & Wrap) - Half;
                c = ((c - a + Half) & Wrap) - Half;
                var lo = math.min(0, math.min(b, c));
                var span = math.max(0, math.max(b, c)) - lo;
                start = Pack((a + lo - pad) & Wrap);
                length = Pack(math.select(span + 2 * pad, Wrap, unbounded | (span >= Half - 1)));
            }

            static ulong Pack(int3 lanes) => ((ulong)(uint)lanes.z << (2 * LaneBits)) | ((ulong)(uint)lanes.y << LaneBits) | (uint)lanes.x;

            public bool Overlaps(AngularBounds other)
            {
                ulong forward = ((other.start | ArcCarry) - start) & ArcBits;
                ulong reverse = ((start | ArcCarry) - other.start) & ArcBits;
                ulong inside = ((length | ArcCarry) - forward) | ((other.length | ArcCarry) - reverse);
                return (inside & ArcCarry) == ArcCarry;
            }

            public Sectors Masked => new Sectors(Mask(0), Mask(LaneBits), Mask(2 * LaneBits));

            ulong Mask(int shift) => Mask((int)(start >> shift) & Wrap, (int)(length >> shift) & Wrap);

            static ulong Mask(int first, int extent)
            {
                if (extent == Wrap) return ulong.MaxValue;
                const int sectorWidth = Turn / 64;
                int sector = first / sectorWidth, count = (first + extent) / sectorWidth - sector + 1;
                ulong mask = (1UL << count) - 1UL;
                return (mask << sector) | (mask >> -sector);
            }
        }

        internal struct Candidates
        {
            readonly HairContactIndex index;
            readonly AngularBounds cone;
            readonly Sectors sectors;
            int next;

            internal Candidates(HairContactIndex index, float3x3 triangle)
            {
                this.index = index;
                cone = new AngularBounds(Directions(triangle.c0), Directions(triangle.c1), Directions(triangle.c2), 1);
                sectors = cone.Masked;
                next = 0;
            }

            internal bool Next(out int face)
            {
                while (next < index.faces.Length)
                {
                    if ((next & ((1 << RegionShift) - 1)) == 0 && index.regions.Length > 0 && !index.regions[next >> RegionShift].Overlaps(sectors)) { next += 1 << RegionShift; continue; }
                    if ((next & ((1 << BlockShift) - 1)) == 0 && !index.blocks[next >> BlockShift].Overlaps(sectors)) { next += 1 << BlockShift; continue; }
                    if ((next & ((1 << GroupShift) - 1)) == 0 && !index.groups[next >> GroupShift].Overlaps(sectors)) { next += 1 << GroupShift; continue; }
                    face = next++;
                    if (index.faces[face].Overlaps(cone)) return true;
                }
                face = next;
                return false;
            }
        }

        internal Candidates Query(HatContactMesh.Triangles surface, float3x3 triangle)
        {
            if (!faces.IsCreated) Build(surface);
            return new Candidates(this, triangle);
        }

        void Build(HatContactMesh.Triangles surface)
        {
            var directions = new NativeArray<int3>(surface.Points.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            faces = new NativeArray<AngularBounds>(surface.Faces.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            const int groupsPerBlock = 1 << (BlockShift - GroupShift);
            const int blocksPerRegion = 1 << (RegionShift - BlockShift);
            groups = new NativeArray<Sectors>((faces.Length + (1 << GroupShift) - 1) >> GroupShift, Allocator.Temp);
            blocks = new NativeArray<Sectors>((groups.Length + groupsPerBlock - 1) / groupsPerBlock, Allocator.Temp);
            for (int i = 0; i < directions.Length; i++) directions[i] = Directions(surface.Points[i]);
            for (int i = 0; i < faces.Length; i++)
            {
                var f = surface.Faces[i];
                var bounds = new AngularBounds(directions[f.x], directions[f.y], directions[f.z], 0);
                faces[i] = bounds;
                groups[i >> GroupShift] |= bounds.Masked;
            }
            for (int i = 0; i < groups.Length; i++) blocks[i / groupsPerBlock] |= groups[i];
            if (blocks.Length > blocksPerRegion)
            {
                regions = new NativeArray<Sectors>((blocks.Length + blocksPerRegion - 1) / blocksPerRegion, Allocator.Temp);
                for (int i = 0; i < blocks.Length; i++) regions[i / blocksPerRegion] |= blocks[i];
            }
            directions.Dispose();
        }

        public void Dispose()
        {
            if (!faces.IsCreated) return;
            faces.Dispose(); groups.Dispose(); blocks.Dispose();
            if (regions.IsCreated) regions.Dispose();
        }
    }
}
