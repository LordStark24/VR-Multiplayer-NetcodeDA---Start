namespace QFS
{
    internal readonly struct SpeechTextPiece
    {
        internal readonly int ShownStart;
        internal readonly int ShownEnd;
        internal readonly int SpokenStart;
        internal readonly int SpokenEnd;
        internal readonly bool Exact;

        internal SpeechTextPiece(int shownStart, int shownEnd, int spokenStart, int spokenEnd, bool exact)
        {
            ShownStart = shownStart;
            ShownEnd = shownEnd;
            SpokenStart = spokenStart;
            SpokenEnd = spokenEnd;
            Exact = exact;
        }

        internal int ShownLength => ShownEnd - ShownStart;

        internal int SpokenLength => SpokenEnd - SpokenStart;

        internal bool IsEmpty => ShownEnd == ShownStart && SpokenEnd == SpokenStart;

        internal bool Continues(SpeechTextPiece next) => Exact && next.Exact && ShownEnd == next.ShownStart && SpokenEnd == next.SpokenStart;
    }
}
