using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Static utility that resolves an ArchetypeSO into concrete selections for each dimension.
    /// Mirrors PaletteDistributor in shape — pure static methods, no state.
    /// </summary>
    internal static class ArchetypeDistributor
    {
        /// <summary>
        /// Picks one BodyCollectionSO from the archetype's weighted list.
        /// Returns null if the list is empty.
        /// </summary>
        public static BodyCollectionSO ResolveBodyPalette(ArchetypeSO archetype)
        {
            if (archetype.BodyCollections == null || archetype.BodyCollections.Count == 0)
                return null;

            return WeightedPick(archetype.BodyCollections, entry => entry.Palette, entry => entry.Weight);
        }

        /// <summary>
        /// Picks one FaceCollectionSO from the archetype's weighted list.
        /// Returns null if the list is empty.
        /// </summary>
        public static FaceCollectionSO ResolveFacePalette(ArchetypeSO archetype)
        {
            if (archetype.FaceCollections == null || archetype.FaceCollections.Count == 0)
                return null;

            return WeightedPick(archetype.FaceCollections, entry => entry.Palette, entry => entry.Weight);
        }

        /// <summary>
        /// Picks one ClothingCollectionSO from the archetype's weighted list.
        /// Returns null if the list is empty.
        /// </summary>
        public static ClothingCollectionSO ResolveClothingPalette(ArchetypeSO archetype)
        {
            if (archetype.ClothingCollections == null || archetype.ClothingCollections.Count == 0)
                return null;

            return WeightedPick(archetype.ClothingCollections, entry => entry.Palette, entry => entry.Weight);
        }

        /// <summary>
        /// Picks one ColorPaletteSO from the archetype's per-category clothing list.
        /// Returns null if the list is empty.
        /// </summary>
        public static ColorPaletteSO ResolveClothingColorPalette(ArchetypeSO archetype)
        {
            if (archetype.ClothingColorPalettes == null || archetype.ClothingColorPalettes.Count == 0)
                return null;

            return WeightedPick(archetype.ClothingColorPalettes, entry => entry.Palette, entry => entry.Weight);
        }

        /// <summary>
        /// Picks one ColorPaletteSO from the archetype's per-category hair list.
        /// Returns null if the list is empty.
        /// </summary>
        public static ColorPaletteSO ResolveHairColorPalette(ArchetypeSO archetype)
        {
            if (archetype.HairColorPalettes == null || archetype.HairColorPalettes.Count == 0)
                return null;

            return WeightedPick(archetype.HairColorPalettes, entry => entry.Palette, entry => entry.Weight);
        }

        /// <summary>
        /// Picks one ColorPaletteSO from the archetype's per-category skin list.
        /// Returns null if the list is empty.
        /// </summary>
        public static ColorPaletteSO ResolveSkinColorPalette(ArchetypeSO archetype)
        {
            if (archetype.SkinColorPalettes == null || archetype.SkinColorPalettes.Count == 0)
                return null;

            return WeightedPick(archetype.SkinColorPalettes, entry => entry.Palette, entry => entry.Weight);
        }

        /// <summary>
        /// Resolves a single float value from a <see cref="CollectionBlendShapeEntry"/>.
        /// Replicates the SliderMode switch logic from GeneratorManager.GenerateFace().
        /// </summary>
        public static float ResolveBlendShapeValue(CollectionBlendShapeEntry entry)
        {
            return entry.Mode switch
            {
                SliderMode.Fixed => entry.FixedValue,
                SliderMode.Range => Random.Range(entry.RangeMin, entry.RangeMax),
                SliderMode.Random => Random.Range(0f, 100f),
                _ => 0f
            };
        }

        /// <summary>
        /// Resolves a height float from a <see cref="CollectionHeightEntry"/>.
        /// Returns a value clamped to [-1, 1].
        /// </summary>
        public static float ResolveHeightValue(CollectionHeightEntry entry)
        {
            float raw = entry.Mode switch
            {
                SliderMode.Fixed => entry.FixedValue,
                SliderMode.Range => Random.Range(entry.RangeMin, entry.RangeMax),
                SliderMode.Random => Random.Range(-1f, 1f),
                _ => 0f
            };

            return Mathf.Clamp(raw, -1f, 1f);
        }

        /// <summary>
        /// Picks one item from a WeightedClothingItem list using weighted random.
        /// Returns null if the list is null or empty.
        /// </summary>
        public static DefinitionBaseSO ResolveClothingItem(List<WeightedClothingItem> items)
        {
            if (items == null || items.Count == 0)
                return null;

            return WeightedPick(items, entry => entry.Item, entry => entry.Weight);
        }

        /// <summary>
        /// Generic weighted pick: sum all weights, roll Random.Range(0, total), iterate and subtract.
        /// </summary>
        private static T WeightedPick<TEntry, T>(List<TEntry> entries,
            System.Func<TEntry, T> valueSelector,
            System.Func<TEntry, float> weightSelector)
        {
            float total = 0f;
            foreach (var entry in entries)
                total += Mathf.Max(0f, weightSelector(entry));

            if (total <= 0f)
                return valueSelector(entries[0]);

            float roll = Random.Range(0f, total);
            foreach (var entry in entries)
            {
                roll -= Mathf.Max(0f, weightSelector(entry));
                if (roll <= 0f)
                    return valueSelector(entry);
            }

            return valueSelector(entries[entries.Count - 1]);
        }
    }
}
