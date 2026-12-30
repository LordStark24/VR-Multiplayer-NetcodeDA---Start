using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceMouthCamera
    {
        internal const float Cell = 0.00025f;

        internal static readonly FaceMouthView[] Views = { new FaceMouthView(0f, 0f), new FaceMouthView(30f, 0f), new FaceMouthView(-30f, 0f), new FaceMouthView(0f, 15f), new FaceMouthView(0f, -15f) };

        internal readonly Vector3 Right, Up, Forward, Pivot;
        internal readonly Vector2 Half;

        private readonly int[] _triangles;

        internal FaceMouthCamera(FaceMouthFrame frame, int[] triangles, Vector3 boxCentre, Vector2 boxHalf, float pivotDepth)
        {
            _triangles = triangles;
            Right = frame.Right;
            Up = frame.Up;
            Forward = frame.Forward;
            Pivot = frame.World(boxCentre) - Forward * pivotDepth;
            Half = boxHalf;
        }

        internal static float Area(int cells) => cells * Cell * Cell * 1e6f;

        internal Vector2 Project(Vector3 position, FaceMouthView view)
        {
            var rotation = view.Rotation(Up, Right);
            var offset = position - Pivot;
            return new Vector2(Vector3.Dot(offset, rotation * Right), Vector3.Dot(offset, rotation * Up));
        }

        internal Vector2 Project(Vector3 position, FaceMouthView view, out float depth)
        {
            depth = Vector3.Dot(position - Pivot, view.Rotation(Up, Right) * Forward);
            return Project(position, view);
        }

        internal bool InsideBox(Vector3 position)
        {
            var offset = position - Pivot;
            return Mathf.Abs(Vector3.Dot(offset, Right)) <= Half.x && Mathf.Abs(Vector3.Dot(offset, Up)) <= Half.y;
        }

        internal FaceMouthImage Render(Vector3[] vertices, FaceMouthView view) => Render(vertices, view, null);

        internal FaceMouthImage Render(Vector3[] vertices, FaceMouthView view, IReadOnlyList<int> focus)
        {
            var rotation = view.Rotation(Up, Right);
            Vector3 right = rotation * Right, up = rotation * Up, forward = rotation * Forward;
            var projected = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                var d = vertices[i] - Pivot;
                projected[i] = new Vector3((Vector3.Dot(d, right) + Half.x) / Cell, (Vector3.Dot(d, up) + Half.y) / Cell, Vector3.Dot(d, forward));
            }

            var window = Window(projected, focus);
            var image = new FaceMouthImage(window.xMin, window.yMin, Mathf.Max(0, window.width), Mathf.Max(0, window.height));
            for (int t = 0; t < _triangles.Length / 3; t++)
            {
                Vector3 a = projected[_triangles[3 * t]], b = projected[_triangles[3 * t + 1]], c = projected[_triangles[3 * t + 2]];
                int x0 = Mathf.Max(window.xMin, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Mathf.Min(window.xMax - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
                int y0 = Mathf.Max(window.yMin, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Mathf.Min(window.yMax - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
                if (x1 < x0 || y1 < y0) continue;
                float area = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
                if (Mathf.Abs(area) < 1e-9f) continue;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float w0 = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / area;
                        float w1 = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / area;
                        float w2 = 1f - w0 - w1;
                        if (w0 < 0f || w1 < 0f || w2 < 0f) continue;
                        float z = w0 * a.z + w1 * b.z + w2 * c.z;
                        int index = image.Index(x, y);
                        if (z <= image.Depth[index]) continue;
                        image.Depth[index] = z;
                        image.Owner[index] = t;
                    }
            }
            return image;
        }

        private RectInt Window(Vector3[] projected, IReadOnlyList<int> focus)
        {
            var full = new RectInt(0, 0, Mathf.CeilToInt(2f * Half.x / Cell) + 1, Mathf.CeilToInt(2f * Half.y / Cell) + 1);
            if (focus == null) return full;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            foreach (int vertex in focus)
            {
                var point = projected[vertex];
                minX = Mathf.Min(minX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxX = Mathf.Max(maxX, point.x);
                maxY = Mathf.Max(maxY, point.y);
            }
            int x0 = Mathf.Max(full.xMin, Mathf.FloorToInt(minX)), y0 = Mathf.Max(full.yMin, Mathf.FloorToInt(minY));
            int x1 = Mathf.Min(full.xMax - 1, Mathf.CeilToInt(maxX)), y1 = Mathf.Min(full.yMax - 1, Mathf.CeilToInt(maxY));
            return x1 < x0 || y1 < y0 ? new RectInt(0, 0, 0, 0) : new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }
    }
}
