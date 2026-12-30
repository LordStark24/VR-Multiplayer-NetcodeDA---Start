using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace QFS
{
    // Order-independent randomness for character sampling. Every decision hashes (seed, key), so how
    // many other decisions ran before it never shifts it. Picks use weighted rendezvous hashing, so
    // adding, removing or reordering candidates only moves characters into or out of the changed one.
    internal sealed class RecipeRandom
    {
        // Key names, the hash and the pick algorithm decide which character a seed produces.
        // Changing any of them must bump this so stored seeds can detect the change.
        public const int SamplerVersion = 2;

        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;
        private readonly ulong _seed;

        public RecipeRandom(int seed)
        {
            Seed = seed;
            _seed = Mix((uint)seed);
        }

        public int Seed { get; }

        // Unseeded sampling still takes its seed from UnityEngine.Random, so code that seeds the
        // global state stays reproducible.
        public static RecipeRandom Fresh() => new RecipeRandom(NewSeed());
        public static int NewSeed() => UnityEngine.Random.Range(int.MinValue, int.MaxValue);

        public float Value(string key) => (Hash(key) >> 40) * (1f / 16777216f);
        public float Range(string key, float min, float max) => min + (max - min) * Value(key);
        public int Int(string key) => unchecked((int)Hash(key));

        // Without weights, or when no weight is positive, every candidate is equally likely.
        // Duplicate ids share one race with their combined weight, so rows cannot re-key each other.
        public T Pick<T>(string key, IReadOnlyList<T> candidates, Func<T, string> id, Func<T, float> weight = null)
        {
            bool weighted = false;
            if (weight != null)
                for (int index = 0; index < candidates.Count && !weighted; index++)
                    weighted = weight(candidates[index]) > 0f;
            var entries = new (string Id, T Candidate, float Weight)[candidates.Count];
            for (int index = 0; index < candidates.Count; index++)
                entries[index] = (id(candidates[index]), candidates[index], weighted ? Math.Max(0f, weight(candidates[index])) : 1f);
            Array.Sort(entries, (left, right) =>
            {
                int order = string.CompareOrdinal(left.Id, right.Id);
                return order != 0 ? order : left.Weight.CompareTo(right.Weight);
            });
            ulong keyHash = Append(Append(FnvOffset, key), "/");
            T best = default;
            double bestScore = double.MaxValue;
            for (int index = 0; index < entries.Length;)
            {
                var candidate = entries[index];
                string candidateId = candidate.Id;
                double candidateWeight = 0;
                do
                {
                    candidate = entries[index++];
                    candidateWeight += candidate.Weight;
                } while (index < entries.Length && entries[index].Id == candidateId);
                if (candidateWeight <= 0) continue;
                ulong hash = Append(keyHash, candidateId);
                double unit = ((Mix(_seed ^ hash) >> 11) + 1) * (1.0 / 9007199254740992.0);
                double score = -Math.Log(unit) / candidateWeight;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate.Candidate;
                }
            }
            return best;
        }

        // Identity of a palette that has no source id: its colors, so editing one palette re-keys only it.
        public static string ColorsId(IEnumerable<ColorDto> colors) => ColorsId(colors, null);

        public static string ColorsId(IEnumerable<ColorDto> colors, Dictionary<int, string> numbers)
        {
            var text = new StringBuilder("colors");
            foreach (var color in colors)
            {
                text.Append('/').Append(ComponentId(color.R, numbers))
                    .Append(',').Append(ComponentId(color.G, numbers))
                    .Append(',').Append(ComponentId(color.B, numbers))
                    .Append(',').Append(ComponentId(color.A, numbers))
                    .Append(',').Append(ComponentId(color.Smoothness, numbers))
                    .Append(',').Append(ComponentId(color.Metalic, numbers));
                foreach (string texture in color.TextureIds) text.Append(',').Append(texture);
            }
            return text.ToString();
        }

        private static string ComponentId(float value, Dictionary<int, string> numbers)
        {
            if (numbers == null) return value.ToString("R", CultureInfo.InvariantCulture);
            int bits = BitConverter.SingleToInt32Bits(value);
            if (!numbers.TryGetValue(bits, out string text))
            {
                text = value.ToString("R", CultureInfo.InvariantCulture);
                numbers.Add(bits, text);
            }
            return text;
        }

        private ulong Hash(string key) => Mix(_seed ^ Append(FnvOffset, key));

        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }

        // FNV-1a over the UTF-8 bytes of text.
        private static ulong Append(ulong hash, string text)
        {
            for (int index = 0; index < text.Length; index++)
            {
                int code = text[index];
                if (code < 0x80) hash = Byte(hash, code);
                else if (code < 0x800)
                {
                    hash = Byte(hash, 0xC0 | code >> 6);
                    hash = Byte(hash, 0x80 | code & 0x3F);
                }
                else if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                {
                    code = char.ConvertToUtf32(text[index], text[index + 1]);
                    index++;
                    hash = Byte(hash, 0xF0 | code >> 18);
                    hash = Byte(hash, 0x80 | code >> 12 & 0x3F);
                    hash = Byte(hash, 0x80 | code >> 6 & 0x3F);
                    hash = Byte(hash, 0x80 | code & 0x3F);
                }
                else
                {
                    hash = Byte(hash, 0xE0 | code >> 12);
                    hash = Byte(hash, 0x80 | code >> 6 & 0x3F);
                    hash = Byte(hash, 0x80 | code & 0x3F);
                }
            }
            return hash;
        }

        private static ulong Byte(ulong hash, int value) => unchecked((hash ^ (byte)value) * FnvPrime);
    }
}
