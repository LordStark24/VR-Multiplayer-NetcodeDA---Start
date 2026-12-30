using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;

namespace QFS
{
    internal sealed class CharacterBounds : IDisposable
    {
        private sealed class GroupEntry
        {
            public SkinnedMeshRenderer Renderer;
            public NativeArray<float3> EnvelopeMin;
            public NativeArray<float3> EnvelopeMax;
            public NativeArray<int> EnvelopeBoneMap;
            public int[] RigIndices;
            public GeometryArtifact Artifact;
            public float EnvelopeScale = 1f;
            public float[] Coefficients;
            public Bounds PublishedBounds;
            public bool HasPublishedBounds;
            public int Level;
        }

        internal int ActiveLevels
        {
            get => _activeLevels;
            set
            {
                if (_activeLevels == value) return;
                _activeLevels = value;
                _packetsDirty = true;
            }
        }
        private int _activeLevels = ~0;
        internal float SkinDisplacementRadius { get; set; }

        private readonly List<GroupEntry> _groups = new List<GroupEntry>();
        private readonly List<Transform> _bones = new List<Transform>();
        private TransformAccessArray _boneAccess;
        private NativeArray<float4x4> _boneMatrices;
        private NativeArray<BoundsGroupPacket> _groupPackets;
        private NativeArray<float3> _allEnvelopeMin;
        private NativeArray<float3> _allEnvelopeMax;
        private NativeArray<int> _allEnvelopeBones;
        private NativeArray<BoundsGroupPacket> _activePackets;
        private NativeArray<float3> _activeMin;
        private NativeArray<float3> _activeMax;
        private int[] _activeOrder = Array.Empty<int>();
        private bool _packetsDirty = true;
        private bool _arraysCreated;
        private bool _boneAccessCreated;
        private bool _layoutDirty;
        private JobHandle _frameFence;
        private Transform[] _rigBoneTransforms = Array.Empty<Transform>();

        public int GroupCount => _groups.Count;
        internal float EnvelopeScaleFor(SkinnedMeshRenderer renderer)
        {
            foreach (var group in _groups) if (group.Renderer == renderer) return group.EnvelopeScale;
            return 1f;
        }

        public void ReplaceRenderer(SkinnedMeshRenderer source, SkinnedMeshRenderer target)
        {
            _frameFence.Complete();
            foreach (var group in _groups) if (group.Renderer == source)
            {
                group.Renderer = target;
                group.HasPublishedBounds = false;
            }
            _layoutDirty = true;
        }

        public void Register(SkinnedMeshRenderer renderer, GeometryArtifact artifact, CharacterRigBinding rig, int level = 0)
        {
            Register(renderer, artifact, rig != null ? rig.Bones : new Transform[0], level);
        }

        public void Clear()
        {
            Dispose();
        }

