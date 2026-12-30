using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    public partial class CharacterLook
    {
        // ---------- eyeglasses: the lids stay behind them ----------
        // The blink, the wink and its smile would otherwise pass through the lenses and the lower rim (PressBehind).
        // The glasses' own triangles are found through the generator's render groups: the compiled catalog says which
        // items are glasses (the male and female ids differ, and not all of them say "glass"), and a merged group writes
        // each item's triangles in a row, in the order of its sources. An exported prefab has no such record: its lids were made
        // at the export, where the generator still knew (BakeForExport).
        static HashSet<string> _glassesIds;
        static CharacterCatalogSO _glassesCatalog;
        readonly List<GlassesGeometry> _glasses = new List<GlassesGeometry>();
        string _glassesSig = "", _copiesGlassesSig = "";

        void CollectGlasses(CharacterAssembly assembly)
        {
            _glasses.Clear();
            var sig = _glassesSigText.Clear();
            if (LidsStopAtGlasses) sig.Append("on").Append(GlassesMargin.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
            else sig.Append("off");
            var catalog = LidsStopAtGlasses && assembly != null ? CharacterContent.LoadCatalog() : null;
            if (catalog != null)
            {
                if (_glassesIds == null || _glassesCatalog != catalog)
                {
                    _glassesCatalog = catalog;
                    _glassesIds = new HashSet<string>();
                    foreach (var d in catalog.Definitions)
                        if (d != null && d.AccessoryType == "Glasses" && d.DefinitionId != null) _glassesIds.Add(d.DefinitionId);
                }
                foreach (var g in assembly.RenderSet.Groups)
                {
                    var r = g != null ? g.Renderer : null;
                    if (r == null || r.sharedMesh == null || g.Plan == null || g.Plan.Sources == null) continue;
                    if (HatStyleRuntime.Enabled && !g.Artifact.FaceEligible) continue;
                    var sources = g.Plan.Sources;
                    bool wears = false;
                    foreach (var s in sources) wears |= s != null && s.DefinitionId != null && _glassesIds.Contains(s.DefinitionId);
                    if (!wears) continue;
                    var mesh = OriginalMesh(r.sharedMesh);
                    bool perSource = mesh.subMeshCount == sources.Count; // otherwise merged into one submesh
                    var ranges = new List<TriangleRange>();
                    int cursor = 0;
                    for (int i = 0; i < sources.Count; i++)
                    {
                        var s = sources[i];
                        int count = perSource ? (int)mesh.GetIndexCount(i) : SourceIndexCount(catalog, s);
                        if (s != null && s.DefinitionId != null && _glassesIds.Contains(s.DefinitionId))
                        {
                            var range = perSource ? new TriangleRange(i, 0, count) : new TriangleRange(0, cursor, count);
                            ranges.Add(range);
                            sig.Append('|').Append(s.DefinitionId).Append('@').Append(UnityObjectId.Of(mesh));
                        }
                        cursor += count;
                    }
                    var glasses = new GlassesGeometry(r, mesh, ranges);
                    _glasses.Add(glasses);
                }
            }
            if (!SameText(sig, _glassesSig)) _glassesSig = sig.ToString();
        }

        readonly System.Text.StringBuilder _glassesSigText = new System.Text.StringBuilder();

        static bool SameText(System.Text.StringBuilder text, string value)
        {
            if (value == null || text.Length != value.Length) return false;
            for (int i = 0; i < value.Length; i++) if (text[i] != value[i]) return false;
            return true;
        }

        // A source's triangle indices in a merged group: as many as its part's source mesh has in that submesh, for the
        // LOD level the group was built from.
        static int SourceIndexCount(CharacterCatalogSO catalog, GroupSource source)
        {
            if (source == null) return 0;
            try
            {
                var part = catalog.PartAssets[source.PartIndex];
                var geometry = part != null && source.VariantIndex >= 0 && source.VariantIndex < part.Variants.Count ? part.Variants[source.VariantIndex] : null;
                return geometry != null && geometry.SourceMesh != null ? (int)geometry.SourceMesh.GetIndexCount(source.Submesh) : 0;
            }
            catch (Exception) { return 0; }
        }

        Mesh OriginalMesh(Mesh mesh)
        {
            foreach (var kv in _lidCopies) if (kv.Value.Copy == mesh) return kv.Key;
            return mesh;
        }

        // The worn glasses' triangles near the eyes, in this face mesh's space (through the head bone, which both follow).
        List<Vector3> GlassesInMesh(SkinnedMeshRenderer face, Mesh faceMesh, Vector3[] faceVertices, Matrix4x4 headToMesh, Vector3 eyeL, Vector3 eyeR, float spacing, Func<GlassesGeometry, Vector3[]> prepared = null, List<Vector3> into = null)
        {
            var tris = into ?? new List<Vector3>();
            tris.Clear();
            for (int gi = 0; gi < _glasses.Count; gi++)
            {
                var glasses = _glasses[gi];
                var r = glasses.Renderer;
                var mesh = glasses.Mesh;
                if (r == null || mesh == null || !mesh.isReadable) continue;
                Vector3[] positions;
                LensCache cache = null;
                bool skinned = r != face && prepared == null;
                if (skinned && TryCachedLens(gi, r, mesh, headToMesh, eyeL, eyeR, spacing, out cache))
                {
                    if (cache.Filled) { tris.AddRange(cache.Triangles); continue; }
                }
                int first = tris.Count;
                if (r == face) positions = faceVertices;
                else if (prepared != null) positions = prepared(glasses);
                else positions = SkinnedInMesh(r, mesh, headToMesh);
                foreach (var range in glasses.Ranges)
                {
                    var indices = _indexScratch;
                    try { mesh.GetIndices(indices, range.Submesh); }
                    catch (Exception e) { Debug.LogWarning($"[CharacterLook] can't read the glasses on {r.name}: {e.Message}"); continue; }
                    float reach = 0.8f * spacing;
                    for (int i = range.Start; i + 2 < Math.Min(indices.Count, range.Start + range.Count); i += 3)
                    {
                        Vector3 a = positions[indices[i]], b = positions[indices[i + 1]], c = positions[indices[i + 2]];
                        if (Mathf.Min((a - eyeL).magnitude, (a - eyeR).magnitude) > reach) continue;
                        tris.Add(a); tris.Add(b); tris.Add(c);
                    }
                }
                if (cache != null)
                {
                    cache.Triangles.Clear();
                    for (int i = first; i < tris.Count; i++) cache.Triangles.Add(tris[i]);
                    cache.Filled = true;
                }
            }
            return tris;
        }

        readonly List<LensCache> _lensCache = new List<LensCache>();
        readonly List<int> _indexScratch = new List<int>();
        readonly List<Vector3> _lensScratch = new List<Vector3>();
        readonly List<float> _lensInputs = new List<float>();

        bool TryCachedLens(int index, SkinnedMeshRenderer r, Mesh mesh, Matrix4x4 headToMesh, Vector3 eyeL, Vector3 eyeR, float spacing, out LensCache cache)
        {
            cache = null;
            var assembly = _manager != null ? _manager.Assembly : null;
            if (assembly == null) return false;
            RenderGroupInstance group = null;
            foreach (var candidate in assembly.RenderSet.Groups)
                if (candidate.Renderer == r) { group = candidate; break; }
            if (group == null) return false;
            _lensInputs.Clear();
            for (int i = 0; i < 16; i++) _lensInputs.Add(headToMesh[i]);
            for (int i = 0; i < 3; i++) { _lensInputs.Add(eyeL[i]); _lensInputs.Add(eyeR[i]); }
            _lensInputs.Add(spacing);
            foreach (var bone in r.bones)
            {
                var frame = bone != null ? HeadFrom(bone) : Matrix4x4.zero;
                for (int i = 0; i < 16; i++) _lensInputs.Add(frame[i]);
            }
            for (int s = 0; s < mesh.blendShapeCount; s++) _lensInputs.Add(r.GetBlendShapeWeight(s));
            while (_lensCache.Count <= index) _lensCache.Add(null);
            var held = _lensCache[index];
            var artifact = group.Artifact;
            var build = artifact.EditableBuild;
            bool sameGeometry = held != null && held.Artifact == artifact && (build == null ? held.Revision == artifact.Revision
                : held.Vertices == build.VertexRevision && held.Influences == build.InfluenceRevision && held.Frames == build.FrameRevision);
            if (sameGeometry && held.Renderer == r && held.Mesh == mesh && held.Signature == _glassesSig && SameInputs(held.Inputs, _lensInputs))
            {
                cache = held;
                return true;
            }
            cache = held ?? (_lensCache[index] = new LensCache());
            cache.Renderer = r; cache.Mesh = mesh; cache.Revision = artifact.Revision; cache.Artifact = artifact;
            cache.Vertices = build?.VertexRevision ?? 0; cache.Influences = build?.InfluenceRevision ?? 0; cache.Frames = build?.FrameRevision ?? 0;
            cache.Signature = _glassesSig; cache.Filled = false;
            if (cache.Inputs == null || cache.Inputs.Length != _lensInputs.Count) cache.Inputs = new float[_lensInputs.Count];
            _lensInputs.CopyTo(cache.Inputs);
            return false;
        }

        static bool SameInputs(float[] held, List<float> inputs)
        {
            if (held.Length != inputs.Count) return false;
            for (int i = 0; i < held.Length; i++) if (!Same(held[i], inputs[i])) return false;
            return true;
        }

        Vector3[] SkinnedInMesh(SkinnedMeshRenderer r, Mesh mesh, Matrix4x4 headToMesh)
        {
            mesh.GetVertices(_skinRead);
            if (_skinPositions.Length != _skinRead.Count) _skinPositions = new Vector3[_skinRead.Count];
            _skinRead.CopyTo(_skinPositions);
            return SkinPositions(r, mesh, headToMesh, _skinPositions);
        }

        readonly List<Vector3> _skinRead = new List<Vector3>();
        readonly List<Matrix4x4> _skinBindposes = new List<Matrix4x4>();
        Vector3[] _skinPositions = Array.Empty<Vector3>(), _skinDelta = Array.Empty<Vector3>();
        Matrix4x4[] _skinToMesh = Array.Empty<Matrix4x4>();

        Vector3[] SkinPositions(SkinnedMeshRenderer r, Mesh mesh, Matrix4x4 headToMesh, Vector3[] positions)
        {
            if (_skinDelta.Length != positions.Length) _skinDelta = new Vector3[positions.Length];
            var delta = _skinDelta;
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                float weight = r.GetBlendShapeWeight(s);
                if (weight == 0f) continue;
                int frames = mesh.GetBlendShapeFrameCount(s);
                var frameWeights = new float[frames]; var coefficients = new float[frames];
                for (int f = 0; f < frames; f++) frameWeights[f] = mesh.GetBlendShapeFrameWeight(s, f);
                StableMorphSampler.SampleCoefficients(weight, frameWeights, coefficients);
                for (int f = 0; f < frames; f++)
                {
                    if (coefficients[f] == 0f) continue;
                    mesh.GetBlendShapeFrameVertices(s, f, delta, null, null);
                    for (int v = 0; v < positions.Length; v++) positions[v] += delta[v] * coefficients[f];
                }
            }
            var bones = r.bones;
            var bindposes = _skinBindposes;
            mesh.GetBindposes(bindposes);
            if (_skinToMesh.Length != bones.Length) _skinToMesh = new Matrix4x4[bones.Length];
            var toMesh = _skinToMesh;
            for (int b = 0; b < bones.Length; b++) toMesh[b] = bones[b] != null ? headToMesh * HeadFrom(bones[b]) * bindposes[b] : Matrix4x4.zero;
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            for (int v = 0, w = 0; v < positions.Length; v++)
            {
                Vector3 p = positions[v], sum = Vector3.zero;
                for (int end = w + counts[v]; w < end; w++) sum += toMesh[weights[w].boneIndex].MultiplyPoint3x4(p) * weights[w].weight;
                positions[v] = sum;
            }
            return positions;
        }

        PreparedLensContacts PrepareLensContacts(SkinnedMeshRenderer renderer, FaceState state)
        {
            var assembly = _manager.Assembly; var resolved = assembly.Current;
            var catalog = CharacterContent.LoadCatalog();
            if (resolved == null || resolved.GlassesDefinitionId == null || resolved.GlassesChinDown >= 1f || !HatFit.CanFit(catalog, resolved.HatDefinitionId)) return null;
            foreach (var glasses in _glasses)
            {
                if (glasses.Renderer == renderer) return null;
                var build = assembly.RenderSet.Groups.FirstOrDefault(g => g.Renderer == glasses.Renderer)?.Artifact.EditableBuild;
                if (build == null || !build.TryPlaceLensVertices(Matrix4x4.identity, new Vector3[glasses.Mesh.vertexCount])) return null;
            }
            // The poses themselves are made as the glasses reach each one (PreparedLensContacts.For).
            return new PreparedLensContacts(state);
        }

        // Keeps the closed lids (and the wink's smile) a margin behind worn glasses without changing how far they close.
        // The end of each point's move is pressed straight back, against the face's forward, as far as it would come
        // within the margin of the glasses in front of it: lashes and lids lie flat behind the lens, the way real ones
        // brush against it, and how far the lid comes down stays as it was, so the closed eye keeps its shape.
        // (Stopping each point short along its own move left the lid's edge at a different height per point: a zigzag
        // of lid and lashes when the eyes sat far forward and the glasses close, 2026-11-24.) The press follows the
        // glasses' smooth inner side, so neighbouring points stay together. What is left after it, a move that crosses
        // the glasses on its way although its end is behind them, is held back by one share for the whole of that
        // side's move, never point by point. Returns how many points were pressed; deepest: the most (mesh units);
        // least: the smallest share left after the hold (1: none).
        static int PressBehind(Vector3[] pos, Vector3[] delta, float[] weight, float[] rightSide, List<Vector3> tris, Vector3 forward, float margin, out float deepest, out float least, FaceTriangleIndex index = null, PressRecord record = null)
        {
            deepest = 0f; least = 1f;
            int n = pos.Length, triCount = tris.Count / 3;
            if (index != null)
            {
                if (record != null)
                {
                    record.Before = (Vector3[])delta.Clone(); record.Moving = new bool[n]; record.Share = new float[n]; record.Pressed = new Vector3[n];
                }
                return index.Press(pos, delta, weight, rightSide, forward, margin, record?.Share, record?.Moving, record?.Pressed, out deepest, out least);
            }
            var lo = new Vector3[triCount]; var hi = new Vector3[triCount];
            for (int k = 0; k < triCount; k++)
            {
                Vector3 a = tris[3 * k], b = tris[3 * k + 1], c = tris[3 * k + 2];
                lo[k] = Vector3.Min(a, Vector3.Min(b, c)); hi[k] = Vector3.Max(a, Vector3.Max(b, c));
            }
            System.Func<Vector3, Vector3, float, float> first = (from, dir, length) =>
            {
                Vector3 to = from + dir * length, segLo = Vector3.Min(from, to), segHi = Vector3.Max(from, to);
                float nearest = float.MaxValue;
                for (int k = 0; k < triCount; k++)
                {
                    if (lo[k].x > segHi.x || lo[k].y > segHi.y || lo[k].z > segHi.z || hi[k].x < segLo.x || hi[k].y < segLo.y || hi[k].z < segLo.z) continue;
                    if (RayTriangle(from, dir, tris[3 * k], tris[3 * k + 1], tris[3 * k + 2], out float t) && t < nearest) nearest = t;
                }
                return nearest;
            };
            if (record != null)
            {
                record.Before = (Vector3[])delta.Clone(); record.Moving = new bool[n]; record.Share = new float[n];
                for (int v = 0; v < n; v++) record.Share[v] = 1f;
            }
            int pressed = 0;
            var moving = new List<int>();
            for (int v = 0; v < n; v++)
            {
                if (!PressPoint(pos[v], ref delta[v], weight != null ? weight[v] : 1f, forward, margin, first, out bool hit, out float need)) continue;
                moving.Add(v);
                if (!hit) continue;
                deepest = Mathf.Max(deepest, need);
                pressed++;
            }
            if (record != null) record.Pressed = (Vector3[])delta.Clone();
            // The safety net: a move that still meets the glasses on its way holds the whole side back by one share. A
            // point already in front of the glasses with the eyes open (the tip of a long lash through a lens that sits
            // close) is left out: pressed behind them, it crosses them on its way whatever the share.
            float shareR = 1f, shareL = 1f;
            foreach (int v in moving)
            {
                float share = ShareOf(pos[v], delta[v], weight != null ? weight[v] : 1f, forward, margin, first);
                if (record != null) { record.Moving[v] = true; record.Share[v] = share; }
                if (rightSide[v] > 0.5f) shareR = Mathf.Min(shareR, share); else shareL = Mathf.Min(shareL, share);
            }
            if (shareR < 1f || shareL < 1f)
                foreach (int v in moving) delta[v] *= rightSide[v] > 0.5f ? shareR : shareL;
            least = Mathf.Min(shareR, shareL);
            return pressed;
        }

        static bool PressPoint(Vector3 pos, ref Vector3 delta, float w, Vector3 forward, float margin, System.Func<Vector3, Vector3, float, float> first, out bool hit, out float need)
        {
            hit = false; need = 0f;
            Vector3 move = delta * w;
            float length = move.magnitude;
            if (length < 1e-6f || w < 1e-3f) return false;
            float back = Mathf.Max(0f, Vector3.Dot(move, forward)) + margin;
            float at = first(pos + move - forward * back, forward, back + margin);
            if (at > back + margin) return true;
            need = margin - (at - back);
            delta -= forward * (need / w);
            hit = true;
            return true;
        }

        static float ShareOf(Vector3 pos, Vector3 delta, float w, Vector3 forward, float margin, System.Func<Vector3, Vector3, float, float> first)
        {
            Vector3 move = delta * w;
            float length = move.magnitude;
            if (length < 1e-6f || first(pos, -forward, length) <= length) return 1f;
            float at = first(pos, move / length, length);
            if (at > length) return 1f;
            return Mathf.Clamp01((at - margin) / length);
        }

        static Vector3[] Repress(PressRecord record, Vector3[] pos, List<int> changed, float[] rightSide, Vector3 forward, float margin, FaceTriangleIndex index)
        {
            if (changed == null)
            {
                var values = record.Limited;
                Array.Copy(record.Before, values, values.Length);
                index.Press(pos, values, null, rightSide, forward, margin, record.Share, record.Moving, record.Pressed, out _, out _);
                return values;
            }
            System.Func<Vector3, Vector3, float, float> first = index.First;
            foreach (int v in changed)
            {
                var delta = record.Before[v];
                record.Moving[v] = PressPoint(pos[v], ref delta, 1f, forward, margin, first, out _, out _);
                record.Pressed[v] = delta;
                record.Share[v] = record.Moving[v] ? ShareOf(pos[v], delta, 1f, forward, margin, first) : 1f;
            }
            return SideLimited(record, rightSide);
        }

        static Vector3[] SideLimited(PressRecord record, float[] rightSide)
        {
            float shareR = 1f, shareL = 1f;
            for (int v = 0; v < rightSide.Length; v++)
            {
                if (!record.Moving[v]) continue;
                if (rightSide[v] > 0.5f) shareR = Mathf.Min(shareR, record.Share[v]); else shareL = Mathf.Min(shareL, record.Share[v]);
            }
            var result = record.Limited;
            Array.Copy(record.Pressed, result, result.Length);
            if (shareR < 1f || shareL < 1f)
                for (int v = 0; v < result.Length; v++)
                    if (record.Moving[v]) result[v] *= rightSide[v] > 0.5f ? shareR : shareL;
            return result;
        }

        // ---------- the glasses style's chin ----------
        // With the glasses style (GlassesStyleSettings): glasses worn low come with the chin a little down,
        // so she looks over them at what she looks at; the eyes still aim at it, as the head's other turns leave them.
        // The angle comes from the generator's character (GlassesPlacement.ChinDegrees: none without glasses or at 0) and
        // follows a change of the glasses style smoothly, like the rest of the head. Split over neck and head 40 / 60:
        // on the head alone the chin tucks back into the neck.
        const float ChinNeckShare = 0.4f;
        // Without a generator behind the character (an exported prefab): the angle it had at the export. Export as Prefab
        // writes it on the prefab's Character Idle (it adds no Character Look); this field is for a Character Look an
        // export would set up itself, and wins when it is not 0.
        [SerializeField, HideInInspector] internal float GlassesChin;
        ResolvedCharacter _chinFor; bool _chinRead; float _chinTarget, _chin, _chinVel;
        Animator _chinIdleFor; CharacterIdle _chinIdle;

        float ExportedChin()
        {
            if (GlassesChin != 0f) return GlassesChin;
            if (_chinIdleFor != _animator || (_chinIdle == null && !ReferenceEquals(_chinIdle, null)))
            {
                _chinIdleFor = _animator;
                _chinIdle = _animator != null ? _animator.GetComponentInParent<CharacterIdle>(true) : null;
                if (_chinIdle == null) _chinIdle = GetComponentInParent<CharacterIdle>(true);
                if (_chinIdle == null) _chinIdle = GetComponentInChildren<CharacterIdle>(true);
            }
            return _chinIdle != null ? _chinIdle.GlassesChin : 0f;
        }

        // headPitch: the head's target pitch this frame; the chin eases toward what the look leaves of it (GlassesChinRoom).
        void UpdateGlassesChin(float dt, float headPitch, Vector3 look, bool snap)
        {
            var assembly = _manager != null ? _manager.Assembly : null;
            if (assembly == null) _chinTarget = ExportedChin();
            else if (!_chinRead || !ReferenceEquals(assembly.Current, _chinFor))
            {
                _chinFor = assembly.Current; _chinRead = true;
                _chinTarget = _chinFor != null ? GlassesPlacement.ChinDegrees(_chinFor, CharacterContent.LoadCatalog()) : 0f;
            }
            if (_chinTarget == 0f && Mathf.Abs(_chin) < 0.01f) { _chin = 0f; _chinVel = 0f; return; }
            float goal = Mathf.Min(_chinTarget, GlassesChinRoom(headPitch, look));
            if (snap) { _chin = goal; _chinVel = 0f; }
            else _chin = Mathf.SmoothDamp(_chin, goal, ref _chinVel, HeadSmooth, Mathf.Infinity, dt);
        }

        // The chin lives inside the head's own reach (2026-11-20). It was added on top of the head's limited turn: with a
        // target 30 degrees up the eyes hit their limit 10 to 12 degrees short, and with one 30 degrees down the head bowed
        // 22 degrees against its 14. So, from the head's target pitch this frame (before smoothing):
        // - up: the chin gives way as far as the eyes, solved after the head, would otherwise pass Eye Up (less a degree);
        //   a target level with the eyes leaves the whole chin;
        // - down: the head bows to the chin or to its own look, whichever is deeper, never both added, and never past
        //   Head Down. A look down then needs no extra bow until it goes deeper than the chin.
        // The chin eases to it with the head's own smoothing, so a target that moves or jumps moves it without a pop.
        const float ChinEyeMargin = 1f;
        float GlassesChinRoom(float headPitch, Vector3 look)
        {
            float lookPitch = look != Vector3.zero ? Angles(EyeCenter, look).y : headPitch;
            float up = headPitch - lookPitch + EyeUp - ChinEyeMargin;
            float down = Mathf.Min(Mathf.Max(0f, headPitch + _chinTarget), HeadDown + headPitch);
            return Mathf.Max(0f, Mathf.Min(up, down));
        }

        // The chin's angle now (degrees down), and where it is going.
        internal float GlassesChinNow => _chin;
        internal float GlassesChinTarget => _chinTarget;

        // Moller-Trumbore, both faces.
        static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-12f) return false;
            float inv = 1f / det;
            Vector3 s = origin - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(dir, q) * inv;
            if (w < 0f || u + w > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t >= 0f;
        }

    }
}
