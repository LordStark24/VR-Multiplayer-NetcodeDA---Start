using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace QFS
{
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct HatFinishSparseJob : IJob
    {
        internal const int Width = 256;
        const int Words = Width / 64;

        public NativeArray<float> Raw;
        public NativeArray<float> Hard;
        public int Height;
        public float Open;
        [ReadOnly] public NativeArray<int> EdgeOffsets, EdgeFeet, ReachOffsets, ReachFeet, EdgeFixOffsets, EdgeFixes, ReachFixOffsets, ReachFixes;

        public void Execute()
        {
            int count = Width * Height;
            var closed = new NativeArray<ulong>(Height * Words, Allocator.Temp);
            for (int y = 0; y < Height; y++)
                for (int k = 0; k < Words; k++)
                {
                    ulong mask = 0;
                    int first = y * Width + k * 64;
                    for (int i = 0; i < 64; i++)
                        mask |= (ulong)((math.asuint(Raw[first + i]) & 0x7fffffffu) != 0x7f800000u ? 1 : 0) << i;
                    closed[y * Words + k] = mask;
                }

            var lefts = new NativeArray<int>(count / 2 + Height, Allocator.Temp);
            var rights = new NativeArray<int>(count / 2 + Height, Allocator.Temp);
            var parent = new NativeArray<int>(count / 2 + Height, Allocator.Temp);
            var starts = new NativeArray<int>(Height + 1, Allocator.Temp);
            int runs = 0;
            for (int y = 0; y < Height; y++)
            {
                starts[y] = runs;
                int x = NextBit(closed, y, 0, true);
                while (x < Width)
                {
                    int end = NextBit(closed, y, x, false);
                    lefts[runs] = x; rights[runs] = end - 1; parent[runs] = runs; runs++;
                    x = NextBit(closed, y, end, true);
                }
                if (starts[y] < runs && lefts[starts[y]] == 0 && rights[runs - 1] == Width - 1) Link(parent, starts[y], runs - 1);
                if (y == 0) continue;
                int a = starts[y - 1], b = starts[y];
                while (a < starts[y] && b < runs)
                {
                    if (lefts[a] <= rights[b] && lefts[b] <= rights[a]) Link(parent, a, b);
                    if (rights[a] < rights[b]) a++; else b++;
                }
            }
            starts[Height] = runs;

            var kept = new NativeArray<float>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var held = new NativeArray<bool>(Height, Allocator.Temp);
            var dead = new NativeArray<ulong>(Words, Allocator.Temp);
            var core = new NativeArray<ulong>(Words, Allocator.Temp);
            for (int y = 0; y < Height; y++)
            {
                int row = y * Width;
                bool covered = false;
                for (int k = 0; k < Words; k++) covered |= closed[y * Words + k] != 0;
                if (!covered)
                {
                    for (int x = 0; x < Width; x++) kept[row + x] = Open;
                    continue;
                }
                for (int k = 0; k < Words; k++) dead[k] = 0;
                for (int f = EdgeOffsets[y]; f < EdgeOffsets[y + 1]; f++)
                {
                    int source = EdgeFeet[f] & 0xffff, radius = EdgeFeet[f] >> 16;
                    for (int run = starts[source]; run < starts[source + 1]; run++) CyclicRun(dead, lefts[run] - radius, rights[run] + radius);
                    if ((dead[0] & dead[1] & dead[2] & dead[3]) == ~0UL) break;
                }
                for (int k = 0; k < Words; k++) core[k] = closed[y * Words + k] & ~dead[k];
                for (int x = 0; x < Width; x++)
                {
                    int cell = row + x;
                    int from = EdgeFixOffsets[cell], to = EdgeFixOffsets[cell + 1];
                    if (from == to || !Has(closed, y, x)) continue;
                    int donors = 0;
                    for (int f = EdgeOffsets[y]; f < EdgeOffsets[y + 1]; f++)
                    {
                        int source = EdgeFeet[f] & 0xffff, radius = EdgeFeet[f] >> 16;
                        donors += WindowSize(radius) - WindowCovered(closed, source, x, radius);
                    }
                    for (int n = from; n < to; n++)
                    {
                        int fix = EdgeFixes[n], donor = math.abs(fix) - 1;
                        if (!Has(closed, donor / Width, donor % Width)) donors += fix > 0 ? 1 : -1;
                    }
                    ulong bit = 1UL << (x & 63);
                    if (donors > 0) core[x >> 6] &= ~bit; else core[x >> 6] |= bit;
                }
                for (int x = 0; x < Width; x++)
                {
                    bool keep = ((core[x >> 6] >> (x & 63)) & 1UL) != 0;
                    kept[row + x] = keep ? Raw[row + x] : Open;
                    held[y] |= keep;
                }
            }

            var column = new NativeArray<float>(Width + 2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int j = 0; j < Height; j++)
            {
                int row = j * Width;
                if (!held[j])
                {
                    for (int i = 0; i < Width; i++) Hard[row + i] = kept[row + i];
                    continue;
                }
                int below = math.max(j - 1, 0) * Width, above = math.min(j + 1, Height - 1) * Width;
                for (int i = 0; i < Width; i++) column[i + 1] = math.min(math.min(kept[below + i], kept[row + i]), kept[above + i]);
                column[0] = column[Width]; column[Width + 1] = column[1];
                for (int i = 0; i < Width; i++)
                {
                    float value = kept[row + i];
                    Hard[row + i] = value < Open ? math.min(math.min(column[i], column[i + 1]), column[i + 2]) : value;
                }
            }

            var holes = new NativeArray<ulong>(Height * Words, Allocator.Temp);
            for (int y = 0; y < Height; y++)
                for (int run = starts[y]; run < starts[y + 1]; run++)
                    if (Root(parent, run) >= starts[1]) RunBits(holes, y * Words, lefts[run], rights[run]);
            var queue = new NativeArray<int>(count, Allocator.Temp);
            var fill = new NativeArray<float>(count, Allocator.Temp);
            for (int word = 0; word < Height * Words; word++)
                while (holes[word] != 0)
                {
                    int start = word * 64 + math.tzcnt(holes[word]);
                    holes[word] &= holes[word] - 1;
                    queue[0] = start;
                    int size = 1;
                    bool near = true;
                    for (int n = 0; n < size; n++)
                    {
                        int cell = queue[n];
                        if (near && !Reaches(closed, cell)) near = false;
                        for (int k = 0; k < 4; k++)
                        {
                            int next = HatMapFinishJob.Neighbour(cell, k, Width, Height);
                            if (next >= 0 && Take(holes, next)) queue[size++] = next;
                        }
                    }
                    if (near) HatMapFinishJob.Bridge(Raw, queue, size, fill, Width, Height);
                }
        }

        bool Reaches(NativeArray<ulong> closed, int cell)
        {
            int y = cell / Width, x = cell % Width;
            int from = ReachFixOffsets[cell], to = ReachFixOffsets[cell + 1];
            if (from == to)
            {
                for (int f = ReachOffsets[y]; f < ReachOffsets[y + 1]; f++)
                    if (WindowCovered(closed, ReachFeet[f] & 0xffff, x, ReachFeet[f] >> 16) > 0) return true;
                return false;
            }
            int donors = 0;
            for (int f = ReachOffsets[y]; f < ReachOffsets[y + 1]; f++) donors += WindowCovered(closed, ReachFeet[f] & 0xffff, x, ReachFeet[f] >> 16);
            for (int n = from; n < to; n++)
            {
                int fix = ReachFixes[n], donor = math.abs(fix) - 1;
                if (Has(closed, donor / Width, donor % Width)) donors += fix > 0 ? 1 : -1;
            }
            return donors > 0;
        }

        static int WindowSize(int radius) => radius >= Width / 2 ? Width : 2 * radius + 1;

        static int WindowCovered(NativeArray<ulong> closed, int y, int x, int radius)
        {
            if (radius >= Width / 2) return Count(closed, y, 0, Width - 1);
            int a = x - radius, b = x + radius;
            if (a < 0) return Count(closed, y, a + Width, Width - 1) + Count(closed, y, 0, b);
            if (b >= Width) return Count(closed, y, a, Width - 1) + Count(closed, y, 0, b - Width);
            return Count(closed, y, a, b);
        }

        static int Count(NativeArray<ulong> closed, int y, int a, int b)
        {
            int total = 0;
            for (int k = a >> 6; k <= b >> 6; k++)
                total += math.countbits(closed[y * Words + k] & Span(a - 64 * k, b - 64 * k));
            return total;
        }

        static ulong Span(int a, int b) => (~0UL << math.max(a, 0)) & (~0UL >> (63 - math.min(b, 63)));

        static void RunBits(NativeArray<ulong> bits, int offset, int a, int b)
        {
            for (int k = a >> 6; k <= b >> 6; k++) bits[offset + k] |= Span(a - 64 * k, b - 64 * k);
        }

        static void CyclicRun(NativeArray<ulong> bits, int a, int b)
        {
            if (b - a >= Width - 1)
            {
                for (int k = 0; k < Words; k++) bits[k] = ~0UL;
                return;
            }
            int low = a & (Width - 1), high = b & (Width - 1);
            if (low <= high) RunBits(bits, 0, low, high);
            else { RunBits(bits, 0, 0, high); RunBits(bits, 0, low, Width - 1); }
        }

        static bool Has(NativeArray<ulong> bits, int y, int x) => ((bits[y * Words + (x >> 6)] >> (x & 63)) & 1UL) != 0;

        static bool Take(NativeArray<ulong> bits, int cell)
        {
            ulong bit = 1UL << (cell & 63);
            if ((bits[cell >> 6] & bit) == 0) return false;
            bits[cell >> 6] ^= bit;
            return true;
        }

        static int NextBit(NativeArray<ulong> bits, int y, int x, bool invert)
        {
            if (x >= Width) return Width;
            int k = x >> 6;
            ulong word = (invert ? ~bits[y * Words + k] : bits[y * Words + k]) & (~0UL << (x & 63));
            while (true)
            {
                if (word != 0) return k * 64 + math.tzcnt(word);
                if (++k == Words) return Width;
                word = invert ? ~bits[y * Words + k] : bits[y * Words + k];
            }
        }

        static int Root(NativeArray<int> parent, int a)
        {
            while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; }
            return a;
        }

        static void Link(NativeArray<int> parent, int a, int b)
        {
            a = Root(parent, a); b = Root(parent, b);
            if (a != b) parent[math.max(a, b)] = math.min(a, b);
        }
    }
}
