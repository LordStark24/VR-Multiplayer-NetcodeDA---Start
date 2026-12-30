using System;
using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureClosedLids
    {
        internal static Vector3[][] ForPart(CharacterCatalogSO catalog, ResolvedCharacter resolved, CompiledPartSO target, CompiledPartGeometry targetGeometry,
            int level, CapturePayloadView capture)
        {
            ResolvedPart head = null;
            foreach (var part in resolved.Parts)
                if (catalog.Parts[part.PartIndex].FaceRole == (int)FaceRole.Head) { head = part; break; }
            if (head == null) return null;
            var entry = catalog.Parts[head.PartIndex];
            var source = catalog.PartAssets[head.PartIndex];
            int variant = source.LevelVariants[level];
            CompiledCapturePayloadVariant held;
            if (source.PartGuid == target.PartGuid) held = capture.Variant;
            else
            {
                var payload = Resources.Load<CompiledCapturePayloadSO>(entry.CaptureAddress);
                if (payload == null) throw new InvalidOperationException("Missing capture payload: " + entry.CaptureAddress);
                payload.Bind(catalog);
                held = payload.VariantAt(variant);
            }
            var geometry = source.Variants[variant];
            var neutral = geometry.SourceMesh.vertices;
            var designed = (Vector3[])neutral.Clone();
            foreach (var channel in geometry.Channels)
            {
                if (channel.IsLive && channel.Name.StartsWith(MorphSemantics.LivePrefix, StringComparison.Ordinal)) continue;
                if (!Matches(channel.BodyDefinitionId, resolved.BodyDefinitionId)) continue;
                var factors = new float[channel.FrameWeights.Length];
                StableMorphSampler.SampleCoefficients(resolved.MorphValue(channel.MorphIndex), channel.FrameWeights, factors);
                for (int frame = 0; frame < factors.Length; frame++) Add(designed, channel.Frames[frame], factors[frame]);
            }
            var corrections = new Vector3[2][];
            int[] triangles = SurfaceTransfer.Triangles(geometry.SourceMesh);
            for (int side = 0; side < 2; side++)
            {
                int output = (int)(side == 0 ? FaceCaptureShape.EyeBlinkLeft : FaceCaptureShape.EyeBlinkRight);
                var closed = (Vector3[])designed.Clone();
                foreach (var definition in held.Outputs)
                {
                    if (definition.Output != output || !Matches(definition.BodyDefinitionId, resolved.BodyDefinitionId)) continue;
                    var factors = new float[definition.FrameWeights.Length];
                    StableMorphSampler.SampleCoefficients(100f, definition.FrameWeights, factors);
                    foreach (var term in definition.Terms)
                    {
                        var channel = held.FindChannel(term.Channel);
                        if (!Matches(channel.BodyDefinitionId, resolved.BodyDefinitionId)) continue;
                        Add(closed, channel.Frames[term.ChannelFrame], factors[term.OutputFrame] * term.Coefficient(resolved));
                    }
                }
                var support = held.FindChannel(CharacterLidGeometry.BlinkSourcePrefix + (side == 0 ? CharacterLidGeometry.LeftSide : CharacterLidGeometry.RightSide));
                var delta = new Vector3[neutral.Length];
                if (support != null) CharacterLidGeometry.Read(support, delta, new Vector3[neutral.Length], new Vector3[neutral.Length]);
                corrections[side] = CharacterLidGeometry.ClosedTargetCorrection(neutral, closed, triangles, delta);
            }
            if (source.PartGuid == target.PartGuid) return corrections;
            var targetVertices = targetGeometry.SourceMesh.vertices;
            var sourceVertices = new Vector3[neutral.Length];
            var sourceNormals = geometry.SourceMesh.normals;
            var normalMatrix = source.SourceToRig.inverse.transpose;
            for (int vertex = 0; vertex < neutral.Length; vertex++)
            {
                sourceVertices[vertex] = source.SourceToRig.MultiplyPoint3x4(neutral[vertex]);
                sourceNormals[vertex] = normalMatrix.MultiplyVector(sourceNormals[vertex]).normalized;
            }
            for (int vertex = 0; vertex < targetVertices.Length; vertex++) targetVertices[vertex] = target.SourceToRig.MultiplyPoint3x4(targetVertices[vertex]);
            var bindings = SurfaceTransfer.Bind(sourceVertices, triangles, sourceNormals, targetVertices, outward: true);
            var toTarget = target.SourceToRig.inverse * source.SourceToRig;
            for (int side = 0; side < 2; side++)
            {
                var transferred = new Vector3[bindings.Length];
                for (int vertex = 0; vertex < transferred.Length; vertex++) transferred[vertex] = toTarget.MultiplyVector(bindings[vertex].Blend(corrections[side]));
                corrections[side] = transferred;
            }
            return corrections;
        }

        private static bool Matches(string body, string expected) => string.IsNullOrEmpty(body) || string.Equals(body, expected, StringComparison.Ordinal);

        private static void Add(Vector3[] positions, SparseMorphFrame frame, float coefficient)
        {
            if (coefficient == 0f) return;
            for (int sample = 0; sample < frame.Count; sample++) positions[frame.Vertices[sample]] += frame.DeltaPositions[sample] * coefficient;
        }
    }
}