        public void Register(SkinnedMeshRenderer renderer, GeometryArtifact artifact, Transform[] rigBoneTransforms, int level = 0)
        {
            Unregister(renderer);
            _rigBoneTransforms = rigBoneTransforms;
            var entry = new GroupEntry { Renderer = renderer, Artifact = artifact, Level = level };
            int envelopeCount = artifact.Envelopes.Count;
            if (envelopeCount == 0) return;
            int frameCount = 0;
            foreach (var channel in artifact.LiveChannels) frameCount = Math.Max(frameCount, channel.FrameWeights.Length);
            entry.Coefficients = new float[frameCount];
            if (envelopeCount > 0)
            {
                entry.EnvelopeMin = new NativeArray<float3>(envelopeCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                entry.EnvelopeMax = new NativeArray<float3>(envelopeCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                entry.EnvelopeBoneMap = new NativeArray<int>(envelopeCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                entry.RigIndices = new int[envelopeCount];
                for (int e = 0; e < envelopeCount; e++)
                {
                    BoneEnvelope envelope = artifact.Envelopes[e];
                    Vector3 min = envelope.BoneLocalBounds.min;
                    Vector3 max = envelope.BoneLocalBounds.max;
                    entry.EnvelopeMin[e] = min;
                    entry.EnvelopeMax[e] = max;
                    entry.RigIndices[e] = envelope.RigBoneIndex;
                }
            }
            _groups.Add(entry);
            _layoutDirty = true;
        }

        internal void RefreshArtifact(SkinnedMeshRenderer renderer, GeometryArtifact artifact, CharacterRigBinding rig, int level)
        {
            _frameFence.Complete();
            int index = _groups.FindIndex(value => value.Renderer == renderer);
            var entry = index >= 0 ? _groups[index] : null;
            if (entry == null || entry.Artifact.Envelopes.Count != artifact.Envelopes.Count || entry.RigIndices.Length != artifact.Envelopes.Count)
            {
                Register(renderer, artifact, rig, level); return;
            }
            entry.Artifact = artifact; entry.EnvelopeScale = 1f; entry.HasPublishedBounds = false;
            bool sameBones = true;
            for (int i = 0; i < artifact.Envelopes.Count; i++)
            {
                entry.EnvelopeMin[i] = artifact.Envelopes[i].BoneLocalBounds.min;
                entry.EnvelopeMax[i] = artifact.Envelopes[i].BoneLocalBounds.max;
                sameBones &= entry.RigIndices[i] == artifact.Envelopes[i].RigBoneIndex;
                entry.RigIndices[i] = artifact.Envelopes[i].RigBoneIndex;
            }
            if (!sameBones || _layoutDirty || !_arraysCreated) { _layoutDirty = true; return; }
            int start = _groupPackets[index].Start;
            for (int i = 0; i < artifact.Envelopes.Count; i++)
            {
                _allEnvelopeMin[start + i] = entry.EnvelopeMin[i];
                _allEnvelopeMax[start + i] = entry.EnvelopeMax[i];
            }
        }

        public void Unregister(SkinnedMeshRenderer renderer)
        {
            _frameFence.Complete();
            for (int i = _groups.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_groups[i].Renderer, renderer))
                {
                    DisposeEntry(_groups[i]);
                    _groups.RemoveAt(i);
                    _layoutDirty = true;
                }
            }
        }

        public void UpdateBounds(Transform actorRoot)
        {
            ScheduleBounds(actorRoot).Complete();
            PublishBounds();
        }

        public void IncludeLiveWeight(int morphIndex, float weight)
        {
            _frameFence.Complete();
            PrepareLayout();
            for (int groupIndex = 0; groupIndex < _groups.Count; groupIndex++)
                IncludeGroupWeight(groupIndex, morphIndex, weight);
        }

        internal void IncludeLiveWeights(SkinnedMeshRenderer renderer, IReadOnlyDictionary<int, float> weights)
        {
            _frameFence.Complete();
            PrepareLayout();
            int groupIndex = _groups.FindIndex(value => value.Renderer == renderer);
            if (groupIndex < 0) return;
            var group = _groups[groupIndex];
            float scale = group.EnvelopeScale;
            foreach (var channel in group.Artifact.LiveChannels)
                if (weights.TryGetValue(channel.MorphIndex, out float weight)) scale = Mathf.Max(scale,channel.EnvelopeScaleAt(weight,group.Coefficients));
            IncludeScale(groupIndex,scale);
        }

        private void IncludeGroupWeight(int groupIndex, int morphIndex, float weight)
        {
            var group = _groups[groupIndex];
            float scale = group.EnvelopeScale;
            foreach (var channel in group.Artifact.LiveChannels)
                if (channel.MorphIndex == morphIndex) scale = Mathf.Max(scale, channel.EnvelopeScaleAt(weight, group.Coefficients));
            IncludeScale(groupIndex,scale);
        }

        private void IncludeScale(int groupIndex,float scale)
        {
            var group = _groups[groupIndex];
            if (!float.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale), "Live weight exceeds finite deformation bounds");
            if (scale <= group.EnvelopeScale) return;
            for (int envelope = 0; envelope < group.Artifact.Envelopes.Count; envelope++)
            {
                var original = group.Artifact.Envelopes[envelope].BoneLocalBounds;
                Vector3 extent = original.extents * scale;
                if (!float.IsFinite(extent.x) || !float.IsFinite(extent.y) || !float.IsFinite(extent.z))
                    throw new ArgumentOutOfRangeException(nameof(scale), "Live weight exceeds finite deformation bounds");
                group.EnvelopeMin[envelope] = original.center - extent;
                group.EnvelopeMax[envelope] = original.center + extent;
                int target = _groupPackets[groupIndex].Start + envelope;
                _allEnvelopeMin[target] = group.EnvelopeMin[envelope];
                _allEnvelopeMax[target] = group.EnvelopeMax[envelope];
            }
            group.EnvelopeScale = scale;
        }

