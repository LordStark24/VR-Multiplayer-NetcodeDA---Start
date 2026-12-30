using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class FaceCaptureOwnership
    {
        internal static readonly FaceCaptureOwnership Empty = new FaceCaptureOwnership(0, 0, Array.Empty<string>());
        private readonly ulong _low;
        private readonly ulong _high;
        private readonly string[] _expressions;

        private FaceCaptureOwnership(ulong low, ulong high, string[] expressions)
        {
            _low = low;
            _high = high;
            _expressions = expressions;
        }

        internal static string CanonicalName(string name)
        {
            if (FaceCaptureShapes.TryParse(name, out int output)) return FaceCaptureShapes.NameOf(output);
            if (name != null && name.StartsWith(MorphSemantics.LivePrefix, StringComparison.Ordinal) && name.Length > MorphSemantics.LivePrefix.Length) return name;
            throw new ArgumentException("Not an ARKit, viseme or EX_ channel name: " + name, nameof(name));
        }

        internal static FaceCaptureOwnership FromNames(IEnumerable<string> names)
        {
            ulong low = 0, high = 0;
            var expressions = new HashSet<string>(StringComparer.Ordinal);
            if (names != null)
                foreach (string name in names)
                {
                    string canonical = CanonicalName(name);
                    if (FaceCaptureShapes.TryParseExact(canonical, out int output))
                    {
                        if (output < 64) low |= 1UL << output; else high |= 1UL << (output - 64);
                    }
                    else expressions.Add(canonical);
                }
            var sorted = new string[expressions.Count];
            expressions.CopyTo(sorted);
            Array.Sort(sorted, StringComparer.Ordinal);
            return new FaceCaptureOwnership(low, high, sorted);
        }

        internal bool OwnsOutput(int output) => output < 64 ? (_low & 1UL << output) != 0 : (_high & 1UL << (output - 64)) != 0;
        internal bool OwnsExpression(string name) => Array.BinarySearch(_expressions, name, StringComparer.Ordinal) >= 0;
    }
}
