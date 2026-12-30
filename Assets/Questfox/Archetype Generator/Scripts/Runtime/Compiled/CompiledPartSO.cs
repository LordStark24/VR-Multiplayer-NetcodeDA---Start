using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class PartMorphChannel
    {
        [NonSerialized] public int MorphIndex;
        public int MeshChannelIndex;
        public string Name;
        public int ChannelClass;
        public float[] FrameWeights = new float[0];
        public List<SparseMorphFrame> Frames = new List<SparseMorphFrame>();
        public bool HasNonEmptyFrame;
        public int FirstNonEmptyFrame = -1;
        [SerializeField] internal string BodyDefinitionId;
        [NonSerialized] internal int BodyOrdinal = -1;

        public bool IsLive => ChannelClass == (int)MorphChannelClass.LiveExpression;
        internal bool IsCapture => ChannelClass == (int)MorphChannelClass.FaceCapture;
    }

    internal static class MorphSemantics
    {
        public const string LivePrefix = "EX_";
        public const string BodyPrefix = "BC_";
        public const string FacePrefix = "FC_";
        public const string AdaptPrefix = "Adpt_";
        public const string CorrectivePrefix = "Corretive_";

        public static MorphChannelClass Classify(string channelName)
        {
            if (FaceCaptureShapes.IsCaptureChannelName(channelName))
                return MorphChannelClass.FaceCapture;
            if (channelName != null && channelName.StartsWith(LivePrefix, StringComparison.Ordinal))
                return MorphChannelClass.LiveExpression;
            // Character Look: the eyelid blink and its correctives stay live, so a character can
            // blink at runtime with the rig's own shape instead of having it baked in.
            if (channelName == "FM_EyeBlink" || (channelName != null && channelName.StartsWith("Fix_EyeBlink", StringComparison.Ordinal)))
                return MorphChannelClass.LiveExpression;
            // The female head's blink and wink (2026-11-25): Lid_Blink_R/_L, their halfway shapes, the wink's face and
            // the blink's correctives, one per eye customization ("Lid_Blink_R+FC_...").
            if (channelName != null && channelName.StartsWith("Lid_", StringComparison.Ordinal))
                return MorphChannelClass.LiveExpression;
            return MorphChannelClass.Stable;
        }

        public static bool IsLive(string channelName)
        {
            return Classify(channelName) == MorphChannelClass.LiveExpression;
        }

        public static bool IsLockedBodyShape(string channelName)
        {
            return channelName == "BC_Fatness"
                || channelName == "BC_Waist_Wide"
                || channelName == "BC_Hips_Wide"
                || channelName == "BC_Butt_Big";
        }

        public static void LockedBodyShapes(List<string> names)
        {
            names.Add("BC_Fatness");
            names.Add("BC_Waist_Wide");
            names.Add("BC_Hips_Wide");
            names.Add("BC_Butt_Big");
        }
    }

    [Serializable]
    public sealed class PartMaterialOccurrence
    {
        public int DescriptorIndex;
        public int SubmeshIndex;
        public string SourceMaterialName;
        public string SourceMaterialGuid;
    }

    [PreferBinarySerialization]
    internal sealed class CompiledPartSO : ScriptableObject
    {
        public string DefinitionId;
        public string PartGuid;
        public bool IsBodyPart;
        public List<int> BodyCutAnchorIndices = new List<int>();
        [NonSerialized] public int PartIndex;
        public int Category;
        public int Slot;
        public int Role;

        public string SourceRendererName;
        public string SourceRendererPath;
        public bool IsEyePart;
        public string AnchorPath;

        public List<CompiledPartGeometry> Variants = new List<CompiledPartGeometry>();
        public int[] LevelVariants = Array.Empty<int>();
        public CompiledPartGeometry GeometryAt(int level) => Variants[LevelVariants[level]];
        public bool ShellOnly;
        public List<CompiledPartBoneMap> BodyBoneMaps = new List<CompiledPartBoneMap>();
        public Matrix4x4 SourceToRig;
        public int[] SourceBoneToRigBone = new int[0];
        public string[] SourceBoneNames = new string[0];
        public string SourceRootBoneName;

        [NonSerialized] public List<PartMaterialOccurrence> Materials = new List<PartMaterialOccurrence>();

        public bool ExpressionBearing;
        public bool ProtectedByAnimation;
        public string RendererAnimationPath;
        public string SourceAnimatorPath;
        public bool AnimatorUsesForeignShell;
        public bool CarriesForeignComponents;
        public GameObject ForeignShellPrefab;
        public string ForeignShellAnchorPath;

        public int HighestUsedUvSet;
        public int RecordUvSet = -1;
        public int BodySkinUvCode;
        public bool UniformRecordOnly;

        public int ShadowCastingMode = 1;
        public int SkinQuality;
        public bool CastShadows = true;
        public bool ReceiveShadows = true;
        public int LightProbeUsage;
        public int ReflectionProbeUsage;
        public bool UpdateWhenOffscreen;
        public bool UseSourceBounds;

        [NonSerialized] public int PhysicsDefinitionIndex = -1;

        public PartId PartId => new PartId(PartIndex);

        public bool HasLiveChannels
        {
            get
            {
                foreach (var variant in Variants)
                    foreach (var channel in variant.Channels)
                        if (channel.IsLive && channel.HasNonEmptyFrame) return true;
                return false;
            }
        }
    }

    [Serializable]
    public sealed class CompiledSubmesh
    {
        public int[] UniqueVertices = Array.Empty<int>();
        public int InfluenceCount;
    }

    [Serializable]
    public sealed class CompiledPartBoneMap
    {
        public int BodyIndex;
        public int[] BoneIndices = Array.Empty<int>();
    }
}
