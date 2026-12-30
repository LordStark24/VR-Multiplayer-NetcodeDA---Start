namespace QFS
{
    internal enum RecipeChangeReason
    {
        BodyChanged,
        Randomized,
        UndoRedo,
        // The current recipe was swapped for a wholly different CharacterRecipeSO instance (e.g.
        // selecting a version-history entry or loading a saved recipe) but the body definition is
        // unchanged — listeners can refresh displayed values without rebuilding body-specific UI.
        RecipeReplaced,
        OverridesChanged,
        SkinDetailsChanged
    }

    internal class RecipeChange
    {
        public CharacterRecipeSO PreviousRecipe;
        public CharacterRecipeSO CurrentRecipe;
        public RecipeChangeReason Reason;
        public RandomizerPanel.RandomizerMask RandomizerMask;

        public bool BodyChanged => PreviousRecipe?.BodyDefinitionData != CurrentRecipe?.BodyDefinitionData;
    }
}
