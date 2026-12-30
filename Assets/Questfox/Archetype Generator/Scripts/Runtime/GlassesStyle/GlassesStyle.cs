using System;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// How characters rolled from an archetype get their glasses style (how far down the nose they wear their glasses).
    /// </summary>
    public enum GlassesStyleMode
    {
        [Tooltip("Archetype: the spawner's (or the creator's) choice. \nSpawner: Random.")]
        Default = 0,
        [Tooltip("Glasses sit normally.")]
        Off = 1,
        [Tooltip("Some glasses wearers wear them lower down the nose. \nHow many and how low: set by the archetype.")]
        Random = 2
    }

    // How a character wears her glasses: how far down the nose they sit. 0 is the glasses as made, 1 as low as they go
    // on this face (past the place where she looks over the rims, unless the frame meets the nose tip or the cheeks
    // first). Kept with the character, whatever glasses she wears.
    // An archetype uses Mode, Chance, Min and Max to decide how its characters roll one (as the hat style's Mode and
    // Personalities): of the characters that wear glasses, Chance of them wear them low, at a value between Min and Max;
    // a value past SnapAbove becomes 1.
    [Serializable]
    internal sealed class GlassesStyleSettings
    {
        // What an archetype that carries no rule of its own rolls: about 3 in 10 glasses wearers, evenly from 0.3 to 1.
        public const float DefaultChance = 0.3f, DefaultMin = 0.3f, DefaultMax = 1f;

        // A rolled value past this goes all the way down (1, looking over the rims): between the two the frame's top
        // sits across the eyes, neither through the lenses nor over them (Andrew, 2026-11-23). Rolls only; a value set
        // by hand stays where it is put.
        public const float SnapAbove = 0.48f;

        internal static float Snapped(float down) => down > SnapAbove ? 1f : down;

        // The project-wide switch (ArchetypeGenerator.GlassesStyleEnabled): off, every pair is built as made and no
        // chin follows, whatever a recipe or a roll says. Never saved.
        internal static bool Enabled = true;

        public float Down;
        public GlassesStyleMode Mode;
        public float Chance = DefaultChance;
        public float Min = DefaultMin;
        public float Max = DefaultMax;

        public bool IsDefault => Down == 0f && IsDefaultRule;
        public bool IsDefaultRule => Mode == GlassesStyleMode.Default && Chance == DefaultChance && Min == DefaultMin && Max == DefaultMax;

        public GlassesStyleSettings Copy() => new GlassesStyleSettings { Down = Down, Mode = Mode, Chance = Chance, Min = Min, Max = Max };

        // Kept to what a person could set by hand (a hundredth), so a style read back from JSON builds the same geometry
        // key as the one that was saved.
        internal static float Clean(float down)
        {
            if (float.IsNaN(down) || float.IsInfinity(down)) return 0f;
            float r = Mathf.Round(Mathf.Clamp01(down) * 100f) / 100f;
            return r == 0f ? 0f : r;
        }

        static float Clean01(float value, float fallback) => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp01(value);

        // A character's file holds Down only; an archetype's also its rule, each part only when it differs from the
        // default, so older files and characters without it read and write exactly as before.
        internal GlassesStyleDto ToDto()
        {
            if (IsDefault) return null;
            return new GlassesStyleDto
            {
                Down = Clean(Down),
                Mode = Mode == GlassesStyleMode.Default ? (GlassesStyleMode?)null : Mode,
                Chance = Chance == DefaultChance ? (float?)null : Chance,
                Min = Min == DefaultMin ? (float?)null : Min,
                Max = Max == DefaultMax ? (float?)null : Max
            };
        }

        internal static GlassesStyleSettings FromDto(GlassesStyleDto dto)
        {
            var settings = new GlassesStyleSettings();
            if (dto == null) return settings;
            settings.Down = Clean(dto.Down);
            settings.Mode = dto.Mode ?? GlassesStyleMode.Default;
            settings.Chance = dto.Chance.HasValue ? Clean01(dto.Chance.Value, DefaultChance) : DefaultChance;
            settings.Min = dto.Min.HasValue ? Clean01(dto.Min.Value, DefaultMin) : DefaultMin;
            settings.Max = dto.Max.HasValue ? Clean01(dto.Max.Value, DefaultMax) : DefaultMax;
            return settings;
        }

        // One character's roll, keyed under "glassesstyle/" (its own stream: every other roll of a seeded character
        // stays as it was). rules: the archetype's (null: none); fallback: the spawner's, the request's or the creator's.
        internal static float Roll(GlassesStyleSettings rules, GlassesStyleMode fallback, RecipeRandom random)
        {
            var mode = rules != null && rules.Mode != GlassesStyleMode.Default ? rules.Mode : fallback;
            if (mode == GlassesStyleMode.Off) return 0f;
            float chance = rules != null ? rules.Chance : DefaultChance;
            float min = rules != null ? rules.Min : DefaultMin, max = rules != null ? rules.Max : DefaultMax;
            if (max < min) (min, max) = (max, min);
            if (random.Value("glassesstyle/low") >= chance) return 0f;
            // The same draw as before the snap, so a seed changes nothing but this value.
            return Snapped(Clean(random.Range("glassesstyle/down", min, max)));
        }
    }

    // In the recipe JSON as "GlassesStyle"; left out when the glasses sit as made and no archetype rule is changed, so
    // older files and characters without it read and write exactly as before. Mode, Chance, Min, Max: archetypes only.
    [Serializable]
    internal class GlassesStyleDto
    {
        public float Down;
        public GlassesStyleMode? Mode;
        public float? Chance;
        public float? Min;
        public float? Max;
        public GlassesStyleDto Copy() => new GlassesStyleDto { Down = Down, Mode = Mode, Chance = Chance, Min = Min, Max = Max };
    }
}
