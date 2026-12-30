using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        sealed class PreparedLensContacts
        {
            readonly Vector3[] basis;
            // The face as the lids were built, kept for poses made later: a hat drag moves the face's points, its sides
            // and each record's moves in place, and a pose is always worked out against the face as built.
            internal readonly float[] Near, RightSide;
            internal readonly Vector3 Forward;
            internal readonly float Margin;
            internal readonly Dictionary<PressRecord, Vector3[]> Before = new Dictionary<PressRecord, Vector3[]>();
            readonly List<int> changed = new List<int>();
            internal readonly PressRecord Closure;
            internal readonly Dictionary<PressRecord, bool[]> Moving = new Dictionary<PressRecord, bool[]>();
            internal readonly Dictionary<float, LensContactPose> Poses = new Dictionary<float, LensContactPose>();

            internal PreparedLensContacts(FaceState state)
            {
                basis = (Vector3[])state.Vertices.Clone(); int n = basis.Length;
                Closure = new PressRecord { Before = state.Closed, Pressed = new Vector3[n], Share = new float[n], Moving = new bool[n] };
                var moving = new bool[n];
                for (int i = 0; i < n; i++) moving[i] = !((state.Closed[i] * state.Near[i]).magnitude < 1e-6f || state.Near[i] < 1e-3f);
                Moving.Add(Closure, moving);
                foreach (var mid in state.Mids) Moving.Add(mid.Press, (bool[])mid.Press.Moving.Clone());
                foreach (var smirk in state.Smirks) Moving.Add(smirk.Press, (bool[])smirk.Press.Moving.Clone());
                Near = state.Near; RightSide = (float[])state.RightSide.Clone(); Forward = state.Forward; Margin = state.Margin;
                foreach (var record in Moving.Keys) Before.Add(record, (Vector3[])record.Before.Clone());
            }

            internal Vector3[] Basis => basis;

            internal List<int> ChangedPoints(Vector3[] vertices)
            {
                changed.Clear();
                for (int v = 0; v < basis.Length; v++) if (!Same(basis[v], vertices[v])) changed.Add(v);
                return changed;
            }

            // The pose for this glasses-down value, made the first time the glasses reach it (from the lenses as they
            // are then) and kept. Making all of them when the lids were built cost every hat change about 100 poses
            // per level of detail on the main thread (2026-12-04: 2 to 4 s on a fast PC, about 8 s on a slower one).
            internal LensContactPose For(float down, List<Vector3> lenses)
            {
                if (Poses.TryGetValue(down, out var pose) && pose.Index.Matches(lenses)) return pose;
                pose = new LensContactPose(this, lenses);
                Poses[down] = pose;
                return pose;
            }
        }
    }
}
