using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechTextAlignment
    {
        private const int DirectCells = 4096;
        private const int FallbackCells = 1 << 18;

        private readonly string _shown;
        private readonly string _spoken;
        private readonly List<SpeechTextPiece> _pieces = new List<SpeechTextPiece>();
        private readonly List<Token> _shownTokens = new List<Token>();
        private readonly List<Token> _spokenTokens = new List<Token>();
        private readonly List<(int Shown, int Spoken)> _matches = new List<(int Shown, int Spoken)>();

        internal SpeechTextAlignment(string shown, string spoken)
        {
            _shown = shown;
            _spoken = spoken;
        }

        internal SpeechTextPiece[] ToPieces() => _pieces.ToArray();

        internal void Align(int shownFrom, int shownTo, int spokenFrom, int spokenTo)
        {
            _shownTokens.Clear();
            _spokenTokens.Clear();
            _matches.Clear();
            Tokenize(_shown, shownFrom, shownTo, _shownTokens);
            Tokenize(_spoken, spokenFrom, spokenTo, _spokenTokens);
            Match(0, _shownTokens.Count, 0, _spokenTokens.Count);
            int shownAt = shownFrom, spokenAt = spokenFrom;
            foreach (var (shownToken, spokenToken) in _matches)
            {
                var shown = _shownTokens[shownToken];
                var spoken = _spokenTokens[spokenToken];
                Gap(shownAt, shown.Start, spokenAt, spoken.Start);
                Add(new SpeechTextPiece(shown.Start, shown.End, spoken.Start, spoken.End, true));
                shownAt = shown.End;
                spokenAt = spoken.End;
            }
            Gap(shownAt, shownTo, spokenAt, spokenTo);
        }

        internal void Group(int shownStart, int shownEnd, int spokenStart, int spokenEnd) => Add(new SpeechTextPiece(shownStart, shownEnd, spokenStart, spokenEnd, false));

        private static void Tokenize(string text, int from, int to, List<Token> tokens)
        {
            int index = from;
            while (index < to)
            {
                int next = Math.Min(to, SpeechGraphemes.Next(text, index));
                bool word = SpeechTextFrontEnd.IsWordCharacter(text, index);
                if (word)
                    while (next < to && SpeechTextFrontEnd.IsWordCharacter(text, next)) next = Math.Min(to, SpeechGraphemes.Next(text, next));
                if (!char.IsWhiteSpace(text[index])) tokens.Add(new Token(text, index, next, word));
                index = next;
            }
        }

        private static char Fold(char letter) => letter == '\u2019' ? '\'' : char.ToLowerInvariant(letter);

        private void Match(int shownFrom, int shownTo, int spokenFrom, int spokenTo)
        {
            while (shownFrom < shownTo && spokenFrom < spokenTo && Same(shownFrom, spokenFrom)) _matches.Add((shownFrom++, spokenFrom++));
            int common = 0;
            while (shownTo - common > shownFrom && spokenTo - common > spokenFrom && Same(shownTo - common - 1, spokenTo - common - 1)) common++;
            int shownEnd = shownTo - common, spokenEnd = spokenTo - common;
            long cells = (long)(shownEnd - shownFrom) * (spokenEnd - spokenFrom);
            bool direct = cells > 0 && cells <= DirectCells;
            if (direct || (cells > 0 && !Anchor(shownFrom, shownEnd, spokenFrom, spokenEnd) && cells <= FallbackCells))
                Dynamic(shownFrom, shownEnd, spokenFrom, spokenEnd);
            for (int offset = common; offset > 0; offset--) _matches.Add((shownTo - offset, spokenTo - offset));
        }

        private bool Anchor(int shownFrom, int shownTo, int spokenFrom, int spokenTo)
        {
            var occurrences = new Dictionary<int, Occurrence>();
            for (int token = shownFrom; token < shownTo; token++)
                if (_shownTokens[token].Word) Count(occurrences, _shownTokens[token].Hash, -1);
            for (int token = spokenFrom; token < spokenTo; token++)
                if (_spokenTokens[token].Word) Count(occurrences, _spokenTokens[token].Hash, token);
            var anchors = new List<(int Shown, int Spoken)>();
            for (int token = shownFrom; token < shownTo; token++)
            {
                if (!_shownTokens[token].Word || !occurrences.TryGetValue(_shownTokens[token].Hash, out var occurrence)) continue;
                if (occurrence.Shown == 1 && occurrence.Spoken == 1 && Same(token, occurrence.SpokenToken)) anchors.Add((token, occurrence.SpokenToken));
            }
            var chain = Increasing(anchors);
            if (chain.Count == 0) return false;
            int shownAt = shownFrom, spokenAt = spokenFrom;
            foreach (var (shown, spoken) in chain)
            {
                Match(shownAt, shown, spokenAt, spoken);
                _matches.Add((shown, spoken));
                shownAt = shown + 1;
                spokenAt = spoken + 1;
            }
            Match(shownAt, shownTo, spokenAt, spokenTo);
            return true;
        }

        private static void Count(Dictionary<int, Occurrence> occurrences, int hash, int spokenToken)
        {
            occurrences.TryGetValue(hash, out var occurrence);
            occurrences[hash] = spokenToken < 0 ? occurrence.WithShown() : occurrence.WithSpoken(spokenToken);
        }

        private static List<(int Shown, int Spoken)> Increasing(List<(int Shown, int Spoken)> anchors)
        {
            var tails = new List<int>();
            var previous = new int[anchors.Count];
            for (int index = 0; index < anchors.Count; index++)
            {
                int low = 0, high = tails.Count;
                while (low < high)
                {
                    int middle = (low + high) >> 1;
                    if (anchors[tails[middle]].Spoken < anchors[index].Spoken) low = middle + 1;
                    else high = middle;
                }
                previous[index] = low > 0 ? tails[low - 1] : -1;
                if (low == tails.Count) tails.Add(index);
                else tails[low] = index;
            }
            var chain = new List<(int Shown, int Spoken)>(tails.Count);
            for (int index = tails.Count > 0 ? tails[tails.Count - 1] : -1; index >= 0; index = previous[index]) chain.Add(anchors[index]);
            chain.Reverse();
            return chain;
        }

        private void Dynamic(int shownFrom, int shownTo, int spokenFrom, int spokenTo)
        {
            int rows = shownTo - shownFrom, columns = spokenTo - spokenFrom, width = columns + 1;
            var score = new int[(rows + 1) * width];
            for (int row = rows - 1; row >= 0; row--)
                for (int column = columns - 1; column >= 0; column--)
                {
                    int best = Math.Max(score[(row + 1) * width + column], score[row * width + column + 1]);
                    if (Same(shownFrom + row, spokenFrom + column)) best = Math.Max(best, Weight(shownFrom + row) + score[(row + 1) * width + column + 1]);
                    score[row * width + column] = best;
                }
            int shown = 0, spoken = 0;
            while (shown < rows && spoken < columns)
            {
                bool matched = Same(shownFrom + shown, spokenFrom + spoken)
                    && score[shown * width + spoken] == Weight(shownFrom + shown) + score[(shown + 1) * width + spoken + 1];
                if (matched) _matches.Add((shownFrom + shown++, spokenFrom + spoken++));
                else if (score[(shown + 1) * width + spoken] >= score[shown * width + spoken + 1]) shown++;
                else spoken++;
            }
        }

        private int Weight(int shownToken) => _shownTokens[shownToken].Word ? 2 : 1;

        private bool Same(int shownToken, int spokenToken)
        {
            var shown = _shownTokens[shownToken];
            var spoken = _spokenTokens[spokenToken];
            int length = shown.End - shown.Start;
            if (shown.Hash != spoken.Hash || length != spoken.End - spoken.Start) return false;
            for (int offset = 0; offset < length; offset++)
                if (Fold(_shown[shown.Start + offset]) != Fold(_spoken[spoken.Start + offset])) return false;
            return true;
        }

        private void Gap(int shownFrom, int shownTo, int spokenFrom, int spokenTo)
        {
            int shownCore = SkipSpace(_shown, shownFrom, shownTo), spokenCore = SkipSpace(_spoken, spokenFrom, spokenTo);
            int shownCoreEnd = TrimSpace(_shown, shownCore, shownTo), spokenCoreEnd = TrimSpace(_spoken, spokenCore, spokenTo);
            Space(shownFrom, shownCore, spokenFrom, spokenCore);
            Add(new SpeechTextPiece(shownCore, shownCoreEnd, spokenCore, spokenCoreEnd, false));
            Space(shownCoreEnd, shownTo, spokenCoreEnd, spokenTo);
        }

        private void Space(int shownFrom, int shownTo, int spokenFrom, int spokenTo)
            => Add(new SpeechTextPiece(shownFrom, shownTo, spokenFrom, spokenTo, shownTo - shownFrom == spokenTo - spokenFrom));

        private static int SkipSpace(string text, int from, int to)
        {
            while (from < to && char.IsWhiteSpace(text[from])) from++;
            return from;
        }

        private static int TrimSpace(string text, int from, int to)
        {
            while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
            return to;
        }

        private void Add(SpeechTextPiece piece)
        {
            if (piece.IsEmpty) return;
            int last = _pieces.Count - 1;
            if (last >= 0 && _pieces[last].Continues(piece))
                _pieces[last] = new SpeechTextPiece(_pieces[last].ShownStart, piece.ShownEnd, _pieces[last].SpokenStart, piece.SpokenEnd, true);
            else _pieces.Add(piece);
        }

        private readonly struct Token
        {
            internal readonly int Start;
            internal readonly int End;
            internal readonly bool Word;
            internal readonly int Hash;

            internal Token(string text, int start, int end, bool word)
            {
                Start = start;
                End = end;
                Word = word;
                uint hash = 2166136261;
                for (int index = start; index < end; index++) hash = (hash ^ Fold(text[index])) * 16777619;
                Hash = (int)hash;
            }
        }

        private readonly struct Occurrence
        {
            internal readonly int Shown;
            internal readonly int Spoken;
            internal readonly int SpokenToken;

            private Occurrence(int shown, int spoken, int spokenToken)
            {
                Shown = shown;
                Spoken = spoken;
                SpokenToken = spokenToken;
            }

            internal Occurrence WithShown() => new Occurrence(Shown + 1, Spoken, SpokenToken);

            internal Occurrence WithSpoken(int token) => new Occurrence(Shown, Spoken + 1, token);
        }
    }
}
