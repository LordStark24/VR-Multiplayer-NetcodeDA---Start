using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;

namespace QFS
{
    internal static class StableMorphSampler
    {
        public static void SampleCoefficients(float weight, float[] frameWeights, float[] coefficients)
        {
            int frameCount = frameWeights.Length;
            for (int f = 0; f < frameCount; f++)
                coefficients[f] = 0f;
            if (frameCount == 0)
                return;

            if (frameCount == 1)
            {
                coefficients[0] = frameWeights[0] == 0f ? 0f : weight / frameWeights[0];
                return;
            }

            // A zero-weight first frame is a real frame with real deltas, not the rest
            // pose: Unity lerps interior weights between it and the next frame
            // (measured: frames{0,100}, weight 25 -> 0.75*frame0 + 0.25*frame1),
            // exactly 0 disables the shape, and negative weights leave Unity's
            // finite domain (rejected upstream before sampling).
            if (frameWeights[0] == 0f)
            {
                if (weight <= 0f)
                    return;
            }
            else if (weight <= frameWeights[0])
            {
                coefficients[0] = weight / frameWeights[0];
                return;
            }

            float lastWeight = frameWeights[frameCount - 1];
            if (weight >= lastWeight)
            {
                float previous = frameWeights[frameCount - 2];
                coefficients[frameCount - 1] = lastWeight == previous ? 0f : (weight - previous) / (lastWeight - previous);
                return;
            }

            for (int f = 0; f < frameCount - 1; f++)
            {
                float w0 = frameWeights[f];
                float w1 = frameWeights[f + 1];
                if (weight >= w0 && weight <= w1)
                {
                    float t = w1 == w0 ? 0f : (weight - w0) / (w1 - w0);
                    coefficients[f] = 1f - t;
                    coefficients[f + 1] = t;
                    return;
                }
            }
        }