        // Groups of hidden levels are empty packets; batching keeps them from multiplying job items per level.
        private const int UnionBatch = 4;

        public JobHandle ScheduleBounds(Transform actorRoot)
        {
            PrepareLayout();
            if (!_boneAccessCreated || _activeOrder.Length == 0 || actorRoot == null)
                return default(JobHandle);

            for (int groupIndex = 0; groupIndex < _groups.Count; groupIndex++)
            {
                var group = _groups[groupIndex];
                if (!group.Artifact.ProtectedByAnimation && !group.Artifact.HasCaptureChannels) continue;
                foreach (var channel in group.Artifact.LiveChannels)
                {
                    float weight = group.Renderer.GetBlendShapeWeight(channel.MeshChannelIndex);
                    if (weight >= channel.EnvelopeMinWeight && weight <= channel.EnvelopeMaxWeight) continue;
                    IncludeGroupWeight(groupIndex, channel.MorphIndex, weight);
                }
            }

            var readJob = new BoneMatrixReadJob { BoneMatrices = _boneMatrices };
            JobHandle readHandle;
            readHandle = readJob.Schedule(_boneAccess);

            for (int index = 0; index < _activeOrder.Length; index++)
            {
                var group = _groups[_activeOrder[index]];
                var packet = _activePackets[index];
                if (packet.RootBoneIndex >= 0) continue;
                packet.RootWorldToLocal = group.Renderer.rootBone != null ? group.Renderer.rootBone.worldToLocalMatrix : group.Renderer.transform.worldToLocalMatrix;
                _activePackets[index] = packet;
            }
            JobHandle union;
            union = new UnionBoundsGroupsJob { BoneMatrices = _boneMatrices, Groups = _activePackets,
                EnvelopeMin = _allEnvelopeMin, EnvelopeMax = _allEnvelopeMax, EnvelopeBoneMap = _allEnvelopeBones,
                UnionMin = _activeMin, UnionMax = _activeMax }.Schedule(_activeOrder.Length, UnionBatch, readHandle);
            _frameFence = union;
            return _frameFence;
        }

        public void PublishBounds()
        {
            _frameFence.Complete();
            for (int index = 0; index < _activeOrder.Length; index++)
            {
                var entry = _groups[_activeOrder[index]];
                float3 min = _activeMin[index];
                float3 max = _activeMax[index];
                if (math.any(min > max))
                    continue;
                var updated = new Bounds((min + max) * 0.5f, max - min);
                if (SkinDisplacementRadius > 0f)
                {
                    var transform = entry.Renderer.rootBone != null ? entry.Renderer.rootBone : entry.Renderer.transform;
                    var matrix = transform.worldToLocalMatrix;
                    updated.extents += SkinDisplacementRadius * new Vector3(new Vector3(matrix.m00, matrix.m01, matrix.m02).magnitude,
                        new Vector3(matrix.m10, matrix.m11, matrix.m12).magnitude, new Vector3(matrix.m20, matrix.m21, matrix.m22).magnitude);
                }
                bool externallyOwned = entry.Artifact.ProtectedByAnimation || entry.Artifact.PreservesSourceSpace;
                if (externallyOwned ? entry.Renderer.localBounds != updated : !entry.HasPublishedBounds || entry.PublishedBounds != updated)
                {
                    entry.Renderer.localBounds = updated;
                    entry.PublishedBounds = updated;
                    entry.HasPublishedBounds = true;
                }
            }
        }

