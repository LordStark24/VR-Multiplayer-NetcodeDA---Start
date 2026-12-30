namespace QFS
{
    internal struct SpeechContact
    {
        internal SpeechContactKind Kind;
        internal float MarkStart;
        internal float MarkEnd;
        internal float HoldStart;
        internal float HoldEnd;
        internal int Marks;
        internal int FirstMark;
        internal int LastMark;
        internal int Conflicts;
        internal bool Estimated;
    }
}
