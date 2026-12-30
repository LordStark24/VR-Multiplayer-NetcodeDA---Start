using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public enum HairAdaptionMode
    {
        ReplaceMesh = 0,
        None,
        // DisableSubObjects
    }

    [Serializable]
    public struct HairHatAdaption
    {
        public AccessoryDefinitionSO Hat;
        public HairAdaptionMode Mode;
        public HairDefinitionSO ReplaceWith;
        // public string[] DisableChildRenderers;
    }

    // While the given item is worn (e.g. a top whose hood the long hair would go through), the hair wears another
    // version of itself (a ready-made mesh), the same way a hat swaps in the hat version.
    [Serializable]
    public struct HairWornItemVersion
    {
        public DefinitionBaseSO WornItem;
        public HairDefinitionSO ReplaceWith;
    }

    [CreateAssetMenu(menuName = "QFS/Characters Pack/Builder Definitions/Hair Definition")]
    public class HairDefinitionSO : DefinitionBaseSO
    {
        public HairAdaptionMode DefaultAdaptionMode = HairAdaptionMode.ReplaceMesh;
        public HairDefinitionSO HatAdaptionDefinition;
        public List<HairHatAdaption> PerHatAdaptions = new();
        public List<HairWornItemVersion> WornItemVersions = new();

        public bool IsHairBang;
        public List<HairDefinitionSO> CompatibleBangs = new();
    }
}
