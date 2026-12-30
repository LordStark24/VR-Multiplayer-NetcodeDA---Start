using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    // A UI graphic drawn from code as soft-edged vector shapes (discs, rings, strokes, polygons), so the hat style
    // widget needs no texture assets and stays crisp at any UI scale. Paint is called whenever the graphic is dirtied;
    // coordinates are in the graphic's local units, (0, 0) at its pivot.
    internal class HatStyleShapes : MaskableGraphic
    {
        public Action<Painter> Paint;
        int _look = int.MinValue;

        internal void Show(int look)
        {
            if (look == _look) return;
            _look = look;
            SetVerticesDirty();
        }

        // Lets clicks through on the transparent corners of a round control.
        public Func<Vector2, bool> HitTest;

        public override bool Raycast(Vector2 screenPoint, Camera eventCamera)
        {
            if (!base.Raycast(screenPoint, eventCamera)) return false;
            if (HitTest == null) return true;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screenPoint, eventCamera, out var local);
            return HitTest(local);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (Paint == null) return;
            float scale = canvas != null ? canvas.scaleFactor : 1f;
            Paint(new Painter(vh, 1.1f / Mathf.Max(scale, 0.01f), color));
        }

        internal readonly struct Painter
        {
            private readonly VertexHelper _vh;
            // Width of the soft edge in local units (about one screen pixel).
            public readonly float Feather;
            private readonly Color _tint;
            // Drawings made at one size can be drawn bigger (the floating panel's icons): every point is multiplied by
            // this, and the soft edge stays about a pixel.
            private readonly float _scale;

            public Painter(VertexHelper vh, float feather, Color tint) : this(vh, feather, tint, 1f) { }

            private Painter(VertexHelper vh, float feather, Color tint, float scale) { _vh = vh; Feather = feather; _tint = tint; _scale = scale; }

            public Painter Scaled(float scale) => new Painter(_vh, Feather / Mathf.Max(scale, 0.01f), _tint, _scale * scale);

            private int Vertex(Vector2 position, Color color)
            {
                int index = _vh.currentVertCount;
                _vh.AddVert(position * _scale, color * _tint, Vector2.zero);
                return index;
            }

            private static Color Clear(Color color) { color.a = 0f; return color; }

            // A convex polygon, points in order (either winding).
            public void Fill(IReadOnlyList<Vector2> points, Color color)
            {
                int n = points.Count;
                if (n < 3 || color.a <= 0f) return;
                var center = Vector2.zero;
                foreach (var point in points) center += point;
                center /= n;
                int first = _vh.currentVertCount;
                int mid = Vertex(center, color);
                for (int i = 0; i < n; i++)
                {
                    var normal = VertexNormal(points, i, true, center);
                    Vertex(points[i] - normal * Feather * .5f, color);
                    Vertex(points[i] + normal * Feather * .5f, Clear(color));
                }
                for (int i = 0; i < n; i++)
                {
                    int inner = first + 1 + i * 2, outer = inner + 1;
                    int nextInner = first + 1 + (i + 1) % n * 2, nextOuter = nextInner + 1;
                    _vh.AddTriangle(mid, inner, nextInner);
                    _vh.AddTriangle(inner, outer, nextOuter);
                    _vh.AddTriangle(inner, nextOuter, nextInner);
                }
            }

            // A line through the points with soft edges; joins are mitred (limited, so sharp turns don't spike).
            public void Stroke(IReadOnlyList<Vector2> points, float width, Color color, bool closed = false)
            {
                int n = points.Count;
                if (n < 2 || color.a <= 0f) return;
                float half = Mathf.Max(width, Feather) * .5f;
                // Thin lines fade instead of thinning below a pixel.
                if (width < Feather) color.a *= width / Feather;
                int first = _vh.currentVertCount;
                for (int i = 0; i < n; i++)
                {
                    var normal = VertexNormal(points, i, closed, null);
                    var p = points[i];
                    Vertex(p + normal * (half + Feather * .5f), Clear(color));
                    Vertex(p + normal * Mathf.Max(half - Feather * .5f, 0f), color);
                    Vertex(p - normal * Mathf.Max(half - Feather * .5f, 0f), color);
                    Vertex(p - normal * (half + Feather * .5f), Clear(color));
                }
                int segments = closed ? n : n - 1;
                for (int i = 0; i < segments; i++)
                {
                    int a = first + i * 4, b = first + (i + 1) % n * 4;
                    for (int k = 0; k < 3; k++)
                    {
                        _vh.AddTriangle(a + k, a + k + 1, b + k + 1);
                        _vh.AddTriangle(a + k, b + k + 1, b + k);
                    }
                }
            }

            // Per-vertex normal of a path: the average of its two edges' normals, scaled for the mitre.
            private static Vector2 VertexNormal(IReadOnlyList<Vector2> points, int i, bool closed, Vector2? center)
            {
                int n = points.Count;
                bool hasPrev = closed || i > 0, hasNext = closed || i < n - 1;
                var prev = points[(i - 1 + n) % n];
                var next = points[(i + 1) % n];
                var p = points[i];
                Vector2 EdgeNormal(Vector2 from, Vector2 to)
                {
                    var d = (to - from).normalized;
                    return new Vector2(d.y, -d.x);
                }
                Vector2 normal;
                if (hasPrev && hasNext)
                {
                    var a = EdgeNormal(prev, p);
                    var b = EdgeNormal(p, next);
                    normal = (a + b).normalized;
                    float cos = Vector2.Dot(normal, a);
                    normal /= Mathf.Max(cos, .5f);
                }
                else normal = hasNext ? EdgeNormal(p, next) : EdgeNormal(prev, p);
                // For fills the normal must point away from the middle, whichever way the points wind.
                if (center.HasValue && Vector2.Dot(normal, p - center.Value) < 0f) normal = -normal;
                return normal;
            }

            public static List<Vector2> Ellipse(Vector2 center, float rx, float ry, float rotationDegrees = 0f, int segments = 48)
            {
                var points = new List<Vector2>(segments);
                float r = rotationDegrees * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
                for (int i = 0; i < segments; i++)
                {
                    float a = i * Mathf.PI * 2f / segments;
                    var local = new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
                    points.Add(center + new Vector2(local.x * c - local.y * s, local.x * s + local.y * c));
                }
                return points;
            }

            public static List<Vector2> Arc(Vector2 center, float radius, float fromDegrees, float toDegrees, int segments = 24)
            {
                var points = new List<Vector2>(segments + 1);
                for (int i = 0; i <= segments; i++)
                {
                    float a = Mathf.Lerp(fromDegrees, toDegrees, i / (float)segments) * Mathf.Deg2Rad;
                    points.Add(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
                }
                return points;
            }

            public static List<Vector2> RoundRect(Rect rect, float radius, int cornerSegments = 6)
            {
                radius = Mathf.Min(radius, rect.width * .5f, rect.height * .5f);
                var points = new List<Vector2>();
                // When the radius is half the height (a pill) or half the width, a side has no length and the next
                // corner starts where the last one ended: keep one point there. A repeated point has no edge direction,
                // so Fill's soft edge folds over itself and draws a sliver along the shape's middle two or three times.
                void Add(Vector2 point)
                {
                    if (points.Count == 0 || (point - points[points.Count - 1]).sqrMagnitude > 1e-6f) points.Add(point);
                }
                void Corner(Vector2 center, float from)
                {
                    for (int i = 0; i <= cornerSegments; i++)
                    {
                        float a = (from + 90f * i / cornerSegments) * Mathf.Deg2Rad;
                        Add(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
                    }
                }
                Corner(new Vector2(rect.xMax - radius, rect.yMax - radius), 0f);
                Corner(new Vector2(rect.xMin + radius, rect.yMax - radius), 90f);
                Corner(new Vector2(rect.xMin + radius, rect.yMin + radius), 180f);
                Corner(new Vector2(rect.xMax - radius, rect.yMin + radius), 270f);
                // The path is closed: the last corner can end on the first point too.
                if (points.Count > 1 && (points[0] - points[points.Count - 1]).sqrMagnitude <= 1e-6f) points.RemoveAt(points.Count - 1);
                return points;
            }

            public void Disc(Vector2 center, float radius, Color color) => Fill(Ellipse(center, radius, radius), color);
            public void Circle(Vector2 center, float radius, float width, Color color) => Stroke(Ellipse(center, radius, radius, 0f, 64), width, color, true);
            public void Line(Vector2 a, Vector2 b, float width, Color color) => Stroke(new[] { a, b }, width, color);

            // A chevron pointing along direction, its tip at center + direction * size / 2.
            public void Chevron(Vector2 center, Vector2 direction, float size, float width, Color color)
            {
                direction = direction.normalized;
                var side = new Vector2(-direction.y, direction.x);
                var tip = center + direction * size * .35f;
                Stroke(new[] { tip - direction * size * .45f + side * size * .45f, tip, tip - direction * size * .45f - side * size * .45f }, width, color);
            }

            public void Triangle(Vector2 center, Vector2 direction, float size, Color color)
            {
                direction = direction.normalized;
                var side = new Vector2(-direction.y, direction.x);
                Fill(new[] { center + direction * size * .5f, center - direction * size * .4f + side * size * .5f, center - direction * size * .4f - side * size * .5f }, color);
            }
        }
    }
}
