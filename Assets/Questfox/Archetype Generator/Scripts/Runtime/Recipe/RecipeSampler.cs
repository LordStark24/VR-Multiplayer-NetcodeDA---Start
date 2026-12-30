using System.Linq;

namespace QFS
{
    internal static class RecipeSampler
    {
        internal static RecipeDto CaptureSamplingSource(CharacterRecipeSO archetype)
        {
            if (archetype == null) return null;
            var source = RecipeSerializer.ToDto(archetype);
            source.Name = archetype.name;
            foreach (var slot in source.Slots)
                foreach (var option in slot.Available.Concat(slot.Supporting))
                    option.DefinitionId = option.ResolvedDefinitionId;
            foreach (var slot in source.Accessories)
                foreach (var option in slot.Available)
                    option.DefinitionId = option.ResolvedDefinitionId;
            return source;
        }

        public static RecipeSnapshot SampleFromArchetype(CharacterRecipeSO archetype, BlendShapeTranslationSO translations, int? seed)
            => SampleCapturedArchetype(CaptureSamplingSource(archetype), archetype.NameWithoutSuffix + " Sample", seed);

        internal static RecipeSnapshot SampleCapturedArchetype(RecipeDto archetype, string sampleName, int? seed, HatStyleMode hatStyle = HatStyleMode.Default,
            GlassesStyleMode glassesStyle = GlassesStyleMode.Default)
        {
            var content = CharacterRuntimeHost.Instance.Content;
            if (!content.TryLoad(out string error)) throw new System.InvalidOperationException(error);
            var sampled = content.SamplingProgram(archetype.BodyDefinitionId).Sample(archetype, null,
                seed.HasValue ? new RecipeRandom(seed.Value) : RecipeRandom.Fresh(), new RecipeSamplingMask(true, hatStyle: hatStyle, glassesStyle: glassesStyle), false);
            var snapshot = RecipeCapture.Capture(sampled, content.Catalog);
            snapshot.SourceRecipeJson = Json.Serialize(sampled);
            snapshot.PhysicsMode = (int)CharacterPhysicsMode.Authored;
            snapshot.SourceRecipeName = sampleName;
            return snapshot;
        }

        public static RecipeSnapshot CaptureConcrete(CharacterRecipeSO recipe)
        {
            var snapshot = RecipeCapture.Capture(recipe);
            snapshot.PhysicsMode = (int)CharacterPhysicsMode.Authored;
            return snapshot;
        }
    }
}
