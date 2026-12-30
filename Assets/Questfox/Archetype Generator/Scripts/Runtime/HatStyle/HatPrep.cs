using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace QFS
{
    // The maps a hat wearer's build reads that depend only on its own head, hat and hair (the hat fit, the head and hair
    // maps of the hair under the hat, the skin kept under the hat) are made on a job worker as soon as the build has
    // planned, instead of on the main thread when the first part needs them. A crowd's characters then have them made
    // side by side, and a streamed character's frames are not held up by them. The same functions make them from the
    // same data, in plain C# (not Burst compiled), so every map, and so every mesh, is exactly what the main thread made.
    // Where there are no workers (WebGL) nothing is started and the maps are made on the main thread as before.
    //
    // A worker may not use the Mesh API or load assets, so what the maps read of the meshes is copied on the main thread
    // when the job starts (HatMeshCopy), and the part and body assets are looked up there and handed to the job (Part,
    // Body). The geometry build waits for the job before it reads any map of the character (Wait); a streamed build
    // gives the frame back while it runs (Ready).
    internal static class HatPrep
    {
        // Off: everything is made on the main thread as before (for comparing; nothing in the product sets it).
        internal static bool Enabled = true;

        sealed class Work
        {
            public ResolvedCharacter Resolved;
            public CharacterCatalogSO Catalog;
            public Inputs Inputs;
            public bool Fit, Reaction, Tuck, Glasses, Room;
            // The LOD levels the build plans: each level's hair field (its hat map and the press) is made in the job too.
            public int[] Levels;
            // The first job of a character also makes the field under the hat as made (a later one only more levels).
            public bool MadeAhead;
            // ... and the hair pieces' cases (HatHairReaction.PiecesAhead).
            public bool Pieces;
            // A single character built at once: only the skin tuck's map, made beside the main thread's hair maps
            // (StartTuck). Only the tuck waits for it; the main thread's own maps go on as before.
            public bool Side;
            public float[] Scalp;
            public JobHandle Handle;
            public GCHandle Pin;
            public bool Done;
            public Exception Failure;
        }

        // What a worker reads instead of the catalog's asset lists (which load on first use) and the Mesh API.
        sealed class Inputs
        {
            public readonly Dictionary<int, CompiledPartSO> Parts = new Dictionary<int, CompiledPartSO>();
            public readonly Dictionary<int, CompiledBody> Bodies = new Dictionary<int, CompiledBody>();
            public readonly Dictionary<Mesh, HatMeshCopy> Meshes = new Dictionary<Mesh, HatMeshCopy>(new SameObject());
            public HatMeridians Meridians;
            public HatFinishStencil Stencil;
        }

        // Meshes by reference: Unity's own equality asks the engine, which a worker may not.
        sealed class SameObject : IEqualityComparer<Mesh>
        {
            public bool Equals(Mesh a, Mesh b) => ReferenceEquals(a, b);
            public int GetHashCode(Mesh mesh) => RuntimeHelpers.GetHashCode(mesh);
        }

        [ThreadStatic] static Inputs _inputs;
        static readonly ConditionalWeakTable<ResolvedCharacter, Work> Works = new ConditionalWeakTable<ResolvedCharacter, Work>();
        // Started and not yet waited for (their handles are completed and their pins freed on the main thread).
        static readonly List<Work> Running = new List<Work>();

        struct PrepJob : IJob
        {
            public GCHandle Work;
            public void Execute() => Run((Work)Work.Target);
        }

        // True inside a job (on a worker, or run on the main thread while waited for): no Mesh API, no asset loading
        // and no jobs of its own there.
        internal static bool OnWorker => JobsUtility.IsExecutingJob;
        internal static HatMeridians Meridians => _inputs != null ? _inputs.Meridians : CharacterRuntimeHost.Instance.Content.Meridians;
        internal static HatFinishStencil FinishStencil => _inputs != null ? _inputs.Stencil : CharacterRuntimeHost.Instance.Content.FinishStencil;

        // The map grids' own work (DirectionGridWork) is done in one plain loop: inside a job, and on the main thread
        // while map jobs run (spread over the workers it would wait behind them; the main thread does it sooner alone).
        // The same result either way.
        internal static bool GridsInline
        {
            get
            {
                if (OnWorker) return true;
                Sweep();
                foreach (var work in Running) if (!work.Side) return true;
                return false;
            }
        }

        internal static CompiledPartSO Part(CharacterCatalogSO catalog, int index)
        {
            var inputs = _inputs;
            if (inputs == null) return catalog.PartAssets[index];
            return inputs.Parts.TryGetValue(index, out var part) ? part : throw new InvalidOperationException("Part " + index + " was not handed to the hat map job");
        }

        internal static CompiledBody Body(CharacterCatalogSO catalog, int index)
        {
            var inputs = _inputs;
            if (inputs == null) return catalog.BodyAssets[index];
            return inputs.Bodies.TryGetValue(index, out var body) ? body : throw new InvalidOperationException("Body " + index + " was not handed to the hat map job");
        }

        // What the maps read of a mesh: copied for the job beforehand, read anew on the main thread (as it always was).
        internal static HatMeshCopy Mesh(Mesh mesh)
        {
            var inputs = _inputs;
            if (inputs == null) return HatMeshCopy.Read(mesh);
            if (ReferenceEquals(mesh, null)) return null;
            return inputs.Meshes.TryGetValue(mesh, out var copy) ? copy : throw new InvalidOperationException("A mesh was not copied for the hat map job");
        }

        // The copies of the meshes the jobs read, kept per mesh for the catalog they were read under: a mesh asset's data does
        // not change while the catalog stays the same, so the jobs of a crowd read one copy of each mesh instead of one per
        // character (each reader takes its own copy of what it changes, HatMeshCopy.Shared). Main thread.
        static ConditionalWeakTable<Mesh, HatMeshCopy> _copies = new ConditionalWeakTable<Mesh, HatMeshCopy>();
        static string _copiesCatalog;

        static HatMeshCopy CopyFor(Mesh mesh, CharacterCatalogSO catalog)
        {
            if (mesh == null) return null;
            if (!string.Equals(_copiesCatalog, catalog.CatalogHash, StringComparison.Ordinal))
            {
                _copies = new ConditionalWeakTable<Mesh, HatMeshCopy>();
                _copiesCatalog = catalog.CatalogHash;
            }
            if (_copies.TryGetValue(mesh, out var copy)) return copy;
            copy = HatMeshCopy.Read(mesh);
            copy.Shared = true;
            _copies.Add(mesh, copy);
            return copy;
        }

        // Starts the job for this character if it has maps to make that are not made yet. Main thread, once its parts are
        // loaded (the build's planning step).
        public static void Start(ResolvedCharacter resolved, CharacterCatalogSO catalog, int[] levels = null)
        {
            Sweep();
            if (!Enabled || resolved == null || catalog == null || JobsUtility.JobWorkerCount == 0) return;
            if (Works.TryGetValue(resolved, out var earlier))
            {
                // A later pass of the same character (its other LOD levels, streamed in after the first ones): their hat
                // maps in a job of their own, once the first job is done.
                if (earlier.Done || earlier.Handle.IsCompleted) StartLevels(resolved, catalog, levels, earlier);
                return;
            }
            bool hat = !string.IsNullOrEmpty(resolved.HatDefinitionId);
            bool fit = hat && resolved.HatFits && !HatFit.HasField(resolved);
            bool reaction = hat && resolved.HairReacts && !HatHairReaction.HasHeadMaps(resolved);
            // A hat style drag step keeps the skin tucked as it was (ResolvedCharacter.TuckSource): no tuck to make.
            bool tuck = hat && resolved.TuckSource == null && HatSkinTuck.AppliesTo(resolved, catalog) && !HatSkinTuck.HasMap(resolved);
            // Whether a styled hat pushes the glasses down, and how far (HatGlassesRoom): measured on the face as needed.
            var asked = resolved.GlassesRoomAsked;
            bool room = asked != null && !asked.Done;
            // Lowered glasses are placed by measuring them on the face (GlassesPlacement.Analyse), with or without a hat.
            bool glasses = !room && resolved.GlassesDefinitionId != null && resolved.GlassesDown > 0f && !GlassesPlacement.HasAnalysis(resolved);
            if (!fit && !reaction && !tuck && !glasses && !room) return;
            var body = catalog.BodyAssets[resolved.BodyIndex];
            if (body == null || !HatStylePlacement.TryHeadRest(body, out _)) return;
            if (glasses || room) GlassesPlacement.ReadEyeBones(body);
            var inputs = new Inputs();
            inputs.Bodies[resolved.BodyIndex] = body;
            // Every part the maps read (the hat, the hair, the body's own) at full detail, its mesh copied here.
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId != resolved.HatDefinitionId && part.DefinitionId != resolved.GlassesDefinitionId && part.Category != (int)PartCategory.Hair
                    && part.Role != (int)PartRole.BodyPart) continue;
                if (inputs.Parts.ContainsKey(part.PartIndex)) continue;
                var asset = catalog.PartAssets[part.PartIndex];
                inputs.Parts[part.PartIndex] = asset;
                var mesh = asset.GeometryAt(0).SourceMesh;
                if (!ReferenceEquals(mesh, null) && !inputs.Meshes.ContainsKey(mesh)) inputs.Meshes.Add(mesh, CopyFor(mesh, catalog));
            }
            // The hat's meshes of the planned levels (its full-detail one is copied above).
            if (reaction && levels != null && !resolved.HatMapsFromTop)
                foreach (var part in resolved.Parts)
                {
                    if (part.DefinitionId != resolved.HatDefinitionId) continue;
                    var asset = inputs.Parts[part.PartIndex];
                    foreach (int level in levels)
                    {
                        var mesh = asset.GeometryAt(Mathf.Clamp(level, 0, asset.LevelVariants.Length - 1)).SourceMesh;
                        if (!ReferenceEquals(mesh, null) && !inputs.Meshes.ContainsKey(mesh)) inputs.Meshes.Add(mesh, CopyFor(mesh, catalog));
                    }
                }
            // The hair pieces' cases (HatHairReaction.PiecesAhead), unless a lab notes them.
            bool pieces = reaction && levels != null && !resolved.HatMapsFromTop && HatHairReaction.LabPieceNotes == null;
            // Shared tables the maps read, made here once.
            _ = DirectionGrid.Directions;
            var work = new Work { Resolved = resolved, Catalog = catalog, Inputs = inputs, Fit = fit, Reaction = reaction, Tuck = tuck, Glasses = glasses, Room = room,
                // Levels that read the top level's hat map (HatMapsFromTop) need only its full-detail mesh, copied above.
                Levels = reaction ? levels : null, MadeAhead = !resolved.HatMapsFromTop, Pieces = pieces };
            Works.Add(resolved, work);
            Schedule(work);
        }

        static bool _firstCallsMade;

        // A compiled static method that plain C# calls directly (the map functions call many of them) is compiled at
        // its first call. In the editor, when that first call comes from a job worker, the method can run as plain C#
        // instead, on every thread and until scripts are loaded again, and plain C# rounds differently from the
        // compiled code. So the main thread makes the first call of each one (with dry set they do nothing) before the
        // first map job starts: that call waits for the compiled code.
        static void FirstCalls()
        {
            if (_firstCallsMade) return;
            _firstCallsMade = true;
            HatFit.FirstCalls(); HatHairReaction.FirstCalls(); HatNativeKernels.Direct.FirstCalls(); HatMapsDirect.FirstCalls();
            FaceTriangleIndex.FirstCalls(); SpeechCompiler.FirstCalls(); SpeechRecordedAlignment.FirstCalls();
        }

        static void Schedule(Work work)
        {
            FirstCalls();
            // The job reads its own set of the shared tables: a job worker cannot read the ones that a job scheduled by the
            // main thread is holding (a hat level's jobs).
            var content = CharacterRuntimeHost.Instance.Content;
            work.Inputs.Meridians = content.JobMeridians;
            work.Inputs.Stencil = HatStyleRuntime.Enabled ? content.JobFinishStencil : null;
            work.Pin = GCHandle.Alloc(work);
            work.Handle = new PrepJob { Work = work.Pin }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            Running.Add(work);
        }

        // A single character built at once (the creator, a hat style dragged) whose body and hair are both built again: the
        // skin tuck's map is made on a worker while the main thread makes the hair's maps, instead of one after the other.
        // Only when the head the tuck measures against is made already (its scalp map), so that only the hat's own meshes
        // are copied; the hat fit field it reads is made here first, on the main thread, as the hat's build would.
        public static void StartTuck(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            Sweep();
            if (!Enabled || resolved == null || catalog == null || JobsUtility.JobWorkerCount == 0 || resolved.MapSource != null) return;
            if (Works.TryGetValue(resolved, out _) || !HatSkinTuck.AppliesTo(resolved, catalog) || HatSkinTuck.HasMap(resolved)) return;
            var body = catalog.BodyAssets[resolved.BodyIndex];
            if (body == null || !HatStylePlacement.TryHeadRest(body, out _)) return;
            var scalp = HatSkinTuck.HeldScalp(resolved, catalog);
            if (scalp == null) return;
            if (resolved.HatFits) HatFit.FieldFor(resolved, catalog);
            var inputs = new Inputs();
            inputs.Bodies[resolved.BodyIndex] = body;
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId != resolved.HatDefinitionId || inputs.Parts.ContainsKey(part.PartIndex)) continue;
                var asset = catalog.PartAssets[part.PartIndex];
                inputs.Parts[part.PartIndex] = asset;
                var mesh = asset.GeometryAt(0).SourceMesh;
                if (!ReferenceEquals(mesh, null) && !inputs.Meshes.ContainsKey(mesh)) inputs.Meshes.Add(mesh, CopyFor(mesh, catalog));
            }
            if (inputs.Parts.Count == 0) return;
            var work = new Work { Resolved = resolved, Catalog = catalog, Inputs = inputs, Tuck = true, Side = true, Scalp = scalp };
            Works.Add(resolved, work);
            Schedule(work);
        }

        // The hat maps of LOD levels a later pass builds (each level's hat map; the press and the head and hair maps are
        // the ones the character holds), when nothing else is left to make: only that level's hat meshes are copied.
        static void StartLevels(ResolvedCharacter resolved, CharacterCatalogSO catalog, int[] levels, Work earlier)
        {
            if (levels == null || earlier.Failure != null || !resolved.HairReacts || resolved.HatMapsFromTop || resolved.MapSource != null) return;
            if (!earlier.Done) { Finish(earlier); Running.Remove(earlier); }
            if (!HatHairReaction.HoldsPress(resolved) || resolved.HatFits && !HatFit.HasField(resolved)) return;
            var missing = new List<int>();
            foreach (int level in levels) if (!HatHairReaction.HasField(resolved, level)) missing.Add(level);
            if (missing.Count == 0) return;
            var body = catalog.BodyAssets[resolved.BodyIndex];
            if (body == null || !HatStylePlacement.TryHeadRest(body, out _)) return;
            var inputs = new Inputs();
            inputs.Bodies[resolved.BodyIndex] = body;
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId != resolved.HatDefinitionId || inputs.Parts.ContainsKey(part.PartIndex)) continue;
                var asset = catalog.PartAssets[part.PartIndex];
                inputs.Parts[part.PartIndex] = asset;
                foreach (int level in missing)
                {
                    var mesh = asset.GeometryAt(Mathf.Clamp(level, 0, asset.LevelVariants.Length - 1)).SourceMesh;
                    if (!ReferenceEquals(mesh, null) && !inputs.Meshes.ContainsKey(mesh)) inputs.Meshes.Add(mesh, CopyFor(mesh, catalog));
                }
            }
            if (inputs.Parts.Count == 0) return;
            var work = new Work { Resolved = resolved, Catalog = catalog, Inputs = inputs, Levels = missing.ToArray() };
            Works.Remove(resolved);
            Works.Add(resolved, work);
            Schedule(work);
        }

        static void Run(Work work)
        {
            var before = _inputs;
            _inputs = work.Inputs;
            try
            {
                if (work.Fit) HatFit.FieldFor(work.Resolved, work.Catalog);
                if (work.Reaction) HatHairReaction.HeadMapsFor(work.Resolved, work.Catalog);
                if (work.Levels != null) HatHairReaction.FieldsAhead(work.Resolved, work.Catalog, work.Levels);
                if (work.Levels != null && work.MadeAhead) HatHairReaction.AsMadeAhead(work.Resolved, work.Catalog);
                if (work.Levels != null && work.MadeAhead && work.Pieces) HatHairReaction.PiecesAhead(work.Resolved, work.Catalog);
                if (work.Tuck) { if (work.Side) HatSkinTuck.MapAhead(work.Resolved, work.Catalog, work.Scalp); else HatSkinTuck.MapFor(work.Resolved, work.Catalog); }
                if (work.Glasses) GlassesPlacement.Analyse(work.Resolved, work.Catalog, work.Resolved.GlassesDefinitionId, out _);
                if (work.Room) work.Resolved.GlassesRoomAsked.Down();
            }
            catch (Exception failure) { work.Failure = failure; }
            finally { _inputs = before; }
        }

        // False while this character's map job still runs (a streamed build waits a frame).
        public static bool Ready(ResolvedCharacter resolved) =>
            resolved == null || !Works.TryGetValue(resolved, out var work) || work.Done || work.Handle.IsCompleted;

        // Before the main thread reads any map of the character: its job is done (waited for if need be). Whatever a job
        // that failed had not finished is made on the main thread, as before.
        public static void Wait(ResolvedCharacter resolved, bool tuck = false)
        {
            if (resolved == null || OnWorker || !Works.TryGetValue(resolved, out var work) || work.Done) return;
            if (work.Side && !tuck) return;
            Finish(work);
            Running.Remove(work);
        }

        static void Finish(Work work)
        {
            work.Done = true;
            work.Handle.Complete();
            if (work.Pin.IsAllocated) work.Pin.Free();
            work.Inputs = null;
            if (work.Failure != null) Debug.LogWarning("[ArchetypeGenerator] A hat map job failed; its maps are made on the main thread instead: " + work.Failure);
        }

        // Jobs that have ended, of builds that may never ask for them (cancelled, superseded): completed and let go.
        static void Sweep()
        {
            for (int i = Running.Count - 1; i >= 0; i--)
                if (Running[i].Handle.IsCompleted) { Finish(Running[i]); Running.RemoveAt(i); }
        }

        internal static void CompleteAll()
        {
            foreach (var work in Running) Finish(work);
            Running.Clear();
        }

        // What a hat wearer's build held of its maps, let go once nothing left to build reads it (CharacterAssembly, after
        // each build of the character): the fields of the LOD levels just built (their own hat maps) and the field under
        // the hat as made; once no level is left to build (all), every map the character holds (hair reaction, fit, skin
        // tuck) and its job's record. A crowd of hat wearers held about 4 MB each for as long as they existed. Each map is
        // a function of the character's parts, shape and hat style alone: a later build of the same character (an export,
        // a level built again) makes it again, the same. The glasses' measuring is kept (small, and read by the keys).
        // It is noted here and done once no build is running (LetGoNow): letting a crowd's maps go while the crowd still
        // streamed in made single frames longer (the garbage collector's work while the rest builds), and no frame is
        // built meanwhile anyway. A character whose job still runs (a level pass whose groups were all made already) is
        // let go at a later call, once the job has ended.
        static readonly List<(ResolvedCharacter Resolved, int Levels, bool All)> Later = new List<(ResolvedCharacter, int, bool)>();

        internal static void LetGo(ResolvedCharacter resolved, int builtLevels, bool all)
        {
            if (resolved == null || OnWorker) return;
            Later.Add((resolved, builtLevels, all));
        }

        internal static bool LettingGo => Later.Count > 0;

        // Main thread, while no build runs (CharacterAssembly after the last build, CharacterRuntimeHost every frame).
        internal static void LetGoNow()
        {
            if (Later.Count == 0 || OnWorker) return;
            for (int i = 0; i < Later.Count; i++)
            {
                var later = Later[i];
                if (Works.TryGetValue(later.Resolved, out var work) && !work.Done)
                {
                    if (!work.Handle.IsCompleted) continue;
                    Finish(work);
                    Running.Remove(work);
                }
                Later.RemoveAt(i--);
                LetGoOf(later.Resolved, later.Levels, later.All);
            }
        }

        static void LetGoOf(ResolvedCharacter resolved, int builtLevels, bool all)
        {
            HatHairReaction.LetGo(resolved, builtLevels, all);
            if (!all) return;
            HatFit.LetGo(resolved);
            HatSkinTuck.LetGo(resolved);
            Works.Remove(resolved);
        }
    }

    // What the hat maps read of a mesh, copied on the main thread (the Mesh API is not for workers).
    internal sealed class HatMeshCopy
    {
        public bool Readable;
        // A job's copy, read by every map of the job: handed out as copies, as the readers change what they get.
        public bool Shared;
        public Vector3[] Vertices;
        public Matrix4x4[] Bindposes;
        // Per submesh its indices (null: not triangles), and every triangle submesh's indices in submesh order.
        public int[][] Submeshes;
        public int[] Triangles;

        public static HatMeshCopy Read(Mesh mesh)
        {
            if (mesh == null) return null;
            var copy = new HatMeshCopy { Readable = mesh.isReadable };
            if (!copy.Readable) return copy;
            copy.Bindposes = mesh.bindposes;
            copy.Vertices = mesh.vertices;
            copy.Submeshes = new int[mesh.subMeshCount][];
            var indices = new List<int>();
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                if (mesh.GetTopology(submesh) != MeshTopology.Triangles) continue;
                copy.Submeshes[submesh] = mesh.GetIndices(submesh);
                indices.AddRange(copy.Submeshes[submesh]);
            }
            copy.Triangles = indices.ToArray();
            return copy;
        }
    }
}
