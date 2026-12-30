using UnityEngine;

namespace QFS
{
    [PreferBinarySerialization]
    internal sealed class HatFinishStencilSO : ScriptableObject
    {
        public const string ResourcePath = "QFSHatStyle/HatFinishStencil";

        public int Width, Height;
        public int[] Constants;
        public int[] EdgeOffsets, EdgeFeet, ReachOffsets, ReachFeet;
        public int[] EdgeFixOffsets, EdgeFixes, ReachFixOffsets, ReachFixes;
    }
}
