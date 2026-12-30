using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed partial class GeometryKey
    {
        internal sealed class HatTemplate
        {
            internal readonly GeometryKey Basis;
            internal readonly int[] Offsets, GlassesOffsets;
            readonly int multiplier, glassesMultiplier, constant;

            internal HatTemplate(RenderGroupPlan plan, ResolvedCharacter target, CharacterCatalogSO catalog)
            {
                var slots = new List<int>();
                var glassesSlots = new List<int>();
                Basis = CharacterBuildService.BuildKey(plan, target, catalog, slots, glassesSlots);
                Offsets = slots.ToArray();
                GlassesOffsets = glassesSlots.ToArray();
                unchecked
                {
                    int power = 31;
                    for (int i = Basis._stableValues.Length - 1, j = Offsets.Length - 1, g = GlassesOffsets.Length - 1; j >= 0 || g >= 0; i--, power *= 31)
                    {
                        if (j >= 0 && i == Offsets[j] + 5) { multiplier += power; j--; }
                        if (g >= 0 && i == GlassesOffsets[g]) { glassesMultiplier += power; g--; }
                    }
                    constant = Basis._hashCode - multiplier * PoseHash(target.HatStyle) - glassesMultiplier * Bits(target.GlassesChinDown);
                }
            }

            static int Bits(float f) => BitConverter.SingleToInt32Bits(f == 0f ? 0f : f);

            static int PoseHash(HatStyle s)
            {
                unchecked
                {
                    int hash = Bits(s.TiltForward);
                    hash = hash * 31 + Bits(s.TiltSide); hash = hash * 31 + Bits(s.Turn);
                    hash = hash * 31 + Bits(s.Raise); hash = hash * 31 + Bits(s.Size);
                    return hash * 31 + Bits(s.Width);
                }
            }

            internal GeometryKey At(ResolvedCharacter target) => Offsets.Length == 0 && GlassesOffsets.Length == 0 ? Basis
                : new GeometryKey(Basis, Offsets, target.HatStyle, GlassesOffsets, target.GlassesChinDown,
                    unchecked(constant + multiplier * PoseHash(target.HatStyle) + glassesMultiplier * Bits(target.GlassesChinDown)));
        }
    }
}
