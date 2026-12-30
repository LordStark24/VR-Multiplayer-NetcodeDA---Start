using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        // ---------- the female eyelids (bodies without the rig's FM_EyeBlink) ----------
        // The female head's lids: its own blink (Lid_Blink_R + Lid_Blink_L, with a corrective per eye customization,
        // Lid_Blink_R+FC_..., at its customization's value). On a face without it: EX_Sleepy_MClosed 120 +
        // EX_Relaxed_MClosed 100, masked to the area around each eye, since alone they also move the brows, cheeks and
        // mouth. Each face renderer gets a copy of its mesh with that shape added three times (both lids, right, left; the
        // wink needs one side), plus, with the head's blink, its halfway shape per side, and the wink's one-sided smiles (EX_Happy_MClosed below the eyes, faded out across the mouth). The renderer wears
        // the copy from then on: swapping meshes on every blink cost a hitch. Characters wearing the same face mesh
        // (instances of one exported prefab, or the same spawned recipe) share one copy. Saving rebuilds the meshes from
        // the generator's own data, so it never sees the copy; the prefab export adds the same shapes to the face mesh it
        // saves (BakeForExport), and on the prefab that mesh is used as it is (Baked: no copy).
        sealed class SharedLids
        {
            public string Key; public Mesh Copy; public int Users;
            public int Count, Both, Right, Left, MidR = -1, MidL = -1, SmirkR = -1, SmirkL = -1, TuckR = -1, TuckL = -1, TuckWinkR = -1, TuckWinkL = -1;
            public bool Head, Baked; public float Gap = float.NaN;
            public LidMeasure Measure;
            public FaceState State;
            public SourceFrames Frames;
            public int VertexRevision, InfluenceRevision;
        }
        static readonly Dictionary<string, SharedLids> SharedLidsCache = new Dictionary<string, SharedLids>();
        readonly Dictionary<Mesh, SharedLids> _lidCopies = new Dictionary<Mesh, SharedLids>();
        static bool _warnedUnreadable;

        void BuildLidCopies()
        {
            foreach (var key in _lidCopies.Keys.Where(m => m == null || !_renderers.Any(r => r != null && (r.sharedMesh == m || r.sharedMesh == _lidCopies[m].Copy))).ToList())
                ReleaseLids(key);
            if (_eyeL == null || _eyeR == null || _eyelidBlink) return;
            foreach (var r in _renderers)
            {
                var mesh = r != null ? r.sharedMesh : null;
                if (mesh == null || _lidCopies.ContainsKey(mesh) || _lidCopies.Values.Any(c => c.Copy == mesh)) continue;
                if (HatStyleRuntime.Enabled && !CanDerive(mesh)) continue;
                // An exported prefab's face carries the lids already, made at the export from the generator's character
                // (so stopped short of the glasses it wore): used as they are, whatever the glasses settings here.
                bool baked = mesh.GetBlendShapeIndex(LidsBoth) >= 0;
                int sleepy = mesh.GetBlendShapeIndex("EX_Sleepy_MClosed"), relaxed = mesh.GetBlendShapeIndex("EX_Relaxed_MClosed");
                bool head = !baked && HasHeadBlink(mesh);
                // While a face capture drives the face, only the head's own blink is built: the capture hands back how
                // far each eye is closed and these lids play it (ApplyCapturedLids). A face without that blink keeps
                // the capture's own.
                if (_captured && !head && !baked) continue;
                if (_preview) continue;
                int headIndex = Array.IndexOf(r.bones, _head);
                if ((!baked && !head && (sleepy < 0 || relaxed < 0)) || headIndex < 0 || headIndex >= mesh.bindposes.Length) continue;
                if (!mesh.isReadable)
                {
                    // The generator lets go of the CPU copy of its reduced levels (they are only drawn), so their lids can't be
                    // built: they go without blinks, as they did before the head's blink shapes made them look like faces.
                    if (mesh.name == GeometryBuild.MeshName) continue;
                    if (!_warnedUnreadable) Debug.LogWarning($"[CharacterLook] {mesh.name} isn't readable, so its eyelid shapes can't be built: blinks and winks are off on it. Turn on Read/Write in its import settings.", this);
                    _warnedUnreadable = true;
                    continue;
                }

                var sourceKey = head ? "head:" + string.Join(",", _correctiveWeights.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value.ToString("F1"))) : "expr";
                var cacheKey = UnityObjectId.Of(mesh) + "|" + (baked ? "baked" : sourceKey + "|" + _glassesSig);
                bool exclusive = HatStyleRuntime.Enabled && ExclusiveFace(mesh);
                SharedLids shared;
                if (exclusive || !SharedLidsCache.TryGetValue(cacheKey, out shared) || shared.Copy == null)
                {
                    shared = baked ? BakedLids(r, mesh, sleepy, relaxed, headIndex) : BuildLids(r, mesh, head, sleepy, relaxed, headIndex);
                    if (!exclusive) { shared.Key = cacheKey; SharedLidsCache[cacheKey] = shared; }
                }
                shared.Users++;
                _lidCopies[mesh] = shared;
                if (shared.Measure != null) _measures[shared.Copy] = _measures[mesh] = shared.Measure;
            }
        }

        Matrix4x4 HeadFrom(Transform bone)
        {
            var matrix = Matrix4x4.identity;
            for (var at = bone; at != null; at = at.parent)
            {
                if (at == _head) return matrix;
                matrix = Matrix4x4.TRS(at.localPosition, at.localRotation, at.localScale) * matrix;
            }
            return _head.worldToLocalMatrix * bone.localToWorldMatrix;
        }

        // The eyes in a face mesh's space, through the head's bind pose.
        void EyesInMesh(Mesh mesh, int headIndex, out Matrix4x4 headToMesh, out Vector3 eyeL, out Vector3 eyeR, out Vector3 axis, out Vector3 up, out float spacing)
        {
            headToMesh = mesh.bindposes[headIndex].inverse;
            eyeL = headToMesh.MultiplyPoint3x4(HeadFrom(_eyeL).MultiplyPoint3x4(Vector3.zero));
            eyeR = headToMesh.MultiplyPoint3x4(HeadFrom(_eyeR).MultiplyPoint3x4(Vector3.zero));
            axis = eyeR - eyeL; spacing = axis.magnitude; axis /= spacing;
            up = Vector3.ProjectOnPlane(Vector3.up, axis).normalized;
        }

        // The lids closed by the expressions (EX_Sleepy_MClosed 120 + EX_Relaxed_MClosed 100), before any masking.
        static Vector3[] ExpressionLids(Mesh mesh, int sleepy, int relaxed)
        {
            int n = mesh.vertexCount;
            var closed = new Vector3[n]; var ds = new Vector3[n]; var ns = new Vector3[n]; var ts = new Vector3[n];
            AddShape(mesh, sleepy, 120f, closed, ds, ns, ts);
            AddShape(mesh, relaxed, 100f, closed, ds, ns, ts);
            return closed;
        }

        static bool HasHeadBlink(Mesh mesh) => FindShape(mesh, HeadBlink + "R") >= 0 && FindShape(mesh, HeadBlink + "L") >= 0;

        SharedLids BuildLids(SkinnedMeshRenderer r, Mesh mesh, bool head, int sleepy, int relaxed, int headIndex, Mesh destination = null, FaceState known = null, SourceFrames frames = null)
        {
            EyesInMesh(mesh, headIndex, out var headToMesh, out var eyeL, out var eyeR, out var axis, out var up, out float spacing);
            var vertices = mesh.vertices;
            int revision = HatStyleRuntime.Enabled ? FramesOf(mesh) : -1;
            if (revision < 0) frames = null;
            else if (frames == null || frames.Revision != revision) frames = new SourceFrames(mesh, revision);
            float[] near, rightSide;
            if (head)
            {
                near = new float[vertices.Length];
                for (int v = 0; v < near.Length; v++) near[v] = 1f;
                rightSide = RightSides(vertices, eyeL, eyeR, axis);
            }
            else near = CharacterLidGeometry.NearEyes(vertices, eyeL, eyeR, axis, up, spacing, out rightSide);

            var copy = destination != null ? destination : Instantiate(mesh); copy.name = mesh.name + " (lids)";
            if (destination != null) CopyCanonical(mesh, copy, frames);
            var ds = new Vector3[vertices.Length]; var ns = new Vector3[vertices.Length]; var ts = new Vector3[vertices.Length];
            Vector3[] closedLids;
            if (head)
            {
                bool sameSource = known != null && known.SourceFrames == FramesOf(mesh) && known.Vertices.Length == vertices.Length;
                bool reusable = sameSource && HatStyleRuntime.Enabled && known.Correctives == CorrectiveSignature();
                if (!reusable) known = null;
                closedLids = known != null ? (Vector3[])known.Closed.Clone() : new Vector3[vertices.Length];
                if (known == null)
                {
                    AddShape(frames, mesh, FindShape(mesh, HeadBlink + "R"), 100f, closedLids, ds, ns, ts);
                    AddShape(frames, mesh, FindShape(mesh, HeadBlink + "L"), 100f, closedLids, ds, ns, ts);
                    foreach (var kv in _correctiveWeights)
                    {
                        int c = FindShape(mesh, kv.Key);
                        if (c >= 0 && kv.Value > 0f) AddShape(frames, mesh, c, Mathf.Min(kv.Value, 100f), closedLids, ds, ns, ts);
                    }
                }
            }
            else closedLids = ExpressionLids(mesh, sleepy, relaxed);
            bool keep = head && HatStyleRuntime.Enabled && ExclusiveFace(mesh);
            var zero = new Vector3[vertices.Length];
            var state = keep ? new FaceState { SourceFrames = FramesOf(mesh), Correctives = CorrectiveSignature(), HeadToMesh = headToMesh, EyeL = eyeL, EyeR = eyeR,
                WinkSmile = WinkSmileAmount, WinkOpen = WinkMouthOpen, Vertices = vertices, Closed = (Vector3[])closedLids.Clone(), Near = near, RightSide = rightSide, Zero = zero } : null;
            float lidGap = CharacterLidGeometry.LidGap(vertices, closedLids, near, eyeL, eyeR, axis, up, spacing, false, known?.GapReads);
            var lenses = GlassesInMesh(r, mesh, vertices, headToMesh, eyeL, eyeR, spacing);
            var lensIndex = HatStyleRuntime.Enabled && lenses.Count > 0 ? new FaceTriangleIndex(lenses) : null;
            if (keep) { state.Lenses = lenses.ToArray(); state.LensIndex = lensIndex; }
            // The face's forward in this mesh: the way from the eyes to the glasses in front of them.
            Vector3 forward = LensForward(axis, up, lenses, eyeL, eyeR);
            if (lenses.Count > 0)
            {
                int pressed = PressBehind(vertices, closedLids, near, rightSide, lenses, forward, GlassesMargin * spacing, out float deepest, out float least, lensIndex);
                if (_logBinding) Debug.Log($"[CharacterLook] glasses: {pressed} lid points pressed behind them (the most by {deepest / spacing:P0} of the eye spacing), the lids closing to {least:P0}");
            }
            if (keep) { state.Forward = forward; state.Margin = GlassesMargin * spacing; }
            var shared = new SharedLids();
            var d = new Vector3[vertices.Length]; var n = new Vector3[vertices.Length]; var t = new Vector3[vertices.Length];
            foreach (int side in new[] { 0, 1, 2 }) // both, right, left
            {
                for (int v = 0; v < vertices.Length; v++)
                {
                    var sideWeight = side switch { 0 => 1f, 1 => rightSide[v], _ => 1f - rightSide[v] };
                    float m = near[v] * sideWeight;
                    // Positions only: the expressions' normal changes added at 2.2x darkened the closed lid.
                    d[v] = closedLids[v] * m; n[v] = Vector3.zero; t[v] = Vector3.zero;
                }
                var shapeName = side switch { 0 => LidsBoth, 1 => LidRight, _ => LidLeft };
                Add(shapeName, d, zero, zero);
                if (side == 0) shared.Measure = MeasureLids(frames, mesh, d, _shapes.Where(s => s.Renderer == r && s.Name.StartsWith("EX_")).Select(s => s.Index));
            }

            // The head's blink: its halfway shapes, as the head has them, pressed behind the glasses like the lids.
            if (head)
            {
                foreach (var (from, to) in new[] { (HeadBlinkMid + "R", LidMidRight), (HeadBlinkMid + "L", LidMidLeft) })
                {
                    int s = FindShape(mesh, from);
                    if (s < 0) continue;
                    System.Array.Clear(d, 0, d.Length);
                    AddShape(frames, mesh, s, 100f, d, ds, ns, ts);
                    var press = keep && lenses.Count > 0 ? new PressRecord() : null;
                    if (lenses.Count > 0) PressBehind(vertices, d, null, rightSide, lenses, forward, GlassesMargin * spacing, out _, out _, lensIndex, press);
                    Add(to, d, zero, zero);
                    if (keep)
                    {
                        var mid = new MidShape { Shape = state.Shapes[state.Shapes.Count - 1], Press = press };
                        state.Mids.Add(mid);
                    }
                }
            }
            int happy = mesh.GetBlendShapeIndex("EX_Happy_MClosed");
            var smirks = new Vector3[2][];
            if (happy >= 0)
            {
                float wh;
                if (known?.HappyD != null)
                {
                    Array.Copy(known.HappyD, ds, ds.Length); Array.Copy(known.HappyN, ns, ns.Length); Array.Copy(known.HappyT, ts, ts.Length);
                    wh = known.HappyWeight;
                }
                else
                {
                    if (frames != null)
                    {
                        frames.Fill(happy, ds, ns, ts, out float happyWeight);
                        wh = 100f / happyWeight;
                    }
                    else
                    {
                        int fh = mesh.GetBlendShapeFrameCount(happy) - 1;
                        mesh.GetBlendShapeFrameVertices(happy, fh, ds, ns, ts);
                        wh = 100f / mesh.GetBlendShapeFrameWeight(happy, fh);
                    }
                }
                if (keep) { state.HappyD = (Vector3[])ds.Clone(); state.HappyN = (Vector3[])ns.Clone(); state.HappyT = (Vector3[])ts.Clone(); state.HappyWeight = wh; }
                Vector3 center = (eyeL + eyeR) * 0.5f;
                foreach (int side in new[] { 1, -1 }) // the character's right, the left
                {
                    for (int v = 0; v < vertices.Length; v++)
                    {
                        float m = SmirkWeight(vertices[v] - center, axis, up, spacing, side, wh);
                        d[v] = ds[v] * m; n[v] = ns[v] * m; t[v] = ts[v] * m;
                    }
                    // The cheek rises toward the glasses' lower rim.
                    var press = keep && lenses.Count > 0 ? new PressRecord() : null;
                    if (lenses.Count > 0) PressBehind(vertices, d, null, rightSide, lenses, forward, GlassesMargin * spacing, out _, out _, lensIndex, press);
                    Add(side > 0 ? SmirkRight : SmirkLeft, d, n, t);
                    smirks[side > 0 ? 0 : 1] = (Vector3[])d.Clone();
                    if (keep)
                    {
                        var smirk = new SmirkShape { Shape = state.Shapes[state.Shapes.Count - 1], Press = press, Side = side, Slot = side > 0 ? 0 : 1 };
                        state.Smirks.Add(smirk);
                    }
                }
            }
            bool sameSmile = known != null && known.WinkSmile == WinkSmileAmount && known.WinkOpen == WinkMouthOpen;
            var knownSmile = sameSmile ? known.Tucks?.Smile : null;
            var tucks = head ? AddTucks(Add, mesh, vertices, closedLids, rightSide, eyeL, eyeR, spacing, forward, smirks, knownSmile, zero, frames, known?.Tucks?.Triangles) : null;
            if (keep)
            {
                state.Still = new bool[vertices.Length];
                for (int v = 0; v < vertices.Length; v++) state.Still[v] = Zero(state.Closed[v]) && Zero(closedLids[v]);
                foreach (var c in closedLids) state.MostPressed = Mathf.Max(state.MostPressed, c.magnitude);
                state.GapReads = CharacterLidGeometry.GapReads(state.Closed, state.Near);
                state.Reads = new bool[vertices.Length];
                foreach (int v in state.GapReads) state.Reads[v] = true;
                state.LidPoints = new bool[vertices.Length];
                float most = 0f;
                for (int v = 0; v < vertices.Length; v++) most = Mathf.Max(most, (state.Closed[v] * state.Near[v]).sqrMagnitude);
                for (int v = 0; v < vertices.Length; v++) state.LidPoints[v] = most > 0f && (state.Closed[v] * state.Near[v]).sqrMagnitude >= 0.5f * most;
                state.GapCentres = new Vector3[2];
                CharacterLidGeometry.LidGap(vertices, state.Closed, state.Near, eyeL, eyeR, axis, up, spacing, false, state.GapReads, state.GapCentres);
                state.Pressed = closedLids; state.Tucks = tucks; shared.State = state;
                if (destination == null && lensIndex != null) state.LensContacts = PrepareLensContacts(r, state);
            }
            shared.Copy = copy; shared.Count = mesh.blendShapeCount;
            if (keep) shared.Frames = frames;
            FindAddedShapes(shared, copy);
            shared.Head = head; shared.Gap = lidGap;
            if (_logBinding) Debug.Log($"[CharacterLook] eyelid and smile shapes built for {mesh.name} on {r.name}: lid gap {lidGap:F2} of the closing travel");
            return shared;

            void Add(string name, Vector3[] dd, Vector3[] nn, Vector3[] tt)
            {
                var normals = ReferenceEquals(nn, zero) ? null : nn;
                var tangents = ReferenceEquals(tt, zero) ? null : tt;
                copy.AddBlendShapeFrame(name, 100f, dd, normals, tangents);
                if (!keep) return;
                var shape = new DerivedShape { Name = name, D = (Vector3[])dd.Clone(), N = normals == null ? zero : (Vector3[])nn.Clone(), T = tangents == null ? zero : (Vector3[])tt.Clone() };
                state.Shapes.Add(shape);
            }
        }

        static Vector3 LensForward(Vector3 axis, Vector3 up, List<Vector3> lenses, Vector3 eyeL, Vector3 eyeR)
        {
            Vector3 forward = Vector3.Cross(axis, up).normalized;
            if (lenses.Count == 0) return forward;
            Vector3 lensMiddle = Vector3.zero;
            foreach (var p in lenses) lensMiddle += p;
            return Vector3.Dot(lensMiddle / lenses.Count - (eyeL + eyeR) * 0.5f, forward) < 0f ? -forward : forward;
        }

        static void FindAddedShapes(SharedLids shared, Mesh mesh)
        {
            shared.Both = mesh.GetBlendShapeIndex(LidsBoth); shared.Right = mesh.GetBlendShapeIndex(LidRight); shared.Left = mesh.GetBlendShapeIndex(LidLeft);
            shared.SmirkR = mesh.GetBlendShapeIndex(SmirkRight); shared.SmirkL = mesh.GetBlendShapeIndex(SmirkLeft);
            shared.MidR = mesh.GetBlendShapeIndex(LidMidRight); shared.MidL = mesh.GetBlendShapeIndex(LidMidLeft);
            shared.TuckR = mesh.GetBlendShapeIndex(TuckRight); shared.TuckL = mesh.GetBlendShapeIndex(TuckLeft);
            shared.TuckWinkR = mesh.GetBlendShapeIndex(TuckWinkRight); shared.TuckWinkL = mesh.GetBlendShapeIndex(TuckWinkLeft);
        }

        // The lower lid behind the shut one (the head's blink). With some mixes of eye customizations, and more with the
        // wink's smile lifting the lower lid, the lower lid's skin came out in front of the shut upper lid: a pale strip
        // above the lash (2026-11-25). Those points go straight back, just behind the shut lid, as the eye shuts; their
        // neighbours follow a little, so no triangle between them pokes through. They're tested against the shut lid's
        // skin only: the lashes lie on the lower lid, and pushing it back from them made the lash line thicker. One shape
        // per side for a blink, and one for the wink with its smile at the full (smirk included).
        TuckSet AddTucks(Action<string, Vector3[], Vector3[], Vector3[]> add, Mesh mesh, Vector3[] vertices, Vector3[] closed, float[] rightSide, Vector3 eyeL, Vector3 eyeR, float spacing, Vector3 forward, Vector3[][] smirks, Vector3[] knownSmile = null, Vector3[] zero = null, SourceFrames frames = null, int[] knownTriangles = null, TuckSet topology = null, int dirtyFrames = 15)
        {
            int n = vertices.Length;
            var tris = knownTriangles ?? mesh.triangles;
            float most = 0f;
            foreach (var c in closed) most = Mathf.Max(most, c.magnitude);
            if (most <= 0f) return null;
            // Points at one position (the mesh is split at its seams) count as one here.
            var weld = topology?.Weld;
            var roots = topology?.Roots;
            int count = topology?.WeldCount ?? 0;
            if (weld == null)
            {
                weld = new int[n]; var ids = new Dictionary<Vector3, int>();
                for (int v = 0; v < n; v++)
                {
                    if (!ids.TryGetValue(vertices[v], out int id)) ids[vertices[v]] = id = ids.Count;
                    weld[v] = id;
                }
                count = ids.Count;
                var parent = new int[count];
                for (int i = 0; i < count; i++) parent[i] = i;
                int Root(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
                for (int k = 0; k < tris.Length; k += 3)
                {
                    parent[Root(weld[tris[k]])] = Root(weld[tris[k + 1]]);
                    parent[Root(weld[tris[k + 1]])] = Root(weld[tris[k + 2]]);
                }
                roots = new int[n];
                for (int v = 0; v < n; v++) roots[v] = Root(weld[v]);
            }
            var skin = new bool[count];
            for (int v = 0; v < n; v++) if (closed[v].magnitude < 0.01f * most) skin[roots[v]] = true;
            bool Lid(int v) => closed[v].magnitude > 0.15f * most;
            // The face's forward: the shut lid lies in front of the eyes.
            Vector3 middle = (eyeL + eyeR) * 0.5f, lidAt = Vector3.zero;
            for (int v = 0; v < n; v++) if (closed[v].magnitude > 0.5f * most) lidAt += vertices[v] + closed[v] - middle;
            if (Vector3.Dot(lidAt, forward) < 0f) forward = -forward;
            // The wink's smile where the eye is shut (UpdateFace: the generator's smile split by the open lips, and the
            // winking side's smirk at 0.4).
            var smile = knownSmile != null && knownSmile.Length == n ? knownSmile : null;
            if (smile == null)
            {
                smile = new Vector3[n]; var ds = new Vector3[n]; var ns = new Vector3[n]; var ts = new Vector3[n];
                int happy = mesh.GetBlendShapeIndex("EX_Happy_MClosed"), lips = mesh.GetBlendShapeIndex("EX_Happy");
                if (happy >= 0) AddShape(frames, mesh, happy, WinkSmileAmount * (1f - WinkMouthOpen), smile, ds, ns, ts);
                if (lips >= 0) AddShape(frames, mesh, lips, WinkSmileAmount * WinkMouthOpen, smile, ds, ns, ts);
            }
            float reach = 0.05f * spacing, margin = 0.004f * spacing;
            var skinFlags = new byte[n]; var lidFlags = new byte[n];
            for (int v = 0; v < n; v++) { skinFlags[v] = skin[roots[v]] ? (byte)1 : (byte)0; lidFlags[v] = Lid(v) ? (byte)1 : (byte)0; }
            var set = new TuckSet { Weld = weld, Roots = roots, WeldCount = count, Triangles = tris, TriStart = topology?.TriStart, TriList = topology?.TriList, Smile = smile, Smirks = smirks, Forward = forward, Reach = reach, Margin = margin, Spacing = spacing, Frames = new TuckFrame[4] };
            set.Neighbours = topology?.Neighbours ?? new LidTucks.Neighbours(weld, count, tris);
            var tucked = LidTucks.Run(vertices, closed, smile, smirks[0], smirks[1], rightSide, weld, count, tris, skinFlags, lidFlags, forward, spacing, reach, margin, set.Neighbours, dirtyFrames);
            zero = zero ?? new Vector3[n];
            int frameIndex = 0;
            foreach (var (right, wink, name) in new[] { (true, false, TuckRight), (false, false, TuckLeft), (true, true, TuckWinkRight), (false, true, TuckWinkLeft) })
            {
                int f = frameIndex++;
                if ((dirtyFrames & (1 << f)) == 0) { set.Frames[f] = topology.Frames[f]; continue; }
                add(name, tucked.D[f], zero, zero);
                set.Frames[f] = new TuckFrame { Wink = wink, Smirk = smirks[right ? 0 : 1], P = tucked.P[f], Shut = tucked.Shut[f], Candidate = tucked.Candidate[f], InShut = tucked.InShut[f], Moves = tucked.Moves[f] };
                set.Frames[f].BoundQueries(forward, reach);
            }
            return set;
        }

        static float SmirkWeight(Vector3 o, Vector3 axis, Vector3 up, float spacing, int side, float wh)
        {
            return Ease(Mathf.InverseLerp(-0.2f, 0.3f, side * Vector3.Dot(o, axis) / spacing))
                 * Ease(Mathf.InverseLerp(-0.2f, -0.45f, Vector3.Dot(o, up) / spacing)) * wh;
        }

        // An exported prefab's face: its own lid and smile shapes, measured as BuildLids measures its copy (the lid gap
        // from the expressions' closing, how far each expression closes the baked lids), so the face behaves the same.
        SharedLids BakedLids(SkinnedMeshRenderer r, Mesh mesh, int sleepy, int relaxed, int headIndex)
        {
            var shared = new SharedLids { Copy = mesh, Baked = true, Count = mesh.blendShapeCount };
            FindAddedShapes(shared, mesh);
            int n = mesh.vertexCount;
            var lids = new Vector3[n];
            AddShape(mesh, shared.Both, 100f, lids, new Vector3[n], new Vector3[n], new Vector3[n]);
            shared.Measure = MeasureLids(mesh, lids, _shapes.Where(s => s.Renderer == r && s.Name.StartsWith("EX_")).Select(s => s.Index));
            // The head's blink: measured on the lids as baked; the expressions' lids: on the expressions.
            shared.Head = shared.MidR >= 0;
            if (shared.Head || (sleepy >= 0 && relaxed >= 0))
            {
                EyesInMesh(mesh, headIndex, out _, out var eyeL, out var eyeR, out var axis, out var up, out float spacing);
                var vertices = mesh.vertices;
                var near = CharacterLidGeometry.NearEyes(vertices, eyeL, eyeR, axis, up, spacing, out _);
                if (shared.Head) for (int v = 0; v < near.Length; v++) near[v] = 1f;
                shared.Gap = CharacterLidGeometry.LidGap(vertices, shared.Head ? lids : ExpressionLids(mesh, sleepy, relaxed), near, eyeL, eyeR, axis, up, spacing);
            }
            if (_logBinding) Debug.Log($"[CharacterLook] the exported eyelid and smile shapes used on {r.name}: lid gap {shared.Gap:F2} of the closing travel");
            return shared;
        }

        void ReleaseLids(Mesh source)
        {
            if (source == null)
            {
                foreach (var gone in _lidCopies.Keys.Where(k => k == null).ToList()) ReleaseLids(_lidCopies[gone], gone);
                return;
            }
            if (_lidCopies.TryGetValue(source, out var shared)) ReleaseLids(shared, source);
        }

        void ReleaseLids(SharedLids shared, Mesh source)
        {
            _lidCopies.Remove(source);
            if (--shared.Users > 0) return;
            shared.Frames = null;
            if (shared.Key != null && SharedLidsCache.TryGetValue(shared.Key, out var cached) && cached == shared) SharedLidsCache.Remove(shared.Key);
            if (shared.Copy != null && !shared.Baked) Discard(shared.Copy); // a baked one is the prefab's own mesh
        }

        // Exported prefabs are made in the editor, also outside Play mode, where Destroy isn't allowed.
        static void Discard(UnityEngine.Object o) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }

    }
}
