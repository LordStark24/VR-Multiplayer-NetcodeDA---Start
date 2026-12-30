namespace QFS
{
    internal struct SpeechSegment
    {
        internal SpeechSegmentKind Kind;
        internal byte Phone;
        internal byte Stress;
        internal int Word;
        internal float Start;
        internal float End;
        internal float Amount;
        internal bool Timed;
        internal bool Held; // keeps a sung vowel open; not a syllable of its own

        internal float Centre => .5f * (Start + End);
    }
}
