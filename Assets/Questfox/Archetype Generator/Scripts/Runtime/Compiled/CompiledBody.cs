using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class CompiledBonePath
    {
        public List<int> Indices = new List<int>();
        public int Count => Indices.Count;
        public int this[int index] => Indices[index];
    }

    [Serializable]
    public sealed class BodyCutSet
    {
        public int Slot;
        public List<int> AnchorIndices = new List<int>();
    }

    internal sealed class CompiledBody : ScriptableObject
    {
        public string DefinitionId;
        public int BodyOrdinal;

        public GameObject RigShellPrefab;
        public GameObject EyeTemplatePrefab;
        public Avatar SourceAvatar;
        public RuntimeAnimatorController BodyController;

        public List<string> BoneNames = new List<string>();
        public List<CompiledBonePath> BoneChildPaths = new List<CompiledBonePath>();

        public int HipsIndex = -1;
        public int HeadIndex = -1;
        public int NeckIndex = -1;
        public int LeftFootIndex = -1;
        public int RightFootIndex = -1;
        public int HeightAdjustBoneIndex = -1;
        public int HeadSizeBoneIndex = -1;
        public int ShouldersBoneIndex = -1;
        public int LeftShoulderIndex = -1;
        public int RightShoulderIndex = -1;

        public List<string> AnchorPaths = new List<string>();
        public List<BodyCutSet> BodyCuts = new List<BodyCutSet>();

        public List<int> EyeBoneIndices = new List<int>();
        public bool UsesBangs;

        public int FindBone(string name)
        {
            for (int i = 0; i < BoneNames.Count; i++)
                if (string.Equals(BoneNames[i], name, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        public bool TryGetAnchorPath(int anchorIndex, out string path)
        {
            if (anchorIndex < 0 || anchorIndex >= AnchorPaths.Count)
            {
                path = null;
                return false;
            }
            path = AnchorPaths[anchorIndex];
            return true;
        }
    }
}
