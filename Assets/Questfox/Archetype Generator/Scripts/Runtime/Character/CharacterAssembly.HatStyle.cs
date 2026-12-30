using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal sealed partial class CharacterAssembly
    {
        HatStyle _desiredHatStyle;
        bool _hasDesiredHatStyle, _hatStyleDirty;
        int _hatEditDepth;
        ulong _hatRevision, _publishedHatRevision;
        bool _hatCompositionDirty;
        HatHairReaction.Chain _hatChain;
        HatGeometryKeys _hatKeys;

        internal ulong HatRevision => _hatRevision;
        internal ulong PublishedHatRevision => _publishedHatRevision;
        internal bool HatEditOpen => _hatEditDepth != 0;
        internal bool HasPendingHatStyle => _hatStyleDirty;

        internal void BeginHatEdit() { _hatEditDepth++; }
        internal void EndHatEdit()
        {
            if (_hatEditDepth > 0) _hatEditDepth--;
        }

        internal void SubmitHatStyle(HatStyle raw, bool deferred)
        {
            if (!raw.IsFinite) throw new ArgumentException("Hat style must be finite", nameof(raw));
            if (_released || Current == null && !IsBuilding) throw new InvalidOperationException("Spawn before setting hat style");
            // A character whose first build is still in flight has no hat on show to compare with or to restyle: the
            // build takes the style when it is published (RefreshStagedHatStyle).
            if (Current == null || !_hasDesiredHatStyle || HatProfiles.Clamp(Current.HatDefinitionId, _desiredHatStyle).Rounded() != HatProfiles.Clamp(Current.HatDefinitionId, raw).Rounded()) _hatRevision++;
            _desiredHatStyle = raw; _hasDesiredHatStyle = true; _hatStyleDirty = true;
            if (deferred && Application.isPlaying) _host.QueueHatStyle(this);
            else FlushHatStyle();
        }

        internal void FlushHatStyle()
        {
            if (!_hatStyleDirty || _released || Current == null) return;
            _hatStyleDirty = false;
            CommitRestyle(_lastSnapshot.WithHatStyle(_desiredHatStyle));
        }

        internal bool RestylesLive => !_released && Current != null && !IsBuilding && !_previewShown && Current.MapSource == null
            && Current.TuckSource == null && !Current.HatMapsFromTop && _lastComposition?.LevelCount == LevelCount;

        internal void SubmitGlassesDown(float raw)
        {
            if (!float.IsFinite(raw)) throw new ArgumentException("Glasses style must be finite", nameof(raw));
            if (!RestylesLive) throw new InvalidOperationException("Glasses style needs a settled character");
            var snapshot = _lastSnapshot.WithGlassesDown(raw);
            if (_hatStyleDirty) snapshot = snapshot.WithHatStyle(_desiredHatStyle);
            _hatStyleDirty = false;
            CommitRestyle(snapshot);
        }

        void CommitRestyle(RecipeSnapshot snapshot)
        {
            var target = new RecipeResolver(_host.Content.Catalog, _host.Content.Library)
                .Restyle(Current, snapshot.HatStyle, !_owner.HatFitEnabled, !_owner.GlassesStyleEnabled, snapshot.GlassesDown);
            ObserveResolvedStyle(target);
            CommitHatStyle(target, snapshot);
        }

        bool TryLiveHatStyle(ResolvedCharacter target, RecipeSnapshot snapshot)
        {
            if (Current == null || Current.MapSource != null || !SameHatBasis(target)
                || _lastComposition.LevelCount != LevelCount) return false;
            var catalog = _host.Content.Catalog;
            if (!SameHatMorphs(target, catalog) || !snapshot.AuthoredExpression.Matches(_authoredExpression)
                || snapshot.DirectLiveMorphNames.Length != _directLiveMorphs.Count
                || snapshot.DirectLiveMorphNames.Any(name => !_directLiveMorphs.Contains(catalog.FindMorphIndex(name)))) return false;
            var library = _host.Content.Library;
            var restyled = new RecipeResolver(catalog, library).Restyle(Current, snapshot.HatStyle, snapshot.HatFitOff, snapshot.GlassesStyleOff, snapshot.GlassesDown);
            var restyledComposition = CharacterComposition.Of(restyled, catalog, library, LevelCount, _owner.SeparatePartMeshes);
            var targetComposition = CharacterComposition.Of(target, catalog, library, LevelCount, _owner.SeparatePartMeshes);
            if (!restyledComposition.Same(targetComposition)) return false;
            // The request is the character on show, restyled, and needs no build. One still in flight is for an older
            // request and must not be published over this one: it is let go of, as StartBuild does for a request it builds.
            if (_activeOperation != null) { ReleaseStaging(_activeOperation); _activeOperation = null; }
            _desiredHatStyle = snapshot.HatStyle; _hasDesiredHatStyle = true; _hatStyleDirty = false;
            if (Current.HatStyle != target.HatStyle) _hatRevision++;
            CommitHatStyle(target, snapshot);
            // As a reconcile that keeps the composition (StartBuild): a removed LODGroup comes back with the next spawn.
            if (_lodGroup == null) RefreshLodMembership();
            return true;
        }

        bool SameHatBasis(ResolvedCharacter target)
        {
            var current = Current;
            if (current.CatalogHash != target.CatalogHash || current.BodyIndex != target.BodyIndex
                || current.HatDefinitionId != target.HatDefinitionId || current.HairReaction != target.HairReaction || current.HatBack130 != target.HatBack130
                || current.PhysicsMode != target.PhysicsMode || current.ClothingPhysicsEnabled != target.ClothingPhysicsEnabled
                || current.GlassesDefinitionId != target.GlassesDefinitionId
                || current.Height != target.Height || current.HeadSize != target.HeadSize || current.Shoulders != target.Shoulders
                || ExpressionPoint != target.ExpressionPoint || MouthOpen != target.MouthOpen || WanderActive != target.WanderEnabled
                || !current.Eyes.ValueEquals(target.Eyes) || !current.AppearanceEquals(target)) return false;
            for (int i = 0; i < current.Parts.Count; i++)
            {
                var existing = current.Parts[i];
                var requested = target.Parts[i];
                if (existing.Role != requested.Role || existing.Slot != requested.Slot) return false;
            }
            return true;
        }

        bool SameHatMorphs(ResolvedCharacter target, CharacterCatalogSO catalog)
        {
            const int live = (int)MorphChannelClass.LiveExpression;
            static IEnumerable<(int Index, float Value)> StableMorphs(ResolvedCharacter character) => character.Morphs
                .Where(morph => morph.ChannelClass != live)
                .Select(morph => (morph.MorphIndex, morph.Value));

            if (!StableMorphs(Current).SequenceEqual(StableMorphs(target))) return false;
            foreach (var morph in target.Morphs)
                if (morph.ChannelClass == live && Morphs.GetValue(new MorphId(morph.MorphIndex)) != morph.Value) return false;
            foreach (var value in Morphs.Values)
                if (value.Value != 0f && catalog.Morphs[value.Key].ChannelClass == live && target.MorphValue(value.Key) != value.Value) return false;
            return true;
        }

        void CommitHatStyle(ResolvedCharacter target, RecipeSnapshot snapshot)
        {
            ulong revision = _hatRevision, generation = Generation;
            if (Current.HatStyle == target.HatStyle && Current.HairReaction == target.HairReaction
                && Current.HatFits == target.HatFits && Current.HatBack130 == target.HatBack130 && Current.GlassesChinDown == target.GlassesChinDown
                && (Current.GlassesRoomAsked == null) == (target.GlassesRoomAsked == null))
            {
                _lastSnapshot = snapshot; _publishedHatRevision = revision;
                return;
            }
            CancelLevelOperation();
            bool changed = ApplyHatGroups(RenderSet.Groups, target);
            if (_released || Generation != generation) return;
            Current = target; _lastSnapshot = snapshot; _fullShape = target; _previewShown = false;
            _hatCompositionDirty = true;
            _publishedHatRevision = revision;
            foreach (var plan in _lastFullPlan.Groups) plan.CachedKey = null;
            if (!changed) { ScheduleMissingLevel(); return; }
            Bounds.ActiveLevels = ~0;
            Bounds.UpdateBounds(Rig.Root);
            RefreshLodBounds();
            CharacterLook.RefreshHatRest(this);
            MarkHatClothRest();
            GeometryPublished?.Invoke();
            ScheduleMissingLevel();
        }

        bool ApplyHatGroups(IReadOnlyList<RenderGroupInstance> groups, ResolvedCharacter target, CharacterBuildOperation operation = null)
        {
            var catalog = _host.Content.Catalog;
            var keyed = new List<KeyedHatGroup>();
            bool live = operation == null;
            bool reuseKeys = live && target.MapSource == null && target.TuckSource == null && !target.HatMapsFromTop;
            if (reuseKeys) (_hatKeys ??= new HatGeometryKeys()).Bind(target, catalog);
            for (int i = 0; i < groups.Count; i++)
            {
                var group = groups[i];
                var plan = operation != null ? operation.Plan.Groups[i] : group.Plan;
                var key = HatKeyFor(plan, target, catalog, reuseKeys);
                if (key == null || key.Equals(group.Artifact.Key)) continue;
                keyed.Add(new KeyedHatGroup(group, plan, key, i));
            }

            var changes = new List<HatGroupChange>(keyed.Count);
            try
            {
                var mapped = keyed.Where(change => change.Group.Artifact.Exclusive).Select(change => change.Group.Plan.LevelIndex);
                var chainLevels = HatStyleRuntime.DirectionalHair ? mapped.Take(1).Select(_ => 0) : mapped.Distinct();
                bool hatKept = live && Current.ShapesHatAs(target);
                if (target.HatFits && !hatKept) _hatChain = HatHairReaction.Chain.Prepare(_hatChain, target, catalog, chainLevels, run: true);
                var tuckBounds = new HatTuckBoundsJob.Batch(live);
                foreach (var item in keyed)
                    changes.Add(StageHatGroup(item, target, ref tuckBounds));
                foreach (var change in changes)
                    change.Next.EditableBuild?.CompleteNativeWork();
                foreach (var change in changes)
                    PublishHatGroup(change, operation);
                return changes.Count != 0;
            }
            catch
            {
                foreach (var change in changes)
                    if (!change.Next.Exclusive && change.Target.Group.Artifact != change.Next)
                        _host.Store.Release(change.Next);
                throw;
            }
        }

        HatGroupChange StageHatGroup(KeyedHatGroup item, ResolvedCharacter target, ref HatTuckBoundsJob.Batch tuckBounds)
        {
            var group = item.Group;
            var next = group.Artifact;
            if (next.Exclusive)
                next.EditableBuild.StageStyle(target, item.Key, ref tuckBounds);

            float[] weights = null;
            if (!next.Exclusive || next.EditableBuild.ChangesFrames)
            {
                var renderer = group.Renderer;
                weights = new float[renderer.sharedMesh.blendShapeCount];
                for (int i = 0; i < weights.Length; i++)
                    weights[i] = renderer.GetBlendShapeWeight(i);
            }
            if (!next.Exclusive)
                next = _host.Service.AcquireGeometryNow(item.Plan, target, item.Key);
            return new HatGroupChange(item, next, weights);
        }

        void PublishHatGroup(HatGroupChange change, CharacterBuildOperation operation)
        {
            var item = change.Target;
            var group = item.Group;
            bool live = operation == null;
            bool reused = !live && operation.Request.ReusedGroups.Contains(group);
            if (live || reused) PrepareHatClothRenderer(group);

            var old = group.Artifact;
            var next = change.Next;
            var renderer = group.Renderer;
            if (next.Exclusive) next.EditableBuild.PublishStyle();
            else
            {
                group.Artifact = next;
                if (!live && !reused) operation.LeasedArtifacts[item.Index] = next;
                renderer.sharedMesh = next.Mesh;
                _host.Store.Release(old);
            }
            if (change.Weights != null && (renderer.sharedMesh == old.Mesh || renderer.sharedMesh == next.Mesh))
                for (int i = 0; i < Math.Min(change.Weights.Length, renderer.sharedMesh.blendShapeCount); i++)
                    renderer.SetBlendShapeWeight(i, change.Weights[i]);

            item.Plan.CachedKey = next.Key;
            if (!reused) (operation?.Request.Bounds ?? Bounds).RefreshArtifact(renderer, next, operation?.Request.Rig ?? Rig, UpdateLevel(item.Plan));
            if (live) Bounds.IncludeLiveWeights(renderer, Morphs.Values);
        }

        GeometryKey HatKeyFor(RenderGroupPlan plan, ResolvedCharacter target, CharacterCatalogSO catalog, bool reuseKeys)
        {
            if (reuseKeys) return _hatKeys.For(plan, target);
            return HatStyleRuntime.Restyles(plan, target, catalog) ? CharacterBuildService.BuildKey(plan, target, catalog) : null;
        }

        void RefreshStagedHatStyle(CharacterBuildOperation operation)
        {
            if (!_hasDesiredHatStyle) return;
            var request = operation.Request;
            var target = request.Resolved;
            if (target.HatStyle != HatProfiles.Clamp(target.HatDefinitionId, _desiredHatStyle).Rounded())
                target = new RecipeResolver(_host.Content.Catalog, _host.Content.Library).Restyle(target, _desiredHatStyle, !_owner.HatFitEnabled, !_owner.GlassesStyleEnabled, request.Snapshot.GlassesDown);
            if (target != request.Resolved || ReusedGeometryChanged(operation))
            {
                ApplyHatGroups(operation.StagedGroups, target, operation);
                MarkHatClothRest();
                foreach (var plan in request.FullPlan.Groups) plan.CachedKey = null;
            }
            request.Resolved = target; request.Snapshot.HatStyle = _desiredHatStyle;
            _hatStyleDirty = false; _publishedHatRevision = _hatRevision;
        }

        static bool ReusedGeometryChanged(CharacterBuildOperation operation)
        {
            if (operation.Request.ReusedGroups.Count == 0) return false;
            for (int i = 0; i < operation.StagedGroups.Count; i++)
            {
                var group = operation.StagedGroups[i];
                if (operation.Request.ReusedGroups.Contains(group) && !group.Artifact.Key.Equals(operation.Plan.Groups[i].CachedKey)) return true;
            }
            return false;
        }
    }
}
