using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Padlocks in the creator (UILockToggle): a locked value stays as it is when something rolls it for the character
    // being edited: the freckle looks and their dice (FreckleDice), a row's own dice (dim and dead while locked), the
    // Randomize panel and every other creator roll that goes through the Randomizer, and the freckle tone that follows a
    // new skin colour (RecipeManager). The user can still drag a locked value by hand, and loading a character, undo and
    // redo bring their own values: a lock guards against rolls, not against those.
    // The locks belong to the creator session only (cleared when Play starts), not to a character: they are not saved in
    // character files, and they hold for whichever character is shown, on either body. A new character the creator makes
    // for another body has no value of its own to keep yet and is rolled freely. Archetypes have no locks (their ranges
    // already set what their characters get).
    internal static class CreatorLocks
    {
        // The freckle values with a padlock, by key: how to read one and how to write it back.
        internal const string Amount = "freckles/amount", Size = "freckles/size", Tone = "freckles/tone";
        private static readonly Dictionary<string, (Func<SkinDetailSettings, float> read, Func<SkinDetailSettings, float, SkinDetailSettings> write)> Freckle = new()
        {
            [Amount] = (d => d.Freckles, (d, v) => { d.Freckles = v; return d; }),
            [Size] = (d => d.Size, (d, v) => { d.Size = v; return d; }),
            [Tone] = (d => d.Tone, (d, v) => { d.Tone = v; return d; }),
            ["freckles/start"] = (d => d.FreckleStart, (d, v) => { d.FreckleStart = v; return d; }),
            ["freckles/spread"] = (d => d.FreckleSpread, (d, v) => { d.FreckleSpread = v; return d; }),
            ["freckles/clusters"] = (d => d.FreckleClusters, (d, v) => { d.FreckleClusters = v; return d; }),
            ["freckles/nose"] = (d => d.FreckleZones.x, (d, v) => { d.FreckleZones.x = v; return d; }),
            ["freckles/cheeks"] = (d => d.FreckleZones.y, (d, v) => { d.FreckleZones.y = v; return d; }),
            ["freckles/forehead"] = (d => d.FreckleZones.z, (d, v) => { d.FreckleZones.z = v; return d; }),
            ["freckles/chin"] = (d => d.FreckleZones.w, (d, v) => { d.FreckleZones.w = v; return d; }),
            ["freckles/torso"] = (d => d.FreckleRegions.y, (d, v) => { d.FreckleRegions.y = v; return d; }),
            ["freckles/arms"] = (d => d.FreckleRegions.z, (d, v) => { d.FreckleRegions.z = v; return d; }),
            ["freckles/legs"] = (d => d.FreckleLegs, (d, v) => { d.FreckleLegs = v; return d; }),
            ["freckles/hands"] = (d => d.FreckleRegions.w, (d, v) => { d.FreckleRegions.w = v; return d; }),
        };

        // How far down the nose the glasses sit (GlassesStyleWidget).
        internal const string GlassesDown = "glasses/down";

        private static readonly HashSet<string> Locked = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Clear() => Locked.Clear();

        internal static bool IsLocked(string key) => key != null && Locked.Contains(key);
        internal static void Set(string key, bool locked) { if (locked) Locked.Add(key); else Locked.Remove(key); }

        // A locked freckle value of these details, or null when it is free (for the looks' grain, FreckleDice).
        internal static float? LockedFreckle(string key, SkinDetailSettings details) =>
            IsLocked(key) && Freckle.TryGetValue(key, out var field) ? field.read(details.Normalized()) : (float?)null;

        // after, with every locked freckle value taken back from before. Freckles from before the freckle controls
        // (Legacy) have no values of their own to keep.
        internal static SkinDetailSettings KeepFreckles(SkinDetailSettings before, SkinDetailSettings after)
        {
            if (Locked.Count == 0 || before.FreckleMode != FreckleMode.Procedural || after.FreckleMode != FreckleMode.Procedural) return after;
            var from = before.Normalized();
            var result = after.Normalized();
            bool changed = false;
            foreach (var key in Locked)
            {
                if (!Freckle.TryGetValue(key, out var field)) continue;
                result = field.write(result, field.read(from));
                changed = true;
            }
            return changed ? result.Normalized() : after;
        }

        // A creator roll (the Randomizer) on a recipe: the locked values of the character being edited stay.
        internal static void Guard(CharacterRecipeSO recipe, Action roll)
        {
            var manager = RecipeManager.Instance;
            if (Locked.Count == 0 || recipe == null || recipe.IsArchetype || manager == null || !ReferenceEquals(recipe, manager.CurrentRecipe))
            {
                roll();
                return;
            }
            var details = recipe.SkinColor.Details;
            float down = recipe.GlassesStyle.Down;
            roll();
            recipe.SkinColor.Details = KeepFreckles(details, recipe.SkinColor.Details);
            if (IsLocked(GlassesDown)) recipe.GlassesStyle.Down = down;
        }
    }
}
