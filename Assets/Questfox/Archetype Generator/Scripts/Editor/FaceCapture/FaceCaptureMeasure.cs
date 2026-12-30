using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    internal sealed class FaceCaptureMeasure : IDisposable
    {
        internal const float InteriorCell = 0.002f;

        private const string EyeCoverCriterion = "Q1 eye cover";
        private const string LipOpeningCriterion = "Q4 lip opening";
        private const string LipCrossingCriterion = "Q4 lip crossing";
        private const float SealedLipArea = 5f;
        private const float InteriorReach = 0.8f;

        private readonly CharacterAssembly _assembly;
        private readonly CharacterFaceCapture _capture;
        private readonly bool _ownsCapture;
        private readonly SkinnedMeshRenderer _face;
        private readonly SkinnedMeshRenderer _source;
        private readonly Mesh _baked = new Mesh();
        private readonly Mesh _itemBake = new Mesh();
        private readonly Dictionary<string, int> _shapes = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _empty = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<SavedWeights> _saved = new List<SavedWeights>();
        private readonly string _body;
        private readonly string _faceName;
        private readonly int _level;
        private readonly GeometryArtifact _artifact;
        private readonly int _facePartIndex;
        private readonly Quaternion _basis;
        private readonly Vector3 _forward;
        private readonly Vector3 _up;
        private readonly Vector3 _right;
        private readonly Vector3 _limits;
        private readonly FaceMouthFrame _frame;
        private readonly FaceMeshWeld _weld;
        private readonly Vector3[] _eyeCentre = new Vector3[2];
        private readonly float[] _eyeRadius = new float[2];
        private readonly List<int>[] _upperRim = { new List<int>(), new List<int>() };
        private readonly List<int>[] _lowerRim = { new List<int>(), new List<int>() };
        private readonly List<ItemPart> _items = new List<ItemPart>();
        private readonly Dictionary<Transform, Quaternion> _savedBones = new Dictionary<Transform, Quaternion>();
        private readonly Dictionary<Transform, Vector3> _savedBonePositions = new Dictionary<Transform, Vector3>();
        private Vector3[] _eyeRest = Array.Empty<Vector3>();
        private int[] _eyeSide = Array.Empty<int>();
        private Vector3[] _itemRest = Array.Empty<Vector3>();
        private bool _hasMouth;
        private Vector3[] _open = Array.Empty<Vector3>();
        private Vector3 _mouthCentre;
        private Vector2 _mouthHalf;
        private Vector3[] _itemVertices = Array.Empty<Vector3>();
        private int[] _itemTriangles = Array.Empty<int>();
        private int[] _occluderTriangles = Array.Empty<int>();
        private Vector3[] _interiorOrigins = Array.Empty<Vector3>();
        private Vector3[] _interiorDirections = Array.Empty<Vector3>();
        private int[] _measureVertices = Array.Empty<int>();
        private FaceRayIndex _faceIndex;
        private FaceRayIndex _lidIndex;
        private FaceRayIndex _occluderIndex;
        private FaceRayIndex _itemIndex;
        private FaceSeeThroughRays _seeThrough;

        internal readonly int[] Triangles;
        internal readonly Vector3[] Rest;
        private readonly int[] _allTriangles;

        private sealed class ItemPart
        {
            internal SkinnedMeshRenderer Renderer;
            internal int Offset;
            internal int Count;
        }

        private sealed class SavedWeights
        {
            internal readonly SkinnedMeshRenderer Renderer;
            internal readonly float[] Weights;

            internal SavedWeights(SkinnedMeshRenderer renderer, float[] weights)
            {
                Renderer = renderer;
                Weights = weights;
            }
        }

        internal FaceCaptureMeasure(CharacterAssembly assembly, SkinnedMeshRenderer face, string body, string faceName, int level)
            : this(assembly, new FaceCaptureLevelFace(assembly, face, level), body, faceName)
        {
        }

        internal FaceCaptureMeasure(CharacterAssembly assembly, FaceCaptureLevelFace face, string body, string faceName)
        {
            _assembly = assembly;
            _face = face.Renderer;
            _source = face.Source;
            _body = body;
            _faceName = faceName;
            _level = face.Level;
            _artifact = face.Artifact;
            _facePartIndex = face.FacePartIndex >= 0 ? face.FacePartIndex : DerivePartIndex(_artifact);
            var mesh = _face.sharedMesh;
            if (mesh == null || !mesh.isReadable) throw new InvalidOperationException(_face.name + ": the face mesh is not readable.");
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string name = mesh.GetBlendShapeName(i);
                _shapes[name] = i;
                if (FaceCaptureShapes.TryParseExact(name, out _) && IsEmpty(mesh, i)) _empty.Add(name);
            }
            if (_artifact != null)
                foreach (var channel in _artifact.LiveChannels)
                    if (channel.Domain == LiveChannelDomain.Capture && channel.DomainIndex >= 0 && channel.DomainIndex < FaceCaptureShapes.OutputCount)
                        _shapes[FaceCaptureShapes.NameOf(channel.DomainIndex)] = channel.MeshChannelIndex;

            _capture = assembly.AttachedCapture;
            if (_capture == null && assembly.Owner != null)
            {
                _capture = assembly.Owner.gameObject.AddComponent<CharacterFaceCapture>();
                _ownsCapture = true;
                _capture.Attach(assembly.Owner);
            }
            if (_capture == null) throw new InvalidOperationException("Face capture measurement needs a captured character owner.");

            var animator = assembly.Rig.Animator;
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) throw new InvalidOperationException("The character has no humanoid head bone.");
            _basis = CharacterLook.TPoseHead(animator, out Vector3 tposeForward, out Vector3 tposeUp)
                ? Quaternion.LookRotation(head.TransformDirection(tposeForward), head.TransformDirection(tposeUp))
                : Quaternion.LookRotation(animator.transform.forward, animator.transform.up);
            _forward = _basis * Vector3.forward;
            _up = _basis * Vector3.up;
            _right = _basis * Vector3.right;
            _limits = Limits(assembly);
            _frame = new FaceMouthFrame(animator.transform.position, _basis);

            _allTriangles = SurfaceTransfer.Triangles(mesh);
            Triangles = FacePartTriangles(mesh.vertexCount);
            SaveState();
            Rest = Bake(null);
            _weld = new FaceMeshWeld(Rest, Triangles);
            var eyes = new[] { animator.GetBoneTransform(HumanBodyBones.LeftEye), animator.GetBoneTransform(HumanBodyBones.RightEye) };
            if (eyes[0] == null) eyes[0] = head.Find("LeftEye");
            if (eyes[1] == null) eyes[1] = head.Find("RightEye");
            ReadEyes(face.Eyes, eyes);
            FindRims(eyes);
            ReadItems(assembly);
            FindMouth();
            if (Triangles.Length > 0) _faceIndex = new FaceRayIndex(Rest, Triangles);
            var lids = LidTriangles();
            if (lids.Length > 0) _lidIndex = new FaceRayIndex(Rest, lids);
            BuildOccluderIndex();
            if (_hasMouth && _occluderIndex != null && _faceIndex != null)
                _seeThrough = new FaceSeeThroughRays(_occluderIndex, _faceIndex, _interiorOrigins, _interiorDirections, InteriorReach);
        }

        public void Dispose()
        {
            if (_ownsCapture && _capture != null) Object.DestroyImmediate(_capture);
            RestoreState();
            _faceIndex?.Dispose();
            _lidIndex?.Dispose();
            _occluderIndex?.Dispose();
            _itemIndex?.Dispose();
            Object.DestroyImmediate(_baked);
            Object.DestroyImmediate(_itemBake);
        }

        internal bool Provides(string shape) => _shapes.ContainsKey(shape) && !_empty.Contains(shape);

        internal int OutputCount => Present().Count();

        internal int JawMouthOutputCount => Present().Count(output => FaceCaptureShapes.RegionOf(output) == FaceRegion.JawMouth);

        internal FaceMouthFrame Frame => _frame;

        internal IReadOnlyList<int> UpperLidRim(int side) => _upperRim[side];

        internal IReadOnlyList<int> LowerLidRim(int side) => _lowerRim[side];

        private static bool IsEmpty(Mesh mesh, int shape)
        {
            var deltas = new Vector3[mesh.vertexCount];
            for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
            {
                mesh.GetBlendShapeFrameVertices(shape, frame, deltas, null, null);
                foreach (var delta in deltas) if (delta != Vector3.zero) return false;
            }
            return true;
        }

        private readonly struct PartRange
        {
            internal readonly int First;
            internal readonly int Count;

            internal PartRange(int first, int count)
            {
                First = first;
                Count = count;
            }

            internal bool Contains(int vertex) => vertex >= First && vertex < First + Count;
        }

        private static int DerivePartIndex(GeometryArtifact artifact)
        {
            if (artifact == null) return -1;
            var counts = new Dictionary<int, int>();
            foreach (var channel in artifact.LiveChannels)
            {
                if (channel.Domain != LiveChannelDomain.Capture || channel.SourcePartIndex < 0) continue;
                counts.TryGetValue(channel.SourcePartIndex, out int count);
                counts[channel.SourcePartIndex] = count + 1;
            }
            int best = -1, bestCount = 0;
            foreach (var pair in counts)
                if (pair.Value > bestCount) { best = pair.Key; bestCount = pair.Value; }
            return best;
        }

        private static PartRange? Range(GeometryArtifact artifact, int partIndex)
        {
            if (artifact == null || partIndex < 0) return null;
            foreach (var range in artifact.PartRanges)
                if (range.PartIndex == partIndex) return new PartRange(range.FirstVertex, range.VertexCount);
            return null;
        }

        private int[] FacePartTriangles(int vertexCount)
        {
            var partRange = Range(_artifact, _facePartIndex);
            if (!partRange.HasValue)
            {
                _measureVertices = _allTriangles.Length == 0 ? Array.Empty<int>() : Enumerable.Range(0, vertexCount).ToArray();
                return _allTriangles;
            }
            var range = partRange.Value;
            var faceTriangles = new List<int>(_allTriangles.Length);
            for (int t = 0; t < _allTriangles.Length; t += 3)
                if (range.Contains(_allTriangles[t]) && range.Contains(_allTriangles[t + 1]) && range.Contains(_allTriangles[t + 2]))
                {
                    faceTriangles.Add(_allTriangles[t]);
                    faceTriangles.Add(_allTriangles[t + 1]);
                    faceTriangles.Add(_allTriangles[t + 2]);
                }
            _measureVertices = faceTriangles.Count == 0 ? Array.Empty<int>() : Enumerable.Range(range.First, range.Count).ToArray();
            return faceTriangles.ToArray();
        }

        private void SaveState()
        {
            foreach (var group in _assembly.RenderSet.Groups)
                SaveRenderer(group.Renderer);
            SaveRenderer(_face);
            SaveRenderer(_source);
            var animator = _assembly.Rig.Animator;
            if (animator == null) return;
            foreach (var bone in new[]
            {
                animator.GetBoneTransform(HumanBodyBones.Head),
                animator.GetBoneTransform(HumanBodyBones.Neck),
                animator.GetBoneTransform(HumanBodyBones.LeftEye),
                animator.GetBoneTransform(HumanBodyBones.RightEye)
            })
            {
                if (bone == null) continue;
                _savedBones[bone] = bone.localRotation;
                _savedBonePositions[bone] = bone.localPosition;
            }
        }

        private void SaveRenderer(SkinnedMeshRenderer renderer)
        {
            if (renderer == null || renderer.sharedMesh == null || _saved.Exists(entry => entry.Renderer == renderer)) return;
            var mesh = renderer.sharedMesh;
            var weights = new float[mesh.blendShapeCount];
            for (int i = 0; i < weights.Length; i++) weights[i] = renderer.GetBlendShapeWeight(i);
            _saved.Add(new SavedWeights(renderer, weights));
        }

        private void RestoreState()
        {
            foreach (var saved in _saved)
            {
                var renderer = saved.Renderer;
                if (renderer == null || renderer.sharedMesh == null) continue;
                for (int i = 0; i < saved.Weights.Length && i < renderer.sharedMesh.blendShapeCount; i++) renderer.SetBlendShapeWeight(i, saved.Weights[i]);
            }
            foreach (var pair in _savedBones)
                if (pair.Key != null) pair.Key.localRotation = pair.Value;
            foreach (var pair in _savedBonePositions)
                if (pair.Key != null) pair.Key.localPosition = pair.Value;
            _savedBones.Clear();
            _savedBonePositions.Clear();
        }

        internal Vector3[] Bake(IReadOnlyDictionary<string, float> weights)
        {
            ApplyPose(weights);
            CopyWeights(_face, _source);
            _face.BakeMesh(_baked, true);
            var vertices = _baked.vertices;
            var matrix = _face.transform.localToWorldMatrix;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
            return vertices;
        }

        private void ApplyPose(IReadOnlyDictionary<string, float> weights)
        {
            var frame = new FaceCaptureFrame();
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++) frame.Set(output, 0f);
            if (weights != null)
                foreach (var pair in weights)
                    if (FaceCaptureShapes.TryParseExact(pair.Key, out int output)) frame.Set(output, pair.Value * .01f);
            foreach (var group in _assembly.RenderSet.Groups)
            {
                if (group.Plan.LevelIndex != 0 || group.Renderer == null || group.Renderer.sharedMesh == null) continue;
                var mesh = group.Renderer.sharedMesh;
                for (int channel = 0; channel < mesh.blendShapeCount; channel++)
                {
                    string name = mesh.GetBlendShapeName(channel);
                    if (!name.StartsWith("EX_", StringComparison.OrdinalIgnoreCase)) continue;
                    group.Renderer.SetBlendShapeWeight(channel, Weight(weights, name));
                }
            }
            _capture.EvaluateLogicalPose(frame);
            _assembly.RendererAnimation.Apply(_assembly.Rig, -1);
        }

        private static float Weight(IReadOnlyDictionary<string, float> weights, string name)
        {
            if (weights == null) return 0f;
            return weights.TryGetValue(name, out float value) ? value : 0f;
        }

        private static void CopyWeights(SkinnedMeshRenderer target, SkinnedMeshRenderer source)
        {
            if (target == source || target == null || source == null || target.sharedMesh == null || source.sharedMesh == null) return;
            var targetMesh = target.sharedMesh;
            var sourceMesh = source.sharedMesh;
            for (int channel = 0; channel < targetMesh.blendShapeCount; channel++)
            {
                int origin = sourceMesh.GetBlendShapeIndex(targetMesh.GetBlendShapeName(channel));
                if (origin < 0) continue;
                float weight = source.GetBlendShapeWeight(origin);
                if (target.GetBlendShapeWeight(channel) != weight) target.SetBlendShapeWeight(channel, weight);
            }
        }

        internal List<FaceCaptureValidationRow> EyeCover(bool allGazes)
        {
            var rows = new List<FaceCaptureValidationRow>();
            if (_lidIndex == null || _eyeRest.Length == 0 || !Provides("eyeBlinkLeft") || !Provides("eyeBlinkRight"))
            {
                rows.Add(NotMeasurable(EyeCoverCriterion, _lidIndex == null ? "no head surface triangles" : _eyeRest.Length == 0 ? "no readable eye mesh" : "no eyeBlink shapes"));
                return rows;
            }
            foreach (var (label, gaze, look) in Gazes(allGazes))
            {
                var weights = Weights(look);
                weights["eyeBlinkLeft"] = 100f;
                weights["eyeBlinkRight"] = 100f;
                rows.AddRange(EyeCover("eyeBlink 1, gaze " + label, weights, gaze));
            }
            return rows;
        }

        internal List<FaceCaptureValidationRow> EyeCover(string set, IReadOnlyDictionary<string, float> weights, Vector2 gaze)
        {
            var views = new[]
            {
                _forward,
                Quaternion.AngleAxis(20f, _up) * _forward,
                Quaternion.AngleAxis(-20f, _up) * _forward,
                Quaternion.AngleAxis(20f, _right) * _forward,
                Quaternion.AngleAxis(-20f, _right) * _forward
            };
            var rows = new List<FaceCaptureValidationRow>();
            _lidIndex.Update(Bake(weights));
            var eyes = EyeVertices(gaze);
            for (int side = 0; side < 2; side++)
            {
                var front = new List<int>();
                for (int i = 0; i < eyes.Length; i++)
                    if (_eyeSide[i] == side && Vector3.Dot(eyes[i] - _eyeCentre[side], _forward) > 0.2f * _eyeRadius[side]) front.Add(i);
                if (front.Count == 0)
                {
                    rows.Add(NotMeasurable(EyeCoverCriterion, "no visible eyeball vertices" + Side(side)));
                    continue;
                }
                var origins = new Vector3[front.Count * views.Length];
                var directions = new Vector3[origins.Length];
                for (int i = 0; i < front.Count; i++)
                    for (int view = 0; view < views.Length; view++)
                    {
                        origins[i * views.Length + view] = eyes[front[i]] + views[view] * 0.0002f;
                        directions[i * views.Length + view] = views[view];
                    }
                var hits = _lidIndex.FirstHits(origins, directions, 0.3f, false);
                int visible = 0;
                for (int i = 0; i < front.Count; i++)
                    for (int view = 0; view < views.Length; view++)
                        if (float.IsInfinity(hits[i * views.Length + view])) { visible++; break; }
                rows.Add(Row(EyeCoverCriterion, set + Side(side), visible, 0f, "vertices"));
            }
            return rows;
        }

        internal List<FaceCaptureValidationRow> IrisVisibility()
        {
            const string criterion = "Q2 iris visibility";
            var rows = new List<FaceCaptureValidationRow>();
            if (_lidIndex == null || _eyeRest.Length == 0)
            {
                rows.Add(NotMeasurable(criterion, _lidIndex == null ? "no head surface triangles" : "no readable eye mesh"));
                return rows;
            }
            foreach (var (label, gaze, look) in Gazes(true).Skip(1))
            {
                _lidIndex.Update(Bake(Weights(look)));
                var eyes = EyeVertices(gaze);
                Vector3 direction = FaceCaptureMath.EyeTurn(_basis, gaze) * _forward;
                for (int side = 0; side < 2; side++)
                {
                    var iris = new List<int>();
                    for (int i = 0; i < eyes.Length; i++)
                        if (_eyeSide[i] == side && Vector3.Angle(_eyeRest[i] - _eyeCentre[side], _forward) <= 25f) iris.Add(i);
                    if (iris.Count == 0)
                    {
                        rows.Add(NotMeasurable(criterion, "no iris vertices" + Side(side)));
                        continue;
                    }
                    var origins = iris.Select(i => eyes[i] + direction * 0.0002f).ToArray();
                    var directions = Enumerable.Repeat(direction, iris.Count).ToArray();
                    var hits = _lidIndex.FirstHits(origins, directions, 0.3f, false);
                    float hidden = hits.Count(hit => !float.IsInfinity(hit)) / (float)iris.Count;
                    rows.Add(Row(criterion, "open, gaze " + label + Side(side), hidden, 0.35f, "fraction"));
                }
            }
            return rows;
        }

        internal List<FaceCaptureValidationRow> LidOvershoot()
        {
            if (!Provides("eyeBlinkLeft") || !Provides("eyeBlinkRight"))
                return new List<FaceCaptureValidationRow> { NotMeasurable("Q3 lid overshoot", "no eyeBlink shapes") };
            var rows = LidOvershoot("eyeBlink 1", new Dictionary<string, float> { ["eyeBlinkLeft"] = 100f, ["eyeBlinkRight"] = 100f });
            for (int slot = 0; slot < ExpressionWeights.WeightCount; slot++)
            {
                string emotion = EmotionShape(slot);
                if (emotion == null) continue;
                var weights = new Dictionary<string, float> { [emotion] = 100f, ["eyeBlinkLeft"] = 100f, ["eyeBlinkRight"] = 100f };
                rows.AddRange(LidOvershoot("eyeBlink 1 + " + emotion, weights));
            }
            return rows;
        }

        internal List<FaceCaptureValidationRow> LidOvershoot(string set, Dictionary<string, float> weights) => LidOvershoot(set, Bake(weights));

        internal List<FaceCaptureValidationRow> LidOvershoot(string set, Vector3[] face)
        {
            const string criterion = "Q3 lid overshoot";
            var rows = new List<FaceCaptureValidationRow>();
            for (int side = 0; side < 2; side++)
            {
                if (_upperRim[side].Count < 2 || _lowerRim[side].Count < 2)
                {
                    rows.Add(NotMeasurable(criterion, "no eye opening loop" + Side(side)));
                    continue;
                }
                rows.Add(Row(criterion, set + Side(side), Overshoot(face, side) * 1000f, 1f, "mm"));
            }
            return rows;
        }

        private FaceMouthSurface _mouth;

        internal FaceMouthSurface CreateMouthSurface(FaceMouthSurface reference = null)
        {
            if (!Provides("jawOpen")) throw new InvalidOperationException("no jawOpen shape");
            return _mouth ??= new FaceMouthSurface(this, _frame, _open, reference);
        }

        internal List<FaceCaptureValidationRow> LipContact(FaceCaptureMeasure full = null)
        {
            var rows = new List<FaceCaptureValidationRow>();
            FaceMouthSurface mouth;
            try
            {
                mouth = CreateMouthSurface(full?._mouth);
            }
            catch (InvalidOperationException unsupported)
            {
                rows.Add(NotMeasurable(LipOpeningCriterion, unsupported.Message));
                rows.Add(NotMeasurable(LipCrossingCriterion, unsupported.Message));
                return rows;
            }
            var sets = new (string label, string[] shapes)[]
            {
                ("mouthClose 1 + jawOpen 1", new[] { "mouthClose", "jawOpen" }),
                ("mouthPress L+R 1", new[] { "mouthPressLeft", "mouthPressRight" }),
                ("viseme_PP 1", new[] { "viseme_PP" })
            };
            foreach (var (label, shapes) in sets)
            {
                if (!shapes.All(Provides))
                {
                    rows.Add(NotMeasurable(LipOpeningCriterion, label + " missing"));
                    continue;
                }
                var face = Bake(shapes.ToDictionary(shape => shape, shape => 100f));
                try
                {
                    rows.Add(Row(LipOpeningCriterion, label, mouth.Aperture(face), SealedLipArea, "mm²"));
                }
                catch (InvalidOperationException unsupported)
                {
                    rows.Add(NotMeasurable(LipOpeningCriterion, label + ": " + unsupported.Message));
                }
            }
            rows.Add(Row(LipCrossingCriterion, "jawOpen 1", mouth.Crossings(_open).Count, 0f, "edges"));
            return rows;
        }

        internal List<FaceCaptureValidationRow> MouthInterior(float[] weights)
        {
            const string criterion = "Q5 mouth interior";
            var rows = new List<FaceCaptureValidationRow>();
            if (!_hasMouth || _seeThrough == null || _seeThrough.Baseline == 0)
            {
                rows.Add(NotMeasurable(criterion, !_hasMouth ? "no jawOpen shape" : "no mouth ray hits the head or its items at rest"));
                return rows;
            }
            foreach (int output in Present())
            {
                if (FaceCaptureShapes.RegionOf(output) != FaceRegion.JawMouth) continue;
                string name = FaceCaptureShapes.NameOf(output);
                foreach (float weight in weights)
                {
                    var face = Bake(new Dictionary<string, float> { [name] = weight });
                    BakeItems();
                    rows.Add(Row(criterion, name + " " + (weight / 100f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), SeeThroughFraction(face), 0.002f, "ray fraction"));
                }
            }
            return rows;
        }

        internal float SeeThroughFraction(Vector3[] face) => _seeThrough.Count(Occluders(face), face) / (float)_seeThrough.Baseline;

        internal List<FaceCaptureValidationRow> ItemClearance()
        {
            const string criterion = "Q6 item clearance";
            var rows = new List<FaceCaptureValidationRow>();
            if (_itemTriangles.Length == 0)
            {
                rows.Add(NotMeasurable(criterion, "no items within 30 mm of the face"));
                return rows;
            }
            foreach (int output in Present())
            {
                string name = FaceCaptureShapes.NameOf(output);
                var face = Bake(new Dictionary<string, float> { [name] = 100f });
                BakeItems();
                _itemIndex.Update(_itemVertices);
                var starts = new List<Vector3>();
                var ends = new List<Vector3>();
                foreach (int vertex in _measureVertices)
                {
                    if ((face[vertex] - Rest[vertex]).sqrMagnitude <= 0.0005f * 0.0005f) continue;
                    starts.Add(Rest[vertex]);
                    ends.Add(face[vertex]);
                }
                if (starts.Count == 0)
                {
                    rows.Add(NotMeasurable(criterion, name + " has no moved face vertices"));
                    continue;
                }
                var none = Enumerable.Repeat(-1, starts.Count).ToArray();
                var crossed = _itemIndex.Crossings(starts.ToArray(), ends.ToArray(), none, none, 0.001f);
                rows.Add(Row(criterion, name + " 1", crossed.Count(value => value != 0), 0f, "vertices"));
            }
            return rows;
        }

        internal FaceCaptureValidationRow LevelMatch(FaceCaptureMeasure full)
        {
            if (_measureVertices.Length == 0)
                return NotMeasurable("Q7 level match", "the reduced level has no face-part vertices");
            var rest = Distances(full.Rest, full.Triangles, Selected(Rest));
            float worst = 0f;
            string worstSet = "rest";
            bool measured = false;
            foreach (int output in Present())
            {
                string name = FaceCaptureShapes.NameOf(output);
                if (!full.Provides(name)) continue;
                measured = true;
                var weights = new Dictionary<string, float> { [name] = 100f };
                var distances = Distances(full.Bake(weights), full.Triangles, Selected(Bake(weights)));
                for (int i = 0; i < distances.Length; i++)
                {
                    float excess = distances[i] - rest[i];
                    if (excess <= worst) continue;
                    worst = excess;
                    worstSet = name + " 1";
                }
            }
            return measured ? Row("Q7 level match", worstSet, worst * 1000f, 0.5f, "mm")
                : NotMeasurable("Q7 level match", "no output is authored by both levels");
        }

        private Vector3[] Selected(Vector3[] vertices)
        {
            var selected = new Vector3[_measureVertices.Length];
            for (int i = 0; i < selected.Length; i++) selected[i] = vertices[_measureVertices[i]];
            return selected;
        }

        private static float[] Distances(Vector3[] surface, int[] triangles, Vector3[] points) =>
            SurfaceTransfer.Bind(surface, triangles, points).Select(binding => binding.Distance).ToArray();

        private IEnumerable<int> Present()
        {
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                if (Provides(FaceCaptureShapes.NameOf(output))) yield return output;
        }

        private IEnumerable<(string label, Vector2 gaze, string[] look)> Gazes(bool all)
        {
            yield return ("neutral", Vector2.zero, Array.Empty<string>());
            if (!all) yield break;
            yield return ("right", new Vector2(_limits.x, 0f), new[] { "eyeLookInLeft", "eyeLookOutRight" });
            yield return ("left", new Vector2(-_limits.x, 0f), new[] { "eyeLookOutLeft", "eyeLookInRight" });
            yield return ("up", new Vector2(0f, _limits.y), new[] { "eyeLookUpLeft", "eyeLookUpRight" });
            yield return ("down", new Vector2(0f, -_limits.z), new[] { "eyeLookDownLeft", "eyeLookDownRight" });
        }

        private static Dictionary<string, float> Weights(string[] shapes) => shapes.ToDictionary(shape => shape, shape => 100f);

        private static string Side(int side) => side == 0 ? " (left eye)" : " (right eye)";

        private string EmotionShape(int slot)
        {
            string wanted = slot < 8 ? ExpressionBlendSpace.CornerNames[slot] : ExpressionBlendSpace.CornerNames[slot - 8] + "_MClosed";
            return _shapes.Keys.FirstOrDefault(name => string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase));
        }

        private Vector3[] EyeVertices(Vector2 gaze)
        {
            var turn = FaceCaptureMath.EyeTurn(_basis, gaze);
            var result = new Vector3[_eyeRest.Length];
            for (int i = 0; i < result.Length; i++)
            {
                int side = _eyeSide[i];
                result[i] = side < 0 ? _eyeRest[i] : _eyeCentre[side] + turn * (_eyeRest[i] - _eyeCentre[side]);
            }
            return result;
        }

        private float Overshoot(Vector3[] face, int side)
        {
            var upper = Profile(_upperRim[side]);
            var lower = Profile(_lowerRim[side]);
            float worst = 0f;
            foreach (var point in upper) worst = Mathf.Max(worst, Gap(lower, point, 1f));
            foreach (var point in lower) worst = Mathf.Max(worst, Gap(upper, point, -1f));
            return worst;

            Vector2[] Profile(List<int> rim) => rim.Select(vertex => new Vector2(Vector3.Dot(face[vertex], _right), Vector3.Dot(face[vertex], _up)))
                .OrderBy(point => point.x).ToArray();

            static float Gap(Vector2[] opposite, Vector2 point, float sign)
            {
                if (point.x < opposite[0].x || point.x > opposite[opposite.Length - 1].x) return 0f;
                for (int k = 1; k < opposite.Length; k++)
                {
                    if (point.x > opposite[k].x) continue;
                    float span = opposite[k].x - opposite[k - 1].x;
                    float height = span <= 0f ? opposite[k].y : Mathf.Lerp(opposite[k - 1].y, opposite[k].y, (point.x - opposite[k - 1].x) / span);
                    return sign * (height - point.y);
                }
                return 0f;
            }
        }

        private Vector3[] Occluders(Vector3[] face)
        {
            var result = new Vector3[face.Length + _itemVertices.Length];
            Array.Copy(face, result, face.Length);
            Array.Copy(_itemVertices, 0, result, face.Length, _itemVertices.Length);
            return result;
        }

        private static Vector3 Limits(CharacterAssembly assembly)
        {
            var policy = FaceCaptureClipTarget.PolicyOf(assembly);
            return new Vector3(policy.EyeYaw, policy.EyeUp, policy.EyeDown);
        }

        private int[] LidTriangles()
        {
            var lids = new List<int>(Triangles.Length);
            for (int t = 0; t < Triangles.Length; t += 3)
            {
                if (_weld.Island[Triangles[t]] != _weld.MainIsland) continue;
                lids.Add(Triangles[t]);
                lids.Add(Triangles[t + 1]);
                lids.Add(Triangles[t + 2]);
            }
            return lids.ToArray();
        }

        private List<List<int>> BoundaryLoops()
        {
            var count = new Dictionary<(int, int), int>();
            var vertexOf = new Dictionary<int, int>();
            for (int t = 0; t < Triangles.Length; t += 3)
            {
                if (_weld.Island[Triangles[t]] != _weld.MainIsland) continue;
                for (int e = 0; e < 3; e++)
                {
                    int a = Triangles[t + e], b = Triangles[t + (e + 1) % 3];
                    int wa = _weld.Id[a], wb = _weld.Id[b];
                    if (wa == wb) continue;
                    vertexOf[wa] = a;
                    vertexOf[wb] = b;
                    var key = wa < wb ? (wa, wb) : (wb, wa);
                    count[key] = count.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            }
            var next = new Dictionary<int, List<int>>();
            foreach (var pair in count)
            {
                if (pair.Value != 1) continue;
                Link(next, pair.Key.Item1, pair.Key.Item2);
                Link(next, pair.Key.Item2, pair.Key.Item1);
            }
            var loops = new List<List<int>>();
            var seen = new HashSet<int>();
            foreach (int start in next.Keys)
            {
                if (seen.Contains(start) || next[start].Count != 2) continue;
                var loop = new List<int>();
                int previous = -1, current = start;
                bool closed = false;
                while (true)
                {
                    if (!seen.Add(current))
                    {
                        closed = current == start;
                        break;
                    }
                    loop.Add(vertexOf[current]);
                    var neighbours = next[current];
                    if (neighbours.Count != 2) break;
                    int following = neighbours[0] == previous ? neighbours[1] : neighbours[0];
                    previous = current;
                    current = following;
                }
                if (closed && loop.Count >= 8) loops.Add(loop);
            }
            return loops;
        }

        private static void Link(Dictionary<int, List<int>> next, int from, int to)
        {
            if (!next.TryGetValue(from, out var list))
            {
                list = new List<int>();
                next.Add(from, list);
            }
            list.Add(to);
        }

        private void ReadEyes(SkinnedMeshRenderer renderer, Transform[] eyes)
        {
            if (eyes[0] == null || eyes[1] == null || renderer == null || renderer.sharedMesh == null || !renderer.sharedMesh.isReadable) return;
            var bake = new Mesh();
            renderer.BakeMesh(bake, true);
            var vertices = bake.vertices;
            Object.DestroyImmediate(bake);
            var matrix = renderer.transform.localToWorldMatrix;
            var weights = renderer.sharedMesh.boneWeights;
            var bones = renderer.bones;
            var sides = new int[vertices.Length];
            for (int side = 0; side < 2; side++) _eyeCentre[side] = eyes[side].position;
            var totals = new float[2];
            var counts = new int[2];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
                var weight = weights[i];
                int dominant = weight.boneIndex0;
                float best = weight.weight0;
                if (weight.weight1 > best) { best = weight.weight1; dominant = weight.boneIndex1; }
                if (weight.weight2 > best) { best = weight.weight2; dominant = weight.boneIndex2; }
                if (weight.weight3 > best) dominant = weight.boneIndex3;
                var bone = dominant < bones.Length ? bones[dominant] : null;
                sides[i] = bone == eyes[0] ? 0 : bone == eyes[1] ? 1 : -1;
                if (sides[i] < 0) continue;
                totals[sides[i]] += Vector3.Distance(vertices[i], _eyeCentre[sides[i]]);
                counts[sides[i]]++;
            }
            if (counts[0] == 0 || counts[1] == 0) return;
            for (int side = 0; side < 2; side++) _eyeRadius[side] = totals[side] / counts[side];
            _eyeRest = vertices;
            _eyeSide = sides;
        }

        private void FindRims(Transform[] eyes)
        {
            var loops = BoundaryLoops();
            var used = new List<int>();
            for (int side = 0; side < 2; side++)
            {
                if (eyes[side] == null) continue;
                int best = NearestLoop(loops, used, eyes[side]);
                if (best < 0 || NearestDistance(loops[best], eyes[side]) > 2f * _eyeRadius[side])
                {
                    FindSocketRims(side);
                    continue;
                }
                used.Add(best);
                SplitRims(loops[best], side);
            }
        }

        private void FindSocketRims(int side)
        {
            float radius = _eyeRadius[side];
            if (radius <= 0f) return;
            var closed = Bake(new Dictionary<string, float> { [side == 0 ? "eyeBlinkLeft" : "eyeBlinkRight"] = 100f });
            var centre = _eyeCentre[side];
            var upper = new Dictionary<int, int>();
            var lower = new Dictionary<int, int>();
            foreach (int i in _measureVertices)
            {
                if (_weld.Island[i] != _weld.MainIsland) continue;
                var offset = Rest[i] - centre;
                float depth = Vector3.Dot(offset, _forward);
                if (depth < 0f || offset.sqrMagnitude > 4f * radius * radius) continue;
                float x = Vector3.Dot(offset, _right), y = Vector3.Dot(offset, _up);
                if (Mathf.Abs(x) > radius || Mathf.Abs(y) > radius) continue;
                float travel = Vector3.Dot(Rest[i] - closed[i], _up);
                int column = Mathf.RoundToInt(x * 12f / radius);
                if (travel > .001f)
                {
                    if (!upper.TryGetValue(column, out int old) || travel > Vector3.Dot(Rest[old] - closed[old], _up)) upper[column] = i;
                }
                else if (y < 0f && (!lower.TryGetValue(column, out int old) || y > Vector3.Dot(Rest[old] - centre, _up))) lower[column] = i;
            }
            _upperRim[side].AddRange(upper.Values);
            _lowerRim[side].AddRange(lower.Values);
        }

        private void SplitRims(List<int> loop, int side)
        {
            int inner = 0, outer = 0;
            for (int k = 1; k < loop.Count; k++)
            {
                float lateral = Vector3.Dot(Rest[loop[k]], _right);
                if (lateral < Vector3.Dot(Rest[loop[inner]], _right)) inner = k;
                if (lateral > Vector3.Dot(Rest[loop[outer]], _right)) outer = k;
            }
            var first = new List<int>();
            var second = new List<int>();
            for (int k = inner; ; k = (k + 1) % loop.Count)
            {
                first.Add(loop[k]);
                if (k == outer) break;
            }
            for (int k = outer; ; k = (k + 1) % loop.Count)
            {
                second.Add(loop[k]);
                if (k == inner) break;
            }
            bool firstUpper = first.Average(vertex => Vector3.Dot(Rest[vertex], _up)) > second.Average(vertex => Vector3.Dot(Rest[vertex], _up));
            _upperRim[side].AddRange(firstUpper ? first : second);
            _lowerRim[side].AddRange(firstUpper ? second : first);
        }

        private int NearestLoop(List<List<int>> loops, List<int> used, Transform eye)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int candidate = 0; candidate < loops.Count; candidate++)
            {
                if (used.Contains(candidate)) continue;
                float distance = NearestDistance(loops[candidate], eye);
                if (distance < bestDistance) { bestDistance = distance; best = candidate; }
            }
            return best;
        }

        private float NearestDistance(List<int> loop, Transform eye)
        {
            float distance = float.MaxValue;
            foreach (int vertex in loop) distance = Mathf.Min(distance, Vector3.Distance(Rest[vertex], eye.position));
            return distance;
        }

        private void ReadItems(CharacterAssembly assembly)
        {
            if (_measureVertices.Length == 0) return;
            var bounds = new Bounds(Rest[_measureVertices[0]], Vector3.zero);
            foreach (int vertex in _measureVertices) bounds.Encapsulate(Rest[vertex]);
            bounds.Expand(0.03f);
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            foreach (var group in assembly.RenderSet.Groups)
            {
                var renderer = group.Renderer;
                if (group.Plan.LevelIndex != _level || group.Plan.Kind == SegmentKind.EyeSegment || renderer == null
                    || renderer.sharedMesh == null) continue;
                var faceRange = renderer == _face || renderer == _source ? Range(_artifact, _facePartIndex) : null;
                renderer.BakeMesh(_itemBake, true);
                var baked = _itemBake.vertices;
                var matrix = renderer.transform.localToWorldMatrix;
                int start = vertices.Count;
                foreach (var point in baked) vertices.Add(matrix.MultiplyPoint3x4(point));
                var item = new ItemPart { Renderer = renderer, Offset = start, Count = baked.Length };
                for (int submesh = 0; submesh < _itemBake.subMeshCount; submesh++)
                {
                    if (_itemBake.GetTopology(submesh) != MeshTopology.Triangles) continue;
                    var indices = _itemBake.GetTriangles(submesh);
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        if (faceRange.HasValue && faceRange.Value.Contains(indices[t]) && faceRange.Value.Contains(indices[t + 1])
                            && faceRange.Value.Contains(indices[t + 2])) continue;
                        if (!bounds.Contains(vertices[start + indices[t]]) && !bounds.Contains(vertices[start + indices[t + 1]])
                            && !bounds.Contains(vertices[start + indices[t + 2]])) continue;
                        triangles.Add(start + indices[t]);
                        triangles.Add(start + indices[t + 1]);
                        triangles.Add(start + indices[t + 2]);
                    }
                }
                _items.Add(item);
            }
            _itemRest = vertices.ToArray();
            _itemVertices = (Vector3[])_itemRest.Clone();
            _itemTriangles = triangles.ToArray();
            int faceCount = Rest.Length;
            var occluders = new List<int>();
            occluders.AddRange(Triangles);
            foreach (int index in _itemTriangles) occluders.Add(index + faceCount);
            _occluderTriangles = occluders.ToArray();
        }

        private void BakeItems()
        {
            foreach (var item in _items)
            {
                item.Renderer.BakeMesh(_itemBake, true);
                var vertices = _itemBake.vertices;
                var matrix = item.Renderer.transform.localToWorldMatrix;
                for (int i = 0; i < item.Count; i++) _itemVertices[item.Offset + i] = matrix.MultiplyPoint3x4(vertices[i]);
            }
        }

        private void BuildOccluderIndex()
        {
            if (_itemTriangles.Length > 0) _itemIndex = new FaceRayIndex(_itemRest, _itemTriangles);
            if (_occluderTriangles.Length == 0) return;
            _occluderIndex = new FaceRayIndex(Occluders(Rest), _occluderTriangles);
        }

        private void FindMouth()
        {
            if (!Provides("jawOpen")) return;
            _open = Bake(new Dictionary<string, float> { ["jawOpen"] = 100f });
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, front = float.MinValue;
            int moved = 0;
            foreach (int i in _measureVertices)
            {
                if ((_open[i] - Rest[i]).sqrMagnitude < 0.002f * 0.002f) continue;
                moved++;
                foreach (var point in new[] { Rest[i], _open[i] })
                {
                    float x = Vector3.Dot(point, _right), y = Vector3.Dot(point, _up), f = Vector3.Dot(point, _forward);
                    minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                    minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
                    front = Mathf.Max(front, f);
                }
            }
            if (moved == 0) return;
            _hasMouth = true;
            _mouthHalf = new Vector2((maxX - minX) * 0.5f + 0.005f, (maxY - minY) * 0.5f + 0.005f);
            _mouthCentre = _right * ((minX + maxX) * 0.5f) + _up * ((minY + maxY) * 0.5f) + _forward * front;

            var interior = Grid(InteriorCell);
            var origins = new List<Vector3>();
            var directions = new List<Vector3>();
            foreach (float pitch in new[] { 0f, 20f, -20f })
            {
                Vector3 direction = -(Quaternion.AngleAxis(pitch, _right) * _forward);
                foreach (var point in interior)
                {
                    origins.Add(point - direction * 0.4f);
                    directions.Add(direction);
                }
            }
            _interiorOrigins = origins.ToArray();
            _interiorDirections = directions.ToArray();
        }

        private List<Vector3> Grid(float spacing)
        {
            var points = new List<Vector3>();
            int columns = Mathf.CeilToInt(2f * _mouthHalf.x / spacing), rows = Mathf.CeilToInt(2f * _mouthHalf.y / spacing);
            for (int column = 0; column <= columns; column++)
                for (int row = 0; row <= rows; row++)
                    points.Add(_mouthCentre + _right * (-_mouthHalf.x + column * spacing) + _up * (-_mouthHalf.y + row * spacing));
            return points;
        }

        private FaceCaptureValidationRow Row(string criterion, string set, float value, float threshold, string unit) => new FaceCaptureValidationRow
        {
            Body = _body,
            Face = _faceName,
            Level = _level,
            Criterion = criterion,
            ShapeSet = set,
            Value = value,
            Threshold = threshold,
            Unit = unit,
            Status = value <= threshold ? FaceCaptureValidationStatus.Pass : FaceCaptureValidationStatus.Fail,
            Severity = threshold > 0f ? value / threshold : value > 0f ? 1f + value : 0f,
            Note = string.Empty
        };

        private FaceCaptureValidationRow NotMeasurable(string criterion, string reason) => new FaceCaptureValidationRow
        {
            Body = _body,
            Face = _faceName,
            Level = _level,
            Criterion = criterion,
            ShapeSet = string.Empty,
            Unit = string.Empty,
            Status = FaceCaptureValidationStatus.Unsupported,
            Note = "not measurable: " + reason
        };
    }

    internal sealed class FaceCaptureLevelFace : IDisposable
    {
        internal readonly SkinnedMeshRenderer Renderer;
        internal readonly SkinnedMeshRenderer Source;
        internal readonly SkinnedMeshRenderer Eyes;
        internal readonly GeometryArtifact Artifact;
        internal readonly int FacePartIndex;
        internal readonly int Level;
        private readonly List<Object> _owned = new List<Object>();

        internal FaceCaptureLevelFace(CharacterAssembly assembly, SkinnedMeshRenderer face, int level)
        {
            Renderer = face;
            Source = face;
            FacePartIndex = -1;
            Level = level;
            var eyes = EyeGroup(assembly, level);
            Eyes = eyes != null && eyes.Renderer != null && eyes.Renderer.sharedMesh != null && eyes.Renderer.sharedMesh.isReadable ? eyes.Renderer : null;
        }

        internal FaceCaptureLevelFace(CharacterAssembly assembly, CharacterCatalogSO catalog, RenderGroupInstance faceGroup, int level, int facePartIndex = -1)
        {
            assembly.CompleteLodLevels();
            FacePartIndex = facePartIndex >= 0 ? facePartIndex : faceGroup.Plan.StandalonePartIndex;
            Level = level;
            int part = FacePartIndex;
            var group = assembly.RenderSet.Groups.First(candidate => candidate.Plan.LevelIndex == level
                && (candidate.Artifact.LiveChannels.Any(channel => channel.SourcePartIndex == part && channel.Domain == LiveChannelDomain.Capture)
                    || candidate.Plan.Segments != null && candidate.Plan.Segments.Any(segment => segment.Sources.Any(source => source.PartIndex == part))));
            Source = group.Renderer;
            Renderer = Readable(assembly, catalog, group, out Artifact);
            var eyes = EyeGroup(assembly, level);
            if (eyes != null && eyes.Renderer != null) Eyes = eyes == group ? Renderer : Readable(assembly, catalog, eyes, out _);
        }

        public void Dispose()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
                if (_owned[i] != null) Object.DestroyImmediate(_owned[i]);
            _owned.Clear();
        }

        private static RenderGroupInstance EyeGroup(CharacterAssembly assembly, int level) =>
            assembly.RenderSet.Groups.FirstOrDefault(candidate => candidate.Plan.LevelIndex == level && candidate.Renderer != null
                && (candidate.Plan.Kind == SegmentKind.EyeSegment || candidate.Plan.Segments?.Any(segment => segment.Kind == SegmentKind.EyeSegment) == true));

        private SkinnedMeshRenderer Readable(CharacterAssembly assembly, CharacterCatalogSO catalog, RenderGroupInstance group, out GeometryArtifact artifact)
        {
            if (group.Artifact.Mesh.isReadable)
            {
                artifact = group.Artifact;
                return group.Renderer;
            }
            artifact = GeometryBuild.Build(group.Plan, CharacterBuildService.BuildKey(group.Plan, assembly.Current, catalog), catalog, assembly.Current, null);
            _owned.Add(artifact.Mesh);
            var temporary = new GameObject("QFSFaceCaptureLevel" + group.Plan.LevelIndex) { hideFlags = HideFlags.HideAndDontSave };
            _owned.Add(temporary);
            temporary.transform.SetParent(assembly.Rig.Root, false);
            var renderer = temporary.AddComponent<SkinnedMeshRenderer>();
            CharacterBuildService.BindGeometry(renderer, group.Plan, artifact, catalog, assembly.Rig.Body, assembly.Rig.Bones, assembly.Rig.Root);
            return renderer;
        }

    }
}
