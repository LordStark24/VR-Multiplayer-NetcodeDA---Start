using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class RecipeSamplingCompiler
    {
        public static CompiledBodySampling Compile(BodyDefinitionSO body, BlendShapeTranslationSO translations)
        {
            var definitions = DefinitionsManager.Instance;
            var prototype = ScriptableObject.CreateInstance<CharacterRecipeSO>();
            try
            {
                prototype.Init(translations, body, false);
                var prototypeData = RecipeSerializer.ToDto(prototype);
                var defaultData = RecipeSampler.CaptureSamplingSource(definitions.GetFirstDefaultArchetypesForBodyType(body));
                var result = new CompiledBodySampling { BodyId = body.Id, UsesBangs = body.UsesBangs, EyebrowOffset = body.EyebrowColorOffset,
                    PrototypeJson = Json.Serialize(prototypeData), PrototypeExpressions = prototypeData.ExpressionBlendShapes,
                    DefaultArchetypeJson = Json.Serialize(defaultData), DefaultArchetypeExpressions = defaultData.ExpressionBlendShapes };
                foreach (var definition in definitions.GetAllDefinitions())
                {
                    var tint = definition.ReferenceTintSlot;
                    var defaultPalette = definitions.GetPaletteById(tint?.DefaultColorPaletteId ?? -1);
                    var color = new ColorPresetInfo(new Palette(defaultPalette?.InlineColors ?? new List<InlineColorData> { new InlineColorData { Color = Color.white } }, 1), tint);
                    var item = new CompiledSamplingDefinition { Id = definition.Id, Empty = definition.PrefabTemplate == null,
                        Slot = definition.ReferenceSlot?.BodySlot ?? Slots.None,
                        Supporting = definition is FacialHairDefinitionSO || definition is HairDefinitionSO bang && bang.IsHairBang,
                        AccessoryType = definition is AccessoryDefinitionSO accessoryDefinition ? accessoryDefinition.AccessoryType : AccessoryTypeEnum.None,
                        Incompatible = definition.IncompatibleWith.Where(other => other != null).Select(other => other.Id).ToList(),
                        TintChannels = ColorPresetInfo.ChannelsForTint(tint).Select(channel => (int)channel).ToList(),
                        Palettes = Palettes(definitions, tint?.BaseCategory ?? ColorCategory.None, definition, body),
                        Defaults = Presets(color) };
                    if (definition is HairDefinitionSO hair)
                    {
                        item.TopLevelHairId = definitions.GetTopLevelHair(hair).Id;
                        item.CompatibleBangs = hair.CompatibleBangs.Where(bang => bang != null).Select(bang => bang.Id).ToList();
                    }
                    result.Definitions.Add(item);
                }
                foreach (var slot in prototype.SlotData)
                    result.Slots.Add(new CompiledSamplingSlot { Slot = slot.Slot, Category = slot.GetCategory(),
                        Empty = definitions.GetEmptyDefinitionOfCategory(slot.Slot).Id,
                        EmptySupport = slot.Slot == Slots.Head ? definitions.GetEmptyDefinitionOfCategory(slot.Slot, AccessoryTypeEnum.None, body.UsesBangs, !body.UsesBangs).Id : null,
                        Main = definitions.GetAllDefinitionsBySlot(body, slot.Slot, false).Select(definition => definition.Id).ToList(),
                        Support = slot.Slot == Slots.Head ? definitions.GetAllDefinitionsBySlot(body, slot.Slot, true).Select(definition => definition.Id).ToList() : new List<string>() });
                foreach (var accessory in prototype.AccessoryData)
                    result.Accessories.Add(new CompiledSamplingAccessory { Type = accessory.AccessoryType,
                        Empty = definitions.GetEmptyDefinitionOfCategory(DefinitionModelType.Accessory, accessory.AccessoryType).Id,
                        Choices = definitions.GetAllAccessoriesSOForBody(body).Where(definition => definition.AccessoryType == accessory.AccessoryType).Select(definition => definition.Id).ToList() });
                foreach (ColorCategory category in Enum.GetValues(typeof(ColorCategory)))
                    result.Skin.Add(new CompiledSamplingSkin { Category = category, Palettes = Palettes(definitions, category, null, body) });
                foreach (var translation in translations.GetAllTranslations())
                {
                    var compiled = new CompiledSamplingTranslation { Positive = translation.BlendShape, Negative = translation.NegativeBlendShape,
                        Min = translation.LimitMin, Max = translation.LimitMax, NegativeMax = translation.NegativeLimitMax, MaxSum = translation.MaxSum };
                    foreach (var partner in translation.MaxSumWith ?? new List<BlendShapeTranslationSO.MaxSumPartner>())
                        if (partner != null) { compiled.Partners.Add(partner.BlendShapeName); compiled.InvertedPartners.Add(partner.Invert); }
                    foreach (var tie in translation.TieMovementTo ?? new List<BlendShapeTranslationSO.TieMovement>())
                        if (tie != null)
                        {
                            compiled.TieSources.Add(tie.BlendShapeName);
                            compiled.TieCurves.Add(new CompiledSamplingCurve { Points = (tie.Values ?? new List<BlendShapeTranslationSO.TieMovementPoint>()).OrderBy(point => point.Value).Select(point => new Vector2(point.Value, point.Result)).ToList() });
                        }
                    result.Translations.Add(compiled);
                }
                return result;
            }
            finally { UnityEngine.Object.DestroyImmediate(prototype); }
        }

        // Same selection as DefinitionsManager.GetActivePalettesAsPalette, keeping each palette's library id
        // as its sampling identity so recoloring or reordering palettes does not move other characters.
        private static List<CompiledSamplingPalette> Palettes(DefinitionsManager definitions, ColorCategory category, DefinitionBaseSO definition, BodyDefinitionSO body)
        {
            var source = category == ColorCategory.None ? definitions.GetActivePalettesForDefinition(definition, body) : definitions.GetActivePalettesForCategory(category, body);
            return source.Select(palette =>
            {
                var colors = palette.InlineColors.Select(ColorDtoMapping.ToDto).ToList();
                return new CompiledSamplingPalette { Id = palette.Id >= 0 ? "palette/" + palette.Id : RecipeRandom.ColorsId(colors), Weight = 1f, Colors = colors };
            }).ToList();
        }
        private static ColorPresetDto Presets(ColorPresetInfo info) => new ColorPresetDto { Presets = info.ColorPresets.Select(preset => new ColorPresetItemDto { Weight = preset.Weight,
            Colors = preset.Colors.Select(color => new ColorChannelDto { Channel = color.ColorChannel, Color = ColorDtoMapping.ToDto(color.ColorPreset) }).ToList() }).ToList() };
    }
}
