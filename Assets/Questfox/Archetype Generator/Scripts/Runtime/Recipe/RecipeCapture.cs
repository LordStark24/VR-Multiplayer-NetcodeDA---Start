using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal static class RecipeCapture
    {
        public static RecipeSnapshot Capture(RecipeDto dto, CharacterCatalogSO catalog)
        {
            var result = new RecipeSnapshot { BodyDefinitionId = dto.BodyDefinitionId, Height = dto.Height.Height.Min,
                HeadSize = dto.Height.HeadSize.Min, Shoulders = dto.Height.Shoulders.Min,
                ExpressionPoint = new Vector2(dto.ExpressionPositionX, dto.ExpressionPositionY), MouthOpen = dto.MouthOpen, HasSkinColor = dto.SkinColor != null,
                SkinDetails = dto.SkinColor != null ? dto.SkinColor.Details : default, SkinSamplingSeed = dto.SkinSamplingSeed,
                HatStyle = dto.HatStyle != null ? dto.HatStyle.Values : default,
                GlassesDown = dto.GlassesStyle != null ? dto.GlassesStyle.Down : 0f };
            result.Morphs.AddRange(dto.GlobalBlendShapes.Select(shape => new SnapshotMorph { Name = shape.Name, Value = shape.Min }));
            foreach (var slot in dto.Slots)
            {
                result.Selections.Add(new SnapshotSelection { Slot = (int)slot.Slot, Category = (int)CategoryOfSlot(slot.Slot), Role = (int)PartRole.Main, OptionIds = slot.Available.Select(EffectiveDefinitionId).ToList() });
                if (slot.Supporting.Count > 0) result.Selections.Add(new SnapshotSelection { Slot = (int)slot.Slot, Category = (int)CategoryOfSlot(slot.Slot), Role = (int)PartRole.Support, OptionIds = slot.Supporting.Select(EffectiveDefinitionId).ToList() });
                result.Morphs.AddRange(slot.BlendShapes.Select(shape => new SnapshotMorph { Name = shape.Name, Value = shape.Min }));
                Colors(slot.Available, slot.Slot); Colors(slot.Supporting, slot.Slot);
                Presets(slot.CategoryWideColor, null, slot.Slot);
            }
            foreach (var accessory in dto.Accessories)
            {
                result.Selections.Add(new SnapshotSelection { Slot = (int)Slots.None, Category = (int)PartCategory.Accessory, Role = (int)PartRole.AccessoryItem, AccessoryType = accessory.AccessoryType.ToString(), OptionIds = accessory.Available.Select(EffectiveDefinitionId).ToList() });
                result.Morphs.AddRange(accessory.BlendShapes.Select(shape => new SnapshotMorph { Name = shape.Name, Value = shape.Min }));
                Colors(accessory.Available, Slots.None);
            }
            foreach (var category in new[] { ColorCategory.Skin, ColorCategory.Eyebrow, ColorCategory.Pupils, ColorCategory.Lips })
            {
                var color = dto.SkinColor?.Colors.Find(entry => entry.Type == category);
                if (color == null) continue;
                result.SkinChannels.Add(new SnapshotSkinChannel { Category = category.ToString(), Color = Rgba(color.Color), Metallic = color.Color.Metalic, Smoothness = color.Color.Smoothness,
                    HasPalette = true, PaletteWeight = color.Weight, UsedTextureIndex = category == ColorCategory.Skin ? dto.SkinColor.UsedTextures.FirstOrDefault() : 0,
                    TextureIds = new List<string>(color.Color.TextureIds) });
            }
            result.Morphs.InsertRange(dto.GlobalBlendShapes.Count + dto.Slots.Sum(slot => slot.BlendShapes.Count), dto.ExpressionBlendShapes.Select(shape => new SnapshotMorph { Name = shape.Name, Value = shape.Min }));
            var eye = dto.EyeColor;
            result.Eyes = new SnapshotEyeState { IrisRadius = eye.IrisRadius.Min, IrisSoftness = eye.IrisSoftness.Min, IrisDepth = eye.IrisDepth.Min,
                IrisDetail = eye.IrisDetail.Min, IrisDetailDensity = eye.IrisDetailDensity.Min, PupilRadius = eye.PupilRadius.Min, PupilSoftness = eye.PupilSoftness.Min,
                SpecRadius = eye.SpecRadius.Min, SpecSoftness = eye.SpecSoftness.Min, ShadowRadius = eye.ShadowRadius.Min, ShadowOffset = eye.ShadowOffset.Min,
                ShadowSoftness = eye.ShadowSoftness.Min, ShadowLightness = eye.ShadowLightness.Min };
            var pupils = dto.SkinColor?.Colors.Find(color => color.Type == ColorCategory.Pupils);
            var iris = dto.SkinColor?.Colors.Find(color => color.Type == ColorCategory.Eyes);
            if (iris != null) result.Eyes.IrisColor = Rgba(iris.Color);
            if (pupils != null) result.Eyes.IrisColor = Rgba(pupils.Color);
            return result;

            void Colors(List<OptionDto> options, Slots slot)
            {
                var option = options.FirstOrDefault();
                if (option == null || !catalog.TryGetDefinition(EffectiveDefinitionId(option), out var definition) || definition.PartIndices.Count == 0) return;
                string id = EffectiveDefinitionId(option);
                if (!string.IsNullOrEmpty(definition.TopLevelHairId))
                {
                    id = definition.TopLevelHairId;
                    var hatOption = dto.Accessories.Find(accessory => accessory.AccessoryType == AccessoryTypeEnum.Hat)?.Available.FirstOrDefault();
                    string hat = hatOption != null ? EffectiveDefinitionId(hatOption) : null;
                    if (hat != null && catalog.TryGetDefinition(hat, out var hatDefinition) && !hatDefinition.IgnoreHatAdaptations && hatDefinition.PartIndices.Count > 0)
                    {
                        var adaptation = catalog.RecipeRules.HatAdaptations.Find(item => item.HairDefinitionId == id && item.HatDefinitionId == hat)
                            ?? catalog.RecipeRules.HatAdaptations.Find(item => item.HairDefinitionId == id && string.IsNullOrEmpty(item.HatDefinitionId));
                        if (adaptation != null && !string.IsNullOrEmpty(adaptation.ReplacementHairDefinitionId)) id = adaptation.ReplacementHairDefinitionId;
                    }
                    // the worn-item version (e.g. under the Hoodie) carries the hair colors too
                    foreach (var version in catalog.RecipeRules.WornItemHairVersions)
                        if (version.HairDefinitionId == id && dto.Slots.Exists(s => s.Available.Exists(o => EffectiveDefinitionId(o) == version.WornItemDefinitionId)))
                        { id = version.ReplacementHairDefinitionId; break; }
                }
                Presets(option.Color, id, slot);
            }
            void Presets(ColorPresetDto presets, string id, Slots slot)
            {
                var preset = presets?.Presets.FirstOrDefault();
                if (preset == null) return;
                string material = id != null && catalog.TryGetDefinition(id, out var definition) ? definition.ReferenceTintMaterialName : null;
                foreach (var color in preset.Colors) result.ColorOverrides.Add(new SnapshotColorOverride { DefinitionId = id, Slot = id == null ? (int)slot : -1,
                    MaterialName = material, Channel = (int)color.Channel, Color = Rgba(color.Color), Metallic = color.Color.Metalic, Smoothness = color.Color.Smoothness,
                    TextureId = color.Color.TextureIds.FirstOrDefault(), HasTexture = color.Color.TextureIds.Count > 0 && !string.IsNullOrEmpty(color.Color.TextureIds[0]) });
            }
            Color Rgba(ColorDto color) => new Color(color.R, color.G, color.B, color.A);
            string EffectiveDefinitionId(OptionDto option) => string.IsNullOrEmpty(option.ResolvedDefinitionId) ? option.DefinitionId : option.ResolvedDefinitionId;
        }

        public static RecipeSnapshot Capture(CharacterRecipeSO recipe)
        {
            var snapshot = new RecipeSnapshot
            {
                BodyDefinitionId = recipe.BodyDefinitionData != null ? recipe.BodyDefinitionData.Id : null,
                SourceRecipeName = recipe.name,
                SkinSamplingSeed = recipe.SkinSamplingSeed,
                Height = ReadHeightSection(recipe, "Height"),
                HeadSize = ReadHeightSection(recipe, "HeadSize"),
                Shoulders = ReadHeightSection(recipe, "Shoulder"),
                ExpressionPoint = recipe.ExpressionPosition,
                MouthOpen = recipe.MouthOpen,
                HasSkinColor = recipe.SkinColor != null,
                HatStyle = recipe.HatStyle.Style,
                GlassesDown = recipe.GlassesStyle.Down
            };

            foreach (var slot in recipe.SlotData)
            {
                var selection = new SnapshotSelection
                {
                    Slot = (int)slot.Slot,
                    Category = (int)CategoryOfSlot(slot.Slot),
                    Role = (int)PartRole.Main
                };
                AppendOptions(selection.OptionIds, slot.AvailableOptions.SlotOptions);
                snapshot.Selections.Add(selection);

                if (slot.SupportingOptions != null && slot.SupportingOptions.SlotOptions.Count > 0)
                {
                    var support = new SnapshotSelection
                    {
                        Slot = (int)slot.Slot,
                        Category = (int)CategoryOfSlot(slot.Slot),
                        Role = (int)PartRole.Support
                    };
                    AppendOptions(support.OptionIds, slot.SupportingOptions.SlotOptions);
                    snapshot.Selections.Add(support);
                }
            }

            foreach (var accessory in recipe.AccessoryData)
            {
                var selection = new SnapshotSelection
                {
                    Slot = (int)Slots.None,
                    Category = (int)PartCategory.Accessory,
                    Role = (int)PartRole.AccessoryItem,
                    AccessoryType = accessory.AccessoryType.ToString()
                };
                AppendOptions(selection.OptionIds, accessory.AvailableOptions.SlotOptions);
                snapshot.Selections.Add(selection);
            }

            CaptureMorphs(snapshot, recipe);
            CaptureSkin(snapshot, recipe);
            CaptureColors(snapshot, recipe);
            CaptureEyes(snapshot, recipe);
            return snapshot;
        }

        private static void AppendOptions(List<string> target, List<CharacterRecipeSlotData.Options.SlotOption> options)
        {
            foreach (var option in options)
                target.Add(option.Definition != null ? option.Definition.Id : null);
        }

        private static PartCategory CategoryOfSlot(Slots slot)
        {
            switch (slot)
            {
                case Slots.Head: return PartCategory.Hair;
                case Slots.Top: return PartCategory.Top;
                case Slots.Bottom: return PartCategory.Bottom;
                case Slots.Top_Bottom: return PartCategory.TopBottom;
                case Slots.Feet: return PartCategory.Feet;
                case Slots.Hands: return PartCategory.Hands;
                default: return PartCategory.Accessory;
            }
        }

        private static void CaptureMorphs(RecipeSnapshot snapshot, CharacterRecipeSO recipe)
        {
            void CaptureList(List<BlendShapesData> data)
            {
                foreach (var blendShape in data)
                {
                    if (string.IsNullOrEmpty(blendShape.BlendShapeName))
                        continue;
                    snapshot.Morphs.Add(new SnapshotMorph
                    {
                        Name = blendShape.BlendShapeName,
                        Value = blendShape.BlendShapeWeight.Min
                    });
                }
            }

            CaptureList(recipe.GlobalBlendShapesData);
            foreach (var slot in recipe.SlotData)
                CaptureList(slot.BlendShapeData);
            CaptureList(recipe.ExpressionBlendShapesData);
            foreach (var accessory in recipe.AccessoryData)
                CaptureList(accessory.BlendShapeData);
        }

        private static void CaptureSkin(RecipeSnapshot snapshot, CharacterRecipeSO recipe)
        {
            var skin = recipe.SkinColor;
            if (skin == null)
                return;

            snapshot.SkinDetails = skin.Details;

            CaptureSkinChannel(snapshot, "Skin", skin.GetFirstSkinColorOfType(ColorCategory.Skin));
            CaptureSkinChannel(snapshot, "Eyebrow", skin.GetFirstSkinColorOfType(ColorCategory.Eyebrow));
            CaptureSkinChannel(snapshot, "Pupils", skin.GetFirstSkinColorOfType(ColorCategory.Pupils));
            CaptureSkinChannel(snapshot, "Lips", skin.GetFirstSkinColorOfType(ColorCategory.Lips));
            var selected = snapshot.FindSkinChannel("Skin");
            if (selected != null && skin.UsedTextures != null && skin.UsedTextures.Count > 0)
                selected.UsedTextureIndex = skin.UsedTextures[0];

            if (skin.UsedTextures != null && skin.UsedTextures.Count > 0)
                snapshot.UsedSkinTextureGuid = "usedTexture:" + skin.UsedTextures[0];
        }

        private static void CaptureSkinChannel(RecipeSnapshot snapshot, string category, SkinColorPreset.SkinColor skinColor)
        {
            if (skinColor == null || skinColor.Color == null)
                return;
            var inline = skinColor.Color;
            var channel = new SnapshotSkinChannel { Category = category, HasPalette = true, PaletteWeight = skinColor.Weight };
            channel.Color = inline.Color;
            channel.Metallic = inline.Metalic;
            channel.Smoothness = inline.Smoothness;
            channel.Textures.AddRange(inline.Textures);
            if (inline.TextureIds != null) channel.TextureIds.AddRange(inline.TextureIds);
            snapshot.SkinChannels.Add(channel);
        }

        private static void CaptureColors(RecipeSnapshot snapshot, CharacterRecipeSO recipe)
        {
            foreach (var slotData in recipe.SlotData)
            {
                CaptureEffectiveOptionColors(snapshot, slotData.AvailableOptions, recipe);
                CaptureEffectiveOptionColors(snapshot, slotData.SupportingOptions, recipe);
                CapturePresetOverrides(snapshot, slotData.CategoryWideColorData, null, slotData.Slot);
            }
            foreach (var accessory in recipe.AccessoryData)
                CaptureEffectiveOptionColors(snapshot, accessory.AvailableOptions, recipe);
        }

        private static void CaptureEffectiveOptionColors(RecipeSnapshot snapshot, CharacterRecipeSlotData.Options options, CharacterRecipeSO recipe)
        {
            if (options?.SlotOptions == null)
                return;
            foreach (var option in options.SlotOptions)
            {
                if (option?.Definition == null || !option.Definition.HasPrefabTemplate)
                    return;
                var definition = option.Definition is HairDefinitionSO hair ? recipe.GetHatAdaptHair(hair) : option.Definition;
                CapturePresetOverrides(snapshot, option.ColorPresetData, definition, Slots.None);
                return;
            }
        }

        private static void CapturePresetOverrides(RecipeSnapshot snapshot, ColorPresetInfo presets, DefinitionBaseSO definition, Slots slot)
        {
            if (presets?.ColorPresets == null || presets.ColorPresets.Count == 0)
                return;
            var effective = presets.ColorPreset;
            if (effective?.Colors == null || effective.Colors.Count == 0)
                return;
            string definitionId = definition != null ? definition.Id : null;
            string materialName = definition?.ReferenceTintSlot?.MaterialName;
            foreach (var color in effective.Colors)
            {
                var inline = color.ColorPreset;
                if (inline == null)
                    continue;
                snapshot.ColorOverrides.Add(new SnapshotColorOverride
                {
                    DefinitionId = definitionId,
                    Slot = definition == null ? (int)slot : -1,
                    MaterialName = materialName,
                    Channel = (int)color.ColorChannel,
                    Color = inline.Color,
                    Metallic = inline.Metalic,
                    Smoothness = inline.Smoothness,
                    Texture = inline.Texture,
                    TextureId = inline.TextureIds != null ? inline.TextureIds.FirstOrDefault() : null,
                    HasTexture = inline.Texture != null
                });
            }
        }

        private static void CaptureEyes(RecipeSnapshot snapshot, CharacterRecipeSO recipe)
        {
            EyeColorPreset eyes = recipe.EyeColor;
            if (eyes == null)
                return;
            var state = snapshot.Eyes;
            state.IrisRadius = eyes.IrisRadius.Min;
            state.IrisSoftness = eyes.IrisSoftness.Min;
            state.IrisDepth = eyes.IrisDepth.Min;
            state.IrisDetail = eyes.IrisDetail.Min;
            state.IrisDetailDensity = eyes.IrisDetailDensity.Min;
            state.PupilRadius = eyes.PupilRadius.Min;
            state.PupilSoftness = eyes.PupilSoftness.Min;
            state.SpecRadius = eyes.SpecRadius.Min;
            state.SpecSoftness = eyes.SpecSoftness.Min;
            state.ShadowRadius = eyes.ShadowRadius.Min;
            state.ShadowOffset = eyes.ShadowOffset.Min;
            state.ShadowSoftness = eyes.ShadowSoftness.Min;
            state.ShadowLightness = eyes.ShadowLightness.Min;
            var iris = recipe.SkinColor?.GetFirstSkinColorOfType(ColorCategory.Eyes);
            if (iris != null && iris.Color != null)
            {
                state.IrisColor = iris.Color.Color;
                state.ScleraColor = Color.white;
            }
            var pupils = recipe.SkinColor?.GetFirstSkinColorOfType(ColorCategory.Pupils);
            if (pupils != null && pupils.Color != null)
                state.IrisColor = pupils.Color.Color;
        }

        private static float ReadHeightSection(CharacterRecipeSO recipe, string nameFragment)
        {
            if (recipe.HeightData == null)
                return 0f;
            foreach (HeightControlData.HeightControlSectionEnum section in Enum.GetValues(typeof(HeightControlData.HeightControlSectionEnum)))
            {
                string sectionName = section.ToString();
                if (sectionName.IndexOf(nameFragment, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                var ranged = recipe.HeightData.GetHeight(section);
                return ranged != null ? ranged.Min : 0f;
            }
            return 0f;
        }
    }
}
