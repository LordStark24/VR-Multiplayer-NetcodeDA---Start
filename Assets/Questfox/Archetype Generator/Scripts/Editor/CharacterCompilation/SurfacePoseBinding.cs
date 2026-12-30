using System;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class SurfacePoseBinding
    {
        private readonly Vector3[] _positions;
        private readonly Vector3[] _normals;
        private readonly int[] _triangles;
        private readonly Vector3[][] _source;
        private readonly Vector3[][] _target;

        internal SurfacePoseBinding(Mesh surface, Vector3[][] source, Vector3[][] target)
            : this(surface.vertices, surface.normals, SurfaceTransfer.Triangles(surface), source, target)
        {
        }

        internal SurfacePoseBinding(Vector3[] positions, Vector3[] normals, int[] triangles, Vector3[][] source, Vector3[][] target)
        {
            _positions = positions;
            _normals = normals;
            _triangles = triangles;
            _source = source;
            _target = target;
        }

        internal SurfaceBinding[] Bind(Vector3[] queries, SurfaceBinding[] initial)
        {
            var result = (SurfaceBinding[])initial.Clone();
            for (int vertex = 0; vertex < queries.Length; vertex++)
            {
                var query = queries[vertex];
                var binding = initial[vertex];
                double best = (query - binding.Blend(_positions)).sqrMagnitude;
                for (int pose = 0; pose < _source.Length; pose++)
                    best += (_target[pose][vertex] - binding.Blend(_source[pose])).sqrMagnitude;
                for (int triangle = 0; triangle < _triangles.Length; triangle += 3)
                {
                    int a = _triangles[triangle], b = _triangles[triangle + 1], c = _triangles[triangle + 2];
                    var minimum = Vector3.Min(_positions[a], Vector3.Min(_positions[b], _positions[c]));
                    var maximum = Vector3.Max(_positions[a], Vector3.Max(_positions[b], _positions[c]));
                    var offset = Vector3.Max(Vector3.zero, Vector3.Max(minimum - query, query - maximum));
                    if (offset.sqrMagnitude > best) continue;
                    if (Vector3.Cross(_positions[b] - _positions[a], _positions[c] - _positions[a]).sqrMagnitude < 1e-20f) continue;
                    var weights = Weights(query, vertex, a, b, c, out double error);
                    if (error >= best) continue;
                    var point = _positions[a] * weights.x + _positions[b] * weights.y + _positions[c] * weights.z;
                    if (_normals.Length != 0)
                    {
                        var normal = _normals[a] * weights.x + _normals[b] * weights.y + _normals[c] * weights.z;
                        if (Vector3.Dot(normal, query - point) <= 0) continue;
                    }
                    best = error;
                    result[vertex] = new SurfaceBinding { A = a, B = b, C = c, Weights = weights, Distance = Vector3.Distance(query, point) };
                }
            }
            return result;
        }

        private Vector3 Weights(Vector3 query, int vertex, int a, int b, int c, out double error)
        {
            var first = _positions[b] - _positions[a];
            var second = _positions[c] - _positions[a];
            var delta = query - _positions[a];
            double aa = Dot(first, first), ab = Dot(first, second), bb = Dot(second, second);
            double ap = Dot(first, delta), bp = Dot(second, delta), pp = Dot(delta, delta);
            for (int pose = 0; pose < _source.Length; pose++)
            {
                first = _source[pose][b] - _source[pose][a];
                second = _source[pose][c] - _source[pose][a];
                delta = _target[pose][vertex] - _source[pose][a];
                aa += Dot(first, first); ab += Dot(first, second); bb += Dot(second, second);
                ap += Dot(first, delta); bp += Dot(second, delta); pp += Dot(delta, delta);
            }
            double determinant = aa * bb - ab * ab;
            double v = (bb * ap - ab * bp) / determinant, w = (aa * bp - ab * ap) / determinant;
            if (v >= 0 && w >= 0 && v + w <= 1)
            {
                error = Math.Max(0, pp - ap * v - bp * w);
                return new Vector3((float)(1 - v - w), (float)v, (float)w);
            }
            v = Clamp(ap / aa); w = 0;
            error = pp - 2 * v * ap + v * v * aa;
            double candidate = Clamp(bp / bb);
            double distance = pp - 2 * candidate * bp + candidate * candidate * bb;
            if (distance < error) { v = 0; w = candidate; error = distance; }
            double edge = aa + bb - 2 * ab, projection = bp - ap + aa - ab;
            candidate = Clamp(projection / edge);
            distance = pp - 2 * ap + aa - 2 * candidate * projection + candidate * candidate * edge;
            if (distance < error) { v = 1 - candidate; w = candidate; error = distance; }
            error = Math.Max(0, error);
            return new Vector3((float)(1 - v - w), (float)v, (float)w);
        }

        private static double Clamp(double value) => Math.Max(0, Math.Min(1, value));
        private static double Dot(Vector3 first, Vector3 second) => (double)first.x * second.x + (double)first.y * second.y + (double)first.z * second.z;
    }
}
