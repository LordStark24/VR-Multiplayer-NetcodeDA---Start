using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public class ColorPresetInfo
    {
        public enum PaintChannelEnum
        {
            Base,
            R,
            G,
            B,
            A
        }

        public List<ColorPresetInfoItem.ColorInfoItem> Colors => ColorPreset?.Colors;
        public ColorPresetInfoItem ColorPreset => ColorPresets?.Count > 0 ? ColorPresets[0] : null;
        public List<ColorPresetInfoItem> ColorPresets = new();

        public ColorPresetInfo(Palette colorPresetList = null, SlotTint tint = null)
        {
            if (colorPresetList != null)
                AddColorPreset(colorPresetList, tint);
        }

        // A dense palette (one entry per *used* channel, in Base/R/G/B order) has to be mapped back
        // onto the right paint channels. When R (say) is unused but G and B are, the palette's 2nd
        // and 3rd entries belong on G and B — not slid forward onto R and G. This returns the channel
        // each palette index maps to. With no tint (nothing to skip) it's the plain Base, R, G, B.
        public static List<PaintChannelEnum> ChannelsForTint(SlotTint tint)
        {
            var channels = new List<PaintChannelEnum>();
            if (tint == null || !string.IsNullOrEmpty(tint.BaseUIName)) channels.Add(PaintChannelEnum.Base);
            if (tint == null || tint.RUsed) channels.Add(PaintChannelEnum.R);
            if (tint == null || tint.GUsed) channels.Add(PaintChannelEnum.G);
            if (tint == null || tint.BUsed) channels.Add(PaintChannelEnum.B);
            return channels;
        }

        [Serializable]
        public class ColorPresetInfoItem
        {
            public List<ColorInfoItem> Colors = new();
            public float Weight = 1;

            public ColorPresetInfoItem(List<ColorInfoItem> colors, float weight)
            {
                Colors = colors ?? new();
                Weight = weight;
            }
            
            [Serializable]
            public class ColorInfoItem
            {
                public PaintChannelEnum ColorChannel;
                public InlineColorData ColorPreset;
            }
            
            public void SetColor(PaintChannelEnum channel, InlineColorData newColor)
            {
                foreach (var color in Colors)
                {
                    if (color.ColorChannel == channel)
                    {
                        color.ColorPreset = newColor;
                        return;
                    }
                }
            
                Colors.Add(new ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem()
                {
                    ColorChannel = channel,
                    ColorPreset = newColor
                });
            }

            public Color GetColor(PaintChannelEnum channel)
            {
                foreach (var color in Colors)
                    if (color.ColorChannel == channel)
                        return color.ColorPreset.Color;

                return Color.white;
            }

            public ColorPresetInfoItem CloneValue()
            {
                var clone = new ColorPresetInfoItem(new(), Weight);
                foreach (var color in Colors)
                {
                    clone.Colors.Add(new ColorInfoItem
                    {
                        ColorChannel = color.ColorChannel,
                        ColorPreset = color.ColorPreset?.Copy()
                    });
                }
                return clone;
            }

            public static bool ColorPresetValueEquals(ColorPresetInfoItem a, ColorPresetInfoItem b)
            {
                if (ReferenceEquals(a, b)) return true;
                if (a == null || b == null) return false;
                if (a.Colors == null || b.Colors == null)
                    return a.Colors == null && b.Colors == null;
                if (a.Colors.Count != b.Colors.Count) return false;

                for (int i = 0; i < a.Colors.Count; i++)
                {
                    if (!ItemEquals(a.Colors[i], b.Colors[i]))
                        return false;
                }
                return true;

                static bool ItemEquals(ColorInfoItem x, ColorInfoItem y)
                {
                    if (x.ColorChannel != y.ColorChannel) return false;
                    if (x.ColorPreset == null || y.ColorPreset == null)
                        return x.ColorPreset == null && y.ColorPreset == null;
                    var px = x.ColorPreset;
                    var py = y.ColorPreset;
                    return px.Color == py.Color
                        && px.Smoothness == py.Smoothness
                        && px.Metalic == py.Metalic
                        && TexturesEqual(px.Textures, py.Textures);
                }

                static bool TexturesEqual(List<Texture> x, List<Texture> y)
                {
                    if (x == null) return y == null;
                    if (y == null) return false;
                    return x.SequenceEqual(y);
                }
            }
        }

        public void SetColorPresets(List<Palette> colorPresetList, SlotTint tint = null)
        {
            ColorPresets ??= new();
            ColorPresets.Clear();
            foreach (var colorPreset in colorPresetList)
            {
                if (colorPreset.Colors.Count == 0) continue;

                AddColorPreset(colorPreset, tint);
            }

        }
        public void AddColorPreset(Palette colorPreset, SlotTint tint = null)
        {
            ColorPresets ??= new();

            var colors = new ColorPresetInfoItem(new(), colorPreset.Weight);

            var channels = ChannelsForTint(tint);
            for (int i = 0; i < colorPreset.Colors.Count && i < channels.Count; i++)
                colors.SetColor(channels[i], colorPreset.Colors[i]);

            ColorPresets.Add(colors);
        }

        public void AddColorPreset(List<ColorPresetInfoItem.ColorInfoItem> colors, float weight)
        {
            ColorPresets ??= new();

            bool hasEqual = false;
            foreach (var preset in ColorPresets)
            {
                if (preset.Colors?.Count != colors?.Count) continue;
                bool equal = true;
                
                for (int i = 0; i < preset.Colors.Count; i++)
                    if (colors[i].ColorPreset.Color != preset.Colors[i].ColorPreset.Color)
                    {
                        equal = false;
                        break;
                    }

                if (equal)
                {
                    hasEqual = true;
                    break;
                }
            }

            if (hasEqual == false)
                ColorPresets.Add(new ColorPresetInfoItem(colors, weight));
        }
        
        public List<Palette> GetColorPresetsList()
        {
            var presetList = new List<Palette>();
            if (ColorPresets == null) return presetList;

            foreach (var colors in ColorPresets)
            {
                var preset = new List<InlineColorData>();
                foreach(var color in colors.Colors)
                    preset.Add(color.ColorPreset);

                var palette = new Palette(preset, colors.Weight);
                presetList.Add(palette);
            }
            
            return presetList;
        }

        public List<ColorPresetInfoItem.ColorInfoItem> GetColors(PaintChannelEnum channel)
        {
            if (Colors == null) return null;

            var colors = new List<ColorPresetInfoItem.ColorInfoItem>();
            
            foreach (var colorPreset in ColorPresets)
            {
                foreach(var color in colorPreset.Colors)
                    if (color.ColorChannel == channel)
                        colors.Add(color);
            }
            return colors;
        }
    }
}
