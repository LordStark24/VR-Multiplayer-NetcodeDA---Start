using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechTextMap
    {
        private readonly SpeechGraphemes _graphemes = new SpeechGraphemes();
        private readonly SpeechTextPiece[] _pieces;
        private readonly int _spokenLength;
        private readonly bool _follows;

        internal SpeechTextMap() => _follows = true;

        internal int StableLength => _graphemes.StableLength;

        internal int RevealBoundary(int position) => _graphemes.Floor(position);

        internal SpeechTextMap(string shown, string spoken, IReadOnlyList<SpeechRespelling> respellings)
        {
            _graphemes.Extend(shown);
            _spokenLength = spoken.Length;
            bool respelled = respellings != null && respellings.Count > 0;
            if (respelled || !string.Equals(shown, spoken, StringComparison.Ordinal)) _pieces = Align(shown, spoken, respellings);
        }

        internal void Follow(string spoken)
        {
            if (_follows) _graphemes.Extend(spoken);
        }

        internal void Reset()
        {
            if (_follows) _graphemes.Clear();
        }

        internal int TagPosition(SpeechTag tag) => tag.WrittenPosition.HasValue ? _graphemes.Floor(tag.WrittenPosition.Value) : ToShown(tag.Position);

        internal int ToShown(int spoken)
        {
            if (_pieces == null) return _graphemes.Floor(spoken);
            int index = PieceAt(spoken, true);
            if (index < 0) return _graphemes.Length;
            var piece = _pieces[index];
            int offset = spoken - piece.SpokenStart;
            if (!piece.Exact) offset = 0;
            return _graphemes.Floor(piece.ShownStart + offset);
        }

        internal int ToSpoken(int shown)
        {
            if (_pieces == null) return shown;
            int index = PieceAt(shown, false);
            if (index < 0) return _spokenLength;
            var piece = _pieces[index];
            return piece.Exact ? piece.SpokenStart + shown - piece.ShownStart : piece.SpokenStart;
        }

        internal void ShownRange(int spokenStart, int spokenEnd, out int start, out int end)
        {
            start = ShownStart(spokenStart);
            end = spokenEnd > spokenStart ? Math.Max(start, ShownEnd(spokenEnd)) : start;
        }

        private int ShownStart(int spoken)
        {
            if (_pieces == null) return _graphemes.Floor(spoken);
            int index = PieceAt(spoken, true);
            if (index < 0) return _graphemes.Length;
            var piece = _pieces[index];
            return piece.Exact ? _graphemes.Floor(piece.ShownStart + spoken - piece.SpokenStart) : piece.ShownStart;
        }

        private int ShownEnd(int spoken)
        {
            if (_pieces == null) return _graphemes.Ceiling(spoken);
            var piece = _pieces[PieceAt(spoken - 1, true)];
            return piece.Exact ? _graphemes.Ceiling(piece.ShownStart + spoken - piece.SpokenStart) : piece.ShownEnd;
        }

        private int PieceAt(int position, bool spoken)
        {
            int low = 0, high = _pieces.Length;
            while (low < high)
            {
                int middle = (low + high) >> 1;
                int end = spoken ? _pieces[middle].SpokenEnd : _pieces[middle].ShownEnd;
                if (end > position) high = middle;
                else low = middle + 1;
            }
            return low < _pieces.Length ? low : -1;
        }

        private SpeechTextPiece[] Align(string shown, string spoken, IReadOnlyList<SpeechRespelling> respellings)
        {
            var alignment = new SpeechTextAlignment(shown, spoken);
            int shownAt = 0, spokenAt = 0;
            if (respellings != null)
            {
                var speechElements = new SpeechGraphemes();
                speechElements.Extend(spoken);
                foreach (var respelling in respellings)
                {
                    bool ordered = respelling.ShownStart >= shownAt && respelling.SpokenStart >= spokenAt;
                    if (!ordered || respelling.ShownLength > shown.Length - respelling.ShownStart || respelling.SpokenLength > spoken.Length - respelling.SpokenStart)
                        throw new ArgumentException($"Respelling {respelling} must come after the previous one and lie inside the shown text ({shown.Length} characters) and the spoken text ({spoken.Length} characters).", nameof(respellings));
                    alignment.Align(shownAt, respelling.ShownStart, spokenAt, respelling.SpokenStart);
                    shownAt = respelling.ShownStart + respelling.ShownLength;
                    spokenAt = respelling.SpokenStart + respelling.SpokenLength;
                    if (_graphemes.Floor(respelling.ShownStart) != respelling.ShownStart || _graphemes.Floor(shownAt) != shownAt
                        || speechElements.Floor(respelling.SpokenStart) != respelling.SpokenStart || speechElements.Floor(spokenAt) != spokenAt)
                        throw new ArgumentException($"Respelling {respelling} splits a text element.", nameof(respellings));
                    alignment.Group(respelling.ShownStart, shownAt, respelling.SpokenStart, spokenAt);
                }
            }
            alignment.Align(shownAt, shown.Length, spokenAt, spoken.Length);
            return alignment.ToPieces();
        }
    }
}
