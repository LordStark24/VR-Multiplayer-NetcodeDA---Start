using UnityEngine;
using Painter = QFS.HatStyleShapes.Painter;

namespace QFS
{
    // The small drawings on the hat style widget: each button shows what it does to the hat.
    internal static class HatStyleGlyphs
    {
        // A brimmed hat from the front: brim half-width bx, crown height cy, sitting on y.
        public static void FrontHat(Painter p, Vector2 bottom, float bx, float cy, Color color)
        {
            p.Fill(Painter.Ellipse(bottom, bx, Mathf.Max(bx * 0.14f, 1.2f)), color);
            p.Fill(new[] { bottom + new Vector2(-bx * .5f, 0f), bottom + new Vector2(bx * .5f, 0f), bottom + new Vector2(bx * .42f, cy * 1.6f), bottom + new Vector2(-bx * .42f, cy * 1.6f) }, color);
        }

        public static void SmallHat(Painter p, Vector2 center, float scale, Color color) => FrontHat(p, center + new Vector2(0f, -4f * scale), 13f * scale, 4f * scale, color);

        // A small hat from the front, as in the gizmo's size and width ends: k its size, wide its width, at the brim's middle.
        public static void HatIcon(Painter p, Vector2 at, float k, float wide, float alpha)
        {
            var color = new Color(1f, 1f, 1f, alpha);
            float sx = k * wide, sy = k;
            p.Fill(Painter.Ellipse(at, 12f * sx, 2.6f * sy, 0f, 32), color);
            var crown = new System.Collections.Generic.List<Vector2> { at + new Vector2(-7f * sx, 0.5f * sy), at + new Vector2(-6f * sx, 9f * sy) };
            // The crown's top bulges a little (a curve from one top corner to the other).
            for (int i = 1; i < 8; i++)
            {
                float t = i / 8f, u = 1f - t;
                var point = u * u * new Vector2(-6f, 9f) + 2f * u * t * new Vector2(0f, 11.5f) + t * t * new Vector2(6f, 9f);
                crown.Add(at + new Vector2(point.x * sx, point.y * sy));
            }
            crown.Add(at + new Vector2(6f * sx, 9f * sy));
            crown.Add(at + new Vector2(7f * sx, 0.5f * sy));
            p.Fill(crown, color);
        }

        // The depth slider's ends: the top of a head with the hat sitting high on it (high) or pulled down.
        public static void DepthIcon(Painter p, Vector2 at, bool high)
        {
            var dome = Painter.Arc(at + new Vector2(0f, -6f), 9f, 0f, 180f, 16);
            p.Fill(dome, new Color(1f, 1f, 1f, 0.35f));
            HatIcon(p, at + new Vector2(0f, high ? 6f : -1.5f), 0.72f, 1f, 0.85f);
        }

        // A small target, a ring with four ticks: re-center.
        public static void Target(Painter p, Vector2 center, Color color)
        {
            p.Circle(center, 3.8f, 1.5f, color);
            foreach (var d in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right })
                p.Line(center + d * 5f, center + d * 7.8f, 1.5f, color);
        }

        // A die, for rolling a new style when the panel's own dice picture isn't found.
        public static void Dice(Painter p, Vector2 center, float half, Color color)
        {
            var box = Painter.RoundRect(new Rect(center.x - half, center.y - half, half * 2f, half * 2f), half * .35f);
            p.Stroke(box, 1.8f, color, true);
            foreach (var spot in new[] { new Vector2(-.5f, .5f), new Vector2(0f, 0f), new Vector2(.5f, -.5f) })
                p.Disc(center + spot * half, half * .17f, color);
        }

        // A cross: close.
        public static void Cross(Painter p, Vector2 center, float half, Color color)
        {
            p.Line(center + new Vector2(-half, -half), center + new Vector2(half, half), 1.8f, color);
            p.Line(center + new Vector2(-half, half), center + new Vector2(half, -half), 1.8f, color);
        }

        // A padlock (UILockToggle), half its height: closed, filled, with the shackle down; open, an outline with the shackle
        // lifted out on the left.
        public static void Padlock(Painter p, Vector2 center, float half, bool closed, Color color)
        {
            float h = half, w = h * .72f, leg = h * .44f, top = center.y + h * .08f;
            var body = Painter.RoundRect(new Rect(center.x - w, center.y - h, 2f * w, h * 1.08f), h * .22f);
            if (closed) p.Fill(body, color);
            else p.Stroke(body, 1.4f, color, true);
            float lift = closed ? 0f : h * .26f, arcY = top + h * .48f + lift;
            var shackle = new System.Collections.Generic.List<Vector2> { new Vector2(center.x + leg, top) };
            shackle.AddRange(Painter.Arc(new Vector2(center.x, arcY), leg, 0f, 180f, 14));
            shackle.Add(new Vector2(center.x - leg, closed ? top : arcY - h * .22f));
            p.Stroke(shackle, 1.6f, color);
        }

        // A circular arrow: back to how it was made.
        public static void ResetAll(Painter p, Vector2 center, float radius, Color color)
        {
            var arc = Painter.Arc(center, radius * .75f, 110f, 400f, 24);
            p.Stroke(arc, 2f, color);
            var end = arc[arc.Count - 1];
            var dir = (end - arc[arc.Count - 2]).normalized;
            p.Triangle(end + dir * 1.5f, dir, 7f, color);
        }
    }
}
