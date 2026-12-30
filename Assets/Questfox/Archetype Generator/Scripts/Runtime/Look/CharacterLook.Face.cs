// CharacterLook: the face. Blinks, the lids following the gaze, the wink and its smile, small reactions; offsets on
// the character's own expression weights, so the expression set through the spawner (or the generator) keeps working.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        const string BlinkShape = "FM_EyeBlink", BlinkMiddle = "Fix_EyeBlink_Middle", BlinkBig = "Fix_EyeBlink+FC_Eye_Es_Big";
        static readonly string[] BlinkChannels = { BlinkShape, BlinkMiddle, BlinkBig };
        // Women: the head's own blink, one shape per eye (Lid_Blink_R/_L), its halfway shape that keeps the lid on the
        // eyeball's curve (Lid_BlinkMid_R/_L, full at half closed) and a corrective per eye customization that changes how
        // the lid closes ("Lid_Blink_R+FC_...", at the blink times that customization's value). The head's Lid_WinkFace_
        // shapes are not used: the wink keeps its own smile and timing, only its closing eye uses the head's lid.
        const string HeadBlink = "Lid_Blink_", HeadBlinkMid = "Lid_BlinkMid_";
        // The shapes added to women's faces (both lids, one side each, with the head's blink its halfway shapes, the
        // wink's one-sided smiles), on the copies built here and on an exported prefab's own face mesh (see "exported
        // prefabs" below).
        const string LidsBoth = "IdleLids", LidRight = "IdleLid_R", LidLeft = "IdleLid_L", SmirkRight = "IdleSmirk_R", SmirkLeft = "IdleSmirk_L";
        const string LidMidRight = "IdleLidMid_R", LidMidLeft = "IdleLidMid_L";
        // With the head's blink: the lower lid kept behind the shut lid, for a blink and for the wink (see AddTucks).
        const string TuckRight = "IdleTuck_R", TuckLeft = "IdleTuck_L", TuckWinkRight = "IdleTuckWink_R", TuckWinkLeft = "IdleTuckWink_L";

        // How the eyes close on this character, for setting up and checking: "rig" (the men's FM_EyeBlink), "head" (the
        // female head's own blink), "built" (women's lids built from the expressions, on faces without the head's blink),
        // "baked" (the lids as an exported prefab's face carries them), or "none" yet.
        public string BlinkSource
        {
            get
            {
                if (_eyelidBlink) return "rig";
                if (_lidCopies.Count == 0) return "none";
                if (_headBlink) return "head";
                return _lidCopies.Values.Any(c => c.Baked) ? "baked" : "built";
            }
        }

        // The eye-size slider (FC_Eye_Es_Big) the men's blink corrective follows. Read from the generator while it is
        // there and kept, so an exported prefab still knows it.
        [SerializeField, HideInInspector] float _savedEyeSizeBig = -1f;

        readonly Dictionary<string, float> _offset = new Dictionary<string, float>();
        readonly List<string> _keys = new List<string>();
        readonly Dictionary<FaceChannel, FaceWeight> _shapeState = new Dictionary<FaceChannel, FaceWeight>();
        readonly List<FaceChannel> _shapes = new List<FaceChannel>();
        readonly List<SkinnedMeshRenderer> _renderers = new List<SkinnedMeshRenderer>();
        // Each renderer's mesh at the last scan, so a new character (an outfit change, a new body) is seen on its first
        // frame: until the rescan, the face weights would land on the wrong channels of the new mesh (2026-11-04).
        readonly List<Mesh> _seenMeshes = new List<Mesh>();
        readonly List<SkinnedMeshRenderer> _scratchRenderers = new List<SkinnedMeshRenderer>();
        bool _eyelidBlink;                          // the rig's FM_EyeBlink is live on this character
        float _eyeSizeBig;
        // The head blink's correctives on this character, each at its eye customization's value (0-100).
        readonly Dictionary<string, float> _correctiveWeights = new Dictionary<string, float>(StringComparer.Ordinal);
        string _correctiveSignature = "";
        readonly Dictionary<SkinnedMeshRenderer, int> _lastFaceChannel = new Dictionary<SkinnedMeshRenderer, int>();
        bool _headBlink;                            // the women's head blink is on
        float _droop;                               // 0-1 of the opening, from the downward gaze
        // How far the current expression already closes the lids (0 open, 1 shut), from per-shape measurements.
        readonly Dictionary<Mesh, LidMeasure> _measures = new Dictionary<Mesh, LidMeasure>();
        SkinnedMeshRenderer _lidRenderer; LidMeasure _lidMeasure; float _exprClosure;
        // The levels the character draws this frame (its rig may not exist yet).
        readonly HashSet<SkinnedMeshRenderer> _drawn = new HashSet<SkinnedMeshRenderer>();
        int _drawnLevels = -1;
        SkinnedMeshRenderer _drawnLid;
        readonly List<FaceChannel> _drawnShapes = new List<FaceChannel>();
        readonly Dictionary<SkinnedMeshRenderer, List<FaceChannel>> _shapesByRenderer = new Dictionary<SkinnedMeshRenderer, List<FaceChannel>>();
        int _shapesVersion, _drawnVersion = -1;
        float _lidGap = float.NaN;                  // the face's lid gap (LidGap), from its lid copy; NaN: not measured
        // Men: where the rig's FM_EyeBlink shuts the eyes, as a share of its full weight (the lid gap in units of its
        // travel), per face mesh. The shape goes on past shut, so a share of its weight closed more than that share of the
        // eye: the downward gaze's 45 % nearly shut men's eyes (2026-11-11).
        readonly Dictionary<Mesh, float> _rigGaps = new Dictionary<Mesh, float>();
        float _rigShut = 1f;
        const float RigShutMargin = 0.05f;          // past the measured meeting point: the lids close with no gap, and the lash line stays whole
        sealed class LidMeasure { public readonly Dictionary<int, float> Closure = new Dictionary<int, float>(); public float Energy; }

        // blink
        float _nextBlink, _blinkStart = -99f; bool _doubleBlink, _blinkRequested;

        // reactions
        LookReaction _mood; float _react, _reactTarget, _reactEnd;
        float _smileUntil, _smileLength = 1.6f;

        // wink
        float _winkStart = -99f; int _winkSide = 1;   // +1 = the character's right eye winks, -1 the left

        bool RenderersChanged()
        {
            for (int i = 0; i < _renderers.Count && i < _seenMeshes.Count; i++)
            {
                var r = _renderers[i];
                if (r == null) return true;
                Mesh now = r.sharedMesh, seen = _seenMeshes[i];
                if (now == seen) continue;
                if (seen != null && _lidCopies.TryGetValue(seen, out var put) && put.Copy == now) continue;   // our copy went on
                if (now != null && _lidCopies.TryGetValue(now, out var back) && back.Copy == seen) continue;  // back to the original
                return true;
            }
            return false;
        }

        void RescanShapes(CharacterAssembly assembly, bool glassesCollected = false)
        {
            // The generator's render set lists exactly the character's renderers.
            _scratchRenderers.Clear();
            if (assembly != null)
                foreach (var g in assembly.RenderSet.Groups)
                    if (g != null && g.Renderer != null && !_scratchRenderers.Contains(g.Renderer)) _scratchRenderers.Add(g.Renderer);
            if (_scratchRenderers.Count == 0) _root.GetComponentsInChildren(true, _scratchRenderers);
            if (!glassesCollected) CollectGlasses(assembly);

            bool same = _scratchRenderers.Count == _renderers.Count && _glassesSig == _copiesGlassesSig;
            for (int i = 0; same && i < _scratchRenderers.Count; i++)
                same = _renderers.Contains(_scratchRenderers[i]) && _scratchRenderers[i].sharedMesh != null;
            if (same && !RenderersChanged() && _lastFaceChannel.All(pair => pair.Key != null && pair.Key.sharedMesh != null && pair.Value < pair.Key.sharedMesh.blendShapeCount)) return;
            // Other glasses (or none) need other lids: the copies were shaped around the old ones.
            if (_glassesSig != _copiesGlassesSig) { DropLidCopies(); _copiesGlassesSig = _glassesSig; }

            RestoreFace(onlyUnchanged: true);
            _renderers.Clear(); _renderers.AddRange(_scratchRenderers);
            _seenMeshes.Clear(); foreach (var r in _renderers) _seenMeshes.Add(r.sharedMesh);
            _shapes.Clear(); _shapesByRenderer.Clear(); _shapeState.Clear(); _eyelidBlink = false; _headBlink = false;
            _lastFaceChannel.Clear();
            foreach (var r in _renderers)
            {
                var mesh = r.sharedMesh; if (mesh == null) continue;
                var own = new List<FaceChannel>();
                _shapesByRenderer[r] = own;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string n = mesh.GetBlendShapeName(i);
                    // Merged groups name their live channels "<part guid>/<channel>".
                    string shortName = n.Substring(Math.Max(n.LastIndexOf('/'), n.LastIndexOf('.')) + 1);
                    if (shortName.StartsWith("EX_") || Array.IndexOf(BlinkChannels, shortName) >= 0)
                    {
                        var channel = new FaceChannel(r, i, shortName);
                        _shapes.Add(channel);
                        own.Add(channel);
                        _lastFaceChannel[r] = i;
                    }
                    if (shortName == BlinkShape) _eyelidBlink = true;
                }
            }
            ReadCorrectives(assembly, _renderers.Select(r => r != null ? r.sharedMesh : null));
            if (assembly != null) _savedEyeSizeBig = _eyeSizeBig = MorphValue(assembly, "FC_Eye_Es_Big");
            else _eyeSizeBig = Mathf.Max(0f, _savedEyeSizeBig);
            BuildLidCopies();
            _headBlink = _lidCopies.Values.Any(c => c.Head);
            if (_eyelidBlink) MeasureRigBlink();
            foreach (var key in _measures.Keys.Where(m => m == null || !_renderers.Any(r => r != null && r.sharedMesh == m)
                                                           && !_lidCopies.Any(c => c.Key == m || c.Value.Copy == m)).ToList())
                _measures.Remove(key);
            foreach (var key in _rigGaps.Keys.Where(m => m == null || !_renderers.Any(r => r != null && r.sharedMesh == m)).ToList())
                _rigGaps.Remove(key);
            // The renderer with the most eyelid on it (the face) decides how closed the expression is.
            _lidRenderer = null; _lidMeasure = null;
            foreach (var r in _renderers)
                if (r != null && r.sharedMesh != null && _measures.TryGetValue(r.sharedMesh, out var m) && (_lidMeasure == null || m.Energy > _lidMeasure.Energy))
                { _lidRenderer = r; _lidMeasure = m; }
            var faceCopy = _lidRenderer != null ? _lidCopies.FirstOrDefault(c => c.Key == _lidRenderer.sharedMesh || c.Value.Copy == _lidRenderer.sharedMesh).Value : null;
            _lidGap = faceCopy != null ? faceCopy.Gap : float.NaN;
            _shapesVersion++;
            // Unmeasured (or measured past the shape's end): the full weight, as before.
            _rigShut = _eyelidBlink && _lidRenderer != null && _rigGaps.TryGetValue(_lidRenderer.sharedMesh, out float rigGap) && rigGap > 0f
                ? Mathf.Clamp(rigGap, 0.25f, 1f) : 1f;
            if (_logBinding)
                Debug.Log($"[CharacterLook] {name}: {_renderers.Count} renderers, {_shapes.Count} face channels "
                          + $"({string.Join(", ", _shapes.Select(s => s.Name).Distinct())}); blink: {BlinkSource}, eye size big {_eyeSizeBig:F0}");
        }

        // The rig's blink as the reference for men: how far each expression closes the lids, per mesh, once.
        void MeasureRigBlink()
        {
            foreach (var r in _renderers)
            {
                var mesh = r != null ? r.sharedMesh : null;
                if (mesh == null || (_measures.ContainsKey(mesh) && _rigGaps.ContainsKey(mesh)) || !mesh.isReadable) continue;
                int blink = -1;
                foreach (var s in _shapes) if (s.Renderer == r && s.Name == BlinkShape) blink = s.Index;
                if (blink < 0) continue;
                int f = mesh.GetBlendShapeFrameCount(blink) - 1;
                var d = new Vector3[mesh.vertexCount]; var n = new Vector3[d.Length]; var t = new Vector3[d.Length];
                mesh.GetBlendShapeFrameVertices(blink, f, d, n, t);
                float scale = 100f / mesh.GetBlendShapeFrameWeight(blink, f);
                for (int v = 0; v < d.Length; v++) d[v] *= scale;
                if (!_measures.ContainsKey(mesh))
                    _measures[mesh] = MeasureLids(mesh, d, _shapes.Where(s => s.Renderer == r && s.Name.StartsWith("EX_")).Select(s => s.Index));
                // Where the lids meet, measured as the women's lid gap is: the upper lid's travel against the lower lid,
                // which on the men's head is looked for below the eye's centre (still points just under the upper lid's
                // edge, the lashes, read as a gap of almost 0).
                int headIndex = Array.IndexOf(r.bones, _head);
                float gap = float.NaN;
                if (_eyeL != null && _eyeR != null && headIndex >= 0 && headIndex < mesh.bindposes.Length)
                {
                    EyesInMesh(mesh, headIndex, out _, out var eyeL, out var eyeR, out var axis, out var up, out float spacing);
                    var vertices = mesh.vertices;
                    var near = CharacterLidGeometry.NearEyes(vertices, eyeL, eyeR, axis, up, spacing, out _);
                    gap = CharacterLidGeometry.LidGap(vertices, d, near, eyeL, eyeR, axis, up, spacing, lowerBelowEye: true);
                }
                _rigGaps[mesh] = gap;
                if (_logBinding) Debug.Log($"[CharacterLook] {r.name}: the rig's blink shuts the eyes at {gap:P0} of its weight");
            }
        }

        // How far each expression closes the upper lids, as a share of a full blink (negative: it opens them wider).
        // Measured on the vertices the blink moves most, the middle of the upper lid, by projecting each expression's
        // movement there onto the blink's.
        static LidMeasure MeasureLids(Mesh mesh, Vector3[] blink, IEnumerable<int> expressions)
        {
            var m = new LidMeasure();
            float max = 0f;
            foreach (var d in blink) max = Mathf.Max(max, d.sqrMagnitude);
            if (max <= 0f) return m;
            var lid = new List<int>();
            for (int v = 0; v < blink.Length; v++)
                if (blink[v].sqrMagnitude > 0.25f * max) { lid.Add(v); m.Energy += blink[v].sqrMagnitude; }
            var dv = new Vector3[blink.Length]; var dn = new Vector3[blink.Length]; var dt = new Vector3[blink.Length];
            foreach (int i in expressions)
            {
                int f = mesh.GetBlendShapeFrameCount(i) - 1;
                mesh.GetBlendShapeFrameVertices(i, f, dv, dn, dt);
                float dot = 0f;
                foreach (int v in lid) dot += Vector3.Dot(dv[v], blink[v]);
                m.Closure[i] = dot / m.Energy * 100f / mesh.GetBlendShapeFrameWeight(i, f);
            }
            return m;
        }

        // A morph's current value on the generator's character (also baked ones), by name; 0 if not found.
        static float MorphValue(CharacterAssembly assembly, string name)
        {
            if (assembly == null) return 0f;
            var catalog = CharacterContent.LoadCatalog();
            int index = catalog != null ? catalog.FindMorphIndex(name) : -1;
            return index < 0 ? 0f : assembly.Morphs.GetValue(new MorphId(index));
        }

        // The head blink's correctives on the character's face meshes, each at its customization's value on the
        // generator's character ("Lid_Blink_R+FC_Sleepy" follows FC_Sleepy).
        void ReadCorrectives(CharacterAssembly assembly, IEnumerable<Mesh> meshes)
        {
            _correctiveWeights.Clear();
            foreach (var mesh in meshes)
            {
                if (mesh == null) continue;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string n = mesh.GetBlendShapeName(i);
                    n = n.Substring(n.LastIndexOf('/') + 1);
                    int plus = n.IndexOf('+');
                    if (plus > 0 && n.StartsWith(HeadBlink, StringComparison.Ordinal)) _correctiveWeights[n] = MorphValue(assembly, n.Substring(plus + 1));
                }
            }
            _correctiveSignature = string.Join(",", _correctiveWeights.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + BitConverter.SingleToInt32Bits(kv.Value)));
        }

        // Puts the copies on (once per new mesh) and sets the added shapes, 0-1 each.
        void ApplyCopyShapes(float both, float right, float left, float midR, float midL, float smirkR, float smirkL, float tuckR, float tuckL, float tuckWinkR, float tuckWinkL)
        {
            foreach (var r in _renderers)
            {
                if (r == null || r.sharedMesh == null || !Drawn(r)) continue;
                SharedLids lid = null;
                if (_lidCopies.TryGetValue(r.sharedMesh, out lid)) { if (lid.Copy != r.sharedMesh) SwapMesh(r, lid.Copy, lid.Count); }
                else foreach (var c in _lidCopies.Values) if (c.Copy == r.sharedMesh) { lid = c; break; }
                if (lid == null) continue;
                SetWeight(r, lid.Both, 100f * both);
                SetWeight(r, lid.Right, 100f * right);
                SetWeight(r, lid.Left, 100f * left);
                SetWeight(r, lid.MidR, 100f * midR);
                SetWeight(r, lid.MidL, 100f * midL);
                SetWeight(r, lid.SmirkR, 100f * smirkR);
                SetWeight(r, lid.SmirkL, 100f * smirkL);
                SetWeight(r, lid.TuckR, 100f * tuckR);
                SetWeight(r, lid.TuckL, 100f * tuckL);
                SetWeight(r, lid.TuckWinkR, 100f * tuckWinkR);
                SetWeight(r, lid.TuckWinkL, 100f * tuckWinkL);
            }
        }

        static void SetWeight(SkinnedMeshRenderer r, int index, float w)
        {
            if (index >= 0 && !Mathf.Approximately(r.GetBlendShapeWeight(index), w)) r.SetBlendShapeWeight(index, w);
        }

        void DropLidCopies()
        {
            foreach (var r in _renderers)
                if (r != null) foreach (var kv in _lidCopies) if (kv.Value.Copy == r.sharedMesh && !kv.Value.Baked) { SwapMesh(r, kv.Key, kv.Value.Count); break; }
            foreach (var key in _lidCopies.Keys.ToList()) ReleaseLids(_lidCopies[key], key);
            _lidCopies.Clear();
            _lensCache.Clear();
        }

        static void SwapMesh(SkinnedMeshRenderer r, Mesh to, int count)
        {
            var weights = new float[count];
            for (int i = 0; i < count; i++) weights[i] = r.GetBlendShapeWeight(i);
            r.sharedMesh = to;
            for (int i = 0; i < count; i++) r.SetBlendShapeWeight(i, weights[i]);
        }

        // Adds a shape's offsets at a weight (as on the slider, 0-100+) into sum; d, n, t are scratch buffers.
        static void AddShape(Mesh mesh, int shape, float weight, Vector3[] sum, Vector3[] d, Vector3[] n, Vector3[] t)
        {
            int frame = mesh.GetBlendShapeFrameCount(shape) - 1;
            mesh.GetBlendShapeFrameVertices(shape, frame, d, n, t);
            float k = weight / mesh.GetBlendShapeFrameWeight(shape, frame);
            for (int v = 0; v < sum.Length; v++) sum[v] += d[v] * k;
        }

        // A channel by name, also as merged groups name it ("<part guid>/<channel>"), ignoring case.
        static int FindShape(Mesh mesh, string name)
        {
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string n = mesh.GetBlendShapeName(i);
                if (n.EndsWith(name, StringComparison.OrdinalIgnoreCase) && (n.Length == name.Length || n[n.Length - name.Length - 1] == '/')) return i;
            }
            return -1;
        }

        // The mid-blink corrective, as the rig's driver ties it to FM_EyeBlink: 0 at open and closed, full halfway, on the
        // driver's eased curve (already 79 % at a blink of 30). It keeps the lid on the eyeball's curve on the way down;
        // a straight ramp gave too little of it at the look-down's weights.
        static float Middle(float blink)
        {
            float s = Mathf.Clamp01((blink <= 50f ? blink : 100f - blink) / 50f);
            return 100f * (1.5f * s - 0.5f * s * s * s);
        }

        // ---------- the wink ----------
        // One gesture, everything timed to the head's beat (seconds from its start at WinkTempo 1):
        //   0-0.22    the eyes come to the viewer, the smile starts, the chin lifts a touch and the head leans away (wind-up)
        //   0.22-0.5  the head drops into a tilt toward the winking eye's shoulder with a small nod; the lid falls fast on
        //             the way down (0.37-0.45) and lands with it; the smile peaks with the lips a little open
        //   0.45-0.58 held only briefly, for momentum; the other eye narrows a little (the cheek pushes it)
        //   0.58-0.8  the lid opens as the head comes up, a little past level (a bounce), the mouth closes
        //   0.8-1.7   the head settles; the closed smile stays and fades by 3.2
        static float Window(float t, float a, float b, float c, float d)
        {
            if (t < a || t > d) return 0f;
            if (t < b) return Ease((t - a) / (b - a));
            return t <= c ? 1f : 1f - Ease((t - c) / (d - c));
        }
        // Flat tangents: each key is a held pose, the curve eases in and out of it.
        static readonly AnimationCurve WinkRoll = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.22f, -0.13f),
            new Keyframe(0.52f, 1f), new Keyframe(0.78f, 0.9f), new Keyframe(1.22f, -0.07f), new Keyframe(1.7f, 0f));
        static readonly AnimationCurve WinkNod = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.22f, -0.5f),
            new Keyframe(0.5f, 1f), new Keyframe(0.6f, 0.8f), new Keyframe(0.88f, -0.2f), new Keyframe(1.25f, 0f));
        static readonly AnimationCurve WinkYaw = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.5f, 1f),
            new Keyframe(0.78f, 0.8f), new Keyframe(1.7f, 0f));
        float WinkTime(float now) => (now - _winkStart) * Mathf.Max(0.1f, WinkTempo); // a tempo of 0 from a script would never end
        float WinkFace(float now) => Window(WinkTime(now), 0f, 0.15f, 1.5f, 2.1f);
        float WinkSmile(float now) => Window(WinkTime(now), 0f, 0.5f, 1f, 3.2f);
        float WinkOpen(float now) => Window(WinkTime(now), 0.22f, 0.48f, 0.68f, 1.35f);
        float WinkSmirk(float now) => Window(WinkTime(now), 0.25f, 0.5f, 1f, 3f);
        float WinkLid(float now) => Window(WinkTime(now), 0.37f, 0.45f, 0.58f, 0.8f);

        void StartWink(int side)
        {
            _winkStart = Now; _winkSide = side;
            _reactTarget = 0f; // the wink's smile takes over from any reaction
            if (_logBinding) Debug.Log($"[CharacterLook] {name}: wink ({(side > 0 ? "right" : "left")} eye)");
        }

        // ---------- the face: offsets on the character's own weights ----------
        void UpdateFace(float now, float dt)
        {
            float w = Weight * _fade;
            if (now > _reactEnd) _reactTarget = 0f;
            // Slow in, slower out: expressions that snap read as mechanical.
            _react = Mathf.MoveTowards(_react, _reactTarget, dt / (_reactTarget > _react ? 0.35f : 0.7f));

            _keys.Clear(); _keys.AddRange(_offset.Keys);
            foreach (var k in _keys) _offset[k] = 0f;
            float r = Ease(Mathf.Clamp01(_react)) * Mathf.Max(1f, _react) * ReactionScale;
            if (!SuppressReactions)
            {
                AddReaction(_mood, r);
                float smile = now < _smileUntil ? Mathf.Sin(Mathf.Clamp01(1f - (_smileUntil - now) / _smileLength) * Mathf.PI) : 0f;
                Add("EX_Happy_MClosed", 18f * smile);
                // The expressive head's touches (preview idle), small and on top of everything else here.
                if (TouchBrows > 0f) Add("EX_Surprised_MClosed", TouchBrows);
                if (TouchSmile > 0f) Add("EX_Happy_MClosed", TouchSmile);
                AddSpeechFace();
            }
            // The wink's smile, split between the closed- and open-mouth shapes the way the generator's Mouth Open does,
            // so opening the lips doesn't make the smile bigger; more on the winking side (the copy's one-sided shape).
            float wink = WinkSmileAmount * WinkSmile(now), lips = WinkMouthOpen * WinkOpen(now), smirk = 0.4f * WinkSmirk(now) * w;
            if (!SuppressReactions) { Add("EX_Happy_MClosed", wink * (1f - lips)); Add("EX_Happy", wink * lips); }

            float sinceWink = WinkTime(now);
            float blink = (sinceWink >= 0f && sinceWink < 2f ? 0f : SpeechBlink(BlinkAmount(now))) * w;
            // Ours, both eyes, as a share of what the expression leaves open: the downward gaze, then the blink.
            // Narrow eyes (Sleepy, eye shape sliders) drop less: the drop is a share of a neutral face's closing, and on
            // them the full share covered the iris, so they looked asleep.
            float droop = 1f - (1f - _droop) * (1f - Mathf.Clamp01(TouchLids) * w);
            if (!SuppressReactions && (Yielded & FaceRegion.EyeArea) == 0)
                droop = 1f - (1f - droop) * (1f - Mathf.Clamp01(_speech.Lids) * w);
            if (!float.IsNaN(_lidGap))
                droop = Mathf.Min(droop, Mathf.Max(0f, 1f - LidGapWhenDown / Mathf.Max(_lidGap, 1e-3f)));
            float closed = 1f - (1f - droop) * (1f - blink);
            // Men: FM_EyeBlink shuts the eyes before its full weight on most faces (the eye shape sliders already lower
            // the lids), so "shut" is a little past where the lids meet on this face, not 100: further on, the upper lid
            // and its lash line pushed through the lower lid in every blink. The drop for a downward look is a share of
            // that too (45 % had nearly shut men's eyes).
            if (_captured)
            {
                if (!SuppressReactions) ApplyFace(0f, w);
                IdleBlink(closed, WinkLid(now) * w);
                return;
            }
            ApplyFace(_eyelidBlink ? closed * Mathf.Min(1f, _rigShut + RigShutMargin) : 0f, w);
            if (_lidCopies.Count == 0) return;
            // The winking eye closes fully; the other narrows a little, as it does in a real wink. With the head's blink
            // each eye's halfway shape follows how far that eye is closed.
            float open = Mathf.Clamp(1f - _exprClosure, 0f, 1.3f), winkLid = WinkLid(now) * w;
            float right = open * (1f - (1f - closed) * (1f - winkLid * (_winkSide > 0 ? 1f : 0.2f)));
            float left = open * (1f - (1f - closed) * (1f - winkLid * (_winkSide > 0 ? 0.2f : 1f)));
            float both = Mathf.Min(right, left);
            // The lower lid goes behind the shut lid only as the eye shuts; with the wink's smile on, its own version.
            float smiling = Mathf.Clamp01(WinkSmile(now) * w), tuckR = Shut(right), tuckL = Shut(left);
            ApplyCopyShapes(both, right - both, left - both, Halfway(right), Halfway(left), _winkSide > 0 ? smirk : 0f, _winkSide > 0 ? 0f : smirk,
                tuckR * (1f - smiling), tuckL * (1f - smiling), tuckR * smiling, tuckL * smiling);
        }

        // The lower lid's tuck: none until the lid is 80 % down, full when shut.
        static float Shut(float lid) => Mathf.Clamp01((lid - 0.8f) / 0.2f);

        // The head blink's halfway shape: none open or shut, full when the lid is half down.
        static float Halfway(float lid) => Mathf.Max(0f, 1f - Mathf.Abs(2f * Mathf.Clamp01(lid) - 1f));

        float BlinkAmount(float now)
        {
            var temper = TemperFor(Temperament);
            bool random = !Deterministic;
            if (!random) _nextBlink = Mathf.Max(_nextBlink, now + 0.5f);
            // Eyes far down (at something below): no blink until they look up again, then one soon after.
            if (AutoBlink && random && now >= _nextBlink && -_eyeAngles.y > NoBlinkBelow) _nextBlink = now + 0.4f + Rand * 0.8f;
            if (((AutoBlink && random && now >= _nextBlink) || _blinkRequested) && now - _blinkStart > 0.3f)
            {
                _blinkRequested = false;
                _blinkStart = now;
                _doubleBlink = random && Rand < 0.1f;
                if (random) _nextBlink = now + temper.BlinkMin + Rand * temper.BlinkRange;
            }
            float t = now - _blinkStart;
            if (_doubleBlink && t > 0.26f) t -= 0.26f;
            // Closing is fast, opening slower.
            if (t < 0f) return 0f;
            if (t < 0.06f) return Ease(t / 0.06f);
            if (t < 0.1f) return 1f;
            if (t < 0.24f) return 1f - Ease((t - 0.1f) / 0.14f);
            return 0f;
        }

        void Add(string shape, float w) { _offset.TryGetValue(shape, out float v); _offset[shape] = v + w; }

        void AddReaction(LookReaction reaction, float r)
        {
            switch (reaction)
            {
                // Closed-mouth variants only: the open-mouth ones show teeth, which reads as talking or a grin.
                case LookReaction.Like: Add("EX_Happy_MClosed", LikeSmile * r); Add("EX_Relaxed_MClosed", 10f * r); break;
                case LookReaction.Curious: Add("EX_Surprised_MClosed", 38f * r); Add("EX_Happy_MClosed", 8f * r); break;
                case LookReaction.Unsure: Add("EX_Sad_MClosed", 30f * r); Add("EX_Anger_MClosed", 8f * r); break;
            }
        }

        void ApplyFace(float closed, float weight)
        {
            // Scale reactions down when the character already wears a strong expression.
            float existing = 0f;
            foreach (var s in _drawnShapes)
                if (_shapeState.TryGetValue(s, out var st) && s.Name.StartsWith("EX_", StringComparison.Ordinal))
                    existing = Mathf.Max(existing, st.Base);
            float scale = Mathf.Lerp(1f, 0.4f, Mathf.Clamp01(existing / 60f)) * weight;

            // Expressions first: how far they already close the lids decides how far a blink still has to go. A full
            // blink on top of a sleepy face pushed the lids past shut.
            // The closure is measured on the lid renderer the character draws; at a level without a readable measure the
            // last measurement stands, which only affects how far a blink still has to go on a small face.
            var measure = _drawnLid != null ? _measures[_drawnLid.sharedMesh] : null;
            float closure = 0f;
            foreach (var s in _drawnShapes)
            {
                if (IsBlinkChannel(s.Name)) continue;
                _offset.TryGetValue(s.Name, out float add);
                // Above 100 Unity extrapolates the shape.
                float write = Mathf.Clamp(BaseWeight(s) + add * scale, 0f, 160f);
                Write(s, write);
                if (measure != null && s.Renderer == _drawnLid && measure.Closure.TryGetValue(s.Index, out float k)) closure += k * write / 100f;
            }
            if (measure != null) _exprClosure = Mathf.Clamp(closure, -0.3f, 1f);

            foreach (var s in _drawnShapes)
            {
                if (!IsBlinkChannel(s.Name)) continue;
                float baseW = BaseWeight(s);
                // The eyelid blink: from the character's own Eye Blink value and what the expression closes to fully
                // closed, with the rig's correctives following it the way its rules tie them (the middle one peaks
                // halfway down).
                float open = BaseOf(s.Renderer, BlinkShape);
                float lid = Mathf.Min(open + Mathf.Max(0f, 100f - open - 100f * _exprClosure) * closed, 130f);
                var blinkWeight = s.Name switch
                {
                    BlinkShape => lid,
                    BlinkMiddle => Middle(lid),
                    _ => Mathf.Min(_eyeSizeBig, lid)   // the rig's driver: min(blink, eye size)
                };
                Write(s, closed <= 0f ? baseW : blinkWeight);
            }
        }

        bool SameMesh(Mesh now, Mesh seen) => now == seen || (seen != null && _lidCopies.TryGetValue(seen, out var c) && c.Copy == now)
                                              || (now != null && _lidCopies.TryGetValue(now, out var b) && b.Copy == seen);

        static bool IsBlinkChannel(string name) => name == BlinkShape || name == BlinkMiddle || name == BlinkBig;

        // A channel's own weight, as the generator (or your code) set it: picked up whenever it differs from what we
        // last wrote.
        float BaseWeight(FaceChannel s)
        {
            float w = s.Renderer.GetBlendShapeWeight(s.Index);
            if (_shapeState.TryGetValue(s, out var state) && Mathf.Approximately(w, state.Written)) return state.Base;
            _shapeState[s] = new FaceWeight(w, w);
            return w;
        }

        void Write(FaceChannel s, float write)
        {
            if (Captured && _capture.OwnsExternalExpression(s.Name)) return;
            if (!Mathf.Approximately(write, s.Renderer.GetBlendShapeWeight(s.Index))) s.Renderer.SetBlendShapeWeight(s.Index, write);
            _shapeState[s] = new FaceWeight(_shapeState[s].Base, write);
        }

        float BaseOf(SkinnedMeshRenderer r, string name)
        {
            foreach (var s in _shapes)
                if (s.Renderer == r && s.Name == name && _shapeState.TryGetValue(s, out var st)) return st.Base;
            return 0f;
        }

        // Before a rebuild carries the shown weights over to the new face: takes off what this component added (a blink,
        // lids lowered with the gaze, a smile), or the new face would start with it as its own resting value. A weight
        // your code wrote since stays and is carried over. The next frame adds the blink again.
        internal static void LiftOffFace(CharacterAssembly assembly)
        {
            var looks = new HashSet<CharacterLook>(assembly.Owner.GetComponentsInParent<CharacterLook>(true));
            foreach (var look in assembly.Owner.GetComponentsInChildren<CharacterLook>(true)) looks.Add(look);
            foreach (var look in looks)
                if (look._manager == assembly.Owner) look.LiftOffShapes();
        }

        void LiftOffShapes()
        {
            foreach (var pair in _shapeState)
            {
                var s = pair.Key;
                if (s.Renderer == null || s.Renderer.sharedMesh == null || s.Index >= s.Renderer.sharedMesh.blendShapeCount) continue;
                int i = _renderers.IndexOf(s.Renderer);
                if (i < 0 || i >= _seenMeshes.Count || !SameMesh(s.Renderer.sharedMesh, _seenMeshes[i])) continue;
                if (Captured && _capture.OwnsExternalExpression(s.Name)) continue;
                if (Mathf.Approximately(s.Renderer.GetBlendShapeWeight(s.Index), pair.Value.Written))
                    s.Renderer.SetBlendShapeWeight(s.Index, pair.Value.Base);
            }
        }

        // Puts the character's own weights back, and opens the added lids. onlyUnchanged: not on a renderer that has
        // been given another mesh since the last scan, whose channels are other ones.
        void RestoreFace(bool onlyUnchanged = false)
        {
            foreach (var s in _shapes)
            {
                if (s.Renderer == null || s.Renderer.sharedMesh == null || s.Index >= s.Renderer.sharedMesh.blendShapeCount) continue;
                if (Captured && _capture.OwnsExternalExpression(s.Name)) continue;
                if (onlyUnchanged)
                {
                    int i = _renderers.IndexOf(s.Renderer);
                    if (i < 0 || i >= _seenMeshes.Count || !SameMesh(s.Renderer.sharedMesh, _seenMeshes[i])) continue;
                }
                if (_shapeState.TryGetValue(s, out var st)) s.Renderer.SetBlendShapeWeight(s.Index, st.Base);
            }
            _shapeState.Clear();
            foreach (var r in _renderers)
            {
                if (r == null || r.sharedMesh == null) continue;
                foreach (var c in _lidCopies.Values)
                    if (c.Copy == r.sharedMesh)
                        foreach (int i in new[] { c.Both, c.Right, c.Left, c.MidR, c.MidL, c.SmirkR, c.SmirkL, c.TuckR, c.TuckL, c.TuckWinkR, c.TuckWinkL }) SetWeight(r, i, 0f);
            }
        }

    }
}
