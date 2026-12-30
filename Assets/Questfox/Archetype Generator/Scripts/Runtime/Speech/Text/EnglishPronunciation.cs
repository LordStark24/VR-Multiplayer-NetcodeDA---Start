using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class EnglishPronunciation
    {
        internal const string ResourcePath = "QFSSpeech/cmudict-en";

        private static readonly object s_lock = new object();
        private static EnglishPronunciation s_shared;

        private readonly byte[] _data;
        private readonly int _count;
        private readonly int _wordOffsets;
        private readonly int _phoneOffsets;
        private readonly int _words;
        private readonly int _phones;

        internal EnglishPronunciation(byte[] data)
        {
            _data = data;
            _count = BitConverter.ToInt32(data, 0);
            _wordOffsets = 4;
            _phoneOffsets = _wordOffsets + 4 * (_count + 1);
            _words = _phoneOffsets + 4 * (_count + 1);
            _phones = _words + BitConverter.ToInt32(data, _wordOffsets + 4 * _count);
        }

        internal int Count => _count;

        internal int SizeBytes => _data.Length;

        internal static EnglishPronunciation Shared
        {
            get
            {
                lock (s_lock)
                {
                    if (s_shared != null) return s_shared;
                    var asset = Resources.Load<TextAsset>(ResourcePath);
                    if (asset == null) throw new InvalidOperationException("The English pronunciation pack is missing: Resources/" + ResourcePath);
                    s_shared = new EnglishPronunciation(asset.bytes);
                    Resources.UnloadAsset(asset);
                    return s_shared;
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetShared()
        {
            lock (s_lock) s_shared = null;
        }

        internal bool TryLookup(string text, int start, int length, List<ushort> phones)
        {
            int low = 0, high = _count - 1;
            while (low <= high)
            {
                int middle = (low + high) >> 1;
                int order = Compare(middle, text, start, length);
                if (order == 0)
                {
                    int from = PhoneOffset(middle), to = PhoneOffset(middle + 1);
                    for (int index = from; index < to; index++)
                    {
                        byte code = _data[_phones + index];
                        phones.Add((ushort)((code & 63) | ((code >> 6) << 8)));
                    }
                    return true;
                }
                if (order < 0) low = middle + 1;
                else high = middle - 1;
            }
            return false;
        }

        private int Compare(int entry, string text, int start, int length)
        {
            int from = WordOffset(entry), to = WordOffset(entry + 1);
            int shared = Math.Min(to - from, length);
            for (int index = 0; index < shared; index++)
            {
                int left = _data[_words + from + index];
                int right = char.ToLowerInvariant(text[start + index]);
                if (left != right) return left < right ? -1 : 1;
            }
            return (to - from).CompareTo(length);
        }

        private int WordOffset(int entry) => BitConverter.ToInt32(_data, _wordOffsets + 4 * entry);

        private int PhoneOffset(int entry) => BitConverter.ToInt32(_data, _phoneOffsets + 4 * entry);
    }
}
