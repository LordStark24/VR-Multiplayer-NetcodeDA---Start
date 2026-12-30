using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public class ColorPaletteSO
    {
        public int Id = -1;
        public string PaletteName;
        public PaletteArchetype Archetype;

        public List<InlineColorData> InlineColors = new();

        public List<ColorCategory> ApplicableCategories = new() { ColorCategory.Clothing };
        public List<DefinitionBaseSO> ApplicableDefinitions = new();
        public List<BodyDefinitionSO> ExcludeFromBody = new();

        public bool IsActive = true;
        public bool UseWeights = true;
        public bool UseUsageLimits = false;
        public bool IsCustomPalette = false;

        // Set on colors added only because a loaded recipe uses them (see DefinitionsManager.
        // RegisterMissingRecipeColors): they show in the paint panel like any swatch, but stay out of
        // the library file until a recipe that uses them is saved.
        [NonSerialized] internal bool IsSessionOnly;

        public void UpdateColors(Palette palette)
        {
            InlineColors = new List<InlineColorData>(palette.Colors);
            IsCustomPalette = palette.IsCustomPalette;
            RuntimeColorPaletteStore.UpdatePalette(this);
        }
        
        public Palette GetAsPalette()
        {
            var palette = new Palette();
            if (InlineColors != null && InlineColors.Count > 0)
                palette.Colors = InlineColors;
            else
            {
                palette.Colors = new();
                palette.Colors.Add(new InlineColorData() { Color = Color.white });
                palette.Colors.Add(new InlineColorData() { Color = Color.white });
                palette.Colors.Add(new InlineColorData() { Color = Color.white });
                palette.Colors.Add(new InlineColorData() { Color = Color.white });
            }
            return palette;
        }
    }

    public enum PaletteArchetype
    {
        General,
        Business,
        Urban,
        Rock,
        Pastel,
        Monochrome,
        Earth,
        Sport
    }
}
