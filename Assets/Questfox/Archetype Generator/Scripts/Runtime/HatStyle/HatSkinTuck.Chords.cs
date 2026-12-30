using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal static partial class HatSkinTuck
    {
        const int ChordsMeasured = 64;

        static void KeepChords(MadeLimit made, List<Vector3> points, int[] triangles, int[] of)
        {
            var face = new Dictionary<int, int>();
            var corner = new Dictionary<int, int>();
            var kept = new List<Vector3>();
            var faces = new List<int>();
            for (int cell = 0; cell < of.Length; cell++)
            {
                if (of[cell] < 0) continue;
                if (!face.TryGetValue(of[cell], out int index))
                {
                    index = face.Count;
                    face.Add(of[cell], index);
                    for (int k = 0; k < 3; k++)
                    {
                        int point = triangles[of[cell] * 3 + k];
                        if (!corner.TryGetValue(point, out int at))
                        {
                            at = kept.Count;
                            corner.Add(point, at);
                            kept.Add(points[point]);
                        }
                        faces.Add(at);
                    }
                }
                of[cell] = index;
            }
            made.Points = kept.ToArray();
            made.Triangles = faces.ToArray();
            made.TriangleOf = of;
            made.Largest = Enumerable.Range(0, face.Count).OrderByDescending(index => LongestEdge(made.Points, made.Triangles, index)).Take(ChordsMeasured).ToArray();
        }

        static float LongestEdge(Vector3[] points, int[] triangles, int face)
        {
            Vector3 a = points[triangles[face * 3]], b = points[triangles[face * 3 + 1]], c = points[triangles[face * 3 + 2]];
            return Mathf.Max((b - a).sqrMagnitude, Mathf.Max((c - b).sqrMagnitude, (a - c).sqrMagnitude));
        }
    }
}