        public void Dispose()
        {
            _frameFence.Complete();
            foreach (var entry in _groups)
                DisposeEntry(entry);
            _groups.Clear();
            _bones.Clear();
            _rigBoneTransforms = Array.Empty<Transform>();
            _layoutDirty = false;
            if (_arraysCreated)
            {
                if (_boneAccessCreated)
                {
                    _boneAccess.Dispose();
                    _boneAccessCreated = false;
                }
                if (_boneMatrices.IsCreated) _boneMatrices.Dispose();
                if (_groupPackets.IsCreated) _groupPackets.Dispose();
                if (_activePackets.IsCreated) _activePackets.Dispose();
                if (_activeMin.IsCreated) _activeMin.Dispose();
                if (_activeMax.IsCreated) _activeMax.Dispose();
                if (_allEnvelopeMin.IsCreated) _allEnvelopeMin.Dispose();
                if (_allEnvelopeMax.IsCreated) _allEnvelopeMax.Dispose();
                if (_allEnvelopeBones.IsCreated) _allEnvelopeBones.Dispose();
                _arraysCreated = false;
            }
        }

        private void DisposeEntry(GroupEntry entry)
        {
            if (entry.EnvelopeMin.IsCreated) entry.EnvelopeMin.Dispose();
            if (entry.EnvelopeMax.IsCreated) entry.EnvelopeMax.Dispose();
            if (entry.EnvelopeBoneMap.IsCreated) entry.EnvelopeBoneMap.Dispose();
        }

        private void PrepareLayout()
        {
            if (_layoutDirty)
            {
                _frameFence.Complete();
                RebuildBoneAccess(_rigBoneTransforms);
                _layoutDirty = false;
                _packetsDirty = true;
            }
            if (_packetsDirty) RebuildActivePackets();
        }

        // Only the visual levels' groups are unioned; hidden levels keep the bounds they last published.
        private void RebuildActivePackets()
        {
            _packetsDirty = false;
            int count = 0;
            for (int group = 0; group < _groups.Count; group++)
            {
                var entry = _groups[group];
                if (!entry.EnvelopeMin.IsCreated || entry.EnvelopeMin.Length == 0) continue;
                if (entry.Level >= 0 && (_activeLevels & (1 << entry.Level)) == 0) continue;
                count++;
            }
            if (_activeOrder.Length != count) _activeOrder = new int[count];
            if (_activePackets.IsCreated && _activePackets.Length != count)
            {
                _activePackets.Dispose();
                _activeMin.Dispose();
                _activeMax.Dispose();
            }
            if (!_activePackets.IsCreated)
            {
                _activePackets = new NativeArray<BoundsGroupPacket>(count, Allocator.Persistent);
                _activeMin = new NativeArray<float3>(count, Allocator.Persistent);
                _activeMax = new NativeArray<float3>(count, Allocator.Persistent);
            }
            int index = 0;
            for (int group = 0; group < _groups.Count && index < count; group++)
            {
                var entry = _groups[group];
                if (!entry.EnvelopeMin.IsCreated || entry.EnvelopeMin.Length == 0) continue;
                if (entry.Level >= 0 && (_activeLevels & (1 << entry.Level)) == 0) continue;
                var packet = _groupPackets[group];
                packet.Count = entry.EnvelopeMin.Length;
                packet.RootWorldToLocal = entry.Renderer.rootBone != null ? entry.Renderer.rootBone.worldToLocalMatrix : entry.Renderer.transform.worldToLocalMatrix;
                _activePackets[index] = packet;
                _activeOrder[index] = group;
                index++;
            }
        }

