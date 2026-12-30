using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        // A fitted hat's map of one LOD level. The main thread and a hat map job (HatPrep) both make it here, so a
        // character's meshes do not depend on where its maps were made.
        static HatMap BuildFittedHat(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, int level, float[] head, HatFit.Field fit)
        {
            using var hat = HatLevel.Make(resolved, catalog, body, headRest, pivot, parts, level, head, MapAllocator);
            using var atLeast = new NativeArray<float>(Hidden(head), MapAllocator);
            using var directions = new NativeArray<Vector3>(DirectionGrid.Directions, MapAllocator);
            var map = fit.Allocate(MapAllocator);
            try
            {
                hat.Schedule(hat.Place(map), pivot, HatStylePlacement.RigMatrix(resolved.HatStyle, pivot).inverse, atLeast, directions.Reinterpret<float3>(), HatPrep.FinishStencil).Complete();
                return hat.Map(new float[DirectionGrid.Count], new float[DirectionGrid.Count], new float[DirectionGrid.Count], level == 0 ? new float[HatOverhead.Cells * HatOverhead.Cells] : null);
            }
            finally { HatFit.Field.Dispose(ref map); }
        }

        internal sealed class Chain : IDisposable
        {
            readonly string _key;
            readonly List<HatLevel> _levels = new List<HatLevel>();
            readonly List<LevelMaps> _outs = new List<LevelMaps>();
            NativeArray<float> _atLeast, _scalp, _skull, _hairTop, _press;
            NativeArray<float3> _directions;
            HatFitMap _fit;
            readonly float[] _pressOut = new float[PressWidth * PressHeight * 2];
            int _version;

            Chain(string key) { _key = key; }

            internal static Chain Prepare(Chain chain, ResolvedCharacter resolved, CharacterCatalogSO catalog, IEnumerable<int> levels, bool run = false)
            {
                var wanted = new SortedSet<int>(levels);
                if (!HatStyleRuntime.Enabled || HatPrep.OnWorker || !resolved.HairReacts || resolved.HatMapsFromTop || LabLeavesHair || LabBrim == 1 || wanted.Count == 0)
                {
                    chain?.Dispose();
                    return null;
                }
                HatPrep.Wait(resolved);
                var box = Fields.GetValue(resolved, _ => new FieldBox());
                var site = SiteFor(resolved, catalog, box, false);
                if (site == null || site.Fit == null) { chain?.Dispose(); return null; }
                if (UnderRoofOnly(resolved, catalog, site)) { chain?.Dispose(); return null; }
                var hair = HairOf(resolved, catalog, box, site);
                string key = site.HatBasis;
                if (chain == null || chain._key != key)
                {
                    chain?.Dispose();
                    chain = new Chain(key);
                    try { chain.Build(site, hair); }
                    catch { chain.Dispose(); throw; }
                }
                if (!run && LabAsMade == 0 && LabRound4 == 0)
                {
                    BodySlab body = null;
                    BodySlab Slab() => body ??= BodySlabFor(resolved, catalog, site.Pivot);
                    foreach (int part in site.HairParts)
                    {
                        var free = FreeTop(resolved, catalog, site.ScalpKey, site.Scalp, site.Pivot, part);
                        if (free?.Group == null || free.Groups == 0) continue;
                        MadePieces(resolved, catalog, part, free, box, Slab);
                        for (int g = 0; g < free.Groups; g++)
                            if (Hangs(free.Topology[g].Drop, free.Topology[g].Width)) LowPathFor(free, g, site.ScalpKey, site.Scalp, site.Pivot, Slab());
                    }
                }
                try { chain.Add(resolved, catalog, site, wanted); }
                catch { chain.Dispose(); throw; }
                if (run) chain.Run(resolved, box, site, hair, wanted);
                return chain;
            }

            void Build(Site site, float[] hair)
            {
                _fit = site.Fit.Allocate(Allocator.Persistent);
                _atLeast = new NativeArray<float>(Hidden(site.Head), Allocator.Persistent);
                _directions = new NativeArray<Vector3>(DirectionGrid.Directions, Allocator.Persistent).Reinterpret<float3>();
                _scalp = new NativeArray<float>(site.Scalp, Allocator.Persistent);
                _skull = new NativeArray<float>(site.Skull, Allocator.Persistent);
                _hairTop = new NativeArray<float>(hair, Allocator.Persistent);
                _press = new NativeArray<float>(_pressOut.Length, Allocator.Persistent);
            }

            void Add(ResolvedCharacter resolved, CharacterCatalogSO catalog, Site site, SortedSet<int> levels)
            {
                foreach (int index in levels)
                {
                    if (_levels.Exists(level => level.Index == index)) continue;
                    _levels.Add(HatLevel.Make(resolved, catalog, site.Body, site.HeadRest, site.Pivot, site.HatParts, index, site.Head, Allocator.Persistent));
                    _outs.Add(new LevelMaps(index == 0));
                }
            }

            void Run(ResolvedCharacter resolved, FieldBox box, Site site, float[] hair, SortedSet<int> wanted)
            {
                var fit = site.Fit.Settings;
                fit.Wear = _fit.Wear; fit.FirstHit = _fit.FirstHit; fit.RigidZone = _fit.RigidZone;
                fit.Skull = _fit.Skull; fit.LengthOfAzimuth = _fit.LengthOfAzimuth; fit.AzimuthOfLength = _fit.AzimuthOfLength;
                fit.Scalp = _fit.Scalp;
                var pivot = site.Pivot;
                var hatToRig = HatStylePlacement.RigMatrix(resolved.HatStyle, pivot);
                var rigToHat = hatToRig.inverse;
                var stencil = CharacterRuntimeHost.Instance.Content.FinishStencil;
                JobHandle done = default;
                HatLevel top = null;
                foreach (var level in _levels)
                {
                    if (!wanted.Contains(level.Index)) continue;
                    var placed = level.Place(fit);
                    var handle = level.Schedule(placed, pivot, rigToHat, _atLeast, _directions, stencil);
                    if (level.Index == 0 && level.Any)
                    {
                        top = level;
                        handle = new HatHairFieldJob
                        {
                            HatRaw = LabPressOpen == 1 ? level.Open : level.Raw, Scalp = _scalp, Skull = _skull, HairTop = _hairTop, Press = _press,
                            Frame = HatFrame.From(float4x4.identity), Pivot = pivot, Room = RoomFor(0), Fade = NoCarry,
                            Width = DirectionGrid.Width, Height = DirectionGrid.Height, PressWidth = PressWidth, PressHeight = PressHeight
                        }.Schedule(handle);
                    }
                    done = JobHandle.CombineDependencies(done, handle);
                }
                JobHandle.ScheduleBatchedJobs();
                done.Complete();
                _version++;
                var maps = new HatMap[_levels.Count];
                for (int i = 0; i < _levels.Count; i++)
                    if (wanted.Contains(_levels[i].Index)) maps[i] = _levels[i].Map(_outs[i].Raw, _outs[i].Open, _outs[i].Hard, _outs[i].Under);
                if (top != null)
                {
                    _press.CopyTo(_pressOut);
                    if (LabPastRims == 1) Array.Clear(_pressOut, PressWidth * PressHeight, PressWidth * PressHeight);
                    box.Press = _pressOut;
                    box.RimUnder = BandRule(site.Profile, resolved.HatStyle) ? maps[_levels.IndexOf(top)].Under : null;
                    box.RimUnderMade = true;
                }
                for (int i = 0; i < _levels.Count; i++)
                {
                    var hat = maps[i];
                    if (hat == null || box.Press == null) continue;
                    box.Levels[_levels[i].Index] = new Field
                    {
                        Press = box.Press, HatRaw = LabPressOpen == 1 ? hat.Open : hat.Raw, HatOpen = hat.Open, HatHard = hat.Hard, Under = hat.Under, Rim = hat.Rim,
                        RimUnder = box.RimUnder, Scalp = site.Scalp, Skull = site.Skull, HairTop = hair, Pivot = pivot, HatToRig = hatToRig, RigToHat = rigToHat,
                        Frame = Matrix4x4.identity, ScalpKey = site.ScalpKey, Version = _version,
                        NativePress = LabPastRims == 1 ? default : _press, NativeRaw = LabPressOpen == 1 ? _levels[i].Open : _levels[i].Raw, NativeHard = _levels[i].Hard,
                        NativeOpen = _levels[i].Open, NativeUnder = _levels[i].Under
                    };
                }
            }

            public void Dispose()
            {
                foreach (var level in _levels) level.Dispose();
                _levels.Clear();
                if (_atLeast.IsCreated) _atLeast.Dispose();
                if (_directions.IsCreated) _directions.Dispose();
                if (_scalp.IsCreated) _scalp.Dispose();
                if (_skull.IsCreated) _skull.Dispose();
                if (_hairTop.IsCreated) _hairTop.Dispose();
                if (_press.IsCreated) _press.Dispose();
                if (_fit.Wear.IsCreated) HatFit.Field.Dispose(ref _fit);
            }
        }

        internal static RasterJob Raster(NativeArray<float3> points, NativeArray<int> triangles, NativeArray<float3> directions, NativeArray<float> atLeast, NativeArray<float> grid, float3 center,
            NativeArray<int2> edges = default, NativeArray<int> faceEdges = default)
        {
            var meridians = HatPrep.Meridians;
            return new RasterJob { Points = points, Triangles = triangles, Directions = directions, AtLeast = atLeast, Grid = grid, Center = center,
                Edges = edges.IsCreated ? edges : meridians.NoEdges, FaceEdges = faceEdges.IsCreated ? faceEdges : meridians.NoFaceEdges,
                Across = meridians.Across, Along = meridians.Along, TanRow = meridians.TanRow, Secant = meridians.Secant, RowLookup = meridians.RowLookup };
        }
    }
}
