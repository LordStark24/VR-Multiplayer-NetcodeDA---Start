using System.Collections.Generic;
using MagicaCloth2;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace QFS
{
    // The inverse of ClothPhysicsBaker, run at edit time instead of at runtime. This whole assembly
    // only compiles once a project actually has MagicaCloth2 installed and MAGICACLOTH2 is defined
    // (see QFS.MagicaIntegration.Editor.asmdef's defineConstraints) — so simply existing/compiling IS
    // the "detect MagicaCloth is present" check. Once that's true, every shipped prefab still carrying
    // baked ClothColliderSetup/ClothPhysicsSetup data gets its live collider/MagicaCloth components
    // rebuilt directly on the prefab asset, on disk, restoring it to look exactly like the originally
    // authored (never-baked) prefab — ClothInitCleaning is already sitting there untouched
    // (see ClothPhysicsBaker), so there's nothing to restore for it.
    internal static class ClothPhysicsReverseBaker
    {
        // Wherever the buyer keeps the package; they rename or move its folder (PackagePaths).
        private static string PackFolder => PackagePaths.Root;

        internal static void RestoreAll()
        {
            var prefabPaths = FindPrefabsWithBakedData(PackFolder);
            foreach (var path in prefabPaths)
                RestorePrefab(path);

            if (prefabPaths.Count > 0)
                Debug.Log($"[ClothPhysicsReverseBaker] Restored MagicaCloth on {prefabPaths.Count} prefab(s).");
        }

        private static List<string> FindPrefabsWithBakedData(string searchFolder)
        {
            var result = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { searchFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                if (prefab.GetComponentsInChildren<ClothColliderSetup>(true).Length > 0 ||
                    prefab.GetComponentsInChildren<ClothPhysicsSetup>(true).Length > 0)
                    result.Add(path);
            }
            return result;
        }

        private static void RestorePrefab(string prefabPath)
        {
            using var scope = new PrefabUtility.EditPrefabContentsScope(prefabPath);
            var root = scope.prefabContentsRoot;

            // Colliders first — RestoreCloth below needs the live ColliderComponents they produce
            // to populate each cloth's own collision list, same order the old runtime path used.
            foreach (var setup in root.GetComponentsInChildren<ClothColliderSetup>(true))
                RestoreCollider(setup);

            foreach (var setup in root.GetComponentsInChildren<ClothPhysicsSetup>(true))
                RestoreCloth(setup, root);
        }

        private static void RestoreCollider(ClothColliderSetup setup)
        {
            if (setup.GetComponent<ColliderComponent>() != null) return;

            ColliderComponent collider;
            switch (setup.Kind)
            {
                case ClothColliderSetup.ColliderKind.Sphere:
                    collider = setup.gameObject.AddComponent<MagicaSphereCollider>();
                    break;
                case ClothColliderSetup.ColliderKind.Plane:
                    collider = setup.gameObject.AddComponent<MagicaPlaneCollider>();
                    break;
                default:
                    var capsule = setup.gameObject.AddComponent<MagicaCapsuleCollider>();
                    capsule.direction = (MagicaCapsuleCollider.Direction)setup.Direction;
                    capsule.reverseDirection = setup.ReverseDirection;
                    capsule.radiusSeparation = setup.RadiusSeparation;
                    capsule.alignedOnCenter = setup.AlignedOnCenter;
                    collider = capsule;
                    break;
            }

            collider.center = setup.Center;
            collider.SetSize(setup.Size);

            Object.DestroyImmediate(setup);
        }

        private static void RestoreCloth(ClothPhysicsSetup setup, GameObject root)
        {
            if (setup.GetComponent<MagicaCloth>() != null) return;

            var cloth = setup.gameObject.AddComponent<MagicaCloth>();
            var data = cloth.SerializeData;

            JsonUtility.FromJsonOverwrite(setup.ParametersJson, data);

            data.sourceRenderers = new List<Renderer>(setup.SourceRenderers);
            data.paintMaps = new List<Texture2D>(setup.PaintMaps);
            data.rootBones = ResolveBones(setup.RootBoneNames, root);
            data.colliderCollisionConstraint.collisionBones = ResolveBones(setup.CollisionBoneNames, root);
            data.normalAlignmentSetting.adjustmentTransform = ResolveBone(setup.NormalAlignmentBoneName, root);
            data.inertiaConstraint.anchor = ResolveBone(setup.InertiaAnchorBoneName, root);
            data.customSkinningSetting.skinningBones = ResolveBones(setup.CustomSkinningBoneNames, root);
            data.cullingSettings.cameraCullingRenderers = new List<Renderer>(setup.CullingRenderers);
            if (!string.IsNullOrEmpty(setup.DistanceCullingBoneName)) data.cullingSettings.distanceCullingReferenceObject = ResolveBone(setup.DistanceCullingBoneName, root).gameObject;
            if (setup.SyncPartnerPath != null)
            {
                var partner = setup.SyncPartnerPath.Length == 0 ? root.transform : root.transform.Find(setup.SyncPartnerPath);
                data.selfCollisionConstraint.syncPartner = partner.GetComponent<MagicaCloth>();
            }

            foreach (var collider in root.GetComponentsInChildren<ColliderComponent>(true))
            {
                if (!data.colliderCollisionConstraint.colliderList.Contains(collider))
                    data.colliderCollisionConstraint.colliderList.Add(collider);
            }

            data.DataValidate();

            if (setup.SelectionPositions != null && setup.SelectionPositions.Length > 0)
            {
                var selection = new SelectionData(setup.SelectionPositions.Length);
                for (int i = 0; i < setup.SelectionPositions.Length; i++)
                {
                    selection.positions[i] = setup.SelectionPositions[i];
                    selection.attributes[i] = new VertexAttribute(setup.SelectionAttributes[i]);
                }
                selection.maxConnectionDistance = setup.SelectionMaxConnectionDistance;
                selection.userEdit = setup.SelectionUserEdit;
                cloth.GetSerializeData2().selectionData = selection;
            }

            if (setup.InitData != null && setup.InitData.HasData())
                cloth.GetSerializeData2().initData = RestoreInitData(setup.InitData);

            // Deliberately no BuildAndRun() here — that call hard-requires Play Mode (MagicaCloth2
            // throws otherwise). Leaving serializeData/serializeData2 populated is exactly the state
            // an originally hand-authored, never-baked prefab was already shipped in — MagicaCloth's
            // own Start()/AutoBuild() takes it from here the first time this prefab is instantiated.
            Object.DestroyImmediate(setup);
        }

        private static ClothInitSerializeData RestoreInitData(ClothPhysicsSetup.ClothInitDataSnapshot snapshot)
        {
            var init = new ClothInitSerializeData
            {
                initVersion = snapshot.InitVersion,
                localHash = snapshot.LocalHash,
                globalHash = snapshot.GlobalHash,
                clothType = (ClothProcess.ClothType)snapshot.ClothType,
                clothTransformRecord = RestoreTransformRecord(snapshot.ClothTransformRecord),
                normalAdjustmentTransformRecord = RestoreTransformRecord(snapshot.NormalAdjustmentTransformRecord),
                customSkinningBoneRecords = new List<TransformRecordSerializeData>(),
                clothSetupDataList = new List<RenderSetupSerializeData>()
            };

            if (snapshot.CustomSkinningBoneRecords != null)
            {
                foreach (var record in snapshot.CustomSkinningBoneRecords)
                    init.customSkinningBoneRecords.Add(RestoreTransformRecord(record));
            }

            if (snapshot.ClothSetupDataList != null)
            {
                foreach (var setup in snapshot.ClothSetupDataList)
                    init.clothSetupDataList.Add(RestoreRenderSetup(setup));
            }

            return init;
        }

        private static TransformRecordSerializeData RestoreTransformRecord(ClothPhysicsSetup.TransformRecordSnapshot snapshot)
        {
            if (snapshot == null)
                return new TransformRecordSerializeData();

            return new TransformRecordSerializeData
            {
                transform = snapshot.Transform,
                localPosition = snapshot.LocalPosition,
                localRotation = snapshot.LocalRotation,
                position = snapshot.Position,
                rotation = snapshot.Rotation,
                scale = snapshot.Scale,
                localToWorldMatrix = snapshot.LocalToWorldMatrix,
                worldToLocalMatrix = snapshot.WorldToLocalMatrix
            };
        }

        private static RenderSetupSerializeData RestoreRenderSetup(ClothPhysicsSetup.RenderSetupSnapshot snapshot)
        {
            if (snapshot == null)
                return new RenderSetupSerializeData();

            return new RenderSetupSerializeData
            {
                setupType = (RenderSetupData.SetupType)snapshot.SetupType,
                vertexCount = snapshot.VertexCount,
                hasSkinnedMesh = snapshot.HasSkinnedMesh,
                hasBoneWeight = snapshot.HasBoneWeight,
                skinRootBoneIndex = snapshot.SkinRootBoneIndex,
                renderTransformIndex = snapshot.RenderTransformIndex,
                skinBoneCount = snapshot.SkinBoneCount,
                transformCount = snapshot.TransformCount,
                useTransformCount = snapshot.UseTransformCount,
                useTransformIndexArray = snapshot.UseTransformIndexArray != null ? (int[])snapshot.UseTransformIndexArray.Clone() : new int[0],
                transformArray = snapshot.TransformArray != null ? (Transform[])snapshot.TransformArray.Clone() : new Transform[0],
                transformPositions = ToFloat3Array(snapshot.TransformPositions),
                transformRotations = ToQuaternionArray(snapshot.TransformRotations),
                transformLocalPositions = ToFloat3Array(snapshot.TransformLocalPositions),
                transformLocalRotations = ToQuaternionArray(snapshot.TransformLocalRotations),
                transformScales = ToFloat3Array(snapshot.TransformScales),
                initRenderLocalToWorld = snapshot.InitRenderLocalToWorld,
                initRenderWorldtoLocal = snapshot.InitRenderWorldToLocal,
                initRenderRotation = snapshot.InitRenderRotation,
                initRenderScale = snapshot.InitRenderScale,
                originalMesh = snapshot.OriginalMesh
            };
        }

        private static float3[] ToFloat3Array(Vector3[] source)
        {
            if (source == null)
                return new float3[0];

            var result = new float3[source.Length];
            for (int i = 0; i < source.Length; i++)
                result[i] = source[i];
            return result;
        }

        private static quaternion[] ToQuaternionArray(Quaternion[] source)
        {
            if (source == null)
                return new quaternion[0];

            var result = new quaternion[source.Length];
            for (int i = 0; i < source.Length; i++)
                result[i] = source[i];
            return result;
        }

        private static List<Transform> ResolveBones(List<string> names, GameObject root)
        {
            var bones = new List<Transform>();
            foreach (var name in names)
            {
                var bone = ResolveBone(name, root);
                if (bone != null)
                    bones.Add(bone);
            }
            return bones;
        }

        private static Transform ResolveBone(string name, GameObject root)
        {
            if (string.IsNullOrEmpty(name)) return null;

            var bone = CharacterAPI.FindChildByNameRecursive(root.transform, name);
            if (bone == null)
                Debug.LogWarning($"[ClothPhysicsReverseBaker] Could not find bone '{name}' under '{root.name}'.");
            return bone;
        }
    }
}