        private void RebuildBoneAccess(Transform[] rigBoneTransforms)
        {
            var boneSet = new SortedSet<int>();
            foreach (var group in _groups)
            {
                if (group.EnvelopeBoneMap.IsCreated)
                {
                    for (int e = 0; e < group.EnvelopeBoneMap.Length; e++)
                    {
                        boneSet.Add(group.RigIndices[e]);
                    }
                }
            }
            _bones.Clear();
            var poseIndices = new Dictionary<int, int>();
            foreach (int rigIndex in boneSet)
            {
                poseIndices.Add(rigIndex, _bones.Count);
                _bones.Add(rigBoneTransforms[rigIndex]);
            }
            foreach (var group in _groups)
                if (group.EnvelopeBoneMap.IsCreated)
                    for (int e = 0; e < group.RigIndices.Length; e++) group.EnvelopeBoneMap[e] = poseIndices[group.RigIndices[e]];
            var appendedRoots = new Dictionary<Transform, int>();
            var rootIndexByGroup = new int[_groups.Count];
            for (int group = 0; group < _groups.Count; group++)
            {
                var renderer = _groups[group].Renderer;
                Transform root = renderer != null && renderer.rootBone != null ? renderer.rootBone : renderer != null ? renderer.transform : null;
                int rootIndex = -1;
                if (root != null && !appendedRoots.TryGetValue(root, out rootIndex))
                {
                    rootIndex = _bones.IndexOf(root);
                    if (rootIndex < 0) { rootIndex = _bones.Count; _bones.Add(root); }
                    appendedRoots.Add(root, rootIndex);
                }
                rootIndexByGroup[group] = rootIndex;
            }
            if (_boneAccessCreated)
            {
                _boneAccess.Dispose();
                _boneAccessCreated = false;
            }
            if (_bones.Count > 0)
            {
                _boneAccess = new TransformAccessArray(_bones.ToArray());
                _boneAccessCreated = true;
                if (_boneMatrices.IsCreated) _boneMatrices.Dispose();
                _boneMatrices = new NativeArray<float4x4>(_bones.Count, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            _arraysCreated = true;
            if (_groupPackets.IsCreated) _groupPackets.Dispose();
            if (_allEnvelopeMin.IsCreated) _allEnvelopeMin.Dispose();
            if (_allEnvelopeMax.IsCreated) _allEnvelopeMax.Dispose();
            if (_allEnvelopeBones.IsCreated) _allEnvelopeBones.Dispose();
            int count = 0;
            foreach (var group in _groups) if (group.EnvelopeMin.IsCreated) count += group.EnvelopeMin.Length;
            _groupPackets = new NativeArray<BoundsGroupPacket>(_groups.Count, Allocator.Persistent);
            _allEnvelopeMin = new NativeArray<float3>(count, Allocator.Persistent);
            _allEnvelopeMax = new NativeArray<float3>(count, Allocator.Persistent);
            _allEnvelopeBones = new NativeArray<int>(count, Allocator.Persistent);
            int start = 0;
            for (int group = 0; group < _groups.Count; group++)
            {
                var entry = _groups[group];
                int length = entry.EnvelopeMin.IsCreated ? entry.EnvelopeMin.Length : 0;
                _groupPackets[group] = new BoundsGroupPacket { Start = start, Count = length, RootBoneIndex = rootIndexByGroup[group] };
                for (int envelope = 0; envelope < length; envelope++)
                {
                    _allEnvelopeMin[start + envelope] = entry.EnvelopeMin[envelope];
                    _allEnvelopeMax[start + envelope] = entry.EnvelopeMax[envelope];
                    _allEnvelopeBones[start + envelope] = entry.EnvelopeBoneMap[envelope];
                }
                start += length;
            }
        }
    }
}
