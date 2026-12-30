using System;
using UnityEngine;

namespace QFS
{
    // Drop this on any field to get a clickable picker over every DefinitionBaseSO in the
    // project (hair, top, bottom, accessories, etc.), grouped/collapsible by concrete type
    // and, for accessories, by AccessoryType — see ArchetypeGeneratorAppearanceOptionDrawer.
    // In code it just behaves like a DefinitionBaseSO. Also carries one color per paint channel
    // the picked definition uses (DefinitionBaseSO.ColorCount), edited as plain color swatches.
    [Serializable]
    public class ArchetypeGeneratorAppearanceOption
    {
        [SerializeField] private DefinitionBaseSO _definition;
        [SerializeField] private Color[] _colors = Array.Empty<Color>();

        internal DefinitionBaseSO Definition => _definition;
        internal Color[] Colors => _colors;

        public static implicit operator DefinitionBaseSO(ArchetypeGeneratorAppearanceOption option) => option?._definition;
    }
}
