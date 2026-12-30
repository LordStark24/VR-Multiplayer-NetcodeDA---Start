using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [System.Serializable]
    public class SkinColorPreset
    {
        public List<SkinColor> SkinColors = new();
        public List<int> UsedTextures;
        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Skin details that go with this skin color.
        /// </summary>
        public SkinDetailSettings Details;

        [System.Serializable]
        public class SkinColor
        {
            public ColorCategory Type;
            public float Weight = 1;
            public InlineColorData Color;
        }

        public Palette GetFirstSkinColorOfTypeAsPalette(ColorCategory type)
        {
            var skinColor = GetFirstSkinColorOfType(type);
            return skinColor == null ? null : new Palette(skinColor.Color, skinColor.Weight);
        }
        public SkinColor GetFirstSkinColorOfType(ColorCategory type)
        {
            foreach (var skinColor in SkinColors)
            {
                if (skinColor.Type == type)
                    return skinColor;
            }

            return null;
        }
        
        public List<SkinColor> GetSkinColorsOfType(ColorCategory type)
        {
            var list = new List<SkinColor>();
            foreach (var skinColor in SkinColors)
            {
                if (skinColor.Type == type)
                    list.Add(skinColor);
            }

            return list;
        }
        
        public List<Palette> GetSkinColorsOfTypeAsPalettes(ColorCategory type)
        {
            var list = new List<Palette>();
            foreach (var skinColor in SkinColors)
            {
                if (skinColor.Type == type)
                    list.Add(new Palette(skinColor.Color, skinColor.Weight));
            }

            return list;
        }

        public void SetUsedTextures(List<int> usedTextures) => UsedTextures = usedTextures;
        public void SetSkinColorsOfType(ColorCategory type, Palette palette) => SetSkinColorsOfType(type, new List<Palette>() { palette });
        public void SetSkinColorsOfType(ColorCategory type, List<Palette> palettes)
        {
            // Skin color palettes should only have 1 color, so turn that palette into a list of Color
            var colorList = new List<InlineColorData>();
            var weightList = new List<float>();
            foreach (var palette in palettes)
            {
                if (palette.Colors.Count == 0) continue;
                colorList.Add(palette.Colors[0]);
                weightList.Add(palette.Weight);
            }
            
            SetSkinColorsOfType(type, colorList, weightList);
        }
        public void SetSkinColorsOfType(ColorCategory type, List<InlineColorData> colors, List<float> weights)
        {
            var oldSkinColorsOfType = GetSkinColorsOfType(type);
            foreach(var oldSkinColor in oldSkinColorsOfType)
                SkinColors.Remove(oldSkinColor);

            for (int i = 0; i < colors.Count && i < weights.Count; i++)
                AddSkinColor(type, colors[i], weights[i]);
        }
        
        public void AddSkinColor(ColorCategory type, InlineColorData color, float weight)
        {
            SkinColors.Add(new SkinColor() { Type = type, Color = color, Weight = weight });
        }
    }
}
