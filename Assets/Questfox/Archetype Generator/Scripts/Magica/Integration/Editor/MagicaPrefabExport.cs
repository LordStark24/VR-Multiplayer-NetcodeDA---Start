using System;
using System.Collections.Generic;
using System.Linq;
using MagicaCloth2;
using QFS.MagicaPreBuild;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    // Gives an exported character the cloth it gets in Play mode: Magica Cloth components wired to the copy's
    // bones and renderers, the colliders of its items at its current shape, and PreBuild data so the cloth
    // starts without building. Magica Cloth builds them when the prefab is instantiated; a project without
    // Magica Cloth sees missing scripts and plain skinned meshes, as the generator draws cloth without it.
    internal sealed class MagicaPrefabExport : ICharacterPrefabExportExtension
    {
        public IEnumerable<Object> SharedInputs(CharacterAssembly source)
        {
            var catalog = CharacterContent.LoadCatalog();
            return source.Current.PhysicsDefinitionIndices.SelectMany(index => catalog.PhysicsDefinitions[index].PaintMaps);
        }

        public void Export(CharacterPrefabExport export)
        {
            var source = export.Source;
            source.Physics.CaptureDistanceOverrides();
            var catalog = CharacterContent.LoadCatalog();
            var indices = source.Current.PhysicsDefinitionIndices;
            if (indices.Count == 0) return;
            var local = Resources.Load<MagicaPreBuildCatalogSO>("QFSMagica/MagicaPreBuildCatalog");
            if (local == null || local.SchemaVersion != MagicaPreBuildCatalogSO.CurrentSchemaVersion || indices.Any(index => local.RuntimeTemplateFor(catalog, catalog.PhysicsDefinitions[index]) == null))
                throw new InvalidOperationException("Magica Cloth preparation hasn't finished for the current content. Wait for it, then export again.");

            var request = export.CreatePhysicsRequest();
            var colliders = new List<ColliderComponent>();
            var bindings = new ColliderDependencyBindings();
            foreach (int selected in source.Current.Parts.Select(part => part.DefinitionIndex).Distinct())
                foreach (var definition in catalog.Definitions[selected].PhysicsColliders)
                {
                    var collider = MagicaCharacterPhysicsBackend.CreateCollider(export.Bones, definition, bindings, null);
                    collider.gameObject.SetActive(true);
                    colliders.Add(collider);
                }
            bindings.Apply(source.Morphs);

            var cloths = new Dictionary<int, MagicaCloth>();
            foreach (int index in indices)
            {
                var definition = catalog.PhysicsDefinitions[index];
                var template = local.RuntimeTemplateFor(catalog, definition);
                var cloth = Object.Instantiate(template, export.Root.transform, false);
                // Every source names its cloth object "Magica Cloth"; the prefab names it after what it moves:
                // a mesh, or (bone cloth without a renderer) the bones of the definition that owns it.
                cloth.name = (string.IsNullOrEmpty(definition.OwningRendererName) ? definition.DefinitionId + " Bones" : definition.OwningRendererName) + " Cloth";
                cloth.gameObject.SetActive(true);
                foreach (var behaviour in cloth.GetComponentsInChildren<MonoBehaviour>(true))
                    if (!(behaviour is MagicaCloth)) Object.DestroyImmediate(behaviour);
                MagicaCharacterPhysicsBackend.Configure(cloth, request, definition, colliders, catalog);
                cloth.SerializeData.paintMaps = cloth.SerializeData.paintMaps.ConvertAll(export.Shared);
                MagicaCharacterPhysicsBackend.PositionInput(cloth.transform, request, definition);
                cloths.Add(index, cloth);
            }
            foreach (var pair in cloths)
            {
                var definition = catalog.PhysicsDefinitions[pair.Key];
                if (definition.SyncPartnerPath == null) continue;
                int partner = catalog.PhysicsDefinitions.FindIndex(candidate => candidate.SourcePrefabGuid == definition.SourcePrefabGuid && candidate.ClothPath == definition.SyncPartnerPath);
                if (cloths.TryGetValue(partner, out var partnerCloth)) pair.Value.SerializeData.selfCollisionConstraint.syncPartner = partnerCloth;
            }
            foreach (var cloth in cloths.Values)
            {
                var hidden = cloth.GetSerializeData2();
                var data = ScriptableObject.CreateInstance<PreBuildScriptableObject>();
                data.name = export.Name + " " + cloth.name + " PreBuild";
                AssetDatabase.CreateAsset(data, export.NewAssetPath("Magica/" + data.name + ".asset"));
                hidden.preBuildData.buildId = GUID.Generate().ToString();
                hidden.preBuildData.preBuildScriptableObject = data;
                var result = PreBuildDataCreation.CreatePreBuildData(cloth, useNewSaveDialog: false);
                if (result.Result != Define.Result.Success) throw new InvalidOperationException("Magica Cloth PreBuild of " + cloth.name + " failed: " + result.GetResultString());
                AssetDatabase.SaveAssetIfDirty(data);
                hidden.preBuildData.enabled = true;
                var definition = catalog.PhysicsDefinitions[cloths.First(pair => pair.Value == cloth).Key];
                var saved = request.DistanceOverrides.Find(value => value.ClothIdentity == definition.OwningPartGuid);
                if (saved != null) MagicaPhysicsLease.Apply(cloth, saved);
            }
            export.Notes.Add($"It has {cloths.Count} Magica Cloth component(s): the project needs Magica Cloth 2 for them. Without it they are missing scripts and the cloth parts are plain skinned meshes.");
        }
    }
}
