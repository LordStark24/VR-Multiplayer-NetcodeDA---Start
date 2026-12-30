using UnityEngine;

namespace QFS
{
    internal sealed partial class CharacterAssembly
    {
        bool _hatRestChanged, _hatClothDirty;
        int _hatClothAdmissionFrame;
        ulong _hatPhysicsRevision;

        void PrepareHatClothRenderer(RenderGroupInstance group)
        {
            if (!HatStyleRuntime.Enabled || !CharacterDrawPlanner.IsSimulatedCloth(group.Plan)) return;
            if (group.Artifact.EditableBuild != null && !group.Artifact.EditableBuild.RestChanged) return;
            _hatRestChanged = true;
            ShowHatClothAtRest(group);
        }

        // Takes the group off the renderer its cloth simulates and shows its mesh on a renderer of its own, at rest. The
        // cloth keeps its renderer, hidden, until the cloth attached next has taken over. False when no cloth draws the group.
        bool ShowHatClothAtRest(RenderGroupInstance group)
        {
            if (!(Physics.Lease is ICharacterClothLease cloth) || !cloth.HideForRest(group.Renderer, group.RendererRoot)) return false;
            var old = group.Renderer;
            var holder = new GameObject(old.name);
            holder.transform.SetParent(old.transform.parent, false);
            holder.transform.localPosition = old.transform.localPosition;
            holder.transform.localRotation = old.transform.localRotation;
            holder.transform.localScale = old.transform.localScale;
            var current = holder.AddComponent<SkinnedMeshRenderer>();
            current.localBounds = old.localBounds;
            CharacterBuildService.BindGeometry(current, group.Plan, group.Artifact, _host.Content.Catalog, Rig.Body, Rig.Bones, Rig.Root);
            current.sharedMaterials = old.sharedMaterials;
            current.shadowCastingMode = old.shadowCastingMode; current.receiveShadows = old.receiveShadows;
            current.quality = old.quality; current.lightProbeUsage = old.lightProbeUsage;
            current.reflectionProbeUsage = old.reflectionProbeUsage; current.updateWhenOffscreen = old.updateWhenOffscreen;
            current.enabled = !_suspended; holder.layer = old.gameObject.layer;
            Bounds.ReplaceRenderer(old, current);
            group.Renderer = current; group.RendererRoot = holder; group.OwnsRendererRoot = true;
            RebindPhysicsRenderer(current); RefreshLodMembership();
            return true;
        }

        void MarkHatClothRest()
        {
            if (!_hatRestChanged) return;
            _hatRestChanged = false; _hatClothDirty = true;
            _hatClothAdmissionFrame = Time.frameCount + 1;
        }

        void TickHatCloth()
        {
            if (!_hatClothDirty || HatEditOpen || _hatStyleDirty || Time.frameCount < _hatClothAdmissionFrame || IsBuilding || Current == null) return;
            if (Physics.Status == CharacterPhysicsStatus.Pending || Physics.Status == CharacterPhysicsStatus.Rebuilding) return;
            _hatClothDirty = false;
            BeginPhysicsAttach();
        }

        // The cloth that just came up (and was bound) simulates the hair as the hat pressed it when its attach began. If
        // the hat has moved since, that hair is shown at rest again, as during the drag, and attached once more. The
        // cloth is bound first all the same: the one it replaced is on its way out and takes its renderers with it, so
        // no group may go on drawing those.
        void RestStaleHatCloth()
        {
            if (!HatStyleRuntime.Enabled || _hatPhysicsRevision == _publishedHatRevision || !Current.HairReacts) return;
            var catalog = _host.Content.Catalog;
            bool rested = false;
            foreach (var group in RenderSet.Groups)
                if (CharacterDrawPlanner.IsSimulatedCloth(group.Plan) && group.Plan.Sources.Exists(source => catalog.Parts[source.PartIndex].Category == (int)PartCategory.Hair))
                    rested |= ShowHatClothAtRest(group);
            // Only hair put back at rest here needs the new attach: a hat step that changes a cloth's rest asks for its
            // own (MarkHatClothRest).
            if (!rested) return;
            _hatClothDirty = true;
            _hatClothAdmissionFrame = Time.frameCount + 1;
        }
    }
}
