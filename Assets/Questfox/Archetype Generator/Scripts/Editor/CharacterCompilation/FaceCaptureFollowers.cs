using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class FaceCaptureFollowers
    {
        public const string FollowPrefix = "QFS.Follow.";

        public static bool Deforms(DefinitionBaseSO definition, int category)
        {
            if (definition.FaceCaptureFollow == FaceCaptureFollow.Deform) return true;
            bool automatic = definition.FaceCaptureFollow == FaceCaptureFollow.Auto;
            return automatic && category == (int)PartCategory.FacialHair;
        }

        internal sealed class Face
        {
            public CompiledPartSO Part;
            public int BodyOrdinal;
            public string BodyDefinitionId;
            public string Suffix;
        }

        public static void Compile(DefinitionBaseSO definition, CompiledPartSO part, CatalogPartEntry entry, IReadOnlyList<Face> faces,
            Func<string, int> ensureMorph, Action<string> fail)
        {
            if (faces.Count == 0) return;
            bool deform = Deforms(definition, part.Category);
            if (!deform && !definition.TransferEmotionShapes) return;
            bool bodySpecific = faces.Count > 1;
            var bodies = new List<string>();
            var authoredOutputs = part.Variants.ToDictionary(variant => variant,
                variant => variant.CaptureOutputs.Select(output => output.Output).ToHashSet());
            var primary = part.Variants[part.LevelVariants[0]];
            var restrictions = Restrictions(part, primary, deform);
            foreach (var face in faces)
            {
                var facePrimary = face.Part.Variants[face.Part.LevelVariants[0]];
                if (deform && facePrimary.CaptureOutputs.Count == 0 && !facePrimary.Channels.Any(channel => channel.IsCapture))
                    fail(face.BodyDefinitionId);
                foreach (var variant in part.Variants.OrderBy(variant => variant == primary ? 0 : 1))
                {
                    restrictions.TryGetValue(variant, out var restriction);
                    var mapping = new Mapping(face.Part, facePrimary, part, variant, restriction);
                    if (deform && face.BodyDefinitionId == "male" && part.Category == (int)PartCategory.FacialHair)
                        mapping.BindUpperLip(facePrimary, face.Part.SourceToRig, variant.SourceMesh, part.SourceToRig);
                    if (deform) AddCaptureChannels(mapping, variant, facePrimary, face);
                    if (definition.TransferEmotionShapes) AddEmotionChannels(mapping, variant, facePrimary, face, ensureMorph, bodySpecific);
                    if (!deform) continue;
                    var authored = variant.CaptureOutputs;
                    foreach (var output in Outputs(facePrimary.CaptureOutputs, variant, face.Suffix))
                    {
                        if (authoredOutputs[variant].Contains(output.Output)) continue;
                        var existing = authored.FirstOrDefault(definition => definition.Output == output.Output);
                        if (existing == null) authored.Add(output);
                        else Merge(existing, output);
                    }
                    AddLidInteractions(variant, facePrimary, face.Suffix);
                }
                if (deform && !bodies.Contains(face.BodyDefinitionId)) bodies.Add(face.BodyDefinitionId);
            }
            if (deform)
            {
                entry.FaceRole = (int)(part.Category == (int)PartCategory.FacialHair ? FaceRole.FacialHair : FaceRole.FaceDetail);
                entry.CaptureBearing = part.Variants.Any(variant => variant.CaptureOutputs.Count > 0);
                entry.CaptureFactors = FaceCaptureCompiler.FactorNames(part.Variants.SelectMany(variant => variant.CaptureOutputs).ToList())
                    .Select(name => new CatalogStableChannel { Name = name, MorphIndex = ensureMorph(name) }).ToList();
                entry.CaptureBodies = bodies;
                entry.CaptureLevelVariants = CaptureLevels(part, primary);
            }
        }

        internal static int[] CaptureLevels(CompiledPartSO part, CompiledPartGeometry primary)
        {
            var required = Responses(primary);
            var levels = part.LevelVariants;
            int[] selected = null;
            for (int level = 1; level < levels.Length; level++)
            {
                if (levels[level] == levels[0] || required.IsSubsetOf(Responses(part.Variants[levels[level]]))) continue;
                selected ??= (int[])levels.Clone();
                selected[level] = selected[level - 1];
            }
            return selected ?? Array.Empty<int>();
        }

        private static HashSet<(int output, string body)> Responses(CompiledPartGeometry geometry)
        {
            var responses = new HashSet<(int, string)>();
            foreach (var output in geometry.CaptureOutputs)
                foreach (var term in output.Terms)
                {
                    var channel = geometry.FindChannel(term.Channel);
                    if (channel != null && channel.HasNonEmptyFrame) responses.Add((output.Output, channel.BodyDefinitionId));
                }
            return responses;
        }

        private static Dictionary<CompiledPartGeometry, FaceCaptureFollowerRestriction> Restrictions(CompiledPartSO part, CompiledPartGeometry primary, bool deform)
        {
            var restrictions = new Dictionary<CompiledPartGeometry, FaceCaptureFollowerRestriction>();
            if (!deform) return restrictions;
            foreach (var variant in part.Variants)
                if (variant != primary) restrictions.Add(variant, new FaceCaptureFollowerRestriction(primary, variant));
            return restrictions;
        }

        private static void AddCaptureChannels(Mapping mapping, CompiledPartGeometry variant, CompiledPartGeometry face, Face body)
        {
            foreach (var channel in face.Channels)
            {
                if (!channel.IsCapture || !channel.HasNonEmptyFrame) continue;
                mapping.Add(variant, FollowPrefix + channel.Name + body.Suffix, channel, MorphChannelClass.FaceCapture, -1, body.BodyOrdinal, body.BodyDefinitionId);
            }
        }

        private static void AddEmotionChannels(Mapping mapping, CompiledPartGeometry variant, CompiledPartGeometry face, Face body, Func<string, int> ensureMorph, bool bodySpecific)
        {
            foreach (var channel in face.Channels)
            {
                if (!channel.IsLive || !channel.HasNonEmptyFrame) continue;
                if (GeometryPartCompiler.ExpressionSlot(channel.Name) < 0) continue;
                bool authored = variant.Channels.Any(existing => string.Equals(existing.Name, channel.Name, StringComparison.Ordinal)
                    && string.IsNullOrEmpty(existing.BodyDefinitionId));
                if (authored) continue;
                bool transferred = variant.Channels.Any(existing => string.Equals(existing.Name, channel.Name, StringComparison.Ordinal)
                    && string.Equals(existing.BodyDefinitionId, body.BodyDefinitionId, StringComparison.Ordinal));
                if (transferred) continue;
                string bodyDefinitionId = bodySpecific ? body.BodyDefinitionId : null;
                mapping.Add(variant, channel.Name, channel, MorphChannelClass.LiveExpression, ensureMorph(channel.Name), body.BodyOrdinal, bodyDefinitionId);
            }
        }

        private static void AddLidInteractions(CompiledPartGeometry variant, CompiledPartGeometry face, string suffix)
        {
            foreach (var interaction in face.LidInteractions)
            {
                string channel = FollowPrefix + interaction.Channel + suffix;
                if (variant.FindChannel(channel) == null) continue;
                string driver = interaction.DriverChannel;
                if (interaction.DriverDomain == (int)LiveChannelDomain.Source)
                {
                    if (variant.FindChannel(driver) == null)
                    {
                        string followed = FollowPrefix + interaction.DriverChannel + suffix;
                        if (variant.FindChannel(followed) == null) continue;
                        driver = followed;
                    }
                }
                else
                {
                    string followed = FollowPrefix + interaction.DriverChannel + suffix;
                    if (variant.FindChannel(followed) != null) driver = followed;
                }
                var copied = new CaptureLidInteraction
                {
                    Channel = channel,
                    DriverChannel = driver,
                    DriverDomain = interaction.DriverDomain,
                    DriverOutput = interaction.DriverOutput,
                    Side = interaction.Side,
                    DriverFrame = interaction.DriverFrame,
                    DriverFrameWeights = (float[])interaction.DriverFrameWeights.Clone()
                };
                var retargeted = FaceCaptureCompiler.Retarget(copied, variant);
                if (retargeted == null) continue;
                variant.LidInteractions.Add(retargeted);
            }
        }

        internal static List<CaptureOutputDefinition> Outputs(List<CaptureOutputDefinition> faceOutputs, CompiledPartGeometry item, string suffix)
        {
            var outputs = new List<CaptureOutputDefinition>();
            foreach (var faceOutput in faceOutputs)
            {
                var terms = new List<CaptureTerm>();
                foreach (var term in faceOutput.Terms)
                {
                    string channel = FollowPrefix + term.Channel + suffix;
                    if (item.FindChannel(channel) == null) continue;
                    terms.Add(new CaptureTerm
                    {
                        Channel = channel,
                        ChannelFrame = term.ChannelFrame,
                        OutputFrame = term.OutputFrame,
                        Scale = term.Scale,
                        FirstMorph = term.FirstMorph,
                        FirstKind = term.FirstKind,
                        SecondMorph = term.SecondMorph,
                        SecondKind = term.SecondKind
                    });
                }
                if (terms.Count > 0)
                    outputs.Add(new CaptureOutputDefinition { Output = faceOutput.Output, FrameWeights = (float[])faceOutput.FrameWeights.Clone(), Terms = terms });
            }
            return outputs;
        }

        internal static void Merge(CaptureOutputDefinition target, CaptureOutputDefinition addition)
        {
            var knots = target.FrameWeights.Concat(addition.FrameWeights).Distinct().OrderBy(weight => weight).ToArray();
            var terms = new List<CaptureTerm>();
            ResampleTerms(target, knots, terms);
            ResampleTerms(addition, knots, terms);
            target.FrameWeights = knots;
            target.Terms = terms;
        }

        private static void ResampleTerms(CaptureOutputDefinition source, float[] knots, List<CaptureTerm> target)
        {
            var coefficients = new float[source.FrameWeights.Length];
            for (int frame = 0; frame < knots.Length; frame++)
            {
                StableMorphSampler.SampleCoefficients(knots[frame], source.FrameWeights, coefficients);
                foreach (var term in source.Terms)
                {
                    float coefficient = coefficients[term.OutputFrame];
                    if (coefficient == 0f) continue;
                    target.Add(new CaptureTerm
                    {
                        Channel = term.Channel,
                        ChannelFrame = term.ChannelFrame,
                        OutputFrame = frame,
                        Scale = term.Scale * coefficient,
                        FirstMorph = term.FirstMorph,
                        FirstKind = term.FirstKind,
                        SecondMorph = term.SecondMorph,
                        SecondKind = term.SecondKind
                    });
                }
            }
        }

        internal sealed class Mapping
        {
            private readonly SurfaceBinding[] _bindings;
            private readonly Matrix4x4 _faceToItem;
            private readonly Quaternion _faceToItemRotation;
            private readonly Vector3[] _positions;
            private readonly Vector3[] _normals;
            private readonly Vector3[] _tangents;
            private readonly Vector3[] _edgeFirst;
            private readonly Vector3[] _edgeSecond;
            private readonly Vector3[] _normal;
            private readonly Vector3[] _offset;
            private readonly float[] _area;
            private readonly SurfaceDeformation _expressionResponse;
            private readonly SurfaceDeformation _shapeResponse;
            private readonly Mapping _captureMapping;
            private readonly FaceCaptureFollowerRestriction _restriction;
            private int _upperLip;
            private float[] _lipFollow;
            private List<(int vertex, int neighbour, float weight)> _tipWeights;

            public Mapping(CompiledPartSO face, CompiledPartGeometry facePrimary, CompiledPartSO item, CompiledPartGeometry variant,
                FaceCaptureFollowerRestriction restriction = null)
                : this(facePrimary, face.SourceToRig, item.SourceToRig, variant.SourceMesh.vertices)
            {
                _restriction = restriction;
                var expressions = new List<SurfaceDeformationPose>();
                var shapes = new List<SurfaceDeformationPose>();
                var captureSources = new List<Vector3[]>();
                var captureTargets = new List<Vector3[]>();
                var itemToFace = face.SourceToRig.inverse * item.SourceToRig;
                var normals = new Vector3[_bindings.Length];
                var tangents = new Vector3[_bindings.Length];
                foreach (var authored in variant.Channels)
                {
                    if (!authored.HasNonEmptyFrame || authored.IsCapture
                        || !(authored.Name.StartsWith(MorphSemantics.LivePrefix, StringComparison.Ordinal) || authored.Name.StartsWith(MorphSemantics.FacePrefix, StringComparison.Ordinal))) continue;
                    if (!string.IsNullOrEmpty(authored.BodyDefinitionId) && authored.BodyDefinitionId != face.DefinitionId) continue;
                    var driver = facePrimary.FindChannel(authored.Name);
                    if (driver == null || !driver.HasNonEmptyFrame) continue;
                    Array.Clear(_positions, 0, _positions.Length);
                    CharacterLidGeometry.Read(driver, _positions, _normals, _tangents);
                    var input = new[] { new Vector3[_bindings.Length], new Vector3[_bindings.Length], new Vector3[_bindings.Length] };
                    var baseline = new Vector3[_bindings.Length];
                    var target = new Vector3[_bindings.Length];
                    for (int vertex = 0; vertex < _bindings.Length; vertex++)
                    {
                        Features(vertex, out input[0][vertex], out input[1][vertex], out input[2][vertex]);
                        baseline[vertex] = _faceToItem.MultiplyVector(Displacement(vertex));
                    }
                    CharacterLidGeometry.Read(authored, target, normals, tangents);
                    var pose = new SurfaceDeformationPose(input, target, baseline);
                    if (authored.IsLive)
                    {
                        expressions.Add(pose);
                        captureSources.Add((Vector3[])_positions.Clone());
                        captureTargets.Add(target.Select(itemToFace.MultiplyVector).ToArray());
                    }
                    else shapes.Add(pose);
                }
                bool facialHair = face.DefinitionId == "male" && item.Category == (int)PartCategory.FacialHair;
                if (expressions.Count > 0) _expressionResponse = new SurfaceDeformation(expressions);
                if (expressions.Count > 0 || facialHair)
                {
                    var vertices = variant.SourceMesh.vertices;
                    var queries = vertices.Select(itemToFace.MultiplyPoint3x4).ToArray();
                    var mesh = facePrimary.SourceMesh;
                    // Hair roots sit just inside the skin. An outward-only search can
                    // skip the chin and attach a root to a tooth across the jaw.
                    var bindings = facialHair ? SurfaceTransfer.Bind(mesh.vertices, SurfaceTransfer.Triangles(mesh), queries) : _bindings;
                    if (expressions.Count > 0)
                    {
                        var captureSurface = new SurfacePoseBinding(mesh, captureSources.ToArray(), captureTargets.ToArray());
                        bindings = captureSurface.Bind(queries, bindings);
                    }
                    _captureMapping = new Mapping(facePrimary, face.SourceToRig, item.SourceToRig, vertices, bindings);
                }
                if (shapes.Count > 0) _shapeResponse = new SurfaceDeformation(shapes);
            }

            public Mapping(CompiledPartGeometry facePrimary, Matrix4x4 faceToRig, Matrix4x4 itemToRig, Vector3[] itemVertices)
                : this(facePrimary, faceToRig, itemToRig, itemVertices, null)
            {
            }

            private Mapping(CompiledPartGeometry facePrimary, Matrix4x4 faceToRig, Matrix4x4 itemToRig, Vector3[] itemVertices, SurfaceBinding[] bindings)
            {
                var itemToFace = faceToRig.inverse * itemToRig;
                _faceToItem = itemToRig.inverse * faceToRig;
                _faceToItemRotation = _faceToItem.rotation;
                var queries = new Vector3[itemVertices.Length];
                for (int vertex = 0; vertex < queries.Length; vertex++) queries[vertex] = itemToFace.MultiplyPoint3x4(itemVertices[vertex]);
                var faceMesh = facePrimary.SourceMesh;
                _bindings = bindings ?? SurfaceTransfer.Bind(faceMesh.vertices, SurfaceTransfer.Triangles(faceMesh), faceMesh.normals, queries, true);
                _positions = new Vector3[faceMesh.vertexCount];
                _normals = new Vector3[faceMesh.vertexCount];
                _tangents = new Vector3[faceMesh.vertexCount];
                _edgeFirst = new Vector3[queries.Length];
                _edgeSecond = new Vector3[queries.Length];
                _normal = new Vector3[queries.Length];
                _offset = new Vector3[queries.Length];
                _area = new float[queries.Length];
                var positions = faceMesh.vertices;
                for (int vertex = 0; vertex < queries.Length; vertex++)
                {
                    var binding = _bindings[vertex];
                    var first = positions[binding.B] - positions[binding.A];
                    var second = positions[binding.C] - positions[binding.A];
                    var cross = Vector3.Cross(first, second);
                    var normal = cross.normalized;
                    var basis = Matrix4x4.identity;
                    basis.SetColumn(0, new Vector4(first.x, first.y, first.z, 0f));
                    basis.SetColumn(1, new Vector4(second.x, second.y, second.z, 0f));
                    basis.SetColumn(2, new Vector4(normal.x, normal.y, normal.z, 0f));
                    _edgeFirst[vertex] = first;
                    _edgeSecond[vertex] = second;
                    _normal[vertex] = normal;
                    _area[vertex] = cross.magnitude;
                    _offset[vertex] = basis.inverse.MultiplyVector(queries[vertex] - binding.Blend(positions));
                }
            }

            private Vector3 Displacement(int vertex)
            {
                var binding = _bindings[vertex];
                var first = _positions[binding.B] - _positions[binding.A];
                var second = _positions[binding.C] - _positions[binding.A];
                var cross = Vector3.Cross(first, _edgeSecond[vertex]) + Vector3.Cross(_edgeFirst[vertex], second);
                var normal = (cross - _normal[vertex] * Vector3.Dot(_normal[vertex], cross)) / _area[vertex];
                return binding.Blend(_positions) + first * _offset[vertex].x + second * _offset[vertex].y + normal * _offset[vertex].z;
            }

            private void Features(int vertex, out Vector3 displacement, out Vector3 first, out Vector3 second)
            {
                var binding = _bindings[vertex];
                float distance = (_edgeFirst[vertex] * _offset[vertex].x + _edgeSecond[vertex] * _offset[vertex].y + _normal[vertex] * _offset[vertex].z).magnitude;
                displacement = _faceToItem.MultiplyVector(binding.Blend(_positions));
                first = _faceToItem.MultiplyVector((_positions[binding.B] - _positions[binding.A]) * Mathf.Max(1f, distance / _edgeFirst[vertex].magnitude));
                second = _faceToItem.MultiplyVector((_positions[binding.C] - _positions[binding.A]) * Mathf.Max(1f, distance / _edgeSecond[vertex].magnitude));
            }

            // Hair at the centre of the moustache sits above the moving lip. Its nearest
            // skin triangle barely lifts on F/V. Blend in the lip crest's travel here,
            // fading back into the surface binding towards the cheeks, nose and beard.
            public void BindUpperLip(CompiledPartGeometry face, Matrix4x4 faceToRig, Mesh hair, Matrix4x4 hairToRig)
            {
                var lift = face.FindChannel("mouthShrugUpper");
                if (lift == null || !lift.HasNonEmptyFrame) return;
                var target = _captureMapping ?? this;
                CharacterLidGeometry.Read(lift, _positions, _normals, _tangents);
                int crest = 0;
                for (int i = 1; i < _positions.Length; i++)
                    if (_positions[i].sqrMagnitude > _positions[crest].sqrMagnitude) crest = i;
                var centre = faceToRig.MultiplyPoint3x4(face.SourceMesh.vertices[crest]);
                var vertices = hair.vertices;
                target._upperLip = crest;
                target._lipFollow = new float[vertices.Length];
                var offsets = vertices.Select(v => (hairToRig.MultiplyPoint3x4(v) - centre) * 1000f).ToArray();
                target._tipWeights = TipWeights(offsets);
                for (int i = 0; i < vertices.Length; i++)
                {
                    var mm = offsets[i];
                    float side = Mathf.InverseLerp(25f, 6f, Mathf.Abs(mm.x));
                    float height = Mathf.InverseLerp(-2f, 3f, mm.y) * Mathf.InverseLerp(22f, 8f, mm.y);
                    float depth = Mathf.InverseLerp(20f, 9f, Mathf.Abs(mm.z));
                    target._lipFollow[i] = .74f * Mathf.SmoothStep(0f, 1f, side * height * depth);
                }
            }

            // The two sides of a thin lock can land on different triangles
            // at a mouth corner. Share their motion over a small radius, even
            // across mesh seams. Leave the lip centre and chin free to move.
            private static List<(int, int, float)> TipWeights(Vector3[] offsets)
            {
                const float radius = 6f;
                var weights = new List<(int, int, float)>();
                var order = Enumerable.Range(0, offsets.Length).OrderBy(i => offsets[i].x).ToArray();
                int start = 0;
                foreach (int i in order)
                {
                    var p = offsets[i];
                    float strength = Mathf.InverseLerp(16f, 26f, Mathf.Abs(p.x))
                        * Mathf.InverseLerp(-20f, -8f, p.y) * Mathf.InverseLerp(24f, 12f, p.y);
                    if (strength == 0f) continue;
                    while (offsets[order[start]].x < p.x - radius) start++;
                    int first = weights.Count;
                    float sum = 1f;
                    for (int k = start; k < order.Length && offsets[order[k]].x <= p.x + radius; k++)
                    {
                        int j = order[k];
                        float w = 1f - (offsets[j] - p).sqrMagnitude / (radius * radius);
                        if (j == i || w <= 0f) continue;
                        weights.Add((i, j, w * w));
                        sum += w * w;
                    }
                    for (int k = first; k < weights.Count; k++)
                        weights[k] = (i, weights[k].Item2, strength * weights[k].Item3 / sum);
                }
                return weights;
            }

            public SparseMorphFrame Transfer(SparseMorphFrame frame, MorphChannelClass sourceClass, bool followLip = false)
            {
                if (sourceClass == MorphChannelClass.FaceCapture && _captureMapping != null) return _captureMapping.Transfer(frame, sourceClass, followLip);
                SurfaceTransfer.Dense(frame, _positions, _normals, _tangents);
                var lip = followLip && _lipFollow != null ? _faceToItem.MultiplyVector(_positions[_upperLip]) : Vector3.zero;
                var positions = new Vector3[_bindings.Length];
                var normals = new Vector3[_bindings.Length];
                var tangents = new Vector3[_bindings.Length];
                var response = sourceClass switch
                {
                    MorphChannelClass.FaceCapture => null,
                    MorphChannelClass.LiveExpression => _expressionResponse,
                    _ => _shapeResponse
                };
                for (int vertex = 0; vertex < _bindings.Length; vertex++)
                {
                    positions[vertex] = _faceToItem.MultiplyVector(Displacement(vertex));
                    if (followLip && _lipFollow != null)
                        positions[vertex] = Vector3.Lerp(positions[vertex], lip, _lipFollow[vertex]);
                    if (response != null)
                    {
                        Features(vertex, out var displacement, out var first, out var second);
                        positions[vertex] = response.Apply(vertex, displacement, first, second, positions[vertex]);
                    }
                    normals[vertex] = _faceToItemRotation * _bindings[vertex].Blend(_normals);
                    tangents[vertex] = _faceToItemRotation * _bindings[vertex].Blend(_tangents);
                }
                if (sourceClass == MorphChannelClass.FaceCapture && _tipWeights != null && _tipWeights.Count > 0)
                {
                    var raw = (Vector3[])positions.Clone();
                    foreach (var (i, j, weight) in _tipWeights)
                        positions[i] += weight * (raw[j] - raw[i]);
                }
                var result = MeshSourceView.ExtractSparse(positions, normals, tangents);
                result.FrameWeight = frame.FrameWeight;
                return result;
            }

            public PartMorphChannel Add(CompiledPartGeometry variant, string name, PartMorphChannel source, MorphChannelClass channelClass, int morphIndex, int bodyOrdinal, string bodyDefinitionId)
            {
                var channel = new PartMorphChannel
                {
                    MorphIndex = morphIndex,
                    MeshChannelIndex = FaceCaptureCompiler.NextChannelIndex(variant),
                    Name = name,
                    ChannelClass = (int)channelClass,
                    BodyDefinitionId = bodyDefinitionId,
                    BodyOrdinal = bodyOrdinal,
                    FrameWeights = (float[])source.FrameWeights.Clone(),
                    Frames = new List<SparseMorphFrame>()
                };
                bool followLip = channelClass == MorphChannelClass.FaceCapture &&
                    (source.Name.StartsWith("mouthShrugUpper", StringComparison.Ordinal) ||
                     source.Name.StartsWith("mouthPucker", StringComparison.Ordinal) ||
                     source.Name.StartsWith("mouthFunnel", StringComparison.Ordinal));
                foreach (var frame in source.Frames)
                {
                    var transferred = Transfer(frame, (MorphChannelClass)source.ChannelClass, followLip);
                    if (channelClass == MorphChannelClass.FaceCapture && _restriction != null)
                        transferred = _restriction.Refine(name, channel.Frames.Count, transferred);
                    channel.Frames.Add(transferred);
                    if (transferred.Count > 0 && !channel.HasNonEmptyFrame)
                    {
                        channel.HasNonEmptyFrame = true;
                        channel.FirstNonEmptyFrame = channel.Frames.Count - 1;
                    }
                }
                if (!channel.HasNonEmptyFrame) return null;
                variant.Channels.Add(channel);
                return channel;
            }
        }
    }
}
