using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class PhysicsColliderDefinition
    {
        public int Shape;
        public string BoneName;
        public Vector3 Center;
        public float Radius = 0.3f;
        public float Height = 1f;
        public int Direction;
        public Vector3 LocalEuler;
        public Vector3 Size;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation = Quaternion.identity;
        public Vector3 LocalScale = Vector3.one;
        public bool ReverseDirection;
        public bool RadiusSeparation;
        public bool AlignedOnCenter;
        public int RigBoneIndex = -1;
        public Vector3 AdaptationPosition;
        public Vector3 AdaptationEuler;
        public Vector3 AdaptationScale = Vector3.one;
        public List<PhysicsColliderMorph> Morphs = new List<PhysicsColliderMorph>();
    }

    [Serializable]
    public sealed class PhysicsColliderMorph
    {
        public int MorphIndex;
        public Vector3 PositionDelta;
        public Vector3 EulerDelta;
        public Vector3 ScaleDelta;
    }

    [Serializable]
    public sealed class PhysicsTransformRecord
    {
        public string BoneName;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation = Quaternion.identity;
        public Vector3 LocalScale = Vector3.one;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
        public Matrix4x4 LocalToWorld = Matrix4x4.identity;
        public Matrix4x4 WorldToLocal = Matrix4x4.identity;
    }

    [Serializable]
    public sealed class PhysicsRenderSetupSnapshot
    {
        public int SetupType;
        public int VertexCount;
        public bool HasSkinnedMesh;
        public bool HasBoneWeight;
        public int SkinRootBoneIndex;
        public int RenderTransformIndex;
        public int SkinBoneCount;
        public int TransformCount;
        public int UseTransformCount;
        public int[] UseTransformIndexArray = new int[0];
        public string[] TransformBoneNames = new string[0];
        public Vector3[] TransformPositions = new Vector3[0];
        public Quaternion[] TransformRotations = new Quaternion[0];
        public Vector3[] TransformLocalPositions = new Vector3[0];
        public Quaternion[] TransformLocalRotations = new Quaternion[0];
        public Vector3[] TransformScales = new Vector3[0];
        public Matrix4x4 InitRenderLocalToWorld = Matrix4x4.identity;
        public Matrix4x4 InitRenderWorldToLocal = Matrix4x4.identity;
        public Quaternion InitRenderRotation = Quaternion.identity;
        public Vector3 InitRenderScale = Vector3.one;
        public string OriginalMeshName;
        public string OriginalMeshGuid;
    }

    [Serializable]
    public sealed class PhysicsInitSnapshot
    {
        public int InitVersion;
        public int LocalHash;
        public int GlobalHash;
        public int ClothType;

        public PhysicsTransformRecord ClothTransform;
        public PhysicsTransformRecord NormalAdjustmentTransform;
        public List<PhysicsTransformRecord> CustomSkinningBoneRecords = new List<PhysicsTransformRecord>();
        public List<PhysicsRenderSetupSnapshot> ClothSetupDataList = new List<PhysicsRenderSetupSnapshot>();

        public bool HasData()
        {
            return InitVersion != 0 && LocalHash != 0 && GlobalHash != 0;
        }
    }

    [Serializable]
    public sealed class PhysicsDefinition
    {
        public int DefinitionIndex;
        public string DefinitionId;

        public int OwningPartIndex = -1;
        public string OwningPartGuid;
        public string OwningRendererName;
        public int ClothType;

        public string ParametersJson;
        public string SourcePartGuid;
        public string SourcePrefabGuid;
#if UNITY_EDITOR
        // A player reference would retain the source prefab and all its materials and textures.
        public GameObject SourcePrefab;
#endif
        public string ClothPath;
        public string ClothName;
        public Vector3 ClothLocalPosition;
        public Quaternion ClothLocalRotation = Quaternion.identity;
        public Vector3 ClothLocalScale = Vector3.one;
        public List<int> SourcePartIndices = new List<int>();
        public List<Texture2D> PaintMaps = new List<Texture2D>();
        public List<string> RootBoneNames = new List<string>();
        public List<string> CollisionBoneNames = new List<string>();
        public List<string> CustomSkinningBoneNames = new List<string>();
        public List<string> RestBoneNames = new List<string>();
        public string NormalAlignmentBoneName;
        public string InertiaAnchorBoneName;
        public List<int> CullingPartIndices = new List<int>();
        public string DistanceCullingBoneName;
        public string SyncPartnerPath;
        public Vector3 RealignLocalPosition;
        public Quaternion RealignLocalRotation = Quaternion.identity;
        public Vector3 RealignLocalScale = Vector3.one;

        // How far a bone stretches each axis of the frame RealignLocalRotation turns from it.
        internal Vector3 RealignStretch(Matrix4x4 boneToWorld)
        {
            var frame = boneToWorld * Matrix4x4.Rotate(RealignLocalRotation);
            return new Vector3(((Vector3)frame.GetColumn(0)).magnitude, ((Vector3)frame.GetColumn(1)).magnitude, ((Vector3)frame.GetColumn(2)).magnitude);
        }

        public Vector3[] SelectionPositions = new Vector3[0];
        public byte[] SelectionAttributes = new byte[0];
        public float SelectionMaxConnectionDistance;
        public bool SelectionUserEdit;

        public PhysicsInitSnapshot InitData;
        public List<PhysicsColliderDefinition> Colliders = new List<PhysicsColliderDefinition>();

        public int MorphVariance;
        public int LockedShapePolicySlot = -1;

        public Vector3 AttachLocalOffset;
        public bool RealignToBone;
        public string RealignBoneName;

        public string OriginalMeshName;
        public string OriginalMeshGuid;
        public int OriginalMeshVertexCount;

        public ClothMorphVariance Variance => (ClothMorphVariance)MorphVariance;
        public bool NeutralSignatureIsExact => Variance == ClothMorphVariance.Invariant;
        public bool PrebuildEligibleByDefault => Variance == ClothMorphVariance.Invariant;
    }
}
