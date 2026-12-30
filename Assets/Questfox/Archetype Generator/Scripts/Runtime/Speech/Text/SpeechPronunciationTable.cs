using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechPronunciationTable
    {
        private readonly Dictionary<string, ushort[]> _codes;

        internal SpeechPronunciationTable(IEnumerable<SpeechPronunciationEntry> entries, UnityEngine.Object asset = null)
        {
            _codes = new Dictionary<string, ushort[]>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Word) || string.IsNullOrWhiteSpace(entry.Phones)) continue;
                var codes = new List<ushort>();
                string unknown = null;
                foreach (string token in entry.Phones.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!SpeechPhones.TryParse(token, out byte phone, out byte stress))
                    {
                        unknown = token;
                        break;
                    }
                    codes.Add((ushort)(phone | (stress << 8)));
                }
                if (unknown != null)
                {
                    Debug.LogWarning("Speech Pronunciations" + (asset != null ? " '" + asset.name + "'" : string.Empty) + ": '" + entry.Word + "' is skipped because '"
                        + unknown + "' is not an ARPAbet sound. Correct its Phones.", asset);
                    continue;
                }
                _codes[entry.Word.Trim().ToLowerInvariant()] = codes.ToArray();
            }
        }

        internal bool TryLookup(string text, int start, int length, List<ushort> phones)
        {
            if (_codes.Count == 0 || !_codes.TryGetValue(text.Substring(start, length).ToLowerInvariant(), out ushort[] codes)) return false;
            phones.AddRange(codes);
            return true;
        }
    }
}
