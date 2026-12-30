using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class FaceCaptureCompiler
    {
        public const string BlinkCorrectivePrefix = "QFS.BlinkCorrective.";
        public const int MinimumFaceVertices = 64;
        private static readonly string[] DesignedBlinkSources = { "FM_EyeBlink", "Anim_Eyeblink" };
        private static readonly string[] BlinkCorrectivePrefixes = { "Cor_Eyeblink+", "Fix_EyeBlink+" };
        private static readonly string[] Sides = { CharacterLidGeometry.LeftSide, CharacterLidGeometry.RightSide };

        public static void Compile(CompiledPartSO part, CatalogPartEntry entry, SkinnedMeshRenderer renderer, Transform sourceRoot,
            CompiledBody body, bool isBody, FaceRole role, CharacterCompilationSession session, string identity, Func<string, int> ensureMorph)
        {
            var primary = part.Variants[part.LevelVariants[0]];
            entry.FaceRole = (int)role;
            if (role == FaceRole.None) return;
            string designed = DesignedSource(primary);
            EyeFrame? eyes = null;
            if (role == FaceRole.Head)
            {
                var animator = sourceRoot.GetComponentInChildren<Animator>(true);
                var head = animator != null ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
                var leftEye = head != null ? FindChild(head, "LeftEye") : null;
                var rightEye = head != null ? FindChild(head, "RightEye") : null;
                int headBone = head != null ? Array.IndexOf(renderer.bones, head) : -1;
                if (headBone < 0 || leftEye == null || rightEye == null)
                    session.Warn(identity, "face part has no humanoid Head/LeftEye/RightEye bones: blink cannot be derived");
                else
                {
                    var headToMesh = renderer.sharedMesh.bindposes[headBone].inverse * head.worldToLocalMatrix;
                    eyes = new EyeFrame(headToMesh.MultiplyPoint3x4(leftEye.position), headToMesh.MultiplyPoint3x4(rightEye.position),
                        headToMesh.MultiplyVector(Vector3.up));
                    DeriveBlink(primary, designed, eyes.Value);
                }
            }
            bool ownBlink = eyes != null && designed == null && !HasNativeBlink(primary) && CharacterLidGeometry.HasOwnBlink(primary);
            primary.CaptureOutputs = Outputs(primary, designed);
            if (role == FaceRole.Head) CompileLidInteractions(primary);
            foreach (var variant in part.Variants)
            {
                if (!ReferenceEquals(variant, primary) && ownBlink) ReducedLids(primary, variant, eyes.Value);
                if (!ReferenceEquals(variant, primary)) TransferMissing(primary, variant);
                if (!ReferenceEquals(variant, primary))
                    variant.CaptureOutputs = primary.CaptureOutputs.Select(output => CharacterCompilationSession.Copy(output)).ToList();
                if (!ReferenceEquals(variant, primary))
                {
                    variant.LidInteractions = new List<CaptureLidInteraction>(primary.LidInteractions.Count);
                    foreach (var interaction in primary.LidInteractions)
                    {
                        var retargeted = Retarget(interaction, variant);
                        if (retargeted == null)
                        {
                            session.Fail(identity, "lid interaction driver " + interaction.DriverChannel + " is missing on variant " + variant.Key);
                            continue;
                        }
                        variant.LidInteractions.Add(retargeted);
                    }
                }
                foreach (var channel in variant.Channels)
                    if (channel.IsCapture) channel.BodyDefinitionId = body.DefinitionId;
            }
            entry.CaptureBearing = primary.CaptureOutputs.Count > 0;
            entry.CaptureBodies = new List<string> { body.DefinitionId };
            entry.CaptureFactors = FactorNames(primary.CaptureOutputs)
                .Select(name => new CatalogStableChannel { Name = name, MorphIndex = ensureMorph(name) }).ToList();
        }

        internal readonly struct EyeFrame
        {
            public readonly Vector3 Left;
            public readonly Vector3 Right;
            public readonly Vector3 Middle;
            public readonly Vector3 Axis;
            public readonly Vector3 Up;
            public readonly float Spacing;

            public EyeFrame(Vector3 left, Vector3 right, Vector3 up)
            {
                Left = left;
                Right = right;
                Middle = (left + right) * 0.5f;
                Axis = (left - right).normalized;
                Up = Vector3.ProjectOnPlane(up, Axis).normalized;
                Spacing = Vector3.Distance(left, right);
            }

            public bool IsLeft(Vector3 vertex) => Vector3.Dot(vertex - Middle, Axis) > 0f;
        }

        internal static FaceRole RoleOf(SkinnedMeshRenderer renderer, CompiledBody body, bool isBody, int category, bool captureShapes)
        {
            if (category == (int)PartCategory.FacialHair) return FaceRole.FacialHair;
            if (captureShapes)
            {
                string name = renderer.name.ToLowerInvariant();
                if (name.Contains("teeth") || name.Contains("tooth")) return FaceRole.Teeth;
                if (name.Contains("tongue")) return FaceRole.Tongue;
                if (name.Contains("lash")) return FaceRole.Eyelashes;
                if (name.Contains("brow")) return FaceRole.Eyebrows;
            }
            return isBody && IsFace(renderer, body) ? FaceRole.Head : FaceRole.None;
        }

        internal static bool HasNativeCapture(Mesh mesh)
        {
            if (mesh == null) return false;
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                if (FaceCaptureShapes.IsCaptureChannelName(mesh.GetBlendShapeName(shape))) return true;
            return false;
        }

        public static FaceRole[] ResolveRoles(IReadOnlyList<SkinnedMeshRenderer> renderers, CompiledBody body, bool isBody,
            IReadOnlyList<int> categories, CharacterCompilationSession session, string identity,
            IReadOnlyList<string> rendererPaths, IReadOnlyList<DefinitionBaseSO.FaceRoleOverride> overrides)
        {
            var roles = new FaceRole[renderers.Count];
            var matched = new bool[overrides.Count];
            int best = -1;
            int bestDominance = -1;
            bool bestOverridden = false;
            for (int index = 0; index < renderers.Count; index++)
            {
                var renderer = renderers[index];
                if (renderer == null || renderer.sharedMesh == null)
                {
                    roles[index] = FaceRole.None;
                    continue;
                }
                int overrideIndex = OverrideIndex(overrides, rendererPaths[index]);
                FaceRole candidate;
                if (overrideIndex >= 0)
                {
                    matched[overrideIndex] = true;
                    candidate = overrides[overrideIndex].Role;
                }
                else candidate = RoleOf(renderer, body, isBody, categories[index], HasNativeCapture(renderer.sharedMesh));
                roles[index] = candidate;
                if (candidate != FaceRole.Head) continue;
                if (overrideIndex >= 0)
                {
                    if (best >= 0 && bestOverridden) session.Warn(identity, "more than one renderer is overridden as the face");
                    else
                    {
                        best = index;
                        bestDominance = int.MaxValue;
                        bestOverridden = true;
                    }
                    continue;
                }
                if (bestOverridden) continue;
                int dominance = HeadDominance(renderer, body);
                if (best >= 0) session.Warn(identity, "'" + renderers[best].name + "' and '" + renderer.name + "' both look like the face");
                if (dominance > bestDominance)
                {
                    best = index;
                    bestDominance = dominance;
                }
            }
            for (int index = 0; index < overrides.Count; index++)
                if (!matched[index]) session.Warn(identity, "face role override '" + overrides[index].RendererPath + "' matches no renderer");
            for (int index = 0; index < roles.Length; index++)
                if (index != best && roles[index] == FaceRole.Head) roles[index] = FaceRole.None;
            return roles;
        }

        private static int OverrideIndex(IReadOnlyList<DefinitionBaseSO.FaceRoleOverride> overrides, string path)
        {
            for (int index = 0; index < overrides.Count; index++)
                if (string.Equals(overrides[index].RendererPath, path, StringComparison.Ordinal)) return index;
            return -1;
        }

        internal static int HeadDominance(SkinnedMeshRenderer renderer, CompiledBody body)
        {
            if (body.HeadIndex < 0 || renderer.sharedMesh == null) return 0;
            string headName = body.BoneNames[body.HeadIndex];
            int headBone = Array.FindIndex(renderer.bones, bone => bone != null && bone.name == headName);
            if (headBone < 0) return 0;
            var mesh = renderer.sharedMesh;
            using var counts = mesh.GetBonesPerVertex();
            using var weights = mesh.GetAllBoneWeights();
            int offset = 0;
            int dominated = 0;
            for (int vertex = 0; vertex < counts.Length; vertex++)
            {
                if (counts[vertex] > 0 && weights[offset].boneIndex == headBone) dominated++;
                offset += counts[vertex];
            }
            return dominated;
        }

        internal static bool IsFace(SkinnedMeshRenderer renderer, CompiledBody body)
        {
            if (body.HeadIndex < 0 || renderer.sharedMesh == null) return false;
            int dominated = HeadDominance(renderer, body);
            return dominated >= MinimumFaceVertices && dominated * 2 >= renderer.sharedMesh.vertexCount;
        }

        internal static bool HasCaptureChannels(CompiledPartGeometry geometry) =>
            geometry.Channels.Any(channel => channel.IsCapture && channel.HasNonEmptyFrame);

        internal static string DesignedSource(CompiledPartGeometry geometry) =>
            DesignedBlinkSources.FirstOrDefault(name => NonEmpty(geometry.FindChannel(name)));

        internal static bool HasNativeBlink(CompiledPartGeometry geometry) =>
            NonEmpty(geometry.FindChannel(FaceCaptureShapes.NameOf((int)FaceCaptureShape.EyeBlinkLeft)))
            && NonEmpty(geometry.FindChannel(FaceCaptureShapes.NameOf((int)FaceCaptureShape.EyeBlinkRight)));

        internal static void DeriveBlink(CompiledPartGeometry geometry, string designed, EyeFrame eyes)
        {
            var vertices = geometry.SourceMesh.vertices;
            int count = vertices.Length;
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector3[count];
            if (designed != null)
            {
                var source = geometry.FindChannel(designed);
                if (!NonEmpty(source)) return;
                Read(source, positions, normals, tangents);
                AddSplit(geometry, CharacterLidGeometry.BlinkSourcePrefix, "", vertices, eyes, positions, normals, tangents);
                foreach (var corrective in geometry.Channels.ToList())
                {
                    string stable = CorrectiveStable(corrective.Name);
                    if (stable == null || !NonEmpty(corrective)) continue;
                    Read(corrective, positions, normals, tangents);
                    AddSplit(geometry, BlinkCorrectivePrefix, "+" + stable, vertices, eyes, positions, normals, tangents);
                }
                return;
            }
            if (HasNativeBlink(geometry))
            {
                AddNativeSplit(geometry, vertices, eyes, positions, normals, tangents);
                return;
            }
            if (LidBlinks(geometry)) return;
            if (!EmotionLids(geometry, vertices, eyes, positions, normals, tangents)) return;
            AddSplit(geometry, CharacterLidGeometry.BlinkSourcePrefix, "", vertices, eyes, positions, normals, tangents);
        }

        private static Transform FindChild(Transform parent, string name)
        {
            foreach (var child in parent.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }

        internal static string CorrectiveStable(string channelName)
        {
            foreach (string prefix in BlinkCorrectivePrefixes)
                if (channelName.Length > prefix.Length && channelName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return channelName.Substring(prefix.Length);
            return null;
        }

        // The same shapes, at the same values, as Character Look's blink: the halfway shape is full at half closed, where it
        // keeps the lid on the eyeball's curve, and each corrective follows its customization.
        private static bool LidBlinks(CompiledPartGeometry geometry)
        {
            if (!CharacterLidGeometry.HasOwnBlink(geometry)) return false;
            int count = geometry.SourceMesh.vertexCount;
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector3[count];
            foreach (string side in Sides)
            {
                Read(geometry.FindChannel(CharacterLidGeometry.OwnBlinkPrefix + side), positions, normals, tangents);
                var source = Add(geometry, CharacterLidGeometry.BlinkSourcePrefix + side, positions, normals, tangents);
                var middle = geometry.FindChannel(CharacterLidGeometry.OwnBlinkMiddlePrefix + side);
                if (middle != null && middle.Frames.Count > 0)
                {
                    var halfPositions = new Vector3[count];
                    var halfNormals = new Vector3[count];
                    var halfTangents = new Vector3[count];
                    Read(middle, halfPositions, halfNormals, halfTangents);
                    for (int vertex = 0; vertex < count; vertex++)
                    {
                        halfPositions[vertex] += positions[vertex] * 0.5f;
                        halfNormals[vertex] += normals[vertex] * 0.5f;
                        halfTangents[vertex] += tangents[vertex] * 0.5f;
                    }
                    AddHalf(source, halfPositions, halfNormals, halfTangents);
                }
                string prefix = CharacterLidGeometry.OwnBlinkPrefix + side + "+";
                foreach (var corrective in geometry.Channels.ToList())
                {
                    if (!corrective.Name.StartsWith(prefix, StringComparison.Ordinal) || !NonEmpty(corrective)) continue;
                    Read(corrective, positions, normals, tangents);
                    Add(geometry, BlinkCorrectivePrefix + side + "+" + corrective.Name.Substring(prefix.Length), positions, normals, tangents);
                }
            }
            return true;
        }

        // The head's own blink curves the lid over the eyeball, which takes all of the lid's points: on a level that lost some,
        // the eyeball comes through it. The flatter lids from the expressions stay closed there. They follow every
        // customization by themselves, so their correctives are empty and the level keeps the full level's outputs.
        private static void ReducedLids(CompiledPartGeometry primary, CompiledPartGeometry variant, EyeFrame eyes)
        {
            if (Sides.All(side => LidPoints(variant, side) >= LidPoints(primary, side)) && LidBlinks(variant)) return;
            int count = variant.SourceMesh.vertexCount;
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector3[count];
            if (!EmotionLids(variant, variant.SourceMesh.vertices, eyes, positions, normals, tangents)) return;
            AddSplit(variant, CharacterLidGeometry.BlinkSourcePrefix, "", variant.SourceMesh.vertices, eyes, positions, normals, tangents);
            foreach (string side in Sides)
            {
                var source = variant.FindChannel(CharacterLidGeometry.BlinkSourcePrefix + side);
                if (primary.FindChannel(source.Name).Frames.Count < 2) continue;
                Read(source, positions, normals, tangents);
                for (int vertex = 0; vertex < count; vertex++)
                {
                    positions[vertex] *= 0.5f;
                    normals[vertex] *= 0.5f;
                    tangents[vertex] *= 0.5f;
                }
                AddHalf(source, positions, normals, tangents);
            }
            var none = new Vector3[count];
            foreach (var corrective in primary.Channels)
                if (corrective.Name.StartsWith(BlinkCorrectivePrefix, StringComparison.Ordinal) && variant.FindChannel(corrective.Name) == null)
                    Add(variant, corrective.Name, none, none, none);
        }

        private static int LidPoints(CompiledPartGeometry geometry, string side)
        {
            var channel = geometry.FindChannel(CharacterLidGeometry.OwnBlinkPrefix + side);
            return NonEmpty(channel) ? channel.Frames[MaxFrame(channel)].Count : 0;
        }

        private static void AddHalf(PartMorphChannel source, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            var half = MeshSourceView.ExtractSparse(positions, normals, tangents);
            half.FrameWeight = 50f;
            source.FrameWeights = new[] { 50f, 100f };
            source.Frames.Insert(0, half);
        }

        private static bool EmotionLids(CompiledPartGeometry geometry, Vector3[] vertices, EyeFrame eyes, Vector3[] positions,
            Vector3[] normals, Vector3[] tangents)
        {
            var sleepy = FindIgnoringCase(geometry, "EX_Sleepy_MClosed");
            var relaxed = FindIgnoringCase(geometry, "EX_Relaxed_MClosed");
            if (!NonEmpty(sleepy) || !NonEmpty(relaxed)) return false;
            return CharacterLidGeometry.BuildSource(vertices, sleepy, relaxed, eyes.Left, eyes.Right, eyes.Up, positions, normals, tangents);
        }

        private static PartMorphChannel FindIgnoringCase(CompiledPartGeometry geometry, string name) =>
            geometry.Channels.FirstOrDefault(channel => string.Equals(channel.Name, name, StringComparison.OrdinalIgnoreCase));

        private static void AddSplit(CompiledPartGeometry geometry, string prefix, string suffix, Vector3[] vertices, EyeFrame eyes,
            Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            int count = vertices.Length;
            for (int side = 0; side < 2; side++)
            {
                var splitPositions = new Vector3[count];
                var splitNormals = new Vector3[count];
                var splitTangents = new Vector3[count];
                for (int vertex = 0; vertex < count; vertex++)
                {
                    if (eyes.IsLeft(vertices[vertex]) != (side == 0)) continue;
                    splitPositions[vertex] = positions[vertex];
                    splitNormals[vertex] = normals[vertex];
                    splitTangents[vertex] = tangents[vertex];
                }
                Add(geometry, prefix + Sides[side] + suffix, splitPositions, splitNormals, splitTangents);
            }
        }

        private static void AddNativeSplit(CompiledPartGeometry geometry, Vector3[] vertices, EyeFrame eyes,
            Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            int count = vertices.Length;
            for (int side = 0; side < 2; side++)
            {
                var shape = side == 0 ? FaceCaptureShape.EyeBlinkLeft : FaceCaptureShape.EyeBlinkRight;
                var native = geometry.FindChannel(FaceCaptureShapes.NameOf((int)shape));
                if (!NonEmpty(native)) continue;
                Read(native, positions, normals, tangents);
                var splitPositions = new Vector3[count];
                var splitNormals = new Vector3[count];
                var splitTangents = new Vector3[count];
                for (int vertex = 0; vertex < count; vertex++)
                {
                    if (eyes.IsLeft(vertices[vertex]) != (side == 0)) continue;
                    splitPositions[vertex] = positions[vertex];
                    splitNormals[vertex] = normals[vertex];
                    splitTangents[vertex] = tangents[vertex];
                }
                Add(geometry, CharacterLidGeometry.BlinkSourcePrefix + Sides[side], splitPositions, splitNormals, splitTangents);
            }
        }

        internal static void Read(PartMorphChannel channel, Vector3[] positions, Vector3[] normals, Vector3[] tangents) =>
            CharacterLidGeometry.Read(channel, positions, normals, tangents);

        internal static int MaxFrame(PartMorphChannel channel) => CharacterLidGeometry.MaxFrame(channel);

        internal static PartMorphChannel Add(CompiledPartGeometry geometry, string name, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            var frame = MeshSourceView.ExtractSparse(positions, normals, tangents);
            frame.FrameWeight = 100f;
            var channel = new PartMorphChannel
            {
                MorphIndex = -1,
                MeshChannelIndex = NextChannelIndex(geometry),
                Name = name,
                ChannelClass = (int)MorphChannelClass.FaceCapture,
                FrameWeights = new[] { 100f },
                Frames = new List<SparseMorphFrame> { frame },
                HasNonEmptyFrame = frame.Count > 0,
                FirstNonEmptyFrame = frame.Count > 0 ? 0 : -1
            };
            geometry.Channels.Add(channel);
            return channel;
        }

        internal static int NextChannelIndex(CompiledPartGeometry geometry)
        {
            int next = geometry.SourceMesh.blendShapeCount;
            foreach (var channel in geometry.Channels) next = Math.Max(next, channel.MeshChannelIndex + 1);
            return next;
        }

        internal static void TransferMissing(CompiledPartGeometry source, CompiledPartGeometry target)
        {
            var missing = source.Channels
                .Where(channel => channel.IsCapture && channel.HasNonEmptyFrame && target.FindChannel(channel.Name) == null).ToList();
            if (missing.Count == 0) return;
            var bindings = BindPieces(source.SourceMesh.vertices, SurfaceTransfer.Triangles(source.SourceMesh), target.SourceMesh.vertices, SurfaceTransfer.Triangles(target.SourceMesh));
            int sourceCount = source.SourceMesh.vertexCount;
            int targetCount = target.SourceMesh.vertexCount;
            var sourcePositions = new Vector3[sourceCount];
            var sourceNormals = new Vector3[sourceCount];
            var sourceTangents = new Vector3[sourceCount];
            foreach (var channel in missing)
            {
                var transferred = new PartMorphChannel
                {
                    MorphIndex = -1,
                    MeshChannelIndex = NextChannelIndex(target),
                    Name = channel.Name,
                    ChannelClass = channel.ChannelClass,
                    BodyDefinitionId = channel.BodyDefinitionId,
                    BodyOrdinal = channel.BodyOrdinal,
                    FrameWeights = (float[])channel.FrameWeights.Clone(),
                    Frames = new List<SparseMorphFrame>()
                };
                foreach (var frame in channel.Frames)
                {
                    SurfaceTransfer.Dense(frame, sourcePositions, sourceNormals, sourceTangents);
                    var positions = new Vector3[targetCount];
                    var normals = new Vector3[targetCount];
                    var tangents = new Vector3[targetCount];
                    for (int vertex = 0; vertex < targetCount; vertex++)
                    {
                        positions[vertex] = bindings[vertex].Blend(sourcePositions);
                        normals[vertex] = bindings[vertex].Blend(sourceNormals);
                        tangents[vertex] = bindings[vertex].Blend(sourceTangents);
                    }
                    var copy = MeshSourceView.ExtractSparse(positions, normals, tangents);
                    copy.FrameWeight = frame.FrameWeight;
                    transferred.Frames.Add(copy);
                    if (copy.Count > 0 && !transferred.HasNonEmptyFrame)
                    {
                        transferred.HasNonEmptyFrame = true;
                        transferred.FirstNonEmptyFrame = transferred.Frames.Count - 1;
                    }
                }
                target.Channels.Add(transferred);
            }
        }

        // The nearest surface alone is not enough inside a closed mouth, where both rows of teeth and the tongue lie within a
        // millimetre: a lower tooth bound to the upper row stays up when the jaw opens. A piece follows the piece most of it is on.
        internal static SurfaceBinding[] BindPieces(Vector3[] sourceVertices, int[] sourceTriangles, Vector3[] vertices, int[] triangles)
        {
            var bindings = SurfaceTransfer.Bind(sourceVertices, sourceTriangles, vertices);
            var sourcePieces = Pieces(sourceVertices, sourceTriangles);
            var pieces = Pieces(vertices, triangles);
            foreach (var piece in Enumerable.Range(0, vertices.Length).GroupBy(vertex => pieces[vertex]))
            {
                var ranked = piece.GroupBy(vertex => sourcePieces[bindings[vertex].A]).OrderByDescending(group => group.Count()).ThenBy(group => group.Key).ToList();
                if (ranked.Count < 2 || ranked[0].Count() * 2 <= piece.Count()) continue;
                var strays = ranked.Skip(1).SelectMany(group => group).ToArray();
                var own = new List<int>();
                for (int corner = 0; corner < sourceTriangles.Length; corner += 3)
                    if (sourcePieces[sourceTriangles[corner]] == ranked[0].Key)
                        for (int offset = 0; offset < 3; offset++) own.Add(sourceTriangles[corner + offset]);
                var rebound = SurfaceTransfer.Bind(sourceVertices, own.ToArray(), Array.ConvertAll(strays, vertex => vertices[vertex]));
                for (int stray = 0; stray < strays.Length; stray++) bindings[strays[stray]] = rebound[stray];
            }
            return bindings;
        }

        // The connected piece of every vertex; vertices at one position are one point, so a seam doesn't split a piece.
        private static int[] Pieces(Vector3[] vertices, int[] triangles)
        {
            var points = new Dictionary<Vector3, int>();
            var parent = new int[vertices.Length];
            for (int vertex = 0; vertex < vertices.Length; vertex++)
            {
                if (!points.TryGetValue(vertices[vertex], out int point)) points.Add(vertices[vertex], point = vertex);
                parent[vertex] = point;
            }
            int Root(int vertex)
            {
                while (parent[vertex] != vertex) vertex = parent[vertex] = parent[parent[vertex]];
                return vertex;
            }
            for (int corner = 0; corner < triangles.Length; corner += 3)
            {
                parent[Root(triangles[corner + 1])] = Root(triangles[corner]);
                parent[Root(triangles[corner + 2])] = Root(triangles[corner]);
            }
            for (int vertex = 0; vertex < vertices.Length; vertex++) parent[vertex] = Root(vertex);
            return parent;
        }

        private readonly struct Source
        {
            public readonly PartMorphChannel Channel;
            public readonly float Sign;
            public readonly string FirstMorph;
            public readonly CaptureFactorKind FirstKind;
            public readonly string SecondMorph;
            public readonly CaptureFactorKind SecondKind;

            public Source(PartMorphChannel channel, float sign, string firstMorph, CaptureFactorKind firstKind,
                string secondMorph, CaptureFactorKind secondKind)
            {
                Channel = channel;
                Sign = sign;
                FirstMorph = firstMorph;
                FirstKind = firstKind;
                SecondMorph = secondMorph;
                SecondKind = secondKind;
            }
        }

        internal static List<CaptureOutputDefinition> Outputs(CompiledPartGeometry geometry, string designed)
        {
            var outputs = new List<CaptureOutputDefinition>();
            for (int output = 0; output < FaceCaptureShapes.ArKitCount; output++)
            {
                var sources = new List<Source>();
                var native = geometry.FindChannel(FaceCaptureShapes.NameOf(output));
                bool hasNative = NonEmpty(native);
                if (hasNative) sources.Add(new Source(native, 1f, null, CaptureFactorKind.One, null, CaptureFactorKind.One));
                if (output == (int)FaceCaptureShape.EyeBlinkLeft) AddBlinkSources(geometry, sources, CharacterLidGeometry.LeftSide, hasNative, designed);
                if (output == (int)FaceCaptureShape.EyeBlinkRight) AddBlinkSources(geometry, sources, CharacterLidGeometry.RightSide, hasNative, designed);
                foreach (var channel in geometry.Channels)
                    if (NonEmpty(channel) && FaceCaptureShapes.TrySplitCorrective(channel.Name, out int corrected, out string stable) && corrected == output)
                        sources.Add(new Source(channel, 1f, stable, CaptureFactorKind.Value, null, CaptureFactorKind.One));
                if (sources.Count > 0) outputs.Add(Definition(output, sources));
            }
            return outputs;
        }

        private static CaptureOutputDefinition Definition(int output, List<Source> sources)
        {
            float[] knots = Knots(sources);
            var definition = new CaptureOutputDefinition { Output = output, FrameWeights = knots };
            var coefficients = new float[0];
            foreach (var source in sources)
            {
                if (coefficients.Length < source.Channel.FrameWeights.Length) coefficients = new float[source.Channel.FrameWeights.Length];
                for (int knot = 0; knot < knots.Length; knot++)
                {
                    StableMorphSampler.SampleCoefficients(knots[knot], source.Channel.FrameWeights, coefficients);
                    for (int frame = 0; frame < source.Channel.FrameWeights.Length; frame++)
                    {
                        if (coefficients[frame] == 0f) continue;
                        definition.Terms.Add(Term(source, frame, knot, source.Sign * coefficients[frame]));
                    }
                }
            }
            return definition;
        }

        private static float[] Knots(List<Source> sources)
        {
            var knots = new List<float>();
            float highest = 0f;
            bool multiframe = false;
            foreach (var source in sources)
            {
                multiframe |= source.Channel.FrameWeights.Length > 1;
                foreach (float weight in source.Channel.FrameWeights)
                {
                    if (weight <= 0f) continue;
                    if (!knots.Contains(weight)) knots.Add(weight);
                    highest = Math.Max(highest, weight);
                }
            }
            if (multiframe && highest > 0f && !knots.Contains(highest * 2f)) knots.Add(highest * 2f);
            knots.Sort();
            return knots.ToArray();
        }

        private static void AddBlinkSources(CompiledPartGeometry geometry, List<Source> sources, string side, bool hasNative, string designed)
        {
            var source = geometry.FindChannel(CharacterLidGeometry.BlinkSourcePrefix + side);
            if (!NonEmpty(source)) return;
            if (hasNative && designed == null) return;
            var remaining = designed == null ? CaptureFactorKind.One : CaptureFactorKind.Complement;
            sources.Add(hasNative
                ? new Source(source, -1f, designed, CaptureFactorKind.Value, null, CaptureFactorKind.One)
                : new Source(source, 1f, designed, remaining, null, CaptureFactorKind.One));
            string prefix = BlinkCorrectivePrefix + side + "+";
            foreach (var corrective in geometry.Channels)
            {
                if (!NonEmpty(corrective) || !corrective.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string stable = corrective.Name.Substring(prefix.Length);
                sources.Add(hasNative
                    ? new Source(corrective, -1f, designed, CaptureFactorKind.Value, stable, CaptureFactorKind.Value)
                    : new Source(corrective, 1f, stable, CaptureFactorKind.Value, designed, remaining));
            }
        }

        private static CaptureTerm Term(Source source, int channelFrame, int outputFrame, float scale) => new CaptureTerm
        {
            Channel = source.Channel.Name,
            ChannelFrame = channelFrame,
            OutputFrame = outputFrame,
            Scale = scale,
            FirstMorph = source.FirstKind == CaptureFactorKind.One ? null : source.FirstMorph,
            FirstKind = (int)source.FirstKind,
            SecondMorph = source.SecondKind == CaptureFactorKind.One ? null : source.SecondMorph,
            SecondKind = (int)source.SecondKind
        };

        internal static CaptureTerm Term(PartMorphChannel channel, float sign, string first, CaptureFactorKind firstKind, string second, CaptureFactorKind secondKind)
        {
            var source = new Source(channel, sign, first, firstKind, second, secondKind);
            return Term(source, MaxFrame(channel), 0, sign * 100f / channel.Frames[MaxFrame(channel)].FrameWeight);
        }

        internal static IEnumerable<string> FactorNames(List<CaptureOutputDefinition> outputs) =>
            outputs.SelectMany(output => output.Terms).SelectMany(term => new[] { term.FirstMorph, term.SecondMorph })
                .Where(name => !string.IsNullOrEmpty(name)).Distinct().OrderBy(name => name, StringComparer.Ordinal);

        internal static CaptureLidInteraction Retarget(CaptureLidInteraction interaction, CompiledPartGeometry variant)
        {
            var copy = new CaptureLidInteraction
            {
                Channel = interaction.Channel,
                DriverChannel = interaction.DriverChannel,
                DriverDomain = interaction.DriverDomain,
                DriverOutput = interaction.DriverOutput,
                DriverFrame = interaction.DriverFrame,
                DriverFrameWeights = (float[])interaction.DriverFrameWeights.Clone(),
                Side = interaction.Side
            };
            if (copy.DriverDomain == (int)LiveChannelDomain.Capture) return copy;
            var driver = variant.FindChannel(copy.DriverChannel);
            if (driver == null) return null;
            copy.DriverOutput = driver.MeshChannelIndex;
            copy.DriverFrameWeights = (float[])driver.FrameWeights.Clone();
            return copy;
        }

        internal static void CompileLidInteractions(CompiledPartGeometry geometry)
        {
            int count = geometry.SourceMesh.vertexCount;
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector3[count];
            var support = CharacterLidGeometry.ClosureSupport(geometry);
            var residual = ClosureDrivers(geometry);
            foreach (var driver in geometry.Channels.ToArray())
            {
                if (!driver.HasNonEmptyFrame || !driver.IsLive || driver.IsCapture) continue;
                if (residual.Contains(driver.Name)) continue;
                bool multiframe = driver.Frames.Count > 1;
                for (int side = 0; side < 2; side++)
                {
                    for (int frame = 0; frame < driver.Frames.Count; frame++)
                    {
                        if (driver.Frames[frame].Count == 0) continue;
                        SurfaceTransfer.Dense(driver.Frames[frame], positions, normals, tangents);
                        for (int vertex = 0; vertex < count; vertex++)
                        {
                            float mask = -support[side][vertex];
                            positions[vertex] *= mask;
                            normals[vertex] *= mask;
                            tangents[vertex] *= mask;
                        }
                        string name = "QFS.LidCancel." + Sides[side] + "." + driver.Name + (multiframe ? ".f" + frame : string.Empty);
                        var cancellation = Add(geometry, name, positions, normals, tangents);
                        if (!cancellation.HasNonEmptyFrame) continue;
                        geometry.LidInteractions.Add(new CaptureLidInteraction
                        {
                            Channel = cancellation.Name,
                            DriverChannel = driver.Name,
                            DriverFrame = frame,
                            DriverDomain = (int)LiveChannelDomain.Source,
                            DriverOutput = driver.MeshChannelIndex,
                            DriverFrameWeights = (float[])driver.FrameWeights.Clone(),
                            Side = side
                        });
                    }
                }
            }
        }

        private static HashSet<string> ClosureDrivers(CompiledPartGeometry geometry)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            string designed = DesignedSource(geometry);
            if (designed != null) names.Add(designed);
            names.Add(FaceCaptureShapes.NameOf((int)FaceCaptureShape.EyeBlinkLeft));
            names.Add(FaceCaptureShapes.NameOf((int)FaceCaptureShape.EyeBlinkRight));
            foreach (var channel in geometry.Channels)
            {
                if (CorrectiveStable(channel.Name) != null) names.Add(channel.Name);
                else if (channel.Name.StartsWith(CharacterLidGeometry.BlinkSourcePrefix, StringComparison.Ordinal)) names.Add(channel.Name);
            }
            return names;
        }

        private static bool NonEmpty(PartMorphChannel channel) => channel != null && channel.HasNonEmptyFrame;
    }
}
