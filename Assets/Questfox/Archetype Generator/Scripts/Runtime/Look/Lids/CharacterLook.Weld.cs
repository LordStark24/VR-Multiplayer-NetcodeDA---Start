using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        readonly HashSet<int> _weldMoved = new HashSet<int>(), _weldClasses = new HashSet<int>();
        readonly HashSet<Vector3> _weldLanding = new HashSet<Vector3>();

        bool WeldHolds(FaceState state, int[] weld, Vector3[] vertices, List<int> moved, List<WeldChange> changes)
        {
            if (state.WeldIds == null)
            {
                state.WeldIds = new Dictionary<Vector3, int>();
                int count = 0;
                for (int v = 0; v < weld.Length; v++) { state.WeldIds[state.Vertices[v]] = weld[v]; count = Math.Max(count, weld[v] + 1); }
                state.ClassStart = new int[count + 1];
                foreach (int id in weld) state.ClassStart[id + 1]++;
                for (int i = 0; i < count; i++) state.ClassStart[i + 1] += state.ClassStart[i];
                state.ClassMembers = new int[weld.Length];
                var fill = (int[])state.ClassStart.Clone();
                for (int v = 0; v < weld.Length; v++) state.ClassMembers[fill[weld[v]]++] = v;
            }
            var isMoved = _weldMoved;
            isMoved.Clear();
            foreach (int v in moved) isMoved.Add(v);
            var classes = _weldClasses;
            classes.Clear();
            foreach (int v in moved)
            {
                int id = weld[v];
                if (!classes.Add(id)) continue;
                for (int i = state.ClassStart[id]; i < state.ClassStart[id + 1]; i++)
                {
                    int member = state.ClassMembers[i];
                    if (!isMoved.Contains(member) || !vertices[member].Equals(vertices[v])) return false;
                }
                var change = new WeldChange(state.Vertices[v], vertices[v], id);
                changes.Add(change);
            }
            var landing = _weldLanding;
            landing.Clear();
            foreach (var change in changes)
            {
                if (!landing.Add(change.New)) return false;
                if (state.WeldIds.TryGetValue(change.New, out int other) && other != change.Id && !classes.Contains(other)) return false;
            }
            return true;
        }

        static void CommitWeld(FaceState state, List<WeldChange> changes)
        {
            foreach (var change in changes) state.WeldIds.Remove(change.Old);
            foreach (var change in changes) state.WeldIds[change.New] = change.Id;
        }
    }
}
