using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        readonly List<Vector3> _vertexScratch = new List<Vector3>();
        readonly List<int> _moved = new List<int>(), _touched = new List<int>(), _changed = new List<int>();
        readonly HashSet<int> _smirked = new HashSet<int>();
        readonly List<WeldChange> _weldChanges = new List<WeldChange>();
        Vector3[] _smirkScratch = Array.Empty<Vector3>();

        bool TryKeepLids(SharedLids lids, SkinnedMeshRenderer renderer, Mesh source, int headIndex, int vertexRevision, out bool reshaped)
        {
            reshaped = false;
            var state = lids.State;
            if (state == null || state.SourceFrames != FramesOf(source) || state.Correctives != CorrectiveSignature()) return false;
            EyesInMesh(source, headIndex, out var headToMesh, out var eyeL, out var eyeR, out var axis, out var up, out float spacing);
            if (!Same(headToMesh, state.HeadToMesh) || !Same(eyeL, state.EyeL) || !Same(eyeR, state.EyeR)) return false;
            if (!Same(state.Margin, GlassesMargin * spacing) || !Same(state.WinkSmile, WinkSmileAmount) || !Same(state.WinkOpen, WinkMouthOpen)) return false;
            var vertices = state.Vertices;
            if (lids.VertexRevision != vertexRevision)
            {
                if (source.vertexCount != vertices.Length) return false;
                if (state.Spare == null || state.Spare.Length != vertices.Length) state.Spare = new Vector3[vertices.Length];
                source.GetVertices(_vertexScratch);
                _vertexScratch.CopyTo(state.Spare);
                vertices = state.Spare;
            }
            var lenses = GlassesInMesh(renderer, source, vertices, headToMesh, eyeL, eyeR, spacing, null, _lensScratch);
            bool lensChanged = lenses.Count != state.Lenses.Length;
            for (int i = 0; !lensChanged && i < lenses.Count; i++) lensChanged = !Same(lenses[i], state.Lenses[i]);
            if (lensChanged)
            {
                if (lenses.Count == 0 || state.Lenses.Length == 0) return false;
                var forward = LensForward(axis, up, lenses, eyeL, eyeR);
                if (!Same(forward, state.Forward)) return false;
                var prepared = state.LensContacts?.For(_manager.Assembly.Current.GlassesDown, lenses);
                var lensIndex = prepared?.Index;
                if (lensIndex == null)
                {
                    lensIndex = state.ContactPose == null ? state.LensIndex : null;
                    if (lensIndex == null || !lensIndex.Refit(lenses)) lensIndex = new FaceTriangleIndex(lenses);
                }
                state.ContactPose = prepared;
                state.Lenses = lenses.ToArray();
                state.LensIndex = lensIndex;
            }
            if (!lensChanged && ReferenceEquals(vertices, state.Vertices)) return true;
            var moved = _moved;
            moved.Clear();
            if (!ReferenceEquals(vertices, state.Vertices))
                for (int v = 0; v < vertices.Length; v++) if (!Same(vertices[v], state.Vertices[v])) moved.Add(v);
            if (moved.Count == 0 && !lensChanged) return true;
            var contacts = state.ContactPose;
            var refitPoints = contacts != null ? state.LensContacts.ChangedPoints(vertices) : null;
            var tucks = state.Tucks;
            var weldChanges = _weldChanges;
            weldChanges.Clear();
            if (tucks == null) return false;
            bool sameWeld = moved.Count == 0 || WeldHolds(state, tucks.Weld, vertices, moved, weldChanges);
            bool retuck = !sameWeld;
            Vector3 middle = (eyeL + eyeR) * 0.5f;
            bool sideSwitched = false;
            foreach (int v in moved)
            {
                float side = Vector3.Dot(vertices[v] - middle, axis) > 0f ? 1f : 0f;
                if (side == state.RightSide[v]) continue;
                state.RightSide[v] = side;
                sideSwitched = retuck = true;
            }
            bool lensed = state.Lenses.Length > 0;
            if (lensed && (lensChanged || !All(moved, state.Still)))
            {
                Vector3[] pressed;
                if (contacts != null) pressed = contacts.Apply(state.LensContacts.Closure, vertices, state.Near, state, refitPoints);
                else
                {
                    pressed = (Vector3[])state.Closed.Clone();
                    PressBehind(vertices, pressed, state.Near, state.RightSide, lenses, state.Forward, state.Margin, out _, out _, state.LensIndex);
                }
                if (Replace(state.Pressed, pressed, null))
                {
                    retuck = reshaped = true;
                    for (int i = 0; i < 3; i++)
                        for (int v = 0; v < pressed.Length; v++)
                        {
                            state.Shapes[i].D[v] = pressed[v] * (state.Near[v] * SideOf(i, state.RightSide[v]));
                        }
                    state.MostPressed = 0f;
                    for (int v = 0; v < pressed.Length; v++)
                    {
                        state.Still[v] = Zero(state.Closed[v]) && Zero(pressed[v]);
                        state.MostPressed = Mathf.Max(state.MostPressed, pressed[v].magnitude);
                    }
                    lids.Measure = MeasureLids(lids.Frames, source, state.Shapes[0].D, _shapes.Where(s => s.Renderer == renderer && s.Name.StartsWith("EX_")).Select(s => s.Index));
                    _measures[source] = _measures[lids.Copy] = lids.Measure;
                    if (renderer == _lidRenderer) _lidMeasure = lids.Measure;
                }
            }
            if (sideSwitched)
                for (int i = 1; i < 3; i++)
                    foreach (int v in moved)
                        reshaped |= Set(state.Shapes[i].D, v, state.Pressed[v] * (state.Near[v] * SideOf(i, state.RightSide[v])));
            foreach (int v in moved) retuck |= state.Pressed[v].magnitude > 0.5f * state.MostPressed;

            foreach (var mid in state.Mids)
            {
                var shape = mid.Shape; var press = mid.Press;
                if (press == null || !(lensChanged || Any(moved, press.Moving))) continue;
                var values = contacts != null && lensChanged ? contacts.Apply(press, vertices, null, state, refitPoints)
                    : Repress(press, vertices, lensChanged ? null : moved, state.RightSide, state.Forward, state.Margin, state.LensIndex);
                reshaped |= Replace(shape.D, values, null);
            }

            var smirked = _smirked;
            smirked.Clear();
            if (state.HappyD != null && state.Smirks.Count > 0)
            {
                var ds = state.HappyD; var ns = state.HappyN; var ts = state.HappyT;
                float wh = state.HappyWeight;
                Vector3 center = middle;
                var touched = _touched;
                touched.Clear();
                foreach (int v in moved) if (!Zero(ds[v]) || !Zero(ns[v]) || !Zero(ts[v])) touched.Add(v);
                foreach (var smirk in state.Smirks)
                {
                    var shape = smirk.Shape; var press = smirk.Press; int side = smirk.Side, slot = smirk.Slot;
                    if (touched.Count == 0 && !lensChanged) break;
                    Vector3[] result = null;
                    if (press == null)
                    {
                        if (_smirkScratch.Length < shape.D.Length) _smirkScratch = new Vector3[shape.D.Length];
                        Array.Copy(shape.D, _smirkScratch, shape.D.Length);
                        result = _smirkScratch;
                    }
                    foreach (int v in touched)
                    {
                        float m = SmirkWeight(vertices[v] - center, axis, up, spacing, side, wh);
                        if (press != null) press.Before[v] = ds[v] * m; else result[v] = ds[v] * m;
                        reshaped |= Set(shape.N, v, ns[v] * m) | Set(shape.T, v, ts[v] * m);
                    }
                    if (press != null) result = contacts != null && lensChanged ? contacts.Apply(press, vertices, null, state, refitPoints)
                        : Repress(press, vertices, lensChanged ? null : touched, state.RightSide, state.Forward, state.Margin, state.LensIndex);
                    var replaced = _changed;
                    replaced.Clear();
                    reshaped |= Replace(shape.D, result, replaced);
                    foreach (int v in replaced) { tucks.Smirks[slot][v] = shape.D[v]; smirked.Add(v); }
                }
            }

            int dirtyFrames = retuck ? 15 : UpdateTuckPoints(state, vertices, moved, smirked);
            bool tucksChanged = false;
            if (dirtyFrames != 0)
            {
                state.Tucks = AddTucks(Update, source, vertices, state.Pressed, state.RightSide, eyeL, eyeR, spacing, state.Forward, tucks.Smirks, tucks.Smile, state.Zero, lids.Frames, tucks.Triangles, sameWeld ? tucks : null, dirtyFrames);
                if (!sameWeld) state.WeldIds = null;
                reshaped |= tucksChanged;
            }
            if (sameWeld && weldChanges.Count != 0) CommitWeld(state, weldChanges);
            Vector3 front = Vector3.Cross(axis, up);
            bool gapMoved = false;
            foreach (int v in moved)
                if (state.LidPoints[v] || (state.Reads[v] && (NearGap(state.GapCentres, state.Vertices[v], axis, front, spacing) || NearGap(state.GapCentres, vertices[v], axis, front, spacing)))) { gapMoved = true; break; }
            if (!ReferenceEquals(vertices, state.Vertices)) { state.Spare = state.Vertices; state.Vertices = vertices; }
            if (gapMoved) lids.Gap = CharacterLidGeometry.LidGap(vertices, state.Closed, state.Near, eyeL, eyeR, axis, up, spacing, false, state.GapReads, state.GapCentres);
            return true;

            void Update(string name, Vector3[] delta, Vector3[] normals, Vector3[] tangents)
            {
                var shape = state.Shapes.Find(candidate => candidate.Name == name);
                tucksChanged |= Replace(shape.D, delta, null);
            }
        }

        static float SideOf(int shape, float rightSide) => shape switch { 0 => 1f, 1 => rightSide, _ => 1f - rightSide };

        static bool Any(List<int> points, bool[] flags)
        {
            foreach (int v in points) if (flags[v]) return true;
            return false;
        }

        static bool All(List<int> points, bool[] flags)
        {
            foreach (int v in points) if (!flags[v]) return false;
            return true;
        }

        static bool NearGap(Vector3[] centres, Vector3 p, Vector3 axis, Vector3 front, float spacing)
        {
            foreach (var u in centres)
                if (Mathf.Abs(Vector3.Dot(p - u, axis)) <= 0.06f * spacing && Mathf.Abs(Vector3.Dot(p - u, front)) <= 0.06f * spacing) return true;
            return false;
        }
    }
}
