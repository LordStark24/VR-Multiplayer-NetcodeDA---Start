using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal class ClothPhysicsSetup : MonoBehaviour
    {
        [TextArea(3, 12)]
        public string ParametersJson;

        public List<Renderer> SourceRenderers = new();
        public List<Texture2D> PaintMaps = new();
        public List<string> RootBoneNames = new();
        public List<string> CollisionBoneNames = new();
        public List<string> CustomSkinningBoneNames = new();
        public string NormalAlignmentBoneName;
        public string InertiaAnchorBoneName;
        public List<Renderer> CullingRenderers = new();
        public string DistanceCullingBoneName;
        public string SyncPartnerPath;

        public Vector3[] SelectionPositions;
        public byte[] SelectionAttributes;
        public float SelectionMaxConnectionDistance;
        public bool SelectionUserEdit;

        public ClothInitDataSnapshot InitData;

        public void RemapInitData(Dictionary<string, Transform> nameToRemappedBone)
        {
            if (InitData == null || nameToRemappedBone == null || nameToRemappedBone.Count == 0)
                return;

            InitData.Remap(nameToRemappedBone);
        }

        [System.Serializable]
        public class ClothInitDataSnapshot
        {
            public int InitVersion;
            public int LocalHash;
            public int GlobalHash;
            public int ClothType;
            public TransformRecordSnapshot ClothTransformRecord;
            public TransformRecordSnapshot NormalAdjustmentTransformRecord;
            public List<TransformRecordSnapshot> CustomSkinningBoneRecords = new();
            public List<RenderSetupSnapshot> ClothSetupDataList = new();

            public bool HasData()
            {
                return InitVersion != 0 && LocalHash != 0 && GlobalHash != 0;
            }

            public void Remap(Dictionary<string, Transform> nameToRemappedBone)
            {
                ClothTransformRecord?.Remap(nameToRemappedBone);
                NormalAdjustmentTransformRecord?.Remap(nameToRemappedBone);

                foreach (var record in CustomSkinningBoneRecords)
                    record?.Remap(nameToRemappedBone);

                foreach (var setup in ClothSetupDataList)
                    setup?.Remap(nameToRemappedBone);
            }
        }

        [System.Serializable]
        public class TransformRecordSnapshot
        {
            public Transform Transform;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
            public Matrix4x4 LocalToWorldMatrix;
            public Matrix4x4 WorldToLocalMatrix;

            public void Remap(Dictionary<string, Transform> nameToRemappedBone)
            {
                if (Transform != null && nameToRemappedBone.TryGetValue(Transform.name, out var remapped))
                    Transform = remapped;
            }
        }

        [System.Serializable]
        public class RenderSetupSnapshot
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
            public int[] UseTransformIndexArray;
            public Transform[] TransformArray;
            public Vector3[] TransformPositions;
            public Quaternion[] TransformRotations;
            public Vector3[] TransformLocalPositions;
            public Quaternion[] TransformLocalRotations;
            public Vector3[] TransformScales;
            public Matrix4x4 InitRenderLocalToWorld;
            public Matrix4x4 InitRenderWorldToLocal;
            public Quaternion InitRenderRotation;
            public Vector3 InitRenderScale;
            public Mesh OriginalMesh;

            public void Remap(Dictionary<string, Transform> nameToRemappedBone)
            {
                if (TransformArray == null)
                    return;

                for (int i = 0; i < TransformArray.Length; i++)
                {
                    var tr = TransformArray[i];
                    if (tr != null && nameToRemappedBone.TryGetValue(tr.name, out var remapped))
                        TransformArray[i] = remapped;
                }
            }
        }
    }
}
