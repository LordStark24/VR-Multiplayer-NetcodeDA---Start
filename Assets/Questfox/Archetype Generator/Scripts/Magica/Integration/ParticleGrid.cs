using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace QFS
{
    internal sealed class ParticleGrid
    {
        private readonly Dictionary<int3, List<int>> _cells = new Dictionary<int3, List<int>>();
        private readonly NativeArray<float3> _positions;
        private readonly float _cellSize;
        private readonly float3 _min;
        private readonly float3 _max;

        internal ParticleGrid(NativeArray<float3> positions, int start, int count)
        {
            _positions = positions;
            _min = _max = positions[start];
            for (int index = start; index < start + count; index++)
            {
                _min = math.min(_min, positions[index]);
                _max = math.max(_max, positions[index]);
            }
            _cellSize = math.max(math.cmax(_max - _min) / math.max(1f, math.pow(count, 1f / 3f)), 1e-4f);
            for (int index = start; index < start + count; index++)
            {
                var key = Cell(positions[index]);
                if (!_cells.TryGetValue(key, out var members))
                {
                    members = new List<int>();
                    _cells.Add(key, members);
                }
                members.Add(index);
            }
        }

        internal int Closest(float3 point)
        {
            var center = Cell(point);
            float outside = math.distance(point, math.clamp(point, _min, _max));
            int lastRing = (int)math.ceil((outside + math.length(_max - _min)) / _cellSize) + 1;
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int ring = 0; ring <= lastRing; ring++)
            {
                for (int x = -ring; x <= ring; x++)
                for (int y = -ring; y <= ring; y++)
                for (int z = -ring; z <= ring; z++)
                {
                    bool onShell = math.max(math.abs(x), math.max(math.abs(y), math.abs(z))) == ring;
                    if (!onShell) continue;
                    var cell = center + new int3(x, y, z);
                    if (!_cells.TryGetValue(cell, out var members)) continue;
                    foreach (int index in members)
                    {
                        float distance = math.distancesq(point, _positions[index]);
                        if (distance >= bestDistance) continue;
                        bestDistance = distance;
                        best = index;
                    }
                }
                float reach = ring * _cellSize;
                if (best >= 0 && bestDistance <= reach * reach) break;
            }
            return best;
        }

        private int3 Cell(float3 position) => (int3)math.floor(position / _cellSize);
    }
}
