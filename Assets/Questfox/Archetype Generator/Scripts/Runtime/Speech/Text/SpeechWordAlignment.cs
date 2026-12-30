using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechWordAlignment
    {
        private readonly string[] _from;
        private readonly string[] _to;
        private int[,] _ahead;
        private int[,] _behind;
        private int _total;

        internal SpeechWordAlignment(string[] from, string[] to)
        {
            _from = from;
            _to = to;
        }

        private void MatchRepeatedWords()
        {
            var from = _from;
            var to = _to;
            int rows = from.Length, columns = to.Length;
            _ahead = new int[rows + 1, columns + 1];
            _behind = new int[rows + 1, columns + 1];
            for (int row = 1; row <= rows; row++)
                for (int column = 1; column <= columns; column++)
                    _ahead[row, column] = Same(from[row - 1], to[column - 1])
                        ? _ahead[row - 1, column - 1] + 1
                        : Math.Max(_ahead[row - 1, column], _ahead[row, column - 1]);
            for (int row = rows - 1; row >= 0; row--)
                for (int column = columns - 1; column >= 0; column--)
                    _behind[row, column] = Same(from[row], to[column])
                        ? _behind[row + 1, column + 1] + 1
                        : Math.Max(_behind[row + 1, column], _behind[row, column + 1]);
            _total = _ahead[rows, columns];
        }

        internal static string[] Words(string text)
        {
            string clean = SpeechTags.Parse(text);
            var words = new List<string>();
            int index = 0;
            while (index < clean.Length)
            {
                if (!SpeechTextFrontEnd.IsWordCharacter(clean, index))
                {
                    index = SpeechGraphemes.Next(clean, index);
                    continue;
                }
                int start = index;
                while (index < clean.Length && SpeechTextFrontEnd.IsWordCharacter(clean, index)) index = SpeechGraphemes.Next(clean, index);
                words.Add(clean.Substring(start, index - start));
            }
            return words.ToArray();
        }

        internal int Map(int word, out SpeechFixOrphanReason reason)
        {
            reason = SpeechFixOrphanReason.WordRemoved;
            if (word < 0 || word >= _from.Length) return -1;
            int target = LastOf(_to, _from[word], out int inTarget);
            LastOf(_from, _from[word], out int inSource);
            if (inTarget == 0) return -1;
            if (inTarget == 1 && inSource == 1) return target;
            reason = SpeechFixOrphanReason.WordAmbiguous;
            return InContext(word);
        }

        private int InContext(int word)
        {
            if (_ahead == null) MatchRepeatedWords();
            int found = -1, candidates = 0;
            bool skippable = false;
            for (int column = 0; column <= _to.Length; column++)
            {
                skippable |= _ahead[word, column] + _behind[word + 1, column] == _total;
                if (column < _to.Length && Same(_from[word], _to[column]) && _ahead[word, column] + 1 + _behind[word + 1, column + 1] == _total)
                {
                    candidates++;
                    found = column;
                }
            }
            return candidates == 1 && !skippable ? found : -1;
        }

        private static int LastOf(string[] words, string word, out int count)
        {
            int last = -1;
            count = 0;
            for (int index = 0; index < words.Length; index++)
                if (Same(words[index], word))
                {
                    count++;
                    last = index;
                }
            return last;
        }

        private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
