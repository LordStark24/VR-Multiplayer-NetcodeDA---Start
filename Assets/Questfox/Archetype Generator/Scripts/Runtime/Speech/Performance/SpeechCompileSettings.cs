using System;
using System.Collections.Generic;

namespace QFS
{
    internal readonly struct SpeechCompileSettings : IEquatable<SpeechCompileSettings>
    {
        internal readonly float Rate;
        internal readonly float SpeedLimit;
        internal readonly float ClosureHold;
        internal readonly float LabiodentalAmount;
        internal readonly float Variety;
        internal readonly int Seed;
        internal readonly IReadOnlyList<SpeechWordFix> Fixes;

        internal SpeechCompileSettings(SpeechStyle style, SpeechOptions options)
        {
            Rate = style.Rate * (options?.Rate ?? 1f);
            SpeedLimit = Math.Max(1f, style.SpeedLimit);
            ClosureHold = Math.Max(0f, style.ClosureHold);
            LabiodentalAmount = style.LabiodentalAmount;
            Variety = style.Variety;
            if (!float.IsFinite(Rate) || Rate <= 0f || !float.IsFinite(SpeedLimit) || !float.IsFinite(ClosureHold)
                || !float.IsFinite(LabiodentalAmount) || !float.IsFinite(Variety))
                throw new ArgumentException("Speech timing settings must be finite and the speech rate must be positive.");
            if (options != null && (!float.IsFinite(options.Duration) || options.Duration < 0f))
                throw new ArgumentOutOfRangeException(nameof(options.Duration));
            Seed = options?.Seed ?? 0;
            Fixes = CopyOf(options?.WordFixes);
        }

        internal float WordAmount(int word)
        {
            float amount = 1f + Variety * .25f * (Hash01(Seed, word) * 2f - 1f);
            if (Fixes != null)
                foreach (var fix in Fixes)
                    if (fix.Word == word) amount *= fix.Amount;
            return amount;
        }

        internal float WordShift(int word)
        {
            if (Fixes == null) return 0f;
            foreach (var fix in Fixes)
                if (fix.Word == word) return fix.Shift;
            return 0f;
        }

        internal static float Hash01(int seed, int value)
        {
            unchecked
            {
                uint hash = (uint)seed * 2654435761u ^ (uint)value * 2246822519u;
                hash ^= hash >> 15;
                hash *= 2246822519u;
                hash ^= hash >> 13;
                hash *= 3266489917u;
                hash ^= hash >> 16;
                return (hash & 0xFFFFFF) / 16777216f;
            }
        }

        public bool Equals(SpeechCompileSettings other)
            => Rate == other.Rate && SpeedLimit == other.SpeedLimit && ClosureHold == other.ClosureHold && LabiodentalAmount == other.LabiodentalAmount
               && Variety == other.Variety && Seed == other.Seed && SameFixes(Fixes, other.Fixes);

        public override bool Equals(object obj) => obj is SpeechCompileSettings other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Rate, SpeedLimit, ClosureHold, LabiodentalAmount, Variety, Seed, Fixes?.Count ?? 0);

        private static SpeechWordFix[] CopyOf(IReadOnlyList<SpeechWordFix> fixes)
        {
            if (fixes == null || fixes.Count == 0) return null;
            var copy = new SpeechWordFix[fixes.Count];
            for (int index = 0; index < copy.Length; index++)
            {
                var fix = fixes[index];
                if (!float.IsFinite(fix.Shift) || !float.IsFinite(fix.Amount) || fix.Amount < 0f)
                    throw new ArgumentException($"Word fix {index} (word {fix.Word}) needs a finite shift and a finite, non-negative amount.", nameof(SpeechOptions.WordFixes));
                copy[index] = fix;
            }
            return copy;
        }

        private static bool SameFixes(IReadOnlyList<SpeechWordFix> left, IReadOnlyList<SpeechWordFix> right)
        {
            int count = left?.Count ?? 0;
            if (count != (right?.Count ?? 0)) return false;
            for (int index = 0; index < count; index++)
                if (!left[index].Equals(right[index])) return false;
            return true;
        }
    }
}
