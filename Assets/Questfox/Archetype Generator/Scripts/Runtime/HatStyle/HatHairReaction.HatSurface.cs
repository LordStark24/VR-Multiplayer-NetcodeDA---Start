using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        internal sealed class HatSurface
        {
            internal readonly List<Vector3[]> Points = new List<Vector3[]>();
            internal readonly List<int[]> Triangles = new List<int[]>();
            readonly Vector3 _pivot;
            readonly object _gate = new object();
            List<int> _cells;
            List<float> _distances;

            internal HatSurface(Vector3 pivot) => _pivot = pivot;

            internal float[] Nearest(float[] atLeast)
            {
                CastOnce();
                var grid = DirectionGrid.New(float.PositiveInfinity);
                for (int hit = 0; hit < _cells.Count; hit++)
                {
                    int cell = _cells[hit];
                    float distance = _distances[hit];
                    bool hidden = atLeast != null && distance < atLeast[cell];
                    if (!hidden && distance < grid[cell]) grid[cell] = distance;
                }
                return grid;
            }

            void CastOnce()
            {
                lock (_gate)
                {
                    if (_cells != null) return;
                    var cells = new List<int>();
                    var distances = new List<float>();
                    for (int part = 0; part < Points.Count; part++) DirectionGridWork.Hits(Points[part], Triangles[part], _pivot, cells, distances);
                    _distances = distances;
                    _cells = cells;
                }
            }
        }

        static readonly Dictionary<string, HatSurface> HatSurfaces = new Dictionary<string, HatSurface>(StringComparer.Ordinal);

        internal static HatSurface SurfaceFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, int level)
        {
            string key = PlaceKey(catalog, resolved.BodyIndex, pivot) + "|surface" + level + PartsKey(resolved, catalog, parts, null);
            return Cached(HatSurfaces, key, () =>
            {
                var surface = new HatSurface(pivot);
                foreach (int part in parts)
                {
                    if (!TryRigGeometry(resolved, catalog, body, headRest, part, null, out var points, out var triangles, level)) continue;
                    surface.Points.Add(points);
                    surface.Triangles.Add(triangles);
                }
                return surface;
            });
        }
    }
}
