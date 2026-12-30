using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterBuildRequest
    {
        public Transform ActorRoot;
        public ResolvedCharacter Resolved;
        public RecipeSnapshot Snapshot;
        public CompiledBody Body;
        public CharacterRigBinding Rig;
        public CharacterMorphState Morphs;
        public CharacterAppearance Appearance;
        public CharacterPartSelection Selection;
        public CharacterPhysics Physics;
        public bool AttachPhysics;
        public ulong Generation;
        public bool OwnsRig;
        public Action<CharacterBuildOperation> Completed;
        public CharacterRenderSet PreviousRenderSet;
        public CharacterBounds Bounds;
        /// <summary>Composition signature computed by the reconcile that created this request;
        /// publish copies it into the assembly instead of recomputing Plan/BuildKey inside a
        /// streamed publication quantum.</summary>
        internal CharacterComposition Composition;
        /// <summary>Every level's plan for <see cref="Composition"/>; a build selects its levels from it instead of replanning.</summary>
        public DrawPlan FullPlan;
        /// <summary>Visual levels of ordinary groups to build, chosen when planning starts.</summary>
        public int Levels = ~0;
        /// <summary>The instance's LOD levels; protected counterparts are built at each of them with full detail.</summary>
        public int KeptLevels = ~0;
        public Func<int> SelectLevels;
        /// <summary>Adds missing levels to the published character, sharing its rig, bounds, appearance and morphs.</summary>
        public bool AddsLevels;
        internal bool EditableHatStyle;
        internal bool SeparateParts;
        public readonly HashSet<RenderGroupInstance> ReusedGroups = new HashSet<RenderGroupInstance>();
        public readonly List<CharacterPartSelection.PartEntry> ForeignShells = new List<CharacterPartSelection.PartEntry>();
        public readonly HashSet<GameObject> ReusedPartOwners = new HashSet<GameObject>();
    }

    internal sealed class CharacterBuildOperation
    {
        public enum Stage
        {
            Capturing,
            Resolving,
            AcquiringContent,
            AcquiringRig,
            Planning,
            ReadingSources,
            JobsPending,
            CreatingMeshes,
            Binding,
            Publishing,
            Ready,
            Cancelled,
            Failed
        }

        public readonly struct AwaitingBuild
        {
            public AwaitingBuild(GeometryStore.Entry entry, int groupIndex)
            {
                Entry = entry;
                GroupIndex = groupIndex;
            }

            public GeometryStore.Entry Entry { get; }
            public int GroupIndex { get; }
        }

        public CharacterBuildRequest Request;
        public Stage Current = Stage.Capturing;
        public DrawPlan Plan;
        public readonly List<RenderGroupInstance> StagedGroups = new List<RenderGroupInstance>();
        public readonly List<GeometryArtifact> LeasedArtifacts = new List<GeometryArtifact>();
        public readonly List<AwaitingBuild> Awaiting = new List<AwaitingBuild>();
        public int GroupCursor;
        public int ForeignCursor;
        public int WaitingCursor;
        public readonly List<int> TexturePages = new List<int>();
        public readonly List<int> MaterialDescriptors = new List<int>();
        public readonly List<int> OptimizedMaterialDescriptors = new List<int>();
        public int ContentCursor;
        public int PartCursor;
        public RenderGroupInstance BindingGroup;
        public int BindingSourceCursor;
        public bool StagingReleased;
        public bool ResourcesTransferred;
        public bool SchedulingNative;
        // Planned ahead with the rest of a batch built at once (CharacterBuildService.PlanAhead): its hat maps are made on a
        // job worker meanwhile (HatPrep).
        public bool PlannedAhead;
        // Its hat wearer's maps were made ahead on a job worker (a streamed or batch build): let go after it (HatPrep.LetGo).
        public bool MapsAhead;
        // A hat style drag step (CharacterAssembly.HatStyleStreamed): its meshes' few short jobs are waited for in the frame,
        // so the new hat shows a frame or two sooner.
        public bool QuickJobs;
        public int PublishPhase;
        public Exception Failure;

        public bool IsTerminal => Current == Stage.Ready || Current == Stage.Cancelled || Current == Stage.Failed;

        public void Cancel()
        {
            if (IsTerminal)
                return;
            Current = Stage.Cancelled;
        }
    }
}
