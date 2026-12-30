using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class RecipeSerializer
    {
        public static string ToJson(CharacterRecipeSO recipe) => Json.Serialize(ToDto(recipe));

        public static CharacterRecipeSO FromJson(string json)
        {
            var dto = Json.Deserialize<RecipeDto>(json);
            ReadFreckleSize(dto);
            ReadFreckleChance(dto, json);
            return FromDto(dto);
        }

        /// <summary>
        /// The smallest freckle size is 0.9 since 1.4.0 (SkinDetailSettings.MinimumFreckleSize; smaller marks read as dirt
        /// on the face). A save made with a smaller size, or an archetype whose size range reaches below it, reads with
        /// that size raised to 0.9: a range of 0.6 to 0.8 reads as 0.9 to 0.9, one of 0.6 to 1.5 as 0.9 to 1.5. Without
        /// this the save would be refused as invalid. Only a size below the smallest is changed: empty settings, a size
        /// that is not a number or one above the largest stay as they are (and are refused as before).
        /// </summary>
        internal static void ReadFreckleSize(RecipeDto dto)
        {
            if (dto?.SkinColor == null) return;
            var details = dto.SkinColor.Details;
            if (details.Equals(default(SkinDetailSettings))) return;
            const float smallest = SkinDetailSettings.MinimumFreckleSize;
            bool raised = false;
            if (IsFinite(details.Size) && details.Size < smallest) { details.Size = smallest; raised = true; }
            if (details.HasUpperBounds && IsFinite(details.UpperBounds.Size) && details.UpperBounds.Size < smallest)
            {
                details.UpperBounds.Size = smallest;
                raised = true;
            }
            if (raised) dto.SkinColor.Details = details;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>
        /// An archetype saved before 1.4.0 has no Freckle chance: its JSON has no "HasFreckleChance" (since 1.4.0 every save
        /// writes it). Without the old freckle texture it gave its characters no freckles, so it reads as a chance of 0 and
        /// an update leaves its crowds as they were (the default chance gave about 1 in 4 of them freckles). One with the
        /// old texture keeps it as before (SkinDetailSettings.LegacyFreckleShare). The stock archetypes carry the key.
        /// A save of it writes the chance; changing the chance in the creator works as for any archetype.
        /// </summary>
        internal static void ReadFreckleChance(RecipeDto dto, string json)
        {
            if (dto == null || !dto.IsArchetype || dto.SkinColor == null || json == null) return;
            if (!json.Contains("\"SkinColor\"") || json.Contains("\"HasFreckleChance\"")) return;
            var details = dto.SkinColor.Details;
            if (SkinDetailSettings.LegacyFreckleShare(details, dto.SkinColor.UsedTextures) > 0f) return;
            // Normalized first: a save with no skin details at all reads as the values it already gave (Normalized of
            // the empty settings), only with the chance set.
            details = details.Normalized();
            details.HasFreckleChance = true;
            details.FreckleChance = 0f;
            dto.SkinColor.Details = details;
        }

        internal static RecipeDto ToDto(CharacterRecipeSO recipe)
        {
            var dto = new RecipeDto
            {
                Id = recipe.Id,
                // Name is deprecated — recipes are named after their JSON file, not a stored field.
                CreatedDate = recipe.CreatedDate,
                SkinSamplingSeed = recipe.SkinSamplingSeed,
                BodyDefinitionId = recipe.BodyDefinitionData != null ? recipe.BodyDefinitionData.Id : null,
                BaseArchetypeId = recipe.HasExplicitBaseArchetype ? recipe.BaseArchetype.Id : null,
                BaseArchetypeName = recipe.HasExplicitBaseArchetype ? recipe.BaseArchetype.name : null,
                IsArchetype = recipe.IsArchetype,
                GlobalBlendShapes = ToBlendShapeDtos(recipe.GlobalBlendShapesData),
                ExpressionBlendShapes = ToBlendShapeDtos(recipe.ExpressionBlendShapesData),
                ExpressionPositionX = recipe.ExpressionPosition.x,
                ExpressionPositionY = recipe.ExpressionPosition.y,
                ExpressionRadius = recipe.ExpressionRadius,
                MouthOpen = recipe.MouthOpen,
                SkinColor = ToSkinColorDto(recipe.SkinColor),
                EyeColor = EyeColorDtoMapping.ToDto(recipe.EyeColor),
                Height = ToHeightDto(recipe.HeightData),
                Overrides = ToOverrideDtos(recipe),
                HatStyle = recipe.HatStyle.ToDto(),
                GlassesStyle = recipe.GlassesStyle.ToDto()
            };

            foreach (var slot in recipe.SlotData)
                dto.Slots.Add(ToSlotDto(slot));
            foreach (var accessory in recipe.AccessoryData)
                dto.Accessories.Add(ToSlotDto(accessory));

            return dto;
        }

        private static SlotDto ToSlotDto(CharacterRecipeSlotData slot)
        {
            var dto = new SlotDto();

            if (slot is CharacterRecipeBodySlotData body)
            {
                dto.Slot = body.Slot;
                foreach (var option in body.SupportingOptions.SlotOptions)
                    dto.Supporting.Add(ToOptionDto(option));
                if (body.CategoryWideColorData != null)
                    dto.CategoryWideColor = ToColorPresetDto(body.CategoryWideColorData);
            }

            if (slot is CharacterRecipeAccessorySlotData accessory)
                dto.AccessoryType = accessory.AccessoryType;

            foreach (var option in slot.AvailableOptions.SlotOptions)
                dto.Available.Add(ToOptionDto(option));
            foreach (var blendShape in slot.BlendShapeData)
                dto.BlendShapes.Add(ToBlendShapeDto(blendShape));

            return dto;
        }

        private static OptionDto ToOptionDto(CharacterRecipeSlotData.Options.SlotOption option) => new OptionDto
        {
            DefinitionId = !string.IsNullOrEmpty(option.UnresolvedDefinitionId)
                ? option.UnresolvedDefinitionId
                : (option.Definition != null ? option.Definition.Id : null),
            ResolvedDefinitionId = option.Definition != null ? option.Definition.Id : null,
            Weight = option.Weight,
            Color = ToColorPresetDto(option.ColorPresetData)
        };

        internal static ColorPresetDto ToColorPresetDto(ColorPresetInfo info)
        {
            var dto = new ColorPresetDto();
            if (info == null || info.ColorPresets == null) return dto;

            foreach (var preset in info.ColorPresets)
            {
                var item = new ColorPresetItemDto { Weight = preset.Weight };
                foreach (var color in preset.Colors)
                    item.Colors.Add(new ColorChannelDto { Channel = color.ColorChannel, Color = ToColorDto(color.ColorPreset) });
                dto.Presets.Add(item);
            }
            return dto;
        }

        private static ColorDto ToColorDto(InlineColorData color) => ColorDtoMapping.ToDto(color);

        private static BlendShapeDto ToBlendShapeDto(BlendShapesData blendShape) => new BlendShapeDto
        {
            Name = blendShape.BlendShapeName,
            Min = blendShape.BlendShapeWeight.Min,
            Max = blendShape.BlendShapeWeight.Max
        };

        private static List<BlendShapeDto> ToBlendShapeDtos(List<BlendShapesData> blendShapes)
        {
            var list = new List<BlendShapeDto>();
            foreach (var blendShape in blendShapes)
                list.Add(ToBlendShapeDto(blendShape));
            return list;
        }

        private static SkinColorDto ToSkinColorDto(SkinColorPreset skin)
        {
            var dto = new SkinColorDto();
            if (skin == null) return dto;
            dto.Details = skin.Details;

            foreach (var color in skin.SkinColors)
                dto.Colors.Add(new SkinColorEntryDto { Type = color.Type, Weight = color.Weight, Color = ToColorDto(color.Color) });
            if (skin.UsedTextures != null)
                dto.UsedTextures = new List<int>(skin.UsedTextures);
            return dto;
        }

        private static HeightDto ToHeightDto(HeightControlData height)
        {
            var dto = new HeightDto();
            if (height == null) return dto;
            dto.Height = ToRangeDto(height.HeightValue);
            dto.HeadSize = ToRangeDto(height.HeadSizeValue);
            dto.Shoulders = ToRangeDto(height.ShouldersValue);
            return dto;
        }

        private static RangeDto ToRangeDto(RangedFloat range) => new RangeDto
        {
            Min = range != null ? range.Min : 0f,
            Max = range != null ? range.Max : 0f
        };

        private static List<OverrideDto> ToOverrideDtos(CharacterRecipeSO recipe)
        {
            var list = new List<OverrideDto>();
            foreach (BlendShapeTranslationSO.Categories category in System.Enum.GetValues(typeof(BlendShapeTranslationSO.Categories)))
            {
                bool baseOverride = recipe.GetOverride(category, false);
                bool colorOverride = recipe.GetOverride(category, true);
                if (baseOverride && colorOverride) continue;
                list.Add(new OverrideDto { Category = category, Override = baseOverride, ColorOverride = colorOverride });
            }
            return list;
        }

        internal static CharacterRecipeSO FromDto(RecipeDto dto)
        {
            if (dto == null) return null;
            if (dto.SkinColor != null && !dto.SkinColor.Details.Validate(out string error)) throw new JsonException(error);

            var body = DefinitionResolver.ResolveDefinition(dto.BodyDefinitionId, dto.Name) as BodyDefinitionSO;
            if (body == null)
            {
                Debug.LogError($"[RecipeSerializer] Cannot load character '{dto.Name}' (id '{dto.Id}') — body definition '{dto.BodyDefinitionId}' is missing. Aborting load.");
                return null;
            }

            var recipe = ScriptableObject.CreateInstance<CharacterRecipeSO>();
            recipe.name = dto.Name;
            recipe.Id = dto.Id;
            recipe.CreatedDate = dto.CreatedDate == 0 ? RecipeJsonHeader.DefaultCreatedDate : dto.CreatedDate;
            recipe.SkinSamplingSeed = dto.SkinSamplingSeed;
            recipe.IsArchetype = dto.IsArchetype;
            recipe.BodyDefinitionData = body;
            if (!string.IsNullOrEmpty(dto.BaseArchetypeId))
            {
                recipe.BaseArchetype = DefinitionResolver.ResolveRecipe(dto.BaseArchetypeId, dto.BaseArchetypeName, dto.Name);
            }

            recipe.GlobalBlendShapesData = FromBlendShapeDtos(dto.GlobalBlendShapes);
            recipe.ExpressionPosition = new Vector2(dto.ExpressionPositionX, dto.ExpressionPositionY);
            // NPC recipes only ever persist a fixed dot (radius 0) — clamp here so save files written
            // before this behavior existed don't re-randomize their expression on next load.
            recipe.ExpressionRadius = recipe.IsArchetype ? dto.ExpressionRadius : 0f;
            recipe.MouthOpen = dto.MouthOpen;

            // Populate expression blend shape names from body definition (weights computed at runtime)
            recipe.ExpressionBlendShapesData = new List<BlendShapesData>();
            foreach (var e in body.ExpressionBlendShapes)
            {
                var value = dto.GlobalBlendShapes.Find(shape => shape.Name == e.BlendShapeName)
                    ?? dto.ExpressionBlendShapes.Find(shape => shape.Name == e.BlendShapeName);
                recipe.ExpressionBlendShapesData.Add(new BlendShapesData { BlendShapeName = e.BlendShapeName, BlendShapeWeight = new RangedFloat(value?.Min ?? 0f, value?.Max ?? 0f) });
            }

            recipe.SlotData = new List<CharacterRecipeBodySlotData>();
            if (dto.Slots != null)
                foreach (var slotDto in dto.Slots)
                {
                    if (slotDto == null) continue;
                    recipe.SlotData.Add(FromBodySlotDto(slotDto, body));
                }

            recipe.AccessoryData = new List<CharacterRecipeAccessorySlotData>();
            if (dto.Accessories != null)
                foreach (var accessoryDto in dto.Accessories)
                {
                    if (accessoryDto == null) continue;
                    recipe.AccessoryData.Add(FromAccessorySlotDto(accessoryDto));
                }

            recipe.SkinColor = FromSkinColorDto(dto.SkinColor, body);
            recipe.EyeColor = EyeColorDtoMapping.FromDto(dto.EyeColor);
            recipe.HeightData = FromHeightDto(dto.Height);
            recipe.HatStyle = HatStyleSettings.FromDto(dto.HatStyle);
            recipe.GlassesStyle = GlassesStyleSettings.FromDto(dto.GlassesStyle);

            if (dto.Overrides != null)
                foreach (var entry in dto.Overrides)
                {
                    if (entry == null) continue;
                    recipe.SetOverride(entry.Category, entry.Override, entry.ColorOverride);
                }

            return recipe;
        }

        private static CharacterRecipeBodySlotData FromBodySlotDto(SlotDto dto, BodyDefinitionSO body)
        {
            var slot = new CharacterRecipeBodySlotData { Slot = dto.Slot };
            PopulateOptions(slot, slot.AvailableOptions, dto.Available, dto.Slot, AccessoryTypeEnum.None, false, body);
            PopulateOptions(slot, slot.SupportingOptions, dto.Supporting, dto.Slot, AccessoryTypeEnum.None, true, body);
            slot.BlendShapeData = FromBlendShapeDtos(dto.BlendShapes);
            if (dto.CategoryWideColor != null)
                slot.CategoryWideColorData = FromColorPresetDto(dto.CategoryWideColor);
            return slot;
        }

        private static CharacterRecipeAccessorySlotData FromAccessorySlotDto(SlotDto dto)
        {
            var seed = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(DefinitionModelType.Accessory, dto.AccessoryType);
            var slot = new CharacterRecipeAccessorySlotData(dto.AccessoryType, seed);
            slot.AvailableOptions.SlotOptions.Clear();
            PopulateOptions(slot, slot.AvailableOptions, dto.Available, Slots.None, dto.AccessoryType, false, null);
            slot.BlendShapeData = FromBlendShapeDtos(dto.BlendShapes);
            return slot;
        }

        private static void PopulateOptions(CharacterRecipeSlotData parent, CharacterRecipeSlotData.Options options,
            List<OptionDto> dtos, Slots slot, AccessoryTypeEnum accessoryType, bool supporting, BodyDefinitionSO body)
        {
            options.SlotOptions.Clear();
            if (dtos == null) return;
            foreach (var dto in dtos)
            {
                if (dto == null) continue;
                var definition = ResolveOrEmpty(dto.DefinitionId, slot, accessoryType, supporting, body, out var resolved);
                var option = new CharacterRecipeSlotData.Options.SlotOption(parent, definition, FromColorPresetDto(dto.Color))
                {
                    Weight = dto.Weight,
                    UnresolvedDefinitionId = resolved ? null : dto.DefinitionId
                };
                options.SlotOptions.Add(option);
            }
        }

        internal static DefinitionBaseSO ResolveOrEmpty(string id, Slots slot, AccessoryTypeEnum accessoryType, bool supporting, BodyDefinitionSO body, out bool resolved)
        {
            if (DefinitionResolver.TryResolveDefinition(id, out var definition))
            {
                resolved = true;
                return definition;
            }

            resolved = false;
            bool usesBangs = body != null && body.UsesBangs;
            bool isBang = supporting && usesBangs;
            bool isBeard = supporting && !usesBangs;
            return DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(slot, accessoryType, isBang, isBeard);
        }

        internal static ColorPresetInfo FromColorPresetDto(ColorPresetDto dto)
        {
            var info = new ColorPresetInfo();
            info.ColorPresets.Clear();
            if (dto == null || dto.Presets == null || dto.Presets.Count == 0) return info;

            foreach (var item in dto.Presets)
            {
                if (item == null) continue;
                var colors = new List<ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem>();
                if (item.Colors != null)
                    foreach (var color in item.Colors)
                    {
                        if (color == null) continue;
                        colors.Add(new ColorPresetInfo.ColorPresetInfoItem.ColorInfoItem
                        {
                            ColorChannel = color.Channel,
                            ColorPreset = FromColorDto(color.Color)
                        });
                    }
                info.ColorPresets.Add(new ColorPresetInfo.ColorPresetInfoItem(colors, item.Weight));
            }
            return info;
        }

        private static InlineColorData FromColorDto(ColorDto dto) => ColorDtoMapping.FromDto(dto);

        private static List<BlendShapesData> FromBlendShapeDtos(List<BlendShapeDto> dtos)
        {
            var list = new List<BlendShapesData>();
            if (dtos == null) return list;
            foreach (var dto in dtos)
            {
                if (dto == null) continue;
                list.Add(new BlendShapesData { BlendShapeName = dto.Name, BlendShapeWeight = new RangedFloat(dto.Min, dto.Max) });
            }
            return list;
        }

        private static SkinColorPreset FromSkinColorDto(SkinColorDto dto, BodyDefinitionSO body)
        {
            var skin = new SkinColorPreset();
            if (dto == null) return skin;
            skin.Details = dto.Details;

            if (dto.Colors != null)
                foreach (var entry in dto.Colors)
                {
                    if (entry == null) continue;
                    var color = FromColorDto(entry.Color);
                    if (entry.Type == ColorCategory.Skin)
                        color = SnapToNearestLibraryColor(entry.Type, color, body);
                    skin.AddSkinColor(entry.Type, color, entry.Weight);
                }
            skin.SetUsedTextures(dto.UsedTextures != null ? new List<int>(dto.UsedTextures) : new List<int>());
            return skin;
        }

        // Skin colors must always match a color already present in the palette library AND be
        // sourced from a palette actually compatible with the recipe's body (so its Textures —
        // e.g. base/freckles overlays — belong to the right body). Recipes saved before a color
        // was removed from the library, converted from legacy data that never matched it exactly,
        // or carrying a color from a different body's palette snap to the closest compatible
        // library color instead.
        private static InlineColorData SnapToNearestLibraryColor(ColorCategory category, InlineColorData color, BodyDefinitionSO body)
        {
            return DefinitionsManager.Instance.SnapColorToBodyCompatiblePalette(category, color, body);
        }

        private static HeightControlData FromHeightDto(HeightDto dto)
        {
            var height = new HeightControlData();
            if (dto == null) return height;
            if (dto.Height != null) height.HeightValue = new RangedFloat(dto.Height.Min, dto.Height.Max);
            if (dto.HeadSize != null) height.HeadSizeValue = new RangedFloat(dto.HeadSize.Min, dto.HeadSize.Max);
            if (dto.Shoulders != null) height.ShouldersValue = new RangedFloat(dto.Shoulders.Min, dto.Shoulders.Max);
            return height;
        }
    }
}
