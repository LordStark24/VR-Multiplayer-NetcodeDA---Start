using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureContentValidation
    {
        internal const string MarkdownPath = FaceCaptureValidator.ReportFolder + "/content.md";
        internal const float MirrorThresholdMillimetres = 2f;
        // An in-between frame may run ahead of or behind its weight: the tongue comes out early on purpose, so its middle frame
        // holds 70 % of the full shape. A limit this wide alone would let the full shape pass at 75 and the rest pose at 25,
        // so every frame also has to move the shape on from the one before it.
        internal const float FrameShareThreshold = 25f;
        internal const float FrameStepThreshold = 5f;
        internal const string PlaceholderMarker = "QFS_FaceCapturePlaceholder";

        [MenuItem("Tools/Archetype Generator/Face Capture/Validate Content")]
        private static void Run()
        {
            var catalog = CharacterContent.LoadCatalog();
            if (catalog == null)
            {
                EditorUtility.DisplayDialog("Face Capture", "There is no compiled character catalog yet.", "OK");
                return;
            }
            string path = Write(Validate(catalog));
            EditorUtility.OpenWithDefaultApp(Path.GetFullPath(path));
        }

        internal static FaceCaptureValidationReport Validate(CharacterCatalogSO catalog, FaceCaptureContentScope scope = FaceCaptureContentScope.Stock)
        {
            var report = new FaceCaptureValidationReport
            {
                Generated = DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture),
                Scope = scope.ToString(),
                CatalogHash = catalog.CatalogHash,
                CoverageComplete = scope == FaceCaptureContentScope.Buyer
            };
            if (catalog.Morphs.Exists(morph => morph.Name == PlaceholderMarker))
                report.Rows.Add(Row("catalog", "-", "-", "C4 placeholder", 1f, 0f, string.Empty, false, "Placeholder ARKit shapes are compiled in. Real content must replace them before release."));
            if (scope == FaceCaptureContentScope.Stock) Required(report, catalog);
            for (int partIndex = 0; partIndex < catalog.Parts.Count; partIndex++)
            {
                if (catalog.Parts[partIndex].FaceRole == (int)FaceRole.None) continue;
                var part = catalog.PartAssets[partIndex];
                var geometry = part.Variants[part.LevelVariants[0]];
                if (geometry.SourceMesh == null) continue;
                var natives = geometry.Channels.ToList();
                string address = catalog.Parts[partIndex].CaptureAddress;
                var payload = string.IsNullOrEmpty(address) ? null : Resources.Load<CompiledCapturePayloadSO>(address);
                if (payload != null)
                {
                    payload.Bind(catalog);
                    var held = payload.VariantAt(part.LevelVariants[0]);
                    if (held != null) natives.AddRange(held.Channels);
                }
                foreach (var channel in natives)
                {
                    if (!Misnamed(channel.Name, out int output)) continue;
                    report.Rows.Add(Row(part.DefinitionId, part.SourceRendererName, channel.Name, "C1 names", 1f, 0f, string.Empty, false,
                        "Rename '" + channel.Name + "' to '" + FaceCaptureShapes.NameOf(output) + "': only exact ARKit camelCase names are captured."));
                }
                foreach (var channel in natives)
                {
                    if (!IsNative(channel)) continue;
                    report.Rows.Add(Frames(part, channel, geometry.SourceMesh.vertexCount));
                }
                Mirror(report, part, geometry, natives);
            }
            return report;
        }

        internal static string Write(FaceCaptureValidationReport report, string path = null)
        {
            path ??= MarkdownPath;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var text = new StringBuilder();
            text.AppendLine("# Face capture content validation");
            text.AppendLine();
            text.AppendLine("Generated " + report.Generated + ". Problems: " + report.Failures + ".");
            text.AppendLine();
            text.AppendLine("| Status | Part | Shapes | Check | Value | Threshold | Note |");
            text.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var row in report.Rows.OrderBy(row => row.Passed).ThenByDescending(row => row.Severity))
                text.AppendLine("| " + (row.Passed ? "ok" : "FAIL") + " | " + row.Body + "/" + row.Face + " | " + row.ShapeSet + " | " + row.Criterion + " | "
                    + row.Value.ToString("0.###", CultureInfo.InvariantCulture) + " " + row.Unit + " | " + row.Threshold.ToString("0.###", CultureInfo.InvariantCulture) + " | " + row.Note + " |");
            File.WriteAllText(path, text.ToString());
            return path;
        }

        internal static void AssertReleaseReady(CharacterCatalogSO catalog)
        {
            var report = Validate(catalog);
            string path = Write(report);
            if (report.Failures > 0)
                throw new InvalidOperationException("Face capture content is not release-ready (" + report.Failures + " problems). Report: " + Path.GetFullPath(path));
            FaceCaptureValidator.AssertReleaseReady(catalog);
        }

        internal static void Required(FaceCaptureValidationReport report, CharacterCatalogSO catalog, List<FaceCaptureContentPart> supplied = null)
        {
            var parts = supplied ?? LoadParts(catalog, report);
            foreach (var part in parts) part.Payload.Bind(catalog);
            if (catalog.Bodies.Count == 0 || parts.Count == 0)
            {
                report.Rows.Add(Row("catalog", "-", "-", "C5 required outputs", RequiredOutputs().Count(), 0f, string.Empty, false,
                    catalog.Bodies.Count == 0 ? "The catalog has no bodies." : "No captured body has a capture payload."));
                return;
            }
            int coverageRows = 0;
            foreach (var body in catalog.Bodies)
            {
                var heads = parts.Where(part => catalog.Parts[part.Index].FaceRole == (int)FaceRole.Head && Assigned(catalog, part, body)).ToList();
                if (heads.Count == 0)
                {
                    report.Rows.Add(Row(body.DefinitionId, "-", "-", "C5 required outputs", RequiredOutputs().Count(), 0f, string.Empty, false,
                        "This body has no captured head part."));
                    continue;
                }
                bool tongueSupplied = parts.Any(part => Assigned(catalog, part, body) && catalog.Parts[part.Index].FaceRole == (int)FaceRole.Tongue
                    && DistinctVariants(part.Part).All(index => Covers(part.Payload.VariantAt(index), (int)FaceCaptureShape.TongueOut, body)));
                foreach (var head in heads)
                {
                    foreach (int variant in DistinctVariants(head.Part))
                    {
                        var held = head.Payload.VariantAt(variant);
                        var missing = RequiredOutputs()
                            .Where(output => !Covers(held, output, body) && !(tongueSupplied && output == (int)FaceCaptureShape.TongueOut))
                            .ToList();
                        report.Rows.Add(Row(body.DefinitionId, head.Part.SourceRendererName, "LOD " + variant, "C5 required outputs", missing.Count, 0f, string.Empty, missing.Count == 0,
                            missing.Count == 0 ? string.Empty : "Missing " + Join(missing)));
                        coverageRows++;
                    }
                }
                foreach (var follower in parts.Where(part => catalog.Parts[part.Index].FaceRole != (int)FaceRole.Head && Assigned(catalog, part, body)))
                {
                    var entry = catalog.Parts[follower.Index];
                    var levels = follower.Part.LevelVariants;
                    var primary = levels.Length > 0 ? follower.Payload.VariantAt(levels[0]) : null;
                    if (primary == null)
                    {
                        report.Rows.Add(Row(body.DefinitionId, follower.Part.SourceRendererName, "LOD 0", "C5 follower coverage", 1f, 0f, string.Empty, false,
                            "Missing full-detail follower payload."));
                        continue;
                    }
                    var expected = primary.Outputs.Where(output => Matches(output.BodyDefinitionId, body)).Select(output => output.Output).ToHashSet();
                    if (entry.FaceRole == (int)FaceRole.Tongue) expected.Add((int)FaceCaptureShape.TongueOut);
                    if (entry.FaceRole == (int)FaceRole.Teeth) expected.Add((int)FaceCaptureShape.JawOpen);
                    for (int level = 0; level < levels.Length; level++)
                    {
                        int variant = entry.CaptureLevelVariants.Length == 0 ? levels[level] : entry.VariantForLevel(level, true);
                        var held = follower.Payload.VariantAt(variant);
                        var missing = expected.Where(output => !Covers(held, output, body)).ToList();
                        string selection = "LOD " + level + (variant == levels[level] ? string.Empty : " (capture uses variant " + variant + ")");
                        report.Rows.Add(Row(body.DefinitionId, follower.Part.SourceRendererName, selection, "C5 follower coverage", missing.Count, 0f, string.Empty, missing.Count == 0,
                            missing.Count == 0 ? string.Empty : "This follower does not deform for " + Join(missing)));
                        coverageRows++;
                    }
                }
            }
            report.CoverageComplete = coverageRows > 0 && report.Rows.All(row => row.Status != FaceCaptureValidationStatus.Incomplete);
        }

        private static List<FaceCaptureContentPart> LoadParts(CharacterCatalogSO catalog, FaceCaptureValidationReport report)
        {
            var parts = new List<FaceCaptureContentPart>();
            for (int partIndex = 0; partIndex < catalog.Parts.Count; partIndex++)
            {
                if (catalog.Parts[partIndex].FaceRole == (int)FaceRole.None) continue;
                string address = catalog.Parts[partIndex].CaptureAddress;
                var payload = string.IsNullOrEmpty(address) ? null : Resources.Load<CompiledCapturePayloadSO>(address);
                if (payload != null) parts.Add(new FaceCaptureContentPart(partIndex, catalog.PartAssets[partIndex], payload));
                else if (!string.IsNullOrEmpty(address) || catalog.Parts[partIndex].CaptureBearing)
                    report.Rows.Add(Row(catalog.Parts[partIndex].DefinitionId, catalog.Parts[partIndex].SourceRendererName, address, "C5 capture payload", 1f, 0f,
                        string.Empty, false, "Missing compiled capture payload."));
            }
            return parts;
        }

        private static bool Assigned(CharacterCatalogSO catalog, FaceCaptureContentPart part, CatalogBodyEntry body)
        {
            var entry = catalog.Parts[part.Index];
            return entry.CaptureBodies.Count > 0 ? entry.CaptureBodies.Contains(body.DefinitionId) : Applies(part.Payload, body);
        }

        private static bool Applies(CompiledCapturePayloadSO payload, CatalogBodyEntry body) =>
            payload.Variants.Any(variant => variant.Outputs.Any(definition => Matches(definition.BodyDefinitionId, body)));

        private static bool Covers(CompiledCapturePayloadVariant variant, int output, CatalogBodyEntry body)
        {
            if (variant == null) return false;
            foreach (var definition in variant.Outputs)
            {
                if (definition.Output != output) continue;
                if (!string.IsNullOrEmpty(definition.BodyDefinitionId))
                {
                    if (Matches(definition.BodyDefinitionId, body)) return true;
                    continue;
                }
                if (definition.Terms.Count == 0) continue;
                foreach (var term in definition.Terms)
                {
                    var channel = variant.FindChannel(term.Channel);
                    if (channel == null) continue;
                    if (string.IsNullOrEmpty(channel.BodyDefinitionId) || string.Equals(channel.BodyDefinitionId, body.DefinitionId, StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        private static bool Matches(string definitionBody, CatalogBodyEntry body) =>
            string.IsNullOrEmpty(definitionBody) || string.Equals(definitionBody, body.DefinitionId, StringComparison.Ordinal);

        private static IEnumerable<int> DistinctVariants(CompiledPartSO part)
        {
            var seen = new HashSet<int>();
            if (part.LevelVariants.Length == 0)
            {
                for (int variant = 0; variant < part.Variants.Count; variant++)
                    if (seen.Add(variant)) yield return variant;
                yield break;
            }
            for (int level = 0; level < part.LevelVariants.Length; level++)
                if (seen.Add(part.LevelVariants[level])) yield return part.LevelVariants[level];
        }

        private static string Join(List<int> outputs) =>
            string.Join(", ", outputs.Take(6).Select(FaceCaptureShapes.NameOf)) + (outputs.Count > 6 ? " and " + (outputs.Count - 6) + " more" : string.Empty);

        internal static IEnumerable<int> RequiredOutputs()
        {
            for (int output = 0; output < FaceCaptureShapes.ArKitCount; output++) yield return output;
        }

        internal static bool Misnamed(string name, out int output)
        {
            output = -1;
            if (name.IndexOf('+') >= 0) return false;
            if (!FaceCaptureShapes.TryParse(name, out output) || output >= FaceCaptureShapes.ArKitCount) return false;
            return !FaceCaptureShapes.TryParseExact(name, out _);
        }

        private static bool IsNative(PartMorphChannel channel) =>
            channel.IsCapture && channel.Name.IndexOf('+') < 0 && FaceCaptureShapes.TryParseExact(channel.Name, out int output) && output < FaceCaptureShapes.ArKitCount;

        // A shape ends at weight 100. Frames before it may bend its path (lips that clear the teeth early), but each still has to
        // be about its weight's share of the full shape: a frame saved at full strength, an empty one or another shape's is not.
        private static FaceCaptureValidationRow Frames(CompiledPartSO part, PartMorphChannel channel, int vertexCount)
        {
            var weights = channel.FrameWeights;
            string note = string.Empty;
            float worst = 0f;
            bool ordered = weights.Length > 0 && weights.Length == channel.Frames.Count && weights[0] > 0f && Mathf.Approximately(weights[^1], 100f);
            for (int frame = 1; frame < weights.Length; frame++) ordered &= weights[frame] > weights[frame - 1];
            if (!ordered)
            {
                worst = 100f;
                note = "Needs its last frame at weight 100 and any others before it (has " + string.Join(", ", weights.Select(Text)) + ").";
            }
            else
            {
                var full = Dense(channel, vertexCount, channel.Frames.Count - 1);
                float length = Dot(full, full);
                float reached = 0f;
                for (int frame = 0; frame < weights.Length - 1; frame++)
                {
                    float share = length > 0f ? Dot(Dense(channel, vertexCount, frame), full) / length * weights[frame] : 0f;
                    float off = Mathf.Abs(share - weights[frame]);
                    if (note.Length == 0 && (share - reached < FrameStepThreshold || 100f - share < FrameStepThreshold))
                        note = "The frame at " + Text(weights[frame]) + " holds " + Text(share) + " % of the full shape, too close to the frame before it or to the full shape.";
                    reached = share;
                    if (off <= worst) continue;
                    worst = off;
                    if (off > FrameShareThreshold) note = "The frame at " + Text(weights[frame]) + " holds " + Text(share) + " % of the full shape.";
                }
            }
            return Row(part.DefinitionId, part.SourceRendererName, channel.Name, "C2 frames", worst, FrameShareThreshold, "%", note.Length == 0, note);

            static string Text(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static float Dot(Vector3[] a, Vector3[] b)
        {
            double sum = 0;
            for (int vertex = 0; vertex < a.Length; vertex++) sum += Vector3.Dot(a[vertex], b[vertex]);
            return (float)sum;
        }

        private static void Mirror(FaceCaptureValidationReport report, CompiledPartSO part, CompiledPartGeometry geometry, List<PartMorphChannel> natives)
        {
            var leftShapes = natives.Where(channel => IsNative(channel) && FaceCaptureShapes.TryParseExact(channel.Name, out int output) && FaceCaptureShapes.IsLeft(output)).ToList();
            if (leftShapes.Count == 0) return;
            var positions = geometry.SourceMesh.vertices;
            int axis = MirrorAxis(positions);
            int[] mirror = MirrorMap(positions, axis);
            foreach (var left in leftShapes)
            {
                FaceCaptureShapes.TryParseExact(left.Name, out int output);
                string rightName = FaceCaptureShapes.NameOf(FaceCaptureShapes.Mirror(output));
                string set = left.Name + " / " + rightName;
                var right = natives.FirstOrDefault(channel => channel.Name == rightName);
                if (right == null)
                {
                    report.Rows.Add(Row(part.DefinitionId, part.SourceRendererName, set, "C3 mirror", 1f, 0f, string.Empty, false, "The mirrored shape " + rightName + " is missing."));
                    continue;
                }
                var leftDeltas = Dense(left, positions.Length, left.Frames.Count - 1);
                var rightDeltas = Dense(right, positions.Length, right.Frames.Count - 1);
                float worst = 0f;
                for (int vertex = 0; vertex < positions.Length; vertex++)
                {
                    int other = mirror[vertex];
                    if (other < 0) continue;
                    Vector3 reflected = leftDeltas[vertex];
                    reflected[axis] = -reflected[axis];
                    worst = Mathf.Max(worst, part.SourceToRig.MultiplyVector(reflected - rightDeltas[other]).magnitude * 1000f);
                }
                bool passed = worst <= MirrorThresholdMillimetres;
                report.Rows.Add(Row(part.DefinitionId, part.SourceRendererName, set, "C3 mirror", worst, MirrorThresholdMillimetres, "mm", passed,
                    passed ? string.Empty : "Left and right shapes are not mirror images of each other."));
            }
        }

        private static Vector3[] Dense(PartMorphChannel channel, int vertexCount, int frameIndex)
        {
            var deltas = new Vector3[vertexCount];
            if (frameIndex < 0) return deltas;
            var frame = channel.Frames[frameIndex];
            float scale = 100f / frame.FrameWeight;
            for (int index = 0; index < frame.Count; index++) deltas[frame.Vertices[index]] = frame.DeltaPositions[index] * scale;
            return deltas;
        }

        internal static int MirrorAxis(Vector3[] positions)
        {
            var bounds = Bounds(positions);
            int stride = Mathf.Max(1, positions.Length / 256);
            int best = 0;
            float bestError = float.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                float error = 0f;
                int samples = 0;
                for (int vertex = 0; vertex < positions.Length; vertex += stride)
                {
                    Vector3 reflected = Reflect(positions[vertex], axis, bounds.center[axis]);
                    float nearest = float.PositiveInfinity;
                    foreach (var other in positions) nearest = Mathf.Min(nearest, (other - reflected).sqrMagnitude);
                    error += Mathf.Sqrt(nearest);
                    samples++;
                }
                error /= samples;
                if (error < bestError)
                {
                    bestError = error;
                    best = axis;
                }
            }
            return best;
        }

        private static int[] MirrorMap(Vector3[] positions, int axis)
        {
            var bounds = Bounds(positions);
            float tolerance = 1e-3f * Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            float tolerance2 = tolerance * tolerance;
            var map = new int[positions.Length];
            for (int vertex = 0; vertex < positions.Length; vertex++)
            {
                Vector3 reflected = Reflect(positions[vertex], axis, bounds.center[axis]);
                int found = -1;
                float nearest = tolerance2;
                for (int other = 0; other < positions.Length; other++)
                {
                    float distance = (positions[other] - reflected).sqrMagnitude;
                    if (distance > nearest) continue;
                    nearest = distance;
                    found = other;
                }
                map[vertex] = found;
            }
            return map;
        }

        private static Vector3 Reflect(Vector3 position, int axis, float centre)
        {
            position[axis] = 2f * centre - position[axis];
            return position;
        }

        private static Bounds Bounds(Vector3[] positions)
        {
            var bounds = new Bounds(positions[0], Vector3.zero);
            foreach (var position in positions) bounds.Encapsulate(position);
            return bounds;
        }

        private static FaceCaptureValidationRow Row(string body, string face, string shapes, string criterion, float value, float threshold, string unit, bool passed, string note) =>
            new FaceCaptureValidationRow
            {
                Body = body,
                Face = face,
                Level = 0,
                Criterion = criterion,
                ShapeSet = shapes,
                Value = value,
                Threshold = threshold,
                Unit = unit,
                Severity = threshold > 0f ? value / threshold : passed ? 0f : 1f,
                Status = passed ? FaceCaptureValidationStatus.Pass : FaceCaptureValidationStatus.Fail,
                Note = note
            };
    }
}
