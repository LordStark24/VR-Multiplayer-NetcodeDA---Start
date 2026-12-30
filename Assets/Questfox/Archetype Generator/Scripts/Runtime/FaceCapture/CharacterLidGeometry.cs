using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class CharacterLidGeometry
    {
        public const string BlinkSourcePrefix = "QFS.BlinkSource.";
        // The female head's own blink, one shape per eye, with its halfway shape and a corrective per eye customization.
        public const string OwnBlinkPrefix = "Lid_Blink_";
        public const string OwnBlinkMiddlePrefix = "Lid_BlinkMid_";
        public const string LeftSide = "L";
        public const string RightSide = "R";

        public static int MaxFrame(PartMorphChannel channel)
        {
            int best = 0;
            for (int frame = 1; frame < channel.Frames.Count; frame++)
                if (channel.Frames[frame].FrameWeight > channel.Frames[best].FrameWeight) best = frame;
            return best;
        }

        public static void Read(PartMorphChannel channel, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            if (channel == null) throw new ArgumentNullException(nameof(channel));
            if (channel.Frames.Count == 0) throw new ArgumentException("Morph channel has no frames", nameof(channel));
            int frame = MaxFrame(channel);
            SurfaceTransfer.Dense(channel.Frames[frame], positions, normals, tangents);
            float weight = channel.Frames[frame].FrameWeight;
            if (weight <= 0f)
            {
                Array.Clear(positions, 0, positions.Length);
                Array.Clear(normals, 0, normals.Length);
                Array.Clear(tangents, 0, tangents.Length);
                return;
            }
            float scale = 100f / weight;
            for (int vertex = 0; vertex < positions.Length; vertex++)
            {
                positions[vertex] *= scale;
                normals[vertex] *= scale;
                tangents[vertex] *= scale;
            }
        }

        public static bool HasOwnBlink(CompiledPartGeometry geometry) =>
            Held(geometry.FindChannel(OwnBlinkPrefix + LeftSide)) && Held(geometry.FindChannel(OwnBlinkPrefix + RightSide));

        private static bool Held(PartMorphChannel channel) => channel != null && channel.HasNonEmptyFrame;

        public static float LidGap(Vector3[] vertices, Vector3[] closed, float[] near, Vector3 eyeLeft, Vector3 eyeRight,
            Vector3 axis, Vector3 up, float spacing, bool lowerBelowEye = false, int[] reads = null, Vector3[] centres = null)
        {
            float max = 0f;
            for (int vertex = 0; vertex < vertices.Length; vertex++) max = Mathf.Max(max, (closed[vertex] * near[vertex]).sqrMagnitude);
            if (max <= 0f) return float.NaN;
            int pointCount = reads != null ? reads.Length : vertices.Length;
            Vector3 forward = Vector3.Cross(axis, up);
            float sum = 0f;
            int eyes = 0, side = -1;
            foreach (var eye in new[] { eyeLeft, eyeRight })
            {
                side++;
                if (centres != null) centres[side] = new Vector3(float.NaN, float.NaN, float.NaN);
                Vector3 centre = Vector3.zero;
                float travel = 0f;
                int used = 0;
                for (int point = 0; point < pointCount; point++)
                {
                    int vertex = reads != null ? reads[point] : point;
                    Vector3 delta = closed[vertex] * near[vertex];
                    if (delta.sqrMagnitude < 0.5f * max || (vertices[vertex] - eye).sqrMagnitude > 0.25f * spacing * spacing) continue;
                    centre += vertices[vertex];
                    travel -= Vector3.Dot(delta, up);
                    used++;
                }
                if (used == 0 || travel <= 0f) continue;
                centre /= used;
                travel /= used;
                if (centres != null) centres[side] = centre;
                float lower = float.NegativeInfinity;
                for (int point = 0; point < pointCount; point++)
                {
                    int vertex = reads != null ? reads[point] : point;
                    Vector3 offset = vertices[vertex] - centre;
                    if (near[vertex] < 0.5f || closed[vertex].sqrMagnitude > 0.01f * max) continue;
                    if (lowerBelowEye && Vector3.Dot(vertices[vertex] - eye, up) > 0f) continue;
                    if (Mathf.Abs(Vector3.Dot(offset, axis)) > 0.06f * spacing || Mathf.Abs(Vector3.Dot(offset, forward)) > 0.06f * spacing) continue;
                    float y = Vector3.Dot(offset, up);
                    if (y < 0f && y > lower) lower = y;
                }
                if (float.IsNegativeInfinity(lower)) continue;
                sum += -lower / travel;
                eyes++;
            }
            return eyes > 0 ? sum / eyes : float.NaN;
        }

        public static int[] GapReads(Vector3[] closed, float[] near)
        {
            var reads = new List<int>();
            float max = 0f;
            for (int vertex = 0; vertex < closed.Length; vertex++) max = Mathf.Max(max, (closed[vertex] * near[vertex]).sqrMagnitude);
            if (max <= 0f) return reads.ToArray();
            for (int vertex = 0; vertex < closed.Length; vertex++)
                if ((closed[vertex] * near[vertex]).sqrMagnitude >= 0.5f * max || (near[vertex] >= 0.5f && closed[vertex].sqrMagnitude <= 0.01f * max)) reads.Add(vertex);
            return reads.ToArray();
        }

        public static float[] NearEyes(Vector3[] vertices, Vector3 eyeLeft, Vector3 eyeRight, Vector3 axis, Vector3 up, float spacing,
            out float[] rightSide)
        {
            var near = new float[vertices.Length];
            rightSide = new float[vertices.Length];
            for (int vertex = 0; vertex < vertices.Length; vertex++)
            {
                float mask = 0f;
                for (int side = 0; side < 2; side++)
                {
                    var eye = side == 0 ? eyeLeft : eyeRight;
                    Vector3 offset = vertices[vertex] - eye;
                    float x = Vector3.Dot(offset, axis) / (0.42f * spacing), y = Vector3.Dot(offset, up) / (0.3f * spacing);
                    mask = Mathf.Max(mask, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 1f, Mathf.Sqrt(x * x + y * y))));
                }
                near[vertex] = mask;
                rightSide[vertex] = Vector3.Dot(vertices[vertex] - (eyeLeft + eyeRight) * 0.5f, axis) > 0f ? 1f : 0f;
            }
            return near;
        }

        public static bool BuildSource(Vector3[] vertices, PartMorphChannel sleepy, PartMorphChannel relaxed,
            Vector3 eyeLeft, Vector3 eyeRight, Vector3 up, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            int count = vertices.Length;
            if (positions.Length != count || normals.Length != count || tangents.Length != count)
                throw new ArgumentException("Lid displacement buffers must match the vertex count");
            float spacing = Vector3.Distance(eyeLeft, eyeRight);
            if (spacing <= 0f) return false;
            Vector3 axis = (eyeRight - eyeLeft) / spacing;
            Vector3 planeUp = Vector3.ProjectOnPlane(up, axis).normalized;
            var closed = new Vector3[count];
            var scratchPositions = new Vector3[count];
            var scratchNormals = new Vector3[count];
            var scratchTangents = new Vector3[count];
            if (!Accumulate(sleepy, 1.2f, closed, scratchPositions, scratchNormals, scratchTangents)) return false;
            if (!Accumulate(relaxed, 1f, closed, scratchPositions, scratchNormals, scratchTangents)) return false;
            var near = NearEyes(vertices, eyeLeft, eyeRight, axis, planeUp, spacing, out _);
            bool any = false;
            for (int vertex = 0; vertex < count; vertex++)
            {
                positions[vertex] = closed[vertex] * near[vertex];
                normals[vertex] = Vector3.zero;
                tangents[vertex] = Vector3.zero;
                if (positions[vertex].sqrMagnitude > 0f) any = true;
            }
            return any;
        }

        private static bool Accumulate(PartMorphChannel channel, float weight, Vector3[] sum, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            if (channel == null || !channel.HasNonEmptyFrame || channel.Frames.Count == 0) return false;
            int frame = MaxFrame(channel);
            float frameWeight = channel.Frames[frame].FrameWeight;
            if (frameWeight <= 0f) return false;
            SurfaceTransfer.Dense(channel.Frames[frame], positions, normals, tangents);
            float scale = weight * 100f / frameWeight;
            for (int vertex = 0; vertex < sum.Length; vertex++) sum[vertex] += positions[vertex] * scale;
            return true;
        }

        internal static Vector3[] ClosedTargetCorrection(Vector3[] neutral, Vector3[] closed, int[] triangles, Vector3[] source)
        {
            var result = new Vector3[neutral.Length];
            var ids = new int[neutral.Length];
            var weld = new Dictionary<Vector3Int, int>();
            var vertices = new Dictionary<int, int>();
            for (int vertex = 0; vertex < neutral.Length; vertex++)
            {
                var key = Vector3Int.RoundToInt(neutral[vertex] * 100000f);
                if (!weld.TryGetValue(key, out int id)) weld.Add(key, id = weld.Count);
                ids[vertex] = id;
                vertices[id] = vertex;
            }
            var edges = new Dictionary<Vector2Int, int>();
            for (int triangle = 0; triangle < triangles.Length; triangle += 3)
                for (int edge = 0; edge < 3; edge++)
                {
                    int a = ids[triangles[triangle + edge]], b = ids[triangles[triangle + (edge + 1) % 3]];
                    if (a == b) continue;
                    var key = new Vector2Int(Math.Min(a, b), Math.Max(a, b));
                    edges.TryGetValue(key, out int count);
                    edges[key] = count + 1;
                }
            var neighbours = new Dictionary<int, List<int>>();
            foreach (var edge in edges)
                if (edge.Value == 1)
                {
                    if (!neighbours.TryGetValue(edge.Key.x, out var a)) neighbours.Add(edge.Key.x, a = new List<int>());
                    if (!neighbours.TryGetValue(edge.Key.y, out var b)) neighbours.Add(edge.Key.y, b = new List<int>());
                    a.Add(edge.Key.y);
                    b.Add(edge.Key.x);
                }
            var seen = new HashSet<int>();
            var rim = new List<int>();
            float best = 0f;
            foreach (int start in neighbours.Keys)
            {
                if (seen.Contains(start) || neighbours[start].Count != 2) continue;
                var loop = new List<int>();
                int previous = -1, current = start;
                while (seen.Add(current))
                {
                    loop.Add(vertices[current]);
                    var next = neighbours[current];
                    if (next.Count != 2) break;
                    int following = next[0] == previous ? next[1] : next[0];
                    previous = current;
                    current = following;
                }
                if (current != start || loop.Count < 4) continue;
                float score = 0f;
                foreach (int vertex in loop) score += source[vertex].sqrMagnitude;
                if (score <= best) continue;
                best = score;
                rim = loop;
            }
            if (rim.Count == 0) return result;
            Vector3 centre = Vector3.zero, movement = Vector3.zero;
            foreach (int vertex in rim) { centre += neutral[vertex]; movement += source[vertex]; }
            centre /= rim.Count;
            if (movement.sqrMagnitude <= 1e-16f) return result;
            Vector3 up = -movement.normalized;
            var upper = new List<int>();
            var lower = new List<int>();
            foreach (int vertex in rim)
                if (Vector3.Dot(neutral[vertex] - centre, up) > 0f) upper.Add(vertex); else lower.Add(vertex);
            if (upper.Count == 0 || lower.Count < 2) return result;
            Vector3 lateral = Vector3.ProjectOnPlane(neutral[lower[0]] - centre, up).normalized;
            if (lateral.sqrMagnitude <= 1e-12f) return result;
            lower.Sort((a, b) => Vector3.Dot(neutral[a], lateral).CompareTo(Vector3.Dot(neutral[b], lateral)));
            foreach (int vertex in upper)
            {
                float x = Vector3.Dot(neutral[vertex], lateral);
                int right = 1;
                while (right < lower.Count - 1 && Vector3.Dot(neutral[lower[right]], lateral) < x) right++;
                int a = lower[right - 1], b = lower[right];
                float xa = Vector3.Dot(neutral[a], lateral), xb = Vector3.Dot(neutral[b], lateral);
                float blend = xb == xa ? 0f : Mathf.Clamp01((x - xa) / (xb - xa));
                result[vertex] = Vector3.LerpUnclamped(closed[a], closed[b], blend) - closed[vertex];
            }
            var byWeld = new Dictionary<int, Vector3>();
            foreach (int vertex in upper) byWeld[ids[vertex]] = result[vertex];
            for (int vertex = 0; vertex < result.Length; vertex++)
            {
                if (byWeld.TryGetValue(ids[vertex], out var exact)) { result[vertex] = exact; continue; }
                if (source[vertex].sqrMagnitude <= 1e-16f) continue;
                int nearest = upper[0];
                float distance = float.PositiveInfinity;
                foreach (int candidate in upper)
                {
                    float next = (neutral[vertex] - neutral[candidate]).sqrMagnitude;
                    if (next < distance) { distance = next; nearest = candidate; }
                }
                float scale = source[nearest].sqrMagnitude > 1e-16f ? Mathf.Clamp01(source[vertex].magnitude / source[nearest].magnitude) : 0f;
                result[vertex] = result[nearest] * scale;
            }
            return result;
        }

        public static float[][] ClosureSupport(CompiledPartGeometry geometry)
        {
            if (geometry == null) throw new ArgumentNullException(nameof(geometry));
            int count = geometry.SourceMesh.vertexCount;
            var support = new float[2][];
            for (int side = 0; side < 2; side++)
            {
                support[side] = new float[count];
                var channel = geometry.FindChannel(BlinkSourcePrefix + (side == 0 ? LeftSide : RightSide));
                if (channel == null || !channel.HasNonEmptyFrame) continue;
                var positions = new Vector3[count];
                Read(channel, positions, new Vector3[count], new Vector3[count]);
                float max = 0f;
                for (int vertex = 0; vertex < count; vertex++) max = Mathf.Max(max, positions[vertex].sqrMagnitude);
                if (max <= 0f) continue;
                float threshold = max * 1e-6f;
                for (int vertex = 0; vertex < count; vertex++) support[side][vertex] = positions[vertex].sqrMagnitude > threshold ? 1f : 0f;
            }
            return support;
        }
    }
}