        public static bool RejectNonfinite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value);
        }
    }

    internal struct WeightedMorphDelta
    {
        public int Vertex;
        public float3 Position;
        public float3 Normal;
        public float3 Tangent;
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct RestoreGeometryBasisJob : IJob
    {
        [ReadOnly] public NativeArray<float3> SourcePositions, SourceNormals;
        [ReadOnly] public NativeArray<float4> SourceTangents;
        public NativeArray<float3> Positions, Normals, Extents;
        public NativeArray<float4> Tangents;
        public bool KeepExtents;
        public void Execute()
        {
            for (int i = 0; i < Positions.Length; i++)
            {
                Positions[i] = SourcePositions[i]; Normals[i] = SourceNormals[i]; Tangents[i] = SourceTangents[i];
                if (!KeepExtents) Extents[i] = float3.zero;
            }
        }
    }

    internal struct MorphFrameSample
    {
        public int Start;
        public int Count;
        public float Coefficient;
    }

    // All live frames of one part at once, written sparsely: frame f owns entries [Offsets[f], Offsets[f] + its
    // upper bound) and NonzeroCounts[f] of them are used. Copies are visited in ascending source order.
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct PrepareLiveFramesJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<WeightedMorphDelta> Samples;
        [ReadOnly] public NativeArray<int> CopySources;
        [ReadOnly] public NativeArray<MorphFrameSample> Frames;
        [ReadOnly] public NativeArray<int> Offsets;
        public float4x4 Matrix;
        public float4x4 NormalMatrix;
        [NativeDisableParallelForRestriction] public NativeArray<int> Copies;
        [NativeDisableParallelForRestriction] public NativeArray<Vector3> Positions;
        [NativeDisableParallelForRestriction] public NativeArray<Vector3> Normals;
        [NativeDisableParallelForRestriction] public NativeArray<Vector3> Tangents;
        public NativeArray<int> NonzeroCounts;

        public void Execute(int frame)
        {
            int start = Frames[frame].Start, end = start + Frames[frame].Count, sample = start, output = Offsets[frame];
            for (int copy = 0; copy < CopySources.Length; copy++)
            {
                int source = CopySources[copy];
                while (sample < end && Samples[sample].Vertex < source) sample++;
                if (sample == end || Samples[sample].Vertex != source) continue;
                var delta = Samples[sample];
                Copies[output] = copy;
                Positions[output] = math.mul(Matrix, new float4(delta.Position, 0)).xyz;
                Normals[output] = math.mul(NormalMatrix, new float4(delta.Normal, 0)).xyz;
                Tangents[output] = math.mul(Matrix, new float4(delta.Tangent, 0)).xyz;
                output++;
            }
            NonzeroCounts[frame] = output - Offsets[frame];
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct BuildVertexLayoutJob : IJob
    {
        [ReadOnly] public NativeArray<int> SourceIndices;
        [ReadOnly] public NativeArray<int> Starts;
        [ReadOnly] public NativeArray<int> Lengths;
        [ReadOnly] public NativeArray<int> Records;
        [ReadOnly] public NativeArray<byte> SourceInfluences;
        public NativeArray<int> Remap;
        public NativeArray<int> CopySources;
        public NativeArray<int> CopyRecords;
        public NativeArray<int> CopyWeightStarts;
        public int VertexCount;
        public int OutputOffset;
        public int WeightOffset;
        public bool Standalone;
        public bool DropWeights;

        public void Execute()
        {
            for (int index = 0; index < Remap.Length; index++) Remap[index] = -1;
            int stride = Records.Length;
            for (int record = 0; record < stride; record++)
                for (int index = 0; index < Lengths[record]; index++) Remap[SourceIndices[Starts[record] + index] * stride + record] = 0;
            if (Standalone) for (int vertex = 0; vertex < VertexCount; vertex++) Remap[vertex] = 0;
            int copy = 0;
            int weight = WeightOffset;
            for (int vertex = 0; vertex < VertexCount; vertex++)
                for (int record = 0; record < stride; record++)
                {
                    int identity = vertex * stride + record;
                    if (Remap[identity] < 0) continue;
                    Remap[identity] = OutputOffset + copy;
                    CopySources[copy] = vertex;
                    CopyRecords[copy] = Records[record];
                    CopyWeightStarts[copy++] = weight;
                    if (!DropWeights) weight += SourceInfluences[vertex];
                }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct WriteGeometryIndicesJob : IJob
    {
        [ReadOnly] public NativeArray<int> Source;
        [ReadOnly] public NativeArray<int> Remap;
        public NativeArray<int> WideIndices;
        public NativeArray<ushort> NarrowIndices;
        public int SourceStart;
        public int Count;
        public int TargetStart;
        public int Record;
        public int Stride;
        public int PrimitiveSize;
        public bool Flip;
        public bool Wide;

        public void Execute()
        {
            for (int index = 0; index < Count; index++)
            {
                int read = index;
                if (Flip && PrimitiveSize == 3 && index % 3 != 0) read = index % 3 == 1 ? index + 1 : index - 1;
                if (Flip && PrimitiveSize == 4 && index % 4 == 1) read = index + 2;
                if (Flip && PrimitiveSize == 4 && index % 4 == 3) read = index - 2;
                int value = Remap[Source[SourceStart + read] * Stride + Record];
                if (Wide) WideIndices[TargetStart + index] = value;
                else NarrowIndices[TargetStart + index] = (ushort)value;
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct ComposeCaptureFramesJob : IJob
    {
        [ReadOnly] public NativeArray<WeightedMorphDelta> Samples;
        [ReadOnly] public NativeArray<int> CopySources;
        [ReadOnly] public NativeArray<MorphFrameSample> Terms;
        [ReadOnly] public NativeArray<int> TermStarts;
        [ReadOnly] public NativeArray<int> TermCounts;
        [ReadOnly] public NativeArray<int> Offsets;
        public float4x4 Matrix;
        public float4x4 NormalMatrix;
        public NativeArray<float3> DensePositions;
        public NativeArray<float3> DenseNormals;
        public NativeArray<float3> DenseTangents;
        public NativeArray<int> Copies;
        public NativeArray<Vector3> Positions;
        public NativeArray<Vector3> Normals;
        public NativeArray<Vector3> Tangents;
        public NativeArray<int> NonzeroCounts;

        public void Execute()
        {
            for (int descriptor = 0; descriptor < TermStarts.Length; descriptor++) Compose(descriptor);
        }

        private void Compose(int descriptor)
        {
            int start = TermStarts[descriptor], end = start + TermCounts[descriptor];
            for (int term = start; term < end; term++)
            {
                var sample = Terms[term];
                for (int entry = sample.Start; entry < sample.Start + sample.Count; entry++)
                {
                    var delta = Samples[entry];
                    DensePositions[delta.Vertex] += delta.Position * sample.Coefficient;
                    DenseNormals[delta.Vertex] += delta.Normal * sample.Coefficient;
                    DenseTangents[delta.Vertex] += delta.Tangent * sample.Coefficient;
                }
            }
            int output = Offsets[descriptor];
            int written = 0;
            for (int copy = 0; copy < CopySources.Length; copy++)
            {
                int source = CopySources[copy];
                var position = DensePositions[source];
                var normal = DenseNormals[source];
                var tangent = DenseTangents[source];
                bool zeroPosition = position.x == 0f && position.y == 0f && position.z == 0f;
                bool zeroNormal = normal.x == 0f && normal.y == 0f && normal.z == 0f;
                bool zeroTangent = tangent.x == 0f && tangent.y == 0f && tangent.z == 0f;
                if (zeroPosition && zeroNormal && zeroTangent) continue;
                Copies[output] = copy;
                Positions[output] = math.mul(Matrix, new float4(position, 0f)).xyz;
                Normals[output] = math.mul(NormalMatrix, new float4(normal, 0f)).xyz;
                Tangents[output] = math.mul(Matrix, new float4(tangent, 0f)).xyz;
                output++;
                written++;
            }
            for (int term = start; term < end; term++)
            {
                var sample = Terms[term];
                for (int entry = sample.Start; entry < sample.Start + sample.Count; entry++)
                {
                    int vertex = Samples[entry].Vertex;
                    DensePositions[vertex] = default;
                    DenseNormals[vertex] = default;
                    DenseTangents[vertex] = default;
                }
            }
            NonzeroCounts[descriptor] = written;
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct BakeStableMorphsJob : IJob
    {
        [ReadOnly] public NativeArray<WeightedMorphDelta> Deltas;
        [ReadOnly] public NativeArray<MorphFrameSample> Frames;
        public NativeArray<float3> Positions;
        public NativeArray<float3> Normals;
        public NativeArray<float4> Tangents;

        public void Execute()
        {
            foreach (var frame in Frames)
                for (int sample = frame.Start; sample < frame.Start + frame.Count; sample++)
            {
                var delta = Deltas[sample];
                Positions[delta.Vertex] += delta.Position * frame.Coefficient;
                Normals[delta.Vertex] += delta.Normal * frame.Coefficient;
                float4 tangent = Tangents[delta.Vertex];
                Tangents[delta.Vertex] = new float4(tangent.xyz + delta.Tangent * frame.Coefficient, tangent.w);
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct AccumulateLiveExtentsJob : IJob
    {
        [ReadOnly] public NativeArray<WeightedMorphDelta> Deltas;
        [ReadOnly] public NativeArray<MorphFrameSample> Frames;
        public float4x4 Matrix;
        public NativeArray<float3> Extents;

        public void Execute()
        {
            foreach (var frame in Frames)
                for (int sample = frame.Start; sample < frame.Start + frame.Count; sample++)
                {
                    var delta = Deltas[sample];
                    Extents[delta.Vertex] += math.abs(math.mul(Matrix, new float4(delta.Position, 0f)).xyz) * frame.Coefficient;
                }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct CopyVerticesJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float3> SourcePositions;
        [ReadOnly] public NativeArray<float3> SourceNormals;
        [ReadOnly] public NativeArray<float4> SourceTangents;
        [ReadOnly] public NativeArray<float4> SourceUvs;
        [ReadOnly] public NativeArray<float4> SourceColors;
        [ReadOnly] public NativeArray<float3> BodySkinPositions;
        [ReadOnly] public NativeArray<float4> BodySkinSurface;
        public int BodySkinUvCode;
        [ReadOnly] public NativeArray<float3> SourceExtents;
        [ReadOnly] public NativeArray<int> SourceWeightStarts;
        [ReadOnly] public NativeArray<byte> SourceBonesPerVertex;
        [ReadOnly] public NativeArray<BoneWeight1> SourceWeights;
        [ReadOnly] public NativeArray<int> CopySourceVertex;
        [ReadOnly] public NativeArray<int> CopyWeightStart;
        [ReadOnly] public NativeArray<int> RecordIds;
        [ReadOnly] public NativeArray<int> BoneIndexMap;
        [ReadOnly] public int RecordUvChannel;
        public bool DropWeights;
        [ReadOnly] public float4x4 PositionMatrix;
        [ReadOnly] public float4x4 NormalMatrix;
        public bool FlipHandedness;
        public int OutputOffset;
        public int UvStride;
        public bool HasColors;
        [ReadOnly] public NativeArray<int> UvDimensions;

        [NativeDisableParallelForRestriction] public NativeArray<float3> Positions;
        [NativeDisableParallelForRestriction] public NativeArray<float3> Extents;
        [NativeDisableParallelForRestriction] public NativeArray<float3> Normals;
        [NativeDisableParallelForRestriction] public NativeArray<float4> Tangents;
        [NativeDisableParallelForRestriction] public NativeArray<float> Uvs;
        [NativeDisableParallelForRestriction] public NativeArray<byte> BonesPerVertex;
        [NativeDisableParallelForRestriction] public NativeArray<BoneWeight1> Weights;

        public void Execute(int copy)
        {
            int source = CopySourceVertex[copy];
            int target = OutputOffset + copy;
            Positions[target] = math.transform(PositionMatrix, SourcePositions[source]);
            Extents[target] = SourceExtents[source];
            Normals[target] = math.mul(NormalMatrix, new float4(SourceNormals[source], 0f)).xyz;
            float4 tangent = SourceTangents[source];
            Tangents[target] = new float4(math.mul(PositionMatrix, new float4(tangent.xyz, 0f)).xyz, FlipHandedness ? -tangent.w : tangent.w);
            int uvWrite = target * UvStride;
            if (HasColors)
            {
                float4 color = SourceColors.Length > 0 ? SourceColors[source] : new float4(1f);
                for (int component = 0; component < 4; component++) Uvs[uvWrite++] = color[component];
            }
            for (int channel = 0; channel < 8; channel++)
            {
                float4 uv = SourceUvs[source * 8 + channel];
                if (BodySkinUvCode != 0 && channel == (BodySkinUvCode == 3 ? 2 : 1)) uv = new float4(0f, BodySkinPositions[source]);
                if (BodySkinUvCode != 0 && channel == (BodySkinUvCode == 1 ? 2 : 3)) uv = BodySkinSurface[source];
                if (channel == RecordUvChannel) uv.x = RecordIds[copy];
                for (int component = 0; component < UvDimensions[channel]; component++) Uvs[uvWrite++] = uv[component];
            }

            int weightStart = SourceWeightStarts[source];
            int weightCount = DropWeights ? 0 : SourceBonesPerVertex[source];
            BonesPerVertex[target] = (byte)weightCount;
            int outputStart = CopyWeightStart[copy];
            for (int w = 0; w < weightCount; w++)
            {
                BoneWeight1 weight = SourceWeights[weightStart + w];
                weight.boneIndex = BoneIndexMap[weight.boneIndex];
                Weights[outputStart + w] = weight;
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct RestyleVerticesJob : IJob
    {
        [ReadOnly] public NativeArray<float3> SourcePositions, SourceNormals, SourceExtents;
        [ReadOnly] public NativeArray<float4> SourceTangents;
        [ReadOnly] public NativeArray<int> CopySourceVertex, CopyWeightStart, SourceWeightStarts, BoneIndexMap;
        [ReadOnly] public NativeArray<byte> SourceBonesPerVertex;
        [ReadOnly] public NativeArray<BoneWeight1> SourceWeights;
        public float4x4 PositionMatrix, NormalMatrix;
        public int OutputOffset;
        public bool FlipHandedness, RestoreWeights, DropWeights;
        public NativeArray<float3> Positions, Normals, Extents;
        public NativeArray<float4> Tangents;
        public NativeArray<BoneWeight1> Weights;
        public NativeArray<byte> Changes;
        public NativeArray<GeometryVertex> Vertices;

        public void Execute()
        {
            for (int copy = 0; copy < CopySourceVertex.Length; copy++)
            {
                int source = CopySourceVertex[copy], target = OutputOffset + copy;
                float3 position = math.transform(PositionMatrix, SourcePositions[source]);
                float3 normal = math.mul(NormalMatrix, new float4(SourceNormals[source], 0f)).xyz;
                float4 from = SourceTangents[source];
                float4 tangent = new float4(math.mul(PositionMatrix, new float4(from.xyz, 0f)).xyz, FlipHandedness ? -from.w : from.w);
                Changes[target] = (byte)((math.any(math.asint(position) != math.asint(Positions[target])) ? 1 : 0)
                    | (math.any(math.asint(normal) != math.asint(Normals[target])) || math.any(math.asint(tangent) != math.asint(Tangents[target])) ? 2 : 0));
                Positions[target] = position;
                Normals[target] = normal;
                Tangents[target] = tangent;
                Vertices[target] = new GeometryVertex { Position = position, Normal = normal, Tangent = tangent };
                Extents[target] = SourceExtents[source];
                if (!RestoreWeights || DropWeights) continue;
                int start = SourceWeightStarts[source], count = SourceBonesPerVertex[source], output = CopyWeightStart[copy];
                for (int w = 0; w < count; w++)
                {
                    BoneWeight1 weight = SourceWeights[start + w];
                    weight.boneIndex = BoneIndexMap[weight.boneIndex];
                    Weights[output + w] = weight;
                }
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct GeometryChangesJob : IJob
    {
        [ReadOnly] public NativeArray<byte> VertexChanges;
        [ReadOnly] public NativeArray<int2> Ranges;
        [ReadOnly] public NativeArray<BoneWeight1> Weights, PreviousWeights;
        public bool WeightsTouched;
        public NativeArray<byte> Changes;

        public void Execute()
        {
            byte changes = 0;
            foreach (var range in Ranges)
            {
                for (int i = range.x; i < range.x + range.y && changes != 3; i++) changes |= VertexChanges[i];
                if (changes == 3) break;
            }
            if (WeightsTouched)
                for (int i = 0; i < Weights.Length; i++)
                    if (Weights[i].boneIndex != PreviousWeights[i].boneIndex || Weights[i].weight != PreviousWeights[i].weight)
                    {
                        changes |= 4;
                        break;
                    }
            Changes[0] = changes;
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct EnvelopeAccumulateJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Extents;
        [ReadOnly] public NativeArray<byte> BonesPerVertex;
        [ReadOnly] public NativeArray<BoneWeight1> Weights;
        [ReadOnly] public NativeArray<float4x4> OutputBindposes;

        public NativeArray<float3> EnvelopeMin;
        public NativeArray<float3> EnvelopeMax;

        public void Execute()
        {
            int weightCursor = 0;
            for (int v = 0; v < Positions.Length; v++)
            {
                int count = BonesPerVertex[v];
                for (int w = 0; w < count; w++)
                {
                    BoneWeight1 weight = Weights[weightCursor + w];
                    if (weight.weight <= 0f)
                        continue;
                    float4x4 bindpose = OutputBindposes[weight.boneIndex];
                    float3 boneLocal = math.transform(bindpose, Positions[v]);
                    float3 radius = math.abs(bindpose.c0.xyz) * Extents[v].x
                        + math.abs(bindpose.c1.xyz) * Extents[v].y
                        + math.abs(bindpose.c2.xyz) * Extents[v].z;
                    EnvelopeMin[weight.boneIndex] = math.min(EnvelopeMin[weight.boneIndex], boneLocal - radius);
                    EnvelopeMax[weight.boneIndex] = math.max(EnvelopeMax[weight.boneIndex], boneLocal + radius);
                }
                weightCursor += count;
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct PositionBoxJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Positions;
        public NativeArray<float3> Box;

        public void Execute()
        {
            float3 least = new float3(float.MaxValue), most = new float3(float.MinValue);
            for (int v = 0; v < Positions.Length; v++) { least = math.min(least, Positions[v]); most = math.max(most, Positions[v]); }
            Box[0] = least; Box[1] = most;
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct EnvelopeRangesJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Extents;
        [ReadOnly] public NativeArray<byte> BonesPerVertex;
        [ReadOnly] public NativeArray<BoneWeight1> Weights;
        [ReadOnly] public NativeArray<float4x4> OutputBindposes;
        [ReadOnly] public NativeArray<int2> Ranges;
        [ReadOnly] public NativeArray<float3> SeedMin, SeedMax, SeedBox;

        public NativeArray<float3> EnvelopeMin;
        public NativeArray<float3> EnvelopeMax;
        public NativeArray<float3> Box;

        public void Execute()
        {
            bool seeded = SeedMin.Length == EnvelopeMin.Length;
            for (int b = 0; b < EnvelopeMin.Length; b++)
            {
                EnvelopeMin[b] = seeded ? SeedMin[b] : new float3(float.MaxValue);
                EnvelopeMax[b] = seeded ? SeedMax[b] : new float3(float.MinValue);
            }
            bool boxed = Box.Length == 2;
            if (boxed)
            {
                Box[0] = SeedBox.Length == 2 ? SeedBox[0] : new float3(float.MaxValue);
                Box[1] = SeedBox.Length == 2 ? SeedBox[1] : new float3(float.MinValue);
            }
            int vertex = 0, weightCursor = 0;
            for (int r = 0; r < Ranges.Length; r++)
            {
                for (; vertex < Ranges[r].x; vertex++) weightCursor += BonesPerVertex[vertex];
                for (int end = Ranges[r].x + Ranges[r].y; vertex < end; vertex++)
                {
                    if (boxed) { Box[0] = math.min(Box[0], Positions[vertex]); Box[1] = math.max(Box[1], Positions[vertex]); }
                    int count = BonesPerVertex[vertex];
                    for (int w = 0; w < count; w++)
                    {
                        BoneWeight1 weight = Weights[weightCursor + w];
                        if (weight.weight <= 0f)
                            continue;
                        float4x4 bindpose = OutputBindposes[weight.boneIndex];
                        float3 boneLocal = math.transform(bindpose, Positions[vertex]);
                        float3 radius = math.abs(bindpose.c0.xyz) * Extents[vertex].x
                            + math.abs(bindpose.c1.xyz) * Extents[vertex].y
                            + math.abs(bindpose.c2.xyz) * Extents[vertex].z;
                        EnvelopeMin[weight.boneIndex] = math.min(EnvelopeMin[weight.boneIndex], boneLocal - radius);
                        EnvelopeMax[weight.boneIndex] = math.max(EnvelopeMax[weight.boneIndex], boneLocal + radius);
                    }
                    weightCursor += count;
                }
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct BoneMatrixReadJob : IJobParallelForTransform
    {
        public NativeArray<float4x4> BoneMatrices;

        public void Execute(int index, TransformAccess transform)
        {
            BoneMatrices[index] = transform.localToWorldMatrix;
        }
    }

    internal struct BoundsGroupPacket
    {
        public int Start;
        public int Count;
        public float4x4 RootWorldToLocal;
        public int RootBoneIndex;
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal struct UnionBoundsGroupsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<BoundsGroupPacket> Groups;
        [ReadOnly] public NativeArray<float4x4> BoneMatrices;
        [ReadOnly] public NativeArray<float3> EnvelopeMin;
        [ReadOnly] public NativeArray<float3> EnvelopeMax;
        [ReadOnly] public NativeArray<int> EnvelopeBoneMap;
        public NativeArray<float3> UnionMin;
        public NativeArray<float3> UnionMax;

        public void Execute(int group)
        {
            var packet = Groups[group];
            float4x4 rootWorldToLocal = packet.RootBoneIndex >= 0 ? math.inverse(BoneMatrices[packet.RootBoneIndex]) : packet.RootWorldToLocal;
            float3 minimum = new float3(float.MaxValue), maximum = new float3(float.MinValue);
            for (int envelope = packet.Start; envelope < packet.Start + packet.Count; envelope++)
            {
                float4x4 matrix = math.mul(rootWorldToLocal, BoneMatrices[EnvelopeBoneMap[envelope]]);
                for (int corner = 0; corner < 8; corner++)
                {
                    float3 local = new float3((corner & 1) == 0 ? EnvelopeMin[envelope].x : EnvelopeMax[envelope].x,
                        (corner & 2) == 0 ? EnvelopeMin[envelope].y : EnvelopeMax[envelope].y,
                        (corner & 4) == 0 ? EnvelopeMin[envelope].z : EnvelopeMax[envelope].z);
                    float3 point = math.transform(matrix, local);
                    minimum = math.min(minimum, point);
                    maximum = math.max(maximum, point);
                }
            }
            UnionMin[group] = minimum;
            UnionMax[group] = maximum;
        }
    }
}
