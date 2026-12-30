using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        readonly Dictionary<int, Vector3> _tuckNext = new Dictionary<int, Vector3>();
        readonly HashSet<int> _tuckSeen = new HashSet<int>(), _tuckDirty = new HashSet<int>();
        readonly List<Vector3> _tuckAsked = new List<Vector3>();

        int UpdateTuckPoints(FaceState state, Vector3[] vertices, List<int> moved, HashSet<int> smirked)
        {
            if (moved.Count == 0 && smirked.Count == 0) return 0;
            var tucks = state.Tucks;
            var tris = tucks.Triangles;
            if (tucks.TriStart == null) Adjacency(tucks, vertices.Length);
            int dirtyFrames = 0;
            var next = _tuckNext;
            var seen = _tuckSeen;
            var dirty = _tuckDirty;
            var asked = _tuckAsked;
            for (int f = 0; f < tucks.Frames.Length; f++)
            {
                var frame = tucks.Frames[f];
                dirty.Clear();
                foreach (int v in moved) dirty.Add(v);
                if (frame.Wink) foreach (int v in smirked) dirty.Add(v);
                var smirk = frame.Smirk;
                next.Clear();
                foreach (int v in dirty)
                {
                    var p = vertices[v] + state.Pressed[v] + (frame.Wink ? tucks.Smile[v] + (smirk != null ? 0.4f * smirk[v] : Vector3.zero) : Vector3.zero);
                    if (Same(p, frame.P[v])) continue;
                    if (frame.InShut[v]) { dirtyFrames |= 1 << f; break; }
                    next[v] = p;
                }
                if (next.Count == 0 || (dirtyFrames & (1 << f)) != 0) continue;
                asked.Clear();
                foreach (var edit in next)
                    if (frame.Candidate[edit.Key]) AskTuck(frame, asked, frame.P[edit.Key], edit.Value);
                seen.Clear();
                foreach (int v in next.Keys)
                    for (int i = tucks.TriStart[v]; i < tucks.TriStart[v + 1]; i++)
                    {
                        int k = tucks.TriList[i];
                        if (!seen.Add(k)) continue;
                        int a = tris[k], b = tris[k + 1], c = tris[k + 2];
                        if (!frame.Moves[tucks.Weld[a]] || !frame.Moves[tucks.Weld[b]] || !frame.Moves[tucks.Weld[c]]) continue;
                        AskTuck(frame, asked, (frame.P[a] + frame.P[b] + frame.P[c]) / 3f, (TuckAt(frame, next, a) + TuckAt(frame, next, b) + TuckAt(frame, next, c)) / 3f);
                    }
                if (asked.Count != 0)
                {
                    var behind = LidTucks.Probe(frame.P, frame.Shut, asked, tucks.Forward, tucks.Spacing, tucks.Reach, tucks.Margin);
                    for (int i = 0; i < behind.Length; i += 2) if (!Same(behind[i], behind[i + 1])) { dirtyFrames |= 1 << f; break; }
                }
                if ((dirtyFrames & (1 << f)) == 0)
                    foreach (var entry in next) frame.P[entry.Key] = entry.Value;
            }
            return dirtyFrames;
        }

        static Vector3 TuckAt(TuckFrame frame, Dictionary<int, Vector3> next, int v) => next.TryGetValue(v, out var q) ? q : frame.P[v];

        static void AskTuck(TuckFrame frame, List<Vector3> asked, Vector3 before, Vector3 after)
        {
            if (frame.CanReach(before) || frame.CanReach(after)) { asked.Add(before); asked.Add(after); }
        }

        static void Adjacency(TuckSet tucks, int count)
        {
            var tris = tucks.Triangles;
            var start = new int[count + 1];
            foreach (int v in tris) start[v + 1]++;
            for (int i = 0; i < count; i++) start[i + 1] += start[i];
            var list = new int[tris.Length];
            var fill = (int[])start.Clone();
            for (int k = 0; k < tris.Length; k += 3)
                for (int j = 0; j < 3; j++) list[fill[tris[k + j]]++] = k;
            tucks.TriStart = start;
            tucks.TriList = list;
        }
    }
}
