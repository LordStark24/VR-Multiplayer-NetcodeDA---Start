using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace QFS
{
    // The heavy loops of DirectionGrid, spread over the job workers or done in fewer steps, with results equal to the
    // bit to the plain loops they replace (what a character looks like never depends on how many cores built it).
    //
    // Cast: the triangles are dealt out in chunks, each chunk cast onto its own copy of the grid on a worker, and the
    // copies are merged per direction. A direction keeps the nearest (or farthest) of its hits whichever triangle came
    // first: a hit's distance is always above zero and never NaN, so equal distances are the same number and the
    // merge gives exactly what one pass over all triangles gives. The jobs are plain C# (not Burst compiled), so they
    // do the same float maths as the main thread; where there are no workers (WebGL) they run on the main thread.
    //
    // Narrow: the least (or greatest) value of a run of neighbours, taken in blocks (van Herk / Gil-Werman) instead of
    // cell by cell. The same cells are compared, so the same value comes out; only -0 and NaN, which compare equal to
    // (or unordered with) other values, could let the order decide, and a map holding either is done cell by cell.
    internal static class DirectionGridWork
    {
        // Below this many triangles per chunk the hand-out costs more than it saves (a hat of a few hundred triangles
        // near the head still has many directions per triangle).
        const int ChunkTriangles = 64;
        const int MostChunks = 16;

        // What one cast works on. The jobs reach it through a GCHandle, so they read and write the same managed arrays the
        // plain loop did (no copies, and no per-element safety checks of native arrays in the editor).
        sealed class CastWork
        {
            public Vector3[] Points, Directions;
            public int[] Triangles;
            public float[] AtLeast;
            // Chunk 0 writes the caller's grid, the others their own copies of it.
            public float[][] Grids;
            public int Chunks;
            public Vector3 Center;
            public bool Farthest;
            public float MaxDistance;
        }

        // Kept between casts (the copies are large); a thread runs one cast at a time.
        [ThreadStatic] static float[][] _spareGrids;

        struct CastJob : IJobParallelFor
        {
            public GCHandle Work;
            public void Execute(int chunk) => CastChunk((CastWork)Work.Target, chunk);
        }

        struct MergeJob : IJobParallelFor
        {
            public GCHandle Work;
            public int CellsPerBlock;

            public void Execute(int block)
            {
                var work = (CastWork)Work.Target;
                var grid = work.Grids[0];
                int from = block * CellsPerBlock, to = Math.Min(DirectionGrid.Count, from + CellsPerBlock);
                for (int chunk = 1; chunk < work.Chunks; chunk++)
                {
                    var other = work.Grids[chunk];
                    for (int cell = from; cell < to; cell++)
                    {
                        float value = other[cell];
                        if (work.Farthest ? value > grid[cell] : value < grid[cell]) grid[cell] = value;
                    }
                }
            }
        }

        static void CastChunk(CastWork work, int chunk)
        {
            var sink = new GridSink { Grid = work.Grids[chunk], AtLeast = work.AtLeast, Farthest = work.Farthest };
            Traverse(work.Points, work.Triangles, work.Directions, work.Center, work.MaxDistance, chunk, work.Chunks, ref sink);
        }

        interface IHitSink
        {
            void Hit(int cell, float distance);
        }

        struct GridSink : IHitSink
        {
            public float[] Grid, AtLeast;
            public bool Farthest;

            public void Hit(int cell, float distance)
            {
                if (AtLeast != null && distance < AtLeast[cell]) return;
                if (Farthest ? distance > Grid[cell] : distance < Grid[cell]) Grid[cell] = distance;
            }
        }

        struct ListSink : IHitSink
        {
            public List<int> Cells;
            public List<float> Distances;

            public void Hit(int cell, float distance)
            {
                Cells.Add(cell);
                Distances.Add(distance);
            }
        }

        sealed class HitWork
        {
            public Vector3[] Points, Directions;
            public int[] Triangles;
            public Vector3 Center;
            public ListSink[] Sinks;
        }

        struct HitJob : IJobParallelFor
        {
            public GCHandle Work;

            public void Execute(int chunk)
            {
                var work = (HitWork)Work.Target;
                Traverse(work.Points, work.Triangles, work.Directions, work.Center, float.PositiveInfinity, chunk, work.Sinks.Length, ref work.Sinks[chunk]);
            }
        }

        public static void Hits(Vector3[] points, int[] triangles, Vector3 center, List<int> cells, List<float> distances)
        {
            int chunks = ChunksFor(triangles);
            var sinks = new ListSink[chunks];
            sinks[0] = new ListSink { Cells = cells, Distances = distances };
            for (int chunk = 1; chunk < chunks; chunk++) sinks[chunk] = new ListSink { Cells = new List<int>(), Distances = new List<float>() };
            if (chunks == 1)
            {
                Traverse(points, triangles, DirectionGrid.Directions, center, float.PositiveInfinity, 0, 1, ref sinks[0]);
                return;
            }
            var handle = GCHandle.Alloc(new HitWork { Points = points, Triangles = triangles, Directions = DirectionGrid.Directions, Center = center, Sinks = sinks });
            try
            {
                new HitJob { Work = handle }.Schedule(chunks, 1).Complete();
            }
            finally
            {
                handle.Free();
            }
            for (int chunk = 1; chunk < chunks; chunk++)
            {
                cells.AddRange(sinks[chunk].Cells);
                distances.AddRange(sinks[chunk].Distances);
            }
        }

        // Inside a job, or while hat map jobs run (HatPrep.GridsInline): one chunk, the plain loop.
        static int ChunksFor(int[] triangles)
        {
            if (HatPrep.GridsInline) return 1;
            int workers = Mathf.Min(JobsUtility.JobWorkerCount + 1, MostChunks);
            return Mathf.Clamp(workers, 1, Math.Max(1, triangles.Length / 3 / ChunkTriangles));
        }

        static void Traverse<T>(Vector3[] points, int[] triangles, Vector3[] directions, Vector3 center, float maxDistance, int first, int step, ref T sink) where T : struct, IHitSink
        {
            int width = DirectionGrid.Width, height = DirectionGrid.Height;
            // Every chunk-th triangle: neighbouring triangles cost alike (a patch over a pole spans every longitude), so
            // dealing them out in turn keeps the chunks even.
            for (int t = first * 3; t + 2 < triangles.Length; t += step * 3)
            {
                Vector3 a = points[triangles[t]] - center, b = points[triangles[t + 1]] - center, c = points[triangles[t + 2]] - center;
                float la = a.magnitude, lb = b.magnitude, lc = c.magnitude;
                if (la < 1e-6f || lb < 1e-6f || lc < 1e-6f) continue;
                if (la > maxDistance || lb > maxDistance || lc > maxDistance) continue;
                Vector3 e1 = b - a, e2 = c - a;
                if (Vector3.Cross(e1, e2).sqrMagnitude < 1e-16f) continue;

                float latA = Mathf.Asin(Mathf.Clamp(a.y / la, -1f, 1f)), latB = Mathf.Asin(Mathf.Clamp(b.y / lb, -1f, 1f)), latC = Mathf.Asin(Mathf.Clamp(c.y / lc, -1f, 1f));
                float latMin = Mathf.Min(latA, Mathf.Min(latB, latC)), latMax = Mathf.Max(latA, Mathf.Max(latB, latC));
                int i0, i1;
                bool north = DirectionGrid.Hit(Vector3.up, a, e1, e2, out _), south = !north && DirectionGrid.Hit(Vector3.down, a, e1, e2, out _);
                if (north || south)
                {
                    // The triangle lies over a pole: every longitude, up (or down) to the pole.
                    i0 = 0; i1 = width - 1;
                    if (north) latMax = Mathf.PI * 0.5f; else latMin = -Mathf.PI * 0.5f;
                }
                else
                {
                    float lonA = Mathf.Atan2(a.x, a.z);
                    float lonB = lonA + Mathf.DeltaAngle(lonA * Mathf.Rad2Deg, Mathf.Atan2(b.x, b.z) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    float lonC = lonA + Mathf.DeltaAngle(lonA * Mathf.Rad2Deg, Mathf.Atan2(c.x, c.z) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    float lonMin = Mathf.Min(lonA, Mathf.Min(lonB, lonC)), lonMax = Mathf.Max(lonA, Mathf.Max(lonB, lonC));
                    // An edge is an arc of a great circle: between two corners it can rise above both.
                    float bulge = 1f / Mathf.Max(0.05f, Mathf.Cos(Mathf.Min(lonMax - lonMin, Mathf.PI) * 0.5f));
                    if (latMax > 0f) latMax = Mathf.Atan(Mathf.Tan(Mathf.Min(latMax, 1.55f)) * bulge);
                    if (latMin < 0f) latMin = Mathf.Atan(Mathf.Tan(Mathf.Max(latMin, -1.55f)) * bulge);
                    i0 = Mathf.FloorToInt((lonMin / (2f * Mathf.PI) + 0.5f) * width - 0.5f) - 1;
                    i1 = Mathf.CeilToInt((lonMax / (2f * Mathf.PI) + 0.5f) * width - 0.5f) + 1;
                    if (i1 - i0 >= width) { i0 = 0; i1 = width - 1; }
                }
                int j0 = Mathf.Max(0, Mathf.FloorToInt((latMin / Mathf.PI + 0.5f) * height - 0.5f) - 1);
                int j1 = Mathf.Min(height - 1, Mathf.CeilToInt((latMax / Mathf.PI + 0.5f) * height - 0.5f) + 1);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int cell = j * width + ((i % width) + width) % width;
                        if (DirectionGrid.Hit(directions[cell], a, e1, e2, out float distance)) sink.Hit(cell, distance);
                    }
            }
        }

        public static void Cast(Vector3[] points, int[] triangles, Vector3 center, float[] grid, bool farthest, float maxDistance, float[] atLeast)
        {
            int count = DirectionGrid.Count;
            int chunks = ChunksFor(triangles);
            var work = new CastWork
            {
                Points = points, Triangles = triangles, Directions = DirectionGrid.Directions, AtLeast = atLeast, Chunks = chunks,
                Center = center, Farthest = farthest, MaxDistance = maxDistance,
                Grids = new float[chunks][]
            };
            work.Grids[0] = grid;
            if (chunks == 1) { CastChunk(work, 0); return; }
            if (_spareGrids == null) _spareGrids = new float[MostChunks][];
            for (int chunk = 1; chunk < chunks; chunk++)
            {
                var copy = _spareGrids[chunk] ??= new float[count];
                Array.Copy(grid, copy, count);
                work.Grids[chunk] = copy;
            }
            var handle = GCHandle.Alloc(work);
            try
            {
                new CastJob { Work = handle }.Schedule(chunks, 1).Complete();
                const int blocks = 16;
                new MergeJob { Work = handle, CellsPerBlock = (count + blocks - 1) / blocks }.Schedule(blocks, 1).Complete();
            }
            finally
            {
                handle.Free();
            }
        }

        // True when the map holds a value the blockwise Narrow could order differently from the cell-by-cell one.
        public static bool HasUnordered(float[] grid)
        {
            foreach (float value in grid)
                if (float.IsNaN(value) || value == 0f && float.IsNegativeInfinity(1f / value)) return true;
            return false;
        }

        // One pass of Narrow: per row the least (greatest) over reach[j] cells to each side (the row wraps), then per
        // column over up cells up and down (clipped at the poles). grid is read, scratch holds the rows, grid gets the result.
        // Rows, then columns, are done side by side on the workers: each writes only its own cells.
        public static void NarrowPass(float[] grid, float[] scratch, int[] reach, int up, bool least)
        {
            int width = DirectionGrid.Width, height = DirectionGrid.Height;
            int longest = Math.Max(width + width, height + 2 * up + 1);
            For(height, 8, j =>
            {
                Buffers(longest, out var line, out var ahead, out var behind);
                int row = j * width, r = reach[j];
                if (2 * r + 1 >= width)
                {
                    // The run covers the whole row (some cells twice): every cell takes the row's extreme.
                    float extreme = grid[row];
                    for (int i = 1; i < width; i++) extreme = Pick(extreme, grid[row + i], least);
                    for (int i = 0; i < width; i++) scratch[row + i] = extreme;
                    return;
                }
                int n = width + 2 * r;
                for (int x = 0; x < n; x++) line[x] = grid[row + ((x - r) % width + width) % width];
                Slide(line, n, 2 * r + 1, least, ahead, behind);
                for (int i = 0; i < width; i++) scratch[row + i] = Pick(behind[i], ahead[i + 2 * r], least);
            });
            float neutral = least ? float.PositiveInfinity : float.NegativeInfinity;
            int k = 2 * up + 1, length = height + 2 * up;
            For(width, 16, i =>
            {
                Buffers(longest, out var line, out var ahead, out var behind);
                for (int x = 0; x < length; x++)
                {
                    int j = x - up;
                    line[x] = j >= 0 && j < height ? scratch[j * width + i] : neutral;
                }
                Slide(line, length, k, least, ahead, behind);
                for (int j = 0; j < height; j++) grid[j * width + i] = Pick(behind[j], ahead[j + k - 1], least);
            });
        }

        [ThreadStatic] static float[] _line, _ahead, _behind;

        static void Buffers(int length, out float[] line, out float[] ahead, out float[] behind)
        {
            if (_line == null || _line.Length < length) { _line = new float[length]; _ahead = new float[length]; _behind = new float[length]; }
            line = _line; ahead = _ahead; behind = _behind;
        }

        // ---------- side by side ----------

        struct ForJob : IJobParallelFor
        {
            public GCHandle Work;
            public void Execute(int index) => ((ForWork)Work.Target).Run(index);
        }

        sealed class ForWork
        {
            public Action<int> Body;
            public Exception Failure;
            public void Run(int index)
            {
                if (Failure != null) return;
                try { Body(index); }
                catch (Exception e) { Failure = e; }
            }
        }

        // body(0) .. body(count - 1) on the job workers (plain C#, not Burst compiled), done when this returns. Each call
        // must write only what is its own. The first exception is thrown here, after every call has ended.
        public static void For(int count, int batch, Action<int> body)
        {
            if (count <= 1 || HatPrep.GridsInline || JobsUtility.JobWorkerCount == 0)
            {
                for (int index = 0; index < count; index++) body(index);
                return;
            }
            var work = new ForWork { Body = body };
            var handle = GCHandle.Alloc(work);
            try { new ForJob { Work = handle }.Schedule(count, batch).Complete(); }
            finally { handle.Free(); }
            if (work.Failure != null) throw new InvalidOperationException("Map building failed on a worker", work.Failure);
        }

        // ahead[x]: the extreme from the start of x's block of k to x; behind[x]: from x to the end of its block. A run
        // of k starting at x is then behind[x] with ahead[x + k - 1].
        static void Slide(float[] line, int n, int k, bool least, float[] ahead, float[] behind)
        {
            for (int x = 0; x < n; x++) ahead[x] = x % k == 0 ? line[x] : Pick(ahead[x - 1], line[x], least);
            for (int x = n - 1; x >= 0; x--) behind[x] = x == n - 1 || x % k == k - 1 ? line[x] : Pick(behind[x + 1], line[x], least);
        }

        static float Pick(float kept, float other, bool least) => least ? (other < kept ? other : kept) : (other > kept ? other : kept);
    }
}
