using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class CompiledChoice
    {
        public string DefinitionId;
        public float Weight = 1f;
        public bool IsEmptyChoice;
        public List<string> IncompatibleWith = new List<string>();
        public List<string> CompatibleBodyIds = new List<string>();
    }

    [Serializable]
    public sealed class CompiledAccessoryPool
    {
        public string AccessoryType;
        public List<CompiledChoice> Choices = new List<CompiledChoice>();
    }

    [Serializable]
    public sealed class CompiledSlotPool
    {
        public int Slot;
        public int Category;
        public List<CompiledChoice> Main = new List<CompiledChoice>();
        public List<CompiledChoice> Support = new List<CompiledChoice>();
        public List<CompiledAccessoryPool> Accessories = new List<CompiledAccessoryPool>();
        public bool HasSupportPool;

        public bool TryGetAccessoryPool(string accessoryType, out CompiledAccessoryPool pool)
        {
            for (int i = 0; i < Accessories.Count; i++)
            {
                if (string.Equals(Accessories[i].AccessoryType, accessoryType, StringComparison.Ordinal))
                {
                    pool = Accessories[i];
                    return true;
                }
            }
            pool = null;
            return false;
        }
    }

    [Serializable]
    public sealed class CompiledHatAdaptation
    {
        public string HairDefinitionId;
        public string HatDefinitionId;
        public string ReplacementHairDefinitionId;
        public string DefaultReplacementHairDefinitionId;
    }

    [Serializable]
    public sealed class CompiledWornItemHairVersion
    {
        public string HairDefinitionId;
        public string WornItemDefinitionId;
        public string ReplacementHairDefinitionId;
    }

    [Serializable]
    public sealed class CompiledSkinTexturePool
    {
        public string BodyDefinitionId;
        public List<string> TextureGuids = new List<string>();
        public List<string> TextureNames = new List<string>();
    }

    [Serializable]
    public sealed class CompiledMorphConstraint
    {
        public List<string> ChannelNames = new List<string>();
        public string OwnerName;
        public string PartnerName;
        public float MaxSum = 100f;
        public List<Vector2> Curve = new List<Vector2>();
        public bool Invert;
        public bool TieMovement;
    }

    [Serializable]
    public sealed class CompiledMorphRange
    {
        public string ChannelName;
        public float Min;
        public float Max = 100f;
    }

    [Serializable]
    public sealed class CompiledBodyPools
    {
        public string BodyDefinitionId;
        public List<CompiledSlotPool> Slots = new List<CompiledSlotPool>();
        public List<CompiledAccessoryPool> Accessories = new List<CompiledAccessoryPool>();
    }

    [Serializable]
    public sealed class CompiledRecipeRules
    {
        [SerializeField] internal List<CompiledBodySampling> SamplingBodies = new List<CompiledBodySampling>();
        public List<CompiledChoice> BodyChoices = new List<CompiledChoice>();
        public List<CompiledBodyPools> BodyPools = new List<CompiledBodyPools>();
        public List<CompiledSlotPool> Slots = new List<CompiledSlotPool>();
        public List<CompiledHatAdaptation> HatAdaptations = new List<CompiledHatAdaptation>();
        public List<CompiledWornItemHairVersion> WornItemHairVersions = new List<CompiledWornItemHairVersion>();
        public List<CompiledSkinTexturePool> SkinTexturePools = new List<CompiledSkinTexturePool>();
        public List<CompiledMorphConstraint> MorphConstraints = new List<CompiledMorphConstraint>();
        public List<CompiledMorphRange> GlobalMorphRanges = new List<CompiledMorphRange>();
        public List<CompiledMorphRange> SlotMorphRanges = new List<CompiledMorphRange>();
        public List<CompiledMorphRange> AccessoryMorphRanges = new List<CompiledMorphRange>();
        public float HeightMin = 0.07f;
        public float HeightMax = 0.2f;
        public float HeadSizeMin = -0.08f;
        public float HeadSizeMax = 0.08f;
        public float ShouldersMin;
        public float ShouldersMax = 0.18f;

        public CompiledSlotPool ForSlot(int slot)
        {
            for (int i = 0; i < Slots.Count; i++)
                if (Slots[i].Slot == slot)
                    return Slots[i];
            return null;
        }

        public CompiledChoice FindBodyChoice(string definitionId)
        {
            for (int i = 0; i < BodyChoices.Count; i++)
                if (string.Equals(BodyChoices[i].DefinitionId, definitionId, StringComparison.Ordinal))
                    return BodyChoices[i];
            return null;
        }
    }
}
