using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public enum SegmentKind
    {
        MergedOpaque = 0,
        ExpressionSegment = 1,
        TransparentSegment = 2,
        ProtectedSegment = 3,
        DirectProgramSegment = 4,
        EyeSegment = 5,
        PhysicsOwnedSegment = 6,
        UniformRecordSegment = 7,
        LevelComposite = 8
    }

    public sealed class GroupSource
    {
        public int PartIndex;
        internal int VariantIndex;
        public int Submesh;
        public int DescriptorIndex;
        public int RecordIndex;
        public string DefinitionId;
        public bool HasPhysics;
        public AppearanceRecord Record;
        public int Role;
        public int Slot;

        internal GroupSource Copy() => (GroupSource)MemberwiseClone();
    }

    public sealed class RenderGroupPlan
    {
        internal int LevelIndex;
        internal string LevelKey;
        internal string BindingKey;
        public RenderGroupKey Key;
        internal GeometryKey CachedKey;
        public SegmentKind Kind;
        public List<GroupSource> Sources = new List<GroupSource>();
        public int[] BasePages = { -1, -1, -1, -1 };
        public int[] MaskPages = { -1, -1, -1, -1 };
        public int[] NormalPages = { -1, -1, -1, -1 };
        public int StandalonePartIndex = -1;
        public bool UniformRecord;
        public int PhysicsPolicySlot = -1;
        // A LevelComposite draws these groups as submesh ranges of one renderer; Sources lists all of theirs.
        internal List<RenderGroupPlan> Segments;
        private List<(RenderGroupPlan Segment, int Source)> _materialSlots;

        // One material per merged segment (Source -1) or per source of a standalone segment, in submesh order.
        internal List<(RenderGroupPlan Segment, int Source)> MaterialSlots
        {
            get
            {
                if (_materialSlots != null) return _materialSlots;
                _materialSlots = new List<(RenderGroupPlan, int)>();
                foreach (var segment in Segments ?? new List<RenderGroupPlan> { this })
                    if (segment.Kind == SegmentKind.MergedOpaque) _materialSlots.Add((segment, -1));
                    else for (int source = 0; source < segment.Sources.Count; source++) _materialSlots.Add((segment, source));
                return _materialSlots;
            }
        }

        // Levels share a slot's material: the same segment draws the same records with the same pages at every level.
        internal static string MaterialSlotKey(RenderGroupPlan segment, int source) => segment.BindingKey + "#" + source;

        // An unpublished planned group for another level: its sources then carry that level's variants.
        internal RenderGroupPlan Copy()
        {
            var copy = (RenderGroupPlan)MemberwiseClone();
            copy.Sources = Sources.ConvertAll(source => source.Copy());
            copy.BasePages = (int[])BasePages.Clone(); copy.MaskPages = (int[])MaskPages.Clone(); copy.NormalPages = (int[])NormalPages.Clone();
            copy._materialSlots = null;
            return copy;
        }
    }

    public sealed class DrawPlan
    {
        public List<RenderGroupPlan> Groups = new List<RenderGroupPlan>();

        // The levels one build operation constructs, taken from the plan of every level the composition was keyed by.
        // levelMask selects ordinary groups; everyLevelGroups adds cloth and protected groups at the kept levels.
        internal DrawPlan Select(int levelMask, bool everyLevelGroups, int keptLevels)
        {
            var selected = new DrawPlan();
            foreach (var group in Groups)
            {
                int level = 1 << group.LevelIndex;
                bool include = CharacterDrawPlanner.RequiresEveryLevel(group) ? everyLevelGroups && (keptLevels & level) != 0 : (levelMask & level) != 0;
                if (include) selected.Groups.Add(group);
            }
            return selected;
        }
    }

    internal static class CharacterDrawPlanner
    {
        public const int MaxRecordsPerGroup = AppearanceRecord.RecordsPerGroup;
        public static int MaxPagesPerRole => CharacterApparelProgram.PagesPerRole;

        // Reduced levels draw their ordinary groups through one renderer: a hidden or distant level then costs one
        // renderer's culling, bounds and skinning instead of one per group. Full detail composes only the already
        // merged, unnamed groups: every renderer a controller or caller can address (head, eyes, named parts) keeps its path.
        private static bool ComposesAtFullDetail(RenderGroupPlan group) => group.Kind == SegmentKind.MergedOpaque;

        // Cloth renderers are driven by the simulation, and protected counterparts follow their animated target when it
        // is published, so these groups are built together with full detail.
        internal static bool RequiresEveryLevel(RenderGroupPlan group) => group.Kind == SegmentKind.PhysicsOwnedSegment || group.Kind == SegmentKind.ProtectedSegment;

        internal static bool Captures(ResolvedCharacter resolved, CatalogPartEntry part) => resolved.FaceCapture != null
            && part.CaptureBearing && !string.IsNullOrEmpty(part.CaptureAddress) && !resolved.FaceCapture.Excludes(part.DefinitionId);

        // Cloth simulates its full-detail mesh only. The protected level draws that same simulated renderer: its
        // reduction looks the same, and simulating both in one cloth welds their triangles into conflicting constraints.
        // Farther levels draw their reduced meshes skinned.
        internal const int SimulatedClothLevels = 2;

        internal static bool IsSimulatedCloth(RenderGroupPlan group) => group.Kind == SegmentKind.PhysicsOwnedSegment && group.LevelIndex == 0;

        internal static bool DrawsAtLevel(RenderGroupPlan group, int level) => group.LevelIndex == level || IsSimulatedCloth(group) && level < SimulatedClothLevels;

        public static DrawPlan Plan(ResolvedCharacter resolved, CharacterCatalogSO catalog, TextureLibrarySO library, bool separateParts = false)
        {
            var plan = new DrawPlan();
            // Grouping does not depend on the level; only the variants each source draws do.
            var planned = PlanLevel(resolved, catalog, library, separateParts).Groups;
            for (int level = 0; level < catalog.LodLayout.Levels.Count; level++)
            {
                var groups = planned.ConvertAll(group => group.Copy());
                if (level > 0 && level < SimulatedClothLevels) groups.RemoveAll(group => group.Kind == SegmentKind.PhysicsOwnedSegment);
                foreach (var group in groups)
                {
                    group.LevelIndex = level;
                    group.LevelKey = catalog.LodLayout.Levels[level].Key;
                    var identity = new System.Text.StringBuilder();
                    foreach (var source in group.Sources)
                    {
                        var part = catalog.Parts[source.PartIndex];
                        source.VariantIndex = part.VariantForLevel(level, Captures(resolved, part));
                        identity.Append(part.PartGuid).Append('/').Append(source.Submesh).Append(';');
                    }
                    group.BindingKey = Hash128.Compute(identity.ToString()).ToString();
                }
                plan.Groups.AddRange(separateParts ? groups : Compose(groups, catalog, level == 0 ? new Predicate<RenderGroupPlan>(ComposesAtFullDetail) : null));
            }
            return plan;
        }

        // Groups whose renderer settings match become segments of one composite. Cloth and animated groups keep their
        // own renderer (others own and drive them), and source-bounds parts have no deformation envelope to merge.
        private static List<RenderGroupPlan> Compose(List<RenderGroupPlan> groups, CharacterCatalogSO catalog, Predicate<RenderGroupPlan> eligible)
        {
            var result = new List<RenderGroupPlan>();
            var composites = new List<RenderGroupPlan>();
            foreach (var group in groups)
            {
                if (RequiresEveryLevel(group) || eligible != null && !eligible(group) || group.Sources.Exists(source => catalog.Parts[source.PartIndex].UseSourceBounds)) { result.Add(group); continue; }
                var composite = composites.Find(candidate => SameRendererSettings(candidate.Key, group.Key));
                if (composite == null)
                {
                    composite = new RenderGroupPlan { Kind = SegmentKind.LevelComposite, Key = group.Key, LevelIndex = group.LevelIndex, LevelKey = group.LevelKey,
                        Segments = new List<RenderGroupPlan>() };
                    composites.Add(composite);
                }
                composite.Segments.Add(group);
                composite.Sources.AddRange(group.Sources);
            }
            foreach (var composite in composites)
            {
                if (composite.Segments.Count == 1) { result.Add(composite.Segments[0]); continue; }
                var identity = new System.Text.StringBuilder();
                foreach (var segment in composite.Segments) identity.Append(segment.BindingKey).Append(';');
                composite.BindingKey = Hash128.Compute(identity.ToString()).ToString();
                result.Add(composite);
            }
            return result;
        }

        private static bool SameRendererSettings(RenderGroupKey left, RenderGroupKey right) => left.ShadowCastingMode == right.ShadowCastingMode
            && left.ReceiveShadows == right.ReceiveShadows && left.LightProbeUsage == right.LightProbeUsage
            && left.ReflectionProbeUsage == right.ReflectionProbeUsage && left.SkinQuality == right.SkinQuality && left.UpdateWhenOffscreen == right.UpdateWhenOffscreen;

        private static DrawPlan PlanLevel(ResolvedCharacter resolved, CharacterCatalogSO catalog, TextureLibrarySO library, bool separateParts)
        {
            var plan = new DrawPlan();
            var opaqueGroups = new List<RenderGroupPlan>();
            foreach (var part in resolved.Parts)
            {
                var entry = catalog.Parts[part.PartIndex];
                if (part.Materials.Count == 0) continue;
                // The owning definition is resolved by source membership: only the cloth
                // renderer's own part carries PhysicsDefinitionIndex, every other source
                // part of the same descriptor is reserved without owning it.
                int owningPhysicsIndex = -1;
                for (int i = 0; i < resolved.PhysicsDefinitionIndices.Count; i++)
                {
                    int candidate = resolved.PhysicsDefinitionIndices[i];
                    if (catalog.PhysicsDefinitions[candidate].SourcePartIndices.Contains(part.PartIndex)) { owningPhysicsIndex = candidate; break; }
                }
                bool physicsOwned = owningPhysicsIndex >= 0;
                bool eye = false;
                bool direct = false;
                bool transparent = false;
                foreach (var material in part.Materials)
                {
                    var descriptor = catalog.Materials[material.DescriptorIndex];
                    eye |= descriptor.ProgramKind == MaterialProgram.Eye;
                    direct |= descriptor.ProgramKind == MaterialProgram.Direct || descriptor.ProgramKind == MaterialProgram.ApparelOptimized && !CharacterApparelProgram.Renders(descriptor);
                    transparent |= descriptor.SurfaceTransparent;
                }
                SegmentKind kind = physicsOwned ? SegmentKind.PhysicsOwnedSegment
                    : entry.ProtectedByAnimation ? SegmentKind.ProtectedSegment
                    : eye ? SegmentKind.EyeSegment
                    : direct ? SegmentKind.DirectProgramSegment
                    : transparent ? SegmentKind.TransparentSegment
                    : entry.ExpressionBearing || Captures(resolved, entry) ? SegmentKind.ExpressionSegment
                    : entry.UniformRecordOnly || entry.UseSourceBounds ? SegmentKind.UniformRecordSegment
                    : SegmentKind.MergedOpaque;

                if (kind != SegmentKind.MergedOpaque)
                {
                    var standalone = new RenderGroupPlan
                    {
                        Kind = kind, StandalonePartIndex = part.PartIndex, UniformRecord = true,
                        PhysicsPolicySlot = physicsOwned ? catalog.PhysicsDefinitions[owningPhysicsIndex].LockedShapePolicySlot : -1,
                        Key = RenderGroupKey.FromDescriptor(catalog.Materials[part.Materials[0].DescriptorIndex], entry)
                    };
                    for (int submesh = 0; submesh < part.Materials.Count; submesh++)
                        standalone.Sources.Add(CreateSource(part, submesh, 0, physicsOwned));
                    plan.Groups.Add(standalone);
                    continue;
                }

                for (int submesh = 0; submesh < part.Materials.Count; submesh++)
                {
                    var source = CreateSource(part, submesh, -1, false);
                    var candidates = new List<GroupSource> { source };
                    var key = RenderGroupKey.FromDescriptor(catalog.Materials[source.DescriptorIndex], entry, library.SamplerSignature(source.Record));
                    RenderGroupPlan chosen = null;
                    RenderGroupKey chosenKey = key;
                    int chosenOverlap = -1;
                    foreach (var group in opaqueGroups)
                    {
                        if (separateParts && group.Sources[0].PartIndex != part.PartIndex) continue;
                        if (!group.Key.TryMergeSamplers(key, out var merged) || group.Sources.Count == MaxRecordsPerGroup || !PagesFit(group, candidates, catalog)) continue;
                        int overlap = CountPageOverlap(group, candidates, catalog);
                        if (chosen != null && overlap <= chosenOverlap) continue;
                        chosen = group;
                        chosenKey = merged;
                        chosenOverlap = overlap;
                    }
                    if (chosen == null)
                    {
                        chosen = new RenderGroupPlan { Key = key, Kind = kind };
                        opaqueGroups.Add(chosen);
                    }
                    else chosen.Key = chosenKey;
                    source.RecordIndex = chosen.Sources.Count;
                    chosen.Sources.Add(source);
                    FillRolePages(chosen, catalog);
                }
            }
            plan.Groups.AddRange(opaqueGroups);
            return plan;
        }

        private static GroupSource CreateSource(ResolvedPart part, int submesh, int record, bool physicsOwned)
        {
            return new GroupSource
            {
                PartIndex = part.PartIndex, Submesh = submesh, DescriptorIndex = part.Materials[submesh].DescriptorIndex,
                RecordIndex = record, DefinitionId = part.DefinitionId, HasPhysics = physicsOwned,
                Record = part.Materials[submesh].Record, Role = part.Role, Slot = part.Slot
            };
        }

        private static bool PagesFit(RenderGroupPlan group, List<GroupSource> candidates, CharacterCatalogSO catalog)
        {
            return DistinctPagesAfter(group, candidates, catalog, 0) <= MaxPagesPerRole
                && DistinctPagesAfter(group, candidates, catalog, 1) <= MaxPagesPerRole
                && DistinctPagesAfter(group, candidates, catalog, 2) <= MaxPagesPerRole;
        }

        private static int CountPageOverlap(RenderGroupPlan group, List<GroupSource> candidates, CharacterCatalogSO catalog)
        {
            int overlap = 0;
            foreach (var source in candidates)
            {
                if (Array.IndexOf(group.BasePages, source.Record.BaseAddress.Page) >= 0) overlap++;
                if (Array.IndexOf(group.MaskPages, source.Record.MaskAddress.Page) >= 0) overlap++;
                if (Array.IndexOf(group.NormalPages, source.Record.NormalAddress.Page) >= 0) overlap++;
            }
            return overlap;
        }

        private static int DistinctPagesAfter(RenderGroupPlan group, List<GroupSource> candidates, CharacterCatalogSO catalog, int role)
        {
            var pages = new List<int>();
            CollectPages(group, catalog, role, pages);
            foreach (var source in candidates)
                AddPage(pages, PageOf(source.Record, role));
            return pages.Count;
        }

        private static void CollectPages(RenderGroupPlan group, CharacterCatalogSO catalog, int role, List<int> pages)
        {
            foreach (var source in group.Sources)
                AddPage(pages, PageOf(source.Record, role));
        }

        private static void AddPage(List<int> pages, int page)
        {
            if (page >= 0 && !pages.Contains(page))
                pages.Add(page);
        }

        private static int PageOf(AppearanceRecord descriptor, int role)
        {
            switch (role)
            {
                case 0: return descriptor.BaseAddress.Page;
                case 1: return descriptor.MaskAddress.Page;
                case 2: return descriptor.NormalAddress.Page;
                default: return -1;
            }
        }

        private static void FillRolePages(RenderGroupPlan group, CharacterCatalogSO catalog)
        {
            FillRole(group, catalog, 0, group.BasePages);
            FillRole(group, catalog, 1, group.MaskPages);
            FillRole(group, catalog, 2, group.NormalPages);
        }

        private static void FillRole(RenderGroupPlan group, CharacterCatalogSO catalog, int role, int[] target)
        {
            for (int i = 0; i < target.Length; i++)
                target[i] = -1;
            int next = 0;
            foreach (var source in group.Sources)
            {
                int page = PageOf(source.Record, role);
                if (page < 0)
                    continue;
                int slot = System.Array.IndexOf(target, page);
                if (slot < 0)
                {
                    if (next >= target.Length)
                        throw new InvalidOperationException("Standalone renderer exceeds four selected texture pages for one role");
                    target[next] = page;
                    next++;
                }
            }
        }
    }
}
