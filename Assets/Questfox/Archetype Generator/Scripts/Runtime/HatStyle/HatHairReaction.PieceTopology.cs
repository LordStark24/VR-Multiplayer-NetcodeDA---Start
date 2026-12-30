using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        internal sealed class PieceTopology
        {
            internal readonly Vector3[] Points;
            internal readonly List<Vector3> Samples;
            internal readonly int2[] Edges;
            internal readonly int[] Starts, Neighbours;
            internal readonly float[] Heights;
            internal readonly Vector3 Root, Tip;
            internal readonly float RootHeight, Drop, Width;

            PieceTopology(List<Vector3> points, List<int2> edges, float[] scalp, Vector3 pivot)
            {
                Points = points.ToArray(); Edges = edges.ToArray(); Samples = new List<Vector3>();
                for (int i = 0, stride = Math.Max(1, Points.Length / CaseSamples); i < Points.Length; i += stride) Samples.Add(Points[i]);
                Starts = new int[Points.Length + 1];
                foreach (var e in Edges) { Starts[e.x + 1]++; Starts[e.y + 1]++; }
                for (int i = 0; i < Points.Length; i++) Starts[i + 1] += Starts[i];
                Neighbours = new int[Starts[Points.Length]];
                var at = (int[])Starts.Clone();
                foreach (var e in Edges) { Neighbours[at[e.x]++] = e.y; Neighbours[at[e.y]++] = e.x; }
                Heights = new float[Samples.Count];
                if (Samples.Count == 0) return;
                var order = new int[Samples.Count];
                for (int k = 0; k < Samples.Count; k++) { Heights[k] = HeightOver(Samples[k], pivot, scalp); order[k] = k; }
                Array.Sort((float[])Heights.Clone(), order);
                int n = Mathf.Max(1, (int)(RootShare * Samples.Count));
                for (int k = 0; k < n; k++) { Root += Samples[order[k]]; RootHeight += Heights[order[k]]; }
                Root /= n; RootHeight /= n;
                var distances = new float[Samples.Count];
                for (int k = 0; k < Samples.Count; k++) { distances[k] = -(Samples[k] - Root).sqrMagnitude; order[k] = k; }
                Array.Sort(distances, order);
                for (int k = 0; k < n; k++) Tip += Samples[order[k]];
                Tip /= n;
                var axis = Tip - Root; float length = axis.magnitude;
                axis = length > 1e-6f ? axis / length : Vector3.down;
                Drop = Vector3.Dot(Root - Tip, Vector3.up);
                for (int k = 0; k < Samples.Count; k++) { var d = Samples[k] - Root; distances[k] = (d - Vector3.Dot(d, axis) * axis).magnitude; }
                Array.Sort(distances);
                Width = 2f * distances[(int)(0.9f * (distances.Length - 1))];
            }

            internal static PieceTopology[] Build(Vector3[] points, int[] group, int count, List<int> pairs, float[] scalp, Vector3 pivot)
            {
                var local = new int[points.Length]; var members = new List<Vector3>[count]; var edges = new List<int2>[count];
                for (int g = 0; g < count; g++) { members[g] = new List<Vector3>(); edges[g] = new List<int2>(); }
                for (int i = 0; i < points.Length; i++) if (group[i] >= 0) { var m = members[group[i]]; local[i] = m.Count; m.Add(points[i]); }
                for (int i = 0; i < pairs.Count; i += 2) { int a = pairs[i], b = pairs[i + 1]; edges[group[a]].Add(new int2(local[a], local[b])); }
                var result = new PieceTopology[count];
                for (int g = 0; g < count; g++) result[g] = new PieceTopology(members[g], edges[g], scalp, pivot);
                return result;
            }
        }
    }
}
