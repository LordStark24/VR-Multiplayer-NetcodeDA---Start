using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class LensContactPose
        {
            internal readonly FaceTriangleIndex Index;
            readonly Dictionary<PressRecord, PressCorrection[]> corrections = new Dictionary<PressRecord, PressCorrection[]>();

            internal LensContactPose(PreparedLensContacts contacts, List<Vector3> lenses)
            {
                Index = new FaceTriangleIndex(lenses);
                var vertices = contacts.Basis;
                int n = vertices.Length;
                var pressed = new Vector3[n]; var output = new Vector3[n]; var shares = new float[n]; var moving = new bool[n];
                foreach (var record in contacts.Moving.Keys)
                {
                    var before = contacts.Before[record];
                    Array.Copy(before, output, n);
                    Index.Press(vertices, output, record == contacts.Closure ? contacts.Near : null, contacts.RightSide, contacts.Forward, contacts.Margin, shares, moving, pressed, out _, out _);
                    var changes = new List<PressCorrection>();
                    for (int v = 0; v < n; v++)
                    {
                        if (shares[v] == 1f && Same(pressed[v], before[v])) continue;
                        var correction = new PressCorrection(v, pressed[v], shares[v]);
                        changes.Add(correction);
                    }
                    corrections.Add(record, changes.ToArray());
                }
            }

            internal Vector3[] Apply(PressRecord record, Vector3[] vertices, float[] weight, FaceState state, List<int> changed)
            {
                Array.Copy(record.Before, record.Pressed, vertices.Length);
                Array.Copy(state.LensContacts.Moving[record], record.Moving, vertices.Length);
                Array.Fill(record.Share, 1f);
                foreach (var c in corrections[record]) { record.Pressed[c.Vertex] = c.Pressed; record.Share[c.Vertex] = c.Share; }
                if (changed.Count != 0)
                {
                    Func<Vector3, Vector3, float, float> first = Index.First;
                    foreach (int v in changed)
                    {
                        var delta = record.Before[v]; float w = weight == null ? 1f : weight[v];
                        record.Moving[v] = PressPoint(vertices[v], ref delta, w, state.Forward, state.Margin, first, out _, out _);
                        record.Pressed[v] = delta;
                        record.Share[v] = record.Moving[v] ? ShareOf(vertices[v], delta, w, state.Forward, state.Margin, first) : 1f;
                    }
                }
                return SideLimited(record, state.RightSide);
            }
        }
    }
}
