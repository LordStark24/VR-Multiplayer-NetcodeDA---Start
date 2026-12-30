using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class PhysicsDescriptorCompiler
    {
        public static void Compile(DefinitionBaseSO definition, GameObject contents, CharacterCatalogSO catalog, CompiledBody body)
        {
            int definitionIndex = catalog.FindDefinitionIndex(definition.Id);
            var entry = catalog.Definitions[definitionIndex];
            foreach (var collider in contents.GetComponentsInChildren<ClothColliderSetup>(true))
            {
                // The authored collider transform is itself part of the body hierarchy, so the rig
                // shell keeps a same-named copy (one is even named "Neck"). Anchoring on it would
                // apply the collider's own pose and the morph-adaptation pose twice.
                Transform anchor = collider.transform.parent;
                while (anchor != contents.transform && !body.BoneNames.Contains(anchor.name)) anchor = anchor.parent;
                var descriptor = new PhysicsColliderDefinition
                {
                    Shape = (int)collider.Kind, BoneName = anchor.name, Center = collider.Center, Size = collider.Size,
                    Direction = (int)collider.Direction, ReverseDirection = collider.ReverseDirection,
                    RadiusSeparation = collider.RadiusSeparation, AlignedOnCenter = collider.AlignedOnCenter,
                    LocalPosition = anchor.InverseTransformPoint(collider.transform.position),
                    LocalRotation = Quaternion.Inverse(anchor.rotation) * collider.transform.rotation,
                    LocalScale = new Vector3(collider.transform.lossyScale.x / anchor.lossyScale.x,
                        collider.transform.lossyScale.y / anchor.lossyScale.y, collider.transform.lossyScale.z / anchor.lossyScale.z),
                    RigBoneIndex = body.FindBone(anchor.name)
                };
                if (descriptor.RigBoneIndex < 0) throw new InvalidOperationException(definition.Id + ": unmapped collider bone " + anchor.name);
                var adaptation = collider.GetComponent<ColliderBlendShapeAdaptingController>();
                if (adaptation != null)
                {
                    descriptor.AdaptationPosition = adaptation.StandardPosition;
                    descriptor.AdaptationEuler = adaptation.StandardRotation;
                    descriptor.AdaptationScale = adaptation.StandardScale;
                    foreach (var mapping in adaptation.Mappings)
                    {
                        int morph = catalog.FindMorphIndex(mapping.BlendShapeName);
                        if (morph < 0) throw new InvalidOperationException(definition.Id + ": unmapped collider morph " + mapping.BlendShapeName);
                        descriptor.Morphs.Add(new PhysicsColliderMorph { MorphIndex = morph, PositionDelta = mapping.Position - adaptation.StandardPosition,
                            EulerDelta = mapping.Rotation - adaptation.StandardRotation, ScaleDelta = mapping.Scale - adaptation.StandardScale });
                    }
                }
                entry.PhysicsColliders.Add(descriptor);
            }
            foreach (var setup in contents.GetComponentsInChildren<ClothPhysicsSetup>(true))
            {
                string clothPath = Path(contents.transform, setup.transform);
                var physics = new PhysicsDefinition
                {
                    DefinitionIndex = definitionIndex, DefinitionId = definition.Id,
                    OwningPartGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(definition)) + ":cloth:" + clothPath,
                    SourcePrefabGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(definition.PrefabTemplate)),
                    SourcePrefab = definition.PrefabTemplate,
                    ClothPath = clothPath, ClothName = setup.name,
                    ClothLocalPosition = contents.transform.InverseTransformPoint(setup.transform.position),
                    ClothLocalRotation = Quaternion.Inverse(contents.transform.rotation) * setup.transform.rotation,
                    ClothLocalScale = setup.transform.lossyScale, ParametersJson = setup.ParametersJson,
                    RootBoneNames = new List<string>(setup.RootBoneNames), CollisionBoneNames = new List<string>(setup.CollisionBoneNames),
                    CustomSkinningBoneNames = new List<string>(setup.CustomSkinningBoneNames),
                    NormalAlignmentBoneName = setup.NormalAlignmentBoneName, InertiaAnchorBoneName = setup.InertiaAnchorBoneName,
                    DistanceCullingBoneName = setup.DistanceCullingBoneName, SyncPartnerPath = setup.SyncPartnerPath,
                    SelectionPositions = setup.SelectionPositions != null ? (Vector3[])setup.SelectionPositions.Clone() : Array.Empty<Vector3>(),
                    SelectionAttributes = setup.SelectionAttributes != null ? (byte[])setup.SelectionAttributes.Clone() : Array.Empty<byte>(),
                    SelectionMaxConnectionDistance = setup.SelectionMaxConnectionDistance, SelectionUserEdit = setup.SelectionUserEdit,
                    PaintMaps = new List<Texture2D>(setup.PaintMaps),
                    LockedShapePolicySlot = definition.ReferenceSlot != null && (definition.ReferenceSlot.BodySlot == Slots.Bottom || definition.ReferenceSlot.BodySlot == Slots.Top_Bottom)
                        ? (int)definition.ReferenceSlot.BodySlot : -1
                };
                foreach (var renderer in setup.CullingRenderers)
                {
                    string path = Path(contents.transform, renderer.transform);
                    int part = entry.PartIndices.FindIndex(index => catalog.PartAssets[index].SourceRendererPath == path);
                    if (part < 0) throw new InvalidOperationException(definition.Id + ": culling renderer not compiled: " + path);
                    physics.CullingPartIndices.Add(entry.PartIndices[part]);
                }
                if (definition.ReferenceSlot?.BodySlot == Slots.Head)
                {
                    string name = body.BoneNames[body.HeadIndex];
                    var reference = CharacterAPI.FindChildByNameRecursive(contents.transform, name);
                    if (reference != null)
                    {
                        physics.RealignToBone = true; physics.RealignBoneName = name;
                        physics.RealignLocalPosition = reference.InverseTransformPoint(setup.transform.position);
                        physics.RealignLocalRotation = Quaternion.Inverse(reference.rotation) * setup.transform.rotation;
                        var clothScale = setup.transform.lossyScale; var stretch = physics.RealignStretch(reference.localToWorldMatrix);
                        physics.RealignLocalScale = new Vector3(clothScale.x / stretch.x, clothScale.y / stretch.y, clothScale.z / stretch.z);
                    }
                }
                foreach (var renderer in setup.SourceRenderers)
                {
                    string path = Path(contents.transform, renderer.transform);
                    int part = entry.PartIndices.Find(i => catalog.PartAssets[i].SourceRendererPath == path);
                    if (!entry.PartIndices.Contains(part) || catalog.PartAssets[part].SourceRendererPath != path)
                        throw new InvalidOperationException(definition.Id + ": cloth source renderer not compiled: " + path);
                    physics.SourcePartIndices.Add(part);
                    if (ClassifyMorphVariance(renderer.GetComponent<SkinnedMeshRenderer>()?.sharedMesh)) physics.MorphVariance = 1;
                }
                if (physics.SourcePartIndices.Count > 0)
                {
                    physics.OwningPartIndex = physics.SourcePartIndices[0];
                    physics.SourcePartGuid = catalog.PartAssets[physics.OwningPartIndex].PartGuid;
                    physics.OwningRendererName = catalog.PartAssets[physics.OwningPartIndex].SourceRendererName;
                    var mesh = catalog.PartAssets[physics.OwningPartIndex].GeometryAt(0).SourceMesh;
                    physics.OriginalMeshGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(mesh));
                    physics.OriginalMeshName = mesh.name;
                    physics.OriginalMeshVertexCount = mesh.vertexCount;
                }
                else physics.MorphVariance = 1;
                var restNames = new HashSet<string>(physics.RootBoneNames.Concat(physics.CustomSkinningBoneNames), StringComparer.Ordinal);
                foreach (int part in physics.SourcePartIndices)
                {
                    var asset = catalog.PartAssets[part];
                    foreach (var variant in asset.Variants)
                    {
                        using var weights = variant.SourceMesh.GetAllBoneWeights();
                        foreach (var weight in weights) if (weight.weight > 0f) restNames.Add(asset.SourceBoneNames[weight.boneIndex]);
                        if (ClassifyMorphVariance(variant.SourceMesh)) physics.MorphVariance = 1;
                    }
                }
                foreach (string name in physics.RootBoneNames)
                {
                    var root = CharacterAPI.FindChildByNameRecursive(contents.transform, name);
                    if (root == null) throw new InvalidOperationException(definition.Id + ": missing cloth root " + name);
                    foreach (var child in root.GetComponentsInChildren<Transform>(true)) restNames.Add(child.name);
                }
                if (physics.RealignToBone) restNames.Add(physics.RealignBoneName);
                if (!string.IsNullOrEmpty(physics.InertiaAnchorBoneName)) restNames.Add(physics.InertiaAnchorBoneName);
                if (!string.IsNullOrEmpty(physics.NormalAlignmentBoneName)) restNames.Add(physics.NormalAlignmentBoneName);
                foreach (string name in restNames.OrderBy(name => name, StringComparer.Ordinal))
                {
                    if (body.FindBone(name) < 0) throw new InvalidOperationException(definition.Id + ": unmapped cloth rest bone " + name);
                    physics.RestBoneNames.Add(name);
                }
                if (setup.InitData != null)
                {
                    var init = setup.InitData;
                    physics.ClothType = init.ClothType;
                    physics.InitData = new PhysicsInitSnapshot
                    {
                        InitVersion = init.InitVersion, LocalHash = init.LocalHash, GlobalHash = init.GlobalHash, ClothType = init.ClothType,
                        ClothTransform = Record(init.ClothTransformRecord), NormalAdjustmentTransform = Record(init.NormalAdjustmentTransformRecord),
                        CustomSkinningBoneRecords = init.CustomSkinningBoneRecords.Select(Record).ToList(),
                        ClothSetupDataList = init.ClothSetupDataList.Select(RenderSetup).ToList()
                    };
                }
                int index = catalog.PhysicsDefinitions.Count;
                catalog.PhysicsDefinitions.Add(physics);
                foreach (int part in physics.SourcePartIndices)
                {
                    catalog.PartAssets[part].PhysicsDefinitionIndex = index;
                    catalog.Parts[part].PhysicsDefinitionIndex = index;
                }
            }
        }

        public static bool ClassifyMorphVariance(Mesh mesh)
        {
            if (mesh == null) return false;
            var positions = new Vector3[mesh.vertexCount];
            var normals = new Vector3[mesh.vertexCount];
            var tangents = new Vector3[mesh.vertexCount];
            for (int channel = 0; channel < mesh.blendShapeCount; channel++)
            {
                if (!MorphSemantics.IsLockedBodyShape(mesh.GetBlendShapeName(channel))) continue;
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(channel); frame++)
                {
                    mesh.GetBlendShapeFrameVertices(channel, frame, positions, normals, tangents);
                    if (positions.Any(v => v.sqrMagnitude > 0f) || normals.Any(v => v.sqrMagnitude > 0f) || tangents.Any(v => v.sqrMagnitude > 0f)) return true;
                }
            }
            return false;
        }

        private static PhysicsTransformRecord Record(ClothPhysicsSetup.TransformRecordSnapshot source) => source == null ? null : new PhysicsTransformRecord
        {
            BoneName = source.Transform != null ? source.Transform.name : null, LocalPosition = source.LocalPosition, LocalRotation = source.LocalRotation,
            LocalScale = source.Scale, Position = source.Position, Rotation = source.Rotation, Scale = source.Scale,
            LocalToWorld = source.LocalToWorldMatrix, WorldToLocal = source.WorldToLocalMatrix
        };

        private static PhysicsRenderSetupSnapshot RenderSetup(ClothPhysicsSetup.RenderSetupSnapshot source) => new PhysicsRenderSetupSnapshot
        {
            SetupType = source.SetupType, VertexCount = source.VertexCount, HasSkinnedMesh = source.HasSkinnedMesh, HasBoneWeight = source.HasBoneWeight,
            SkinRootBoneIndex = source.SkinRootBoneIndex, RenderTransformIndex = source.RenderTransformIndex, SkinBoneCount = source.SkinBoneCount,
            TransformCount = source.TransformCount, UseTransformCount = source.UseTransformCount, UseTransformIndexArray = (int[])source.UseTransformIndexArray.Clone(),
            TransformBoneNames = source.TransformArray.Select(t => t != null ? t.name : null).ToArray(),
            TransformPositions = (Vector3[])source.TransformPositions.Clone(), TransformRotations = (Quaternion[])source.TransformRotations.Clone(),
            TransformLocalPositions = (Vector3[])source.TransformLocalPositions.Clone(), TransformLocalRotations = (Quaternion[])source.TransformLocalRotations.Clone(),
            TransformScales = (Vector3[])source.TransformScales.Clone(), InitRenderLocalToWorld = source.InitRenderLocalToWorld,
            InitRenderWorldToLocal = source.InitRenderWorldToLocal, InitRenderRotation = source.InitRenderRotation, InitRenderScale = source.InitRenderScale,
            OriginalMeshName = source.OriginalMesh != null ? source.OriginalMesh.name : null,
            OriginalMeshGuid = source.OriginalMesh != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source.OriginalMesh)) : null
        };

        private static string Path(Transform root, Transform target)
        {
            var segments = new List<string>();
            for (var current = target; current != root; current = current.parent) segments.Add(current.name);
            segments.Reverse();
            return string.Join("/", segments);
        }
    }
}
