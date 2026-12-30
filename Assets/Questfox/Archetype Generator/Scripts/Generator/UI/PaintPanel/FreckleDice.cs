namespace QFS
{
    // The Freckles tab's Look row: one click gives the character being edited a freckle look that hangs together, as one
    // undo step. A look button gives that look (FreckleLooks: a dusting on the nose, a sun-kissed saddle, full cheeks, a
    // light sprinkle, heavy all over), rolled anew on every click; the dice gives one of them, picked by the skin and
    // hair. Either way the tone suits the skin and hair and the pattern is new.
    // Only the generated freckles change: what the user painted or erased stays exactly as it was, and so do the values
    // with a closed padlock (CreatorLocks).
    internal static class FreckleDice
    {
        // For checks: the last look given.
        internal static string LastLook { get; private set; }

        internal static void Roll(FreckleLooks.Look? look = null, int? seed = null)
        {
            var manager = RecipeManager.Instance;
            if (manager == null || manager.CurrentRecipe == null || manager.CurrentRecipe.IsArchetype) return;
            var random = new System.Random(seed ?? RecipeRandom.NewSeed());
            manager.UpgradeLegacyFreckles();
            var details = FrecklePainter.OnBoth(manager.CurrentRecipe.SkinColor.Details.Normalized());
            string touchUps = details.FrecklePaint;
            var colouring = FreckleLooks.Colouring.Of(RecipeSerializer.ToDto(manager.CurrentRecipe));
            var before = details;
            details = FreckleLooks.Roll(details, _ => (float)random.NextDouble(), colouring, out var rolled, look,
                CreatorLocks.LockedFreckle(CreatorLocks.Amount, before), CreatorLocks.LockedFreckle(CreatorLocks.Size, before));
            // The padlocked values stay as they were.
            details = CreatorLocks.KeepFreckles(before, details);
            details.FrecklePaint = touchUps;
            details.HasUpperBounds = false;
            LastLook = rolled.ToString().ToLowerInvariant();
            manager.SetSkinDetails(details.Normalized());
        }
    }
}
