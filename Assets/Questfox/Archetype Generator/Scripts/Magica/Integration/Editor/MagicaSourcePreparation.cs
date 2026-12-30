using System;
using System.Collections.Generic;
using System.Linq;
using MagicaCloth2;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using QFS.CharacterCompilation;

namespace QFS
{
    [InitializeOnLoad]
    internal static class MagicaSourcePreparation
    {
        static MagicaSourcePreparation() => CharacterCompilationSources.PreparingPrefab += Capture;

        private static void Capture(GameObject contents)
        {
            foreach (var cloth in contents.GetComponentsInChildren<MagicaCloth>(true)) CaptureCloth(cloth);
            foreach (var collider in contents.GetComponentsInChildren<ColliderComponent>(true)) CaptureCollider(collider);
        }

        private static void CaptureCloth(MagicaCloth cloth)
        {
            var source = cloth.SerializeData;

            var setup = cloth.GetComponent<ClothPhysicsSetup>();
            if (setup == null) setup = cloth.gameObject.AddComponent<ClothPhysicsSetup>();

            var sanitized = new ClothSerializeData();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), sanitized);
            sanitized.sourceRenderers.Clear();
            sanitized.paintMaps.Clear();
            sanitized.rootBones.Clear();
            sanitized.customSkinningSetting.skinningBones.Clear();
            sanitized.normalAlignmentSetting.adjustmentTransform = null;
            sanitized.cullingSettings.cameraCullingRenderers.Clear();
            sanitized.cullingSettings.distanceCullingReferenceObject = null;
            sanitized.inertiaConstraint.anchor = null;
            sanitized.colliderCollisionConstraint.colliderList.Clear();
            sanitized.colliderCollisionConstraint.collisionBones.Clear();
            sanitized.selfCollisionConstraint.syncPartner = null;
            setup.ParametersJson = JsonUtility.ToJson(sanitized);

            setup.CustomSkinningBoneNames = source.customSkinningSetting.skinningBones.Where(t => t != null).Select(t => t.name).ToList();
            setup.SourceRenderers = source.sourceRenderers.Where(r => r != null).ToList();
            setup.PaintMaps = source.paintMaps.Where(t => t != null).ToList();
            setup.RootBoneNames = source.rootBones.Where(b => b != null).Select(b => b.name).ToList();
            setup.CollisionBoneNames = source.colliderCollisionConstraint.collisionBones.Where(b => b != null).Select(b => b.name).ToList();
            setup.NormalAlignmentBoneName = source.normalAlignmentSetting.adjustmentTransform != null ? source.normalAlignmentSetting.adjustmentTransform.name : "";
            setup.InertiaAnchorBoneName = source.inertiaConstraint.anchor != null ? source.inertiaConstraint.anchor.name : "";
            setup.CullingRenderers = source.cullingSettings.cameraCullingRenderers.Where(renderer => renderer != null).ToList();
            setup.DistanceCullingBoneName = source.cullingSettings.distanceCullingReferenceObject != null ? source.cullingSettings.distanceCullingReferenceObject.name : null;
            setup.SyncPartnerPath = source.selfCollisionConstraint.syncPartner != null ? RelativePath(cloth.transform.root, source.selfCollisionConstraint.syncPartner.transform) : null;

            var selection = cloth.GetSerializeData2().selectionData;
            if (selection != null && selection.Count > 0)
            {
                setup.SelectionPositions = new Vector3[selection.Count];
                setup.SelectionAttributes = new byte[selection.Count];
                for (int i = 0; i < selection.Count; i++)
                {
                    setup.SelectionPositions[i] = selection.positions[i];
                    setup.SelectionAttributes[i] = selection.attributes[i].Value;
                }
                setup.SelectionMaxConnectionDistance = selection.maxConnectionDistance;
                setup.SelectionUserEdit = selection.userEdit;
            }
            else
            {
                setup.SelectionPositions = Array.Empty<Vector3>();
                setup.SelectionAttributes = Array.Empty<byte>();
                setup.SelectionMaxConnectionDistance = 0f;
                setup.SelectionUserEdit = false;
            }

