using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS
{
    internal sealed partial class GeometryBuild : IDisposable
    {
        private sealed class PartWork : IDisposable
        {
            public RenderGroupPlan Segment;
            public int PartIndex;
            public CompiledPartSO Asset;
            public CompiledPartGeometry Geometry;
            public MeshSourceView View;
            public int FirstCopy;
            public int CopyCount;
            public Matrix4x4 Matrix;
            // Matrix plus the hat style for the worn hat's parts: moves vertices only, never bind poses, so the hat moves
            // rigidly with the head bone it is weighted to.
            public Matrix4x4 PositionMatrix;
            public NativeArray<float3> Positions;
            public GeometryBasisStore.Basis Basis;
            public GeometryBasisStore BasisStore;
            public NativeArray<float3> Normals;
            public NativeArray<float4> Tangents;
            public NativeArray<MorphFrameSample> StableFrames;
            public NativeArray<MorphFrameSample> EnvelopeFrames;
            public readonly Dictionary<int, float[]> EnvelopeCoefficients = new Dictionary<int, float[]>();
            public NativeArray<float3> Extents;
            public NativeArray<int> BoneMap;
            /// <summary>True when no bone of this part maps into the rig: influences are
            /// dropped entirely so no weight stream references invalid output bones.</summary>
            public bool DropWeights;
            public NativeArray<int> CopySources;
            public NativeArray<int> CopyRecords;
            public NativeArray<int> CopyWeightStarts;
            public NativeArray<int> Remap;
            public NativeArray<int> RecordIds;
            public NativeArray<int> IndexStarts;
            public NativeArray<int> IndexLengths;
            public NativeArray<int> LiveOffsets;
            public NativeArray<int> LiveCopies;
            public NativeArray<Vector3> LivePositions;
            public NativeArray<Vector3> LiveNormals;
            public NativeArray<Vector3> LiveTangents;
            public NativeArray<int> LiveNonzero;
            public CapturePayloadView Capture;
            public int[] CaptureOutputs = Array.Empty<int>();
            public bool[] CaptureCorrections = Array.Empty<bool>();
            public int[] CaptureFirstDescriptor = Array.Empty<int>();
            public int[] CaptureDescriptorCount = Array.Empty<int>();
            public float[] CaptureDescriptorWeight = Array.Empty<float>();
            public NativeArray<MorphFrameSample> CaptureTerms;
            public NativeArray<int> CaptureTermStarts;
            public NativeArray<int> CaptureTermCounts;
            public NativeArray<MorphFrameSample> CaptureEnvelopeFrames;
            public NativeArray<MorphFrameSample> CaptureInteractionEnvelope;
            public int[] CaptureCapacities = Array.Empty<int>();
            public InteractionWork[] Interactions = Array.Empty<InteractionWork>();
            public NativeArray<int> CaptureOffsets;
            public NativeArray<int> CaptureCopies;
            public NativeArray<Vector3> CapturePositions;
            public NativeArray<Vector3> CaptureNormals;
            public NativeArray<Vector3> CaptureTangents;
            public NativeArray<int> CaptureNonzero;
            public NativeArray<float3> CaptureDensePositions;
            public NativeArray<float3> CaptureDenseNormals;
            public NativeArray<float3> CaptureDenseTangents;
            public NativeArray<WeightedMorphDelta> CaptureGeneratedSamples;
            public NativeArray<MorphFrameSample> CaptureGeneratedEnvelope;
            public Vector3[][] BlinkCorrections;
            public NativeArray<WeightedMorphDelta> BlinkSamples;
            public NativeArray<MorphFrameSample> BlinkEnvelope;
            // (HatHairReaction): a hair part the worn hat presses. SourceToRig: its vertex space in the rig at
            // bind time. ReactionOffsets: what its live shape keys add at the character's values.
            public bool Reacts;
            public bool Contacts;
            public bool RestoreWeights;
            public bool Moved;
            public int[] Bones;
            public int Head;
            public bool CanHoldWeights;
            public int2 CopyRange;
            public float[] OffsetValues;
            public NativeArray<float3> TuckRest, TuckDirection;
            public NativeArray<float> TuckRadius, TuckExtra, TuckAngle, TuckReaching, TuckInside;
            public TuckPlacement? TuckPlace;
            // (HatHairReaction): the worn hat, which yields to the head.
            public bool Clears;
            // (HatFit): the worn hat, re-seated on the head; replaces the yielding while the fit is on.
            public bool Fits;
            // (HatSkinTuck): a body part whose skin is kept under the worn hat.
            public bool Tucks;
            public GeometryKey ShapeKey;
            public bool Adapted;
            public HatHairReaction.BodySlab PieceSlab;
            public Matrix4x4 SourceToRig;
            public NativeArray<float3> ReactionOffsets;
            // Per vertex, how firmly the hat holds the hair (written by the pressing), and the head bone in the group's
            // bone list: held hair is skinned to the head.
            public NativeArray<float> ReactionHold;
            public int HeadOutputBone;
            // The part's positions before the pressing (written by it), for its normals afterwards.
            public NativeArray<float3> ReactionBefore;
            public NativeArray<int> SkinWeld;
            public NativeArray<float3> FitBefore;
            // The part's index list is triangles only, so its surface can be held under the hat.
            public bool SurfaceTriangles;
            // (HatHairReaction.FreeFor): per point, 1 where its piece stands off the head; not created: none.
            public NativeArray<float> ReactionFree;
            // Per point its free group (-1: none), and per group how the hat treats it (HatHairReaction.PiecesFor).
            public NativeArray<int> ReactionGroup;
            public NativeArray<float> GroupPress;
            public NativeArray<float3> GroupShift;
            public NativeArray<quaternion> GroupTurn;
            // Per group, 1 where the piece is moved before the press (a hanging piece on its way to its low place).
            public NativeArray<byte> GroupLow;
            public NativeArray<float3> SolveRest, SolveDirection, SolvePlace, RayShare;
            public NativeArray<DirectionLookup> SolveAt, SolveCoarse, RayAt;
            public NativeArray<int> RayStart;

            public void Dispose()
            {
                if (SolveRest.IsCreated) { SolveRest.Dispose(); SolveDirection.Dispose(); SolvePlace.Dispose(); SolveAt.Dispose(); SolveCoarse.Dispose(); }
                if (RayStart.IsCreated) { RayStart.Dispose(); RayShare.Dispose(); RayAt.Dispose(); }
                if (Basis != null) BasisStore.Release(Basis);
                if (ReactionOffsets.IsCreated) ReactionOffsets.Dispose();
                if (TuckRest.IsCreated) { TuckRest.Dispose(); TuckDirection.Dispose(); TuckRadius.Dispose(); TuckExtra.Dispose(); TuckAngle.Dispose(); TuckReaching.Dispose(); TuckInside.Dispose(); }
                if (ReactionHold.IsCreated) ReactionHold.Dispose();
                if (ReactionBefore.IsCreated) ReactionBefore.Dispose();
                if (SkinWeld.IsCreated) SkinWeld.Dispose();
                if (FitBefore.IsCreated) FitBefore.Dispose();
                if (ReactionFree.IsCreated) ReactionFree.Dispose();
                if (ReactionGroup.IsCreated) ReactionGroup.Dispose();
                if (GroupPress.IsCreated) GroupPress.Dispose();
                if (GroupShift.IsCreated) GroupShift.Dispose();
                if (GroupTurn.IsCreated) GroupTurn.Dispose();
                if (GroupLow.IsCreated) GroupLow.Dispose();
                if (Positions.IsCreated) Positions.Dispose();
                if (Normals.IsCreated) Normals.Dispose();
                if (Tangents.IsCreated) Tangents.Dispose();
                if (StableFrames.IsCreated) StableFrames.Dispose();
                if (EnvelopeFrames.IsCreated) EnvelopeFrames.Dispose();
                if (Extents.IsCreated) Extents.Dispose();
                if (BoneMap.IsCreated) BoneMap.Dispose();
                if (CopySources.IsCreated) CopySources.Dispose();
                if (CopyRecords.IsCreated) CopyRecords.Dispose();
                if (CopyWeightStarts.IsCreated) CopyWeightStarts.Dispose();
                if (Remap.IsCreated) Remap.Dispose();
                if (RecordIds.IsCreated) RecordIds.Dispose();
                if (IndexStarts.IsCreated) IndexStarts.Dispose();
                if (IndexLengths.IsCreated) IndexLengths.Dispose();
                if (LiveOffsets.IsCreated) LiveOffsets.Dispose();
                if (LiveCopies.IsCreated) LiveCopies.Dispose();
                if (LivePositions.IsCreated) LivePositions.Dispose();
                if (LiveNormals.IsCreated) LiveNormals.Dispose();
                if (LiveTangents.IsCreated) LiveTangents.Dispose();
                if (LiveNonzero.IsCreated) LiveNonzero.Dispose();
                if (CaptureTerms.IsCreated) CaptureTerms.Dispose();
                if (CaptureTermStarts.IsCreated) CaptureTermStarts.Dispose();
                if (CaptureTermCounts.IsCreated) CaptureTermCounts.Dispose();
                if (CaptureEnvelopeFrames.IsCreated) CaptureEnvelopeFrames.Dispose();
                if (CaptureOffsets.IsCreated) CaptureOffsets.Dispose();
                if (CaptureCopies.IsCreated) CaptureCopies.Dispose();
                if (CapturePositions.IsCreated) CapturePositions.Dispose();
                if (CaptureNormals.IsCreated) CaptureNormals.Dispose();
                if (CaptureTangents.IsCreated) CaptureTangents.Dispose();
                if (CaptureNonzero.IsCreated) CaptureNonzero.Dispose();
                if (CaptureDensePositions.IsCreated) CaptureDensePositions.Dispose();
                if (CaptureDenseNormals.IsCreated) CaptureDenseNormals.Dispose();
                if (CaptureDenseTangents.IsCreated) CaptureDenseTangents.Dispose();
                if (CaptureGeneratedSamples.IsCreated) CaptureGeneratedSamples.Dispose();
                if (CaptureGeneratedEnvelope.IsCreated) CaptureGeneratedEnvelope.Dispose();
                if (BlinkSamples.IsCreated) BlinkSamples.Dispose();
                if (BlinkEnvelope.IsCreated) BlinkEnvelope.Dispose();
                if (CaptureInteractionEnvelope.IsCreated) CaptureInteractionEnvelope.Dispose();
            }
        }

        private readonly struct InteractionWork
        {
            public readonly string Name;
            public readonly FaceCaptureInteractionSide Side;
            public readonly LiveDriverDomain DriverDomain;
            public readonly int DriverIndex;
            public readonly int DriverMeshChannel;
            public readonly int DriverFrame;
            public readonly float[] DriverFrameWeights;
            public readonly NativeArray<WeightedMorphDelta> Samples;
            public readonly int Start;
            public readonly int Count;
            public readonly bool HasNormals;
            public readonly bool HasTangents;
            public readonly int Channel;
            public readonly bool Payload;

            public InteractionWork(string name, FaceCaptureInteractionSide side, LiveDriverDomain driverDomain, int driverIndex,
                int driverMeshChannel, int driverFrame, float[] driverFrameWeights, NativeArray<WeightedMorphDelta> samples,
                int start, int count, bool hasNormals, bool hasTangents, int channel, bool payload)
            {
                Name = name;
                Side = side;
                DriverDomain = driverDomain;
                DriverIndex = driverIndex;
                DriverMeshChannel = driverMeshChannel;
                DriverFrame = driverFrame;
                DriverFrameWeights = driverFrameWeights;
                Samples = samples;
                Start = start;
                Count = count;
                HasNormals = hasNormals;
                HasTangents = hasTangents;
                Channel = channel;
                Payload = payload;
            }

            public InteractionWork WithSamples(NativeArray<WeightedMorphDelta> samples) => new InteractionWork(Name, Side, DriverDomain,
                DriverIndex, DriverMeshChannel, DriverFrame, DriverFrameWeights, samples, Start, Count, HasNormals, HasTangents, Channel, Payload);
        }

        private readonly struct DescriptorIdentity
        {
            public readonly int Output;
            public readonly int Frame;
            public readonly float[] Weights;

            public readonly bool Correction;

            public DescriptorIdentity(int output, int frame, float[] weights, bool correction)
            {
                Correction = correction;
                Output = output;
                Frame = frame;
                Weights = weights;
            }
        }

        private readonly List<PartWork> _parts = new List<PartWork>();
        private readonly List<PartWork> _styleParts = new List<PartWork>();
        private string _routeHat, _routeGlasses;
        private bool _hasHoldWeights;
        private readonly List<int> _bones = new List<int>();
        private readonly List<Matrix4x4> _bindposes = new List<Matrix4x4>();
        private readonly Dictionary<(int RigBone, Matrix4x4 Bindpose), int> _boneIndices = new Dictionary<(int, Matrix4x4), int>();
        private Dictionary<int, MeshSourceView> _ownedViews;
        private NativeArray<float3> _positions;
        private NativeArray<float3> _extents;
        private NativeArray<float4x4> _nativeBindposes;
        private NativeArray<float3> _envelopeMin;
        private NativeArray<float3> _envelopeMax;
        private NativeArray<float3> _normals;
        private NativeArray<float4> _tangents;
        private NativeArray<float> _uvs;
        private NativeArray<int> _uvDimensions;
        private NativeArray<byte> _counts;
        private NativeArray<BoneWeight1> _weights;
        private Mesh.MeshDataArray _meshData;
        private bool _meshDataOwned;
        private JobHandle _fence;
        private readonly RenderGroupPlan _group;
        private readonly List<RenderGroupPlan> _segments;
        private readonly GeometryArtifact _artifact;
        private Vector3[] _scratchPositions;
        private Vector3[] _scratchNormals;
        private Vector3[] _scratchTangents;
        private int _livePart;
        private int _liveChannel;
        private int _partLiveFrame;
        private int _captureOutput;
        private bool _transferred;
        private bool _hasColors;
        private bool _indicesScheduled;
        private bool _finished;
        private GeometryVertexWriter _writer;
        private Action _releaseSources;
        private bool _updating;
        private bool _forcePublish;
        private bool _changedFrames;
        private GeometryKey _nextKey;
        private NativeArray<byte> _vertexChanges, _publicationChanges;
        private NativeArray<BoneWeight1> _previousWeights;
        internal bool RestChanged => _forcePublish || HasChanges(5);
        internal int VertexRevision { get; private set; }
        internal int InfluenceRevision { get; private set; }

        private bool HasChanges(byte mask)
        {
            _fence.Complete();
            return (_publicationChanges[0] & mask) != 0;
        }
        internal void RetainSources(Action release)
        {
            _releaseSources = release;
            _writer = new GeometryVertexWriter(_artifact.Mesh);
            PrepareStyleRoutes(_resolved);
            _vertexChanges = new NativeArray<byte>(_positions.Length, Allocator.Persistent);
            _publicationChanges = new NativeArray<byte>(1, Allocator.Persistent);
            _previousWeights = new NativeArray<BoneWeight1>(_weights.Length, Allocator.Persistent);
        }

        private void PrepareStyleRoutes(ResolvedCharacter resolved)
        {
            _routeHat = resolved.HatDefinitionId;
            _routeGlasses = resolved.GlassesDefinitionId;
            _styleParts.Clear();
            foreach (var part in _parts)
            {
                var entry = _catalog.Parts[part.PartIndex];
                if (entry.DefinitionId != resolved.HatDefinitionId && entry.DefinitionId != resolved.GlassesDefinitionId
                    && entry.Category != (int)PartCategory.Hair && !HatSkinTuck.Tucks(entry)) continue;
                _styleParts.Add(part);
            }
        }

        internal void StageStyle(ResolvedCharacter resolved, GeometryKey key)
        {
            HatTuckBoundsJob.Batch tuckBounds = default;
            StageStyle(resolved, key, ref tuckBounds);
        }

        internal void StageStyle(ResolvedCharacter resolved, GeometryKey key, ref HatTuckBoundsJob.Batch tuckBounds)
        {
            _tuckWornRead = JobHandle.CombineDependencies(_fence, _surfaceReady);
            _fence.Complete();
            ReleaseContact();
            _forcePublish |= _updating;
            bool hatKept = !_forcePublish && _resolved != null && _resolved.ShapesHatAs(resolved);
            _resolved = resolved; _nextKey = key; _updating = true; _changedFrames = false; _weightsTouched = false;
            bool sameRoutes = _routeHat == resolved.HatDefinitionId && _routeGlasses == resolved.GlassesDefinitionId;
            if (!sameRoutes) PrepareStyleRoutes(resolved);
            hatKept &= sameRoutes;
            if (_hasHoldWeights) _previousWeights.CopyFrom(_weights);
            _reactionField = null; _fitField = null; _tuckField = null;
            var dirty = _styleRanges;
            dirty.Clear();
            foreach (var part in _styleParts)
            {
                int[] bones = part.Bones;
                var oldMatrix = part.PositionMatrix;
                part.PositionMatrix = HatPlacement(part.PartIndex, part.View, bones, part.Matrix);
                bool moved = !SameBits(oldMatrix, part.PositionMatrix);
                if (hatKept && !moved) { part.Moved = false; continue; }
                part.Moved = moved || _forcePublish;
                _changedFrames |= part.EnvelopeFrames.Length > 0 && part.Moved;
                bool styled = part.Reacts || part.Clears || part.Fits || part.Tucks || part.Adapted;
                bool reacted = part.Reacts || part.Adapted && part.ReactionHold.Length > 0;
                part.Reacts = part.Clears = part.Fits = part.Tucks = part.Adapted = false;
                PrepareHairReaction(part); PrepareHatFit(part); PrepareSkinTuck(part, ref tuckBounds);
                if (_forcePublish || moved || styled || part.Reacts || part.Clears || part.Fits || part.Tucks)
                {
                    part.RestoreWeights = part.CanHoldWeights && (_forcePublish || reacted || part.Reacts);
                    ScheduleOutput(part, ref tuckBounds);
                    _weightsTouched |= part.RestoreWeights;
                    if (part.CopyCount > 0) dirty.Add(part.CopyRange);
                }
            }
            SeedEnvelopes(dirty);
            if (!_dirtyRanges.IsCreated || _dirtyRanges.Length != dirty.Count)
            {
                if (_dirtyRanges.IsCreated) _dirtyRanges.Dispose();
                _dirtyRanges = new NativeArray<int2>(dirty.Count, Allocator.Persistent);
            }
            for (int i = 0; i < dirty.Count; i++) _dirtyRanges[i] = dirty[i];
            _fence = new EnvelopeRangesJob { Positions = _positions, Extents = _extents, BonesPerVertex = _counts, Weights = _weights,
                OutputBindposes = _nativeBindposes, Ranges = _dirtyRanges, SeedMin = _seedMin, SeedMax = _seedMax, SeedBox = _seedBox,
                EnvelopeMin = _envelopeMin, EnvelopeMax = _envelopeMax, Box = _box }.Schedule(_fence);
            _fence = new GeometryChangesJob { VertexChanges = _vertexChanges, Ranges = _dirtyRanges, Weights = _weights,
                PreviousWeights = _previousWeights, WeightsTouched = _weightsTouched, Changes = _publicationChanges }.Schedule(_fence);
            _fence = _writer.Stage(_dirtyRanges, _fence);
            JobHandle.ScheduleBatchedJobs();
        }

        private NativeArray<int2> _dirtyRanges, _seedRanges;
        private readonly List<int2> _styleRanges = new List<int2>();
        private NativeArray<float3> _seedMin, _seedMax, _noSeed, _seedBox, _box;
        private int2[] _seededFor;

        private void SeedEnvelopes(List<int2> dirty)
        {
            if (_seedMin.IsCreated && _seedMin.Length == _envelopeMin.Length && _seededFor?.Length == dirty.Count)
            {
                int i = 0;
                while (i < dirty.Count && _seededFor[i].Equals(dirty[i])) i++;
                if (i == dirty.Count) return;
            }
            if (!_noSeed.IsCreated)
            {
                _noSeed = new NativeArray<float3>(0, Allocator.Persistent);
                _seedBox = new NativeArray<float3>(2, Allocator.Persistent);
                _box = new NativeArray<float3>(2, Allocator.Persistent);
            }
            if (!_seedMin.IsCreated || _seedMin.Length != _envelopeMin.Length)
            {
                if (_seedMin.IsCreated) { _seedMin.Dispose(); _seedMax.Dispose(); }
                _seedMin = new NativeArray<float3>(_envelopeMin.Length, Allocator.Persistent);
                _seedMax = new NativeArray<float3>(_envelopeMin.Length, Allocator.Persistent);
            }
            var rest = new List<int2>();
            int at = 0;
            foreach (var range in dirty)
            {
                if (range.x > at) rest.Add(new int2(at, range.x - at));
                at = range.x + range.y;
            }
            if (_positions.Length > at) rest.Add(new int2(at, _positions.Length - at));
            if (_seedRanges.IsCreated) _seedRanges.Dispose();
            _seedRanges = new NativeArray<int2>(rest.ToArray(), Allocator.Persistent);
            _fence = new EnvelopeRangesJob { Positions = _positions, Extents = _extents, BonesPerVertex = _counts, Weights = _weights,
                OutputBindposes = _nativeBindposes, Ranges = _seedRanges, SeedMin = _noSeed, SeedMax = _noSeed, SeedBox = _noSeed,
                EnvelopeMin = _seedMin, EnvelopeMax = _seedMax, Box = _seedBox }.Schedule(_fence);
            _seededFor = dirty.ToArray();
        }

        internal int FrameRevision { get; private set; }

        internal bool ChangesFrames => _changedFrames;
        bool _weightsTouched;

        internal void PublishStyle()
        {
            _fence.Complete();
            ReleaseContact();
            if (_forcePublish || HasChanges(3))
            {
                _writer.Publish(_artifact.Mesh);
                VertexRevision++;
            }
            if ((_forcePublish && _weights.Length > 0) || HasChanges(4))
            {
                _artifact.Mesh.SetBoneWeights(_counts, _weights);
                InfluenceRevision++;
            }
            SetMeshBounds(_box[0], _box[1]);
            if (_changedFrames)
            {
                _artifact.Mesh.ClearBlendShapes(); _artifact.LiveChannels.Clear();
                _livePart = _liveChannel = _partLiveFrame = _captureOutput = 0; _finished = false;
                while (!TryFinish(out var result)) CompleteNativeWork();
                FrameRevision++;
            }
            else BuildEnvelopes();
            _artifact.Key = _nextKey;
            _artifact.Revision++;
            _updating = false;
            _forcePublish = false;
        }

        static bool SameBits(Matrix4x4 a, Matrix4x4 b)
        {
            for (int i = 0; i < 16; i++)
                if (BitConverter.SingleToInt32Bits(a[i]) != BitConverter.SingleToInt32Bits(b[i])) return false;
            return true;
        }

        internal void WriteInfluences(Mesh mesh)
        {
            _fence.Complete();
            if (_weights.Length > 0) mesh.SetBoneWeights(_counts, _weights);
        }

        internal void WriteVertices(Mesh mesh, int revision)
        {
            _writer.PublishCopy(mesh, revision != VertexRevision - 1);
            mesh.bounds = _artifact.Mesh.bounds;
        }

        private readonly Dictionary<string, UploadedSource> _uploaded = new Dictionary<string, UploadedSource>();

        void Upload<T>(string slot, ref NativeArray<T> destination, T[] source, int version = 0) where T : struct
        {
            if (destination.IsCreated && destination.Length == source.Length && _uploaded.TryGetValue(slot, out var last) && ReferenceEquals(last.Source, source) && last.Version == version) return;
            CopyNative(ref destination, source);
            _uploaded[slot] = new UploadedSource(source, version);
        }

        static void CopyNative<T>(ref NativeArray<T> destination, T[] source) where T : struct
        {
            if (!destination.IsCreated || destination.Length != source.Length)
            {
                if (destination.IsCreated) destination.Dispose();
                destination = new NativeArray<T>(source.Length, Allocator.Persistent);
            }
            destination.CopyFrom(source);
        }
        private NativeArray<int> _emptyWide;
        private NativeArray<ushort> _emptyNarrow;
        // (HatHairReaction): the maps this build's hair parts are pressed by.
        private HatHairReaction.Field _reactionField;
        private NativeArray<float> _press;
        private NativeArray<float> _hatRaw;
        private NativeArray<float> _hatHard;
        private NativeArray<float> _pressIn, _hatRawIn, _hatHardIn;
        // The hat seen from above (HatOverhead); empty: no sheltering.
        private NativeArray<float> _hatOver;
        // The hat's rim (HatRim); empty: no rim rule.
        private NativeArray<float> _hatRim;
        // The hat seen from below, for the rim's band rule (HatRim.Under); empty: no band rule.
        private NativeArray<float> _hatRimUnder;
        private NativeArray<float> _scalp;
        private NativeArray<float> _skull;
        private NativeArray<float> _hairTop;
        // (HatFit): where the worn hat sits once fitted; read by the hat's parts and by the hair pressed under it.
        private HatFit.Field _fitField;
        private HatFitMap _fitMap;
        // (HatSkinTuck): how far from the skull's middle the body's skin may reach under the worn hat.
        private HatSkinTuck.Map _tuckField;
        private HatContactMesh _tuckMesh;
        private float[] _tuckMeshKey;
        private NativeArray<float> _tuckMade;
        private NativeArray<float> _tuckWorn;
        private NativeArray<float> _tuckScalp;
        private NativeArray<float> _tuckCovered;
        private NativeArray<Vector3> _tuckSamples;
        private NativeArray<float> _tuckBounds;
        private JobHandle _tuckBounded;
        // The jobs that read _tuckWorn in the last staging end in this: its refill waits for them.
        private JobHandle _tuckWornRead;
        private HatTuckTransport _tuckHat;
        private HatFitMap _tuckFit, _noFit;

        private GeometryBuild(RenderGroupPlan group, GeometryKey key)
        {
            _group = group;
            _segments = group.Segments ?? new List<RenderGroupPlan> { group };
            _artifact = new GeometryArtifact { Key = key, PreservesSourceSpace = group.Kind == SegmentKind.PhysicsOwnedSegment || group.Kind == SegmentKind.ProtectedSegment,
                ProtectedByAnimation = group.Kind == SegmentKind.ProtectedSegment };
        }

        public bool JobsCompleted => _fence.IsCompleted;
        public void CompleteNativeWork()
        {
            _fence.Complete();
        }
        internal UnityEngine.Mesh ArtifactPreview => _artifact.Mesh;

        public static GeometryBuild Begin(RenderGroupPlan group, GeometryKey key, CharacterCatalogSO catalog,
            ResolvedCharacter resolved, Dictionary<int, MeshSourceView> views, Dictionary<int, CapturePayloadView> captures = null)
        {
            var build = BeginDeferred(group, key, catalog, resolved, views, editable: false, captures);
            try
            {
                if (views == null)
                {
                    views = new Dictionary<int, MeshSourceView>();
                    build._ownedViews = views;
                    foreach (var source in group.Sources)
                        if (!views.ContainsKey(source.PartIndex))
                            views.Add(source.PartIndex, MeshSourceView.Read(catalog.PartAssets[source.PartIndex].Variants[source.VariantIndex]));
                }
                build._views = views;
                while (!build.PreparationComplete) build.PrepareNext();
                JobHandle.ScheduleBatchedJobs();
                return build;
            }
            catch
            {
                build.Dispose();
                throw;
            }
        }

        public static GeometryArtifact Build(RenderGroupPlan group, GeometryKey key, CharacterCatalogSO catalog,
            ResolvedCharacter resolved, Dictionary<int, MeshSourceView> views)
        {
            var captures = AcquireCaptures(group, catalog, resolved);
            try
            {
                using var build = Begin(group, key, catalog, resolved, views, captures);
                build._fence.Complete();
                while (!build.TryFinish(out GeometryArtifact artifact)) build.CompleteNativeWork();
                return build.TakeArtifact();
            }
            finally
            {
                if (captures != null) foreach (var capture in captures.Values) capture.Dispose();
            }
        }

        private static Dictionary<int, CapturePayloadView> AcquireCaptures(RenderGroupPlan group, CharacterCatalogSO catalog, ResolvedCharacter resolved)
        {
            if (resolved == null || resolved.FaceCapture == null) return null;
            Dictionary<int, CapturePayloadView> captures = null;
            foreach (var source in group.Sources)
            {
                if (captures != null && captures.ContainsKey(source.PartIndex)) continue;
                var entry = catalog.Parts[source.PartIndex];
                if (!CharacterDrawPlanner.Captures(resolved, entry)) continue;
                var payload = Resources.Load<CompiledCapturePayloadSO>(entry.CaptureAddress);
                if (payload != null) payload.Bind(catalog);
                var variant = payload == null ? null : payload.VariantAt(source.VariantIndex);
                if (variant == null) throw new InvalidOperationException("Capture payload is missing for part " + source.PartIndex);
                captures ??= new Dictionary<int, CapturePayloadView>();
                captures[source.PartIndex] = CapturePayloadView.Read(variant);
            }
            return captures;
        }

        private readonly List<(int Segment, int Part)> _partIndices = new List<(int, int)>();
        private readonly int[] _dimensions = new int[8];
        private CharacterCatalogSO _catalog;
        private ResolvedCharacter _resolved;
        private AdaptedShapeStore _shapes;
        private Dictionary<int, MeshSourceView> _views;
        private Dictionary<int, CapturePayloadView> _captures;
        private int _preparationCursor;
        private int _outputCursor;
        private int _vertexCount;
        private int _weightCount;
        private int _uvStride;
        private bool _outputsAllocated;
        private bool _editable;
        public bool PreparationComplete { get; private set; }

        public static GeometryBuild BeginDeferred(RenderGroupPlan group, GeometryKey key, CharacterCatalogSO catalog,
            ResolvedCharacter resolved, Dictionary<int, MeshSourceView> views, bool editable, Dictionary<int, CapturePayloadView> captures = null,
            AdaptedShapeStore shapes = null)
        {
            var build = new GeometryBuild(group, key) { _catalog = catalog, _resolved = resolved, _views = views, _editable = editable, _captures = captures,
                _shapes = resolved.MapSource == null && resolved.TuckSource == null && !resolved.HatMapsFromTop && HatHairReaction.LabPieceNotes == null ? shapes : null };
            for (int segment = 0; segment < build._segments.Count; segment++)
                foreach (var source in build._segments[segment].Sources)
                    if (!build._partIndices.Contains((segment, source.PartIndex))) build._partIndices.Add((segment, source.PartIndex));
            build._partIndices.Sort();
            return build;
        }

        public void PrepareNext()
        {
            HatTuckBoundsJob.Batch tuckBounds = default;
            if (_preparationCursor < _partIndices.Count) { var next = _partIndices[_preparationCursor++]; PreparePart(_segments[next.Segment], next.Part, ref tuckBounds); }
            else if (!_outputsAllocated)
            {
                AllocateOutputs(); _outputsAllocated = true;
            }
            else if (_outputCursor < _parts.Count) ScheduleOutput(_parts[_outputCursor++], ref tuckBounds);
            else
            {
                ScheduleEnvelopes(); PreparationComplete = true;
            }
            JobHandle.ScheduleBatchedJobs();
        }

        private void PreparePart(RenderGroupPlan segment, int partIndex, ref HatTuckBoundsJob.Batch tuckBounds)
        {
            bool merged = segment.Kind == SegmentKind.MergedOpaque;

            var asset = _catalog.PartAssets[partIndex];
            var geometry = asset.Variants[segment.Sources.Find(source => source.PartIndex == partIndex).VariantIndex];
            var view = _views[partIndex];
            _hasColors |= view.Colors.Length > 0;
            var part = new PartWork { Segment = segment, PartIndex = partIndex, Asset = asset, Geometry = geometry, View = view, FirstCopy = _vertexCount };
            if (_captures != null && _captures.TryGetValue(partIndex, out CapturePayloadView capture)) part.Capture = capture;
            part.Matrix = segment.Kind == SegmentKind.PhysicsOwnedSegment || segment.Kind == SegmentKind.ProtectedSegment ? Matrix4x4.identity : asset.SourceToRig;
            _parts.Add(part);
            int[] compiledBoneMap = asset.BodyBoneMaps.Find(map => map.BodyIndex == _resolved.BodyIndex).BoneIndices;
            part.Bones = compiledBoneMap;
            var body = _catalog.BodyAssets[_resolved.BodyIndex];
            part.Head = body.HeadIndex < 0 ? -1 : Array.IndexOf(compiledBoneMap, body.HeadIndex);
            if (part.Head >= 0 && part.Head < view.Bindposes.Length && HatStylePlacement.TryHeadRest(body, out var headRest)) part.SourceToRig = headRest * view.Bindposes[part.Head];
            else part.Head = -1;
            bool hasMappedBone = Array.Exists(compiledBoneMap, bone => bone >= 0);
            part.DropWeights = !hasMappedBone;
            part.PositionMatrix = HatPlacement(partIndex, view, compiledBoneMap, part.Matrix);
            var occurrences = segment.Sources.FindAll(source => source.PartIndex == partIndex);
            occurrences.Sort((left, right) => left.RecordIndex.CompareTo(right.RecordIndex));
            int recordCount = merged ? occurrences.Count : 1;
            part.RecordIds = new NativeArray<int>(recordCount, Allocator.Persistent);
            part.IndexStarts = new NativeArray<int>(recordCount, Allocator.Persistent);
            part.IndexLengths = new NativeArray<int>(recordCount, Allocator.Persistent);
            int firstWeight = _weightCount;
            int record = 0;
            if (merged)
                foreach (var source in occurrences)
                {
                    part.RecordIds[record] = source.RecordIndex;
                    part.IndexStarts[record] = view.SubmeshStarts[source.Submesh];
                    part.IndexLengths[record++] = view.SubmeshIndices[source.Submesh].Length;
                    part.CopyCount += geometry.Submeshes[source.Submesh].UniqueVertices.Length;
                    if (!part.DropWeights) _weightCount += geometry.Submeshes[source.Submesh].InfluenceCount;
                }
            else
            {
                part.CopyCount = view.Positions.Length;
                if (!part.DropWeights) _weightCount += view.AllBoneWeights.Length;
            }
            part.Remap = new NativeArray<int>(view.Positions.Length * recordCount, Allocator.Persistent);
            part.CopySources = new NativeArray<int>(part.CopyCount, Allocator.Persistent);
            part.CopyRecords = new NativeArray<int>(part.CopyCount, Allocator.Persistent);
            part.CopyWeightStarts = new NativeArray<int>(part.CopyCount, Allocator.Persistent);
            var layout = new BuildVertexLayoutJob { SourceIndices = view.Indices, Starts = part.IndexStarts, Lengths = part.IndexLengths,
                Records = part.RecordIds, SourceInfluences = view.BonesPerVertex, Remap = part.Remap, CopySources = part.CopySources,
                CopyRecords = part.CopyRecords, CopyWeightStarts = part.CopyWeightStarts, VertexCount = view.Positions.Length,
                OutputOffset = _vertexCount, WeightOffset = firstWeight, Standalone = !merged, DropWeights = part.DropWeights }.Schedule();
            _fence = JobHandle.CombineDependencies(_fence, layout);
            _vertexCount += part.CopyCount;
            _artifact.PartRanges.Add(new GeometryArtifact.PartVertexRange(partIndex, part.FirstCopy, part.CopyCount));
            for (int uv = 0; uv < 8; uv++) _dimensions[uv] = Math.Max(_dimensions[uv], view.UvDimensions[uv]);
            if (asset.BodySkinUvCode != 0)
            {
                _dimensions[asset.BodySkinUvCode == 3 ? 2 : 1] = 4;
                _dimensions[asset.BodySkinUvCode == 1 ? 2 : 3] = 4;
            }
            if (merged) _dimensions[asset.RecordUvSet] = Math.Max(2, _dimensions[asset.RecordUvSet]);

            var boneMap = new int[view.Bindposes.Length];
            int inertFallback = -1;
            var inverse = part.Matrix.inverse;
            for (int b = 0; b < boneMap.Length; b++)
            {
                int rigBone = compiledBoneMap[b];
                if (rigBone < 0 || !_artifact.PreservesSourceSpace && !view.WeightedBones[b])
                {
                    boneMap[b] = -1;
                    continue;
                }
                Matrix4x4 bindpose = view.Bindposes[b] * inverse;
                var binding = (rigBone, bindpose);
                if (!_boneIndices.TryGetValue(binding, out int outputBone))
                {
                    outputBone = _bones.Count;
                    _boneIndices.Add(binding, outputBone);
                    _bones.Add(rigBone);
                    _bindposes.Add(bindpose);
                }
                boneMap[b] = outputBone;
                if (inertFallback < 0) inertFallback = outputBone;
            }
            if (inertFallback < 0)
                part.DropWeights = true;
            else
                for (int b = 0; b < boneMap.Length; b++)
                    if (boneMap[b] < 0) boneMap[b] = inertFallback;
            part.BoneMap = new NativeArray<int>(boneMap, Allocator.Persistent);
            part.CopyRange = new int2(part.FirstCopy, part.CopyCount);
            if (!part.DropWeights && part.Head >= 0 && _catalog.Parts[partIndex].Category == (int)PartCategory.Hair)
            {
                var headBinding = (body.HeadIndex, view.Bindposes[part.Head] * inverse);
                bool mapped = _boneIndices.TryGetValue(headBinding, out int outputHead);
                for (int b = 0; b < boneMap.Length; b++)
                    if (view.WeightedBones[b] && (!mapped || boneMap[b] != outputHead)) { part.CanHoldWeights = true; break; }
                _hasHoldWeights |= part.CanHoldWeights;
            }
            part.Positions = new NativeArray<float3>(view.Positions, Allocator.Persistent);
            part.Normals = new NativeArray<float3>(view.Positions.Length, Allocator.Persistent);
            part.Tangents = new NativeArray<float4>(view.Positions.Length, Allocator.Persistent);
            if (view.HasNormals) part.Normals.CopyFrom(view.Normals);
            if (view.HasTangents) part.Tangents.CopyFrom(view.Tangents);
            var stableFrames = new List<MorphFrameSample>();
            for (int channel = 0; channel < geometry.Channels.Count; channel++)
            {
                var metadata = geometry.Channels[channel];
                if (Excluded(metadata) || KeepLive(segment, asset, metadata) || !metadata.HasNonEmptyFrame) continue;
                var frames = view.ChannelFrames[metadata.MeshChannelIndex];
                float value = _resolved.MorphValue(metadata.MorphIndex);
                if (frames[0].FrameWeight == 0f && value < 0f)
                    throw new InvalidOperationException(asset.PartGuid + "/" + metadata.Name + ": negative weight on zero-first-frame channel produces nonfinite Unity deformation");
                var coefficients = new float[frames.Count];
                StableMorphSampler.SampleCoefficients(value, metadata.FrameWeights, coefficients);
                for (int f = 0; f < frames.Count; f++)
                {
                    if (coefficients[f] == 0f) continue;
                    stableFrames.Add(new MorphFrameSample { Start = view.FrameSampleStarts[metadata.MeshChannelIndex][f], Count = frames[f].Count, Coefficient = coefficients[f] });
                }
            }
            part.StableFrames = new NativeArray<MorphFrameSample>(stableFrames.ToArray(), Allocator.Persistent);
            if (_shapes != null && MayAdapt(partIndex)) part.ShapeKey = CharacterBuildService.PartKey(_group, segment, partIndex, _resolved, _catalog);
            var shape = part.ShapeKey != null ? _shapes.Find(part.ShapeKey, _resolved, _catalog) : null;
            if (HatStyleRuntime.Enabled && (_editable || HatStyleRuntime.Affects(_group, _resolved, _catalog)))
            {
                part.BasisStore = CharacterRuntimeHost.Instance.Content.GeometryBases;
                part.Basis = part.BasisStore.Acquire(_catalog.CatalogHash, partIndex,
                    segment.Sources.Find(source => source.PartIndex == partIndex).VariantIndex, view, part.StableFrames);
            }
            var envelopeFrames = new List<MorphFrameSample>();
            foreach (var channel in geometry.Channels)
            {
                if (Excluded(channel) || !KeepLive(segment, asset, channel) || channel.FrameWeights.Length == 0) continue;
                var frames = view.ChannelFrames[channel.MeshChannelIndex];
                var maximumCoefficients = new float[frames.Count];
                var coefficients = new float[frames.Count];
                if (frames[0].FrameWeight == 0f && _resolved.MorphValue(channel.MorphIndex) < 0f)
                    throw new InvalidOperationException(asset.PartGuid + "/" + channel.Name + ": negative weight on zero-first-frame channel produces nonfinite Unity deformation");
                var endpoints = new List<float>(channel.FrameWeights) { 0f, 100f, _resolved.MorphValue(channel.MorphIndex) };
                foreach (float endpoint in endpoints)
                {
                    StableMorphSampler.SampleCoefficients(endpoint, channel.FrameWeights, coefficients);
                    for (int f = 0; f < frames.Count; f++)
                        maximumCoefficients[f] = Mathf.Max(maximumCoefficients[f], Mathf.Abs(coefficients[f]));
                }
                for (int f = 0; f < frames.Count; f++)
                {
                    envelopeFrames.Add(new MorphFrameSample { Start = view.FrameSampleStarts[channel.MeshChannelIndex][f], Count = frames[f].Count, Coefficient = maximumCoefficients[f] });
                }
                part.EnvelopeCoefficients.Add(channel.MeshChannelIndex, maximumCoefficients);
            }
            part.EnvelopeFrames = new NativeArray<MorphFrameSample>(envelopeFrames.ToArray(), Allocator.Persistent);
            part.Extents = new NativeArray<float3>(view.Positions.Length, Allocator.Persistent);
            if (shape != null)
            {
                Adopt(part, shape, body);
                return;
            }
            PrepareHairReaction(part);
            PrepareHatFit(part);
            PrepareSkinTuck(part, ref tuckBounds);
        }

        private bool MayAdapt(int partIndex)
        {
            var entry = _catalog.Parts[partIndex];
            return entry.Category == (int)PartCategory.Hair || entry.DefinitionId == _resolved.HatDefinitionId
                || HatSkinTuck.Tucks(entry) && HatSkinTuck.AppliesTo(_resolved.TuckSource ?? _resolved, _catalog);
        }

        private void Adopt(PartWork part, AdaptedShapeStore.Shape shape, CompiledBody body)
        {
            part.Adapted = true;
            part.Positions.CopyFrom(shape.Positions);
            part.Normals.CopyFrom(shape.Normals);
            part.Tangents.CopyFrom(shape.Tangents);
            if (!shape.Hold.IsCreated) return;
            part.ReactionHold = new NativeArray<float>(shape.Hold, Allocator.Persistent);
            if (!part.DropWeights) part.HeadOutputBone = HeadBinding(part, body, part.Head);
        }

        private int HeadBinding(PartWork part, CompiledBody body, int head)
        {
            Matrix4x4 bindpose = part.View.Bindposes[head] * part.Matrix.inverse;
            var binding = (body.HeadIndex, bindpose);
            if (!_boneIndices.TryGetValue(binding, out int headBone))
            {
                headBone = _bones.Count;
                _boneIndices.Add(binding, headBone);
                _bones.Add(body.HeadIndex);
                _bindposes.Add(bindpose);
            }
            return headBone;
        }

        // (HatSkinTuck): a body part's skin is kept under the worn hat. Its place in the rig is found the way the hat's
        // is: the head bone's rest pose and the part's own bind pose for that bone.
        private void PrepareSkinTuck(PartWork part, ref HatTuckBoundsJob.Batch tuckBounds)
        {
            if (!HatSkinTuck.Tucks(_catalog.Parts[part.PartIndex])) return;
            if (part.Head < 0) return;
            PrepareTuckField(ref tuckBounds);
            part.Tucks = _tuckField != null;
        }

        private void PrepareTuckField(ref HatTuckBoundsJob.Batch tuckBounds)
        {
            if (_tuckField != null) return;
            var field = HatSkinTuck.MapFor(_resolved.TuckSource ?? _resolved, _catalog);
            if (field == null) return;
            _tuckField = field;
            Upload("tuckMade", ref _tuckMade, field.Made);
            Upload("tuckScalp", ref _tuckScalp, field.Scalp);
            Upload("tuckCovered", ref _tuckCovered, field.Covered);
            if (!_tuckBounds.IsCreated) _tuckBounds = new NativeArray<float>(8, Allocator.Persistent);
            var shape = _resolved.TuckSource ?? _resolved;
            var fitField = shape.HatFits ? HatFit.FieldFor(shape, _catalog) : null;
            HatFitMap fit;
            if (fitField != null)
            {
                if (_fitField == null && shape == (_resolved.MapSource ?? _resolved)) { _fitField = fitField; _fitMap = UploadFit(FitSlots, fitField, _fitMap); }
                fit = ReferenceEquals(fitField, _fitField) ? _fitMap : _tuckFit = UploadFit(TuckFitSlots, fitField, _tuckFit);
                fit.Yield = new HatYield { Clearance = HatHairReaction.HatClearance, Soft = HatHairReaction.HatSoft, Extra = HatHairReaction.HatExtra, ExtraOver = HatHairReaction.HatExtraOver };
            }
            else fit = NoFit();
            var move = (float4x4)HatStylePlacement.RigMatrix(shape.HatStyle, field.Pivot);
            if (!ReferenceEquals(_tuckMeshKey, field.Made))
            {
                _tuckMesh?.Dispose();
                _tuckMesh = field.Meshes.ForLevel(shape, _catalog, field, _group.LevelIndex).CreateWrappingMesh();
                _tuckMeshKey = field.Made;
            }
            var drawn = HatRigMove(shape, field.Pivot);
            if (fitField != null) drawn *= fitField.HatToRig.inverse;
            var meshReady = HatTuckWornLimit.Schedule(_tuckMesh.Drawn, ref _tuckWorn, _tuckMesh.Place(fit, drawn, field.Pivot, fitField != null), _tuckWornRead);
            _tuckHat = new HatTuckTransport
            {
                Fabric = _tuckMesh.Drawn,
                Made = _tuckMade, Covered = _tuckCovered, Bounds = _tuckBounds, Fit = fit, Fitted = fitField != null, Move = move, WornLimit = _tuckWorn, Pivot = field.Pivot,
                Width = DirectionGrid.Width, Height = DirectionGrid.Height
            };
            _tuckBounded = meshReady;
            if (!tuckBounds.CopyTo(_tuckBounds))
            {
                Upload("tuckSamples", ref _tuckSamples, field.Samples);
                var boundsReady = tuckBounds.Calculate(new HatTuckBoundsJob { Fit = fit, Fitted = fitField != null, Move = move, Pivot = field.Pivot,
                    Samples = _tuckSamples.Reinterpret<float3>(), Made = _tuckMade, Width = DirectionGrid.Width, Height = DirectionGrid.Height,
                    MadeAxis = field.Axis, Bounds = _tuckBounds });
                _tuckBounded = JobHandle.CombineDependencies(boundsReady, meshReady);
            }
        }

        // (HatFit): the worn hat's parts are moved to where the fit puts them, and hair pressed under the hat
        // reads the same fit. The hat's place in the rig is found as the hat style finds it.
        private void PrepareHatFit(PartWork part)
        {
            if (!_resolved.HatFits) return;
            bool hat = _catalog.Parts[part.PartIndex].DefinitionId == _resolved.HatDefinitionId;
            if (!hat && !part.Reacts) return;
            // A drag preview (CharacterAssembly.DragPreview) reads the maps of the shape last built in full.
            var field = HatFit.FieldFor(_resolved.MapSource ?? _resolved, _catalog);
            if (field == null) return;
            if (hat)
            {
                if (part.Head < 0) return;
                part.Fits = true;
            }
            if (_fitField == null)
            {
                _fitField = field;
                _fitMap = UploadFit(FitSlots, field, _fitMap);
            }
        }

        static readonly string[] FitSlots = { "fitWear", "fitFirstHit", "fitRigid", "fitSkull", "fitLength", "fitAzimuth", "fitScalp" };
        static readonly string[] TuckFitSlots = { "tuckFitWear", "tuckFitFirstHit", "tuckFitRigid", "tuckFitSkull", "tuckFitLength", "tuckFitAzimuth", "tuckFitScalp" };

        private HatFitMap UploadFit(string[] slots, HatFit.Field field, HatFitMap held)
        {
            var next = field.Settings;
            next.Wear = held.Wear; next.FirstHit = held.FirstHit; next.RigidZone = held.RigidZone;
            next.Skull = held.Skull; next.LengthOfAzimuth = held.LengthOfAzimuth; next.AzimuthOfLength = held.AzimuthOfLength;
            Upload(slots[0], ref next.Wear, field.Wear); Upload(slots[1], ref next.FirstHit, field.FirstHit); Upload(slots[2], ref next.RigidZone, field.RigidZone);
            Upload(slots[3], ref next.Skull, field.Skull); Upload(slots[4], ref next.LengthOfAzimuth, field.LengthOfAzimuth); Upload(slots[5], ref next.AzimuthOfLength, field.AzimuthOfLength);
            next.Scalp = held.Scalp; Upload(slots[6], ref next.Scalp, field.Scalp);
            return next;
        }

        // (HatHairReaction): a hair part under the worn hat is pressed to the head's side of the hat before it
        // is copied into the mesh. Its place in the rig is found the way the hat's is: the head bone's rest pose and the
        // part's own bind pose for that bone.
        private void PrepareHairReaction(PartWork part)
        {
            if (!_resolved.HairReacts) return;
            var entry = _catalog.Parts[part.PartIndex];
            bool hair = entry.Category == (int)PartCategory.Hair, hat = !hair && entry.DefinitionId == _resolved.HatDefinitionId;
            if (!hair && !hat) return;
            // A drag preview (CharacterAssembly.DragPreview) reads the maps of the shape last built in full.
            var source = _resolved.MapSource ?? _resolved;
            var roofField = _directional && (!UsesDirectionalRoof || Contact() != null) ? HatHairReaction.RoofFieldFor(source, _catalog, _group.LevelIndex) : null;
            var field = roofField ?? HatHairReaction.FieldFor(source, _catalog, _group.LevelIndex);
            if (field == null) return;
            var body = _catalog.BodyAssets[_resolved.BodyIndex];
            int head = part.Head;
            if (head < 0) return;
            if (_reactionField == null)
            {
                _reactionField = field;
                if (roofField == null)
                {
                    if (field.NativeRaw.IsCreated && field.NativePress.IsCreated)
                    {
                        _pressIn = field.NativePress; _hatRawIn = field.NativeRaw; _hatHardIn = field.NativeHard;
                    }
                    else
                    {
                        Upload("press", ref _press, field.Press, field.Version);
                        Upload("hatRaw", ref _hatRaw, field.HatRaw, field.Version);
                        Upload("hatHard", ref _hatHard, field.HatHard, field.Version);
                        _pressIn = _press; _hatRawIn = _hatRaw; _hatHardIn = _hatHard;
                    }
                    Upload("hatOver", ref _hatOver, field.Over != null && HatHairReaction.LabBrim == 1 ? field.Over : Array.Empty<float>());
                    Upload("hatRim", ref _hatRim, field.Rim != null && HatHairReaction.LabRim == 0 ? field.Rim : Array.Empty<float>());
                    Upload("hatRimUnder", ref _hatRimUnder, field.RimUnder != null && HatHairReaction.LabRim == 0 && HatHairReaction.LabBand == 0 ? field.RimUnder : Array.Empty<float>(), field.Version);
                    Upload("hairTop", ref _hairTop, field.HairTop);
                }
                Upload("scalp", ref _scalp, field.Scalp);
                Upload("skull", ref _skull, field.Skull);
            }
            // The worn hat yields to the head; nothing more to prepare for it.
            if (hat) { part.Clears = true; return; }
            part.Contacts = _directional && Contact() != null;
            // Keys kept live (cloth hair's farther levels, BakedUnderCloth): the pressing is worked out on the shape they give
            // at the character's values, and the key's own offsets are left as they are. Baked keys are in the positions already.
            var liveValues = new List<float>();
            foreach (var channel in part.Geometry.Channels)
                if (!Excluded(channel) && KeepLive(part.Segment, part.Asset, channel) && channel.HasNonEmptyFrame) liveValues.Add(_resolved.MorphValue(channel.MorphIndex));
            bool sameOffsets = part.ReactionOffsets.IsCreated && part.OffsetValues != null && part.OffsetValues.Length == liveValues.Count;
            for (int i = 0; sameOffsets && i < liveValues.Count; i++) sameOffsets = BitConverter.SingleToInt32Bits(part.OffsetValues[i]) == BitConverter.SingleToInt32Bits(liveValues[i]);
            if (!sameOffsets) MakeReactionOffsets(part);
            part.OffsetValues = liveValues.ToArray();
            PrepareReactionRest(part, body, head, field);
        }

        private void MakeReactionOffsets(PartWork part)
        {
            Vector3[] offsets = null;
            foreach (var channel in part.Geometry.Channels)
            {
                if (Excluded(channel) || !KeepLive(part.Segment, part.Asset, channel) || !channel.HasNonEmptyFrame) continue;
                float value = _resolved.MorphValue(channel.MorphIndex);
                if (value == 0f) continue;
                var frames = part.View.ChannelFrames[channel.MeshChannelIndex];
                var coefficients = new float[frames.Count];
                StableMorphSampler.SampleCoefficients(value, channel.FrameWeights, coefficients);
                for (int f = 0; f < frames.Count; f++)
                {
                    if (coefficients[f] == 0f) continue;
                    offsets ??= new Vector3[part.View.Positions.Length];
                    var frame = frames[f];
                    for (int sample = 0; sample < frame.Count; sample++) offsets[frame.Vertices[sample]] += frame.DeltaPositions[sample] * coefficients[f];
                }
            }
            var offsetVectors = offsets ?? Array.Empty<Vector3>();
            if (!part.ReactionOffsets.IsCreated || part.ReactionOffsets.Length != offsetVectors.Length)
            {
                if (part.ReactionOffsets.IsCreated) part.ReactionOffsets.Dispose();
                part.ReactionOffsets = new NativeArray<float3>(offsetVectors.Length, Allocator.Persistent);
            }
            for (int i = 0; i < offsetVectors.Length; i++) part.ReactionOffsets[i] = offsetVectors[i];
        }

        private void PrepareReactionRest(PartWork part, CompiledBody body, int head, HatHairReaction.Field field)
        {
            // Held hair follows the head bone: its place in the group's bone list (added when no vertex of the part
            // uses the head yet).
            if (!part.ReactionHold.IsCreated) part.ReactionHold = new NativeArray<float>(part.DropWeights ? 0 : part.View.Positions.Length, Allocator.Persistent);
            if (!part.DropWeights) part.HeadOutputBone = HeadBinding(part, body, head);
            part.SurfaceTriangles = part.View.Indices.IsCreated && part.View.Indices.Length % 3 == 0
                && Array.TrueForAll(part.View.SubmeshTopologies, topology => topology == MeshTopology.Triangles);
            if (!part.ReactionBefore.IsCreated) part.ReactionBefore = new NativeArray<float3>(part.SurfaceTriangles ? part.View.Positions.Length : 0, Allocator.Persistent);
            part.Reacts = true;
            if (HatStyleRuntime.Enabled && !part.Contacts && part.SurfaceTriangles && !part.SolveRest.IsCreated) PrepareSolve(part);
            // Pieces that stand off the head (a tail, a braid, a bun) are left as made: decided at the top level and
            // carried to this level's points (HatHairReaction.FreeFor).
            if (part.SurfaceTriangles)
            {
                // A drag preview reads the top level's answer of the shape last built in full, as it reads the maps (no
                // new answer per drag step). Lower levels stay on the shape shown: their answer is carried from this
                // level's own points and kept under the shape's key.
                var freeSource = _group.LevelIndex == 0 ? _resolved.MapSource ?? _resolved : _resolved;
                var free = HatHairReaction.FreeFor(freeSource, _catalog, field, part.PartIndex, _group.LevelIndex, part.View.Positions.Length,
                    () =>
                    {
                        var rigPoints = new Vector3[part.View.Positions.Length];
                        for (int v = 0; v < rigPoints.Length; v++) rigPoints[v] = part.SourceToRig.MultiplyPoint3x4(part.View.Positions[v]);
                        return (rigPoints, part.View.Indices.ToArray());
                    });
                if (free != null)
                {
                    CopyNative(ref part.ReactionFree, free.Free);
                    // Per free group: hidden by the hat, or slid out from under it (decided once per hat style step).
                    var cases = free.Group != null && free.Group.Length == free.Free.Length ? HatHairReaction.PiecesFor(_resolved, _catalog, part.PartIndex) : null;
                    part.PieceSlab = cases?.Slab;
                    bool fits = cases != null && cases.Press.Length == free.Groups;
                    CopyNative(ref part.ReactionGroup, fits ? free.Group : Array.Empty<int>());
                    CopyNative(ref part.GroupPress, fits ? cases.Press : Array.Empty<float>());
                    int shifts = fits ? cases.Shift.Length : 0;
                    if (!part.GroupShift.IsCreated || part.GroupShift.Length != shifts)
                    {
                        if (part.GroupShift.IsCreated) part.GroupShift.Dispose();
                        part.GroupShift = new NativeArray<float3>(shifts, Allocator.Persistent);
                    }
                    for (int i = 0; i < shifts; i++) part.GroupShift[i] = cases.Shift[i];
                    var turns = new quaternion[fits ? cases.Turn.Length : 0];
                    for (int g = 0; g < turns.Length; g++) turns[g] = cases.Turn[g];
                    CopyNative(ref part.GroupTurn, turns);
                    // A hanging piece on its way to its low place is moved before the press; what of it then lies under the
                    // hat is pressed like lying hair (HatHairReaction.LowUnder), the rest is left as moved.
                    var lowGroups = fits && cases.Low != null && cases.Low.Length == free.Groups ? cases.Low : null;
                    CopyNative(ref part.GroupLow, lowGroups ?? Array.Empty<byte>());
                    if (lowGroups != null && Array.IndexOf(lowGroups, (byte)1) >= 0)
                    {
                        var underField = HatHairReaction.FieldFor(_resolved.MapSource ?? _resolved, _catalog, 0);
                        int under = HatHairReaction.LowUnder(underField, part.SourceToRig, part.View.Positions, part.ReactionFree, part.ReactionGroup, part.GroupLow, part.GroupShift, part.GroupTurn);
                        HatHairReaction.LabPieceNotes?.Add("L" + _group.LevelIndex + ":lowunder" + under);
                    }
                    // Measuring: what this level carries (free points, and of them how many have a group).
                    if (HatHairReaction.LabPieceNotes != null)
                    {
                        int count = 0, grouped = 0;
                        for (int v = 0; v < free.Free.Length; v++) { if (free.Free[v] > 0f) count++; if (free.Free[v] > 0f && free.Group != null && free.Group[v] >= 0) grouped++; }
                        HatHairReaction.LabPieceNotes.Add("L" + _group.LevelIndex + ":" + _catalog.Parts[part.PartIndex].DefinitionId + ":free" + count + "/" + free.Free.Length + ":grouped" + grouped + ":cases" + (fits ? "yes" : "no"));
                    }
                }
            }
        }

        private static void PrepareSolve(PartWork part)
        {
            int count = part.View.Positions.Length, triangles = part.View.Indices.Length / 3;
            part.SolveRest = new NativeArray<float3>(count, Allocator.Persistent);
            part.SolveDirection = new NativeArray<float3>(count, Allocator.Persistent);
            part.SolveAt = new NativeArray<DirectionLookup>(count, Allocator.Persistent);
            part.SolveCoarse = new NativeArray<DirectionLookup>(count, Allocator.Persistent);
            part.SolvePlace = new NativeArray<float3>(5, Allocator.Persistent);
            for (int i = 0; i < 5; i++) part.SolvePlace[i] = new float3(float.NaN);
            part.RayStart = new NativeArray<int>(triangles + 1, Allocator.Persistent);
            int rays = 0;
            for (int t = 0; t < triangles; t++)
            {
                part.RayStart[t] = rays;
                Vector3 a = part.SourceToRig.MultiplyPoint3x4(part.View.Positions[part.View.Indices[t * 3]]);
                Vector3 b = part.SourceToRig.MultiplyPoint3x4(part.View.Positions[part.View.Indices[t * 3 + 1]]);
                Vector3 c = part.SourceToRig.MultiplyPoint3x4(part.View.Positions[part.View.Indices[t * 3 + 2]]);
                float longest = Mathf.Max(Vector3.Distance(a, b), Mathf.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                int steps = Mathf.Clamp(Mathf.CeilToInt(longest / HatHairReaction.SurfaceStep), 1, SolveSteps);
                rays += (steps + 1) * (steps + 2) / 2;
            }
            part.RayStart[triangles] = rays;
            part.RayShare = new NativeArray<float3>(rays, Allocator.Persistent);
            part.RayAt = new NativeArray<DirectionLookup>(rays, Allocator.Persistent);
        }

        private const int SolveSteps = 8;

        // The part's matrix plus the hat style (just the matrix for every part but the worn hat's). The hat's vertices are
        // moved in rig space at bind time: the head bone's rest pose in the body's rig shell and the hat's own bind pose
        // for that bone tell where the hat's vertex space sits in the rig, whatever axes or units the hat was authored in.
        private Matrix4x4 HatPlacement(int partIndex, MeshSourceView view, int[] compiledBoneMap, Matrix4x4 matrix)
        {
            if (_resolved.GlassesDownFor(_catalog.Parts[partIndex].DefinitionId) > 0f) return GlassesPlacementFor(view, compiledBoneMap, matrix);
            var style = _resolved.HatStyleFor(_catalog.Parts[partIndex].DefinitionId);
            bool back = _resolved.HatBack130 && _catalog.Parts[partIndex].DefinitionId == _resolved.HatDefinitionId;
            if (style.IsDefault && !back) return matrix;
            if (!PlacementFrame(partIndex, view, compiledBoneMap, matrix, out var toRig, out var fromRig, out var pivot)) return matrix;
            if (back)
            {
                var move = HatStylePlacement.Back130(_resolved.HatDefinitionId, pivot);
                if (!style.IsDefault) move = HatStylePlacement.RigMatrix(style, pivot) * move;
                return fromRig * move * toRig * matrix;
            }
            return fromRig * HatStylePlacement.RigMatrix(style, pivot) * toRig * matrix;
        }

        private readonly Dictionary<int, HeadPlacement> _placementFrames = new Dictionary<int, HeadPlacement>();
        private int _placementBody = -1;
        private string _placementHat, _placementBodyId;

        private bool PlacementFrame(int partIndex, MeshSourceView view, int[] compiledBoneMap, Matrix4x4 matrix, out Matrix4x4 toRig, out Matrix4x4 fromRig, out Vector3 pivot)
        {
            bool samePlacement = _placementBody == _resolved.BodyIndex && _placementHat == _resolved.HatDefinitionId && _placementBodyId == _resolved.BodyDefinitionId;
            if (!samePlacement)
            {
                _placementFrames.Clear();
                _placementBody = _resolved.BodyIndex;
                _placementHat = _resolved.HatDefinitionId;
                _placementBodyId = _resolved.BodyDefinitionId;
            }
            if (!_placementFrames.TryGetValue(partIndex, out var frame))
            {
                var body = _catalog.BodyAssets[_resolved.BodyIndex];
                int head = body.HeadIndex < 0 ? -1 : Array.IndexOf(compiledBoneMap, body.HeadIndex);
                if (head < 0 || head >= view.Bindposes.Length || !HatStylePlacement.TryHeadRest(body, out var headRest)) { toRig = fromRig = default; pivot = default; return false; }
                var rig = headRest * view.Bindposes[head] * matrix.inverse;
                var profile = HatProfiles.For(_resolved.HatDefinitionId);
                var headPivot = HatStylePlacement.Pivot(_resolved.BodyDefinitionId, headRest.MultiplyPoint3x4(Vector3.zero), profile);
                frame = new HeadPlacement(rig, headPivot);
                _placementFrames[partIndex] = frame;
            }
            toRig = frame.ToRig;
            fromRig = frame.FromRig;
            pivot = frame.Pivot;
            return true;
        }

        // (GlassesPlacement): the worn glasses lowered down the nose, moved in rig space at bind time like a
        // styled hat (they are weighted to the head bone only). The move is worked out once from the top level's meshes,
        // so every level and every export gets the same one.
        private Matrix4x4 GlassesPlacementFor(MeshSourceView view, int[] compiledBoneMap, Matrix4x4 matrix)
        {
            var body = _catalog.BodyAssets[_resolved.BodyIndex];
            int head = body.HeadIndex < 0 ? -1 : Array.IndexOf(compiledBoneMap, body.HeadIndex);
            return GlassesPlacementFor(body, view, head, matrix, GlassesPlacement.RigMatrix(_resolved, _catalog));
        }

        static Matrix4x4 GlassesPlacementFor(CompiledBody body, MeshSourceView view, int head, Matrix4x4 matrix, Matrix4x4 move)
        {
            if (move == Matrix4x4.identity || head < 0 || head >= view.Bindposes.Length || !HatStylePlacement.TryHeadRest(body, out var headRest)) return matrix;
            var toRig = headRest * view.Bindposes[head] * matrix.inverse;
            return toRig.inverse * move * toRig * matrix;
        }

        internal bool TryPlaceLensVertices(Matrix4x4 move, Vector3[] output)
        {
            var body = _catalog.BodyAssets[_resolved.BodyIndex];
            bool found = false;
            foreach (var part in _parts)
            {
                if (_catalog.Parts[part.PartIndex].DefinitionId != _resolved.GlassesDefinitionId) continue;
                if (part.Basis == null || part.EnvelopeFrames.Length != 0) return false;
                part.Basis.Fence.Complete();
                var positions = part.Basis.Positions;
                float4x4 matrix = GlassesPlacementFor(body, part.View, part.Head, part.Matrix, move);
                for (int c = 0; c < part.CopyCount; c++) output[part.FirstCopy + c] = math.transform(matrix, positions[part.CopySources[c]]);
                found = true;
            }
            return found;
        }

        private void AllocateOutputs()
        {

            _uvStride = _hasColors ? 4 : 0;
            foreach (int dimension in _dimensions) _uvStride += dimension;
            _uvDimensions = new NativeArray<int>(_dimensions, Allocator.Persistent);
            _positions = new NativeArray<float3>(_vertexCount, Allocator.Persistent);
            _extents = new NativeArray<float3>(_vertexCount, Allocator.Persistent);
            _normals = new NativeArray<float3>(_vertexCount, Allocator.Persistent);
            _tangents = new NativeArray<float4>(_vertexCount, Allocator.Persistent);
            _uvs = new NativeArray<float>(_vertexCount * _uvStride, Allocator.Persistent);
            _counts = new NativeArray<byte>(_vertexCount, Allocator.Persistent);
            _weights = new NativeArray<BoneWeight1>(_weightCount, Allocator.Persistent);
            // Allocate during preparation to avoid allocator contention immediately after
            // worker completion, when mesh publication must fit the streaming budget.
            _scratchPositions = new Vector3[_vertexCount];
            _scratchNormals = new Vector3[_vertexCount];
            _scratchTangents = new Vector3[_vertexCount];
        }

        private bool TuckRestChanged(PartWork part)
        {
            if (!part.TuckRest.IsCreated)
            {
                int count = HatStyleRuntime.Enabled ? part.Positions.Length : 0;
                part.TuckRest = new NativeArray<float3>(count, Allocator.Persistent);
                part.TuckDirection = new NativeArray<float3>(count, Allocator.Persistent);
                part.TuckRadius = new NativeArray<float>(count, Allocator.Persistent);
                part.TuckExtra = new NativeArray<float>(count, Allocator.Persistent);
                part.TuckAngle = new NativeArray<float>(count, Allocator.Persistent);
                part.TuckReaching = new NativeArray<float>(count, Allocator.Persistent);
                part.TuckInside = new NativeArray<float>(count, Allocator.Persistent);
                part.TuckPlace = null;
            }
            var place = new TuckPlacement(part.SourceToRig, _tuckField.Pivot, _tuckField.Made, _tuckField.Scalp);
            bool changed = part.TuckPlace == null || !part.TuckPlace.Value.Matches(place);
            part.TuckPlace = place;
            return changed;
        }

        private void ScheduleOutput(PartWork part, ref HatTuckBoundsJob.Batch tuckBounds)
        {
            bool merged = part.Segment.Kind == SegmentKind.MergedOpaque;
            bool liveKept = _updating && !part.Moved && part.Basis != null;
            bool resetTuck = part.Tucks && TuckRestChanged(part);
            if (liveKept && part.Tucks && !resetTuck && part.TuckRest.Length == part.Positions.Length && !part.Reacts && !part.Fits && !part.Clears && !part.RestoreWeights)
            {
                _fence = new RestyleTuckedCopiesJob
                {
                    Hat = _tuckHat, Rest = part.TuckRest, Radius = part.TuckRadius, Direction = part.TuckDirection, Extra = part.TuckExtra, Angle = part.TuckAngle,
                    Reaching = part.TuckReaching, Inside = part.TuckInside, RigToSource = part.SourceToRig.inverse, Matrix = part.PositionMatrix,
                    Copies = part.CopySources, First = part.FirstCopy, Output = _positions, Packed = _writer.Vertices, Changes = _vertexChanges
                }.Schedule(JobHandle.CombineDependencies(_fence, _tuckBounded));
                return;
            }

            JobHandle bake = part.Adapted ? default
                : part.Basis != null
                ? new RestoreGeometryBasisJob { SourcePositions = part.Basis.Positions, SourceNormals = part.Basis.Normals, SourceTangents = part.Basis.Tangents,
                    Positions = part.Positions, Normals = part.Normals, Tangents = part.Tangents, Extents = part.Extents, KeepExtents = liveKept }.Schedule(part.Basis.Fence)
                : new BakeStableMorphsJob { Deltas = part.View.MorphSamples, Frames = part.StableFrames, Positions = part.Positions, Normals = part.Normals, Tangents = part.Tangents }.Schedule();
            if (part.Tucks)
                bake = new HatSkinTuckJob
                {
                    Positions = part.Positions, Hat = _tuckHat, Scalp = _tuckScalp, MadeAxis = _tuckField.Axis, SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse,
                    Reset = resetTuck, Rest = part.TuckRest, Direction = part.TuckDirection, Radius = part.TuckRadius, Extra = part.TuckExtra,
                    Angle = part.TuckAngle, Reaching = part.TuckReaching, Inside = part.TuckInside
                }.Schedule(JobHandle.CombineDependencies(bake, _tuckBounded));
            // How the worn hat yields to the head: the hat is moved by it, and the hair under it reads where it ends up.
            var hatRoom = HatHairReaction.RoomFor(_group.LevelIndex);
            var hatYield = hatRoom.Yield;
            // The fit as this level's jobs read it: the lift out of the head grows per level, as before.
            var fit = _fitMap;
            fit.Yield = hatYield;
            // Everything the hair asks about the hat goes through the frame its maps are measured in (the hat as made,
            // or as worn for a fitted hat: HatHairReaction.Field.Frame).
            var hatFrame = _reactionField != null ? HatFrame.From(_reactionField.Frame) : default;
            // Hair under a brim or visor (HatOverhead): the hat seen from above, in its as-made frame.
            var overhead = _reactionField != null
                ? new HatOverhead { Map = _hatOver, ToMade = (float4x4)_reactionField.RigToHat, Pivot = _reactionField.Pivot }
                : default;
            // Hair below the hat's rim is out through its opening (HatRim), in the hat's as-made frame.
            var rim = _reactionField != null
                ? new HatRim { Heights = _hatRim, Under = _hatRimUnder, ToMade = (float4x4)_reactionField.RigToHat, Pivot = _reactionField.Pivot, ToAxis = (quaternion)Quaternion.Inverse(HatHairReaction.RimAxis) }
                : default;
            if (part.Reacts && part.GroupLow.IsCreated && part.GroupLow.Length > 0)
                bake = new HatHairLowJob
                {
                    Positions = part.Positions, Normals = part.Normals, Tangents = part.Tangents, Group = part.ReactionGroup, GroupLow = part.GroupLow,
                    GroupShift = part.GroupShift, GroupTurn = part.GroupTurn, LiveOffsets = part.ReactionOffsets,
                    SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse, Pivot = _reactionField.Pivot
                }.Schedule(bake);
            bool contact = part.Reacts && part.Contacts;
            bool finePasses = !(_resolved.HatMapsFromTop && _group.LevelIndex > 0) || CharacterAssembly.HatStylePreviewFinePasses;
            bool layers = contact && part.SurfaceTriangles && _fitField != null && HatHairReaction.LabSkin == 0 && finePasses;
            bool freeFirst = contact && part.ReactionFree.IsCreated && part.ReactionFree.Length == part.Positions.Length && part.ReactionBefore.Length == part.Positions.Length;
            if (contact && !layers && !freeFirst) bake = ScheduleContact(part, bake, fit, false);
            bool solve = part.Reacts && !contact && part.SolveRest.IsCreated && _reactionField.Frame.Equals(Matrix4x4.identity) && HatHairReaction.LabBrim == 0
                && !(_resolved.HatMapsFromTop && _group.LevelIndex > 0);
            bool skinLast = solve && _group.LevelIndex < SkinLastLevels;
            if (solve)
                bake = new HatHairSolveJob
                {
                    Positions = part.Positions, LiveOffsets = part.ReactionOffsets, Indices = part.View.Indices, Weld = SkinWeld(part), Press = _pressIn, HatRaw = _hatRawIn, HatHard = _hatHardIn,
                    Scalp = _scalp, Skull = _skull, HairTop = _hairTop, SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse, Room = hatRoom, Rim = rim,
                    Pivot = _reactionField.Pivot, Keep = HatHairReaction.Keep, MinLayer = HatHairReaction.MinLayer, Shell = HatHairReaction.HairShell,
                    Open = DirectionGrid.Open * 0.5f, HeldOver = HatHairReaction.HeldOver, FloorLift = HatHairReaction.LabFloor, Margin = HatHairReaction.SurfaceMargin,
                    Layer = HatHairReaction.SkinLayer, Feature = HatHairReaction.SkinFeature, FeatureSoft = HatHairReaction.SkinFeatureSoft,
                    Width = DirectionGrid.Width, Height = DirectionGrid.Height, PressWidth = HatHairReaction.PressWidth, PressHeight = HatHairReaction.PressHeight,
                    OnlyCovered = HatHairReaction.LabEdgePush == 0, Surface = HatHairReaction.LabSurface == 0, Skin = HatHairReaction.LabSkin == 0,
                    Hold = part.ReactionHold, Before = part.ReactionBefore, Rest = part.SolveRest, Direction = part.SolveDirection, RestPlace = part.SolvePlace,
                    At = part.SolveAt, Coarse = part.SolveCoarse, RayStart = part.RayStart, RayShare = part.RayShare, RayAt = part.RayAt
                }.Schedule(bake);
            if (part.Reacts && !contact && !solve)
                bake = new HatHairReactionJob
                {
                    Positions = part.Positions, LiveOffsets = part.ReactionOffsets, Press = _pressIn, HatRaw = _hatRawIn, Scalp = _scalp, Skull = _skull, HairTop = _hairTop,
                    SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse, Frame = hatFrame, Room = hatRoom, Pivot = _reactionField.Pivot,
                    Keep = HatHairReaction.Keep, MinLayer = HatHairReaction.MinLayer, Shell = HatHairReaction.HairShell, Open = DirectionGrid.Open * 0.5f, Width = DirectionGrid.Width, Height = DirectionGrid.Height,
                    PressWidth = HatHairReaction.PressWidth, PressHeight = HatHairReaction.PressHeight,
                    Hold = part.ReactionHold, HeldOver = HatHairReaction.HeldOver, Before = part.ReactionBefore, Overhead = overhead, Rim = rim,
                    FloorLift = HatHairReaction.LabFloor
                }.Schedule(bake);
            // A hat style drag preview's lower levels (ResolvedCharacter.HatMapsFromTop) leave out the surface pass and the
            // skin guard: fine corrections a distant level does not show, redone in the full build when the drag settles.
            if (part.Reacts && !contact && !solve && part.SurfaceTriangles && HatHairReaction.LabSurface == 0 && finePasses)
                bake = new HatHairSurfaceJob
                {
                    Positions = part.Positions, LiveOffsets = part.ReactionOffsets, Indices = part.View.Indices, HatHard = _hatHardIn, Scalp = _scalp, Skull = _skull,
                    SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse, Frame = hatFrame, Pivot = _reactionField.Pivot,
                    Margin = HatHairReaction.SurfaceMargin, MinLayer = HatHairReaction.MinLayer, Step = HatHairReaction.SurfaceStep, Open = DirectionGrid.Open * 0.5f,
                    Rounds = HatHairReaction.SurfaceRounds, Width = DirectionGrid.Width, Height = DirectionGrid.Height, Hold = part.ReactionHold, HeldOver = HatHairReaction.HeldOver,
                    Overhead = overhead, Rim = rim, OnlyCovered = HatHairReaction.LabEdgePush == 0
                }.Schedule(bake);
            bool skin = part.Reacts && (!solve || skinLast) && part.SurfaceTriangles && HatHairReaction.LabSkin == 0 && finePasses;
            if (skin && !contact) bake = GuardHairSkin(part, bake, false, ref tuckBounds, skinLast);
            if (part.Reacts && part.ReactionFree.IsCreated)
                bake = new HatHairFreeJob
                {
                    Positions = part.Positions, Before = part.ReactionBefore, Free = part.ReactionFree, Hold = part.ReactionHold, Group = part.ReactionGroup,
                    GroupPress = part.GroupPress, GroupShift = part.GroupShift, GroupTurn = part.GroupTurn, GroupLow = part.GroupLow, LiveOffsets = part.ReactionOffsets,
                    SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse, Pivot = _reactionField.Pivot, BeforeContact = freeFirst
                }.Schedule(bake);
            if (freeFirst && !layers) bake = ScheduleContact(part, bake, fit, true);
            if (skin && contact) bake = GuardHairSkin(part, bake, freeFirst, ref tuckBounds);
            if (part.Reacts && part.SurfaceTriangles)
                bake = new HatHairNormalsJob { Before = part.ReactionBefore, After = part.Positions, Indices = part.View.Indices, Normals = part.Normals, Tangents = part.Tangents }.Schedule(bake);
            if (part.Fits)
            {
                // The hat style's matrix is applied afterwards as always (PositionMatrix), so each vertex is stored where
                // that matrix carries it to its fitted place.
                var worn = (float4x4)(_fitField.HatToRig * part.SourceToRig);
                float unit = ((Vector3)part.SourceToRig.GetColumn(0)).magnitude;
                if (!part.FitBefore.IsCreated) part.FitBefore = new NativeArray<float3>(HatStyleRuntime.Enabled ? part.View.Positions.Length : 0, Allocator.Persistent);
                bake = new HatFitJob
                {
                    Positions = part.Positions, Normals = part.Normals, Tangents = part.Tangents, Map = fit, Before = part.FitBefore,
                    SourceToRig = (float4x4)part.SourceToRig, WornToSource = math.inverse(worn), Step = 0.0005f / Mathf.Max(unit, 1e-6f)
                }.Schedule(bake);
                if (part.FitBefore.Length > 0)
                    bake = new HatHairNormalsJob { Before = part.FitBefore, After = part.Positions, Indices = part.View.Indices, Normals = part.Normals, Tangents = part.Tangents }.Schedule(bake);
            }
            else if (part.Clears)
            {
                var worn = (float4x4)(_reactionField.HatToRig * part.SourceToRig);
                bake = new HatHeadClearanceJob
                {
                    Positions = part.Positions, Scalp = _skull, SourceToWorn = worn, WornToSource = math.inverse(worn), SourceToMade = (float4x4)part.SourceToRig, Pivot = _reactionField.Pivot,
                    Yield = hatYield, Width = DirectionGrid.Width, Height = DirectionGrid.Height
                }.Schedule(bake);
            }
            _fence = JobHandle.CombineDependencies(_fence, bake);
            if (!liveKept)
                _fence = JobHandle.CombineDependencies(_fence, new AccumulateLiveExtentsJob { Deltas = part.View.MorphSamples, Frames = part.EnvelopeFrames, Matrix = part.PositionMatrix, Extents = part.Extents }.Schedule(bake));
            if (!_updating) ScheduleCapture(part);
            if (!liveKept) AccumulateCaptureExtents(part);
            if (_updating)
                _fence = new RestyleVerticesJob
                {
                    SourcePositions = part.Positions, SourceNormals = part.Normals, SourceTangents = part.Tangents, SourceExtents = part.Extents,
                    CopySourceVertex = part.CopySources, CopyWeightStart = part.CopyWeightStarts, SourceWeightStarts = part.View.WeightStarts,
                    SourceBonesPerVertex = part.View.BonesPerVertex, SourceWeights = part.View.AllBoneWeights, BoneIndexMap = part.BoneMap,
                    PositionMatrix = part.PositionMatrix, NormalMatrix = part.PositionMatrix.inverse.transpose, FlipHandedness = part.Matrix.determinant < 0f,
                    RestoreWeights = part.RestoreWeights, DropWeights = part.DropWeights, OutputOffset = part.FirstCopy,
                    Positions = _positions, Normals = _normals, Tangents = _tangents, Extents = _extents, Weights = _weights, Changes = _vertexChanges, Vertices = _writer.Vertices
                }.Schedule(_fence);
            else _fence = new CopyVerticesJob
            {
                SourcePositions = part.Positions, SourceNormals = part.Normals, SourceTangents = part.Tangents,
                SourceUvs = part.View.Uvs, SourceColors = part.View.Colors, HasColors = _hasColors,
                BodySkinPositions = part.View.BodySkinPositions, BodySkinSurface = part.View.BodySkinSurface, BodySkinUvCode = part.Asset.BodySkinUvCode,
                SourceExtents = part.Extents, SourceWeightStarts = part.View.WeightStarts,
                SourceBonesPerVertex = part.View.BonesPerVertex, SourceWeights = part.View.AllBoneWeights,
                CopySourceVertex = part.CopySources, CopyWeightStart = part.CopyWeightStarts, RecordIds = part.CopyRecords,
                BoneIndexMap = part.BoneMap, RecordUvChannel = merged ? part.Asset.RecordUvSet : -1, DropWeights = part.DropWeights,
                PositionMatrix = part.PositionMatrix, NormalMatrix = part.PositionMatrix.inverse.transpose,
                FlipHandedness = part.Matrix.determinant < 0f, OutputOffset = part.FirstCopy,
                Positions = _positions, Extents = _extents, Normals = _normals, Tangents = _tangents, Uvs = _uvs, UvDimensions = _uvDimensions,
                UvStride = _uvStride, BonesPerVertex = _counts, Weights = _weights
            }.Schedule(part.CopyCount, 64, _fence);
            if ((part.Reacts || part.Adapted) && part.CanHoldWeights && part.ReactionHold.Length > 0)
                _fence = new HatHeldWeightsJob
                {
                    Hold = part.ReactionHold, CopySourceVertex = part.CopySources, CopyWeightStart = part.CopyWeightStarts,
                    SourceBonesPerVertex = part.View.BonesPerVertex, HeadBone = part.HeadOutputBone, Weights = _weights
                }.Schedule(_fence);
            if (!liveKept) ScheduleLiveFrames(part);
        }

        // The live frames (the envelope frames, in channel order) are computed together while the mesh is assembled, so
        // finishing the mesh needs no job round trip per frame. Each frame's output is bounded by its samples times the
        // copies a source vertex can have.
        private void ScheduleLiveFrames(PartWork part)
        {
            int frames = part.EnvelopeFrames.Length;
            if (frames == 0) return;
            if (_updating)
            {
                var update = new PrepareLiveFramesJob { Samples = part.View.MorphSamples, CopySources = part.CopySources, Frames = part.EnvelopeFrames,
                    Offsets = part.LiveOffsets, Matrix = part.PositionMatrix, NormalMatrix = part.PositionMatrix.inverse.transpose, Copies = part.LiveCopies,
                    Positions = part.LivePositions, Normals = part.LiveNormals, Tangents = part.LiveTangents, NonzeroCounts = part.LiveNonzero }.Schedule(frames, 1, _fence);
                _fence = JobHandle.CombineDependencies(_fence, update);
                return;
            }
            int copiesPerSource = Math.Max(1, part.RecordIds.Length);
            part.LiveOffsets = new NativeArray<int>(frames, Allocator.Persistent);
            int total = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                part.LiveOffsets[frame] = total;
                total += Math.Min(part.CopyCount, part.EnvelopeFrames[frame].Count * copiesPerSource);
            }
            part.LiveCopies = new NativeArray<int>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            part.LivePositions = new NativeArray<Vector3>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            part.LiveNormals = new NativeArray<Vector3>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            part.LiveTangents = new NativeArray<Vector3>(total, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            part.LiveNonzero = new NativeArray<int>(frames, Allocator.Persistent);
            var live = new PrepareLiveFramesJob { Samples = part.View.MorphSamples, CopySources = part.CopySources, Frames = part.EnvelopeFrames,
                Offsets = part.LiveOffsets, Matrix = part.PositionMatrix, NormalMatrix = part.PositionMatrix.inverse.transpose, Copies = part.LiveCopies,
                Positions = part.LivePositions, Normals = part.LiveNormals, Tangents = part.LiveTangents, NonzeroCounts = part.LiveNonzero }.Schedule(frames, 1, _fence);
            _fence = JobHandle.CombineDependencies(_fence, live);
        }

        private void PrepareCapture(PartWork part)
        {
            var capture = part.Capture;
            if (capture == null) return;
            var descriptors = new List<List<MorphFrameSample>>();
            var descriptorWeights = new List<float>();
            var descriptorIdentities = new List<DescriptorIdentity>();
            List<MorphFrameSample>[][] outputFrames = new List<MorphFrameSample>[FaceCaptureShapes.ArKitCount][];
            var outputWeights = new float[FaceCaptureShapes.ArKitCount][];
            foreach (var definition in capture.Outputs)
            {
                if (definition.Output < 0 || definition.Output >= FaceCaptureShapes.ArKitCount) continue;
                if (!BodyMatches(definition.BodyDefinitionId)) continue;
                List<MorphFrameSample>[] frames = new List<MorphFrameSample>[definition.FrameWeights.Length];
                for (int frame = 0; frame < frames.Length; frame++)
                {
                    var samples = new List<MorphFrameSample>();
                    foreach (var term in definition.Terms)
                    {
                        if (term.OutputFrame != frame) continue;
                        int channel = capture.IndexOf(term.Channel);
                        if (!BodyMatches(capture.Variant.Channels[channel].BodyDefinitionId)) continue;
                        int count = capture.FrameCount(channel, term.ChannelFrame);
                        if (count == 0) continue;
                        float coefficient = term.Coefficient(_resolved);
                        if (coefficient == 0f) continue;
                        samples.Add(new MorphFrameSample { Start = capture.FrameStart(channel, term.ChannelFrame), Count = count, Coefficient = coefficient });
                    }
                    frames[frame] = samples;
                }
                int output = definition.Output;
                float[] keys = definition.FrameWeights;
                if ((_resolved.BodyDefinitionId == "male" && HasMaleCaptureKeys((FaceCaptureShape)output, keys))
                    || (_resolved.BodyDefinitionId == "female" && FemaleCapturePose.HasCaptureKeys(output, keys)))
                {
                    // Speech mixes several visemes. It needs the original linear motion,
                    // since adding curved shapes before and after mixing gives different poses.
                    // Keep the extra motion and normals on a separate capture-only curve.
                    var linear = new List<MorphFrameSample>();
                    AddScaled(linear, frames[0], 100f / keys[0]);
                    for (int frame = 0; frame < frames.Length; frame++)
                    {
                        var extra = new List<MorphFrameSample>();
                        if (frame > 0)
                        {
                            extra.AddRange(frames[frame]);
                            AddScaled(extra, linear, -keys[frame] * .01f);
                        }
                        AddDescriptor(descriptors, descriptorWeights, descriptorIdentities, output, frame, keys, keys[frame], extra, true);
                    }
                    frames = new[] { linear };
                    keys = new[] { 100f };
                }
                outputFrames[output] = frames;
                outputWeights[output] = keys;
            }

            for (int output = 0; output < FaceCaptureShapes.ArKitCount; output++)
            {
                var frames = outputFrames[output];
                if (frames == null) continue;
                for (int frame = 0; frame < frames.Length; frame++)
                    AddDescriptor(descriptors, descriptorWeights, descriptorIdentities, output, frame, outputWeights[output], outputWeights[output][frame], frames[frame]);
            }

            var visemes = _resolved.FaceCapture;
            for (int viseme = 0; viseme < FaceCaptureShapes.VisemeCount; viseme++)
            {
                int output = FaceCaptureShapes.VisemeOutput((FaceCaptureViseme)viseme);
                var knots = VisemeKnots(viseme, visemes, outputWeights, outputFrames);
                if (knots.Count == 0)
                {
                    if (viseme != (int)FaceCaptureViseme.Sil) continue;
                    AddDescriptor(descriptors, descriptorWeights, descriptorIdentities, output, 0, new[] { 100f }, 100f, new List<MorphFrameSample>());
                    continue;
                }
                float[] visemeWeights = knots.ToArray();
                for (int frame = 0; frame < knots.Count; frame++)
                {
                    float knot = knots[frame];
                    var samples = new List<MorphFrameSample>();
                    for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
                    {
                        float table = visemes == null ? 0f : visemes.VisemeWeight(viseme, shape);
                        var frames = outputFrames[shape];
                        if (table == 0f || frames == null) continue;
                        var coefficients = new float[frames.Length];
                        StableMorphSampler.SampleCoefficients(knot, outputWeights[shape], coefficients);
                        for (int frameIndex = 0; frameIndex < frames.Length; frameIndex++)
                        {
                            if (coefficients[frameIndex] == 0f) continue;
                            foreach (var term in frames[frameIndex])
                                samples.Add(new MorphFrameSample { Start = term.Start, Count = term.Count, Coefficient = term.Coefficient * table * coefficients[frameIndex] });
                        }
                    }
                    AddDescriptor(descriptors, descriptorWeights, descriptorIdentities, output, frame, visemeWeights, knot, samples);
                }
            }

            var outputs = new List<int>();
            var corrections = new List<bool>();
            var firstDescriptor = new List<int>();
            var descriptorCount = new List<int>();
            for (int descriptor = 0; descriptor < descriptorIdentities.Count; descriptor++)
            {
                if (outputs.Count > 0 && outputs[outputs.Count - 1] == descriptorIdentities[descriptor].Output
                    && corrections[corrections.Count - 1] == descriptorIdentities[descriptor].Correction)
                {
                    descriptorCount[descriptorCount.Count - 1]++;
                    continue;
                }
                outputs.Add(descriptorIdentities[descriptor].Output);
                corrections.Add(descriptorIdentities[descriptor].Correction);
                firstDescriptor.Add(descriptor);
                descriptorCount.Add(1);
            }

            var terms = new List<MorphFrameSample>();
            var envelope = new List<MorphFrameSample>();
            part.CaptureTermStarts = new NativeArray<int>(descriptors.Count, Allocator.Persistent);
            part.CaptureTermCounts = new NativeArray<int>(descriptors.Count, Allocator.Persistent);
            for (int descriptor = 0; descriptor < descriptors.Count; descriptor++)
            {
                part.CaptureTermStarts[descriptor] = terms.Count;
                part.CaptureTermCounts[descriptor] = descriptors[descriptor].Count;
                foreach (var term in descriptors[descriptor])
                {
                    terms.Add(term);
                    envelope.Add(new MorphFrameSample { Start = term.Start, Count = term.Count, Coefficient = Mathf.Abs(term.Coefficient) });
                }
            }
            part.CaptureTerms = new NativeArray<MorphFrameSample>(terms.Count, Allocator.Persistent);
            for (int term = 0; term < terms.Count; term++) part.CaptureTerms[term] = terms[term];
            part.CaptureEnvelopeFrames = new NativeArray<MorphFrameSample>(envelope.Count, Allocator.Persistent);
            for (int frame = 0; frame < envelope.Count; frame++) part.CaptureEnvelopeFrames[frame] = envelope[frame];
            part.CaptureOutputs = outputs.ToArray();
            part.CaptureCorrections = corrections.ToArray();
            part.CaptureFirstDescriptor = firstDescriptor.ToArray();
            part.CaptureDescriptorCount = descriptorCount.ToArray();
            part.CaptureDescriptorWeight = descriptorWeights.ToArray();

            bool follows = _catalog.Parts[part.PartIndex].FaceRole == (int)FaceRole.Head;
            foreach (var definition in capture.Outputs)
                foreach (var term in definition.Terms) follows |= term.Channel.StartsWith("QFS.Follow.", StringComparison.Ordinal);
            if (follows && (outputs.Contains((int)FaceCaptureShape.EyeBlinkLeft) || outputs.Contains((int)FaceCaptureShape.EyeBlinkRight)))
            {
                part.BlinkCorrections = FaceCaptureClosedLids.ForPart(_catalog, _resolved, part.Asset, part.Geometry, _group.LevelIndex, capture);
                if (part.BlinkCorrections != null)
                {
                    var samples = new List<WeightedMorphDelta>();
                    var frames = new MorphFrameSample[2];
                    for (int side = 0; side < 2; side++)
                    {
                        int start = samples.Count;
                        for (int vertex = 0; vertex < part.BlinkCorrections[side].Length; vertex++)
                            if (part.BlinkCorrections[side][vertex] != Vector3.zero)
                                samples.Add(new WeightedMorphDelta { Vertex = vertex, Position = part.BlinkCorrections[side][vertex] });
                        frames[side] = new MorphFrameSample { Start = start, Count = samples.Count - start, Coefficient = 1f };
                    }
                    part.BlinkSamples = new NativeArray<WeightedMorphDelta>(samples.ToArray(), Allocator.Persistent);
                    part.BlinkEnvelope = new NativeArray<MorphFrameSample>(frames, Allocator.Persistent);
                }
            }

            int copiesPerSource = Math.Max(1, part.RecordIds.Length);
            part.CaptureCapacities = new int[descriptors.Count];
            for (int descriptor = 0; descriptor < descriptors.Count; descriptor++)
            {
                int samples = 0;
                foreach (var sample in descriptors[descriptor]) samples += sample.Count;
                part.CaptureCapacities[descriptor] = Math.Min(part.CopyCount, samples * copiesPerSource);
            }

            var interactions = new List<InteractionWork>();
            foreach (var interaction in capture.Interactions)
            {
                int channel = capture.IndexOf(interaction.Channel);
                if (channel < 0 || !BodyMatches(capture.Variant.Channels[channel].BodyDefinitionId)
                    || capture.FrameCount(channel, 0) == 0 || interactions.Exists(work => work.Payload && work.Channel == channel)) continue;
                interactions.Add(ResolveInteraction(part, channel, interaction));
            }
            AddCaptureCancellations(part, descriptors, descriptorIdentities, interactions);
            part.Interactions = interactions.ToArray();
        }

        // Only the male capture curves with an original linear first key.
        // The compiler appends the 200% sample for extrapolation.
        private static bool HasMaleCaptureKeys(FaceCaptureShape shape, float[] keys)
        {
            switch (shape)
            {
                case FaceCaptureShape.MouthUpperUpLeft:
                case FaceCaptureShape.MouthUpperUpRight:
                    return keys.Length == 4 && keys[0] == 32f && keys[1] == 72f && keys[2] == 100f && keys[3] == 200f;
                case FaceCaptureShape.JawOpen:
                    return keys.Length == 3 && keys[0] == 50f && keys[1] == 100f && keys[2] == 200f;
                case FaceCaptureShape.MouthShrugLower:
                    return keys.Length == 3 && keys[0] == 25f && keys[1] == 100f && keys[2] == 200f;
                default:
                    return false;
            }
        }

        private static void AddScaled(List<MorphFrameSample> into, List<MorphFrameSample> source, float scale)
        {
            foreach (var sample in source)
                into.Add(new MorphFrameSample { Start = sample.Start, Count = sample.Count, Coefficient = sample.Coefficient * scale });
        }

        private static void AddDescriptor(List<List<MorphFrameSample>> descriptors, List<float> weights,
            List<DescriptorIdentity> identities, int output, int frame, float[] frameWeights, float weight,
            List<MorphFrameSample> samples, bool correction = false)
        {
            descriptors.Add(samples);
            weights.Add(weight);
            identities.Add(new DescriptorIdentity(output, frame, frameWeights, correction));
        }

        private InteractionWork ResolveInteraction(PartWork part, int channel, CaptureLidInteraction interaction)
        {
            if (interaction.Side != (int)FaceCaptureInteractionSide.Left && interaction.Side != (int)FaceCaptureInteractionSide.Right)
                throw new InvalidOperationException(part.Asset.PartGuid + "/" + interaction.Channel + ": interaction side " + interaction.Side + " is not a lid side");
            if (interaction.DriverFrame < 0 || interaction.DriverFrame >= interaction.DriverFrameWeights.Length)
                throw new InvalidOperationException(part.Asset.PartGuid + "/" + interaction.Channel + ": driver frame " + interaction.DriverFrame + " is outside " + interaction.DriverChannel);
            var side = (FaceCaptureInteractionSide)interaction.Side;
            var capture = part.Capture;
            var frame = capture.Frame(channel, 0);
            string name = capture.Variant.Channels[channel].Name;
            if ((int)interaction.DriverDomain == (int)LiveDriverDomain.CaptureOutput)
            {
                if (interaction.DriverOutput < 0)
                    throw new InvalidOperationException(part.Asset.PartGuid + "/" + interaction.Channel + ": capture interaction has no driver output");
                return new InteractionWork(name, side, LiveDriverDomain.CaptureOutput, interaction.DriverOutput, -1, interaction.DriverFrame,
                    interaction.DriverFrameWeights, capture.MorphSamples, capture.FrameStart(channel, 0), frame.Count, frame.HasNormals, frame.HasTangents, channel, true);
            }
            foreach (var candidate in part.Geometry.Channels)
                if (!candidate.IsCapture && !Excluded(candidate) && candidate.MeshChannelIndex == interaction.DriverOutput)
                {
                    if (candidate.MorphIndex < 0)
                        throw new InvalidOperationException(part.Asset.PartGuid + "/" + interaction.Channel + ": interaction drives unbound channel " + interaction.DriverChannel);
                    return new InteractionWork(name, side, LiveDriverDomain.SourceMorph, candidate.MorphIndex, candidate.MeshChannelIndex,
                        interaction.DriverFrame, interaction.DriverFrameWeights, capture.MorphSamples, capture.FrameStart(channel, 0), frame.Count,
                        frame.HasNormals, frame.HasTangents, channel, true);
                }
            throw new InvalidOperationException(part.Asset.PartGuid + "/" + interaction.Channel + ": interaction drives missing channel " + interaction.DriverChannel);
        }

        private bool BodyMatches(string bodyDefinitionId) => string.IsNullOrEmpty(bodyDefinitionId)
            || string.Equals(bodyDefinitionId, _resolved.BodyDefinitionId, StringComparison.Ordinal);

        private void AddCaptureCancellations(PartWork part, List<List<MorphFrameSample>> descriptors,
            List<DescriptorIdentity> identities, List<InteractionWork> interactions)
        {
            if (descriptors.Count == 0) return;
            bool any = false;
            for (int descriptor = 0; descriptor < descriptors.Count && !any; descriptor++)
                any = IsCancelledOutput(identities[descriptor].Output) && descriptors[descriptor].Count > 0;
            if (!any) return;
            var capture = part.Capture;
            var support = LidSupport(part);
            var samples = new List<WeightedMorphDelta>();
            var envelope = new List<MorphFrameSample>();
            var pending = new List<InteractionWork>();
            int sourceVertices = part.View.Positions.Length;
            for (int descriptor = 0; descriptor < descriptors.Count; descriptor++)
            {
                var identity = identities[descriptor];
                var terms = descriptors[descriptor];
                if (identity.Correction || terms.Count == 0 || !IsCancelledOutput(identity.Output)) continue;
                for (int term = 0; term < terms.Count; term++)
                {
                    var sample = terms[term];
                    for (int entry = sample.Start; entry < sample.Start + sample.Count; entry++)
                    {
                        var delta = capture.MorphSamples[entry];
                        part.CaptureDensePositions[delta.Vertex] += delta.Position * sample.Coefficient;
                        part.CaptureDenseNormals[delta.Vertex] += delta.Normal * sample.Coefficient;
                        part.CaptureDenseTangents[delta.Vertex] += delta.Tangent * sample.Coefficient;
                    }
                }
                for (int side = 0; side < 2; side++)
                {
                    int start = samples.Count;
                    bool normals = false, tangents = false;
                    for (int vertex = 0; vertex < sourceVertices; vertex++)
                    {
                        float mask = -support[side][vertex];
                        if (mask == 0f) continue;
                        float3 position = part.CaptureDensePositions[vertex] * mask;
                        float3 normal = part.CaptureDenseNormals[vertex] * mask;
                        float3 tangent = part.CaptureDenseTangents[vertex] * mask;
                        if (position.x == 0f && position.y == 0f && position.z == 0f && normal.x == 0f && normal.y == 0f && normal.z == 0f
                            && tangent.x == 0f && tangent.y == 0f && tangent.z == 0f) continue;
                        samples.Add(new WeightedMorphDelta { Vertex = vertex, Position = position, Normal = normal, Tangent = tangent });
                        normals |= normal.x != 0f || normal.y != 0f || normal.z != 0f;
                        tangents |= tangent.x != 0f || tangent.y != 0f || tangent.z != 0f;
                    }
                    int count = samples.Count - start;
                    if (count == 0) continue;
                    envelope.Add(new MorphFrameSample { Start = start, Count = count, Coefficient = 1f });
                    pending.Add(new InteractionWork(CancellationName(side, identity.Output, identity.Frame, identity.Weights.Length),
                        (FaceCaptureInteractionSide)side, LiveDriverDomain.CaptureOutput, identity.Output, -1, identity.Frame, (float[])identity.Weights.Clone(),
                        default, start, count, normals, tangents, -1, false));
                }
                for (int term = 0; term < terms.Count; term++)
                {
                    var sample = terms[term];
                    for (int entry = sample.Start; entry < sample.Start + sample.Count; entry++)
                    {
                        int vertex = capture.MorphSamples[entry].Vertex;
                        part.CaptureDensePositions[vertex] = default;
                        part.CaptureDenseNormals[vertex] = default;
                        part.CaptureDenseTangents[vertex] = default;
                    }
                }
            }
            if (samples.Count == 0) return;
            part.CaptureGeneratedSamples = new NativeArray<WeightedMorphDelta>(samples.ToArray(), Allocator.Persistent);
            part.CaptureGeneratedEnvelope = new NativeArray<MorphFrameSample>(envelope.ToArray(), Allocator.Persistent);
            foreach (var work in pending) interactions.Add(work.WithSamples(part.CaptureGeneratedSamples));
        }

        private static bool IsCancelledOutput(int output) =>
            output != (int)FaceCaptureShape.EyeBlinkLeft && output != (int)FaceCaptureShape.EyeBlinkRight;

        private static string CancellationName(int side, int output, int frame, int frameCount) =>
            "QFS.LidCancel." + (side == 0 ? CharacterLidGeometry.LeftSide : CharacterLidGeometry.RightSide) + ".capture."
            + FaceCaptureShapes.NameOf(output) + (frameCount > 1 ? ".f" + frame : string.Empty);

        private float[][] LidSupport(PartWork part)
        {
            int count = part.View.Positions.Length;
            var support = new float[2][];
            for (int side = 0; side < 2; side++) support[side] = new float[count];
            string body = _resolved.BodyDefinitionId;
            string suffix = "." + body;
            var positions = new Vector3[count];
            var scratch = new Vector3[count];
            for (int side = 0; side < 2; side++)
            {
                string expected = CharacterLidGeometry.BlinkSourcePrefix + (side == 0 ? CharacterLidGeometry.LeftSide : CharacterLidGeometry.RightSide);
                foreach (var channel in part.Capture.Variant.Channels)
                {
                    if (!channel.HasNonEmptyFrame || !BodyMatches(channel.BodyDefinitionId)) continue;
                    string name = channel.Name;
                    if (name.EndsWith(suffix, StringComparison.Ordinal)) name = name.Substring(0, name.Length - suffix.Length);
                    if (!name.EndsWith(expected, StringComparison.Ordinal)) continue;
                    CharacterLidGeometry.Read(channel, positions, scratch, scratch);
                    float maximum = 0f;
                    for (int vertex = 0; vertex < count; vertex++) maximum = Mathf.Max(maximum, positions[vertex].sqrMagnitude);
                    if (maximum <= 0f) continue;
                    float threshold = maximum * 1e-6f;
                    for (int vertex = 0; vertex < count; vertex++)
                        if (positions[vertex].sqrMagnitude > threshold) support[side][vertex] = 1f;
                }
            }
            return support;
        }

        private static List<float> VisemeKnots(int viseme, FaceCaptureBuild visemes, float[][] outputWeights, List<MorphFrameSample>[][] outputFrames)
        {
            var knots = new List<float>();
            for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
            {
                if (visemes == null || visemes.VisemeWeight(viseme, shape) == 0f) continue;
                var weights = outputWeights[shape];
                if (weights == null || outputFrames[shape] == null) continue;
                foreach (float weight in weights)
                    if (!knots.Contains(weight)) knots.Add(weight);
            }
            knots.Sort();
            return knots;
        }

        private void ScheduleCapture(PartWork part)
        {
            if (part.Capture != null)
            {
                int sourceVertices = part.View.Positions.Length;
                part.CaptureDensePositions = new NativeArray<float3>(sourceVertices, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                part.CaptureDenseNormals = new NativeArray<float3>(sourceVertices, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                part.CaptureDenseTangents = new NativeArray<float3>(sourceVertices, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            }
            PrepareCapture(part);
            int descriptors = part.CaptureDescriptorWeight.Length;
            if (descriptors > 0)
            {
                part.CaptureOffsets = new NativeArray<int>(descriptors, Allocator.Persistent);
                int total = 0;
                for (int descriptor = 0; descriptor < descriptors; descriptor++)
                {
                    part.CaptureOffsets[descriptor] = total;
                    total += part.CaptureCapacities[descriptor];
                }
                part.CaptureCopies = new NativeArray<int>(total, Allocator.Persistent);
                part.CapturePositions = new NativeArray<Vector3>(total, Allocator.Persistent);
                part.CaptureNormals = new NativeArray<Vector3>(total, Allocator.Persistent);
                part.CaptureTangents = new NativeArray<Vector3>(total, Allocator.Persistent);
                part.CaptureNonzero = new NativeArray<int>(descriptors, Allocator.Persistent);
                var compose = new ComposeCaptureFramesJob
                {
                    Samples = part.Capture.MorphSamples, CopySources = part.CopySources, Terms = part.CaptureTerms,
                    TermStarts = part.CaptureTermStarts, TermCounts = part.CaptureTermCounts, Offsets = part.CaptureOffsets,
                    Matrix = part.Matrix, NormalMatrix = part.Matrix.inverse.transpose,
                    DensePositions = part.CaptureDensePositions, DenseNormals = part.CaptureDenseNormals, DenseTangents = part.CaptureDenseTangents,
                    Copies = part.CaptureCopies, Positions = part.CapturePositions, Normals = part.CaptureNormals, Tangents = part.CaptureTangents,
                    NonzeroCounts = part.CaptureNonzero
                }.Schedule(_fence);
                _fence = JobHandle.CombineDependencies(_fence, compose);
            }
            int payload = 0;
            for (int interaction = 0; interaction < part.Interactions.Length; interaction++)
                if (part.Interactions[interaction].Payload) payload++;
            if (payload > 0)
            {
                part.CaptureInteractionEnvelope = new NativeArray<MorphFrameSample>(payload, Allocator.Persistent);
                int cursor = 0;
                for (int interaction = 0; interaction < part.Interactions.Length; interaction++)
                {
                    var work = part.Interactions[interaction];
                    if (!work.Payload) continue;
                    part.CaptureInteractionEnvelope[cursor++] = new MorphFrameSample { Start = work.Start, Count = work.Count, Coefficient = 1f };
                }
            }
        }

        private void AccumulateCaptureExtents(PartWork part)
        {
            if (part.CaptureEnvelopeFrames.Length > 0)
                _fence = JobHandle.CombineDependencies(_fence, new AccumulateLiveExtentsJob
                {
                    Deltas = part.Capture.MorphSamples, Frames = part.CaptureEnvelopeFrames, Matrix = part.Matrix, Extents = part.Extents
                }.Schedule(_fence));
            if (part.CaptureInteractionEnvelope.IsCreated)
                _fence = JobHandle.CombineDependencies(_fence, new AccumulateLiveExtentsJob
                {
                    Deltas = part.Capture.MorphSamples, Frames = part.CaptureInteractionEnvelope, Matrix = part.Matrix, Extents = part.Extents
                }.Schedule(_fence));
            if (part.CaptureGeneratedEnvelope.Length > 0)
                _fence = JobHandle.CombineDependencies(_fence, new AccumulateLiveExtentsJob
                {
                    Deltas = part.CaptureGeneratedSamples, Frames = part.CaptureGeneratedEnvelope, Matrix = part.Matrix, Extents = part.Extents
                }.Schedule(_fence));
            if (part.BlinkEnvelope.IsCreated)
                _fence = JobHandle.CombineDependencies(_fence, new AccumulateLiveExtentsJob
                {
                    Deltas = part.BlinkSamples, Frames = part.BlinkEnvelope, Matrix = part.Matrix, Extents = part.Extents
                }.Schedule(_fence));
        }

        private void AddCaptureOutput(PartWork part, int index)
        {
            int output = part.CaptureOutputs[index];
            int first = part.CaptureFirstDescriptor[index];
            int frames = part.CaptureDescriptorCount[index];
            var weights = new float[frames];
            var coefficients = new float[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                weights[frame] = part.CaptureDescriptorWeight[first + frame];
                coefficients[frame] = 1f;
            }
            int segmentIndex = _segments.IndexOf(part.Segment);
            bool correction = part.CaptureCorrections[index];
            string outputName = (correction ? FemaleCapturePose.CorrectionPrefix : "") + FaceCaptureShapes.NameOf(output);
            string name = _group.Segments != null ? segmentIndex + ":" + part.Asset.PartGuid + "/" + outputName : outputName;
            int channel = _artifact.AddLiveChannel(name, -1, part.PartIndex, -1, weights, coefficients, 0f, 100f, segmentIndex,
                correction ? LiveChannelDomain.CaptureCorrection : LiveChannelDomain.Capture, output);
            _artifact.HasCaptureChannels = true;
            var binding = _artifact.LiveChannels[channel];
            for (int frame = 0; frame < frames; frame++)
            {
                int descriptor = first + frame;
                int count = part.CaptureNonzero[descriptor];
                int start = part.CaptureOffsets[descriptor];
                bool normals = false, tangents = false;
                for (int entry = start; entry < start + count; entry++)
                {
                    int vertex = part.FirstCopy + part.CaptureCopies[entry];
                    _scratchPositions[vertex] = part.CapturePositions[entry];
                    _scratchNormals[vertex] = part.CaptureNormals[entry];
                    _scratchTangents[vertex] = part.CaptureTangents[entry];
                    normals |= _scratchNormals[vertex] != Vector3.zero;
                    tangents |= _scratchTangents[vertex] != Vector3.zero;
                }
                int side = output == (int)FaceCaptureShape.EyeBlinkLeft ? 0 : output == (int)FaceCaptureShape.EyeBlinkRight ? 1 : -1;
                if (side >= 0 && part.BlinkCorrections != null)
                {
                    count = 0;
                    for (int copy = 0; copy < part.CopyCount; copy++)
                    {
                        int vertex = part.FirstCopy + copy;
                        _scratchPositions[vertex] += part.Matrix.MultiplyVector(part.BlinkCorrections[side][part.CopySources[copy]] * (weights[frame] * .01f));
                        if (_scratchPositions[vertex] != Vector3.zero || _scratchNormals[vertex] != Vector3.zero || _scratchTangents[vertex] != Vector3.zero) count++;
                    }
                }
                binding.NonzeroVerticesPerFrame.Add(count);
                _artifact.Mesh.AddBlendShapeFrame(name, weights[frame], _scratchPositions, normals ? _scratchNormals : null, tangents ? _scratchTangents : null);
                if (side >= 0 && part.BlinkCorrections != null) Array.Clear(_scratchPositions, part.FirstCopy, part.CopyCount);
                for (int entry = start; entry < start + part.CaptureNonzero[descriptor]; entry++)
                {
                    int vertex = part.FirstCopy + part.CaptureCopies[entry];
                    _scratchPositions[vertex] = default;
                    _scratchNormals[vertex] = default;
                    _scratchTangents[vertex] = default;
                }
            }
        }

        private void AddInteractionChannels(PartWork part)
        {
            int segmentIndex = _segments.IndexOf(part.Segment);
            var samplesByVertex = new int[part.View.Positions.Length];
            var normalMatrix = part.Matrix.inverse.transpose;
            foreach (var interaction in part.Interactions)
            {
                int driverChannel = -1;
                int driverOutput = -1;
                if (interaction.DriverDomain == LiveDriverDomain.SourceMorph)
                {
                    foreach (var existing in _artifact.LiveChannels)
                        if (existing.Domain == LiveChannelDomain.Source && existing.SourcePartIndex == part.PartIndex
                            && existing.SourceChannelIndex == interaction.DriverMeshChannel && existing.SourceSegment == segmentIndex)
                        { driverChannel = existing.MeshChannelIndex; break; }
                    if (driverChannel < 0) continue;
                }
                else
                {
                    driverOutput = interaction.DriverIndex;
                    foreach (var existing in _artifact.LiveChannels)
                        if (existing.Domain == LiveChannelDomain.Capture && existing.SourcePartIndex == part.PartIndex && existing.DomainIndex == interaction.DriverIndex)
                        { driverChannel = existing.MeshChannelIndex; break; }
                }
                string name = _group.Segments != null ? segmentIndex + ":" + part.Asset.PartGuid + "/" + interaction.Name : interaction.Name;
                int binding = _artifact.AddLiveChannel(name, -1, part.PartIndex, -1, new[] { 100f }, new[] { 1f }, 0f, 100f, segmentIndex,
                    LiveChannelDomain.Interaction, interaction.Payload ? interaction.Channel : -1);
                _artifact.SetInteractionDriver(binding, interaction.Side, interaction.DriverDomain, driverChannel, driverOutput, interaction.DriverFrame, interaction.DriverFrameWeights);
                _artifact.HasCaptureChannels = true;
                for (int delta = 0; delta < interaction.Count; delta++) samplesByVertex[interaction.Samples[interaction.Start + delta].Vertex] = delta + 1;
                int nonzero = 0;
                for (int copy = 0; copy < part.CopyCount; copy++)
                {
                    int delta = samplesByVertex[part.CopySources[copy]] - 1;
                    if (delta < 0) continue;
                    var sample = interaction.Samples[interaction.Start + delta];
                    int vertex = part.FirstCopy + copy;
                    _scratchPositions[vertex] = part.Matrix.MultiplyVector(sample.Position);
                    _scratchNormals[vertex] = normalMatrix.MultiplyVector(sample.Normal);
                    _scratchTangents[vertex] = part.Matrix.MultiplyVector(sample.Tangent);
                    nonzero++;
                }
                _artifact.LiveChannels[binding].NonzeroVerticesPerFrame.Add(nonzero);
                _artifact.Mesh.AddBlendShapeFrame(name, 100f, _scratchPositions, interaction.HasNormals ? _scratchNormals : null,
                    interaction.HasTangents ? _scratchTangents : null);
                for (int copy = 0; copy < part.CopyCount; copy++)
                {
                    if (samplesByVertex[part.CopySources[copy]] == 0) continue;
                    int vertex = part.FirstCopy + copy;
                    _scratchPositions[vertex] = default;
                    _scratchNormals[vertex] = default;
                    _scratchTangents[vertex] = default;
                }
                for (int delta = 0; delta < interaction.Count; delta++) samplesByVertex[interaction.Samples[interaction.Start + delta].Vertex] = 0;
            }
        }

        private void ScheduleEnvelopes()
        {

            _nativeBindposes = new NativeArray<float4x4>(_bindposes.Count, Allocator.Persistent);
            _envelopeMin = new NativeArray<float3>(_bindposes.Count, Allocator.Persistent);
            _envelopeMax = new NativeArray<float3>(_bindposes.Count, Allocator.Persistent);
            for (int b = 0; b < _bindposes.Count; b++)
            {
                _nativeBindposes[b] = _bindposes[b];
                _envelopeMin[b] = new float3(float.MaxValue);
                _envelopeMax[b] = new float3(float.MinValue);
            }
            _fence = new EnvelopeAccumulateJob
            {
                Positions = _positions, Extents = _extents, BonesPerVertex = _counts, Weights = _weights,
                OutputBindposes = _nativeBindposes, EnvelopeMin = _envelopeMin, EnvelopeMax = _envelopeMax
            }.Schedule(_fence);
        }

        public bool TryFinish(out GeometryArtifact artifact)
        {
            artifact = null;
            if (!PreparationComplete) { PrepareNext(); return false; }
            if (!_fence.IsCompleted) return false;
            _fence.Complete();
            ReleaseContact();
            KeepShapes();
            if (_artifact.Mesh == null)
            {
                if (!_indicesScheduled) { PrepareMeshData(); _indicesScheduled = true; }
                else CreateMesh();
                return false;
            }
            if (_finished) { artifact = _artifact; return true; }
            while (_livePart < _parts.Count)
            {
                var part = _parts[_livePart];
                if (_liveChannel >= part.Geometry.Channels.Count)
                {
                    if (part.Capture != null)
                    {
                        if (_captureOutput < part.CaptureOutputs.Length)
                        {
                            AddCaptureOutput(part, _captureOutput++);
                            return false;
                        }
                        if (_captureOutput == part.CaptureOutputs.Length && part.Interactions.Length > 0)
                        {
                            AddInteractionChannels(part);
                            _captureOutput++;
                            return false;
                        }
                    }
                    _livePart++; _liveChannel = 0; _partLiveFrame = 0; _captureOutput = 0;
                    continue;
                }
                var channel = part.Geometry.Channels[_liveChannel];
                if (Excluded(channel) || !KeepLive(part.Segment, part.Asset, channel) || channel.FrameWeights.Length == 0)
                { _liveChannel++; continue; }
                var frames = part.View.ChannelFrames[channel.MeshChannelIndex];
                // A part split across segments of one composite carries its channels once per segment.
                int segmentIndex = _segments.IndexOf(part.Segment);
                if (_group.Segments != null && ChannelIsEmpty(part, frames.Count))
                {
                    // Every frame cost scales with the composite's vertex count; a channel the reduced geometry no
                    // longer moves deforms nothing, so a composite omits it.
                    _partLiveFrame += frames.Count; _liveChannel++;
                    continue;
                }
                string name = _group.Segments != null ? segmentIndex + ":" + part.Asset.PartGuid + "/" + channel.Name
                    : _group.Kind == SegmentKind.MergedOpaque ? part.Asset.PartGuid + "/" + channel.Name : channel.Name;
                _artifact.AddLiveChannel(name, channel.MorphIndex, part.PartIndex, channel.MeshChannelIndex, channel.FrameWeights, part.EnvelopeCoefficients[channel.MeshChannelIndex],
                    Mathf.Min(0f, Mathf.Min(channel.FrameWeights[0], _resolved.MorphValue(channel.MorphIndex))),
                    Mathf.Max(100f, Mathf.Max(channel.FrameWeights[channel.FrameWeights.Length - 1], _resolved.MorphValue(channel.MorphIndex))), segmentIndex);
                for (int f = 0; f < frames.Count; f++, _partLiveFrame++)
                {
                    int first = part.LiveOffsets[_partLiveFrame], count = part.LiveNonzero[_partLiveFrame];
                    bool normals = false, tangents = false;
                    for (int entry = first; entry < first + count; entry++)
                    {
                        int vertex = part.FirstCopy + part.LiveCopies[entry];
                        _scratchPositions[vertex] = part.LivePositions[entry]; _scratchNormals[vertex] = part.LiveNormals[entry]; _scratchTangents[vertex] = part.LiveTangents[entry];
                        normals |= _scratchNormals[vertex] != Vector3.zero; tangents |= _scratchTangents[vertex] != Vector3.zero;
                    }
                    _artifact.LiveChannels[_artifact.LiveChannels.Count - 1].NonzeroVerticesPerFrame.Add(count);
                    // Unity scans every array it is given; an all-zero stream is the same frame as an absent one.
                    _artifact.Mesh.AddBlendShapeFrame(name, frames[f].FrameWeight, _scratchPositions, normals ? _scratchNormals : null, tangents ? _scratchTangents : null);
                    for (int entry = first; entry < first + count; entry++)
                    {
                        int vertex = part.FirstCopy + part.LiveCopies[entry];
                        _scratchPositions[vertex] = default; _scratchNormals[vertex] = default; _scratchTangents[vertex] = default;
                    }
                }
                _liveChannel++;
                return false;
            }
            BuildEnvelopes();
            if (!_updating) _artifact.EstimateMemory(_bones.Count > 0);
            artifact = _artifact;
            _finished = true;
            return true;
        }

        private void KeepShapes()
        {
            if (_shapes == null) return;
            foreach (var part in _parts)
                if (part.ShapeKey != null && !part.Adapted && (part.Reacts || part.Fits || part.Clears || part.Tucks))
                    _shapes.Keep(part.ShapeKey, part.Positions, part.Normals, part.Tangents, part.Reacts ? part.ReactionHold : default, part.PieceSlab);
            _shapes = null;
        }

        private bool ChannelIsEmpty(PartWork part, int frames)
        {
            for (int frame = _partLiveFrame; frame < _partLiveFrame + frames; frame++)
                if (part.LiveNonzero[frame] > 0) return false;
            return true;
        }

        public GeometryArtifact TakeArtifact()
        {
            _transferred = true;
            return _artifact;
        }

        private void PrepareMeshData()
        {
            var descriptors = new List<VertexAttributeDescriptor>
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4, 0)
            };
            if (_hasColors) descriptors.Add(new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4, 1));
            for (int uv = 0; uv < 8; uv++)
                if (_uvDimensions[uv] > 0)
                    descriptors.Add(new VertexAttributeDescriptor((VertexAttribute)((int)VertexAttribute.TexCoord0 + uv), VertexAttributeFormat.Float32, _uvDimensions[uv], 1));
            _meshData = Mesh.AllocateWritableMeshData(1);
            _meshDataOwned = true;
            var data = _meshData[0];
            data.SetVertexBufferParams(_positions.Length, descriptors.ToArray());
            new GeometryVertexWriter.Interleave { Positions = _positions, Normals = _normals, Tangents = _tangents, Vertices = data.GetVertexData<GeometryVertex>(0) }.Run();
            if (_uvs.Length > 0) data.GetVertexData<float>(1).CopyFrom(_uvs);
            int indexCount = 0, submeshCount = 0;
            foreach (var segment in _segments)
            {
                foreach (var source in segment.Sources) indexCount += FindPart(segment, source.PartIndex).View.SubmeshIndices[source.Submesh].Length;
                submeshCount += segment.Kind == SegmentKind.MergedOpaque ? 1 : segment.Sources.Count;
            }
            bool wide = _positions.Length > ushort.MaxValue;
            data.SetIndexBufferParams(indexCount, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
            data.subMeshCount = submeshCount;
            _emptyWide = new NativeArray<int>(0, Allocator.Persistent);
            _emptyNarrow = new NativeArray<ushort>(0, Allocator.Persistent);
            var jobs = new List<WriteGeometryIndicesJob>();
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            int cursor = 0, submesh = 0;
            foreach (var segment in _segments)
            {
                bool merged = segment.Kind == SegmentKind.MergedOpaque;
                int segmentStart = cursor;
                foreach (var source in segment.Sources)
                {
                    var part = FindPart(segment, source.PartIndex);
                    var indices = part.View.SubmeshIndices[source.Submesh];
                    int record = 0;
                    if (merged) for (int value = 0; value < part.RecordIds.Length; value++) if (part.RecordIds[value] == source.RecordIndex) record = value;
                    var topology = part.View.SubmeshTopologies[source.Submesh];
                    jobs.Add(new WriteGeometryIndicesJob { Source = part.View.Indices, Remap = part.Remap,
                        WideIndices = wide ? data.GetIndexData<int>() : _emptyWide,
                        NarrowIndices = wide ? _emptyNarrow : data.GetIndexData<ushort>(),
                        SourceStart = part.View.SubmeshStarts[source.Submesh], Count = indices.Length, TargetStart = cursor,
                        Record = record, Stride = part.RecordIds.Length, PrimitiveSize = topology == MeshTopology.Triangles ? 3 : topology == MeshTopology.Quads ? 4 : 0,
                        Flip = part.Matrix.determinant < 0f, Wide = wide });
                    if (!merged) data.SetSubMesh(submesh++, new SubMeshDescriptor(cursor, indices.Length, topology), flags);
                    cursor += indices.Length;
                }
                if (merged) data.SetSubMesh(submesh++, new SubMeshDescriptor(segmentStart, cursor - segmentStart), flags);
            }
            foreach (var job in jobs) _fence = job.Schedule(_fence);
        }

        // Every mesh the generator builds; CharacterLook tells them from a buyer's own meshes by it.
        internal const string MeshName = "QFSCompiledGeometry";

        private void CreateMesh()
        {
            _artifact.Mesh = new Mesh { name = MeshName, hideFlags = HideFlags.DontSave };
            Mesh.ApplyAndDisposeWritableMeshData(_meshData, _artifact.Mesh);
            _meshDataOwned = false;
            _artifact.Mesh.bindposes = _bindposes.ToArray();
            if (_weights.Length > 0) _artifact.Mesh.SetBoneWeights(_counts, _weights);
            _artifact.InfluenceBytes = _weights.Length > 0 ? _weights.Length * 8L + _counts.Length : 0;
            using (var box = new NativeArray<float3>(2, Allocator.TempJob))
            {
                new PositionBoxJob { Positions = _positions, Box = box }.Run();
                SetMeshBounds(box[0], box[1]);
            }
            _artifact.RigBoneIndices = _bones.ToArray();
        }

        private void SetMeshBounds(float3 least, float3 most)
        {
            var bounds = new Bounds();
            if (_positions.Length > 0) bounds.SetMinMax(least, most);
            _artifact.Mesh.bounds = bounds;
        }

        private PartWork FindPart(RenderGroupPlan segment, int partIndex) => _parts.Find(p => p.Segment == segment && p.PartIndex == partIndex);

        private bool Excluded(PartMorphChannel channel) => channel.IsCapture
            || !string.IsNullOrEmpty(channel.BodyDefinitionId)
            && !string.Equals(channel.BodyDefinitionId, _resolved.BodyDefinitionId, StringComparison.Ordinal);

        internal static bool KeepLive(RenderGroupPlan segment, CompiledPartSO part, PartMorphChannel channel) => channel.IsLive || part.ProtectedByAnimation
            || segment.Kind == SegmentKind.PhysicsOwnedSegment && !BakedUnderCloth(segment, part.Category, channel.Name);

        // Which stable shape keys of a cloth part are baked into the mesh the cloth is built from (the others stay renderer
        // weights). A weight does not move the vertices the cloth simulates: Magica writes them every frame, re-skinned to
        // the renderer, and the key's offsets (in the source mesh's space) come out about a hundredth of their size there.
        // So a key that must shape the cloth is baked:
        // - bottoms and full outfits: the locked body shapes (fatness, waist, hips, butt), which their cloth follows;
        // - hair, on its simulated level: every stable key. They are fixed for a given character (head width, body shapes,
        //   worn-item Adpt_ keys such as the Hoodie's hood tuck), so the cloth hangs from the shape the character has, as the
        //   hair does with physics off. A change of one of these values changes the hair's geometry key and so the cloth's
        //   input signature, and the hair cloth is built again. Farther levels draw the reduced hair skinned, not simulated,
        //   where the weights work as before.
        // Live (expression) keys and parts an animation drives never get here: they always stay live.
        // CharacterBuildService.BuildKey keys exactly the baked values, so geometry cache entries stay correct.
        internal static bool BakedUnderCloth(RenderGroupPlan segment, int partCategory, string channelName)
        {
            if (segment.Kind != SegmentKind.PhysicsOwnedSegment) return false;
            if (partCategory == (int)PartCategory.Hair) return CharacterDrawPlanner.IsSimulatedCloth(segment);
            return MorphSemantics.IsLockedBodyShape(channelName)
                && (segment.PhysicsPolicySlot == (int)Slots.Bottom || segment.PhysicsPolicySlot == (int)Slots.Top_Bottom);
        }

        private void BuildEnvelopes()
        {
            foreach (var part in _parts) if (part.Asset.UseSourceBounds) return;
            int count = 0;
            for (int bone = 0; bone < _bones.Count; bone++)
            {
                float3 minimum = _envelopeMin[bone];
                float3 maximum = _envelopeMax[bone];
                if (math.any(minimum > maximum)) continue;
                var bounds = new Bounds((minimum + maximum) * 0.5f, maximum - minimum);
                if (count == _artifact.Envelopes.Count) _artifact.Envelopes.Add(new BoneEnvelope());
                var envelope = _artifact.Envelopes[count++];
                envelope.RigBoneIndex = _bones[bone]; envelope.Bindpose = _bindposes[bone]; envelope.BoneLocalBounds = bounds;
            }
            if (count < _artifact.Envelopes.Count) _artifact.Envelopes.RemoveRange(count, _artifact.Envelopes.Count - count);
        }

        public void Dispose()
        {
            _fence.Complete();
            _tuckBounded.Complete();
            ReleaseContact();
            DisposeContact();
            _writer?.Dispose();
            if (_vertexChanges.IsCreated) _vertexChanges.Dispose();
            if (_publicationChanges.IsCreated) _publicationChanges.Dispose();
            if (_previousWeights.IsCreated) _previousWeights.Dispose();
            if (_dirtyRanges.IsCreated) _dirtyRanges.Dispose();
            if (_seedRanges.IsCreated) _seedRanges.Dispose();
            if (_noSeed.IsCreated) _noSeed.Dispose();
            if (_seedMin.IsCreated) _seedMin.Dispose();
            if (_seedBox.IsCreated) { _seedBox.Dispose(); _box.Dispose(); }
            if (_seedMax.IsCreated) _seedMax.Dispose();
            if (_meshDataOwned) _meshData.Dispose();
            foreach (var part in _parts) part.Dispose();
            if (_positions.IsCreated) _positions.Dispose();
            if (_extents.IsCreated) _extents.Dispose();
            if (_nativeBindposes.IsCreated) _nativeBindposes.Dispose();
            if (_envelopeMin.IsCreated) _envelopeMin.Dispose();
            if (_envelopeMax.IsCreated) _envelopeMax.Dispose();
            if (_normals.IsCreated) _normals.Dispose();
            if (_tangents.IsCreated) _tangents.Dispose();
            if (_uvs.IsCreated) _uvs.Dispose();
            if (_uvDimensions.IsCreated) _uvDimensions.Dispose();
            if (_counts.IsCreated) _counts.Dispose();
            if (_weights.IsCreated) _weights.Dispose();
            if (_emptyWide.IsCreated) _emptyWide.Dispose();
            if (_emptyNarrow.IsCreated) _emptyNarrow.Dispose();
            if (_press.IsCreated) _press.Dispose();
            if (_hatRaw.IsCreated) _hatRaw.Dispose();
            if (_hatHard.IsCreated) _hatHard.Dispose();
            if (_hatOver.IsCreated) _hatOver.Dispose();
            if (_hatRim.IsCreated) _hatRim.Dispose();
            if (_hatRimUnder.IsCreated) _hatRimUnder.Dispose();
            if (_scalp.IsCreated) _scalp.Dispose();
            if (_skull.IsCreated) _skull.Dispose();
            if (_hairTop.IsCreated) _hairTop.Dispose();
            HatFit.Field.Dispose(ref _fitMap);
            if (_tuckMade.IsCreated) _tuckMade.Dispose();
            if (_tuckWorn.IsCreated) _tuckWorn.Dispose();
            _tuckMesh?.Dispose();
            if (_tuckScalp.IsCreated) _tuckScalp.Dispose();
            if (_tuckCovered.IsCreated) _tuckCovered.Dispose();
            if (_tuckSamples.IsCreated) _tuckSamples.Dispose();
            if (_tuckBounds.IsCreated) _tuckBounds.Dispose();
            HatFit.Field.Dispose(ref _tuckFit);
            HatFit.Field.Dispose(ref _noFit);
            if (_ownedViews != null) foreach (var view in _ownedViews.Values) view.Dispose();
            _releaseSources?.Invoke(); _releaseSources = null;
            if (!_transferred && _artifact.Mesh != null) RuntimeObjects.Destroy(_artifact.Mesh);
        }
    }
}
