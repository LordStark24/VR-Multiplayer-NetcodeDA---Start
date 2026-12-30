using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterBuildService
    {
        private readonly CharacterContent _content;
        private readonly GeometryStore _store;
        private readonly CharacterRigPool _pool;
        private readonly List<GeometryStore.Entry> _abandoned = new List<GeometryStore.Entry>();
        private int _abandonedCursor;

        public CharacterBuildService(CharacterContent content, GeometryStore store, CharacterRigPool pool)
        {
            _content = content;
            _store = store;
            _pool = pool;
        }

        public CharacterBuildScheduler Scheduler { get; set; }
        public CharacterContent Content => _content;
        public GeometryStore Store => _store;
        public CharacterRigPool Pool => _pool;

        internal GeometryArtifact AcquireGeometryNow(RenderGroupPlan group, ResolvedCharacter resolved, GeometryKey key = null)
        {
            key ??= BuildKey(group, resolved, _content.Catalog);
            if (_store.TryGetReady(key, out var cached)) return _store.Lease(cached);
            if (_store.TryStartBuild(key, out var entry))
            {
                entry.Group = group; entry.Resolved = resolved; entry.Views = new Dictionary<int, MeshSourceView>();
            }
            var operation = new CharacterBuildOperation { Request = new CharacterBuildRequest { Resolved = resolved, AddsLevels = true } };
            operation.LeasedArtifacts.Add(null);
            operation.Awaiting.Add(new CharacterBuildOperation.AwaitingBuild(entry, 0));
            try
            {
                while (operation.Awaiting.Count > 0) StepJobsPending(operation, double.MaxValue);
                return operation.LeasedArtifacts[0];
            }
            catch { ReleaseOperation(operation); throw; }
        }

        public CharacterBuildOperation BeginBuild(CharacterBuildRequest request)
        {
            if (!_content.TryLoad(out string error))
                throw new InvalidOperationException(error);
            request.Bounds ??= new CharacterBounds();
            return new CharacterBuildOperation { Request = request, Current = CharacterBuildOperation.Stage.AcquiringRig };
        }

        public void CompleteImmediately(CharacterBuildOperation operation)
        {
            while (!operation.IsTerminal)
            {
                foreach (var waiting in operation.Awaiting) waiting.Entry.Build?.CompleteNativeWork();
                StepOperation(operation, double.MaxValue);
            }
        }

        // Steps the operation through its planning (parts loaded, plan made, a hat wearer's map job started), so that a
        // batch built at once has every character's map jobs running side by side before the first one is prepared.
        public void PlanAhead(CharacterBuildOperation operation)
        {
            operation.PlannedAhead = true;
            while (!operation.IsTerminal && (operation.Current == CharacterBuildOperation.Stage.AcquiringRig || operation.Current == CharacterBuildOperation.Stage.Planning))
                StepOperation(operation, double.MaxValue);
        }

        public void ScheduleNativeWork(CharacterBuildOperation operation)
        {
            operation.SchedulingNative = true;
            try
            {
                while (!operation.IsTerminal)
                {
                    // Done when every group this build waits for has its jobs scheduled. A build that is already making
                    // meshes (CreatingMeshes) is past that point too: it cannot be stepped on here, so it must not be waited for.
                    bool scheduling = operation.Current == CharacterBuildOperation.Stage.JobsPending || operation.Current == CharacterBuildOperation.Stage.CreatingMeshes;
                    if (scheduling && operation.Awaiting.TrueForAll(waiting =>
                        waiting.Entry.State != GeometryStore.EntryState.Building || waiting.Entry.Build != null && waiting.Entry.Build.PreparationComplete)) return;
                    StepOperation(operation, double.MaxValue);
                }
            }
            finally { operation.SchedulingNative = false; }
        }

        public bool StepOperation(CharacterBuildOperation operation, double remainingMs)
        {
            if (operation.IsTerminal)
                return true;
            try
            {
                switch (operation.Current)
                {
                    case CharacterBuildOperation.Stage.AcquiringRig:
                        if (operation.Request.OwnsRig && operation.Request.Rig == null)
                        {
                            operation.Request.Rig = CharacterRigBinding.Bind(_pool.Rent(operation.Request.Body, operation.Request.ActorRoot).transform, operation.Request.Body);
                            operation.Request.Rig.ShellInstance.SetActive(false);
                        }
                        operation.Current = CharacterBuildOperation.Stage.Planning;
                        return true;
                    case CharacterBuildOperation.Stage.Planning:
                        StepPlanning(operation, remainingMs != double.MaxValue || operation.PlannedAhead);
                        return true;
                    case CharacterBuildOperation.Stage.AcquiringContent:
                        if (remainingMs == double.MaxValue)
                            while (operation.Current == CharacterBuildOperation.Stage.AcquiringContent)
                                StepAcquiringContent(operation, true);
                        else
                            return StepAcquiringContent(operation, false);
                        return true;
                    case CharacterBuildOperation.Stage.ReadingSources:
                        if (remainingMs == double.MaxValue)
                            while (operation.Current == CharacterBuildOperation.Stage.ReadingSources)
                                StepReadingSources(operation, remainingMs);
                        else
                            return StepReadingSources(operation, remainingMs);
                        return true;
                    case CharacterBuildOperation.Stage.CreatingMeshes:
                    case CharacterBuildOperation.Stage.JobsPending:
                        return StepJobsPending(operation, remainingMs);
                    case CharacterBuildOperation.Stage.Binding:
                        return StepBinding(operation, remainingMs);
                    case CharacterBuildOperation.Stage.Publishing:
                        StepPublishing(operation);
                        return true;
                    default:
                        return true;
                }
            }
            catch (Exception failure)
            {
                operation.Failure = failure;
                if (operation.Current == CharacterBuildOperation.Stage.Ready) throw;
                operation.Current = CharacterBuildOperation.Stage.Failed;
                Debug.LogException(failure);
                operation.Request.Completed?.Invoke(operation);
                return true;
            }
        }

        private void StepPlanning(CharacterBuildOperation operation, bool mapsAhead)
        {
            // Part-asset residency is real streamed main-thread work (first-touch Resources.Load in
            // the editor costs tens of ms per part), so it is acquired one part per quantum BEFORE
            // the planner reads part metadata — keeping every scheduler step inside the budget law.
            if (operation.PartCursor < operation.Request.Resolved.Parts.Count)
            {
                _ = _content.Catalog.PartAssets[operation.Request.Resolved.Parts[operation.PartCursor++].PartIndex];
                return;
            }
            // A hat wearer's maps of its own head start on a job worker now that its parts are loaded (HatPrep), when the
            // build is streamed over frames or part of a batch built at once; the geometry build waits for them where it
            // first reads them. A single character built at once makes them on the main thread, each spread over the
            // workers, which is sooner than one worker making them all. The directional hair method
            // (HatStyleRuntime.DirectionalHair) makes all its maps on the main thread: a map job reads hair it is not handed.
            if (operation.Request.SelectLevels != null) operation.Request.Levels = operation.Request.SelectLevels();
            operation.Plan = (operation.Request.FullPlan ?? CharacterDrawPlanner.Plan(operation.Request.Resolved, _content.Catalog, _content.Library, operation.Request.SeparateParts))
                .Select(operation.Request.Levels, !operation.Request.AddsLevels, operation.Request.KeptLevels);
            if (!HatStyleRuntime.DirectionalHair && mapsAhead && operation.Request.Resolved.MapSource == null)
            {
                operation.MapsAhead = true;
                var levels = new List<int>();
                foreach (var group in operation.Plan.Groups) if (!levels.Contains(group.LevelIndex)) levels.Add(group.LevelIndex);
                levels.Sort();
                HatPrep.Start(operation.Request.Resolved, _content.Catalog, levels.ToArray());
            }
            operation.GroupCursor = 0;
            operation.LeasedArtifacts.Clear();
            for (int i = 0; i < operation.Plan.Groups.Count; i++)
                operation.LeasedArtifacts.Add(null);
            operation.Awaiting.Clear();
            void AddPages(RenderGroupPlan segment)
            {
                foreach (var pages in new[] { segment.BasePages, segment.MaskPages, segment.NormalPages })
                    foreach (int page in pages) if (page >= 0 && !operation.TexturePages.Contains(page)) operation.TexturePages.Add(page);
            }
            foreach (var group in operation.Plan.Groups)
            {
                if (group.Segments == null) AddPages(group);
                else foreach (var segment in group.Segments) AddPages(segment);
                foreach (var source in group.Sources)
                {
                    var descriptor = _content.Catalog.Materials[source.DescriptorIndex];
                    bool optimized = CharacterApparelProgram.Renders(descriptor)
                        && group.Kind != SegmentKind.PhysicsOwnedSegment && group.Kind != SegmentKind.ProtectedSegment;
                    var descriptors = optimized ? operation.OptimizedMaterialDescriptors : operation.MaterialDescriptors;
                    if (!descriptors.Contains(source.DescriptorIndex)) descriptors.Add(source.DescriptorIndex);
                }
            }
            operation.Current = CharacterBuildOperation.Stage.AcquiringContent;
        }

        private bool StepAcquiringContent(CharacterBuildOperation operation, bool immediate)
        {
            if (operation.ContentCursor == 0 && SkinDetailFeature.Enabled && operation.Request.Snapshot.SkinDetails.Drawn().HasEffect)
            {
                var body = _content.Catalog.Bodies[operation.Request.Resolved.BodyIndex];
                if (immediate) body.AcquireSkinDetailProfile();
                else if (!body.TryAcquireSkinDetailProfile()) return false;
            }
            if (operation.ContentCursor < operation.TexturePages.Count)
            {
                var page = _content.Library.Pages[operation.TexturePages[operation.ContentCursor]];
                if (immediate) { if (page.Array == null) throw new InvalidOperationException("Compiled texture page missing: " + page.ResourceAddress); }
                else if (!page.TryAcquireArray()) return false;
            }
            else if (operation.ContentCursor < operation.TexturePages.Count + operation.MaterialDescriptors.Count)
            {
                var material = _content.Catalog.Materials[operation.MaterialDescriptors[operation.ContentCursor - operation.TexturePages.Count]];
                if (immediate) { if (material.SourceMaterial == null) throw new InvalidOperationException("Compiled material missing: " + material.MaterialResourceAddress); }
                else if (!material.TryAcquireMaterial()) return false;
            }
            else if (operation.ContentCursor < operation.TexturePages.Count + operation.MaterialDescriptors.Count + operation.OptimizedMaterialDescriptors.Count)
            {
                var material = _content.Catalog.Materials[operation.OptimizedMaterialDescriptors[operation.ContentCursor - operation.TexturePages.Count - operation.MaterialDescriptors.Count]];
                if (immediate) { if (material.OptimizedMaterial == null) throw new InvalidOperationException("Compiled optimized material missing: " + material.OptimizedMaterialResourceAddress); }
                else if (!material.TryAcquireOptimizedMaterial()) return false;
            }
            else { operation.Current = CharacterBuildOperation.Stage.ReadingSources; return true; }
            operation.ContentCursor++;
            return true;
        }

        private bool StepReadingSources(CharacterBuildOperation operation, double remainingMs)
        {
            if (operation.GroupCursor == operation.Plan.Groups.Count)
            {
                if (remainingMs == double.MaxValue) TuckBeside(operation);
                operation.Current = CharacterBuildOperation.Stage.JobsPending;
                return true;
            }
            int groupIndex = operation.GroupCursor++;
            var group = operation.Plan.Groups[groupIndex];
            var key = KeyFor(group, operation.Request.Resolved, _content.Catalog);
            if (operation.Request.EditableHatStyle && HatStyleRuntime.Restyles(group, operation.Request.Resolved, _content.Catalog))
            {
                var kept = KeptExclusive(operation.Request, group, key);
                if (kept != null)
                {
                    operation.LeasedArtifacts[groupIndex] = _store.Lease(kept);
                    return true;
                }
                var entry = new GeometryStore.Entry { Key = key, Group = group, Resolved = operation.Request.Resolved,
                    Exclusive = true, WaiterCount = 1, Views = new Dictionary<int, MeshSourceView>() };
                operation.Awaiting.Add(new CharacterBuildOperation.AwaitingBuild(entry, groupIndex));
            }
            else if (_store.TryGetReady(key, out var cached)) operation.LeasedArtifacts[groupIndex] = _store.Lease(cached);
            else
            {
                if (_store.TryStartBuild(key, out var entry))
                {
                    entry.Group = group; entry.Resolved = operation.Request.Resolved;
                    entry.Views = new Dictionary<int, MeshSourceView>();
                }
                operation.Awaiting.Add(new CharacterBuildOperation.AwaitingBuild(entry, groupIndex));
            }
            return true;
        }

        // A single character built at once whose skin under the hat and hair under the hat are both built again (a hat
        // style dragged in the creator): the skin's map is made on a worker (HatPrep.StartTuck) while the main thread makes
        // the hair's fields of the levels it builds, which the geometry build then reads; the same maps either way.
        private void TuckBeside(CharacterBuildOperation operation)
        {
            if (HatStyleRuntime.Enabled) return;
            var resolved = operation.Request.Resolved;
            if (resolved.MapSource != null || resolved.TuckSource != null || !resolved.HairReacts || !HatSkinTuck.AppliesTo(resolved, _content.Catalog)) return;
            bool tucked = false;
            var hairLevels = new List<int>();
            foreach (var waiting in operation.Awaiting)
            {
                var entry = waiting.Entry;
                if (entry.State != GeometryStore.EntryState.Building || entry.Build != null || entry.Resolved != resolved) continue;
                foreach (var source in entry.Group.Sources)
                {
                    var part = _content.Catalog.Parts[source.PartIndex];
                    if (HatSkinTuck.Tucks(part)) tucked = true;
                    else if (part.Category == (int)PartCategory.Hair && !hairLevels.Contains(entry.Group.LevelIndex)) hairLevels.Add(entry.Group.LevelIndex);
                }
            }
            if (!tucked || hairLevels.Count == 0) return;
            HatPrep.StartTuck(resolved, _content.Catalog);
            foreach (int level in hairLevels) HatHairReaction.FieldFor(resolved, _content.Catalog, level);
        }

        private bool StepJobsPending(CharacterBuildOperation operation, double remainingMs)
        {
            if (operation.Awaiting.Count == 0) { operation.Current = CharacterBuildOperation.Stage.Binding; return true; }
            int index = operation.WaitingCursor++ % operation.Awaiting.Count;
            var waiting = operation.Awaiting[index];
            var entry = waiting.Entry;
            if (entry.State == GeometryStore.EntryState.Failed) throw new InvalidOperationException("Shared geometry build failed: " + entry.Key.Canonical);
            if (entry.State == GeometryStore.EntryState.Ready)
            {
                operation.LeasedArtifacts[waiting.GroupIndex] = _store.Lease(entry.Artifact);
                entry.WaiterCount--; operation.Awaiting.RemoveAt(index); return true;
            }
            try
            {
                if (entry.SourceCursor < entry.Group.Sources.Count)
                {
                    int partIndex = entry.Group.Sources[entry.SourceCursor].PartIndex;
                    if (!entry.Views.TryGetValue(partIndex, out var view))
                    {
                        entry.Views.Add(partIndex, _content.AcquireView(partIndex, entry.Group.Sources[entry.SourceCursor].VariantIndex));
                    }
                    else if (!view.IsReady) view.PrepareNext();
                    else entry.SourceCursor++;
                    return true;
                }
                if (entry.Resolved.FaceCapture != null)
                {
                    entry.Captures ??= new Dictionary<int, CapturePayloadView>();
                    foreach (var source in entry.Group.Sources)
                    {
                        if (entry.Captures.ContainsKey(source.PartIndex) || !CharacterDrawPlanner.Captures(entry.Resolved, _content.Catalog.Parts[source.PartIndex])) continue;
                        entry.Captures[source.PartIndex] = _content.AcquireCapture(source.PartIndex, source.VariantIndex);
                    }
                }
                if (entry.Build == null)
                {
                    entry.Build = GeometryBuild.BeginDeferred(entry.Group, entry.Key, _content.Catalog, entry.Resolved, entry.Views, entry.Exclusive, entry.Captures, _content.AdaptedShapes);
                    return true;
                }
                if (!entry.Build.PreparationComplete)
                {
                    if (remainingMs == double.MaxValue)
                        while (!entry.Build.PreparationComplete) entry.Build.PrepareNext();
                    else if (!HatPrep.Ready(entry.Resolved))
                        return false;
                    else
                        entry.Build.PrepareNext();
                    return true;
                }
                if (operation.SchedulingNative) return false;
                if (!entry.Build.JobsCompleted)
                {
                    if (remainingMs == double.MaxValue || operation.QuickJobs) entry.Build.CompleteNativeWork();
                    else return false;
                }
                operation.Current = CharacterBuildOperation.Stage.CreatingMeshes;
                if (entry.Build.TryFinish(out var built))
                {
                    var artifact = entry.Build.TakeArtifact();
                    artifact.FaceEligible = !(entry.Group.LevelIndex > 0 && entry.Group.Kind == SegmentKind.LevelComposite);
                    if (entry.Exclusive)
                    {
                        var views = entry.Views; var captures = entry.Captures; var group = entry.Group;
                        artifact.EditableBuild = entry.Build;
                        Action releaseSources = () => { ReleaseViews(views, group); ReleaseCaptures(captures, group); };
                        entry.Build.RetainSources(releaseSources);
                        entry.Build = null; entry.Views = null; entry.Captures = null;
                    }
                    if (!entry.Exclusive && entry.Group.LevelIndex > 0 && entry.Group.Kind == SegmentKind.LevelComposite
                        && !(HatStyleRuntime.DirectionalHair && entry.Resolved.HairReacts && entry.Group.Sources.Exists(s => _content.Catalog.Parts[s.PartIndex].Category == (int)PartCategory.Hair)))
                        artifact.ReleaseCpuCopy();
                    _store.PublishReady(entry, artifact);
                    ReleaseEntrySources(entry);
                }
                return true;
            }
            catch
            {
                AbandonEntrySources(entry); _store.PublishFailed(entry); throw;
            }
        }

        private void AbandonEntrySources(GeometryStore.Entry entry)
        {
            if (_abandoned.Contains(entry)) return;
            if (entry.Build == null || entry.Build.JobsCompleted) ReleaseEntrySources(entry);
            else _abandoned.Add(entry);
        }

        private void ReleaseEntrySources(GeometryStore.Entry entry)
        {
            entry.Build?.Dispose();
            entry.Build = null;
            ReleaseCaptures(entry.Captures, entry.Group);
            entry.Captures = null;
            // Read only while the entry builds: a ready entry, kept in the store for others, no longer keeps the character
            // it was built for (and the maps that character holds) alive.
            entry.Resolved = null;
            if (entry.Views == null) return;
            foreach (int partIndex in entry.Views.Keys)
                _content.ReleaseView(partIndex, entry.Group.Sources.Find(source => source.PartIndex == partIndex).VariantIndex);
            entry.Views = null;
        }

        public void ReleaseOperation(CharacterBuildOperation operation)
        {
            if (operation.StagingReleased) return;
            Scheduler?.Remove(operation);
            if (operation.ResourcesTransferred) return;
            operation.StagingReleased = true;
            operation.Cancel();
            bool addsLevels = operation.Request.AddsLevels;
            if (addsLevels)
                foreach (var group in operation.StagedGroups)
                {
                    operation.Request.Bounds.Unregister(group.Renderer);
                    foreach (var binding in group.SubmeshBindings) operation.Request.Appearance.RemoveBinding(binding);
                }
            else operation.Request.Bounds?.Dispose();
            operation.Request.Bounds = null;
            foreach (var waiting in operation.Awaiting)
            {
                waiting.Entry.WaiterCount--;
                if (waiting.Entry.Exclusive && waiting.Entry.WaiterCount == 0 && waiting.Entry.State == GeometryStore.EntryState.Ready)
                {
                    waiting.Entry.Artifact.EditableBuild?.Dispose();
                    RuntimeObjects.Destroy(waiting.Entry.Artifact.Mesh);
                    waiting.Entry.Artifact = null;
                }
                if (waiting.Entry.WaiterCount == 0 && waiting.Entry.State != GeometryStore.EntryState.Ready)
                {
                    AbandonEntrySources(waiting.Entry);
                    _store.PublishFailed(waiting.Entry);
                }
            }
            operation.Awaiting.Clear();
            foreach (var group in operation.StagedGroups)
                if (!operation.Request.ReusedGroups.Contains(group) && group.RendererRoot != null) RuntimeObjects.Destroy(group.RendererRoot);
            operation.StagedGroups.Clear();
            var destroyedOwners = new HashSet<GameObject>();
            foreach (var entry in operation.Request.ForeignShells)
            {
                var owner = entry.OwnedObject;
                if (owner != null && !operation.Request.ReusedPartOwners.Contains(owner) && destroyedOwners.Add(owner)) RuntimeObjects.Destroy(owner);
            }
            operation.Request.ForeignShells.Clear();
            if (!addsLevels) operation.Request.Appearance.ReleaseAll();
            foreach (var artifact in operation.LeasedArtifacts)
                if (artifact != null) _store.Release(artifact);
            operation.LeasedArtifacts.Clear();
            if (operation.Request.OwnsRig && operation.Request.Rig != null)
            {
                var shell = operation.Request.Rig.ShellInstance;
                operation.Request.Rig.Dispose();
                _pool.Return(shell, operation.Request.Body, catalogHash: operation.Request.Resolved.CatalogHash);
            }
            operation.Request.OwnsRig = false;
        }

        private bool StepBinding(CharacterBuildOperation operation, double remainingMs)
        {
            if (operation.BindingGroup != null) { BindNextMaterial(operation); return true; }
            if (operation.StagedGroups.Count < operation.Plan.Groups.Count) { BindNextGroup(operation); return true; }
            if (!operation.Request.AddsLevels && operation.ForeignCursor < operation.Request.Resolved.Parts.Count)
            {

                var part = operation.Request.Resolved.Parts[operation.ForeignCursor++];
                var asset = _content.Catalog.PartAssets[part.PartIndex];
                if (!operation.Request.OwnsRig && operation.Request.Selection.TryGetEntryByPart(part.PartIndex, out var retained))
                {
                    operation.Request.ForeignShells.Add(retained);
                    if (retained.OwnedObject != null) operation.Request.ReusedPartOwners.Add(retained.OwnedObject);
                    return true;
                }
                if (!part.CarriesForeignComponents || asset.ForeignShellPrefab == null)
                {
                    operation.Request.ForeignShells.Add(new CharacterPartSelection.PartEntry { DefinitionId = part.DefinitionId,
                        PartIndex = part.PartIndex, AnchorPath = asset.AnchorPath, AnchorName = asset.SourceRendererName, AnchorToRig = asset.SourceToRig });
                    return true;
                }
                var existing = operation.Request.ForeignShells.Find(entry => _content.Catalog.PartAssets[entry.PartIndex].ForeignShellPrefab == asset.ForeignShellPrefab);
                var shell = existing != null ? existing.ShellInstance : UnityEngine.Object.Instantiate(asset.ForeignShellPrefab, operation.Request.Rig.Root, false);
                shell.SetActive(false);
                operation.Request.ForeignShells.Add(new CharacterPartSelection.PartEntry
                {
                    DefinitionId = part.DefinitionId, PartIndex = part.PartIndex, ShellInstance = shell,
                    AnchorTransform = string.IsNullOrEmpty(asset.SourceRendererPath) ? shell.transform : shell.transform.Find(asset.SourceRendererPath), AnchorPath = asset.AnchorPath
                });
                return true;
            }
            operation.Current = CharacterBuildOperation.Stage.Publishing;
            return true;
        }

        public void DrainAbandoned(bool complete = false)
        {
            for (int i = _abandoned.Count - 1; i >= 0; i--)
            {
                var entry = _abandoned[i];
                if (!complete && !entry.Build.JobsCompleted) continue;
                ReleaseEntrySources(entry);
                _abandoned.RemoveAt(i);
            }
        }

        public int PendingDisposals => _abandoned.Count;

        public void DrainAbandonedOne()
        {
            if (_abandoned.Count == 0) return;
            if (_abandonedCursor >= _abandoned.Count) _abandonedCursor = 0;
            var entry = _abandoned[_abandonedCursor];
            if (!entry.Build.JobsCompleted) { _abandonedCursor++; return; }
            ReleaseEntrySources(entry); _abandoned.RemoveAt(_abandonedCursor);
        }

        private void ReleaseViews(Dictionary<int, MeshSourceView> views, RenderGroupPlan group)
        {
            foreach (int part in views.Keys)
            {
                int variant = group.Sources.Find(source => source.PartIndex == part).VariantIndex;
                _content.ReleaseView(part, variant);
            }
        }

        private void ReleaseCaptures(Dictionary<int, CapturePayloadView> captures, RenderGroupPlan group)
        {
            if (captures == null) return;
            foreach (int part in captures.Keys)
                _content.ReleaseCapture(part, group.Sources.Find(source => source.PartIndex == part).VariantIndex);
        }

        private static GeometryArtifact KeptExclusive(CharacterBuildRequest request, RenderGroupPlan group, GeometryKey key)
        {
            if (request.OwnsRig || request.PreviousRenderSet == null) return null;
            foreach (var previous in request.PreviousRenderSet.Groups)
                if (previous.Artifact.Exclusive && previous.Plan.LevelKey == group.LevelKey && previous.Plan.BindingKey == group.BindingKey
                    && previous.Artifact.Key.Equals(key))
                    return previous.Artifact;
            return null;
        }

        private void BindNextGroup(CharacterBuildOperation operation)
        {
            CharacterBuildRequest request = operation.Request;
            int groupIndex = operation.StagedGroups.Count;
            RenderGroupPlan group = operation.Plan.Groups[groupIndex];
            GeometryArtifact artifact = groupIndex < operation.LeasedArtifacts.Count ? operation.LeasedArtifacts[groupIndex] : null;

            if (artifact == null) throw new InvalidOperationException("Cannot bind a missing geometry artifact");

            if (!request.OwnsRig && request.PreviousRenderSet != null)
                foreach (var previous in request.PreviousRenderSet.Groups)
                    if (previous.Plan.LevelKey == group.LevelKey && previous.Plan.BindingKey == group.BindingKey
                        && ReferenceEquals(previous.Artifact, artifact) && !request.ReusedGroups.Contains(previous))
                    {
                        request.ReusedGroups.Add(previous);
                        operation.StagedGroups.Add(previous);
                        return;
                    }

            GameObject rendererRoot;
            string groupName = group.StandalonePartIndex >= 0 ? _content.Catalog.PartAssets[group.StandalonePartIndex].SourceRendererName : "QFSGroup" + groupIndex;
            if (group.StandalonePartIndex >= 0 && request.Resolved.FaceCapture != null) groupName = FaceCaptureRoleNames.Name(request.Resolved, _content.Catalog, group.StandalonePartIndex);
            rendererRoot = new GameObject(groupName);
            if (group.LevelIndex > 0) rendererRoot.name = "QFSLod_" + group.LevelKey + "_" + group.BindingKey;
            rendererRoot.SetActive(false);
            rendererRoot.transform.SetParent(request.Rig.Root, false);
            if (group.Kind == SegmentKind.PhysicsOwnedSegment || group.Kind == SegmentKind.ProtectedSegment)
            {
                var matrix = _content.Catalog.PartAssets[group.StandalonePartIndex].SourceToRig;
                rendererRoot.transform.localPosition = matrix.GetColumn(3);
                rendererRoot.transform.localRotation = matrix.rotation;
                rendererRoot.transform.localScale = matrix.lossyScale;
            }
            SkinnedMeshRenderer renderer;
            renderer = rendererRoot.AddComponent<SkinnedMeshRenderer>();
            if (!Application.isPlaying) { rendererRoot.hideFlags = HideFlags.DontSave; renderer.hideFlags = HideFlags.DontSave; }
            BindGeometry(renderer, group, artifact, _content.Catalog, request.Body, request.Rig.Bones, request.Rig.Root);
            renderer.shadowCastingMode = (UnityEngine.Rendering.ShadowCastingMode)group.Key.ShadowCastingMode;
            renderer.quality = (SkinQuality)group.Key.SkinQuality;
            renderer.receiveShadows = group.Key.ReceiveShadows;
            renderer.lightProbeUsage = (UnityEngine.Rendering.LightProbeUsage)group.Key.LightProbeUsage;
            renderer.reflectionProbeUsage = (UnityEngine.Rendering.ReflectionProbeUsage)group.Key.ReflectionProbeUsage;
            // A level hidden by its LODGroup counts as offscreen: skinning every resident level each frame (including
            // LOD0 of a distant character) multiplied crowd skinning. Published envelope bounds enclose the deformation.
            renderer.updateWhenOffscreen = CharacterDrawPlanner.IsSimulatedCloth(group) ? group.Key.UpdateWhenOffscreen
                : artifact.Envelopes.Count == 0;

            var instance = new RenderGroupInstance { Plan = group, Artifact = artifact, RendererRoot = rendererRoot, Renderer = renderer };

            request.Bounds.Register(renderer, artifact, request.Rig, CharacterAssembly.UpdateLevel(group));

            operation.StagedGroups.Add(instance);
            operation.BindingGroup = instance; operation.BindingSourceCursor = 0;
        }

        // A group renderer's mesh, skin and bounds. Cloth physics replaces them on the live renderer, so the prefab
        // export applies them again to its copy, with the copy's bones.
        internal static void BindGeometry(SkinnedMeshRenderer renderer, RenderGroupPlan group, GeometryArtifact artifact, CharacterCatalogSO catalog,
            CompiledBody body, Transform[] rigBones, Transform rigRoot)
        {
            Transform Bone(int index) => index >= 0 && index < rigBones.Length ? rigBones[index] : null;
            renderer.sharedMesh = artifact.Mesh;
            var bones = new Transform[artifact.RigBoneIndices.Length];
            for (int b = 0; b < bones.Length; b++) bones[b] = Bone(artifact.RigBoneIndices[b]);
            renderer.bones = bones;
            if (group.StandalonePartIndex < 0)
            {
                renderer.rootBone = rigRoot;
                return;
            }
            var asset = catalog.PartAssets[group.StandalonePartIndex];
            renderer.rootBone = Bone(body.FindBone(asset.SourceRootBoneName));
            if (asset.UseSourceBounds || group.Kind == SegmentKind.PhysicsOwnedSegment)
                renderer.localBounds = SourceBoundsAtRoot(asset.Variants[group.Sources[0].VariantIndex].SourceMeshBounds, artifact.Mesh, bones,
                    renderer.rootBone, group.Kind == SegmentKind.PhysicsOwnedSegment);
        }

        // The source box is in mesh space, local bounds in the root bone's. Skinning places vertices through the bind poses
        // (as CharacterLodBounds.SourceToRest does), so the box goes through the root bone's bind pose, or through a skinning
        // bone's bind pose and the pose when the root bone does not skin. An exported prefab keeps this box for good, so
        // cloth gets half its own size of room on every side to swing in.
        private static Bounds SourceBoundsAtRoot(Bounds source, Mesh mesh, Transform[] bones, Transform root, bool cloth)
        {
            var bindposes = mesh.bindposes;
            int at = root != null ? Array.IndexOf(bones, root) : -1;
            int skin = at >= 0 && at < bindposes.Length ? at : Array.FindIndex(bones, bone => bone != null);
            if (root == null || skin < 0 || skin >= bindposes.Length) return source;
            var toRoot = skin == at ? bindposes[at] : root.worldToLocalMatrix * bones[skin].localToWorldMatrix * bindposes[skin];
            if (cloth)
            {
                var size = mesh.bounds.size;
                source.Expand(Mathf.Max(size.x, Mathf.Max(size.y, size.z)));
            }
            var result = new Bounds(toRoot.MultiplyPoint3x4(source.center), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
                result.Encapsulate(toRoot.MultiplyPoint3x4(source.center + Vector3.Scale(source.extents,
                    new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1))));
            return result;
        }

        private void BindNextMaterial(CharacterBuildOperation operation)
        {
            var request = operation.Request;
            var instance = operation.BindingGroup;
            var group = instance.Plan;
            var renderer = instance.Renderer;
            var slots = group.MaterialSlots;
            if (operation.BindingSourceCursor == slots.Count)
            {
                RestoreLiveWeights(request, instance.Artifact, renderer);
                operation.BindingGroup = null;
                return;
            }
            int submesh = operation.BindingSourceCursor++;
            var (segment, sourceIndex) = slots[submesh];
            var binding = request.Appearance.AcquireBinding(RenderGroupPlan.MaterialSlotKey(segment, sourceIndex), out bool created);
            if (created) InitializeBinding(binding, segment, sourceIndex, request.Resolved);
            binding.ApplyToRenderer(renderer, submesh);
            instance.SubmeshBindings.Add(binding);
        }

        private void InitializeBinding(CharacterMaterialBinding binding, RenderGroupPlan segment, int sourceIndex, ResolvedCharacter resolved)
        {
            if (sourceIndex < 0)
            {
                if (!binding.InitializeOptimized(_content.Library, segment.BasePages, segment.MaskPages, segment.NormalPages, _content.Catalog.Materials[segment.Sources[0].DescriptorIndex].OptimizedMaterial))
                    throw new InvalidOperationException("Compiled apparel shader is missing its table program");
                binding.ApplyRenderState(_content.Catalog.Materials[segment.Sources[0].DescriptorIndex]);
                binding.SetRecordUvChannel(segment.Key.RecordUvSet);
                foreach (var merged in segment.Sources)
                {
                    ResolvedPart owner = FindPart(resolved, merged.PartIndex);
                    if (owner != null && merged.Submesh < owner.Materials.Count)
                        binding.SetRecord(merged.RecordIndex, owner.Materials[merged.Submesh].Record, merged.PartIndex);
                }
                binding.FlushTable();
                if (segment.UniformRecord && segment.Sources.Count > 0)
                    binding.SetUniformRecord(0);
                return;
            }
            var source = segment.Sources[sourceIndex];
            ResolvedPart part = FindPart(resolved, source.PartIndex);
            var descriptor = _content.Catalog.Materials[source.DescriptorIndex];
            if (descriptor.ProgramKind == MaterialProgram.Eye)
            {
                binding.InitializeEye(descriptor.SourceMaterial, resolved.Eyes);
                return;
            }
            if (!CharacterApparelProgram.Renders(descriptor) || segment.Kind == SegmentKind.PhysicsOwnedSegment || segment.Kind == SegmentKind.ProtectedSegment)
            {
                binding.InitializeDirect(descriptor.SourceMaterial, _content.Library);
                binding.SetRecord(0, part.Materials[source.Submesh].Record, source.PartIndex);
                return;
            }
            if (!binding.InitializeOptimized(_content.Library, Pages(source.Record.BaseAddress), Pages(source.Record.MaskAddress), Pages(source.Record.NormalAddress), descriptor.OptimizedMaterial))
                throw new InvalidOperationException("Compiled apparel shader is missing its table program");
            binding.ApplyRenderState(descriptor);
            if (part != null && source.Submesh < part.Materials.Count)
                binding.SetRecord(0, part.Materials[source.Submesh].Record, source.PartIndex);
            binding.FlushTable();
            binding.SetUniformRecord(0);
        }

        private static void RestoreLiveWeights(CharacterBuildRequest request, GeometryArtifact artifact, SkinnedMeshRenderer renderer)
        {
            foreach (var channel in artifact.LiveChannels)
            {
                if (channel.Domain != LiveChannelDomain.Source) continue;
                float weight = request.Morphs.GetValue(new MorphId(channel.MorphIndex));
                renderer.SetBlendShapeWeight(channel.MeshChannelIndex, weight);
            }
        }

        private static int[] Pages(TextureAddress address) => new[] { address.Page, -1, -1, -1 };

        private void StepPublishing(CharacterBuildOperation operation)
        {
            // Publishing runs as two scheduler quanta (swap/state, then callbacks/activation)
            // routed by CharacterAssembly.CompleteOperation via PublishPhase; the assembly
            // marks the operation Ready when the second phase completes.
            operation.Request.Completed?.Invoke(operation);
        }

        private static ResolvedPart FindPart(ResolvedCharacter resolved, int partIndex)
        {
            return resolved.TryFindPart(partIndex, out var part) ? part : null;
        }

        // Marks where a hat style's values start among a key's stable values (no morph weight is ever this).
        private const float HatStyleKeyMark = -987654f;
        // Marks a drag preview's hat and hair (CharacterAssembly.DragPreview).
        private const float DragPreviewKeyMark = -987658f;
        // Marks a hat style drag preview's lower-level hair (CharacterAssembly.HatStylePreview).
        private const float HatStylePreviewKeyMark = -987661f;
        private const float LevelKeyMark = -987662f;
        private const float LiveKeyMark = -987663f;
        private const float HatRoofKeyMark = -987684f;

        public static GeometryKey BuildKey(RenderGroupPlan group, ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> offsets = null, List<int> glassesOffsets = null)
        {
            var sources = new List<GeometryKey.KeySource>();
            var stableValues = new List<float>();
            var capture = new System.Text.StringBuilder();
            bool perLevel = false;
            bool usesHeadSupport = false;
            foreach (var source in group.Sources)
                AppendSource(group, source, resolved, catalog, offsets, glassesOffsets, sources, stableValues, capture, ref perLevel, ref usesHeadSupport);
            if (usesHeadSupport) AppendHeadSupport(group, resolved, catalog, stableValues);
            if (perLevel) stableValues.AddRange(new[] { LevelKeyMark, group.LevelIndex });
            bool standalone = group.Kind != SegmentKind.MergedOpaque;
            string layout = (int)group.Kind + ":" + group.PhysicsPolicySlot;
            if (capture.Length > 0) layout += ":capture:" + resolved.FaceCapture.GeometrySignature + "|" + capture;
            if (capture.Length > 0)
                foreach (var part in resolved.Parts)
                    if (catalog.Parts[part.PartIndex].FaceRole == (int)FaceRole.Head)
                    {
                        var head = catalog.Parts[part.PartIndex];
                        layout += ":head:" + head.OrdinaryVariantKeys[head.LevelVariants[group.LevelIndex]] + ":" + head.CaptureAddress;
                        foreach (var channel in head.StableChannels) stableValues.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(channel.MorphIndex)));
                        foreach (var factor in head.CaptureFactors) stableValues.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(factor.MorphIndex)));
                    }
            if (group.Segments != null) foreach (var segment in group.Segments) layout += ":" + (int)segment.Kind + "x" + segment.Sources.Count;
            return new GeometryKey(catalog.BindingHash, layout, resolved.BodyIndex, standalone, group.StandalonePartIndex, sources, stableValues.ToArray());
        }

        internal static GeometryKey PartKey(RenderGroupPlan group, RenderGroupPlan segment, int partIndex, ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            var sources = new List<GeometryKey.KeySource>();
            var stableValues = new List<float>();
            bool perLevel = false, usesHeadSupport = false;
            foreach (var source in segment.Sources)
                if (source.PartIndex == partIndex) AppendSource(group, source, resolved, catalog, null, null, sources, stableValues, null, ref perLevel, ref usesHeadSupport);
            stableValues.Add(resolved.HatBack130 ? 1f : 0f);
            stableValues.Add(resolved.HatFits ? 1f : 0f);
            stableValues.Add((float)resolved.HairReaction);
            GeometryKey.AppendHatStyle(stableValues, resolved.HatStyle, null);
            foreach (var worn in resolved.Parts)
            {
                if (worn.DefinitionId != resolved.HatDefinitionId && worn.Category != (int)PartCategory.Hair) continue;
                stableValues.Add(worn.PartIndex);
                foreach (var channel in catalog.Parts[worn.PartIndex].StableChannels) stableValues.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(channel.MorphIndex)));
            }
            if (resolved.HairReacts) HatHairReaction.AppendKey(stableValues, resolved, catalog);
            AppendHeadSupport(group, resolved, catalog, stableValues);
            stableValues.AddRange(new[] { LevelKeyMark, group.LevelIndex });
            string layout = (int)group.Kind + ":" + (int)segment.Kind + ":" + group.PhysicsPolicySlot;
            return new GeometryKey(catalog.BindingHash, layout, resolved.BodyIndex, true, partIndex, sources, stableValues.ToArray());
        }

        private static void AppendSource(RenderGroupPlan group, GroupSource source, ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> offsets,
            List<int> glassesOffsets, List<GeometryKey.KeySource> sources, List<float> stableValues, System.Text.StringBuilder capture,
            ref bool perLevel, ref bool usesHeadSupport)
        {
            CatalogPartEntry partEntry = catalog.Parts[source.PartIndex];
            sources.Add(new GeometryKey.KeySource
            {
                PartIndex = source.PartIndex,
                OrdinaryContentKey = partEntry.OrdinaryVariantKeys[source.VariantIndex],
                RecordIndex = source.RecordIndex,
                DescriptorIndex = source.DescriptorIndex,
                SubmeshIndex = source.Submesh, Role = source.Role, Slot = source.Slot
            });
            if (capture != null && CharacterDrawPlanner.Captures(resolved, partEntry))
            {
                capture.Append(source.PartIndex).Append(':').Append(source.VariantIndex).Append(':').Append(partEntry.CaptureAddress).Append(';');
                foreach (var factor in partEntry.CaptureFactors) stableValues.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(factor.MorphIndex)));
            }
            // A styled hat is different geometry; an unstyled one keys exactly as before, so its cache entries stay shared.
            var hatStyle = resolved.HatStyleFor(partEntry.DefinitionId);
            if (!hatStyle.IsDefault)
            {
                stableValues.Add(HatStyleKeyMark);
                GeometryKey.AppendHatStyle(stableValues, hatStyle, offsets);
            }
            // A hat put back where 1.3.0 had it (hat fit off) is different geometry.
            if (resolved.HatBack130 && partEntry.DefinitionId == resolved.HatDefinitionId)
                stableValues.Add(HatStylePlacement.Back130KeyMark);
            // Lowered glasses, and glasses a styled hat may push down, are different geometry for every place they
            // end up: the key holds what the place is worked out from (the style set, the face, the glasses and the
            // hat), so no key waits for the face to be measured; glasses as made key exactly as before.
            if (GlassesPlacement.MayMove(resolved, partEntry.DefinitionId))
                GlassesPlacement.AppendKey(stableValues, resolved, catalog, offsets, glassesOffsets);
            // Hair pressed by the hat is different geometry for every way the hat sits, and so is the
            // hat that yields to the head (its style and shape keys are in its key already).
            if (resolved.HairReacts && partEntry.Category == (int)PartCategory.Hair)
            {
                HatHairReaction.AppendKey(stableValues, resolved, catalog, offsets);
                var asset = catalog.PartAssets[source.PartIndex];
                var segment = group.Segments?.Find(s => s.Sources.Contains(source)) ?? group;
                stableValues.Add(LiveKeyMark);
                foreach (var channel in asset.Variants[source.VariantIndex].Channels)
                    if (GeometryBuild.KeepLive(segment, asset, channel) && channel.HasNonEmptyFrame)
                        stableValues.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(channel.MorphIndex)));
            }
            else if (resolved.HairReacts && partEntry.DefinitionId == resolved.HatDefinitionId)
                stableValues.Add(HatHairReaction.HatKeyMark);
            // Skin kept under the worn hat (HatSkinTuck) is different geometry for every hat and way it sits.
            if (HatSkinTuck.Tucks(partEntry) && HatSkinTuck.AppliesTo(resolved.TuckSource ?? resolved, catalog))
                HatSkinTuck.AppendKey(stableValues, resolved.TuckSource ?? resolved, catalog, resolved.TuckSource == null ? offsets : null);
            // A fitted hat is different geometry, and so is the hair pressed under it.
            if (resolved.HatFits && (partEntry.DefinitionId == resolved.HatDefinitionId || resolved.HairReacts && partEntry.Category == (int)PartCategory.Hair))
                stableValues.Add(HatFit.KeyMark);
            if (HatStyleRuntime.DirectionalHair && resolved.HairReacts && partEntry.Category == (int)PartCategory.Hair)
                usesHeadSupport = true;
            perLevel |= resolved.HairReacts && (partEntry.Category == (int)PartCategory.Hair || partEntry.DefinitionId == resolved.HatDefinitionId)
                || resolved.HatFits && partEntry.DefinitionId == resolved.HatDefinitionId;
            // A drag preview's hat and hair (fitted and pressed with the maps of other shape values) are
            // different geometry from the same character built in full.
            if (resolved.MapSource != null && (partEntry.DefinitionId == resolved.HatDefinitionId || partEntry.Category == (int)PartCategory.Hair))
            {
                stableValues.Add(DragPreviewKeyMark);
                foreach (var channel in partEntry.StableChannels) stableValues.Add(GeometryKey.CanonicalFloat(resolved.MapSource.MorphValue(channel.MorphIndex)));
            }
            // A hat style drag preview's lower-level hair (pressed under the top level's hat map) is
            // different geometry from the same character built in full; the top level is the same geometry.
            if (resolved.HatMapsFromTop && group.LevelIndex > 0 && partEntry.Category == (int)PartCategory.Hair)
                stableValues.Add(HatStylePreviewKeyMark);
            if (partEntry.ProtectedByAnimation) return;
            foreach (var channel in partEntry.StableChannels)
            {
                // A cloth part's key holds only the shape values baked into its mesh (GeometryBuild.BakedUnderCloth).
                if (group.Kind == SegmentKind.PhysicsOwnedSegment && !GeometryBuild.BakedUnderCloth(group, partEntry.Category, channel.Name))
                    continue;
                float value = resolved.MorphValue(channel.MorphIndex);
                stableValues.Add(GeometryKey.CanonicalFloat(value));
            }
        }

        private static void AppendHeadSupport(RenderGroupPlan group, ResolvedCharacter resolved, CharacterCatalogSO catalog, List<float> stableValues)
        {
            stableValues.Add(HatRoofKeyMark);
            foreach (var worn in resolved.Parts)
            {
                if (worn.Role != (int)PartRole.BodyPart) continue;
                var part = catalog.PartAssets[worn.PartIndex];
                stableValues.Add(worn.PartIndex);
                var geometry = part.GeometryAt(Mathf.Clamp(group.LevelIndex, 0, part.LevelVariants.Length - 1));
                foreach (var channel in geometry.Channels)
                    if (!channel.IsLive && channel.HasNonEmptyFrame) stableValues.Add(resolved.MorphValue(channel.MorphIndex));
            }
        }

        internal static GeometryKey KeyFor(RenderGroupPlan group, ResolvedCharacter resolved, CharacterCatalogSO catalog) => group.CachedKey ??= BuildKey(group, resolved, catalog);
    }
}