            setup.InitData = SnapshotInitData(cloth.GetSerializeData2().initData);

        }

        private static void CaptureCollider(ColliderComponent collider)
        {
            var setup = collider.GetComponent<ClothColliderSetup>();
            if (setup == null) setup = collider.gameObject.AddComponent<ClothColliderSetup>();

            setup.Center = collider.center;
            setup.Size = collider.GetSize();

            switch (collider)
            {
                case MagicaCapsuleCollider capsule:
                    setup.Kind = ClothColliderSetup.ColliderKind.Capsule;
                    setup.Direction = (ClothColliderSetup.CapsuleAxis)capsule.direction;
                    setup.ReverseDirection = capsule.reverseDirection;
                    setup.RadiusSeparation = capsule.radiusSeparation;
                    setup.AlignedOnCenter = capsule.alignedOnCenter;
                    break;
                case MagicaSphereCollider:
                    setup.Kind = ClothColliderSetup.ColliderKind.Sphere;
                    break;
                case MagicaPlaneCollider:
                    setup.Kind = ClothColliderSetup.ColliderKind.Plane;
                    break;
                default:
                    throw new InvalidOperationException($"Collider type '{collider.GetType().Name}' on '{collider.name}' is not supported by the baker yet.");
            }

        }

        private static string RelativePath(Transform root, Transform target)
        {
            var segments = new List<string>();
            for (var current = target; current != root; current = current.parent) segments.Add(current.name);
            segments.Reverse();
            return string.Join("/", segments);
        }

        private static ClothPhysicsSetup.ClothInitDataSnapshot SnapshotInitData(ClothInitSerializeData initData)
        {
            if (initData == null || initData.HasData() == false)
                return null;

            return new ClothPhysicsSetup.ClothInitDataSnapshot
            {
                InitVersion = initData.initVersion,
                LocalHash = initData.localHash,
                GlobalHash = initData.globalHash,
                ClothType = (int)initData.clothType,
                ClothTransformRecord = SnapshotTransformRecord(initData.clothTransformRecord),
                NormalAdjustmentTransformRecord = SnapshotTransformRecord(initData.normalAdjustmentTransformRecord),
                CustomSkinningBoneRecords = initData.customSkinningBoneRecords != null
                    ? initData.customSkinningBoneRecords.Select(SnapshotTransformRecord).ToList()
                    : new List<ClothPhysicsSetup.TransformRecordSnapshot>(),
                ClothSetupDataList = initData.clothSetupDataList != null
                    ? initData.clothSetupDataList.Select(SnapshotRenderSetup).ToList()
                    : new List<ClothPhysicsSetup.RenderSetupSnapshot>()
            };
        }

        private static ClothPhysicsSetup.TransformRecordSnapshot SnapshotTransformRecord(TransformRecordSerializeData record)
        {
            if (record == null)
                return null;

            return new ClothPhysicsSetup.TransformRecordSnapshot
            {
                Transform = record.transform,
                LocalPosition = record.localPosition,
                LocalRotation = record.localRotation,
                Position = record.position,
                Rotation = record.rotation,
                Scale = record.scale,
                LocalToWorldMatrix = record.localToWorldMatrix,
                WorldToLocalMatrix = record.worldToLocalMatrix
            };
        }

        private static ClothPhysicsSetup.RenderSetupSnapshot SnapshotRenderSetup(RenderSetupSerializeData data)
        {
            if (data == null)
                return null;

            return new ClothPhysicsSetup.RenderSetupSnapshot
            {
                SetupType = (int)data.setupType,
                VertexCount = data.vertexCount,
                HasSkinnedMesh = data.hasSkinnedMesh,
                HasBoneWeight = data.hasBoneWeight,
                SkinRootBoneIndex = data.skinRootBoneIndex,
                RenderTransformIndex = data.renderTransformIndex,
                SkinBoneCount = data.skinBoneCount,
                TransformCount = data.transformCount,
                UseTransformCount = data.useTransformCount,
                UseTransformIndexArray = data.useTransformIndexArray != null ? (int[])data.useTransformIndexArray.Clone() : Array.Empty<int>(),
                TransformArray = data.transformArray != null ? (Transform[])data.transformArray.Clone() : Array.Empty<Transform>(),
                TransformPositions = ToVector3Array(data.transformPositions),
                TransformRotations = ToQuaternionArray(data.transformRotations),
                TransformLocalPositions = ToVector3Array(data.transformLocalPositions),
                TransformLocalRotations = ToQuaternionArray(data.transformLocalRotations),
                TransformScales = ToVector3Array(data.transformScales),
                InitRenderLocalToWorld = data.initRenderLocalToWorld,
                InitRenderWorldToLocal = data.initRenderWorldtoLocal,
                InitRenderRotation = new Quaternion(data.initRenderRotation.value.x, data.initRenderRotation.value.y, data.initRenderRotation.value.z, data.initRenderRotation.value.w),
                InitRenderScale = data.initRenderScale,
                OriginalMesh = data.originalMesh
            };
        }

        private static Vector3[] ToVector3Array(float3[] source)
        {
            if (source == null)
                return Array.Empty<Vector3>();

            var result = new Vector3[source.Length];
            for (int i = 0; i < source.Length; i++)
                result[i] = source[i];
            return result;
        }

        private static Quaternion[] ToQuaternionArray(quaternion[] source)
        {
            if (source == null)
                return Array.Empty<Quaternion>();

            var result = new Quaternion[source.Length];
            for (int i = 0; i < source.Length; i++)
                result[i] = new Quaternion(source[i].value.x, source[i].value.y, source[i].value.z, source[i].value.w);
            return result;
        }

    }
}
