using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class FaceCaptureFollowerRestriction
    {
        private readonly CompiledPartGeometry _detailed;
        private readonly Vector3[] _fine;
        private readonly Vector3[] _points;
        private readonly Dictionary<(int, int, int), float> _deviations;
        private readonly SurfaceBinding[] _bindings;
        private readonly float[] _areas;
        private readonly float[] _mass;

        internal FaceCaptureFollowerRestriction(CompiledPartGeometry detailed, CompiledPartGeometry reduced)
        {
            _detailed = detailed;
            _fine = detailed.SourceMesh.vertices;
            _points = reduced.SourceMesh.vertices;
            var fineTriangles = SurfaceTransfer.Triangles(detailed.SourceMesh);
            var triangles = SurfaceTransfer.Triangles(reduced.SourceMesh);
            _deviations = Deviations(_fine, fineTriangles, _points, triangles);
            _bindings = new SurfaceBinding[_fine.Length];
            _areas = Areas(_fine, fineTriangles);
            _mass = new float[_points.Length];
            var islands = Islands(_fine, fineTriangles);
            var owners = SurfaceTransfer.Bind(_fine, fineTriangles, _points);
            var reducedIslands = new int[_points.Length];
            for (int vertex = 0; vertex < _points.Length; vertex++) reducedIslands[vertex] = islands[owners[vertex].A];
            Poses(detailed, reduced, out var source, out var target);
            var members = new Dictionary<int, List<int>>();
            for (int vertex = 0; vertex < _fine.Length; vertex++)
            {
                if (!members.TryGetValue(islands[vertex], out var list)) members.Add(islands[vertex], list = new List<int>());
                list.Add(vertex);
            }
            foreach (var pair in members) BindIsland(pair.Value, IslandTriangles(_points, triangles, reducedIslands, pair.Key), source, target);
            for (int vertex = 0; vertex < _fine.Length; vertex++)
            {
                if (_areas[vertex] == 0f) continue;
                var binding = _bindings[vertex];
                _mass[binding.A] += _areas[vertex] * binding.Weights.x;
                _mass[binding.B] += _areas[vertex] * binding.Weights.y;
                _mass[binding.C] += _areas[vertex] * binding.Weights.z;
            }
        }

        internal SparseMorphFrame Refine(string channel, int frame, SparseMorphFrame reduced)
        {
            var detailed = _detailed.FindChannel(channel);
            if (detailed == null) return reduced;
            var fine = new[] { new Vector3[_fine.Length], new Vector3[_fine.Length], new Vector3[_fine.Length] };
            var coarse = new[] { new Vector3[_points.Length], new Vector3[_points.Length], new Vector3[_points.Length] };
            SurfaceTransfer.Dense(detailed.Frames[frame], fine[0], fine[1], fine[2]);
            SurfaceTransfer.Dense(reduced, coarse[0], coarse[1], coarse[2]);
            var residual = new[] { new Vector3[_points.Length], new Vector3[_points.Length], new Vector3[_points.Length] };
            for (int vertex = 0; vertex < _fine.Length; vertex++)
            {
                if (_areas[vertex] == 0f) continue;
                var binding = _bindings[vertex];
                for (int attribute = 0; attribute < 3; attribute++)
                {
                    var weighted = (fine[attribute][vertex] - binding.Blend(coarse[attribute])) * _areas[vertex];
                    residual[attribute][binding.A] += weighted * binding.Weights.x;
                    residual[attribute][binding.B] += weighted * binding.Weights.y;
                    residual[attribute][binding.C] += weighted * binding.Weights.z;
                }
            }
            for (int vertex = 0; vertex < _points.Length; vertex++)
            {
                if (_mass[vertex] == 0f) continue;
                for (int attribute = 0; attribute < 3; attribute++) coarse[attribute][vertex] += residual[attribute][vertex] / _mass[vertex];
            }
            var result = MeshSourceView.ExtractSparse(coarse[0], coarse[1], coarse[2]);
            result.FrameWeight = reduced.FrameWeight;
            return result;
        }

        private void BindIsland(List<int> vertices, int[] triangles, Vector3[][] source, Vector3[][] target)
        {
            if (triangles.Length == 0)
            {
                foreach (int vertex in vertices) _areas[vertex] = 0f;
                return;
            }
            var queries = new Vector3[vertices.Count];
            for (int index = 0; index < queries.Length; index++) queries[index] = _fine[vertices[index]];
            var bindings = SurfaceTransfer.Bind(_points, triangles, queries);
            if (source.Length > 0)
            {
                var islandTarget = new Vector3[target.Length][];
                for (int pose = 0; pose < target.Length; pose++)
                {
                    islandTarget[pose] = new Vector3[queries.Length];
                    for (int index = 0; index < queries.Length; index++) islandTarget[pose][index] = target[pose][vertices[index]];
                }
                bindings = new SurfacePoseBinding(_points, Array.Empty<Vector3>(), triangles, source, islandTarget).Bind(queries, bindings);
            }
            for (int index = 0; index < queries.Length; index++)
            {
                var binding = bindings[index];
                _bindings[vertices[index]] = binding;
                if (binding.Distance > _deviations[Key(binding.A, binding.B, binding.C)]) _areas[vertices[index]] = 0f;
            }
        }

        private static void Poses(CompiledPartGeometry detailed, CompiledPartGeometry reduced, out Vector3[][] source, out Vector3[][] target)
        {
            var sources = new List<Vector3[]>();
            var targets = new List<Vector3[]>();
            int fineCount = detailed.SourceMesh.vertexCount, coarseCount = reduced.SourceMesh.vertexCount;
            foreach (var channel in reduced.Channels)
            {
                if (!channel.IsLive || !channel.HasNonEmptyFrame) continue;
                var match = detailed.Channels.Find(candidate => candidate.IsLive && candidate.HasNonEmptyFrame
                    && string.Equals(candidate.Name, channel.Name, StringComparison.Ordinal)
                    && string.Equals(candidate.BodyDefinitionId, channel.BodyDefinitionId, StringComparison.Ordinal));
                if (match == null) continue;
                var pose = new Vector3[coarseCount];
                CharacterLidGeometry.Read(channel, pose, new Vector3[coarseCount], new Vector3[coarseCount]);
                sources.Add(pose);
                pose = new Vector3[fineCount];
                CharacterLidGeometry.Read(match, pose, new Vector3[fineCount], new Vector3[fineCount]);
                targets.Add(pose);
            }
            source = sources.ToArray();
            target = targets.ToArray();
        }

        private static Dictionary<(int, int, int), float> Deviations(Vector3[] fine, int[] fineTriangles, Vector3[] points, int[] triangles)
        {
            var samples = new Vector3[triangles.Length / 3 * 7];
            for (int triangle = 0; triangle < triangles.Length; triangle += 3)
            {
                Vector3 a = points[triangles[triangle]], b = points[triangles[triangle + 1]], c = points[triangles[triangle + 2]];
                int first = triangle / 3 * 7;
                samples[first] = a;
                samples[first + 1] = b;
                samples[first + 2] = c;
                samples[first + 3] = (a + b) * .5f;
                samples[first + 4] = (b + c) * .5f;
                samples[first + 5] = (c + a) * .5f;
                samples[first + 6] = (a + b + c) / 3f;
            }
            var distances = SurfaceTransfer.Bind(fine, fineTriangles, samples);
            var deviations = new Dictionary<(int, int, int), float>();
            for (int triangle = 0; triangle < triangles.Length; triangle += 3)
            {
                Vector3 a = points[triangles[triangle]], b = points[triangles[triangle + 1]], c = points[triangles[triangle + 2]];
                float deviation = 1e-5f * Mathf.Sqrt(Mathf.Max((b - a).sqrMagnitude, Mathf.Max((c - b).sqrMagnitude, (a - c).sqrMagnitude)));
                int first = triangle / 3 * 7;
                for (int sample = 0; sample < 7; sample++) deviation = Mathf.Max(deviation, distances[first + sample].Distance);
                var key = Key(triangles[triangle], triangles[triangle + 1], triangles[triangle + 2]);
                deviations[key] = deviations.TryGetValue(key, out float shared) ? Mathf.Max(shared, deviation) : deviation;
            }
            return deviations;
        }

        private static (int, int, int) Key(int a, int b, int c)
        {
            if (a > b) (a, b) = (b, a);
            if (b > c) (b, c) = (c, b);
            if (a > b) (a, b) = (b, a);
            return (a, b, c);
        }

        private static int[] IslandTriangles(Vector3[] points, int[] triangles, int[] islands, int island)
        {
            var result = new List<int>();
            for (int triangle = 0; triangle < triangles.Length; triangle += 3)
            {
                int a = triangles[triangle], b = triangles[triangle + 1], c = triangles[triangle + 2];
                if (islands[a] != island && islands[b] != island && islands[c] != island) continue;
                if (Vector3.Cross(points[b] - points[a], points[c] - points[a]).sqrMagnitude < 1e-20f) continue;
                result.Add(a);
                result.Add(b);
                result.Add(c);
            }
            return result.ToArray();
        }

        private static int[] Islands(Vector3[] vertices, int[] triangles)
        {
            var parent = new int[vertices.Length];
            for (int vertex = 0; vertex < parent.Length; vertex++) parent[vertex] = vertex;
            int Root(int vertex)
            {
                while (parent[vertex] != vertex) vertex = parent[vertex] = parent[parent[vertex]];
                return vertex;
            }
            var welded = new Dictionary<Vector3, int>();
            for (int vertex = 0; vertex < vertices.Length; vertex++)
                if (welded.TryGetValue(vertices[vertex], out int first)) parent[Root(vertex)] = Root(first);
                else welded.Add(vertices[vertex], vertex);
            for (int triangle = 0; triangle < triangles.Length; triangle += 3)
            {
                parent[Root(triangles[triangle + 1])] = Root(triangles[triangle]);
                parent[Root(triangles[triangle + 2])] = Root(triangles[triangle]);
            }
            var islands = new int[vertices.Length];
            for (int vertex = 0; vertex < islands.Length; vertex++) islands[vertex] = Root(vertex);
            return islands;
        }

        private static float[] Areas(Vector3[] vertices, int[] triangles)
        {
            var areas = new float[vertices.Length];
            for (int triangle = 0; triangle < triangles.Length; triangle += 3)
            {
                int a = triangles[triangle], b = triangles[triangle + 1], c = triangles[triangle + 2];
                float share = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]).magnitude / 6f;
                areas[a] += share;
                areas[b] += share;
                areas[c] += share;
            }
            return areas;
        }
    }
}
