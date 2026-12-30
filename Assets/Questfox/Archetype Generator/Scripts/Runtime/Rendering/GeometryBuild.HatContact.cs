using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal sealed partial class GeometryBuild
    {
        private readonly bool _directional = HatStyleRuntime.Enabled && HatStyleRuntime.DirectionalHair;
        private HatSkinTuck.Map _contact;
        private NativeArray<float> _contactMade, _contactCovered, _contactFoot, _contactFootHeight, _noBrim, _noFloors, _noGuard, _noContactValues;
        private NativeArray<int> _noIndices;
        private NativeArray<Vector3> _chordPoints;
        private NativeArray<int> _chordTriangles, _chordOf, _chordLargest;
        private NativeArray<float3> _chordWorn;
        private NativeArray<float> _chordBound;
        private JobHandle _chordBounds;
        private bool _chordBounded;
        private HatRoofAtlas _brim;
        private HatContactLevel _brimInputs;
        private Matrix4x4 _undoHatStyle;
        private bool _contactTried;
        private JobHandle _brimGuard;
        private bool _brimGuarded;
        private JobHandle _surfaceReady;
        private bool _surfacePlaced;

        private HatSkinTuck.Map Contact()
        {
            if (_contactTried) return _contact;
            _contactTried = true;
            if (!HatStylePlacement.TryHeadRest(_catalog.BodyAssets[_resolved.BodyIndex], out var headRest)) return null;
            _contact = HatSkinTuck.LimitsFor(_resolved, _catalog);
            if (_contact == null) return null;
            _undoHatStyle = HatRigMove(_resolved, _contact.Pivot).inverse;
            Upload("contactMade", ref _contactMade, _contact.Made);
            Upload("contactCovered", ref _contactCovered, _contact.Covered);
            Upload("contactFoot", ref _contactFoot, _contact.Foot);
            Upload("contactFootHeight", ref _contactFootHeight, _contact.FootHeight);
            Upload("chordPoints", ref _chordPoints, _contact.Points);
            Upload("chordTriangles", ref _chordTriangles, _contact.Triangles);
            Upload("chordOf", ref _chordOf, _contact.TriangleOf);
            if (!_chordWorn.IsCreated || _chordWorn.Length != _contact.Points.Length)
            {
                if (_chordWorn.IsCreated) _chordWorn.Dispose();
                _chordWorn = new NativeArray<float3>(_contact.Points.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            Upload("chordLargest", ref _chordLargest, _contact.Largest);
            if (!_chordBound.IsCreated) _chordBound = new NativeArray<float>(1, Allocator.Persistent);
            if (_brimInputs == null || !_brimInputs.Matches(_resolved, _catalog))
            {
                _brimInputs?.Dispose();
                _brimInputs = new HatContactLevel(_resolved, _catalog, headRest, _group.LevelIndex, _contact.Pivot, _contact.Foot);
            }
            _brim = _brimInputs.Surface;
            return _contact;
        }

        internal bool UsesDirectionalRoof
        {
            get
            {
                if (!_directional) return false;
                foreach (var source in _group.Sources)
                    if (_catalog.Parts[source.PartIndex].Category == (int)PartCategory.Hair) return true;
                return false;
            }
        }

        private static Matrix4x4 HatRigMove(ResolvedCharacter resolved, Vector3 pivot)
        {
            var style = resolved.HatStyleFor(resolved.HatDefinitionId);
            var move = resolved.HatBack130 ? HatStylePlacement.Back130(resolved.HatDefinitionId, pivot) : Matrix4x4.identity;
            return style.IsDefault ? move : HatStylePlacement.RigMatrix(style, pivot) * move;
        }

        private JobHandle ScheduleContact(PartWork part, JobHandle after, HatFitMap fit, bool afterFree)
        {
            bool fitted = _fitField != null;
            if (!fitted) fit = NoFit();
            var sourceToMade = _undoHatStyle * part.SourceToRig;
            var sourceToContact = fitted ? (_fitField.HatToRig * _undoHatStyle) * part.SourceToRig : sourceToMade;
            var back = (float4x4)sourceToContact.inverse;
            bool brimmed = _brim != null;
            if (fitted && brimmed && !_brimGuarded)
            {
                _brimGuard = new HatRoofGuardJob { Fit = fit, Made = _brimInputs.HatSamples, Guard = _brimInputs.Guard }.Schedule();
                _brimGuarded = true;
            }
            var points = _chordPoints.Reinterpret<float3>();
            bool chords = fitted && _group.LevelIndex == 0 && _chordTriangles.Length != 0;
            if (chords && !_chordBounded)
            {
                _chordBounds = new HatChords.BoundsJob { Points = points, Triangles = _chordTriangles, Largest = _chordLargest, Worn = _chordWorn, Bound = _chordBound, Fit = fit, Pivot = _contact.Pivot }.Schedule();
                _chordBounded = true;
            }
            if (!_noBrim.IsCreated)
            {
                _noBrim = new NativeArray<float>(1, Allocator.Persistent);
                _noFloors = new NativeArray<float>(1, Allocator.Persistent);
                _noGuard = new NativeArray<float>(1, Allocator.Persistent);
            }
            EnsureEmptyContactInputs();
            var brimMap = brimmed ? _brim.InSpace(sourceToMade) : new DirectionalMap { Roof = _noBrim, Floors = _noFloors };
            var guard = brimmed ? _brimInputs.Guard : _noGuard;
            return new HatHairContactJob
            {
                Made = _contactMade, Covered = _contactCovered, Foot = _contactFoot, FootHeight = _contactFootHeight, Pivot = _contact.Pivot, Fit = fit, Fitted = fitted,
                Brim = brimMap, Brimmed = brimmed, Guard = guard,
                Chords = new HatChords { Points = points, Triangles = _chordTriangles, Of = _chordOf, Worn = _chordWorn, Bound = _chordBound, On = chords },
                SourceToSpace = (float4x4)sourceToContact, SpaceToSource = new float3x3(back.c0.xyz, back.c1.xyz, back.c2.xyz),
                Offsets = part.ReactionOffsets, Indices = part.SurfaceTriangles ? part.View.Indices : _noIndices, Positions = part.Positions, Normals = part.Normals, Tangents = part.Tangents,
                Free = afterFree ? part.ReactionFree : _noContactValues, Groups = afterFree ? part.ReactionGroup : _noIndices,
                GroupPress = afterFree ? part.GroupPress : _noContactValues,
                Shade = !part.SurfaceTriangles, Before = part.ReactionBefore, Hold = part.ReactionHold, AfterFree = afterFree
            }.Schedule(JobHandle.CombineDependencies(after, _brimGuard, _chordBounds));
        }

        private void EnsureEmptyContactInputs()
        {
            if (_noIndices.IsCreated) return;
            _noIndices = new NativeArray<int>(0, Allocator.Persistent);
            _noContactValues = new NativeArray<float>(0, Allocator.Persistent);
        }

        // Levels of detail, counted from the nearest, on which the skin guard runs once more after the one-job hair solve,
        // for hair beside and below the hat's cloth: the solve's own skin step stops under the hat, and next to the hat's
        // edge that leaves skin showing through hair. On the levels after them the triangles are wide, lifting them off
        // the skin pushes whole corners out through the hat, and the solve's step alone stays in charge.
        internal static int SkinLastLevels = 3;
        internal static float SkinGuardRoom = 0.005f;

        private static NativeArray<int> SkinWeld(PartWork part)
        {
            if (!part.SkinWeld.IsCreated)
            {
                var positions = part.View.Positions;
                var first = new Dictionary<float3, int>(positions.Length);
                part.SkinWeld = new NativeArray<int>(positions.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < positions.Length; i++)
                {
                    if (!first.TryGetValue(positions[i], out int vertex)) first.Add(positions[i], vertex = i);
                    part.SkinWeld[i] = vertex;
                }
            }
            return part.SkinWeld;
        }

        private JobHandle GuardHairSkin(PartWork part, JobHandle after, bool preserveFree, ref HatTuckBoundsJob.Batch tuckBounds, bool besideHat = false)
        {
            SkinWeld(part);
            EnsureEmptyContactInputs();
            if (part.Contacts && _fitField != null)
            {
                if (!_surfacePlaced)
                {
                    var fit = _fitMap;
                    fit.Yield = HatHairReaction.RoomFor(_group.LevelIndex).Yield;
                    _surfaceReady = _brimInputs.Crown.Place(fit, HatRigMove(_resolved, _contact.Pivot) * _fitField.HatToRig.inverse, _contact.Pivot);
                    PrepareTuckField(ref tuckBounds);
                    if (_tuckField != null) _surfaceReady = JobHandle.CombineDependencies(_surfaceReady,
                        _brimInputs.Head.Place(_tuckField, _tuckHat, _tuckScalp, _tuckBounded));
                    _surfacePlaced = true;
                }
                return new HairLayerContactJob { Hat = _brimInputs.Crown.Drawn, Head = _brimInputs.Head.Triangles(_tuckField != null),
                    Positions = part.Positions, Before = part.ReactionBefore, Offsets = part.ReactionOffsets, Indices = part.View.Indices, Weld = part.SkinWeld,
                    Free = preserveFree ? part.ReactionFree : _noContactValues, Groups = preserveFree ? part.ReactionGroup : _noIndices,
                    GroupPress = preserveFree ? part.GroupPress : _noContactValues, Skull = _skull, Hold = part.ReactionHold, AfterFree = preserveFree,
                    ToRig = part.SourceToRig, FromRig = part.SourceToRig.inverse, Pivot = _contact.Pivot }.Schedule(JobHandle.CombineDependencies(after, _surfaceReady));
            }
            return new HatHairSkinJob
            {
                Positions = part.Positions, LiveOffsets = part.ReactionOffsets, Before = part.ReactionBefore, Indices = part.View.Indices, Weld = part.SkinWeld,
                Free = preserveFree ? part.ReactionFree : _noContactValues, Groups = preserveFree ? part.ReactionGroup : _noIndices,
                GroupPress = preserveFree ? part.GroupPress : _noContactValues,
                Scalp = _scalp, Skull = _skull, SourceToRig = part.SourceToRig, RigToSource = part.SourceToRig.inverse, Pivot = _reactionField.Pivot,
                Hat = besideHat ? _hatRawIn : _noContactValues, Open = DirectionGrid.Open * 0.5f, Room = SkinGuardRoom,
                Layer = HatHairReaction.SkinLayer, Feature = HatHairReaction.SkinFeature, FeatureSoft = HatHairReaction.SkinFeatureSoft,
                Step = HatHairReaction.SkinStep, Rounds = HatHairReaction.SkinRounds, Width = DirectionGrid.Width, Height = DirectionGrid.Height
            }.Schedule(after);
        }

        private HatFitMap NoFit()
        {
            if (!_noFit.Wear.IsCreated)
            {
                var empty = new HatFit.Field { Wear = System.Array.Empty<float>(), FirstHit = System.Array.Empty<float>(), RigidZone = System.Array.Empty<float>(), Skull = System.Array.Empty<float>(),
                    LengthOfAzimuth = System.Array.Empty<float>(), AzimuthOfLength = System.Array.Empty<float>(), Scalp = System.Array.Empty<float>() };
                _noFit = empty.Allocate(Allocator.Persistent);
            }
            return _noFit;
        }

        private void ReleaseContact()
        {
            _contact = null;
            _brim = null;
            _contactTried = false;
            _brimGuard.Complete();
            _brimGuarded = false;
            _chordBounds.Complete();
            _chordBounded = false;
            _surfaceReady.Complete(); _surfacePlaced = false;
        }

        private void DisposeContact()
        {
            _brimInputs?.Dispose();
            if (_contactMade.IsCreated) _contactMade.Dispose();
            if (_contactCovered.IsCreated) _contactCovered.Dispose();
            if (_contactFoot.IsCreated) _contactFoot.Dispose();
            if (_contactFootHeight.IsCreated) _contactFootHeight.Dispose();
            if (_chordPoints.IsCreated) _chordPoints.Dispose();
            if (_chordTriangles.IsCreated) _chordTriangles.Dispose();
            if (_chordOf.IsCreated) _chordOf.Dispose();
            if (_chordLargest.IsCreated) _chordLargest.Dispose();
            if (_chordWorn.IsCreated) _chordWorn.Dispose();
            if (_chordBound.IsCreated) _chordBound.Dispose();
            if (_noBrim.IsCreated) { _noBrim.Dispose(); _noFloors.Dispose(); _noGuard.Dispose(); }
            if (_noIndices.IsCreated) { _noContactValues.Dispose(); _noIndices.Dispose(); }
        }
    }
}
