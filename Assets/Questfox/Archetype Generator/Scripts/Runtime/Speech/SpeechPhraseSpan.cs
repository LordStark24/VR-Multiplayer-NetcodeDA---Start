namespace QFS
{
    public readonly struct SpeechPhraseSpan
    {
        public readonly int Index;
        public readonly int CharStart;
        public readonly int CharLength;
        public readonly float Start;
        public readonly float End;

        public SpeechPhraseSpan(int index, int charStart, int charLength, float start, float end)
        {
            Index = index;
            CharStart = charStart;
            CharLength = charLength;
            Start = start;
            End = end;
        }

        public override string ToString() => $"phrase {Index} [{CharStart}+{CharLength}] {Start:0.###}-{End:0.###} s";
    }
}
