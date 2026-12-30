/*
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Resolves a full palette distribution pass in one go, returning a pre-shuffled list
    /// of ColorPresetSO — one entry per requested slot. Handles weighted selection and
    /// per-entry MinUses/MaxUses limits globally rather than per-call.
    /// </summary>
    internal static class PaletteDistributor
    {
        private class ColorEntry
        {
            public ColorPresetSO Preset;
            public int RemainingMin;
            public int RemainingMax;
            public float EffectiveWeight;
        }

        /// <summary>
        /// Resolves a list of ColorPresetSO assignments for a given number of slots.
        /// The returned list is shuffled — callers assign one entry per channel in order.
        /// </summary>
        /// <param name="palette">The palette to distribute from.</param>
        /// <param name="slotCount">Total number of colour assignments needed for this pass.</param>
        public static List<ColorPresetSO> Resolve(ColorPaletteSO palette, int slotCount)
        {
            if (palette.Colors.Count == 0 || slotCount <= 0)
            {
                Debug.LogWarning($"[PaletteDistributor] Resolve called with empty palette or slotCount={slotCount}. Returning empty list.");
                return new List<ColorPresetSO>();
            }

            // Build working set
            var entries = new List<ColorEntry>(palette.Colors.Count);
            foreach (var c in palette.Colors)
            {
                entries.Add(new ColorEntry
                {
                    Preset = ToRuntimePreset(c),
                    RemainingMin = palette.UseUsageLimits ? c.MinUses : 0,
                    RemainingMax = palette.UseUsageLimits && c.MaxUses > 0 ? c.MaxUses : int.MaxValue,
                    EffectiveWeight = palette.UseWeights ? c.Weight : 1f
                });
            }

            var result = new List<ColorPresetSO>(slotCount);

            // Guarantee pass — honour MinUses
            foreach (var entry in entries)
            {
                for (int i = 0; i < entry.RemainingMin; i++)
                {
                    if (result.Count >= slotCount)
                    {
                        Debug.LogWarning($"[PaletteDistributor] Total MinUses across palette '{palette.PaletteName}' exceeds slotCount={slotCount}. Some guarantees were skipped.");
                        goto FillPass;
                    }
                    result.Add(entry.Preset);
                    entry.RemainingMax--;
                }
            }

        FillPass:
            // Fill pass — weighted pick while respecting MaxUses
            while (result.Count < slotCount)
            {
                var candidates = entries.Where(e => e.RemainingMax > 0 && e.EffectiveWeight > 0f).ToList();

                // If all colours are capped, fall back to the full list with uniform weight
                if (candidates.Count == 0)
                {
                    candidates = entries.ToList();
                    foreach (var e in candidates)
                        e.EffectiveWeight = 1f;
                }

                var picked = WeightedPick(candidates);
                result.Add(picked.Preset);
                picked.RemainingMax--;
            }

            // Fisher-Yates shuffle
            for (int i = result.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (result[i], result[j]) = (result[j], result[i]);
            }

            return result;
        }
       
        /// <summary>
        /// Creates a runtime (non-asset) ColorPresetSO from a PaletteColor.
        /// Used to bridge palette colors into the existing preset-based pipeline.
        /// </summary>
        internal static ColorPresetSO ToRuntimePreset(PaletteColor paletteColor)
        {
            var preset = ScriptableObject.CreateInstance<ColorPresetSO>();
            preset.Color = paletteColor.Color;
            preset.Metalic = paletteColor.Metallic;
            preset.Smoothness = paletteColor.Smoothness;
            return preset;
        }

        private static ColorEntry WeightedPick(List<ColorEntry> candidates)
        {
            float total = candidates.Sum(e => e.EffectiveWeight);
            float roll = Random.Range(0f, total);
            foreach (var e in candidates)
            {
                roll -= e.EffectiveWeight;
                if (roll <= 0f) return e;
            }
            return candidates[^1]; // floating-point safety
        }
    }
}
*/
