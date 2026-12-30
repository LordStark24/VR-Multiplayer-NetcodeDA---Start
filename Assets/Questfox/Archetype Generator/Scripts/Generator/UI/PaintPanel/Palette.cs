using System;
using System.Collections.Generic;
using System.Linq;

namespace QFS
{
    [Serializable]
    public class Palette
    {
        public List<InlineColorData> Colors;
        public bool IsCustomPalette;
        public float Weight = 1;

        public Palette(Palette palette)
        {
            Colors = palette.Colors.Select(item => item.Copy()).ToList();
            Weight = palette.Weight;
        }

        public Palette(InlineColorData color, float weight)
        {
            Colors = new List<InlineColorData>() { color };
            Weight = weight;
        }

        public Palette(List<InlineColorData> colors, float weight)
        {
            Colors = new List<InlineColorData>(colors);
            Weight = weight;
        }

        public Palette(List<InlineColorData> colors, float weight, bool isCustomPalette)
        {
            var newColors = new List<InlineColorData>();
            foreach (var color in colors)
                newColors.Add(color.Copy());

            Weight = weight;
            Colors = new List<InlineColorData>(newColors);
            IsCustomPalette = isCustomPalette;
        }

        public Palette() => Colors = new();

        public bool IsEqual(Palette palette)
        {
            if (palette == null)
                return false;
            
            return IsEqual(palette.Colors);
        }
        
        public bool IsEqual(ColorPaletteSO colorPaletteSo)
        {
            if (colorPaletteSo == null)
                return false;
            
            return IsEqual(colorPaletteSo.InlineColors);
        }
        
        public bool IsEqual(List<InlineColorData> colors)
        {
            if (colors.Count == 0)
                return false;
            
            for (int i = 0; i < colors.Count && i < Colors.Count; i++)
                if (colors[i].Color != Colors[i].Color)
                    return false;

            return true;
        }
    }
}
