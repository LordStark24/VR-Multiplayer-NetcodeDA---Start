using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal class Randomizer
    {
        public enum RandomizeSlotMode { RandomizeAll, RandomizeSlots, RandomizeSupport }
        private static readonly Randomizer _default = new Randomizer();
        private static readonly Randomizer _differentlyFromCurrent = new RandomizerDifferentlyFromCurrent();
        private readonly bool _different;
        public Randomizer(bool different = false) => _different = different;
        public static Randomizer Instance => RecipeManager.Instance != null && RecipeManager.Instance.RandomizeDifferentlyFromCurrent ? _differentlyFromCurrent : _default;

        private static RecipeSamplingProgram Program(BodyDefinitionSO body)
        {
            var content = CharacterRuntimeHost.Instance.Content;
            if (!content.TryLoad(out string error)) throw new InvalidOperationException(error);
            return content.SamplingProgram(body.Id);
        }

        private void Edit(CharacterRecipeSO recipe, CharacterRecipeSO archetype, Action<RecipeSamplingProgram.SamplingRun> edit)
        {
            // The creator's padlocks keep their values (CreatorLocks).
            CreatorLocks.Guard(recipe, () => recipe.ApplySample(Program(recipe.BodyDefinitionData).Edit(RecipeSampler.CaptureSamplingSource(archetype), RecipeSerializer.ToDto(recipe),
                RecipeRandom.Fresh(), _different, run => { run.HatStyleFallback = CreatorHatStyle.Mode; edit(run); })));
        }

        public void Randomize(CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translationList,
            bool randomizeBody = true, bool randomizeFace = true, bool randomizeClothing = true, bool randomizeClothingColors = true,
            bool randomizeHair = true, bool randomizeHairColor = true, bool randomizeSkinColor = true, bool randomizeAccessories = true,
            float fullOutfitChance = .25f, float accessoryChance = .7f, bool randomizeFreckles = true, float freckleChance = -1f)
        {
            var mask = new RecipeSamplingMask(randomizeBody, randomizeFace, randomizeClothing, randomizeClothingColors,
                randomizeHair, randomizeHairColor, randomizeSkinColor, randomizeAccessories, fullOutfitChance, accessoryChance, CreatorHatStyle.Mode,
                freckles: randomizeFreckles, freckleChance: freckleChance);
            CreatorLocks.Guard(recipe, () => Sample(recipe, RecipeSampler.CaptureSamplingSource(archetype), mask, RecipeRandom.Fresh()));
        }

        public void RandomizeFromSource(CharacterRecipeSO recipe, RecipeDto archetypeSource, RecipeRandom random, HatStyleMode hatStyle = HatStyleMode.Default,
            GlassesStyleMode glassesStyle = GlassesStyleMode.Default, float freckleChance = -1f) =>
            Sample(recipe, archetypeSource, new RecipeSamplingMask(true, hatStyle: hatStyle, glassesStyle: glassesStyle, freckleChance: freckleChance, savedFreckles: true), random);

        // A new hat style for the recipe's hat; personality: wear it that way (else as the archetype or the creator says).
        // mode: the tool's hat style mode to roll with instead of the creator's Random hats switch.
        public void RandomizeHatStyle(CharacterRecipeSO recipe, CharacterRecipeSO archetype, string personality = null, HatStyleMode? mode = null, bool clicked = false) =>
            Edit(recipe, archetype, run => { if (mode.HasValue) run.HatStyleFallback = mode.Value; run.RollHatStyle(personality, clicked); });

        // A new glasses style for the recipe's glasses, as the archetype's glasses rule says.
        public void RandomizeGlassesStyle(CharacterRecipeSO recipe, CharacterRecipeSO archetype) => Edit(recipe, archetype, run => run.RollGlassesStyle());

        private void Sample(CharacterRecipeSO recipe, RecipeDto archetypeSource, RecipeSamplingMask mask, RecipeRandom random)
        {
            recipe.ApplySample(Program(recipe.BodyDefinitionData).Sample(archetypeSource, RecipeSerializer.ToDto(recipe),
                random, mask, _different));
        }

        public static Vector2 GetRandomExpressionPoint(Vector2 center, float radius) => RecipeSamplingProgram.SampleExpression(center, radius, RecipeRandom.Fresh());
        public static float GetRandomMouthOpenValue(float value, float radius) => RecipeSamplingProgram.SampleMouth(value, radius, RecipeRandom.Fresh());
        public static void RollExpressionInto(CharacterRecipeSO recipe, Vector2 center, float radius) => recipe.ExpressionPosition = GetRandomExpressionPoint(center, radius);
        public static void RollMouthOpenInto(CharacterRecipeSO recipe, float value, float radius) => recipe.MouthOpen = GetRandomMouthOpenValue(value, radius);

        public void RandomizeBody(CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations) => Edit(recipe, archetype, run => run.RollBody());
        public void RandomizeFace(CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations) => Edit(recipe, archetype, run => run.RollFace());
        public void RandomizeHeight(HeightControlData.HeightControlSectionEnum height, CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations) => Edit(recipe, archetype, run => run.RollHeight(height.ToString()));
        public void RandomizeEye(CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations) => Edit(recipe, archetype, run => run.RollEye());
        public void RandomizeEyeField(CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations, string fieldName) => Edit(recipe, archetype, run => run.RollEyeField(fieldName));
        public void RandomizeBlendShape(string name, CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations) => Edit(recipe, archetype, run => run.RollMorph(name));
        public void RandomizeBlendShapes(List<BlendShapesData> shapes, CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations)
        {
            Edit(recipe, archetype, run => { foreach (var shape in shapes) run.RollMorph(shape.BlendShapeName); });
        }
        public void RandomizeNonGlobalBlendShapes(List<BlendShapesData> shapes, CharacterRecipeSO recipe, CharacterRecipeSO archetype, BlendShapeTranslationSO translations)
        {
            Edit(recipe, archetype, run => { foreach (var shape in shapes) if (!recipe.GlobalBlendShapesData.Exists(global => global.BlendShapeName == shape.BlendShapeName)) run.RollMorph(shape.BlendShapeName); });
        }
        public void RandomizeClothing(CharacterRecipeSO recipe, CharacterRecipeSO archetype, float fullOutfitChance = .25f) => Edit(recipe, archetype, run => run.RollClothing(fullOutfitChance));
        public void RandomizeHair(CharacterRecipeSO recipe, CharacterRecipeSO archetype, bool randomizeHair = true, bool randomizeBeard = true) => Edit(recipe, archetype, run => run.RollHair(randomizeHair, randomizeBeard));
        public void RandomizeOutfitOnSlot(BodyDefinitionSO body, Slots slot, CharacterRecipeSO recipe, CharacterRecipeSO archetype, RandomizeSlotMode mode = RandomizeSlotMode.RandomizeAll) => Edit(recipe, archetype, run => run.RollOutfit(slot, mode, true));
        public void RandomizeOutfitOnSlot(BodyDefinitionSO body, CharacterRecipeBodySlotData slot, CharacterRecipeSO recipe, CharacterRecipeSO archetype, RandomizeSlotMode mode = RandomizeSlotMode.RandomizeAll) => Edit(recipe, archetype, run => run.RollOutfit(slot.Slot, mode, false));
        public static void HandleTopBottomOverlappingWithIndividualTopOrBottomClothing(CharacterRecipeSO recipe, float fullOutfitChance = .25f) => _default.Edit(recipe, null, run => run.Overlap(fullOutfitChance));
        public void RandomizeClothingColors(CharacterRecipeSO recipe, CharacterRecipeSO archetype) => Edit(recipe, archetype, run => run.RollClothingColors());
        public void RandomizeSlotColors(BodyDefinitionSO body, CharacterRecipeSlotData slot, CharacterRecipeSO archetype)
        {
            if (slot is CharacterRecipeBodySlotData bodySlot) RandomizeSlotsClothingColors(body, bodySlot, archetype);
            else foreach (var option in slot.AvailableOptions.SlotOptions) RandomizeSlotOptionsColor(body, option, BlendShapeTranslationSO.Categories.Accesories, archetype);
        }
        public void RandomizeSlotsClothingColors(BodyDefinitionSO body, CharacterRecipeBodySlotData slot, CharacterRecipeSO archetype)
        {
            foreach (var option in slot.AvailableOptions.SlotOptions.Concat(slot.SupportingOptions.SlotOptions)) RandomizeSlotOptionsColor(body, option, slot.GetCategory(), archetype);
        }
        public void RandomizeSlotOptionsColor(BodyDefinitionSO body, CharacterRecipeSlotData.Options.SlotOption option, BlendShapeTranslationSO.Categories category, CharacterRecipeSO archetype)
        {
            var sampled = Program(body).SampleOptionColor(option.Definition.Id, RecipeSerializer.ToColorPresetDto(option.ColorPresetData), category,
                RecipeSampler.CaptureSamplingSource(archetype), RecipeRandom.Fresh(), _different);
            option.ColorPresetData.ColorPresets = RecipeSerializer.FromColorPresetDto(sampled).ColorPresets;
        }
        public void RandomizeHairColor(CharacterRecipeSO recipe, CharacterRecipeSO archetype) => Edit(recipe, archetype, run => run.RollHairColor());
        public void RandomizeCategoryWideColor(CharacterRecipeSO recipe, CharacterRecipeSO archetype, Slots slot) => Edit(recipe, archetype, run => run.RollCategoryColor(slot));
        public void RandomizeSkinColor(CharacterRecipeSO recipe, CharacterRecipeSO archetype) => RandomizeSkinColorCategory(recipe, ColorCategory.Skin, archetype);
        public void RandomizeSkinColorCategory(CharacterRecipeSO recipe, ColorCategory category, CharacterRecipeSO archetype) => Edit(recipe, archetype, run => run.RollSkin(category));
        public void RandomizeAccessories(CharacterRecipeSO recipe, CharacterRecipeSO archetype, float accessoryChance = .7f) => Edit(recipe, archetype, run => run.RollAccessories(accessoryChance));
        public void RandomizeAccessoriesOfType(AccessoryTypeEnum type, CharacterRecipeSO recipe, CharacterRecipeSO archetype) => Edit(recipe, archetype, run => run.RollAccessory(type));
        public void RandomizeAccessoriesOfType(CharacterRecipeAccessorySlotData slot, CharacterRecipeSO recipe, CharacterRecipeSO archetype) => RandomizeAccessoriesOfType(slot.AccessoryType, recipe, archetype);
    }
}
