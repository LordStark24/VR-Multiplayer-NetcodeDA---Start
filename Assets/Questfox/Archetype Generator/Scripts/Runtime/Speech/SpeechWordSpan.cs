namespace QFS
{
    public readonly struct SpeechWordSpan
    {
        public readonly int Index;
        public readonly int CharStart;
        public readonly int CharLength;
        public readonly float Start;
        public readonly float End;

        public SpeechWordSpan(int index, int charStart, int charLength, float start, float end)
        {
            Index = index;
            CharStart = charStart;
            CharLength = charLength;
            Start = start;
            End = end;
        }

        public override string ToString() => $"word {Index} [{CharStart}+{CharLength}] {Start:0.###}-{End:0.###} s";
    }
}
