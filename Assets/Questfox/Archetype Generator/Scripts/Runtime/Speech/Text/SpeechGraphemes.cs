using System.Collections.Generic;
using System.Globalization;

namespace QFS
{
    internal sealed class SpeechGraphemes
    {
        private const int ZeroWidthJoiner = 0x200D;
        private const int HangulLeading = 1;
        private const int HangulVowel = 2;
        private const int HangulTrailing = 3;
        private const int HangulOpenSyllable = 4;
        private const int HangulClosedSyllable = 5;

        private readonly List<int> _starts = new List<int>();

        internal int Length { get; private set; }
        internal int StableLength { get; private set; }

        internal static int Next(string text, int index)
        {
            int point = CodePoint(text, index, out int next);
            if (point == '\r') return next < text.Length && text[next] == '\n' ? next + 1 : next;
            if (IsControl(text, index, point)) return next;
            if (IsRegional(point) && next < text.Length && IsRegional(CodePoint(text, next, out int pair))) next = pair;
            return Attach(text, next, IsPictographic(point), HangulKind(point));
        }

        private static int Attach(string text, int next, bool pictographic, int hangul)
        {
            bool joined = false;
            while (next < text.Length)
            {
                int following = CodePoint(text, next, out int after);
                int kind = HangulKind(following);
                bool extend = IsExtend(text, next, following);
                if (!extend && !(joined && IsPictographic(following)) && !Joins(hangul, kind)) break;
                joined = pictographic && following == ZeroWidthJoiner;
                hangul = extend ? 0 : kind;
                next = after;
            }
            return next;
        }

        internal void Extend(string text)
        {
            if (text.Length == Length) return;
            int from = StableLength;
            while (_starts.Count > 0 && _starts[_starts.Count - 1] >= from) _starts.RemoveAt(_starts.Count - 1);
            for (int index = from; index < text.Length; index = Next(text, index)) _starts.Add(index);
            Length = text.Length;
            int last = _starts.Count - 1;
            if (last > 0 && char.IsHighSurrogate(text[Length - 1])) last--;
            StableLength = _starts[last];
        }

        internal void Clear()
        {
            _starts.Clear();
            Length = 0;
            StableLength = 0;
        }

        internal int Floor(int position)
        {
            if (position >= Length) return Length;
            return position <= 0 ? 0 : _starts[ElementAt(position)];
        }

        internal int Ceiling(int position)
        {
            if (position >= Length) return Length;
            if (position <= 0) return 0;
            int element = ElementAt(position);
            if (_starts[element] == position) return position;
            return element + 1 < _starts.Count ? _starts[element + 1] : Length;
        }

        private int ElementAt(int position)
        {
            int low = 0, high = _starts.Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) >> 1;
                if (_starts[middle] <= position) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        private static int CodePoint(string text, int index, out int next)
        {
            char unit = text[index];
            if (char.IsHighSurrogate(unit) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                next = index + 2;
                return char.ConvertToUtf32(unit, text[index + 1]);
            }
            next = index + 1;
            return unit;
        }

        private static bool IsExtend(string text, int index, int point)
        {
            if (point == ZeroWidthJoiner || point == 0x200C || (point >= 0x1F3FB && point <= 0x1F3FF) || (point >= 0xE0020 && point <= 0xE007F)) return true;
            var category = CharUnicodeInfo.GetUnicodeCategory(text, index);
            return category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark || category == UnicodeCategory.EnclosingMark;
        }

        private static bool IsControl(string text, int index, int point)
        {
            if (point == ZeroWidthJoiner || point == 0x200C || (point >= 0xE0020 && point <= 0xE007F)) return false;
            var category = CharUnicodeInfo.GetUnicodeCategory(text, index);
            return category == UnicodeCategory.Control || category == UnicodeCategory.LineSeparator || category == UnicodeCategory.ParagraphSeparator
                || category == UnicodeCategory.Format;
        }

        private static bool IsRegional(int point) => point >= 0x1F1E6 && point <= 0x1F1FF;

        private static bool IsPictographic(int point)
        {
            if (point >= 0x1F000) return point <= 0x1FFFD && !IsRegional(point) && !(point >= 0x1F3FB && point <= 0x1F3FF);
            if (point >= 0x2194 && point <= 0x2B55)
                return point <= 0x21AA || (point >= 0x231A && point <= 0x23FA) || (point >= 0x25AA && point <= 0x27BF) || point >= 0x2934;
            return point == 0xA9 || point == 0xAE || point == 0x203C || point == 0x2049 || point == 0x2122 || point == 0x2139
                || point == 0x24C2 || point == 0x3030 || point == 0x303D || point == 0x3297 || point == 0x3299;
        }

        private static int HangulKind(int point)
        {
            if ((point >= 0x1100 && point <= 0x115F) || (point >= 0xA960 && point <= 0xA97C)) return HangulLeading;
            if ((point >= 0x1160 && point <= 0x11A7) || (point >= 0xD7B0 && point <= 0xD7C6)) return HangulVowel;
            if ((point >= 0x11A8 && point <= 0x11FF) || (point >= 0xD7CB && point <= 0xD7FB)) return HangulTrailing;
            if (point >= 0xAC00 && point <= 0xD7A3) return (point - 0xAC00) % 28 == 0 ? HangulOpenSyllable : HangulClosedSyllable;
            return 0;
        }

        private static bool Joins(int previous, int next)
        {
            switch (previous)
            {
                case HangulLeading: return next != 0 && next != HangulTrailing;
                case HangulVowel:
                case HangulOpenSyllable: return next == HangulVowel || next == HangulTrailing;
                case HangulTrailing:
                case HangulClosedSyllable: return next == HangulTrailing;
                default: return false;
            }
        }
    }
}
