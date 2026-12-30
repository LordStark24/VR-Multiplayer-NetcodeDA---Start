using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceMouthSurface
    {
        private const float SeamTolerance = 0.001f;
        private const float Margin = 0.015f;
        private const float JawTravelThreshold = 0.002f;
        private const float LipReach = 0.025f;
        private const float LipDepth = 0.02f;
        private const float LowerLipTravel = 0.005f;
        private const float UpperLipTravel = 0.002f;
        private const float PivotDepth = 0.08f;
        private const float BoundsPadding = 1e-5f;

        private static readonly string[] OpenPoses =
        {
            "jawOpen", "mouthFunnel", "mouthLowerDownLeft", "mouthLowerDownRight", "mouthUpperUpLeft", "mouthUpperUpRight",
            "EX_Happy", "EX_Fear", "EX_Surprised", "EX_Excited", "EX_Anger", "EX_Sad", "EX_Sleepy"
        };

        private readonly Vector3[] _rest;
        private readonly Vector3[] _open;
        private readonly int[] _triangles;
        private readonly FaceMouthFrame _frame;
        private readonly FaceMeshWeld _weld;
        private readonly FaceMouthCamera _camera;
        private readonly bool[] _interior;
        private readonly int[] _interiorVertices;
        private readonly int[] _loop;
        private readonly SurfaceBinding[] _upperLoop;
        private readonly SurfaceBinding[] _lowerLoop;
        private readonly int[] _upperLipTriangles;
        private readonly int[] _lowerLipTriangles;
        private readonly Vector2Int[] _upperLipEdges;
        private readonly Vector2Int[] _lowerLipEdges;

        internal FaceMouthSurface(FaceCaptureMeasure pose, FaceMouthFrame frame, Vector3[] open, FaceMouthSurface reference = null)
        {
            _rest = pose.Rest;
            _triangles = pose.Triangles;
            _frame = frame;
            _open = open;
            _weld = new FaceMeshWeld(_rest, _triangles);
            var jaw = JawExtent();
            _camera = new FaceMouthCamera(frame, _triangles, new Vector3(jaw.center.x, jaw.center.y, jaw.max.z), new Vector2(jaw.extents.x + Margin, jaw.extents.y + Margin), PivotDepth);

            var interior = InteriorTriangles(jaw);
            var seenAtRest = new bool[TriangleCount];
            foreach (var view in FaceMouthCamera.Views)
                foreach (int t in _camera.Render(_rest, view).Owner)
                    if (t >= 0) seenAtRest[t] = true;
            var enclosed = interior.Concat(BagTriangles(interior, seenAtRest, pose)).ToArray();
            if (enclosed.Length == 0) throw new InvalidOperationException("no mouth interior (teeth, tongue or mouth bag) lies behind the lips");
            _interior = new bool[TriangleCount];
            foreach (int t in enclosed) _interior[t] = true;
            _interiorVertices = Vertices(enclosed);

            if (reference == null)
            {
                _loop = InnerLipLoop(seenAtRest);
                float split = .5f * _loop.Max(Travel);
                _lowerLoop = _loop.Where(vertex => Travel(vertex) > split).Select(AtVertex).ToArray();
                _upperLoop = _loop.Where(vertex => Travel(vertex) <= split).Select(AtVertex).ToArray();
            }
            else
            {
                var skin = new List<int>();
                for (int t = 0; t < TriangleCount; t++)
                    if (IslandOf(t) == _weld.MainIsland)
                        for (int k = 0; k < 3; k++) skin.Add(_triangles[3 * t + k]);
                using var surface = SurfaceTransferSurface.Build(_open, skin.ToArray());
                _upperLoop = Project(reference._upperLoop);
                _lowerLoop = Project(reference._lowerLoop);
                _loop = _upperLoop.Concat(_lowerLoop).SelectMany(point => new[] { point.A, point.B, point.C }).Distinct().ToArray();

                SurfaceBinding[] Project(SurfaceBinding[] rim)
                {
                    var bindings = surface.Bind(rim.Select(point => point.Blend(reference._open)).ToArray(), false);
                    if (bindings.Any(point => point.Distance > LipReach)) throw new InvalidOperationException("the reduced mesh has no skin near the open lip contour");
                    return bindings;
                }
            }
            if (_upperLoop.Length < 2) throw new InvalidOperationException("the inner-lip contour has no upper lip that stays while jawOpen moves the lower lip");
            if (_lowerLoop.Length < 2) throw new InvalidOperationException("the inner-lip contour has no lower lip that jawOpen moves");
            _upperLipTriangles = LipTriangles(true, reference != null);
            _lowerLipTriangles = LipTriangles(false, reference != null);
            if (_upperLipTriangles.Length == 0 || _lowerLipTriangles.Length == 0) throw new InvalidOperationException("no lip surface borders the inner-lip contour");
            _upperLipEdges = Edges(_upperLipTriangles);
            _lowerLipEdges = Edges(_lowerLipTriangles);
        }

        private static SurfaceBinding AtVertex(int vertex) => new SurfaceBinding { A = vertex, B = vertex, C = vertex, Weights = Vector3.right };

        internal IReadOnlyList<int> LowerLipVertices => Vertices(_lowerLipTriangles);

        private int TriangleCount => _triangles.Length / 3;

        internal float Aperture(Vector3[] posed) => Mathf.Max(InteriorAperture(posed), ContourAperture(posed));

        internal float InteriorAperture(Vector3[] posed)
        {
            float worst = 0f;
            foreach (var view in FaceMouthCamera.Views)
            {
                int count = 0;
                foreach (int t in _camera.Render(posed, view, _interiorVertices).Owner) if (t >= 0 && _interior[t]) count++;
                worst = Mathf.Max(worst, FaceMouthCamera.Area(count));
            }
            return worst;
        }

        internal float ContourAperture(Vector3[] posed)
        {
            var front = FaceMouthCamera.Views[0];
            var upper = Chain(_upperLoop);
            var lower = Chain(_lowerLoop);
            float from = Mathf.Max(upper[0].x, lower[0].x), to = Mathf.Min(upper[upper.Length - 1].x, lower[lower.Length - 1].x);
            if (from >= to) throw new InvalidOperationException("the upper and lower inner-lip contours share no lateral span");
            var image = _camera.Render(posed, front, _loop);
            int open = 0;
            for (int column = image.FirstColumn; column < image.FirstColumn + image.Columns; column++)
            {
                float x = column * FaceMouthCamera.Cell - _camera.Half.x;
                if (x < from || x > to) continue;
                var top = Interpolate(upper, x);
                var bottom = Interpolate(lower, x);
                float seam = Mathf.Min(top.z, bottom.z) - SeamTolerance;
                for (int row = image.FirstRow; row < image.FirstRow + image.Rows; row++)
                {
                    float y = row * FaceMouthCamera.Cell - _camera.Half.y;
                    if (y <= bottom.y || y >= top.y) continue;
                    int index = image.Index(column, row);
                    if (image.Owner[index] < 0 || image.Depth[index] < seam) open++;
                }
            }
            return FaceMouthCamera.Area(open);

            Vector3[] Chain(SurfaceBinding[] vertices) => vertices.Select(Seam).OrderBy(point => point.x).ToArray();

            Vector3 Seam(SurfaceBinding vertex)
            {
                var point = _camera.Project(vertex.Blend(posed), front, out float depth);
                return new Vector3(point.x, point.y, depth);
            }
        }

        internal (int Count, float Depth) Crossings(Vector3[] posed)
        {
            var lower = Cross(posed, _lowerLipEdges, _upperLipTriangles);
            var upper = Cross(posed, _upperLipEdges, _lowerLipTriangles);
            return (lower.Count + upper.Count, Mathf.Max(lower.Depth, upper.Depth));
        }

        private Bounds JawExtent()
        {
            var moved = Enumerable.Range(0, _rest.Length).Where(i => _weld.Island[i] == _weld.MainIsland && Travel(i) > JawTravelThreshold).ToArray();
            if (moved.Length == 0) throw new InvalidOperationException("jawOpen moves no vertex of the head surface");
            var extent = new Bounds(_frame.Local(_rest[moved[0]]), Vector3.zero);
            foreach (int vertex in moved) extent.Encapsulate(_frame.Local(_rest[vertex]));
            return extent;
        }

        private int[] InteriorTriangles(Bounds jaw)
        {
            var islands = new bool[_weld.IslandCount];
            var centres = new Vector3[_weld.IslandCount];
            var counts = new int[_weld.IslandCount];
            for (int i = 0; i < _rest.Length; i++)
            {
                if (_weld.Island[i] < 0) continue;
                centres[_weld.Island[i]] += _rest[i];
                counts[_weld.Island[i]]++;
            }
            for (int island = 0; island < islands.Length; island++)
            {
                if (island == _weld.MainIsland || counts[island] == 0) continue;
                var centre = _frame.Local(centres[island] / counts[island]);
                bool insideMouthBox = centre.x >= jaw.min.x - Margin && centre.x <= jaw.max.x + Margin && centre.y >= jaw.min.y - Margin && centre.y <= jaw.max.y + Margin;
                islands[island] = insideMouthBox && centre.z < jaw.max.z;
            }
            return Enumerable.Range(0, TriangleCount).Where(t => islands[IslandOf(t)]).ToArray();
        }

        private int[] BagTriangles(int[] interior, bool[] seenAtRest, FaceCaptureMeasure pose)
        {
            var isInterior = new bool[TriangleCount];
            foreach (int t in interior) isInterior[t] = true;
            float interiorFront = Vertices(interior).Select(i => _frame.Local(_rest[i]).z).DefaultIfEmpty(float.NegativeInfinity).Max();

            var candidate = new bool[TriangleCount];
            foreach (string shape in OpenPoses)
            {
                if (!pose.Provides(shape)) continue;
                var posed = shape == "jawOpen" ? _open : pose.Bake(new Dictionary<string, float> { [shape] = 100f });
                foreach (var view in FaceMouthCamera.Views) MarkInsideInteriorWindow(_camera.Render(posed, view), isInterior, candidate);
            }

            return Enumerable.Range(0, TriangleCount).Where(IsBag).ToArray();

            bool IsBag(int t)
            {
                var centroid = (_rest[_triangles[3 * t]] + _rest[_triangles[3 * t + 1]] + _rest[_triangles[3 * t + 2]]) / 3f;
                bool behindTeethFront = _frame.Local(centroid).z < interiorFront;
                return candidate[t] && !seenAtRest[t] && !isInterior[t] && IslandOf(t) == _weld.MainIsland && behindTeethFront;
            }
        }

        private static void MarkInsideInteriorWindow(FaceMouthImage image, bool[] isInterior, bool[] candidate)
        {
            int pad = Mathf.CeilToInt(0.002f / FaceMouthCamera.Cell);
            int x0 = int.MaxValue, x1 = -1, y0 = int.MaxValue, y1 = -1;
            for (int i = 0; i < image.Owner.Length; i++)
            {
                int t = image.Owner[i];
                if (t < 0 || !isInterior[t]) continue;
                int x = i % image.Columns, y = i / image.Columns;
                x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            }
            if (x1 < 0) return;
            for (int y = Mathf.Max(0, y0 - pad); y <= Mathf.Min(image.Rows - 1, y1 + pad); y++)
                for (int x = Mathf.Max(0, x0 - pad); x <= Mathf.Min(image.Columns - 1, x1 + pad); x++)
                {
                    int t = image.Owner[y * image.Columns + x];
                    if (t >= 0) candidate[t] = true;
                }
        }

        private int[] InnerLipLoop(bool[] seenAtRest)
        {
            var neighbours = SeenBoundary(seenAtRest, out var vertexOf);
            int[] best = null;
            float bestTravel = 0f;
            var visited = new HashSet<int>();
            foreach (int start in neighbours.Keys)
            {
                if (visited.Contains(start)) continue;
                var component = Component(start);
                if (!component.All(id => neighbours[id].Count == 2)) continue;
                float travel = component.Max(id => Travel(vertexOf[id]));
                if (travel <= bestTravel) continue;
                bestTravel = travel;
                best = Order(component).Select(id => vertexOf[id]).ToArray();
            }
            if (best == null) throw new InvalidOperationException("no closed inner-lip contour separates the visible lips from the mouth interior");
            return best;

            List<int> Component(int start)
            {
                var stack = new Stack<int>();
                var members = new List<int>();
                stack.Push(start);
                visited.Add(start);
                while (stack.Count > 0)
                {
                    int id = stack.Pop();
                    members.Add(id);
                    foreach (int next in neighbours[id])
                        if (visited.Add(next)) stack.Push(next);
                }
                return members;
            }

            List<int> Order(List<int> component)
            {
                var ordered = new List<int> { component[0] };
                int previous = -1, current = component[0];
                while (ordered.Count < component.Count)
                {
                    int next = neighbours[current].First(id => id != previous);
                    ordered.Add(next);
                    previous = current;
                    current = next;
                }
                return ordered;
            }
        }

        private Dictionary<int, List<int>> SeenBoundary(bool[] seenAtRest, out Dictionary<int, int> vertexOf)
        {
            var edgeTriangles = new Dictionary<long, List<int>>();
            for (int t = 0; t < TriangleCount; t++)
            {
                if (IslandOf(t) != _weld.MainIsland) continue;
                for (int k = 0; k < 3; k++)
                {
                    int a = _weld.Id[_triangles[3 * t + k]], b = _weld.Id[_triangles[3 * t + (k + 1) % 3]];
                    long key = (long)Mathf.Min(a, b) << 32 | (uint)Mathf.Max(a, b);
                    if (!edgeTriangles.TryGetValue(key, out var list)) edgeTriangles[key] = list = new List<int>();
                    list.Add(t);
                }
            }

            vertexOf = new Dictionary<int, int>();
            for (int i = 0; i < _rest.Length; i++)
                if (_weld.Island[i] == _weld.MainIsland && !vertexOf.ContainsKey(_weld.Id[i])) vertexOf[_weld.Id[i]] = i;

            var neighbours = new Dictionary<int, List<int>>();
            foreach (var pair in edgeTriangles)
            {
                var faces = pair.Value;
                if (faces.Count != 2 || seenAtRest[faces[0]] == seenAtRest[faces[1]]) continue;
                int a = (int)(pair.Key >> 32), b = (int)(pair.Key & 0xffffffff);
                if (!_camera.InsideBox(_rest[vertexOf[a]]) || !_camera.InsideBox(_rest[vertexOf[b]])) continue;
                Link(a, b);
                Link(b, a);
            }
            return neighbours;

            void Link(int a, int b)
            {
                if (!neighbours.TryGetValue(a, out var list)) neighbours[a] = list = new List<int>();
                if (!list.Contains(b)) list.Add(b);
            }
        }

        private int[] LipTriangles(bool upper, bool reduced)
        {
            var loop = _upperLoop.Concat(_lowerLoop).Select(point => point.Blend(_rest)).ToArray();
            float loopBack = loop.Min(point => _frame.Local(point).z);
            float split = .5f * _lowerLoop.Max(point => (point.Blend(_rest) - point.Blend(_open)).magnitude);
            var lips = new List<int>();
            for (int t = 0; t < TriangleCount; t++)
            {
                if (IslandOf(t) != _weld.MainIsland) continue;
                int a = _triangles[3 * t], b = _triangles[3 * t + 1], c = _triangles[3 * t + 2];
                if (reduced)
                {
                    if (!NearLips(a) && !NearLips(b) && !NearLips(c)) continue;
                    if (upper == (Travel(a) + Travel(b) + Travel(c) <= 3f * split)) lips.Add(t);
                    continue;
                }
                if (!NearLips(a) || !NearLips(b) || !NearLips(c)) continue;
                bool lower = Travel(a) > LowerLipTravel && Travel(b) > LowerLipTravel && Travel(c) > LowerLipTravel;
                bool still = Travel(a) < UpperLipTravel && Travel(b) < UpperLipTravel && Travel(c) < UpperLipTravel;
                if (upper ? still : lower) lips.Add(t);
            }
            return lips.ToArray();

            bool NearLips(int i)
            {
                bool inFront = _frame.Local(_rest[i]).z > loopBack - LipDepth;
                return inFront && loop.Min(point => (point - _rest[i]).sqrMagnitude) < LipReach * LipReach;
            }
        }

        private (int Count, float Depth) Cross(Vector3[] posed, Vector2Int[] edges, int[] triangles)
        {
            var bounds = new Bounds[triangles.Length];
            for (int k = 0; k < triangles.Length; k++)
            {
                int t = triangles[k];
                Vector3 a = posed[_triangles[3 * t]], b = posed[_triangles[3 * t + 1]], c = posed[_triangles[3 * t + 2]];
                bounds[k] = Padded(Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)));
            }
            int count = 0;
            float depth = 0f;
            foreach (var edge in edges)
            {
                Vector3 p0 = posed[edge.x], p1 = posed[edge.y];
                var edgeBounds = Padded(Vector3.Min(p0, p1), Vector3.Max(p0, p1));
                for (int k = 0; k < triangles.Length; k++)
                {
                    if (!bounds[k].Intersects(edgeBounds)) continue;
                    int t = triangles[k];
                    int a = _triangles[3 * t], b = _triangles[3 * t + 1], c = _triangles[3 * t + 2];
                    if (SharesVertex(edge, a, b, c)) continue;
                    if (!Intersects(p0, p1, posed[a], posed[b], posed[c], out var normal)) continue;
                    count++;
                    float behind = Mathf.Max(-Vector3.Dot(p0 - posed[a], normal), -Vector3.Dot(p1 - posed[a], normal));
                    depth = Mathf.Max(depth, behind / normal.magnitude);
                }
            }
            return (count, depth * 1000f);
        }

        private static Bounds Padded(Vector3 min, Vector3 max)
        {
            var bounds = new Bounds();
            bounds.SetMinMax(min - Vector3.one * BoundsPadding, max + Vector3.one * BoundsPadding);
            return bounds;
        }

        private Vector2Int[] Edges(int[] triangles)
        {
            var edges = new HashSet<Vector2Int>();
            foreach (int t in triangles)
                for (int k = 0; k < 3; k++)
                {
                    int u = _triangles[3 * t + k], v = _triangles[3 * t + (k + 1) % 3];
                    edges.Add(new Vector2Int(Mathf.Min(u, v), Mathf.Max(u, v)));
                }
            return edges.ToArray();
        }

        private int[] Vertices(IEnumerable<int> triangles) => triangles.SelectMany(t => new[] { _triangles[3 * t], _triangles[3 * t + 1], _triangles[3 * t + 2] }).Distinct().ToArray();

        private bool SharesVertex(Vector2Int edge, int a, int b, int c)
        {
            int first = _weld.Id[edge.x], second = _weld.Id[edge.y];
            return Shared(a) || Shared(b) || Shared(c);

            bool Shared(int vertex) => _weld.Id[vertex] == first || _weld.Id[vertex] == second;
        }

        private static bool Intersects(Vector3 p0, Vector3 p1, Vector3 a, Vector3 b, Vector3 c, out Vector3 normal)
        {
            normal = Vector3.Cross(b - a, c - a);
            float d0 = Vector3.Dot(p0 - a, normal), d1 = Vector3.Dot(p1 - a, normal);
            if (d0 * d1 >= 0f) return false;
            var hit = p0 + (p1 - p0) * (d0 / (d0 - d1));
            return Vector3.Dot(Vector3.Cross(b - a, hit - a), normal) >= 0f
                   && Vector3.Dot(Vector3.Cross(c - b, hit - b), normal) >= 0f
                   && Vector3.Dot(Vector3.Cross(a - c, hit - c), normal) >= 0f;
        }

        private static Vector3 Interpolate(Vector3[] chain, float x)
        {
            if (x <= chain[0].x) return chain[0];
            for (int k = 1; k < chain.Length; k++)
            {
                if (x > chain[k].x) continue;
                float span = chain[k].x - chain[k - 1].x;
                return span <= 0f ? chain[k] : Vector3.Lerp(chain[k - 1], chain[k], (x - chain[k - 1].x) / span);
            }
            return chain[chain.Length - 1];
        }

        private float Travel(int vertex) => (_open[vertex] - _rest[vertex]).magnitude;

        private int IslandOf(int t) => _weld.Island[_triangles[3 * t]];
    }
}
