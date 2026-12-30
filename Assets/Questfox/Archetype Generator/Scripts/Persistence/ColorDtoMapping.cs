using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class ColorDtoMapping
    {
        public static ColorDto ToDto(InlineColorData color)
        {
            if (color == null) return new ColorDto();
            var value = color.Color;
            var dto = new ColorDto
            {
                R = value.r,
                G = value.g,
                B = value.b,
                A = value.a,
                Smoothness = color.Smoothness,
                Metalic = color.Metalic
            };
            if (color.TextureIds != null)
                foreach (var id in color.TextureIds)
                    dto.TextureIds.Add(id ?? string.Empty);
            return dto;
        }

        public static InlineColorData FromDto(ColorDto dto)
        {
            if (dto == null)
            {
                var white = new InlineColorData();
                white.Color = Color.white;
                return white;
            }

            var ic = new InlineColorData
            {
                Color = new Color(dto.R, dto.G, dto.B, dto.A),
                Smoothness = dto.Smoothness,
                Metalic = dto.Metalic
            };
            if (dto.TextureIds != null && dto.TextureIds.Count > 0)
            {
                ic.TextureIds = new List<string>(dto.TextureIds);
                foreach (var id in dto.TextureIds)
                {
                    if (string.IsNullOrEmpty(id))
                    {
                        ic.Textures.Add(null);
                        continue;
                    }

                    var texture = TextureRegistry.Resolve(id);
                    if (texture == null)
                        Debug.LogWarning($"[ColorDtoMapping] Texture '{id}' not found in the texture registry.");
                    ic.Textures.Add(texture);
                }
            }
            return ic;
        }
    }
}
